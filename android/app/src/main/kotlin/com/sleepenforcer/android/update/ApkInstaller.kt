package com.sleepenforcer.android.update

import android.content.ActivityNotFoundException
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.provider.Settings
import androidx.core.content.FileProvider
import androidx.core.net.toUri
import com.sleepenforcer.domain.update.SemanticVersion
import com.sleepenforcer.domain.update.UpdatePolicy
import java.io.File

/**
 * APK 安裝與授權引導抽象（供 UpdateCoordinator JVM 單元測試注入 Fake）。
 */
interface ApkInstallerGateway {
    fun canRequestPackageInstalls(): Boolean
    fun updatesDir(): File
    fun targetApkFile(version: SemanticVersion): File
    fun launchApkInstall(apkFile: File): Boolean
    fun openUnknownAppSourcesSettings(): Boolean
    fun cleanupStaleFiles(currentVersion: SemanticVersion)
    fun cleanupAllUpdatesDir()
}

/**
 * Android 私有 `FileProvider` APK 安裝器與快取清理工具。
 * - 僅存取 `cacheDir/updates/`，無需任何外部儲存權限。
 * - 拉起安裝前強制驗證正規化路徑未跳脫 `updates/` 目錄。
 */
class ApkInstaller(context: Context) : ApkInstallerGateway {

    private val appContext: Context = context.applicationContext

    override fun canRequestPackageInstalls(): Boolean = canRequestPackageInstalls(appContext)

    override fun updatesDir(): File = updatesDir(appContext)

    override fun targetApkFile(version: SemanticVersion): File =
        File(updatesDir(), apkFileName(version))

    override fun launchApkInstall(apkFile: File): Boolean {
        return try {
            if (!apkFile.exists() || !apkFile.isFile) {
                return false
            }
            val rootDir = updatesDir()
            val rootCanonical = rootDir.canonicalPath
            val fileCanonical = apkFile.canonicalPath
            val requiredPrefix = if (rootCanonical.endsWith(File.separator)) {
                rootCanonical
            } else {
                rootCanonical + File.separator
            }
            if (!fileCanonical.startsWith(requiredPrefix)) {
                return false
            }

            val authority = "${appContext.packageName}$FILE_PROVIDER_AUTHORITY_SUFFIX"
            val contentUri = FileProvider.getUriForFile(appContext, authority, apkFile)
            val intent = Intent(Intent.ACTION_VIEW).apply {
                setDataAndType(contentUri, APK_MIME_TYPE)
                addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)
            }
            appContext.startActivity(intent)
            true
        } catch (_: Exception) {
            false
        }
    }

    override fun openUnknownAppSourcesSettings(): Boolean =
        openUnknownAppSourcesSettings(appContext)

    override fun cleanupStaleFiles(currentVersion: SemanticVersion) =
        cleanupStaleFiles(appContext, currentVersion)

    override fun cleanupAllUpdatesDir() =
        cleanupAllUpdatesDir(appContext)

    companion object {
        const val UPDATES_SUBDIR = "updates"
        const val FILE_PROVIDER_AUTHORITY_SUFFIX = ".fileprovider"
        const val APK_MIME_TYPE = "application/vnd.android.package-archive"

        private val APK_NAME_VERSION_REGEX =
            Regex("^SleepEnforcer-Android-v(\\d+)\\.(\\d+)\\.(\\d+)\\.apk\\z", RegexOption.IGNORE_CASE)

        fun apkFileName(version: SemanticVersion): String =
            "SleepEnforcer-Android-v${version.toPlainString()}.apk"

        fun updatesDir(context: Context): File =
            File(context.applicationContext.cacheDir, UPDATES_SUBDIR)

        fun canRequestPackageInstalls(context: Context): Boolean {
            return try {
                context.applicationContext.packageManager.canRequestPackageInstalls()
            } catch (_: SecurityException) {
                false
            } catch (_: Exception) {
                false
            }
        }

        fun openUnknownAppSourcesSettings(context: Context): Boolean {
            val appCtx = context.applicationContext
            val packageUri = "package:${appCtx.packageName}".toUri()
            val primaryIntent = Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, packageUri).apply {
                addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
            }
            return try {
                appCtx.startActivity(primaryIntent)
                true
            } catch (_: ActivityNotFoundException) {
                openAppDetailsFallback(appCtx, packageUri)
            } catch (_: Exception) {
                openAppDetailsFallback(appCtx, packageUri)
            }
        }

        private fun openAppDetailsFallback(context: Context, packageUri: Uri): Boolean {
            return try {
                val fallback = Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, packageUri).apply {
                    addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
                }
                context.startActivity(fallback)
                true
            } catch (_: Exception) {
                false
            }
        }

        fun openReleasesPage(context: Context, url: String = UpdatePolicy.RELEASES_PAGE_URL): Boolean {
            val safeUrl = if (UpdatePolicy.isAllowedHttpsUrl(url)) url else UpdatePolicy.RELEASES_PAGE_URL
            return try {
                val intent = Intent(Intent.ACTION_VIEW, safeUrl.toUri()).apply {
                    addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
                }
                context.applicationContext.startActivity(intent)
                true
            } catch (_: Exception) {
                false
            }
        }

        /**
         * 啟動時安全清理：
         * - 一律清除未完成的 `.part` 暫存檔。
         * - 清除檔名無法辨識或版號 `<= currentVersion` 的舊 APK。
         * - 保留版號嚴格大於 `currentVersion` 的已驗證 APK，避免誤刪正待點擊安裝的檔案。
         */
        fun cleanupStaleFiles(context: Context, currentVersion: SemanticVersion) {
            cleanupStaleFilesInDir(updatesDir(context), currentVersion)
        }

        internal fun cleanupStaleFilesInDir(dir: File, currentVersion: SemanticVersion) {
            runCatching {
                if (!dir.exists() || !dir.isDirectory) return
                val children = dir.listFiles() ?: return
                for (child in children) {
                    if (!child.isFile) continue
                    val name = child.name
                    if (name.endsWith(".part", ignoreCase = true)) {
                        child.delete()
                        continue
                    }
                    val match = APK_NAME_VERSION_REGEX.matchEntire(name)
                    if (match == null) {
                        child.delete()
                        continue
                    }
                    val major = match.groupValues[1].toIntOrNull()
                    val minor = match.groupValues[2].toIntOrNull()
                    val patch = match.groupValues[3].toIntOrNull()
                    val fileVersion = if (major != null && minor != null && patch != null) {
                        SemanticVersion(major, minor, patch)
                    } else {
                        null
                    }
                    if (fileVersion == null || fileVersion <= currentVersion) {
                        child.delete()
                    }
                }
            }
        }

        /**
         * 覆蓋安裝完成（`MY_PACKAGE_REPLACED`）後清除全部暫存更新檔。
         */
        fun cleanupAllUpdatesDir(context: Context) {
            cleanupAllInDir(updatesDir(context))
        }

        internal fun cleanupAllInDir(dir: File) {
            runCatching {
                if (!dir.exists() || !dir.isDirectory) return
                val children = dir.listFiles() ?: return
                for (child in children) {
                    if (child.isFile) {
                        child.delete()
                    } else if (child.isDirectory) {
                        child.deleteRecursively()
                    }
                }
            }
        }
    }
}
