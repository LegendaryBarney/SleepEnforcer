# R-20261217-android-mvp：SleepEnforcer Android 版 MVP 技術設計文件

> 關聯需求：[requirements.md](requirements.md)（任務 #3）  
> 角色：系統架構師（Architect）　　狀態：**定稿待實作**　　最後更新：2026-12-17

---

## 1. 設計目標與核心原則

本設計針對 **SleepEnforcer Android 版 MVP（手機獨立排程強制睡眠守護）** 制定完整技術藍圖，確保：

1. **對齊既有 Windows 體驗與規則**：預設排程（`01:30` 開始、持續 `60` 分鐘）、跨午夜與依起始日星期判定、預警通知（`0 / 5 / 10 / 15` 分鐘＋最後 1 分鐘二次提醒）、標語上限 `40` 字正規化與 `10 / 15 / 30` 秒安全測試完全對齊 Windows 版 `AppSettings.cs`、`SchedulePolicy.cs` 與 `SleepEnforcerAppContext.cs`。
2. **原生合規 Android 16（API 36）與 Android 17（API 37）**：`minSdk = 36`，不背負舊版相容包袱，全面遵守 Edge-to-Edge、Predictive Back、Large-Screen 自適應、`specialUse` 前景服務規範與 `BOOT_COMPLETED` 啟動限制。
3. **100% 離線與最小權限**：不申請 `INTERNET`、`ACCESS_NETWORK_STATE`、聯絡人、定位或通話紀錄等個資權限，所有資料僅存本機。
4. **絕不卡死（反目標第一紅線）**：三層獨立到期看門狗確保時間一到 ≤ 1 秒內自動歸還控制權；安全底線白名單確保來電、緊急撥號與系統鬧鐘永不被黑屏阻擋。
5. **零改動既有 Windows 專案**：所有 Android 程式碼、Gradle 建置檔與測試完整隔離於 `android/` 子目錄，絕不修改 `src/`、`tests/`、`build.ps1`、`test.ps1`。

---

## 2. 系統架構與目錄結構

### 2.1 整體分層架構

採 **Gradle 雙模組清晰分層**：
- **`:core-domain`（純 Kotlin JVM 模組）**：零 Android Framework 依賴，只使用 Kotlin 標準函式庫與 `java.time.*`，承載全部排程演算法、設定正規化、預警去重追蹤、核心狀態機與安全白名單判定邏輯。可透過 `./gradlew :core-domain:test` 在 2 秒內完成全量自動化單元測試。
- **`:app`（Android Application 模組）**：負責 Jetpack Compose Material 3 UI、DataStore 持久化、AlarmManager 精準排程、WorkManager 恢復、雙層全螢幕黑屏鎖定（`SleepGuardAccessibilityService` + `OverlayShieldController` + `LockEnforcerService` + `LockOverlayActivity`）與系統權限檢核中心。

```mermaid
flowchart TB
    subgraph UI["UI 層 (:app / ui)"]
        MainAct["MainActivity (Compose M3)<br/>狀態面板 / 權限中心 / 排程設定 / 安全測試"]
        LockAct["LockOverlayActivity<br/>沉浸式全螢幕黑屏 + Predictive Back 攔截"]
    end

    subgraph Platform["Android 平台守護層 (:app / platform & guard)"]
        Coord["SleepEngineCoordinator<br/>(Singleton 狀態流與協調中樞)"]
        A11y["SleepGuardAccessibilityService<br/>系統自啟 / 前景偵測 / 1秒防切出 / 主覆蓋層"]
        FGS["LockEnforcerService (specialUse FGS)<br/>每秒倒數 / 常駐通知 / 備援覆蓋層"]
        Shield["OverlayShieldController<br/>TYPE_ACCESSIBILITY_OVERLAY 優先 /<br/>TYPE_APPLICATION_OVERLAY 備援"]
        Alarm["ScheduleAlarmScheduler &<br/>ScheduleAlarmReceiver (AlarmManager)"]
        Boot["BootCompletedReceiver &<br/>BootRecoveryWorker (Expedited WorkManager)"]
        Notif["NotificationHelper<br/>睡前預警 & 最後 1 分鐘 & 鎖定通知"]
        Perm["PermissionChecker<br/>5 項權限即時檢核與設定頁 Intent"]
        Repo["SettingsRepository<br/>(DataStore Preferences)"]
    end

    subgraph Domain["純領域層 (:core-domain / Pure JVM Kotlin)"]
        Settings["SleepSettings + sanitize()"]
        Policy["SchedulePolicy (跨午夜/星期/剩餘/下次)"]
        SM["SleepStateMachine + WarningTracker"]
        WL["SafetyWhitelistPolicy (來電/緊急/鬧鐘)"]
        Fmt["CountdownFormatter (HH:MM:SS)"]
    end

    MainAct --> Coord
    MainAct --> Perm
    Coord --> Repo
    Coord --> Alarm
    Coord --> Notif
    Coord --> FGS
    Coord --> A11y
    Coord --> SM
    A11y --> Shield
    A11y --> LockAct
    A11y --> WL
    FGS --> Shield
    FGS --> LockAct
    Alarm --> Coord
    Boot --> Coord
    SM --> Policy
    SM --> Settings
    LockAct --> Fmt
    Shield --> Fmt
```

### 2.2 專案目錄結構

```text
SleepEnforcer/
├── src/                                    # 【禁止修改】既有 Windows C# 專案
├── tests/                                  # 【禁止修改】既有 Windows 測試
├── build.ps1                               # 【禁止修改】
├── test.ps1                                # 【禁止修改】
└── android/                                # 【新增】獨立 Android Gradle Kotlin DSL 專案
    ├── gradle/
    │   ├── libs.versions.toml              # 集中管理 AGP / Kotlin / Compose / Test 版本
    │   └── wrapper/
    │       ├── gradle-wrapper.jar
    │       └── gradle-wrapper.properties
    ├── gradlew
    ├── gradlew.bat
    ├── settings.gradle.kts                 # include(":core-domain", ":app")
    ├── build.gradle.kts                    # 根專案外掛宣告
    ├── gradle.properties                   # JVM 記憶體、Kotlin/Compose 編譯旗標
    ├── core-domain/                        # 純 Kotlin JVM 模組（零 Android 依賴）
    │   ├── build.gradle.kts
    │   └── src/
    │       ├── main/kotlin/com/sleepenforcer/domain/
    │       │   ├── SleepSettings.kt
    │       │   ├── SchedulePolicy.kt
    │       │   ├── CountdownFormatter.kt
    │       │   ├── WarningTracker.kt
    │       │   ├── SleepStateMachine.kt
    │       │   └── SafetyWhitelistPolicy.kt
    │       └── test/kotlin/com/sleepenforcer/domain/
    │           ├── SleepSettingsTest.kt
    │           ├── SchedulePolicyTest.kt
    │           ├── CountdownFormatterTest.kt
    │           ├── WarningTrackerTest.kt
    │           ├── SleepStateMachineTest.kt
    │           └── SafetyWhitelistPolicyTest.kt
    └── app/                                # Android Application 模組
        ├── build.gradle.kts
        └── src/
            ├── main/
            │   ├── AndroidManifest.xml
            │   ├── res/
            │   │   ├── xml/
            │   │   │   └── accessibility_service_config.xml
            │   │   ├── values/
            │   │   │   ├── strings.xml
            │   │   │   └── themes.xml
            │   │   └── drawable/ / mipmap-*/
            │   └── kotlin/com/sleepenforcer/android/
            │       ├── SleepEnforcerApp.kt
            │       ├── data/
            │       │   └── SettingsRepository.kt
            │       ├── engine/
            │       │   ├── SleepEngineCoordinator.kt
            │       │   └── LockRuntimeSnapshot.kt
            │       ├── guard/
            │       │   ├── SleepGuardAccessibilityService.kt
            │       │   ├── LockEnforcerService.kt
            │       │   ├── OverlayShieldController.kt
            │       │   ├── DynamicWhitelistResolver.kt
            │       │   └── LockOverlayActivity.kt
            │       ├── schedule/
            │       │   ├── ScheduleAlarmScheduler.kt
            │       │   ├── ScheduleAlarmReceiver.kt
            │       │   ├── BootCompletedReceiver.kt
            │       │   └── BootRecoveryWorker.kt
            │       ├── platform/
            │       │   ├── NotificationHelper.kt
            │       │   └── PermissionChecker.kt
            │       └── ui/
            │           ├── MainActivity.kt
            │           ├── MainViewModel.kt
            │           ├── theme/
            │           │   └── SleepTheme.kt
            │           └── components/
            │               ├── StatusHeroCard.kt
            │               ├── PermissionCenterCard.kt
            │               ├── ScheduleConfigCard.kt
            │               ├── SafeTestCard.kt
            │               └── LockScreenContent.kt
            └── test/kotlin/com/sleepenforcer/android/
                ├── SettingsRepositoryTest.kt
                ├── ManifestComplianceTest.kt
                └── MainViewModelTest.kt
```

