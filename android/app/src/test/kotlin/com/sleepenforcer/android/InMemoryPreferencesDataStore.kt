package com.sleepenforcer.android

import androidx.datastore.core.DataStore
import androidx.datastore.preferences.core.Preferences
import androidx.datastore.preferences.core.emptyPreferences
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock

/**
 * 純記憶體 DataStore<Preferences> 測試替身。
 * 規避 Jetpack DataStore FileStorageConnection 在 Windows NTFS 上第二次 edit() 呼叫 File.renameTo() 無法覆蓋既有檔之限制，
 * 同時完整走過 SettingsRepository 的所有 Preference key 讀寫、清空與正規化邏輯。
 */
internal class InMemoryPreferencesDataStore(
    initial: Preferences = emptyPreferences()
) : DataStore<Preferences> {

    private val mutex = Mutex()
    private val state = MutableStateFlow(initial)

    override val data: Flow<Preferences> = state

    override suspend fun updateData(
        transform: suspend (t: Preferences) -> Preferences
    ): Preferences {
        return mutex.withLock {
            val updated = transform(state.value)
            state.value = updated
            updated
        }
    }
}
