package com.sleepenforcer.android

import android.app.Application
import com.sleepenforcer.android.engine.SleepEngineCoordinator
import com.sleepenforcer.android.guard.GuardEnforcementDelegate
import com.sleepenforcer.android.update.ApkInstaller
import com.sleepenforcer.android.update.UpdateCoordinator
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
 * 同時獨立初始化自動更新協調器（核心守護對更新模組零反向依賴）。
 */
class SleepEnforcerApp : Application() {

    private val appScope = CoroutineScope(SupervisorJob() + Dispatchers.Default)

    lateinit var coordinator: SleepEngineCoordinator
        private set

    lateinit var updateCoordinator: UpdateCoordinator
        private set

    override fun onCreate() {
        super.onCreate()
        coordinator = SleepEngineCoordinator.getInstance(this)
        coordinator.setEnforcementDelegate(GuardEnforcementDelegate(this))
        coordinator.initializeOnAppStart()

        updateCoordinator = UpdateCoordinator.getInstance(this)
        updateCoordinator.setIsLockedProvider { coordinator.runtimeSnapshot.value.isLocked }

        val currentVersion = SemanticVersion.parse(BuildConfig.VERSION_NAME) ?: SemanticVersion(1, 2, 0)
        appScope.launch {
            runCatching { ApkInstaller.cleanupStaleFiles(this@SleepEnforcerApp, currentVersion) }
            runCatching { updateCoordinator.syncBackgroundSchedule() }
        }
        appScope.launch {
            coordinator.runtimeSnapshot
                .map { it.isLocked }
                .distinctUntilChanged()
                .collect { isLocked ->
                    runCatching { updateCoordinator.onLockStateChanged(isLocked) }
                }
        }
    }
}
