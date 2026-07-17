package com.phonecam.pro.core.security

import android.content.Context
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import kotlinx.serialization.Serializable
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import java.security.KeyStore
import java.util.Base64
import java.util.UUID
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

@Serializable
data class PairedComputer(
    val computerId: String,
    val computerName: String,
    val host: String,
    val port: Int,
    val certificateSha256: String,
    val deviceToken: String,
    val pairedAtUnixMillis: Long,
)

/** Stores the paired desktop token encrypted by an Android Keystore AES-GCM key. */
class PairedComputerStore(context: Context) {
    private val preferences = context.applicationContext.getSharedPreferences(PREFERENCES_NAME, Context.MODE_PRIVATE)
    private val json = Json { ignoreUnknownKeys = false }

    fun phoneId(): String = preferences.getString(PHONE_ID_KEY, null)
        ?: UUID.randomUUID().toString().also {
            preferences.edit().putString(PHONE_ID_KEY, it).apply()
        }

    fun load(): PairedComputer? {
        val encoded = preferences.getString(PAIRING_RECORD_KEY, null) ?: return null
        return runCatching {
            val combined = Base64.getDecoder().decode(encoded)
            require(combined.size > IV_SIZE_BYTES)
            val iv = combined.copyOfRange(0, IV_SIZE_BYTES)
            val ciphertext = combined.copyOfRange(IV_SIZE_BYTES, combined.size)
            val cipher = Cipher.getInstance(TRANSFORMATION).apply {
                init(Cipher.DECRYPT_MODE, getOrCreateKey(), GCMParameterSpec(TAG_SIZE_BITS, iv))
            }
            json.decodeFromString<PairedComputer>(cipher.doFinal(ciphertext).decodeToString())
        }.getOrNull()
    }

    fun save(record: PairedComputer) {
        val cipher = Cipher.getInstance(TRANSFORMATION).apply {
            init(Cipher.ENCRYPT_MODE, getOrCreateKey())
        }
        val ciphertext = cipher.doFinal(json.encodeToString(record).encodeToByteArray())
        val combined = cipher.iv + ciphertext
        preferences.edit()
            .putString(PAIRING_RECORD_KEY, Base64.getEncoder().encodeToString(combined))
            .apply()
    }

    fun clear() {
        preferences.edit().remove(PAIRING_RECORD_KEY).apply()
    }

    private fun getOrCreateKey(): SecretKey {
        val keyStore = KeyStore.getInstance(ANDROID_KEYSTORE).apply { load(null) }
        (keyStore.getKey(KEY_ALIAS, null) as? SecretKey)?.let { return it }
        return KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, ANDROID_KEYSTORE).run {
            init(
                KeyGenParameterSpec.Builder(
                    KEY_ALIAS,
                    KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT,
                )
                    .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
                    .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
                    .setRandomizedEncryptionRequired(true)
                    .build(),
            )
            generateKey()
        }
    }

    private companion object {
        const val PREFERENCES_NAME = "phonecam_secure_pairing"
        const val PHONE_ID_KEY = "phone_id"
        const val PAIRING_RECORD_KEY = "paired_computer"
        const val ANDROID_KEYSTORE = "AndroidKeyStore"
        const val KEY_ALIAS = "phonecam_pairing_aes_v1"
        const val TRANSFORMATION = "AES/GCM/NoPadding"
        const val IV_SIZE_BYTES = 12
        const val TAG_SIZE_BITS = 128
    }
}