---

## 3. Android 16（API 36）＋ Android 17（API 37）合規與建置規範

### 3.1 SDK 與工具鏈策略

| 項目 | 規格 | 說明 |
|---|---|---|
| `minSdk` | `36` | Android 16 起跳，無須保留 API 35 以下歷史分支 |
| `compileSdk` | `36` | 對應本機安裝 Android SDK Platform 36；程式碼零 deprecated API，未來升 `37` 僅改數值 |
| `targetSdk` | `36` | 完全遵守 Android 16 強制行為並預先合規 Android 17 Large-Screen 規範 |
| JDK | **JDK 21** | AGP 8.10+ / Gradle 8.13+ 推薦版本 |
| Gradle / AGP | Gradle `8.13+` / AGP `8.10.x`（或最新穩定 8.11+） | 支援 API 36 與 Kotlin 2.1.x |
| Kotlin / UI | Kotlin `2.1.x` + Jetpack Compose BOM (`2025.05+`) + Material 3 | 宣告式深色護眼 UI |
| 持久化 / 排程 | `androidx.datastore:datastore-preferences`、`androidx.work:work-runtime-ktx` | 原子非同步儲存與 Expedited 背景恢復 |
| 產出 APK | `app/build/outputs/apk/debug/app-debug.apk` 與可簽章 `release` APK | 側載安裝即可使用，不上架 Play Store |

> **環境盤點備註**：架構盤點時已確認目前開發機尚未預裝 JDK 21 與 Android SDK 36（`java`、`ANDROID_HOME`、`%LOCALAPPDATA%\Android\Sdk` 皆不存在）。實作前須先執行獨立的「工具鏈建置子任務」安裝 JDK 21 與 Android Command-line Tools（含 `platforms;android-36`、`build-tools;36.0.0`、`platform-tools`）。

### 3.2 權限宣告與完全離線合規

`AndroidManifest.xml` **嚴格禁止**宣告 `android.permission.INTERNET` 或 `android.permission.ACCESS_NETWORK_STATE`。僅宣告以下必要標準權限：

| 權限 / 宣告 | 用途 | 授權方式 |
|---|---|---|
| `android.permission.SYSTEM_ALERT_WINDOW` | 備援全螢幕覆蓋視窗與合法背景啟動 FGS | 使用者於系統設定手動開啟 |
| `android.permission.POST_NOTIFICATIONS` | 睡前預警、最後 1 分鐘提醒、鎖定常駐通知 | 執行期權限請求 |
| `android.permission.FOREGROUND_SERVICE` | 執行前景守護服務 | 安裝期權限 |
| `android.permission.FOREGROUND_SERVICE_SPECIAL_USE` | Android 14/16+ `specialUse` FGS 專屬權限 | 安裝期權限 |
| `android.permission.RECEIVE_BOOT_COMPLETED` | 跨重開機恢復排程與鎖定狀態 | 安裝期權限 |
| `android.permission.SCHEDULE_EXACT_ALARM` | 精準於鎖定開始與預警時刻觸發 | 使用者於「鬧鐘與提醒」開啟 |
| `android.permission.REQUEST_IGNORE_BATTERY_OPTIMIZATIONS` | 引導使用者將 App 排除電池最佳化避免被殺 | 使用者點擊對話框允許 |
| `android.permission.WAKE_LOCK` | AlarmReceiver 喚醒瞬間短暫持鎖完成排程交接 | 安裝期權限 |
| `BIND_ACCESSIBILITY_SERVICE`（宣告於 `<service>`） | 系統自啟、1 秒防切出偵測、主覆蓋層 | 使用者於無障礙設定啟用 |

### 3.3 強制 Edge-to-Edge 與 Insets 處理（API 36+）

Android 16 強制全螢幕 Edge-to-Edge 且不允許 opt-out：
- **`MainActivity`**：
  - 於 `onCreate` 在 `setContent` 之前呼叫 `enableEdgeToEdge(statusBarStyle = SystemBarStyle.dark(Color.TRANSPARENT), navigationBarStyle = SystemBarStyle.dark(Color.TRANSPARENT))`。
  - 使用 Material 3 `Scaffold(contentWindowInsets = WindowInsets.safeDrawing)`，所有頂部標題、底部按鈕與表單輸入皆正確避開狀態列、手勢導覽列與螢幕挖孔（Cutout）。
- **`LockOverlayActivity` 與 `OverlayShieldController`**：
  - 呼叫 `enableEdgeToEdge()`，並設定 `window.attributes.layoutInDisplayCutoutMode = WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_ALWAYS` 確保黑屏覆蓋至螢幕極限邊緣不漏光。
  - 使用 `WindowInsetsControllerCompat(window, window.decorView)` 呼叫 `hide(WindowInsetsCompat.Type.systemBars())` 並設定 `systemBarsBehavior = BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE`。
  - 內容區塊仍使用 `Modifier.safeDrawingPadding()` 確保標語與倒數數字不會被鏡頭挖孔遮住。

### 3.4 強制 Predictive Back 攔截設計（API 36+）

Android 16 強制啟用預測性返回（Predictive Back），傳統 `onBackPressed()` 已被系統繞過或失效。鎖屏期間採 **三層返回攔截**：
1. **`LockOverlayActivity` 原生層**：註冊 `onBackInvokedDispatcher.registerOnBackInvokedCallback(OnBackInvokedDispatcher.PRIORITY_OVERLAY) { /* 鎖定期間吞掉返回手勢 */ }`，且在解鎖釋放前 unregister 避免洩漏。
2. **`LockOverlayActivity` AndroidX 層**：同時註冊 `onBackPressedDispatcher.addCallback(this, object : OnBackPressedCallback(true) { override fun handleOnBackPressed() { /* 鎖定期間不關閉 */ } })`，雙重保護 Compose `BackHandler`。
3. **`OverlayShieldController` 與 `SleepGuardAccessibilityService` 層**：
   - 全螢幕覆蓋視窗可接收焦點並覆寫 `dispatchKeyEvent` 攔截 `KEYCODE_BACK`。
   - `SleepGuardAccessibilityService` 宣告 `flagRequestFilterKeyEvents`，於 `onKeyEvent()` 在鎖定且非白名單狀態下攔截 `KEYCODE_BACK` 與 `KEYCODE_APP_SWITCH`。
   - 即便使用者滑動系統邊緣手勢觸發 Home 或 Recents，AccessibilityService 亦會在 `TYPE_WINDOW_STATE_CHANGED` 觸發後 ≤ 300ms 內拉回鎖屏並維持覆蓋層。

### 3.5 Android 17 Large-Screen / 摺疊機自適應合規

Android 17 強化大螢幕與摺疊機無限制調整視窗規範：
- `AndroidManifest.xml` 中所有 Activity **嚴禁**寫死 `android:screenOrientation="portrait"` 或 `android:resizeableActivity="false"`。
- `MainScreen` 外層使用 `Box(Modifier.fillMaxSize(), contentAlignment = Alignment.TopCenter)` 搭配內容欄 `Modifier.widthIn(max = 600.dp).fillMaxWidth()` 與垂直捲動，確保在手機直向、橫向、平板及摺疊機展開態皆版面協調不拉伸變形。
- `LockScreenContent` 採置中自適應彈性排版，直橫向或摺疊態切換時即時重排且不中斷鎖定倒數。

