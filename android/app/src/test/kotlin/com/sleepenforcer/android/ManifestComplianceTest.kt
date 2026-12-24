package com.sleepenforcer.android

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Test
import org.w3c.dom.Document
import org.w3c.dom.Element
import java.io.File
import javax.xml.parsers.DocumentBuilderFactory

class ManifestComplianceTest {

    private fun resolveAppModuleDir(): File {
        val cwd = File(System.getProperty("user.dir") ?: ".")
        return when {
            File(cwd, "src/main/AndroidManifest.xml").exists() -> cwd
            File(cwd, "app/src/main/AndroidManifest.xml").exists() -> File(cwd, "app")
            File(cwd, "android/app/src/main/AndroidManifest.xml").exists() -> File(cwd, "android/app")
            else -> error("Unable to locate Android app module directory from ${cwd.absolutePath}")
        }
    }

    private fun parseXml(file: File): Document {
        val factory = DocumentBuilderFactory.newInstance().apply {
            isNamespaceAware = true
        }
        return factory.newDocumentBuilder().parse(file)
    }

    @Test
    fun manifestDeclaresExact14MinimalPermissionsOptionalFeaturesAndPrivateFileProvider() {
        val appDir = resolveAppModuleDir()
        val manifestFile = File(appDir, "src/main/AndroidManifest.xml")
        assertTrue("AndroidManifest.xml must exist", manifestFile.exists())

        val doc = parseXml(manifestFile)
        val permissionNodes = doc.getElementsByTagName("uses-permission")
        val declaredPermissions = mutableSetOf<String>()
        val removedPermissions = mutableSetOf<String>()
        for (i in 0 until permissionNodes.length) {
            val elem = permissionNodes.item(i) as Element
            val permName = elem.getAttributeNS(ANDROID_NS, "name")
            val toolsNode = elem.getAttributeNS(TOOLS_NS, "node")
            if (toolsNode == "remove") {
                removedPermissions += permName
            } else {
                declaredPermissions += permName
            }
        }

        // 精確最小 14 項權限（既有 8 項 ＋ 更新最小 3 項 ＋ 選配相機／計步／約略定位 3 項）
        val expectedPermissions = setOf(
            "android.permission.SYSTEM_ALERT_WINDOW",
            "android.permission.POST_NOTIFICATIONS",
            "android.permission.FOREGROUND_SERVICE",
            "android.permission.FOREGROUND_SERVICE_SPECIAL_USE",
            "android.permission.RECEIVE_BOOT_COMPLETED",
            "android.permission.SCHEDULE_EXACT_ALARM",
            "android.permission.REQUEST_IGNORE_BATTERY_OPTIMIZATIONS",
            "android.permission.WAKE_LOCK",
            "android.permission.INTERNET",
            "android.permission.ACCESS_NETWORK_STATE",
            "android.permission.REQUEST_INSTALL_PACKAGES",
            "android.permission.CAMERA",
            "android.permission.ACTIVITY_RECOGNITION",
            "android.permission.ACCESS_COARSE_LOCATION"
        )
        assertTrue("No unexpected tools:node=\"remove\" entries should remain", removedPermissions.isEmpty())
        assertEquals(
            "Manifest must declare exact 14 minimal permissions",
            expectedPermissions,
            declaredPermissions
        )

        val forbiddenPermissions = setOf(
            "android.permission.ACCESS_FINE_LOCATION",
            "android.permission.ACCESS_BACKGROUND_LOCATION",
            "android.permission.RECORD_AUDIO",
            "android.permission.CHANGE_WIFI_MULTICAST_STATE",
            "android.permission.ACCESS_WIFI_STATE",
            "android.permission.WRITE_EXTERNAL_STORAGE",
            "android.permission.READ_EXTERNAL_STORAGE",
            "android.permission.READ_PHONE_STATE",
            "android.permission.QUERY_ALL_PACKAGES",
            "android.permission.ACCESS_NOTIFICATION_POLICY"
        )
        for (forbidden in forbiddenPermissions) {
            assertFalse("Forbidden permission declared: $forbidden", forbidden in declaredPermissions)
        }

        // 驗證 3 項可選硬體特徵（required="false"）
        val featureNodes = doc.getElementsByTagName("uses-feature")
        val optionalFeatures = mutableMapOf<String, String>()
        for (i in 0 until featureNodes.length) {
            val elem = featureNodes.item(i) as Element
            optionalFeatures[elem.getAttributeNS(ANDROID_NS, "name")] =
                elem.getAttributeNS(ANDROID_NS, "required")
        }
        val expectedOptionalFeatures = mapOf(
            "android.hardware.camera" to "false",
            "android.hardware.location" to "false",
            "android.hardware.sensor.stepcounter" to "false"
        )
        assertEquals(
            "Manifest must declare exact 3 optional uses-feature entries with required=false",
            expectedOptionalFeatures,
            optionalFeatures
        )

        // 驗證私有 FileProvider 與 file_paths.xml 僅暴露 cacheDir/updates/
        val providerNodes = doc.getElementsByTagName("provider")
        assertEquals("Manifest must declare exactly 1 FileProvider", 1, providerNodes.length)
        val provider = providerNodes.item(0) as Element
        assertEquals("androidx.core.content.FileProvider", provider.getAttributeNS(ANDROID_NS, "name"))
        assertEquals("\${applicationId}.fileprovider", provider.getAttributeNS(ANDROID_NS, "authorities"))
        assertEquals("false", provider.getAttributeNS(ANDROID_NS, "exported"))
        assertEquals("true", provider.getAttributeNS(ANDROID_NS, "grantUriPermissions"))

        val providerMeta = provider.getElementsByTagName("meta-data")
        assertEquals(1, providerMeta.length)
        val metaElem = providerMeta.item(0) as Element
        assertEquals("android.support.FILE_PROVIDER_PATHS", metaElem.getAttributeNS(ANDROID_NS, "name"))
        assertEquals("@xml/file_paths", metaElem.getAttributeNS(ANDROID_NS, "resource"))

        val filePathsFile = File(appDir, "src/main/res/xml/file_paths.xml")
        assertTrue("file_paths.xml must exist", filePathsFile.exists())
        val pathsDoc = parseXml(filePathsFile)
        val rootChildren = (0 until pathsDoc.documentElement.childNodes.length)
            .map { pathsDoc.documentElement.childNodes.item(it) }
            .filterIsInstance<Element>()
        assertEquals("file_paths.xml must expose exactly 1 path entry", 1, rootChildren.size)
        val onlyEntry = rootChildren.single()
        assertEquals("cache-path", onlyEntry.tagName)
        assertEquals("updates", onlyEntry.getAttribute("name"))
        assertEquals("updates/", onlyEntry.getAttribute("path"))
    }

