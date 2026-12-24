package com.sleepenforcer.android

import android.app.Application
import com.sleepenforcer.android.engine.SleepEngineCoordinator
import com.sleepenforcer.android.guard.GuardEnforcementDelegate
import com.sleepenforcer.android.sync.SyncCallbacks
import com.sleepenforcer.android.sync.SyncCoordinator
import com.sleepenforcer.android.update.ApkInstaller
import com.sleepenforcer.android.update.UpdateCoordinator
import com.sleepenforcer.android.work.WorkGuardCoordinator
import com.sleepenforcer.domain.update.SemanticVersion
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch

/**
 * SleepEnforcer Android 應用程式入口。
 * 於 onCreate 初始化全域協調中樞、掛載雙層守護委派、建立通知通道並同步排程狀態；
 * 同時初始化自動更新協調器、亮屏護眼／工作久坐協調器與區網加密同步協調器
 * （核心睡眠守護對更新與同步模組零反向硬依賴）。
 */
class SleepEnforcerApp : Application() {

    private val appScope = CoroutineScope(SupervisorJob() + Dispatchers.Default)

    lateinit var coordinator: SleepEngineCoordinator
        private set

    lateinit var updateCoordinator: UpdateCoordinator
        private set

    lateinit var workGuardCoordinator: WorkGuardCoordinator
        private set

    lateinit var syncCoordinator: SyncCoordinator
        private set

    override fun onCreate() {
        super.onCreate()
        coordinator = SleepEngineCoordinator.getInstance(this)
        coordinator.setEnforcementDelegate(GuardEnforcementDelegate(this))
        coordinator.initializeOnAppStart()

        workGuardCoordinator = WorkGuardCoordinator.getInstance(this)
        syncCoordinator = SyncCoordinator.getInstance(this)

        syncCoordinator.setCallbacks(
            SyncCallbacks(
                currentSleepSettings = { coordinator.settingsRepository.getCurrentSettings() },
                currentWorkSettings = { workGuardCoordinator.getCurrentSettings() },
                activeScheduledLockEndMs = { coordinator.getActiveScheduledLockEndEpochMs() },
                onApplySyncedSleepSettings = { syncedSleep ->
                    coordinator.applySyncedSettings(syncedSleep)
                },
                onApplySyncedWorkSettings = { syncedWork ->
                    workGuardCoordinator.applySyncedSettings(syncedWork)
                },
                onRemoteActivityReset = { reason ->
                    workGuardCoordinator.applyRemoteActivityReset(reason)
                },
                onAlignedLockEndChanged = { endMs ->
                    coordinator.applyAlignedLockEndEpochMs(endMs)
                }
            )
        )

        workGuardCoordinator.setSyncListeners(
            onLocalSettingsChanged = {
                syncCoordinator.notifyLocalSettingsChanged(workChanged = true)
            },
            onLocalActivityMove = { reason ->
                syncCoordinator.notifyLocalActivityReset(reason)
            }
        )

        coordinator.setOnUserSettingsSavedListener { nightChanged, audioChanged, _ ->
            syncCoordinator.notifyLocalSettingsChanged(
                sleepChangedNight = nightChanged,
                sleepChangedAudio = audioChanged
            )
        }

        coordinator.setSyncHooks(
            onScheduledLockChanged = { isScheduled, isTest, endMs, message, windowRange ->
                // 雙重護欄：TestLock 絕不廣播 LockAlign
                if (isScheduled && !isTest) {
                    syncCoordinator.notifyNightLockStateChanged(
                        isScheduledLock = true,
                        isTestLock = false,
                        activeLockEndEpochMs = endMs,
                        reminderMessage = message,
                        windowRange = windowRange
                    )
                }
            },
            onScheduledLockEnded = { activeEndMs ->
                syncCoordinator.applyDeferredNightIfReady(activeEndMs)
            }
        )

        updateCoordinator = UpdateCoordinator.getInstance(this)
        updateCoordinator.setIsLockedProvider { coordinator.runtimeSnapshot.value.isLocked }

        val currentVersion = SemanticVersion.parse(BuildConfig.VERSION_NAME) ?: SemanticVersion(1, 4, 0)
        appScope.launch {
            runCatching { workGuardCoordinator.initialize() }
            runCatching { syncCoordinator.initialize() }
            runCatching { ApkInstaller.cleanupStaleFiles(this@SleepEnforcerApp, currentVersion) }
            runCatching { updateCoordinator.syncBackgroundSchedule() }
        }
        appScope.launch {
            coordinator.runtimeSnapshot
                .map { it.isLocked }
                .distinctUntilChanged()
                .collect { isLocked ->
                    runCatching { updateCoordinator.onLockStateChanged(isLocked) }
                    runCatching { workGuardCoordinator.onNightLockStateChanged(isLocked) }
                }
        }
    }
}