### 3.6 `specialUse` 前景服務與 `BOOT_COMPLETED` 安全啟動策略

Android 15/16/17 禁止在 `BOOT_COMPLETED` 直接呼叫 `startForegroundService()`（會拋出 `ForegroundServiceStartNotAllowedException`），且對背景啟動 FGS 有嚴格豁免條件。本設計明確規範：

1. **`AndroidManifest.xml` 宣告 `LockEnforcerService`**：
   ```xml
   <service
       android:name=".guard.LockEnforcerService"
       android:exported="false"
       android:foregroundServiceType="specialUse">
       <property
           android:name="android.app.PROPERTY_SPECIAL_USE_FGS_SUBTYPE"
           android:value="Enforces user-configured bedtime screen lock countdown and displays lock status notification during active sleep windows." />
   </service>
   ```
   啟動前景時明確傳入 `ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE`。

2. **重開機安全啟動路徑（零 `ForegroundServiceStartNotAllowedException` 閃退）**：
   - `BootCompletedReceiver` **絕不直接呼叫 `startForegroundService()`**。
   - 重開機解鎖後，**雙軌並行恢復**：
     - **主軌道（系統綁定無障礙自啟）**：Android 系統於開機解鎖後自動綁定並啟動已授權的 `SleepGuardAccessibilityService`（呼叫 `onServiceConnected()`）。服務內建自檢邏輯立即讀取 `SettingsRepository` 並評估 `SchedulePolicy`；若當前處於有效鎖定時段，**無需 FGS 即可立即透過 `TYPE_ACCESSIBILITY_OVERLAY` 顯示全螢幕黑屏鎖定**，完全規避 `BOOT_COMPLETED` FGS 限制！
     - **副軌道（排程重建與備援）**：`BootCompletedReceiver` 派發 `OneTimeWorkRequest`（`setExpedited(OutOfQuotaPolicy.RUN_AS_NON_EXPEDITED_WORK_REQUEST)`）執行 `BootRecoveryWorker`，重新註冊 `AlarmManager` 精準鬧鐘並通知 `SleepEngineCoordinator` 同步最新狀態。
   - **安全降級啟動 FGS**：`SleepEngineCoordinator` 在呼叫 `ContextCompat.startForegroundService()` 時，一律以 `try / catch (e: ForegroundServiceStartNotAllowedException)`（及一般 `IllegalStateException`）保護；若被系統暫時拒絕，記錄狀態並**安全降級由 `SleepGuardAccessibilityService` 獨立完成全螢幕覆蓋、防切出與每秒倒數直到準時結束**，絕不閃退。

---

## 4. 核心純領域層設計（`:core-domain`）

所有領域類別皆位於 `com.sleepenforcer.domain`，僅依賴 Kotlin stdlib 與 `java.time.*`，確保 100% 決定性（可注入 `Clock` 或傳入 `LocalDateTime` / `Instant`）且高速可測。

### 4.1 `SleepSettings`（對齊 Windows `AppSettings.cs`）

```kotlin
data class SleepSettings(
    val scheduleEnabled: Boolean = true,
    val startHour: Int = DEFAULT_START_HOUR,            // 1
    val startMinute: Int = DEFAULT_START_MINUTE,        // 30
    val durationMinutes: Int = DEFAULT_DURATION_MINUTES,// 60
    val enabledDays: Set<DayOfWeek> = DayOfWeek.entries.toSet(),
    val preWarningMinutes: Int = DEFAULT_PRE_WARNING_MINUTES, // 5
    val reminderMessage: String = DEFAULT_REMINDER_MESSAGE    // "該去睡覺了"
) {
    companion object {
        const val DEFAULT_START_HOUR = 1
        const val DEFAULT_START_MINUTE = 30
        const val DEFAULT_DURATION_MINUTES = 60
        const val MIN_DURATION_MINUTES = 5
        const val MAX_DURATION_MINUTES = 480
        const val DEFAULT_PRE_WARNING_MINUTES = 5
        const val MAX_PRE_WARNING_MINUTES = 60
        const val MAX_REMINDER_LENGTH = 40
        const val DEFAULT_REMINDER_MESSAGE = "該去睡覺了"
        val DURATION_PRESETS = listOf(30, 60, 90, 120)
        val PRE_WARNING_OPTIONS = listOf(0, 5, 10, 15)
        val TEST_DURATION_OPTIONS_SECONDS = listOf(10, 15, 30)
        const val MIN_TEST_SECONDS = 5
        const val MAX_TEST_SECONDS = 60
        val WEEKDAYS: Set<DayOfWeek> = setOf(
            DayOfWeek.MONDAY, DayOfWeek.TUESDAY, DayOfWeek.WEDNESDAY,
            DayOfWeek.THURSDAY, DayOfWeek.FRIDAY
        )
        val EVERY_DAY: Set<DayOfWeek> = DayOfWeek.entries.toSet()
    }

    fun sanitized(): SleepSettings
    fun toSchedulePolicy(): SchedulePolicy
    fun formatWindowRange(): String // 例："01:30 – 02:30"、"23:30 – 01:00"
}
```

**`sanitized()` 正規化規則（與 Windows `AppSettings.Sanitize()` 逐條對齊）**：
- `startHour !in 0..23` → 重置為 `1`。
- `startMinute !in 0..59` → 重置為 `30`。
- `durationMinutes` 夾限至 `5..480`（`coerceIn(5, 480)`）。
- `preWarningMinutes !in 0..60` → 重置為 `5`。
- `reminderMessage`：若 `isBlank()` → `"該去睡覺了"`；否則 `trim().take(40)`。
- `enabledDays`：保留空集合（不可自動填滿，以便明確呈現「尚未勾選任何星期」並避免誤鎖）。

### 4.2 `SchedulePolicy`（對齊 Windows `SchedulePolicy.cs`）

```kotlin
class SchedulePolicy(
    val lockStartTime: LocalTime = LocalTime.of(1, 30),
    val lockDuration: Duration = Duration.ofMinutes(60),
    val enabledDays: Set<DayOfWeek> = DayOfWeek.entries.toSet(),
    val isEnabled: Boolean = true
) {
    // 建構驗證：lockDuration 必須 > 0 且 < 24 小時
    fun isDayEnabled(dayOfWeek: DayOfWeek): Boolean
    fun hasAnyEnabledDay(): Boolean
    fun isWithinLockWindow(localNow: LocalDateTime): Boolean
    fun getRemainingLockDuration(localNow: LocalDateTime): Duration
    fun getActiveWindowEnd(localNow: LocalDateTime): LocalDateTime?
    fun getNextLockStart(localNow: LocalDateTime): LocalDateTime?
    fun getTimeUntilNextLock(localNow: LocalDateTime): Duration?
}
```

**核心演算法重點**：
1. `getRemainingLockDuration(localNow)`：
   - 若 `!isEnabled`，回傳 `Duration.ZERO`。
   - 計算今日起始窗：`todayStart = localNow.toLocalDate().atTime(lockStartTime)`，`todayEnd = todayStart.plus(lockDuration)`。若 `isDayEnabled(todayStart.dayOfWeek) && !localNow.isBefore(todayStart) && localNow.isBefore(todayEnd)`，回傳 `Duration.between(localNow, todayEnd)`。
   - 計算昨日跨午夜起始窗：`yesterdayStart = todayStart.minusDays(1)`，`yesterdayEnd = yesterdayStart.plus(lockDuration)`。若 `isDayEnabled(yesterdayStart.dayOfWeek) && !localNow.isBefore(yesterdayStart) && localNow.isBefore(yesterdayEnd)`，回傳 `Duration.between(localNow, yesterdayEnd)`。
   - 否則回傳 `Duration.ZERO`。
2. `getNextLockStart(localNow)`：
   - 若 `!isEnabled || !hasAnyEnabledDay()` 回傳 `null`。
   - 若 `isWithinLockWindow(localNow)` 回傳 `localNow`。
   - 以 `dayOffset in 0..7` 遞增計算 `candidate = localNow.toLocalDate().plusDays(dayOffset).atTime(lockStartTime)`，回傳第一個 `candidate.isAfter(localNow) && isDayEnabled(candidate.dayOfWeek)`。
