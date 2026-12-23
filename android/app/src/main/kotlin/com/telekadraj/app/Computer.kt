package com.telekadraj.app

import android.annotation.SuppressLint
import android.content.Context
import android.net.Uri
import android.util.Base64
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.withContext
import org.json.JSONObject
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.NetworkInterface
import java.net.Socket
import java.net.URL
import java.security.MessageDigest
import java.security.SecureRandom
import java.security.cert.CertificateException
import java.security.cert.X509Certificate
import javax.net.ssl.HttpsURLConnection
import javax.net.ssl.SSLContext
import javax.net.ssl.X509TrustManager

/** The paired PC, kept in app-private storage that is excluded from backups. */
data class Computer(
    val name: String,
    val addresses: List<String>,
    val port: Int,
    val fingerprint: String,
    val key: String?,
    val token: String?,
) {
    fun save(context: Context) = prefs(context).edit().putString("pc", JSONObject().apply {
        put("name", name); put("addresses", addresses.joinToString(",")); put("port", port)
        put("fingerprint", fingerprint); put("key", key); put("token", token)
    }.toString()).apply()

    companion object {
        private fun prefs(c: Context) = c.getSharedPreferences("telekadraj", Context.MODE_PRIVATE)

        fun load(context: Context): Computer? = prefs(context).getString("pc", null)?.let {
            val j = JSONObject(it)
            Computer(j.getString("name"), j.getString("addresses").split(","), j.getInt("port"), j.getString("fingerprint"),
                j.optString("key").ifEmpty { null }, j.optString("token").ifEmpty { null })
        }

        fun forget(context: Context) = prefs(context).edit().remove("pc").apply()

        fun phoneId(context: Context): String = prefs(context).run {
            getString("id", null) ?: ByteArray(12).also(SecureRandom()::nextBytes).joinToString("") { "%02x".format(it) }
                .also { edit().putString("id", it).apply() }
        }

        /** https://192.168.1.5:45820/#k=pairing key&f=key fingerprint&a=all addresses */
        fun fromQr(text: String): Computer? = runCatching {
            val uri = Uri.parse(text)
            val values = uri.encodedFragment!!.split("&").associate { it.substringBefore("=") to it.substringAfter("=") }
            require(uri.scheme == "https" && uri.port > 0)
            val ip = Regex("""\d{1,3}(\.\d{1,3}){3}""")
            val addresses = (listOf(uri.host!!) + values["a"].orEmpty().split(",")).filter(ip::matches).distinct()
            require(addresses.isNotEmpty())
            Computer("PC", addresses, uri.port, values.getValue("f").also { require(it.length == 43) }, values.getValue("k"), null)
        }.getOrNull()
    }
}

/** HTTPS to the PC. The certificate is self-signed, so its public key must match the one in the QR code. */
object Http {
    @SuppressLint("CustomX509TrustManager")
    private class Pinned(private val fingerprint: String) : X509TrustManager {
        @SuppressLint("TrustAllX509TrustManager")
        override fun checkClientTrusted(chain: Array<X509Certificate>, type: String) = throw CertificateException()
        override fun checkServerTrusted(chain: Array<X509Certificate>, type: String) {
            val hash = MessageDigest.getInstance("SHA-256").digest(chain[0].publicKey.encoded)
            val actual = Base64.encodeToString(hash, Base64.URL_SAFE or Base64.NO_PADDING or Base64.NO_WRAP)
            if (!MessageDigest.isEqual(actual.toByteArray(), fingerprint.toByteArray())) throw CertificateException("Unknown computer")
        }
        override fun getAcceptedIssuers() = emptyArray<X509Certificate>()
    }

    suspend fun post(pc: Computer, address: String, body: JSONObject): JSONObject = withContext(Dispatchers.IO) {
        val tls = SSLContext.getInstance("TLS").apply { init(null, arrayOf(Pinned(pc.fingerprint)), null) }
        val c = URL("https://$address:${pc.port}/api/connect").openConnection() as HttpsURLConnection
        try {
            c.sslSocketFactory = tls.socketFactory
            c.setHostnameVerifier { _, _ -> true } // identity is the pinned key, the address may change
            c.connectTimeout = 3000
            c.readTimeout = 12000
            c.doOutput = true
            c.setRequestProperty("Content-Type", "application/json")
            c.outputStream.use { it.write(body.toString().toByteArray()) }
            val stream = if (c.responseCode < 400) c.inputStream else c.errorStream
            JSONObject(stream.use { it.readBytes().decodeToString() })
        } finally { c.disconnect() }
    }

    /** First address that accepts a connection: known ones, otherwise ask the local networks. */
    suspend fun find(pc: Computer): String? = reachable(pc.addresses, pc.port) ?: discover(pc)?.takeIf { reachable(listOf(it), pc.port) != null }

    private suspend fun reachable(addresses: List<String>, port: Int): String? = coroutineScope {
        addresses.map { a ->
            async(Dispatchers.IO) { a.takeIf { runCatching { Socket().use { s -> s.connect(InetSocketAddress(a, port), 1500) } }.isSuccess } }
        }.awaitAll().firstOrNull { it != null }
    }

    private suspend fun discover(pc: Computer): String? = withContext(Dispatchers.IO) {
        runCatching {
            DatagramSocket().use { s ->
                s.broadcast = true
                s.soTimeout = 800
                val ask = "TELEKADRAJ?".toByteArray()
                NetworkInterface.getNetworkInterfaces().toList().filter { it.isUp && !it.isLoopback }
                    .flatMap { it.interfaceAddresses }.mapNotNull { it.broadcast }.plus(InetAddress.getByName("255.255.255.255"))
                    .forEach { runCatching { s.send(DatagramPacket(ask, ask.size, it, pc.port)) } }
                val buffer = DatagramPacket(ByteArray(128), 128)
                while (true) {
                    s.receive(buffer)
                    if (String(buffer.data, 0, buffer.length) == "TELEKADRAJ! ${pc.fingerprint}") return@runCatching buffer.address.hostAddress
                }
                @Suppress("UNREACHABLE_CODE") null
            }
        }.getOrNull()
    }
}