    @Test
    fun manifestDeclaresMinimalSafeWhitelistQueriesWithoutQueryAllPackages() {
        val appDir = resolveAppModuleDir()
        val doc = parseXml(File(appDir, "src/main/AndroidManifest.xml"))

        val permissionNodes = doc.getElementsByTagName("uses-permission")
        for (i in 0 until permissionNodes.length) {
            val elem = permissionNodes.item(i) as Element
            val permName = elem.getAttributeNS(ANDROID_NS, "name")
            val toolsNode = elem.getAttributeNS(TOOLS_NS, "node")
            assertFalse(
                "QUERY_ALL_PACKAGES is strictly forbidden",
                permName == "android.permission.QUERY_ALL_PACKAGES" && toolsNode != "remove"
            )
        }

        val queriesNodes = doc.getElementsByTagName("queries")
        assertTrue("Manifest must declare <queries> for Android 16/17 package visibility", queriesNodes.length == 1)

        val queriesElem = queriesNodes.item(0) as Element
        val actionNodes = queriesElem.getElementsByTagName("action")
        val queryActions = (0 until actionNodes.length)
            .map { (actionNodes.item(it) as Element).getAttributeNS(ANDROID_NS, "name") }
            .toSet()

        val expectedSafeWhitelistActions = setOf(
            "android.intent.action.DIAL",
            "android.intent.action.CALL_EMERGENCY",
            "android.intent.action.DISMISS_ALARM",
            "android.intent.action.SET_ALARM",
            "android.intent.action.SHOW_ALARMS"
        )
        assertEquals(
            "Manifest <queries> must contain the exact 5 safe whitelist intent actions",
            expectedSafeWhitelistActions,
            queryActions
        )
    }