3. **重開機與時間變更天然強韌**：全程依 wall-clock `LocalDateTime` 計算，不靠累加計數器。

### 4.3 `CountdownFormatter`

- `formatHms(remaining: Duration): String`：
  - 若 `remaining <= Duration.ZERO` 回傳 `"00:00:00"`。
  - 以 `ceil(remaining.toMillis() / 1000.0)` 向上進位秒數（避免剩餘 0.4 秒就顯示 `00:00:00`），格式化為 `HH:MM:SS`（例如 `00:59:59`、`01:30:00`、`00:00:10`）。
- `formatUntilNext(until: Duration): String`：
  - 若 `< 1 分鐘`：`"不到 1 分鐘"`。
  - 否則格式化為 `"%d 小時 %d 分"`（若小時為 0 則顯示 `"%d 分鐘"`）。

### 4.4 `WarningTracker`（防重複轟炸預警判定器）

```kotlin
enum class WarningKind { PRIMARY, FINAL_ONE_MINUTE }

data class WarningEvent(
    val kind: WarningKind,
    val targetLockStart: LocalDateTime,
    val remainingMinutes: Int
)

class WarningTracker {
    fun evaluate(
        settings: SleepSettings,
        policy: SchedulePolicy,
        localNow: LocalDateTime
    ): WarningEvent?
    fun reset()
}
```

**規則（完整對齊 Windows `CheckPreLockNotifications` 與需求故事 2）**：
1. 若 `!settings.scheduleEnabled || settings.preWarningMinutes <= 0` → 回傳 `null`（關閉預警時連最後 1 分鐘也不發）。
2. 若已在鎖定窗內或 `nextStart == null` → 回傳 `null`。
3. `until = Duration.between(localNow, nextStart)`：
   - **主預警**：`until <= Duration.ofMinutes(settings.preWarningMinutes.toLong()) && until > Duration.ofMinutes(1)` 且 `lastPrimarySentFor != nextStart` → 記錄 `lastPrimarySentFor = nextStart`，發出 `WarningEvent(PRIMARY, nextStart, ceil(until.seconds / 60.0))`。
   - **最後 1 分鐘提醒**：`until <= Duration.ofSeconds(60) && until > Duration.ofSeconds(5)` 且 `lastOneMinuteSentFor != nextStart` → 記錄 `lastOneMinuteSentFor = nextStart`，發出 `WarningEvent(FINAL_ONE_MINUTE, nextStart, 1)`。
4. 每次使用者儲存新設定時呼叫 `reset()`。

### 4.5 `SleepStateMachine`（核心狀態機）

```mermaid
stateDiagram-v2
    [*] --> Standby
    Standby --> Paused : scheduleEnabled == false
    Standby --> NoDaysSelected : enabledDays.isEmpty()
    Paused --> Standby : scheduleEnabled == true
    NoDaysSelected --> Standby : enabledDays.isNotEmpty()

    Standby --> PreWarning : 進入預警分鐘內
    PreWarning --> ScheduledLock : localNow 進入鎖定窗
    Standby --> ScheduledLock : localNow 進入鎖定窗 / 重開機恢復
    ScheduledLock --> Standby : localNow >= windowEnd (<=1s 自動釋放)

    Standby --> TestLock : 使用者確認測試 (10/15/30s, 上限60s)
    Paused --> TestLock : 使用者確認測試
    NoDaysSelected --> TestLock : 使用者確認測試
    PreWarning --> TestLock : 使用者確認測試
    TestLock --> Standby : testEndInstant 到達 & 不在正式窗 (觸發 TestCompleted)
    TestLock --> ScheduledLock : testEndInstant 到達 & 已進入正式窗
```

狀態資料模型（密封介面）：
```kotlin
sealed interface SleepGuardState {
    val isLocked: Boolean
    val isTestMode: Boolean

    data class Paused(val settings: SleepSettings) : SleepGuardState
    data class NoDaysSelected(val settings: SleepSettings) : SleepGuardState
    data class Standby(
        val settings: SleepSettings,
        val nextLockStart: LocalDateTime,
        val timeUntilNext: Duration,
        val inPreWarningWindow: Boolean
    ) : SleepGuardState
    data class ScheduledLock(
        val settings: SleepSettings,
        val windowEnd: LocalDateTime,
        val remaining: Duration
    ) : SleepGuardState
    data class TestLock(
        val settings: SleepSettings,
        val endInstant: Instant,
        val remaining: Duration
    ) : SleepGuardState
}
```

**關鍵邊界規則**：
- 呼叫 `startTestLock(durationSeconds, nowInstant)` 時強制夾限 `durationSeconds.coerceIn(5, 60)`；若當前已在 `ScheduledLock` 則忽略測試請求（不允許用短測試覆蓋正式鎖屏）。
- 測試鎖定**僅存於記憶體**（不寫入磁碟），若使用者在測試中強制重開機，開機後只會依正式排程評估，絕不會因測試邏輯造成開機卡死。
- `evaluate(settings, localNow, nowInstant)` 回傳 `EvaluationResult(state, warningToEmit, testJustCompleted)`，讓平台層純粹根據結果執行副作用（顯示/移除鎖屏、發通知、彈測試完成對話框）。

### 4.6 `SafetyWhitelistPolicy`（安全底線白名單純函式）

為徹底避免鎖屏期間誤擋來電、緊急撥號或系統鬧鐘，採 **多訊號純函式決策**：

```kotlin
enum class WhitelistReason {
    ACTIVE_CALL_OR_RINGING,
    DYNAMIC_SYSTEM_DIALER_OR_ALARM,
    EMERGENCY_OR_DIALER_PACKAGE,
    SYSTEM_ALARM_PACKAGE,
    SYSTEM_KEYGUARD_LOCKSCREEN,
    SELF_APP_LOCK_SCREEN
}

data class ForegroundSnapshot(
    val packageName: String?,
    val className: String?,
    val isAudioInCallOrRinging: Boolean,   // AudioManager.mode == MODE_RINGTONE / MODE_IN_CALL / MODE_IN_COMMUNICATION
    val isTelecomInCall: Boolean,          // 選配安全查詢（無權限時回傳 false 不崩潰）
    val isDeviceKeyguardLocked: Boolean,   // KeyguardManager.isKeyguardLocked
    val dynamicAllowedPackages: Set<String>// 啟動時透過 PackageManager/RoleManager 動態解析之系統撥號/緊急/鬧鐘套件
)

data class WhitelistDecision(
    val allowWithoutShield: Boolean,
    val reason: WhitelistReason?
)

object SafetyWhitelistPolicy {
    fun evaluate(snapshot: ForegroundSnapshot, selfPackageName: String): WhitelistDecision
}
```

**判定優先順序（精準防逃脫、不誤傷安全功能）**：
1. **通話 / 來電響鈴狀態（最高優先）**：若 `isAudioInCallOrRinging || isTelecomInCall` → 立即放行（`ACTIVE_CALL_OR_RINGING`）。完全不依賴廠商撥號器套件名稱！
2. **動態系統解析白名單**：若 `packageName in dynamicAllowedPackages`（由 `DynamicWhitelistResolver` 透過 `TelecomManager.defaultDialerPackage`、`Intent(ACTION_DIAL)`、`Intent(ACTION_CALL_EMERGENCY)`、`Intent(AlarmClock.ACTION_DISMISS_ALARM)` / `ACTION_SET_ALARM` 解析）→ 放行（`DYNAMIC_SYSTEM_DIALER_OR_ALARM`）。
3. **靜態緊急撥號與通話套件規則**：
   - 套件精確/前綴匹配：`com.android.phone`、`com.android.server.telecom`、`com.android.dialer`、`com.google.android.dialer`、`com.android.incallui`、`com.samsung.android.dialer`、`com.samsung.android.incallui`、`com.miui.phone`、`com.android.contacts`（僅 `InCall`/`Emergency` Activity）、`com.oplus.incallui`、`com.coloros.incallui`、`com.vivo.incallui`、`com.android.emergency`、`com.google.android.apps.safetyhub`；
   - 或 `className` 包含關鍵字（忽略大小寫）：`EmergencyDialer`、`InCallActivity`、`InCallScreen`、`EmergencyCall`。
