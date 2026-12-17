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
    fun manifestStrictlyForbidsInternetAndDeclaresRequiredPermissionsOnly() {
        val appDir = resolveAppModuleDir()
        val manifestFile = File(appDir, "src/main/AndroidManifest.xml")
        assertTrue("AndroidManifest.xml must exist", manifestFile.exists())

        val doc = parseXml(manifestFile)
        val permissionNodes = doc.getElementsByTagName("uses-permission")
        val declaredPermissions = mutableSetOf<String>()
        for (i in 0 until permissionNodes.length) {
            val elem = permissionNodes.item(i) as Element
            declaredPermissions += elem.getAttributeNS(ANDROID_NS, "name")
        }

        // 100% 離線紅線
        assertFalse("INTERNET permission is strictly forbidden", "android.permission.INTERNET" in declaredPermissions)
        assertFalse(
            "ACCESS_NETWORK_STATE permission is strictly forbidden",
            "android.permission.ACCESS_NETWORK_STATE" in declaredPermissions
        )

        val expectedPermissions = setOf(
            "android.permission.SYSTEM_ALERT_WINDOW",
            "android.permission.POST_NOTIFICATIONS",
            "android.permission.FOREGROUND_SERVICE",
            "android.permission.FOREGROUND_SERVICE_SPECIAL_USE",
            "android.permission.RECEIVE_BOOT_COMPLETED",
            "android.permission.SCHEDULE_EXACT_ALARM",
            "android.permission.REQUEST_IGNORE_BATTERY_OPTIMIZATIONS",
            "android.permission.WAKE_LOCK"
        )
        for (perm in expectedPermissions) {
            assertTrue("Missing required permission: $perm", perm in declaredPermissions)
        }
    }

    @Test
    fun manifestCompliesWithAndroid16And17AdaptiveAndPredictiveBackRules() {
        val appDir = resolveAppModuleDir()
        val manifestFile = File(appDir, "src/main/AndroidManifest.xml")

        val doc = parseXml(manifestFile)
        val appElem = doc.getElementsByTagName("application").item(0) as Element
        assertEquals("true", appElem.getAttributeNS(ANDROID_NS, "enableOnBackInvokedCallback"))
        assertEquals("false", appElem.getAttributeNS(ANDROID_NS, "allowBackup"))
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

        // 驗證 LockOverlayActivity
        val activities = doc.getElementsByTagName("activity")
        var lockActivity: Element? = null
        for (i in 0 until activities.length) {
            val elem = activities.item(i) as Element
            if (elem.getAttributeNS(ANDROID_NS, "name") == ".guard.LockOverlayActivity") {
                lockActivity = elem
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
    }
}
