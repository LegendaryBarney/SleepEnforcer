package com.sleepenforcer.android

import android.app.Application
import com.sleepenforcer.android.engine.SleepEngineCoordinator
import com.sleepenforcer.android.guard.GuardEnforcementDelegate

/**
 * SleepEnforcer Android 應用程式入口。
 * 於 onCreate 初始化全域協調中樞、掛載雙層守護委派、建立通知通道並同步排程狀態。
 */
class SleepEnforcerApp : Application() {

    lateinit var coordinator: SleepEngineCoordinator
        private set

    override fun onCreate() {
        super.onCreate()
        coordinator = SleepEngineCoordinator.getInstance(this)
        coordinator.setEnforcementDelegate(GuardEnforcementDelegate(this))
        coordinator.initializeOnAppStart()
    }
}