4. **靜態系統鬧鐘套件規則**：
   - 套件匹配：`com.google.android.deskclock`、`com.android.deskclock`、`com.sec.android.app.clockpackage`、`com.miui.clock`、`com.coloros.alarmclock`、`com.oneplus.deskclock`、`com.vivo.alarmclock`、`com.huawei.deskclock`、`com.asus.deskclock`、`com.sonyericsson.organizer`、`com.lge.clock`；
   - 或 `className` 包含 `AlarmAlert`、`AlarmActivity`、`AlarmRinging`、`FiredAlarm`。
5. **系統鎖屏（Keyguard）區分處理（關鍵防逃脫！）**：
   - 若 `isDeviceKeyguardLocked == true`（使用者在系統鎖屏輸入 PIN 或按下緊急求救按鈕）→ 暫停覆蓋（`SYSTEM_KEYGUARD_LOCKSCREEN`），不干擾解鎖或鎖屏緊急撥號。
   - **但若 `packageName == "com.android.systemui"` 且 `!isDeviceKeyguardLocked`**（例如使用者下拉通知列或開啟最近任務 Recents 畫面試圖切 App）→ **回傳 `allowWithoutShield = false`**！系統會立即維持黑屏覆蓋並自動收合通知欄。
6. **其餘所有套件（桌面 Launcher、瀏覽器、YouTube、TikTok、社群、遊戲、設定頁等）** → 回傳 `allowWithoutShield = false`，立即觸發 1 秒內拉回鎖屏。

---

## 5. Android 平台層詳細設計（`:app`）

### 5.1 資料持久化（`SettingsRepository`）

- 採用 Jetpack `DataStore<Preferences>`（檔案名 `sleep_enforcer_settings.preferences_pb`），全非同步原子寫入，避免 SharedPreferences 崩潰損毀。
- Keys：
  - `schedule_enabled` (Boolean)
  - `start_hour` (Int)
  - `start_minute` (Int)
  - `duration_minutes` (Int)
  - `enabled_days_csv` (String，存 ISO 星期名稱如 `"MONDAY,TUESDAY,..."`，避免 `0=Sunday` vs `1=Monday` 索引錯位，空字串代表未勾選任何星期)
  - `pre_warning_minutes` (Int)
  - `reminder_message` (String)
- 讀取時一律經 `SleepSettings.sanitized()` 淨化，且若 DataStore 發生 `IOException` 自動降級回傳預設 `SleepSettings()` 不崩潰。
- 寫入完成後由 `SleepEngineCoordinator` 立即重置 `WarningTracker`、重算 `AlarmManager` 排程並刷新運行狀態。

### 5.2 精準排程（`ScheduleAlarmScheduler` & `ScheduleAlarmReceiver`）

- 維護 4 種固定 Request Code 的 `PendingIntent`（`FLAG_UPDATE_CURRENT or FLAG_IMMUTABLE`）：
  1. `REQ_PRIMARY_WARNING = 1001`（主預警時間點）
  2. `REQ_FINAL_WARNING = 1002`（最後 1 分鐘時間點）
  3. `REQ_LOCK_START = 1003`（鎖定開始時間點）
  4. `REQ_LOCK_END = 1004`（鎖定結束時間點）
- 每次呼叫 `reschedule(settings, now)`：
  - 先取消全部舊鬧鐘。
  - 若 `!settings.scheduleEnabled || !policy.hasAnyEnabledDay()` 則直接返回。
  - 若目前已在鎖定窗內：排程 `REQ_LOCK_END` 於 `windowEnd` 瞬間準時觸發釋放。
  - 若在待機狀態：
    - 依 `nextLockStart` 計算並排程 `REQ_LOCK_START`（使用 `AlarmManager.setAlarmClock()`，對 Doze 與待機喚醒最精準；若 `canScheduleExactAlarms() == false` 則安全降級為 `setAndAllowWhileIdle()`）。
    - 若 `preWarningMinutes > 0`：排程尚未過去的 `REQ_PRIMARY_WARNING`（`nextStart - preWarningMinutes`）與 `REQ_FINAL_WARNING`（`nextStart - 1 min`）。
- `ScheduleAlarmReceiver` 收到觸發事件後，短暫呼叫 `goAsync()` 委派 `SleepEngineCoordinator.onAlarmTriggered()` 評估狀態、發送預警通知或啟動鎖定，並立即排程下一個時間點。

### 5.3 雙層全螢幕黑屏鎖定與 1 秒內防切出機制

此為本專案核心防逃脫引擎，採 **雙層防護 ＋ 三重防卡死歸還**：

```mermaid
sequenceDiagram
    participant User as 使用者
    participant A11y as SleepGuardAccessibilityService
    participant WL as SafetyWhitelistPolicy
    participant Shield as OverlayShieldController
    participant Act as LockOverlayActivity
    participant FGS as LockEnforcerService

    Note over A11y,FGS: 進入鎖定時段 (或啟動測試模式)
    A11y->>Shield: attachOverlay(TYPE_ACCESSIBILITY_OVERLAY)
    A11y->>Act: launch LockOverlayActivity (沉浸式全黑)
    A11y-->>FGS: 嘗試啟動 specialUse FGS (catch ForegroundServiceStartNotAllowedException)

    rect rgb(40, 20, 20)
        Note over User,A11y: 情境 A：使用者試圖按 Home / Recents / 開啟 YouTube
        User->>A11y: 觸發 TYPE_WINDOW_STATE_CHANGED (pkg = com.google.android.youtube)
        A11y->>WL: evaluate(snapshot)
        WL-->>A11y: allowWithoutShield = false
        A11y->>Shield: ensureVisible & updateCountdown (< 100ms)
        A11y->>A11y: 若為通知欄則 performGlobalAction(DISMISS_NOTIFICATION_SHADE)
        A11y->>Act: 拉回 LockOverlayActivity 至前景 (節流 400ms 防連環重建)
    end

    rect rgb(20, 40, 25)
        Note over User,A11y: 情境 B：鎖定期間有來電 / 撥打 110 / 鬧鐘響鈴
        User->>A11y: AudioManager=MODE_RINGTONE 或 pkg=deskclock
        A11y->>WL: evaluate(snapshot)
        WL-->>A11y: allowWithoutShield = true (reason = ACTIVE_CALL / SYSTEM_ALARM)
        A11y->>Shield: temporarilyHide() (立即可操作通話/鬧鐘)
        Note over User,A11y: 通話結束 / 關閉鬧鐘後回到桌面
        User->>A11y: MODE_NORMAL & pkg = launcher
        A11y->>WL: evaluate(snapshot) -> false
        A11y->>Shield: ensureVisible() (1 秒內自動恢復鎖屏)
        A11y->>Act: 拉回 LockOverlayActivity
    end

    rect rgb(20, 30, 45)
        Note over A11y,FGS: 情境 C：鎖定時間到達 (remaining <= 0)
        A11y->>Shield: detachAndDestroy() (獨立看門狗 #1)
        FGS->>FGS: stopForeground + stopSelf() (獨立看門狗 #2)
        Act->>Act: finishAndRemoveTask() (獨立看門狗 #3)
        Note over User: <= 1 秒內完整歸還手機控制權
    end
```

#### 元件職責細節

