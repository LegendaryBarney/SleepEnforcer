package com.sleepenforcer.android

import android.provider.Settings
import com.sleepenforcer.android.platform.PermissionChecker
import com.sleepenforcer.android.platform.PermissionId
import com.sleepenforcer.android.platform.PermissionSnapshot
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class PermissionSnapshotAndCheckerTest {

    @Test
    fun restrictedSettingsAppearsFirstImmediatelyBeforeAccessibility() {
        val snapshot = PermissionSnapshot(
            accessibilityGranted = false,
            overlayGranted = false,
            notificationGranted = false,
            exactAlarmGranted = false,
            batteryOptimizationIgnored = false
        )

        assertEquals(
            listOf(
                PermissionId.RESTRICTED_SETTINGS,
                PermissionId.ACCESSIBILITY,
                PermissionId.OVERLAY,
                PermissionId.NOTIFICATION,
                PermissionId.EXACT_ALARM,
                PermissionId.BATTERY_OPTIMIZATION
            ),
            snapshot.items.map { it.id }
        )
        assertEquals("無障礙守護服務（協助工具）", snapshot.items[1].title)
        assertTrue(snapshot.items[1].isRequired)
    }

    @Test
    fun restrictedSettingsReflectsAccessibilityStateAndExplainsSideloadSteps() {
        val disabledSnapshot = PermissionSnapshot(
            accessibilityGranted = false,
            overlayGranted = true,
            notificationGranted = true,
            exactAlarmGranted = true,
            batteryOptimizationIgnored = true
        )
        val disabledRestrictedItem = disabledSnapshot.items.first()
        assertEquals(PermissionId.RESTRICTED_SETTINGS, disabledRestrictedItem.id)
        assertFalse(disabledRestrictedItem.isRequired)
        assertFalse(disabledRestrictedItem.isGranted)
        assertTrue(disabledRestrictedItem.title.contains("允許受限設定"))
        assertTrue(disabledRestrictedItem.description.contains("應用程式資訊"))
        assertTrue(disabledRestrictedItem.description.contains("⋮"))
        assertTrue(disabledRestrictedItem.description.contains("協助工具"))
        assertTrue(disabledRestrictedItem.description.contains("允許受限設定"))

        val enabledSnapshot = PermissionSnapshot(
            accessibilityGranted = true,
            overlayGranted = false,
            notificationGranted = false,
            exactAlarmGranted = false,
            batteryOptimizationIgnored = false
        )
        val enabledRestrictedItem = enabledSnapshot.items.first()
        assertEquals(PermissionId.RESTRICTED_SETTINGS, enabledRestrictedItem.id)
        assertFalse(enabledRestrictedItem.isRequired)
        assertTrue(enabledRestrictedItem.isGranted)
    }

    @Test
    fun requiredCountsAndMissingItemsIgnoreRestrictedSettingsAndOptionalPermissions() {
        val missingAccessibilityOnly = PermissionSnapshot(
            accessibilityGranted = false,
            overlayGranted = true,
            notificationGranted = true,
            exactAlarmGranted = true,
            batteryOptimizationIgnored = true
        )
        assertFalse(missingAccessibilityOnly.hasAllRequiredPermissions)
        assertEquals(1, missingAccessibilityOnly.requiredReadyCount)
        assertEquals(2, missingAccessibilityOnly.requiredTotalCount)
        assertEquals(
            listOf(PermissionId.ACCESSIBILITY),
            missingAccessibilityOnly.missingRequiredItems().map { it.id }
        )

        val onlyRequiredGranted = PermissionSnapshot(
            accessibilityGranted = true,
            overlayGranted = true,
            notificationGranted = false,
            exactAlarmGranted = false,
            batteryOptimizationIgnored = false
        )
        assertTrue(onlyRequiredGranted.hasAllRequiredPermissions)
        assertEquals(2, onlyRequiredGranted.requiredReadyCount)
        assertEquals(2, onlyRequiredGranted.requiredTotalCount)
        assertTrue(onlyRequiredGranted.missingRequiredItems().isEmpty())
    }

    @Test
    fun intentSpecForMapsRestrictedSettingsAndAllPermissionIdsAccurately() {
        val packageName = "com.sleepenforcer.android"

        val restrictedSpec = PermissionChecker.intentSpecFor(
            id = PermissionId.RESTRICTED_SETTINGS,
            packageName = packageName
        )
        assertEquals(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, restrictedSpec.action)
        assertEquals("android.settings.APPLICATION_DETAILS_SETTINGS", restrictedSpec.action)
        assertEquals("package:$packageName", restrictedSpec.dataUri)
        assertTrue(restrictedSpec.extras.isEmpty())

        val otherCases = listOf(
            Triple(PermissionId.ACCESSIBILITY, Settings.ACTION_ACCESSIBILITY_SETTINGS, null),
            Triple(PermissionId.OVERLAY, Settings.ACTION_MANAGE_OVERLAY_PERMISSION, "package:$packageName"),
            Triple(PermissionId.EXACT_ALARM, Settings.ACTION_REQUEST_SCHEDULE_EXACT_ALARM, "package:$packageName"),
            Triple(
                PermissionId.BATTERY_OPTIMIZATION,
                Settings.ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS,
                "package:$packageName"
            )
        )
        otherCases.forEach { (id, expectedAction, expectedUri) ->
            val spec = PermissionChecker.intentSpecFor(id = id, packageName = packageName)
            assertTrue("Action for $id should not be blank", spec.action.isNotBlank())
            assertEquals(expectedAction, spec.action)
            assertEquals(expectedUri, spec.dataUri)
            assertTrue(spec.extras.isEmpty())
        }

        val notificationSpec = PermissionChecker.intentSpecFor(
            id = PermissionId.NOTIFICATION,
            packageName = packageName
        )
        assertTrue(notificationSpec.action.isNotBlank())
        assertEquals(Settings.ACTION_APP_NOTIFICATION_SETTINGS, notificationSpec.action)
        assertNull(notificationSpec.dataUri)
        assertEquals(packageName, notificationSpec.extras[Settings.EXTRA_APP_PACKAGE])
    }
}
