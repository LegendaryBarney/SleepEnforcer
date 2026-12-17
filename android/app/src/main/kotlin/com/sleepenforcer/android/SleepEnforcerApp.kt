package com.sleepenforcer.android

import android.app.Application

/**
 * SleepEnforcer Android 應用程式入口。
 * 後續由引擎協調層（T3+）於 onCreate 掛載通知通道與全域單例初始化。
 */
class SleepEnforcerApp : Application() {
    override fun onCreate() {
        super.onCreate()
    }
}