1. **`SleepGuardAccessibilityService`（主力防線）**：
   - `accessibility_service_config.xml` 設定：
     - `accessibilityEventTypes="typeWindowStateChanged|typeWindowsChanged"`
     - `accessibilityFeedbackType="feedbackGeneric"`
     - `accessibilityFlags="flagReportViewIds|flagRetrieveInteractiveWindows|flagRequestFilterKeyEvents"`
     - `notificationTimeout="100"`（毫秒級反應）
     - `canRetrieveWindowContent="false"`（最小隱私原則！僅讀取視窗套件名與類名，不讀取使用者螢幕文字內容）。
   - `onServiceConnected()`：向 `SleepEngineCoordinator` 註冊存活狀態，並立即執行一次排程評估（實現重開機零延遲自動恢復鎖屏）。
   - 內建獨立 `CoroutineScope` 每 **500ms** 執行一次 tick（鎖定期間）：
     - 重新檢查 `SleepStateMachine`（看門狗 #1）；時間到立即 `Shield.detach()` + 廣播/關閉 `LockOverlayActivity` + 釋放。
     - 重新查詢 `AudioManager.mode` 與 `KeyguardManager.isKeyguardLocked`：即便無障礙未收到新視窗事件（例如來電結束後畫面停留在同一個視窗），500ms 內也能準確偵測通話結束並恢復鎖屏，或偵測來電響鈴立即讓開！
   - `onAccessibilityEvent()`：取得 `event.packageName` 與 `event.className` 交給 `SafetyWhitelistPolicy`。非白名單時立即確保 `OverlayShieldController` 可見，若為通知列則執行 `performGlobalAction(GLOBAL_ACTION_DISMISS_NOTIFICATION_SHADE)`，並以 400ms 節流拉回 `LockOverlayActivity`。

2. **`OverlayShieldController`（全螢幕純黑覆蓋層）**：
   - 封裝以 `WindowManager` 掛載的原生高對比黑屏 `View`（純程式碼建構 `FrameLayout` + `LinearLayout` + `TextView`，不依賴 Compose 掛載於非 Activity Context 的生命週期風險，極度輕量、穩定、零洩漏！）。
   - 視窗類型選擇：
     - 若由 `SleepGuardAccessibilityService` 掛載 → 優先使用 `WindowManager.LayoutParams.TYPE_ACCESSIBILITY_OVERLAY`（系統最高覆蓋層級，無需依賴 `SYSTEM_ALERT_WINDOW` 亦能覆蓋）。
     - 若由 `LockEnforcerService` 備援掛載且 `Settings.canDrawOverlays(context)` 為真 → 使用 `TYPE_APPLICATION_OVERLAY`。
   - 視窗屬性：
     - `MATCH_PARENT` × `MATCH_PARENT`
     - `layoutInDisplayCutoutMode = LAYOUT_IN_DISPLAY_CUTOUT_MODE_ALWAYS`
     - `flags = FLAG_LAYOUT_IN_SCREEN or FLAG_LAYOUT_NO_LIMITS or FLAG_NOT_TOUCH_MODAL`（**不加 `FLAG_KEEP_SCREEN_ON`**，允許手機自然息屏省電護眼；攔截所有觸控不穿透到底層 App）。
     - 覆寫 `dispatchKeyEvent` 吞掉 `KEYCODE_BACK`。
   - 提供 `showOrUpdate(headline, countdownHms, subtitle, isTestMode)`、`temporarilyHide()` 與 `detach()`（皆強制執行於 Main Thread 且冪等安全）。

3. **`LockOverlayActivity`（沉浸式鎖屏 Activity）**：
   - 作為覆蓋層下方的真實前景任務，確保多工鍵/Home 鍵被拉回時有明確的系統焦點承載。
   - Manifest 屬性：`launchMode="singleTask"`、`excludeFromRecents="true"`、`exported="false"`，不限制 `screenOrientation`。
   - 遵守 Edge-to-Edge、隱藏系統列與雙重 Predictive Back 攔截（§3.3、§3.4）。
   - 內建獨立 500ms 到期看門狗（看門狗 #3）：一旦 `SleepEngineCoordinator` 狀態轉為非鎖定或直接比對結束時間已過，立即移除 Back Callback 並呼叫 `finishAndRemoveTask()`。

4. **`LockEnforcerService`（`specialUse` 前景服務）**：
   - 啟動後 5 秒內呼叫 `startForeground(NOTIF_ID_LOCK_ACTIVE, notification, ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE)`，通知列清楚顯示「SleepEnforcer 守護中（剩餘 HH:MM:SS）」。
   - 內建獨立 500ms 協程循環（看門狗 #2）：每秒更新常駐通知倒數；若 `SleepGuardAccessibilityService` 尚未連線但擁有 `SYSTEM_ALERT_WINDOW`，則自動透過 `OverlayShieldController` 掛載 `TYPE_APPLICATION_OVERLAY` 備援；鎖定結束立即 `detach()`、`stopForeground(STOP_FOREGROUND_REMOVE)` 並 `stopSelf()`。

### 5.4 跨重開機恢復與時間異動處理

`BootCompletedReceiver` 註冊以下系統廣播：
- `android.intent.action.BOOT_COMPLETED`
- `android.intent.action.MY_PACKAGE_REPLACED`（App 覆蓋安裝更新後立即重建排程）
- `android.intent.action.TIME_SET`（防止使用者在鎖定期間手動改系統時間，或時鐘校準後即時重算排程）
- `android.intent.action.TIMEZONE_CHANGED`

處理流程：
1. 絕不直接呼叫 `startForegroundService()`。
2. 以 `ExistingWorkPolicy.REPLACE` 派發 Expedited `BootRecoveryWorker`（唯一名稱 `"sleep_enforcer_boot_recovery"`）。
3. `BootRecoveryWorker.doWork()`：
   - 讀取 `SettingsRepository`。
   - 呼叫 `ScheduleAlarmScheduler.reschedule()`。
   - 呼叫 `SleepEngineCoordinator.refreshAndEnforce(triggerSource = BOOT_RECOVERY)`：若目前在鎖定窗內，通知已自啟的 `SleepGuardAccessibilityService` 立即啟動黑屏覆蓋，並在合法條件下嘗試啟動 `LockEnforcerService`（捕獲 `ForegroundServiceStartNotAllowedException` 安全降級）。
   - 若重開機後已超過結束時間，確保所有覆蓋層關閉並進入待機狀態。

### 5.5 通知通道設計（`NotificationHelper`）

| Channel ID | 名稱 | 重要度 | 用途 |
|---|---|---|---|
| `sleep_pre_warning` | 睡前提醒通知 | `IMPORTANCE_HIGH` | 鎖定前 5/10/15 分鐘主預警（ID `2001`）與最後 1 分鐘二次提醒（ID `2002`） |
| `sleep_lock_guard` | 強制睡眠守護狀態 | `IMPORTANCE_LOW` | `LockEnforcerService` 前景常駐通知（ID `2003`，無聲不擾眠） |

通知文案（對齊 Windows 繁體中文風格）：
- 主預警標題：`SleepEnforcer 睡前提醒`；內容：`距離強制睡眠鎖定還有約 X 分鐘，請收尾手邊事項準備放下手機。`
- 最後 1 分鐘標題：`SleepEnforcer 最後 1 分鐘提醒`；內容：`即將在 1 分鐘內進入全螢幕睡眠鎖定，請立即完成收尾！`

### 5.6 權限檢核中心（`PermissionChecker`）

統一封裝 5 項系統狀態檢核與一鍵跳轉 `Intent`（皆安全捕獲 `ActivityNotFoundException` 降級至 App 詳細設定頁）：

| 權限項目 | 級別 | 檢核方式 | 跳轉目標 |
|---|---|---|---|
| 無障礙守護服務 | **必要** | `AccessibilityManager.getEnabledAccessibilityServiceList()` 比對 `ComponentName` + `SleepGuardAccessibilityService.isRunning` | `Settings.ACTION_ACCESSIBILITY_SETTINGS` |
| 顯示在其他應用程式上層 | **必要** | `Settings.canDrawOverlays(context)` | `Settings.ACTION_MANAGE_OVERLAY_PERMISSION`（帶 `package:` URI） |
| 通知權限 | **建議** | `ContextCompat.checkSelfPermission(POST_NOTIFICATIONS) == GRANTED` | 執行期權限對話框（遭永久拒絕則跳 `ACTION_APP_NOTIFICATION_SETTINGS`） |
| 精準排程（鬧鐘與提醒） | **建議** | `AlarmManager.canScheduleExactAlarms()` | `Settings.ACTION_REQUEST_SCHEDULE_EXACT_ALARM`（帶 `package:` URI） |
| 忽略電池最佳化 | **建議** | `PowerManager.isIgnoringBatteryOptimizations(packageName)` | `Settings.ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS`（帶 `package:` URI） |