    @Test
    fun manifestCompliesWithAndroid16And17AdaptiveAndPredictiveBackRules() {
        val appDir = resolveAppModuleDir()
        val manifestFile = File(appDir, "src/main/AndroidManifest.xml")

        val doc = parseXml(manifestFile)
        val appElem = doc.getElementsByTagName("application").item(0) as Element
        assertEquals("true", appElem.getAttributeNS(ANDROID_NS, "enableOnBackInvokedCallback"))
        assertEquals(
            "@xml/data_extraction_rules",
            appElem.getAttributeNS(ANDROID_NS, "dataExtractionRules")
        )
        assertFalse(
            "deprecated android:allowBackup should be replaced by android:dataExtractionRules on API 36+",
            appElem.hasAttributeNS(ANDROID_NS, "allowBackup")
        )
        val extractionRulesFile = File(appDir, "src/main/res/xml/data_extraction_rules.xml")
        assertTrue("data_extraction_rules.xml must exist", extractionRulesFile.exists())
        val rulesDoc = parseXml(extractionRulesFile)
        for (section in listOf("cloud-backup", "device-transfer")) {
            val sectionNodes = rulesDoc.getElementsByTagName(section)
            assertEquals("data_extraction_rules.xml must declare <$section>", 1, sectionNodes.length)
            val excludes = (sectionNodes.item(0) as Element).getElementsByTagName("exclude")
            val excludesRoot = (0 until excludes.length).any { idx ->
                val ex = excludes.item(idx) as Element
                ex.getAttribute("domain") == "root" && ex.getAttribute("path") == "."
            }
            assertTrue("<$section> must exclude root path '.' for offline privacy", excludesRoot)
        }
        assertFalse(
            "application must not disable resizeableActivity",
            appElem.getAttributeNS(ANDROID_NS, "resizeableActivity") == "false"
        )

        val activities = doc.getElementsByTagName("activity")
        for (i in 0 until activities.length) {
            val activity = activities.item(i) as Element
            val name = activity.getAttributeNS(ANDROID_NS, "name")
            assertFalse(
                "Activity $name must not hardcode android:screenOrientation",
                activity.hasAttributeNS(ANDROID_NS, "screenOrientation")
            )
            assertFalse(
                "Activity $name must not disable android:resizeableActivity",
                activity.getAttributeNS(ANDROID_NS, "resizeableActivity") == "false"
            )
        }
    }

    @Test
    fun manifestDeclaresBootCompletedAndScheduleAlarmReceiversProperly() {
        val appDir = resolveAppModuleDir()
        val doc = parseXml(File(appDir, "src/main/AndroidManifest.xml"))
        val receiverNodes = doc.getElementsByTagName("receiver")

        var bootReceiver: Element? = null
        var alarmReceiver: Element? = null
        for (i in 0 until receiverNodes.length) {
            val elem = receiverNodes.item(i) as Element
            when (elem.getAttributeNS(ANDROID_NS, "name")) {
                ".schedule.BootCompletedReceiver" -> bootReceiver = elem
                ".schedule.ScheduleAlarmReceiver" -> alarmReceiver = elem
            }
        }

        assertNotNull("ScheduleAlarmReceiver must be declared", alarmReceiver)
        assertEquals("false", alarmReceiver!!.getAttributeNS(ANDROID_NS, "exported"))

        assertNotNull("BootCompletedReceiver must be declared", bootReceiver)
        assertEquals("true", bootReceiver!!.getAttributeNS(ANDROID_NS, "exported"))
        assertEquals("false", bootReceiver.getAttributeNS(ANDROID_NS, "directBootAware"))

        val actionNodes = bootReceiver.getElementsByTagName("action")
        val actions = mutableSetOf<String>()
        for (i in 0 until actionNodes.length) {
            val actionElem = actionNodes.item(i) as Element
            actions += actionElem.getAttributeNS(ANDROID_NS, "name")
        }

        val requiredBootActions = setOf(
            "android.intent.action.BOOT_COMPLETED",
            "android.intent.action.MY_PACKAGE_REPLACED",
            "android.intent.action.TIME_SET",
            "android.intent.action.TIMEZONE_CHANGED"
        )
        for (action in requiredBootActions) {
            assertTrue("BootCompletedReceiver missing action: $action", action in actions)
        }
    }

    @Test
    fun buildGradleTargetsApi36MinimumAndTargetSdk() {
        val appDir = resolveAppModuleDir()
        val gradleText = File(appDir, "build.gradle.kts").readText()

        assertTrue("compileSdk must be 36", Regex("""compileSdk\s*=\s*36""").containsMatchIn(gradleText))
        assertTrue("minSdk must be 36", Regex("""minSdk\s*=\s*36""").containsMatchIn(gradleText))
        assertTrue("targetSdk must be 36", Regex("""targetSdk\s*=\s*36""").containsMatchIn(gradleText))
    }

