package com.phonecam.pro.core.security

import android.os.Build
import com.phonecam.pro.core.network.PairAck
import com.phonecam.pro.core.network.PairRequest
import com.phonecam.pro.core.network.PairingQrParser
import com.phonecam.pro.core.network.PinnedTlsClient
import com.phonecam.pro.core.network.PhoneCamProtocolJson
import com.phonecam.pro.core.network.PROTOCOL_VERSION
import com.phonecam.pro.core.network.ProtocolException
import com.phonecam.pro.core.network.ProtocolFrame
import com.phonecam.pro.core.network.ProtocolFrameType
import com.phonecam.pro.core.network.WireError
import kotlinx.serialization.encodeToString

/** Completes one-time QR pairing over a certificate-pinned TLS connection. */
class PairingClient private constructor(
    private val store: PairedComputerStore,
    private val tlsClient: PinnedTlsClient,
) {
    constructor(store: PairedComputerStore) : this(store, PinnedTlsClient())

    private val json = PhoneCamProtocolJson

    suspend fun pair(rawQrValue: String): PairedComputer {
        val qr = PairingQrParser.parse(rawQrValue)
        if (qr.expiresAtUnixSeconds < System.currentTimeMillis() / 1_000) {
            throw ProtocolException("QR kodunun süresi dolmuş.")
        }
        val connection = tlsClient.connect(qr.host, qr.port, qr.certificateSha256)
        return connection.use {
            val request = PairRequest(
                nonce = qr.nonce,
                oneTimeSecret = qr.oneTimeSecret,
                phoneId = store.phoneId(),
                phoneName = "${Build.MANUFACTURER} ${Build.MODEL}".trim(),
            )
            it.write(
                ProtocolFrame(
                    type = ProtocolFrameType.PAIR_REQUEST,
                    payload = json.encodeToString(request).encodeToByteArray(),
                ),
            )
            val response = it.read()
            if (response.type == ProtocolFrameType.ERROR) {
                val error = runCatching {
                    json.decodeFromString<WireError>(response.payload.decodeToString())
                }.getOrNull()
                throw ProtocolException(
                    error?.let { "Bilgisayar eşleştirmeyi reddetti: ${it.message} (${it.code})" }
                        ?: "Bilgisayar eşleştirmeyi reddetti.",
                )
            }
            if (response.type != ProtocolFrameType.PAIR_ACK) {
                throw ProtocolException("Bilgisayardan beklenmeyen eşleştirme yanıtı geldi: ${response.type.name}")
            }
            val ack = json.decodeFromString<PairAck>(response.payload.decodeToString())
            if (ack.version != PROTOCOL_VERSION || ack.deviceToken.length < 32) {
                throw ProtocolException("Bilgisayar eşleştirme yanıtı geçersiz.")
            }
            PairedComputer(
                computerId = ack.computerId,
                computerName = ack.computerName,
                host = qr.host,
                port = qr.port,
                certificateSha256 = qr.certificateSha256,
                deviceToken = ack.deviceToken,
                pairedAtUnixMillis = System.currentTimeMillis(),
            ).also(store::save)
        }
    }
}