- **必要權限閘門**：點選「立即測試霸屏」前，檢查 `hasAllRequiredPermissions`（無障礙服務 ＋ 覆蓋層權限皆為已啟用）。若任一缺失，彈出明確提示對話框列出缺漏項目與「前往設定」按鈕，絕不無聲失敗或閃退。

---

## 6. 視覺與 UI 設計（Jetpack Compose Material 3）

### 6.1 色彩與字體（深色護眼主題）

全 App 採用低藍光深色主題（避免睡前設定亮白刺眼）：
- **主畫面背景**：深夜黑 `#0B0D11`
- **卡片容器**：深炭灰 `#161A22`（邊框 `#262C38`）
- **主要文字**：柔白 `#F2F4F8`；次要說明：`#9BA4B5`
- **強調色（啟用/就緒）**：護眼青綠 `#4CC38A`；主操作按鈕：柔和靛藍 `#6382FF`
- **警示/測試色**：暖琥珀 `#FFC450`
- **鎖屏介面底色**：純黑 `#000000`（OLED 省電護眼）
- **鎖屏倒數數字**：暖象牙白 `#FFF2D6`、等寬數字（`fontFeatureSettings = "tnum"`，避免每秒跳動抖動）

### 6.2 主畫面版面配置（`MainScreen`）

單頁垂直捲動（`LazyColumn` 或 `Column + verticalScroll`），寬度上限 `600.dp` 置中，包含 4 張卡片：

1. **守護狀態總覽卡（`StatusHeroCard`）**：
   - 頂部標題 `SleepEnforcer 強制睡眠守護` ＋ 狀態膠囊（`待命中` / `排程已暫停` / `未勾選星期` / `鎖定守護中` / `測試霸屏中`）。
   - 顯示目前鎖定時段（如 `01:30 – 02:30（60 分鐘）`）。
   - 即時每秒更新「距離下次鎖定：X 小時 Y 分」或明確提示「排程已暫停」／「尚未勾選任何星期，排程不會自動觸發」。
2. **權限檢核中心卡（`PermissionCenterCard`）**：
   - 顯示就緒進度（例如 `必要權限 2/2 已就緒` 或 `尚缺 1 項必要權限`）。
   - 逐項列出 5 項權限狀態徽章（`已啟用` / `未啟用`）與「前往啟用」按鈕；從設定頁返回 App 時 `ON_RESUME` 即時刷新。
   - 附可展開「各品牌省電與開機自啟提示」區塊（簡明提醒小米/三星/OPPO/vivo/華為使用者開啟自啟動與無限制省電）。
3. **睡眠排程設定卡（`ScheduleConfigCard`）**：
   - 排程總開關（`Switch`）。
   - 開始時間選擇列（點擊彈出 Material 3 24 小時制 `TimePickerDialog`）。
   - 持續時間：快速選擇晶片 `30 分` / `60 分` / `90 分` / `120 分` ＋ 自訂數字輸入欄（`5～480 分鐘`，即時顯示自動正規化提示）。
   - 啟用星期：`一` `二` `三` `四` `五` `六` `日` 圓形選取鈕 ＋ `每天` / `平日` 快捷鍵；若全部取消勾選，於下方即時顯示琥珀色提示「尚未勾選任何星期，排程不會自動觸發」。
   - 睡前預警：`關閉` / `5 分鐘` / `10 分鐘` / `15 分鐘` 選擇晶片，附註「啟用後將於鎖定前最後 1 分鐘再次提醒」。
   - 自訂提醒標語：單行文字框（即時顯示字數 `x / 40`，留空自動恢復為「該去睡覺了」）。
   - 「儲存排程設定」按鈕（儲存成功彈出 Snackbar「排程已儲存並更新提醒」；若有未儲存變更清楚顯示提示）。
4. **安全一鍵測試卡（`SafeTestCard`）**：
   - 標題「安全一鍵測試霸屏」＋ 說明「免等半夜，立即驗證黑屏鎖定、防切出與倒數自動歸還」。
   - 秒數選擇晶片：`10 秒` / `15 秒` / `30 秒`。
   - 「立即測試霸屏」按鈕：
     - 缺必要權限 → 顯示缺漏權限引導對話框。
     - 權限齊全 → 顯示確認對話框（「確定開始 X 秒霸屏測試？期間將攔截切換其他 App，倒數歸零後自動歸還手機控制權；來電與鬧鐘不受影響。」）→ 按「開始測試」立即進鎖屏。
   - 測試結束自動返回主畫面並彈出「測試完成」對話框：「霸屏測試已結束！手機操作控制權已完整歸還，請確認返回、切換與觸控皆恢復正常。」

### 6.3 鎖屏介面（`LockScreenContent` / `OverlayShieldController`）

兩處視覺完全一致，確保覆蓋層與 Activity 切換零閃爍：
- 純黑背景 `#000000`，**無任何退出、關閉、跳過、延後或返回按鈕**。
- 測試模式時於上方顯示琥珀色徽章：`【測試霸屏中】倒數結束將自動歸還控制權`。
- 螢幕正中央：
  - 自訂標語（如 `該去睡覺了`，`34sp` 粗體純白）
  - 即時倒數 `HH:MM:SS`（`56sp` 等寬粗體暖象牙白 `#FFF2D6`，每秒刷新）
  - 鎖定時段副標（如 `強制睡眠守護中（01:30 – 02:30）`）
  - 底部低對比安全提示：`來電、緊急撥號與系統鬧鐘可正常使用`

---

## 7. 獨立測試策略與驗收矩陣

### 7.1 自動化測試分層

| 測試層級 | 指令 | 目標覆蓋範圍 |
|---|---|---|
| **1. 核心領域單元測試**（`:core-domain`） | `.\android\gradlew.bat -p android :core-domain:test` | `SleepSettings` 正規化、`SchedulePolicy` 跨午夜/星期/邊界時間、`WarningTracker` 防重複、`SleepStateMachine` 狀態切換與測試上限保護、`SafetyWhitelistPolicy` 通話/緊急/鬧鐘/Recents 判定、`CountdownFormatter` |
| **2. Android App 單元測試**（`:app`） | `.\android\gradlew.bat -p android :app:testDebugUnitTest` | `SettingsRepository` DataStore 讀寫與損毀恢復、`MainViewModel` 狀態與權限檢查流程、`ManifestComplianceTest`（斷言無 `INTERNET` 權限、宣告 `specialUse` FGS property、不寫死 `screenOrientation`、`minSdk >= 36`） |
| **3. APK 建置驗證** | `.\android\gradlew.bat -p android :app:assembleDebug` | 產出可側載安裝之 `app-debug.apk`，驗證無編譯與資源錯誤（並視需要跑 `:app:lintDebug` 檢查 Android 16 API 合規） |
| **4. 既有 Windows 零回歸檢查** | `.\test.ps1` | 確認 Windows 版現有測試全數通過、零改動破壞 |
| **5. 實機 / API 36 模擬器手動驗收清單** | 詳見 §7.2 | 實測全螢幕覆蓋、1 秒內拉回、Predictive Back 攔截、來電/鬧鐘放行、跨重開機恢復、測試模式歸還控制權 |

### 7.2 需求驗收追蹤矩陣（對應需求書 5 大故事與 4 項反目標）