    @Test
    fun buildGradleLocksApplicationIdVersionCode6AndVersionName140() {
        val appDir = resolveAppModuleDir()
        val gradleText = File(appDir, "build.gradle.kts").readText()

        assertTrue(
            "applicationId must be com.sleepenforcer.android",
            Regex("""applicationId\s*=\s*"com\.sleepenforcer\.android"""").containsMatchIn(gradleText)
        )
        assertTrue(
            "versionCode must be 6 for android-v1.4.0 in-place upgrade",
            Regex("""versionCode\s*=\s*6\b""").containsMatchIn(gradleText)
        )
        assertTrue(
            "versionName must be 1.4.0",
            Regex("""versionName\s*=\s*"1\.4\.0"""").containsMatchIn(gradleText)
        )
        assertFalse(
            "build.gradle.kts must never include camera-video (RECORD_AUDIO)",
            gradleText.contains("camera-video") || gradleText.contains("camera.video")
        )
        assertFalse(
            "build.gradle.kts must never include camera-extensions",
            gradleText.contains("camera-extensions") || gradleText.contains("camera.extensions")
        )
        assertFalse(
            "build.gradle.kts must never include GMS/ML Kit",
            gradleText.contains("play-services") || gradleText.contains("mlkit")
        )
    }

    @Test
    fun accessibilityConfigPreservesPrivacyAndEnablesKeyEventFiltering() {
        val appDir = resolveAppModuleDir()
        val configFile = File(appDir, "src/main/res/xml/accessibility_service_config.xml")
        assertTrue("accessibility_service_config.xml must exist", configFile.exists())

        val doc = parseXml(configFile)
        val root = doc.documentElement
        assertEquals("false", root.getAttributeNS(ANDROID_NS, "canRetrieveWindowContent"))
        assertEquals("true", root.getAttributeNS(ANDROID_NS, "canRequestFilterKeyEvents"))

        val flags = root.getAttributeNS(ANDROID_NS, "accessibilityFlags")
        assertTrue("accessibilityFlags must include flagRequestFilterKeyEvents", flags.contains("flagRequestFilterKeyEvents"))
    }

    @Test
    fun manifestDeclaresSpecialUseFgsAccessibilityServiceAndLockOverlayActivity() {
        val appDir = resolveAppModuleDir()
        val doc = parseXml(File(appDir, "src/main/AndroidManifest.xml"))

        // 驗證 LockOverlayActivity 與 SedentaryBreakOverlayActivity
        val activities = doc.getElementsByTagName("activity")
        var lockActivity: Element? = null
        var sedentaryActivity: Element? = null
        for (i in 0 until activities.length) {
            val elem = activities.item(i) as Element
            when (elem.getAttributeNS(ANDROID_NS, "name")) {
                ".guard.LockOverlayActivity" -> lockActivity = elem
                ".work.SedentaryBreakOverlayActivity" -> sedentaryActivity = elem
            }
        }
        assertNotNull("LockOverlayActivity must be declared", lockActivity)
        assertEquals("false", lockActivity!!.getAttributeNS(ANDROID_NS, "exported"))
        assertEquals("singleTask", lockActivity.getAttributeNS(ANDROID_NS, "launchMode"))
        assertEquals("true", lockActivity.getAttributeNS(ANDROID_NS, "excludeFromRecents"))
        assertFalse(
            "LockOverlayActivity must not hardcode screenOrientation",
            lockActivity.hasAttributeNS(ANDROID_NS, "screenOrientation")
        )

        assertNotNull("SedentaryBreakOverlayActivity must be declared", sedentaryActivity)
        assertEquals("false", sedentaryActivity!!.getAttributeNS(ANDROID_NS, "exported"))
        assertEquals("singleTask", sedentaryActivity.getAttributeNS(ANDROID_NS, "launchMode"))
        assertEquals("true", sedentaryActivity.getAttributeNS(ANDROID_NS, "excludeFromRecents"))
        assertFalse(
            "SedentaryBreakOverlayActivity must not hardcode screenOrientation",
            sedentaryActivity.hasAttributeNS(ANDROID_NS, "screenOrientation")
        )
        assertFalse(
            "SedentaryBreakOverlayActivity must not disable resizeableActivity",
            sedentaryActivity.getAttributeNS(ANDROID_NS, "resizeableActivity") == "false"
        )

        // 驗證 SleepGuardAccessibilityService 與 LockEnforcerService
        val services = doc.getElementsByTagName("service")
        var a11yService: Element? = null
        var fgsService: Element? = null
        for (i in 0 until services.length) {
            val elem = services.item(i) as Element
            when (elem.getAttributeNS(ANDROID_NS, "name")) {
                ".guard.SleepGuardAccessibilityService" -> a11yService = elem
                ".guard.LockEnforcerService" -> fgsService = elem
            }
        }

        assertNotNull("SleepGuardAccessibilityService must be declared", a11yService)
        assertEquals("true", a11yService!!.getAttributeNS(ANDROID_NS, "exported"))
        assertEquals(
            "android.permission.BIND_ACCESSIBILITY_SERVICE",
            a11yService.getAttributeNS(ANDROID_NS, "permission")
        )
        val metaNodes = a11yService.getElementsByTagName("meta-data")
        var hasA11yMeta = false
        for (i in 0 until metaNodes.length) {
            val meta = metaNodes.item(i) as Element
            if (meta.getAttributeNS(ANDROID_NS, "name") == "android.accessibilityservice" &&
                meta.getAttributeNS(ANDROID_NS, "resource") == "@xml/accessibility_service_config"
            ) {
                hasA11yMeta = true
            }
        }
        assertTrue("SleepGuardAccessibilityService must bind @xml/accessibility_service_config", hasA11yMeta)

        assertNotNull("LockEnforcerService must be declared", fgsService)
        assertEquals("false", fgsService!!.getAttributeNS(ANDROID_NS, "exported"))
        assertEquals("specialUse", fgsService.getAttributeNS(ANDROID_NS, "foregroundServiceType"))

        val propNodes = fgsService.getElementsByTagName("property")
        var hasSubtypeProperty = false
        for (i in 0 until propNodes.length) {
            val prop = propNodes.item(i) as Element
            if (prop.getAttributeNS(ANDROID_NS, "name") == "android.app.PROPERTY_SPECIAL_USE_FGS_SUBTYPE" &&
                prop.getAttributeNS(ANDROID_NS, "value").isNotBlank()
            ) {
                hasSubtypeProperty = true
            }
        }
        assertTrue(
            "LockEnforcerService must declare non-empty PROPERTY_SPECIAL_USE_FGS_SUBTYPE",
            hasSubtypeProperty
        )
    }

    @Test
    fun manifestDeclaresMainActivityAsAdaptiveLauncherWithoutOrientationLock() {
        val appDir = resolveAppModuleDir()
        val doc = parseXml(File(appDir, "src/main/AndroidManifest.xml"))

        val activities = doc.getElementsByTagName("activity")
        var mainActivity: Element? = null
        for (i in 0 until activities.length) {
            val elem = activities.item(i) as Element
            if (elem.getAttributeNS(ANDROID_NS, "name") == ".ui.MainActivity") {
                mainActivity = elem
            }
        }

        assertNotNull("MainActivity must be declared", mainActivity)
        assertEquals("true", mainActivity!!.getAttributeNS(ANDROID_NS, "exported"))
        assertEquals("adjustResize", mainActivity.getAttributeNS(ANDROID_NS, "windowSoftInputMode"))
        assertFalse(
            "MainActivity must not hardcode screenOrientation",
            mainActivity.hasAttributeNS(ANDROID_NS, "screenOrientation")
        )
        assertFalse(
            "MainActivity must not disable resizeableActivity",
            mainActivity.getAttributeNS(ANDROID_NS, "resizeableActivity") == "false"
        )

        val actionNodes = mainActivity.getElementsByTagName("action")
        val actions = (0 until actionNodes.length)
            .map { (actionNodes.item(it) as Element).getAttributeNS(ANDROID_NS, "name") }
            .toSet()
        val categoryNodes = mainActivity.getElementsByTagName("category")
        val categories = (0 until categoryNodes.length)
            .map { (categoryNodes.item(it) as Element).getAttributeNS(ANDROID_NS, "name") }
            .toSet()

        assertTrue("MainActivity must declare ACTION_MAIN", "android.intent.action.MAIN" in actions)
        assertTrue(
            "MainActivity must declare CATEGORY_LAUNCHER",
            "android.intent.category.LAUNCHER" in categories
        )
    }

    companion object {
        private const val ANDROID_NS = "http://schemas.android.com/apk/res/android"
        private const val TOOLS_NS = "http://schemas.android.com/tools"
    }
}
