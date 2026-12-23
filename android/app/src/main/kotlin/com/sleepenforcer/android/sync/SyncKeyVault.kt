package com.sleepenforcer.android.sync

import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import com.sleepenforcer.domain.sync.SyncCrypto
import java.security.GeneralSecurityException
import java.security.KeyStore
import java.util.Base64
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

/**
 * 同步永久共享金鑰（32-byte masterKey）安全包裝介面。
 * 透過介面解耦使 JVM 單元測試可注入純記憶體替身而不依賴 AndroidKeyStore。
 */
interface SyncKeyVault {
    /**
     * 將 32-byte masterKey 加密包裝為字串（格式：`ivB64:cipherB64`）。
     */
    fun wrap(masterKey: ByteArray): String

    /**
     * 解開包裝字串還原 32-byte masterKey；格式不符或驗證失敗回傳 null。
     */
    fun unwrap(wrapped: String): ByteArray?

    /**
     * 清除底層金鑰別名（解除配對時呼叫）。
     */
    fun clearKey() {}
}

/**
 * 基於 Android Keystore `AES-256-GCM` 的硬體／系統隔離金鑰包裝器（design.md §1 & §4.2 B）。
 * 零 Jetpack Security 額外依賴；金鑰永不離開系統 Keystore，DataStore 僅存 `ivB64:cipherB64`。
 */
class AndroidKeystoreSyncKeyVault(
    private val alias: String = KEY_ALIAS
) : SyncKeyVault {

    override fun wrap(masterKey: ByteArray): String {
        require(masterKey.size == SyncCrypto.KEY_BYTES) {
            "masterKey must be exactly ${SyncCrypto.KEY_BYTES} bytes"
        }
        val secretKey = getOrCreateKey()
        val cipher = Cipher.getInstance(TRANSFORMATION)
        cipher.init(Cipher.ENCRYPT_MODE, secretKey)
        val iv = cipher.iv
        val ciphertext = cipher.doFinal(masterKey)
        val encoder = Base64.getEncoder()
        return "${encoder.encodeToString(iv)}:${encoder.encodeToString(ciphertext)}"
    }

    override fun unwrap(wrapped: String): ByteArray? {
        if (wrapped.isBlank()) return null
        val separator = wrapped.indexOf(':')
        if (separator <= 0 || separator != wrapped.lastIndexOf(':')) {
            return null
        }
        val ivB64 = wrapped.substring(0, separator)
        val cipherB64 = wrapped.substring(separator + 1)
        if (ivB64.isEmpty() || cipherB64.isEmpty()) return null

        return try {
            val decoder = Base64.getDecoder()
            val iv = decoder.decode(ivB64)
            val ciphertext = decoder.decode(cipherB64)
            if (iv.size != GCM_IV_BYTES || ciphertext.size <= GCM_TAG_BYTES) {
                return null
            }
            val secretKey = loadExistingKey() ?: return null
            val cipher = Cipher.getInstance(TRANSFORMATION)
            cipher.init(Cipher.DECRYPT_MODE, secretKey, GCMParameterSpec(GCM_TAG_BITS, iv))
            val plaintext = cipher.doFinal(ciphertext)
            if (plaintext.size == SyncCrypto.KEY_BYTES) plaintext else null
        } catch (_: GeneralSecurityException) {
            null
        } catch (_: IllegalArgumentException) {
            null
        }
    }

    override fun clearKey() {
        runCatching {
            val keyStore = KeyStore.getInstance(KEYSTORE_PROVIDER).apply { load(null) }
            if (keyStore.containsAlias(alias)) {
                keyStore.deleteEntry(alias)
            }
        }
    }

    private fun loadExistingKey(): SecretKey? {
        return try {
            val keyStore = KeyStore.getInstance(KEYSTORE_PROVIDER).apply { load(null) }
            keyStore.getKey(alias, null) as? SecretKey
        } catch (_: Exception) {
            null
        }
    }

    private fun getOrCreateKey(): SecretKey {
        loadExistingKey()?.let { return it }

        val keyGenerator = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, KEYSTORE_PROVIDER)
        val spec = KeyGenParameterSpec.Builder(
            alias,
            KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT
        )
            .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
            .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
            .setKeySize(KEY_SIZE_BITS)
            .setRandomizedEncryptionRequired(true)
            .build()
        keyGenerator.init(spec)
        return keyGenerator.generateKey()
    }

    companion object {
        const val KEY_ALIAS = "sleepenforcer_sync_wrap_v1"
        private const val KEYSTORE_PROVIDER = "AndroidKeyStore"
        private const val TRANSFORMATION = "AES/GCM/NoPadding"
        private const val KEY_SIZE_BITS = 256
        private const val GCM_IV_BYTES = 12
        private const val GCM_TAG_BYTES = 16
        private const val GCM_TAG_BITS = 128
    }
}