| 需求條目 | 對應實作元件 | 驗證方式 |
|---|---|---|
| **故事 1**：排程設定、跨午夜、星期依起始日、標語/分鐘正規化、未選星期與暫停提示、重開保留 | `SleepSettings`、`SchedulePolicy`、`SettingsRepository`、`ScheduleConfigCard`、`StatusHeroCard` | `:core-domain:test` + `:app:testDebugUnitTest` + UI 檢查 |
| **故事 2**：5/10/15 分鐘主預警＋最後 1 分鐘二次提醒、不重複轟炸、關閉則全靜默 | `WarningTracker`、`ScheduleAlarmScheduler`、`NotificationHelper` | `:core-domain:test`（模擬時間推進序列斷言僅發 1 次主預警與 1 次 1 分鐘提醒；關閉時 0 次） |
| **故事 3**：2 秒內全黑鎖屏（無跳過按鈕）、1 秒內拉回防切出、通話/緊急/鬧鐘放行並自動恢復、1 秒內結束歸還 | `SleepGuardAccessibilityService`、`OverlayShieldController`、`LockOverlayActivity`、`LockEnforcerService`、`SafetyWhitelistPolicy` | `:core-domain:test`（白名單全情境矩陣）+ 實機/模擬器手動驗收 |
| **故事 4**：鎖定期間重開機自動恢復至原結束時間；已過結束時間則不鎖屏 | `BootCompletedReceiver`、`BootRecoveryWorker`、`SleepGuardAccessibilityService.onServiceConnected`、`SchedulePolicy` | `:core-domain:test`（模擬重開機前後時間點）+ 實機重開機 / `adb shell am broadcast` 驗收 |
| **故事 5**：權限即時狀態與跳轉、缺權限點測試提示引導、10/15/30 秒安全測試與結束彈窗 | `PermissionChecker`、`PermissionCenterCard`、`SafeTestCard`、`SleepStateMachine` | `:app:testDebugUnitTest` + `:core-domain:test` + 實機手動驗收 |
| **反目標 1**：絕不卡死黑屏 | 三層獨立 500ms 看門狗（A11y / FGS / Activity）+ 測試模式不寫磁碟 + 60 秒硬上限 | 單元測試（超時歸零必轉非鎖定）+ 實機驗證 |
| **反目標 2**：不擋來電/緊急/鬧鐘 | `SafetyWhitelistPolicy`（`AudioManager.mode` + 動態解析 + 靜態規則） | `:core-domain:test` + 實機來電/鬧鐘測試 |
| **反目標 3**：權限易懂即時檢核 | `PermissionCenterCard` + `ON_RESUME` 即時刷新 + 品牌提示 | UI 檢核與實機走查 |
| **反目標 4**：不破壞 Windows 專案 | 完全隔離於 `android/` | 執行 `.\test.ps1` + `git status` 確認 `src/`、`tests/` 零變更 |

---

## 8. 風險清單與對策

| # | 風險項目 | 影響程度 | 對策 |
|---|---|---|---|
| R1 | **開發機尚未安裝 JDK 21 與 Android SDK 36** | 高（擋建置） | 列為第一個前置子任務安裝 JDK 21 與 Android SDK Command-line Tools (`platforms;android-36`, `build-tools;36.0.0`)；先讓工程師可立即跑 `:core-domain:test`，SDK 就緒即完整編譯 APK。 |
| R2 | **Android 16 `BOOT_COMPLETED` 禁止直接起 FGS** | 高 | 以系統自動綁定的 `SleepGuardAccessibilityService` 作為重開機黑屏鎖定主力，`BootCompletedReceiver` 僅重建 Alarm 與派發 Expedited `WorkManager`，呼叫 `startForegroundService` 全數 `try/catch (ForegroundServiceStartNotAllowedException)` 安全降級。 |
| R3 | **陸廠客製 ROM（MIUI/HyperOS、ColorOS、OriginOS、EMUI）背景殺程序或收回無障礙** | 中～高 | 提供「忽略電池最佳化」一鍵引導、在權限卡片內建各廠牌自啟/省電設定指引、並以 `AlarmManager.setAlarmClock` 提升系統喚醒優先權。 |
| R4 | **使用者開啟系統「設定」頁直接停用無障礙或強制停止 App** | 中 | 鎖定期間將系統設定 App 視為非白名單、1 秒內拉回鎖屏，大幅提高衝動繞過門檻；完全防卸載需 Device Owner，依規格明確留待後續評估。 |
| R5 | **鎖定期間來電或第三方/原廠客製鬧鐘套件未被靜態清單收錄** | 高 | 以無權限需求的 `AudioManager.mode`（偵測 `MODE_RINGTONE` / `MODE_IN_CALL`）做通用通話放行，並於啟動時動態向 `PackageManager` / `TelecomManager` 解析系統預設撥號器與鬧鐘套件，雙重保障不誤擋。 |
| R6 | **OLED 螢幕整夜顯示導致燒屏或高耗電** | 中 | 鎖屏覆蓋層與 Activity 皆採純黑 `#000000` 且**不加 `FLAG_KEEP_SCREEN_ON`**，使用者放下手機即自然息屏，僅在點亮螢幕時顯示黑屏倒數。 |

---

## 9. 建議實作子任務拆解（供經理派工參考）

建議分為 **6 個循序／可部分並行的子任務**，每個子任務皆具明確輸出與獨立驗證點：

| 序號 | 子任務名稱 | 相依 | 主要交付內容 | 獨立驗收條件 |
|---|---|---|---|---|
| **T1** | **Android 建置環境與 Gradle 雙模組骨架初始化** | 無 | 安裝/確認 JDK 21 與 Android SDK 36；建立 `android/` Gradle Kotlin DSL 骨架（`settings.gradle.kts`、`libs.versions.toml`、`:core-domain`、`:app`、`gradlew`）與符合 Android 16/17 規範的 `AndroidManifest.xml` 基底 | `./gradlew -p android tasks` 成功；`minSdk=36`、`compileSdk=36`、`targetSdk=36`；零 `INTERNET` 權限；`.\test.ps1` 零回歸 |
| **T2** | **純領域層實作與全量單元測試（`:core-domain`）** | T1 | 實作 `SleepSettings`、`SchedulePolicy`、`CountdownFormatter`、`WarningTracker`、`SleepStateMachine`、`SafetyWhitelistPolicy` 與完整 JUnit 測試套件 | `./gradlew -p android :core-domain:test` 全數綠燈，涵蓋跨午夜、星期起始日、標語/分鐘正規化、預警不重複、測試上限保護、白名單放行與 Recents 攔截 |
| **T3** | **資料持久化、通知與精準排程／跨重開機恢復層** | T2 | 實作 `SettingsRepository`（DataStore）、`NotificationHelper`、`ScheduleAlarmScheduler`、`ScheduleAlarmReceiver`、`BootCompletedReceiver`、`BootRecoveryWorker`、`PermissionChecker` 與 `SleepEngineCoordinator` | `./gradlew -p android :app:testDebugUnitTest` 通過 DataStore 持久化/損毀恢復測試與 `ManifestComplianceTest` |
| **T4** | **雙層全螢幕黑屏鎖定與 1 秒內防切出守護引擎** | T3 | 實作 `DynamicWhitelistResolver`、`OverlayShieldController`、`SleepGuardAccessibilityService`（含 `accessibility_service_config.xml`）、`LockEnforcerService`（`specialUse` FGS + 降級保護）與 `LockOverlayActivity`（Edge-to-Edge + Predictive Back 雙重攔截 + 三重到期看門狗） | `:app:compileDebugKotlin` 與 `:app:assembleDebug` 成功；靜態檢查涵蓋 `PROPERTY_SPECIAL_USE_FGS_SUBTYPE`、`ForegroundServiceStartNotAllowedException` 處理與三層看門狗 |
| **T5** | **Jetpack Compose Material 3 深色護眼主畫面與安全測試流程** | T3, T4 | 實作 `SleepTheme`、`MainViewModel`、`MainActivity`、`StatusHeroCard`、`PermissionCenterCard`、`ScheduleConfigCard`、`SafeTestCard`、`LockScreenContent`（全部繁體中文、大螢幕自適應、權限前置檢查＋確認對話框＋完成提示） | `:app:testDebugUnitTest` 通過 `MainViewModelTest`；`:app:assembleDebug` 成功產出可安裝 `app-debug.apk` |
| **T6** | **獨立 QA 審查、自動化驗證與 APK 交付確認** | T5 | QA 獨立跑全套 `:core-domain:test`、`:app:testDebugUnitTest`、`:app:lintDebug`、`:app:assembleDebug`、`.\test.ps1`，逐條對照需求書 5 大故事與 4 項反目標審查程式碼與合規性，輸出測試報告與實機驗收清單 | 全部自動化測試綠燈、`app-debug.apk` 產出可用、無重大缺陷、既有 Windows 專案零改動 |
