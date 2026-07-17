package com.phonecam.pro.core.network

import android.net.Uri
import java.util.Base64

/** Validates the one-time desktop QR URI before any network connection is attempted. */
object PairingQrParser {
    fun parse(rawValue: String, nowUnixSeconds: Long = System.currentTimeMillis() / 1_000): PairingQrPayload {
        val uri = Uri.parse(rawValue)
        if (uri.scheme != "phonecam" || uri.host != "pair") {
            throw ProtocolException("Bu QR PhoneCam eşleştirme kodu değil.")
        }
        val host = uri.getQueryParameter("host")?.takeIf { it.isNotBlank() }
            ?: throw ProtocolException("QR içinde bilgisayar adresi yok.")
        val port = uri.getQueryParameter("port")?.toIntOrNull()?.takeIf { it in 1..65535 }
            ?: throw ProtocolException("QR port değeri geçersiz.")
        val fingerprint = uri.getQueryParameter("fp")?.lowercase()?.replace(":", "")
            ?.takeIf { it.matches(Regex("[0-9a-f]{64}")) }
            ?: throw ProtocolException("QR sertifika parmak izi geçersiz.")
        val nonce = uri.getQueryParameter("nonce")?.takeIf { it.length >= 16 }
            ?: throw ProtocolException("QR nonce değeri geçersiz.")
        val secret = uri.getQueryParameter("secret")?.takeIf {
            runCatching { Base64.getUrlDecoder().decode(it).size >= 16 }.getOrDefault(false)
        } ?: throw ProtocolException("QR tek kullanımlık anahtarı geçersiz.")
        val expiry = uri.getQueryParameter("expires")?.toLongOrNull()
            ?: throw ProtocolException("QR süre bilgisi yok.")
        if (expiry < nowUnixSeconds || expiry > nowUnixSeconds + MAX_QR_LIFETIME_SECONDS) {
            throw ProtocolException("QR kodunun süresi dolmuş veya süresi güvenli sınırı aşıyor.")
        }
        return PairingQrPayload(host, port, fingerprint, nonce, secret, expiry)
    }

    private const val MAX_QR_LIFETIME_SECONDS = 300
}
