package com.phonecam.pro.core.network

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import java.io.Closeable
import java.io.DataInputStream
import java.io.DataOutputStream
import java.net.InetSocketAddress
import java.security.MessageDigest
import java.security.SecureRandom
import java.security.cert.X509Certificate
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLSocket
import javax.net.ssl.X509TrustManager

class PinnedTlsClient {
    suspend fun connect(
        host: String,
        port: Int,
        certificateSha256: String,
        connectTimeoutMillis: Int = 5_000,
        streamReadTimeoutMillis: Int = STREAM_READ_TIMEOUT_MILLIS,
    ): ProtocolConnection = withContext(Dispatchers.IO) {
        val expectedFingerprint = certificateSha256.lowercase().replace(":", "")
        val trustManager = object : X509TrustManager {
            override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()

            override fun checkClientTrusted(chain: Array<out X509Certificate>?, authType: String?) {
                throw java.security.cert.CertificateException("Client certificates are not accepted")
            }

            override fun checkServerTrusted(chain: Array<out X509Certificate>?, authType: String?) {
                val certificate = chain?.firstOrNull()
                    ?: throw java.security.cert.CertificateException("Desktop certificate missing")
                val actual = MessageDigest.getInstance("SHA-256")
                    .digest(certificate.encoded)
                    .joinToString("") { "%02x".format(it) }
                if (!MessageDigest.isEqual(actual.toByteArray(), expectedFingerprint.toByteArray())) {
                    throw java.security.cert.CertificateException("Desktop certificate fingerprint mismatch")
                }
            }
        }
        val sslContext = SSLContext.getInstance("TLS").apply {
            init(null, arrayOf(trustManager), SecureRandom())
        }
        val socket = sslContext.socketFactory.createSocket() as SSLSocket
        socket.useClientMode = true
        socket.enabledProtocols = socket.supportedProtocols
            .filter { it == "TLSv1.3" || it == "TLSv1.2" }
            .toTypedArray()
        socket.connect(InetSocketAddress(host, port), connectTimeoutMillis)
        socket.soTimeout = 15_000
        socket.startHandshake()
        // Bounded, not infinite: paired with an active PING sender, this turns a silent
        // transport loss (cable pull, network route change) into a prompt SocketTimeoutException
        // instead of a read that blocks until the OS eventually notices.
        socket.soTimeout = streamReadTimeoutMillis
        ProtocolConnection(socket)
    }

    companion object {
        const val PING_INTERVAL_MILLIS = 5_000L
        const val STREAM_READ_TIMEOUT_MILLIS = 20_000
    }
}

class ProtocolConnection internal constructor(private val socket: SSLSocket) : Closeable {
    private val input = DataInputStream(socket.inputStream.buffered())
    private val output = DataOutputStream(socket.outputStream.buffered())
    private val writeMutex = Mutex()

    suspend fun write(frame: ProtocolFrame) = withContext(Dispatchers.IO) {
        writeMutex.withLock { ProtocolFrameCodec.write(output, frame) }
    }

    suspend fun read(): ProtocolFrame = withContext(Dispatchers.IO) {
        ProtocolFrameCodec.read(input)
    }

    override fun close() {
        runCatching { socket.close() }
    }
}
