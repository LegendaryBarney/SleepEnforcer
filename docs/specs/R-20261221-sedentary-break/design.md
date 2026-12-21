# R-20261221-sedentary-break 技術設計書：Windows 工作時段久坐與護眼守護（v2.2.0）

> 關聯需求：[requirements.md](requirements.md)（Issue #20）
> 目標版本：Windows `v2.2.0`（`AssemblyVersion` / `AssemblyFileVersion` = `2.2.0.0`）
> 編譯環境：Windows 原生 .NET Framework 4.x `csc.exe`（C# 5.0 語法，`/warn:4 /warnaserror+`，零第三方依賴，單一執行檔 `SleepEnforcer.exe`）

---

## 1. 總覽與架構原則

### 1.1 核心設計目標
本設計在 **100% 保留現有夜間強制睡眠鎖（含 `v2.1.0` 舒眠音樂與鎖屏自動靜音）零破壞、零後門** 的前提下，於 Windows 端新增日間「工作時段久坐與護眼守護」雙軌健康守護系統：

1. **雙軌整數倍節奏（不打斷心流、絕不撞車）**：
   - 第 `1 .. N-1` 個工作週期結束 → 主螢幕底部正中央顯示**不霸屏、不搶焦點**之護眼倒數懸浮條（預設每 25 分鐘 40 秒）。
   - 第 `N` 個工作週期前 30 秒 → 主螢幕底部正中央顯示**不搶焦點** 30 秒溫和預告懸浮條。
   - 第 `N` 個工作週期到點 → 多螢幕全螢幕強制久坐霸屏（預設每 50 分鐘休息 5 分鐘），附**長按 3 秒緊急解鎖**按鈕。
2. **「人休息、機器不停工」結構性隔離**：
   - 日間久坐霸屏協調器（`SedentaryBreakController`）與夜間睡眠鎖協調器（`LockSessionController`）**徹底解耦**：
     - 夜間鎖（`LockSessionController` ＋ `LockOverlayForm`）：維持完全不動，繼續保有全黑覆蓋、隱藏鎖死滑鼠、`ProcessBlocker`、系統靜音與**零緊急解鎖後門**。
     - 日間久坐（`SedentaryBreakController` ＋ `SedentaryBreakOverlayForm`）：僅使用全螢幕覆蓋視窗與 `KeyboardHook`，**從類別依賴層面完全不參考 `MouseLocker`、`ProcessBlocker`、`WindowsMuteGuard`**，確保滑鼠始終可見可點擊、背景程式（Steam、編譯器、渲染器等）持續執行、系統音量原封不動。
3. **夜間睡眠鎖最高優先權**：
   - 任何時刻只要夜間強制睡眠鎖（排程或夜間測試）啟動，日間護眼懸浮條、30 秒預告、久坐霸屏、預覽與 15 秒測試一律**先行強制卸載與讓位**，絕不同時掛載兩份低階鍵盤 Hook 或殘留視窗。
4. **跨平台懸浮通知位置紅線**：
   - Windows 護眼與預告懸浮條固定配置於主螢幕工作區**底部正中央、工作列正上方**，透過 `DisplayLayoutHelper.CalculateBottomCenterBannerLocation` 純函式計算與單元測試鎖定，**嚴禁置於 Windows 右上角**（並同步於註解與文件維持「Mac 嚴禁左上角」之跨平台規範）。

### 1.2 平台與工程紅線
- **嚴格 C# 5.0**：因 `build.ps1` / `test.ps1` 使用 `.NET Framework 4.0.30319\csc.exe` 且開啟 `/warn:4 /warnaserror+`，**嚴禁**任何 C# 6+ 語法（包含但不限於 `?.`、`?[]`、`$"..."`、`nameof()`、expression-bodied `=>`、auto-property initializers、`out var`、tuple、switch expression），且不得殘留任何編譯警告。
- **零新增外部組件**：僅參考 `System.dll`、`System.Drawing.dll`、`System.Windows.Forms.dll`、`System.Runtime.Serialization.dll`。
- **範圍隔離**：**絕不修改 `android/` 目錄下任何檔案**。
- **保護現役常駐程序**：建置驗證與產出發布檔一律透過 `.\build.ps1 -OutPath "dist\SleepEnforcer-v2.2.0.exe"`，絕不強行終止使用者本機現役的 `dist\SleepEnforcer.exe`。

### 1.3 系統架構與模組邊界

```mermaid
flowchart TD
    Settings["AppSettings (settings.json)<br/>夜間排程 + 音訊 + 工作久坐護眼設定"]
    Ctx["SleepEnforcerAppContext<br/>250ms 輪詢 / 系統事件 / 系統匣 / 協調中樞"]

    subgraph Night["夜間強制睡眠子系統（既有，零後門隔離）"]
        NightPolicy["SchedulePolicy"]
        NightCtrl["LockSessionController"]
        NightForm["LockOverlayForm (純黑/無按鈕)"]
        MouseLock["MouseLocker"]
        ProcBlock["ProcessBlocker"]
        MuteGuard["WindowsMuteGuard"]
        Melody["WindowsSleepMelodyPlayer"]
        NightCtrl --> NightForm
        NightCtrl --> MouseLock
        NightCtrl --> ProcBlock
    end

    subgraph Day["日間工作久坐與護眼子系統（本次新增，人休息機器不停工）"]
        WorkPolicy["WorkSchedulePolicy"]
        SM["SedentaryBreakStateMachine<br/>(純領域邏輯 / 離座重置 / 夜間讓位)"]
        Hold["HoldToUnlockTracker<br/>(長按 3 秒純邏輯)"]
        DayCtrl["SedentaryBreakController<br/>(絕不參考 MouseLocker/ProcessBlocker/MuteGuard)"]
        Banner["FloatingCareBannerForm<br/>(底部置中 / 5層零搶焦點)"]
        BreakForm["SedentaryBreakOverlayForm<br/>(深靛藍 / 可見滑鼠 / 長按3秒解鎖)"]
        DayKbd["KeyboardHook"]
        DayCtrl --> Banner
        DayCtrl --> BreakForm
        DayCtrl --> DayKbd
        BreakForm --> Hold
        SM --> WorkPolicy
    end

    UI["SettingsForm<br/>(深色雙分頁：夜間睡眠守護 | 工作久坐護眼)"]
    Win32["NativeMethods + DisplayLayoutHelper<br/>(GetLastInputInfo / SW_SHOWNOACTIVATE / 底部置中座標)"]

    Settings --> Ctx
    Ctx --> NightPolicy
    Ctx --> NightCtrl
    Ctx --> MuteGuard
    Ctx --> Melody
    Ctx --> SM
    Ctx --> DayCtrl
    Ctx --> UI
    Ctx --> Win32
    Banner --> Win32
    BreakForm --> Win32
```

---

## 2. 資料模型與向後相容規格（`AppSettings.cs`）

### 2.1 新增常數與 `[DataMember]` 欄位
於現有 `AppSettings` 類別擴充常數與序列化欄位（所有預設值寫入既有 `ApplyDefaults()`，確保 `new AppSettings()` 與 `[OnDeserializing]` 共用同一套初始化來源）：

| 欄位名稱 | 型別 | 預設值 | 合法範圍 / 驗證規則 | 說明 |
|---|---|---|---|---|
| `SedentaryGuardEnabled` | `bool` | `false` | `true` / `false` | 工作時段久坐護眼總開關（升級後預設關閉，避免未設時段即霸屏） |
| `WorkStartHour` | `int` | `9` | `0..23`（越界回預設 `9`） | 工作開始小時 |
| `WorkStartMinute` | `int` | `0` | `0..59`（越界回預設 `0`） | 工作開始分鐘 |
| `WorkEndHour` | `int` | `18` | `0..23`（越界回預設 `18`） | 工作結束小時 |
| `WorkEndMinute` | `int` | `0` | `0..59`（越界回預設 `0`） | 工作結束分鐘 |
| `WorkEnabledDays` | `bool[]` | `{ false, true, true, true, true, true, false }` | 長度必須為 `7`（`0=Sun..6=Sat`，null 或長度錯誤回平日預設） | 工作啟用星期（預設週一～週五） |
| `EyeCareIntervalMinutes` | `int` | `25` | **夾限（Clamp）`10..120`** | 護眼間隔（分鐘） |
| `EyeCareDurationSeconds` | `int` | `40` | **夾限（Clamp）`15..180`** | 護眼倒數時長（秒） |
| `SedentaryMultiplier` | `int` | `2` | **夾限（Clamp）`1..6`** | 久坐倍率 `N`（每第 `N` 次週期為久坐大休息） |
| `SedentaryBreakMinutes` | `int` | `5` | **夾限（Clamp）`1..30`** | 久坐大休息時長（分鐘） |

公開常數定義：
```csharp
public const int DefaultWorkStartHour = 9;
public const int DefaultWorkStartMinute = 0;
public const int DefaultWorkEndHour = 18;
public const int DefaultWorkEndMinute = 0;

public const int MinEyeCareIntervalMinutes = 10;
public const int MaxEyeCareIntervalMinutes = 120;
public const int DefaultEyeCareIntervalMinutes = 25;

public const int MinEyeCareDurationSeconds = 15;
public const int MaxEyeCareDurationSeconds = 180;
public const int DefaultEyeCareDurationSeconds = 40;

public const int MinSedentaryMultiplier = 1;
public const int MaxSedentaryMultiplier = 6;
public const int DefaultSedentaryMultiplier = 2;

public const int MinSedentaryBreakMinutes = 1;
public const int MaxSedentaryBreakMinutes = 30;
public const int DefaultSedentaryBreakMinutes = 5;

public const int PreBreakWarningSeconds = 30;
public const int EmergencyHoldUnlockSeconds = 3;
```

### 2.2 `Sanitize()` 與 `Clone()` 規則
- **時間欄位越界回預設**：`WorkStartHour` / `WorkStartMinute` / `WorkEndHour` / `WorkEndMinute` 越界分別回退 `9` / `0` / `18` / `0`（與現有 `StartHour` / `StartMinute` 規則一致）。
- **4 項休息參數夾限正規化（Clamp）**（對應需求故事 1）：
  - `EyeCareIntervalMinutes = Clamp(EyeCareIntervalMinutes, MinEyeCareIntervalMinutes, MaxEyeCareIntervalMinutes);`
  - `EyeCareDurationSeconds = Clamp(EyeCareDurationSeconds, MinEyeCareDurationSeconds, MaxEyeCareDurationSeconds);`
  - `SedentaryMultiplier = Clamp(SedentaryMultiplier, MinSedentaryMultiplier, MaxSedentaryMultiplier);`
  - `SedentaryBreakMinutes = Clamp(SedentaryBreakMinutes, MinSedentaryBreakMinutes, MaxSedentaryBreakMinutes);`
- **`WorkEnabledDays` 防呆**：若為 `null` 或 `Length != 7`，重設為 `{ false, true, true, true, true, true, false }`。
- **`Clone()`**：深拷貝上述全部新增欄位與 `WorkEnabledDays` 陣列，最後回傳 `copy.Sanitize()`。

### 2.3 `v2.1.0` / `v2.0.0` 舊檔無損相容
- `DataContractJsonSerializer` 於反序列化前觸發 `[OnDeserializing] OnDeserializing(StreamingContext)`，呼叫 `ApplyDefaults()`。
- 當舊版 `settings.json` 缺少任何工作久坐欄位時：
  - 所有既有夜間排程與音訊欄位（`ScheduleEnabled`, `StartHour`, `StartMinute`, `DurationMinutes`, `EnabledDays`, `PreWarningMinutes`, `ReminderMessage`, `AutoStartEnabled`, `BlockControllerApps`, `ReminderMode`, `MusicVolumePercent`, `AutoMuteOnLock`）100% 保留。
  - 新增工作久坐欄位自動取得安全預設（`SedentaryGuardEnabled = false`、平日 `09:00–18:00`、`25/40/×2/5`）。
- 若新版 `settings.json` 顯式寫入 `"SedentaryGuardEnabled": true` 或客製化 `WorkEnabledDays` / 參數值，反序列化會正常覆寫預設值，不遺失使用者設定。

### 2.4 預設模板與即時摘要輔助方法
```csharp
public enum SedentaryPreset
{
    FlowBalanced = 0, // 心流平衡：25 分 / 40 秒 / ×2（50 分久坐）/ 5 分鐘
    StrictHealth = 1, // 嚴格衛教：20 分 / 40 秒 / ×3（60 分久坐）/ 5 分鐘
    DeepFlow = 2      // 深度心流：50 分 / 40 秒 / ×1（不插播短護眼，50 分久坐）/ 5 分鐘
}
```
於 `AppSettings` 提供以下公開方法：
- `public void ApplySedentaryPreset(SedentaryPreset preset)`：填入對應 4 項數值。
- `public int GetSedentaryIntervalMinutes()`：回傳 `EyeCareIntervalMinutes * SedentaryMultiplier`（經 `Sanitize()` 後保證為合法正整數）。
- `public string FormatWorkWindowRange()`：回傳 `string.Format("{0:D2}:{1:D2} – {2:D2}:{3:D2}", WorkStartHour, WorkStartMinute, WorkEndHour, WorkEndMinute)`。
- `public string FormatSedentaryRhythmSummary()`：
  - 當 `SedentaryMultiplier == 1`：
    `string.Format("不插播短護眼；每 {0} 分鐘直接強制久坐＋護眼大休息 {1} 分鐘", EyeCareIntervalMinutes, SedentaryBreakMinutes)`
  - 當 `SedentaryMultiplier >= 2`：
    `string.Format("每 {0} 分鐘護眼提示 {1} 秒；每 {2} 分鐘（×{3}）強制久坐休息 {4} 分鐘", EyeCareIntervalMinutes, EyeCareDurationSeconds, GetSedentaryIntervalMinutes(), SedentaryMultiplier, SedentaryBreakMinutes)`
- `public WorkSchedulePolicy ToWorkSchedulePolicy()`：先 `Sanitize()` 再建構 `WorkSchedulePolicy`。

---

## 3. 純領域排程、狀態機與長按追蹤設計

所有核心時間邏輯與計算皆為**零 WinForms、零系統時鐘耦合**之純 C# 類別，直接由 `test.ps1` 進行確定性單元測試。

### 3.1 `WorkSchedulePolicy.cs`（工作時段區間判定）
負責判定任一本地時間 `DateTime localNow` 是否落於工作時間區間內，並支援同日與跨午夜班表。

- **公開屬性**：
  - `bool IsEnabled`
  - `TimeSpan WorkStartTime`（`00:00:00 .. 23:59:00`）
  - `TimeSpan WorkEndTime`（`00:00:00 .. 23:59:00`）
  - `bool IsCrossMidnight`（`WorkEndTime < WorkStartTime`）
  - `bool IsValidWindow`（`WorkStartTime != WorkEndTime && HasAnyEnabledDay()`）
  - `TimeSpan WindowDuration`：
    - 若 `WorkStartTime == WorkEndTime` → `TimeSpan.Zero`（安全視為空區間，絕不誤判為 24 小時全天候鎖定）
    - 若 `WorkEndTime > WorkStartTime` → `WorkEndTime - WorkStartTime`
    - 若 `WorkEndTime < WorkStartTime`（跨午夜）→ `TimeSpan.FromHours(24) - WorkStartTime + WorkEndTime`
- **判定演算法 `GetCurrentWorkWindowEnd(DateTime localNow)`**：
  1. 若 `!IsEnabled || WindowDuration <= TimeSpan.Zero`，回傳 `null`。
  2. 計算「今日班次」：`todayStart = localNow.Date.Add(WorkStartTime)`，`todayEnd = todayStart.Add(WindowDuration)`。若 `IsDayEnabled(todayStart.DayOfWeek) && localNow >= todayStart && localNow < todayEnd`，回傳 `todayEnd`。
  3. 若為跨午夜班表，檢查「昨日班次」：`yesterdayStart = todayStart.AddDays(-1)`，`yesterdayEnd = yesterdayStart.Add(WindowDuration)`。若 `IsDayEnabled(yesterdayStart.DayOfWeek) && localNow >= yesterdayStart && localNow < yesterdayEnd`，回傳 `yesterdayEnd`。
  4. 其餘回傳 `null`。
- **衍生公開方法**：
  - `bool IsWithinWorkWindow(DateTime localNow)`：`return GetCurrentWorkWindowEnd(localNow).HasValue;`
  - `DateTime? GetNextWorkStart(DateTime localNow)`：若 `!IsEnabled || !IsValidWindow` 回傳 `null`；若目前已在工作區間內回傳 `localNow`；否則從 `dayOffset = 0..7` 找出第一個 `candidate > localNow && IsDayEnabled(candidate.DayOfWeek)` 之班次開始時刻。

### 3.2 `SedentaryBreakStateMachine.cs`（雙軌整數倍狀態機）

#### 狀態定義 `SedentaryGuardState`
```csharp
public enum SedentaryGuardState
{
    Disabled = 0,           // 工作久坐守護總開關關閉
    OutsideWorkHours = 1,   // 開關啟用，但目前位於工作區間外
    Working = 2,            // 工作時段內累計工作中（或離座重置待命中）
    EyeCareBanner = 3,      // 護眼微休息懸浮條顯示中（第 1..N-1 次週期）
    PreBreakWarning = 4,    // 久坐大休息前 30 秒預告懸浮條顯示中（最後 30 秒）
    SedentaryBreakLock = 5, // 正式久坐全螢幕強制霸屏中（第 N 次週期）
    PreviewEyeCare = 6,     // 設定頁手動觸發「預覽護眼懸浮條（10 秒）」
    TestSedentaryBreak = 7, // 設定頁手動觸發「立即測試久坐霸屏（15 秒）」
    YieldedToNightLock = 8  // 夜間強制睡眠鎖定進行中，日間全部讓位
}
```

#### 狀態轉移圖
```mermaid
stateDiagram-v2
    [*] --> Disabled
    Disabled --> OutsideWorkHours : 開啟總開關(非工作時段)
    Disabled --> Working : 開啟總開關(工作時段內)

    OutsideWorkHours --> Working : 進入工作時段
    Working --> OutsideWorkHours : 離開工作時段

    Working --> EyeCareBanner : WorkElapsed >= EyeInterval 且 Completed+1 < N
    EyeCareBanner --> Working : 倒數歸零或按 × (Completed++, Elapsed=0)

    Working --> PreBreakWarning : 距第 N 次週期剩 <= 30s
    PreBreakWarning --> SedentaryBreakLock : WorkElapsed >= EyeInterval
    Working --> SedentaryBreakLock : 直接越過第 N 次週期點

    SedentaryBreakLock --> Working : 倒數歸零或長按 3 秒解鎖 (Completed=0, Elapsed=0)
    SedentaryBreakLock --> OutsideWorkHours : 跨越工作時段結束

    Working --> Working : 離座 >= BreakMin 或鎖屏/休眠喚醒 (Completed=0, Elapsed=0, IdleResting=true)
    EyeCareBanner --> Working : 離座/鎖屏喚醒 (收起並重置)
    PreBreakWarning --> Working : 離座/鎖屏喚醒 (收起並重置)

    state "任意狀態（含預覽/測試）" as Any
    Any --> YieldedToNightLock : isNightLockActive == true (最高優先權)
    YieldedToNightLock --> Working : 夜間鎖結束(工作時段內，從0重算)
    YieldedToNightLock --> OutsideWorkHours : 夜間鎖結束(非工作時段)
    YieldedToNightLock --> Disabled : 夜間鎖結束(總開關關閉)
```

#### 關鍵行為契約與邊界防呆

1. **夜間睡眠鎖最高優先權（第一優先檢查）**：
   - `Tick(DateTime localNow, DateTime utcNow, TimeSpan idleDuration, bool isNightLockActive)` 入口第一行即判斷 `isNightLockActive`。
   - 一旦 `isNightLockActive == true`：立即終止任何進行中的 `EyeCareBanner`、`PreBreakWarning`、`SedentaryBreakLock`、`PreviewEyeCare`、`TestSedentaryBreak`，將 `WorkElapsed = TimeSpan.Zero`、`CompletedEyeCycles = 0`、`_isIdleResting = false`、`_preBreakBannerDismissed = false`，狀態置為 `YieldedToNightLock`。
   - 夜間鎖結束（`isNightLockActive` 轉回 `false`）後，從 0 重新評估正常狀態。

2. **預覽與測試模式（獨立於工作開關與區間，受夜間鎖讓位約束）**：
   - `bool StartEyeCarePreview(DateTime utcNow, int durationSeconds)`：若處於 `YieldedToNightLock` 或 `SedentaryBreakLock` 或 `TestSedentaryBreak` 則忽略回傳 `false`；否則夾限 `durationSeconds` 至 `5..60`（預設 `10`），設定 `_phaseEndUtc = utcNow.AddSeconds(clamped)`，切入 `PreviewEyeCare`（不覆蓋原本背景累計之 `_workElapsed` 與 `_completedEyeCycles`）。
   - `bool StartSedentaryBreakTest(DateTime utcNow, int durationSeconds)`：若處於 `YieldedToNightLock` 或 `SedentaryBreakLock` 則忽略回傳 `false`；否則夾限 `durationSeconds` 至 `5..60`（預設 `15`），設定 `_phaseEndUtc = utcNow.AddSeconds(clamped)`，切入 `TestSedentaryBreak`。
   - `PreviewEyeCare` 於倒數歸零或呼叫 `DismissCurrentBanner()` 後自動結束；`TestSedentaryBreak` 於倒數歸零或呼叫 `CompleteEmergencyUnlock()` 後自動結束，並將 `LastCompletedTestOutcome` 記錄為 `NaturalTimeout` 或 `EmergencyUnlocked` 供 UI 顯示回饋。

3. **離座自動重置與「待操作重新起算」防呆**：
   - 令 `idleResetThreshold = TimeSpan.FromMinutes(_settings.SedentaryBreakMinutes)`（預設 5 分鐘）。
   - **系統鎖屏／休眠喚醒事件**：提供 `OnSessionLockOrResume(DateTime utcNow)`：
     - 若目前為 `Working`、`EyeCareBanner`、`PreBreakWarning`：立即將 `WorkElapsed = TimeSpan.Zero`、`CompletedEyeCycles = 0`、`_preBreakBannerDismissed = false`，切回 `Working`（收起進行中的懸浮條），並設定 `_lastTickUtc = utcNow`。
     - 若目前為 `SedentaryBreakLock`：不直接取消霸屏（防止透過 `Ctrl+Alt+Del -> 鎖定` 繞過霸屏），仍依真實牆上時間 `_phaseEndUtc` 判定；若離座／休眠後已超過 `_phaseEndUtc`，下一次 `Tick` 會自然結束並重置為 0。
   - **無鍵鼠活動超時（`idleDuration >= idleResetThreshold`）**：
     - 在 `Working`、`EyeCareBanner`、`PreBreakWarning` 狀態下，一旦 `idleDuration >= idleResetThreshold`：
       - 立即重置 `WorkElapsed = TimeSpan.Zero`、`CompletedEyeCycles = 0`、`_preBreakBannerDismissed = false`，退回 `Working` 並設 `_isIdleResting = true`。
       - **關鍵防呆**：只要 `_isIdleResting == true` 且 `idleDuration >= idleResetThreshold`，`WorkElapsed` 鎖定在 `TimeSpan.Zero` 不累加（避免午休無人操作期間又自己跑滿 50 分鐘進霸屏）。
       - 一旦使用者回到電腦動滑鼠或鍵盤（`idleDuration < idleResetThreshold`），`_isIdleResting` 自動轉為 `false`，`WorkElapsed` 從 `00:00` 開始重新平順累計。
   - **大幅時間跳躍保護**：若相鄰兩次 `Tick` 的 `delta = utcNow - _lastTickUtc` 大於等於 `idleResetThreshold`（例如電腦休眠未即時觸發系統事件），於 `Working` / `EyeCareBanner` / `PreBreakWarning` 中同樣視為離座重置（歸零不暴衝）；若 `delta < TimeSpan.Zero`（時鐘回撥）夾為 `TimeSpan.Zero`。

4. **雙軌整數倍計數與 30 秒預告**：
   - 令 `cycleDuration = TimeSpan.FromMinutes(_settings.EyeCareIntervalMinutes)`（`10..120` 分，必然遠大於 30 秒）。
   - 令 `isNextBigBreak = (_completedEyeCycles + 1 >= _settings.SedentaryMultiplier)`。
   - `Working` 累計 `_workElapsed += delta`：
     - `remainingInCycle = cycleDuration - _workElapsed`。
     - 若 `remainingInCycle <= TimeSpan.Zero`：
       - 若 `isNextBigBreak` → 進入 `SedentaryBreakLock`（`_phaseEndUtc = utcNow.AddMinutes(_settings.SedentaryBreakMinutes)`）。
       - 否則 → 進入 `EyeCareBanner`（`_phaseEndUtc = utcNow.AddSeconds(_settings.EyeCareDurationSeconds)`）。
     - 否則若 `isNextBigBreak && remainingInCycle <= TimeSpan.FromSeconds(AppSettings.PreBreakWarningSeconds)`：
       - 進入 `PreBreakWarning`（`_preBreakBannerDismissed = false`）。
   - `PreBreakWarning` 持續累計 `_workElapsed += delta`：
     - 若 `_workElapsed >= cycleDuration` → 進入 `SedentaryBreakLock`。
     - 此階段剩餘預告秒數 `PhaseRemaining = cycleDuration - _workElapsed`。
     - 若使用者點擊 30 秒預告條的 `×`（`DismissCurrentBanner()`）：僅設定 `_preBreakBannerDismissed = true` 隱藏該橫幅，**不跳過** 30 秒後到點進入 `SedentaryBreakLock`！
   - `EyeCareBanner`：
     - `PhaseRemaining = _phaseEndUtc - utcNow`。
     - 到期（`<= TimeSpan.Zero`）或使用者點擊 `×`（`DismissCurrentBanner()`）→ `_completedEyeCycles++`，`_workElapsed = TimeSpan.Zero`，返回 `Working`。
   - `SedentaryBreakLock`：
     - 若已離開工作時間區間（`!_workPolicy.IsWithinWorkWindow(localNow)`）→ 自然結束霸屏，重置 `_completedEyeCycles = 0`、`_workElapsed = TimeSpan.Zero`，進入 `OutsideWorkHours`（避免下班時間到了還被鎖著）。
     - 若 `utcNow >= _phaseEndUtc`（自然歸零）或呼叫 `CompleteEmergencyUnlock(utcNow)` → 重置 `_completedEyeCycles = 0`、`_workElapsed = TimeSpan.Zero`，返回 `Working`（或 `OutsideWorkHours`）。

5. **輸出快照 `SedentaryTickSnapshot`**（不可變值物件）：
   - `SedentaryGuardState State`
   - `SedentaryGuardState PreviousState`
   - `TimeSpan PhaseRemaining`（`EyeCareBanner` / `PreBreakWarning` / `SedentaryBreakLock` / `PreviewEyeCare` / `TestSedentaryBreak` 之剩餘倒數）
   - `TimeSpan TimeUntilNextCycle`（`Working` / `PreBreakWarning` 距離本週期結束之時間）
   - `TimeSpan TimeUntilNextSedentaryBreak`（`Working` / `PreBreakWarning` 距離下次久坐大休息之總時間：`TimeUntilNextCycle + (remainingFullCycles * cycleDuration)`）
   - `bool IsNextCycleSedentaryBreak`
   - `int CompletedEyeCycles`
   - `int SedentaryMultiplier`
   - `int SedentaryBreakMinutes`
   - `bool IsIdleResting`
   - `bool IsPreBreakBannerDismissed`
   - `bool ShouldShowBanner`（`State == EyeCareBanner || State == PreviewEyeCare || (State == PreBreakWarning && !IsPreBreakBannerDismissed)`）
   - `bool ShouldShowOverlay`（`State == SedentaryBreakLock || State == TestSedentaryBreak`）
   - `bool IsTestOrPreview`（`State == PreviewEyeCare || State == TestSedentaryBreak`）

### 3.3 `HoldToUnlockTracker.cs`（長按 3 秒緊急解鎖純邏輯）
將長按 3 秒邏輯從 UI 表單抽離為獨立純類別，方便單元測試精確斷言 `1.5s 放開 → 歸零未解鎖`、`3.0s 持續按住 → 解鎖`。

- **公開常數與屬性**：
  - `public const double RequiredHoldSeconds = 3.0;`
  - `public bool IsHolding { get; private set; }`
  - `public bool IsUnlocked { get; private set; }`
  - `public double HoldElapsedSeconds { get; private set; }`
  - `public double Progress { get; private set; }`（嚴格夾限 `0.0 .. 1.0`）
  - `public double RemainingSeconds { get; }`（`Math.Max(0.0, RequiredHoldSeconds - HoldElapsedSeconds)`）
- **公開方法**：
  - `public void BeginHold(DateTime utcNow)`：記錄 `_holdStartUtc = utcNow`，設定 `IsHolding = true`、`IsUnlocked = false`、`HoldElapsedSeconds = 0.0`、`Progress = 0.0`。
  - `public bool Update(DateTime utcNow)`：
    - 若 `!IsHolding` 回傳 `false`。
    - `double elapsed = (utcNow - _holdStartUtc).TotalSeconds;`（若 `< 0` 夾為 `0`）。
    - 若 `elapsed >= RequiredHoldSeconds`：
      - `HoldElapsedSeconds = RequiredHoldSeconds;`、`Progress = 1.0;`、`IsHolding = false;`、`IsUnlocked = true;` → 回傳 `true`。
    - 否則更新 `HoldElapsedSeconds = elapsed;`、`Progress = elapsed / RequiredHoldSeconds;` → 回傳 `false`。
  - `public void CancelHold()`：若未解鎖（或強制取消），將 `IsHolding = false`、`HoldElapsedSeconds = 0.0`、`Progress = 0.0`、`IsUnlocked = false`。
  - `public void Reset()`：重置全部狀態。

---

## 4. 顯示幾何與 Win32 擴充（`DisplayLayoutHelper.cs` 與 `NativeMethods.cs`）

### 4.1 `DisplayLayoutHelper.cs` 擴充
新增純幾何函式計算懸浮提示條於主螢幕工作區底部正中央之座標：

```csharp
/// <summary>
/// Computes the bottom-center screen location inside the primary monitor's working area
/// (directly above the Windows taskbar, strictly away from the top-right window controls).
/// Cross-platform UI rule: Windows MUST NOT place banners in the top-right corner;
/// future macOS builds MUST NOT place banners in the top-left corner.
/// </summary>
public static Point CalculateBottomCenterBannerLocation(
    Rectangle primaryWorkingArea,
    Size bannerSize,
    int bottomMarginPx)
```
- **計算公式**：
  - `int safeMargin = bottomMarginPx < 0 ? 0 : bottomMarginPx;`
  - `int x = primaryWorkingArea.Left + ((primaryWorkingArea.Width - bannerSize.Width) / 2);`
  - `int y = primaryWorkingArea.Bottom - bannerSize.Height - safeMargin;`
  - 邊界夾限：
    - `if (x < primaryWorkingArea.Left) x = primaryWorkingArea.Left;`
    - `if (y < primaryWorkingArea.Top) y = primaryWorkingArea.Top;`
  - 回傳 `new Point(x, y)`。
- **驗證範例**：
  - 標準 1080p（`primaryWorkingArea = (0, 0, 1920, 1040)`，工作列高 40px）、`bannerSize = (540, 52)`、`bottomMarginPx = 18`：
    - `x = 690`（水平正中，橫幅右緣 `1230` 遠離右上角 `1920`）
    - `y = 970`（工作列正上方 18px，橫幅頂緣 `970` 遠離螢幕頂端 `0`）
  - 支援副螢幕位於左／上方或工作列位於左／頂／右之任意 `rcWork` 座標（包含負偏移或非零 `Left`/`Top`）。

### 4.2 `NativeMethods.cs` 擴充
新增 Win32 常數、結構與 P/Invoke：
- 常數：
  - `public const int WS_EX_NOACTIVATE = 0x08000000;`
  - `public const int WM_MOUSEACTIVATE = 0x0021;`
  - `public const int MA_NOACTIVATE = 3;`
  - `public const int SW_SHOWNOACTIVATE = 4;`
- 結構與 P/Invoke：
  - `[StructLayout(LayoutKind.Sequential)] public struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }`
  - `[DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);`
  - `[DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);`
- 輔助方法：
  - `public static TimeSpan GetIdleDuration()`：
    - 初始化 `LASTINPUTINFO info = new LASTINPUTINFO(); info.cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO));`
    - 呼叫 `GetLastInputInfo(ref info)`；若失敗回傳 `TimeSpan.Zero`。
    - 以無號 32 位元差值計算 `uint elapsedMs = unchecked((uint)Environment.TickCount - info.dwTime);`（防範開機連續超過 24.9 天 `int` 負值溢位）。
    - 回傳 `TimeSpan.FromMilliseconds(elapsedMs)`。
  - `public static Rectangle GetPrimaryMonitorWorkArea()`：
    - 透過既有的 `MonitorFromPoint(new POINT(0, 0), MONITOR_DEFAULTTOPRIMARY)` ＋ `GetMonitorInfo` 讀取 `info.rcWork.ToRectangle()`；失敗回退 `Screen.PrimaryScreen.WorkingArea`。

---

## 5. UI 視窗與協調器設計

### 5.1 `FloatingCareBannerForm.cs`（護眼／30 秒預告不搶焦點懸浮條）

#### 五層「零搶焦點」保證
1. **`ShowWithoutActivation`**：覆寫 `protected override bool ShowWithoutActivation { get { return true; } }`。
2. **視窗延伸樣式 `CreateParams`**：
   ```csharp
   cp.ExStyle |= NativeMethods.WS_EX_NOACTIVATE
               | NativeMethods.WS_EX_TOPMOST
               | NativeMethods.WS_EX_TOOLWINDOW;
   cp.ExStyle &= ~NativeMethods.WS_EX_APPWINDOW;
   ```
   （同時達成不搶焦點、永遠置頂、跨虛擬桌面顯示、不出現在工作列與 `Alt+Tab`）。
3. **非啟用式顯示 `ShowNonActivating()`**：
   - 永遠不呼叫 `Activate()` 或預設 `Show()`；
   - 先建立 Handle（若尚未建立，存取 `IntPtr h = Handle;`），計算底部置中位置後呼叫：
     - `NativeMethods.ShowWindow(Handle, NativeMethods.SW_SHOWNOACTIVATE);`
     - `NativeMethods.SetWindowPos(Handle, NativeMethods.HWND_TOPMOST, loc.X, loc.Y, Width, Height, NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);`
4. **攔截滑鼠啟用 `WM_MOUSEACTIVATE`**：
   - 於 `WndProc` 中攔截 `m.Msg == NativeMethods.WM_MOUSEACTIVATE`，直接設 `m.Result = new IntPtr(NativeMethods.MA_NOACTIVATE); return;`。
   - 確保使用者滑鼠移上懸浮條並點擊右側小 `×` 收起按鈕時，原本正在打字的編輯器／瀏覽器**焦點紋絲不動**！
5. **零焦點自繪小 `×` 收起鈕**：
   - 不放置標準 WinForms `Button` 控制項（避免子控制項嘗試 `Focus()`）；直接在 `OnPaint` 繪製右側柔和圓形 `×` 區域，透過 `OnMouseMove`（更新 hover 狀態與 `Cursors.Hand`）、`OnMouseUp`（判斷左鍵落於 `_closeButtonRect` 內即觸發 `DismissRequested` 事件）完成互動。

#### 樣式與文案（`FloatingBannerKind`）
- `FloatingBannerKind.EyeCare`（正式護眼，深青翡翠風）：
  - 底色：`Color.FromArgb(18, 30, 38)`，外框：`Color.FromArgb(45, 212, 191)`（1.5px），左側 5px 翡翠色條。
  - 文案：`👀 護眼時間：請望向 6 公尺外遠方並多眨眼  —  剩 00:34`
- `FloatingBannerKind.EyeCarePreview`（10 秒預覽，同翡翠風加註標記）：
  - 文案：`【預覽】👀 護眼時間：望向 6 公尺遠方（不搶焦點） — 剩 00:08`
- `FloatingBannerKind.PreBreakWarning`（久坐前 30 秒預告，深琥珀暖色風）：
  - 底色：`Color.FromArgb(38, 28, 16)`，外框：`Color.FromArgb(245, 158, 11)`（1.5px），左側 5px 琥珀色條。
  - 文案：`🚶 30 秒後進入 {M} 分鐘久坐休息，請準備收尾起身  —  倒數 00:24`
- **尺寸與 DPI 自適應**：
  - 96 DPI 基準尺寸約 `560 × 52`（底部邊距 `18px`），依據 `CreateGraphics().DpiX / 96f`（或主螢幕縮放比）自動縮放尺寸與圓角半徑（`12px`），且寬度夾限不超過 `primaryWorkingArea.Width - 32`，確保在 100%~200% DPI 與各種解析度下皆清晰不截字。

### 5.2 `SedentaryBreakOverlayForm.cs`（久坐全螢幕霸屏＋長按 3 秒緊急解鎖）

- **視覺與多螢幕覆蓋**：
  - 沿用 `LockOverlayForm` 驗證成熟的多螢幕覆蓋機制：`FormBorderStyle.None`、`WS_EX_TOOLWINDOW | WS_EX_TOPMOST`、`WM_GETMINMAXINFO` 放寬最大寬高、`ApplyVirtualScreenBoundsAndTopmost()`、`OnFormClosing` 防 `Alt+F4`（除非 `_allowClose == true`）。
  - **滑鼠游標保持完全可見**：`Cursor = Cursors.Default`，絕不建立透明隱藏游標！
  - **護眼深靛藍背景**：`Color.FromArgb(15, 23, 42)`（`#0F172A`），與夜間睡眠鎖之純黑（`#000000`）形成一眼可辨的區隔。
  - 所有元素繪製於 `DisplayLayoutHelper.ComputePrimaryRectInOverlay(_primaryBounds, _virtualBounds)` 範圍內，並依 `scale = Clamp(primaryRect.Height / 1080f, 0.65f, 1.5f)` 縮放字體與間距：
    1. 測試模式徽章（僅 `isTestMode == true`）：`【15 秒久坐霸屏測試】背景程式持續運行且不靜音 — 可實測長按下方按鈕 3 秒解鎖`
    2. 溫和標題：`起來動一動，讓眼睛與身體休息一下`
    3. 醒目倒數（薄荷冰藍 `Color.FromArgb(125, 211, 252)`）：`還有 04:38 後回來繼續做事`
    4. 4 張衛教行動建議卡（橫向 4 欄，每欄深藍灰卡片 `#1E293B`＋柔邊框 `#334155`）：
       - `👀 望向遠方` / `看 6 公尺外目標並多眨眼`
       - `🚶 起身走動` / `離開椅子活絡下肢循環`
       - `💧 喝一杯水` / `補充水分緩解疲勞`
       - `🧘 伸展肩頸` / `慢轉肩頸放鬆腰背`
    5. 「機器不停工」安心副標（淺灰）：`背景運行中的程式與音訊皆不受影響 — 人休息，機器繼續為您工作`
    6. **長按 3 秒緊急解鎖自繪互動按鈕**（主螢幕正下方，寬約 `340 * scale`、高約 `54 * scale`）：
       - 內嵌 `HoldToUnlockTracker _holdTracker = new HoldToUnlockTracker()` 與 `System.Windows.Forms.Timer _holdAnimTimer`（`Interval = 30`，僅按住時啟動，放開即停止）。
       - `OnMouseDown`（左鍵且落於 `_unlockButtonRect`）：呼叫 `_holdTracker.BeginHold(DateTime.UtcNow)`、設 `Capture = true`、啟動 `_holdAnimTimer`、重繪。
       - `OnMouseMove`：若正在按住但游標移出 `_unlockButtonRect`，立即呼叫 `CancelHoldAndStopTimer()` 歸零進度（防拖離誤觸）；非按住時更新滑鼠 hover 狀態與 `Cursors.Hand` / `Cursors.Default`。
       - `OnMouseUp` / `OnMouseCaptureChanged` / `OnDeactivate`：若尚未解鎖，立即 `CancelHoldAndStopTimer()`，進度歸 0。
       - `_holdAnimTimer.Tick`：呼叫 `bool unlocked = _holdTracker.Update(DateTime.UtcNow)`；重繪平滑從左至右填充之琥珀色進度條與文字 `持續按住緊急解鎖... 剩 2.4 秒`；若 `unlocked == true`，停止計時器並觸發 `public event Action EmergencyUnlocked;`。

### 5.3 `SedentaryBreakController.cs`（日間霸屏與懸浮條協調器）
- **單一職責**：接收 `SedentaryTickSnapshot`，宣告式管理：
  - `FloatingCareBannerForm _bannerForm`
  - `SedentaryBreakOverlayForm _overlayForm`
  - `KeyboardHook _keyboardHook`
- **絕對隔離宣言**：**不持有、不呼叫 `MouseLocker`、`ProcessBlocker`、`WindowsMuteGuard`**。
- **事件回呼**：
  - `public event Action BannerDismissRequested;`（使用者點擊懸浮條小 `×`）
  - `public event Action EmergencyUnlockCompleted;`（使用者長按 3 秒完成解鎖）
- **`ApplySnapshot(SedentaryTickSnapshot snapshot)` 邏輯**：
  1. **管理懸浮條**：
     - 若 `snapshot.ShouldShowBanner` 且 `!snapshot.ShouldShowOverlay`：確保 `_bannerForm` 已建立、更新樣式與倒數、以 `ShowNonActivating()` 置於主螢幕工作區底部正中央。
     - 否則：若 `_bannerForm != null`，安全隱藏／關閉並釋放。
  2. **管理久坐霸屏與鍵盤攔截**：
     - 若 `snapshot.ShouldShowOverlay`：
       - 先確保 `_bannerForm` 已隱藏關閉。
       - 若 `_overlayForm == null || _overlayForm.IsDisposed`：建立 `SedentaryBreakOverlayForm(isTestMode: snapshot.State == SedentaryGuardState.TestSedentaryBreak)`、訂閱 `EmergencyUnlocked`、呼叫 `Show()`、`ApplyVirtualScreenBoundsAndTopmost()`、`Activate()`。
       - 更新倒數 `UpdateCountdown(snapshot.PhaseRemaining)` 並維持 `ApplyVirtualScreenBoundsAndTopmost()`。
       - 若 `!_keyboardHook.IsInstalled`，呼叫 `_keyboardHook.Install()`（攔截 `Win`/`Alt+Tab`/`Alt+F4`/`Esc` 等，保留 `Ctrl+Alt+Del`）。
     - 否則：
       - 若 `_keyboardHook.IsInstalled`，優先 `Uninstall()` 歸還鍵盤！
       - 若 `_overlayForm != null`，呼叫 `AllowCloseAndClose()` 並 `Dispose()`，清空參考。
- **`ForceReleaseAll()`**：
  - 立即卸載 `_keyboardHook`、關閉 `_overlayForm` 與 `_bannerForm`（供夜間睡眠鎖優先讓位、`Dispose()`、`ProcessExit` 呼叫，冪等且安全吞掉清理例外）。

---

## 6. 主程序協調與系統匣整合（`SleepEnforcerAppContext.cs`）

### 6.1 生命週期與事件接線
- 建構子新增初始化：
  - `_sedentaryStateMachine = new SedentaryBreakStateMachine(_settings, DateTime.Now, DateTime.UtcNow);`
  - `_sedentaryController = new SedentaryBreakController();`
  - 訂閱 `_sedentaryController.BannerDismissRequested` → `_sedentaryStateMachine.DismissCurrentBanner(DateTime.UtcNow); EvaluateState();`
  - 訂閱 `_sedentaryController.EmergencyUnlockCompleted` → 呼叫 `HandleSedentaryEmergencyUnlock()`（觸發 `_sedentaryStateMachine.CompleteEmergencyUnlock(DateTime.UtcNow)`、立即 `_sedentaryController.ForceReleaseAll()`、若為 15 秒測試模式則重新開啟設定視窗並顯示「已透過長按 3 秒緊急解鎖」提示）。
- 系統事件強化：
  - `OnSessionSwitch`：若 `e.Reason == SessionSwitchReason.SessionLock || e.Reason == SessionSwitchReason.SessionUnlock`，先呼叫 `_sedentaryStateMachine.OnSessionLockOrResume(DateTime.UtcNow)` 再 `EvaluateState()`。
  - `OnPowerModeChanged`：若 `e.Mode == PowerModes.Suspend || e.Mode == PowerModes.Resume`，呼叫 `_sedentaryStateMachine.OnSessionLockOrResume(DateTime.UtcNow)` 再 `EvaluateState()`。
  - `OnDisplaySettingsChanged`：通知 `_sedentaryController.RefreshGeometry()` 再 `EvaluateState()`（螢幕熱插拔或 DPI 切換時重新置中底部懸浮條與多螢幕霸屏）。
- `Dispose()` 與 `OnProcessExit`：確保呼叫 `_sedentaryController.ForceReleaseAll()` 及 `_sedentaryController.Dispose()`，絕不殘留低階鍵盤 Hook。

### 6.2 `EvaluateState()` 嚴格優先權順序
每 `250ms`（`_pollTimer.Tick`）執行：
1. **判斷夜間鎖是否啟用或即將進入**：
   - `bool isNightTestActive = _testLockEndUtc.HasValue && (_testLockEndUtc.Value - utcNow) > TimeSpan.Zero;`
   - `TimeSpan nightRemaining = _schedulePolicy.GetRemainingLockDuration(now);`
   - `bool isNightLockActive = isNightTestActive || nightRemaining > TimeSpan.Zero;`
2. **若 `isNightLockActive == true`（夜間睡眠鎖最高優先權）**：
   - **第一時間讓位**：執行 `_lastSedentarySnapshot = _sedentaryStateMachine.Tick(now, utcNow, TimeSpan.Zero, true);` 並呼叫 `_sedentaryController.ForceReleaseAll();`（保證日間 `KeyboardHook` 與所有視窗在夜間鎖啟動前就已完全清除）。
   - 接著執行既有夜間測試鎖或排程鎖邏輯，直接 `return`。
3. **若夜間測試鎖剛到期**：沿用既有邏輯結束夜間測試鎖、復原靜音、顯示設定頁與提示，並同步更新日間狀態機。
4. **若夜間排程鎖剛結束**：退出夜間鎖與復原靜音，檢查睡前預警 `CheckPreLockNotifications(now)`。
5. **執行日間工作久坐與護眼狀態機**：
   - 讀取 `TimeSpan idleDuration = NativeMethods.GetIdleDuration();`
   - 呼叫 `SedentaryTickSnapshot snap = _sedentaryStateMachine.Tick(now, utcNow, idleDuration, false);`
   - 偵測 `snap.PreviousState == SedentaryGuardState.TestSedentaryBreak && snap.State != SedentaryGuardState.TestSedentaryBreak`：
     - 先 `_sedentaryController.ApplySnapshot(snap);`（立刻撤下霸屏與鍵盤 Hook，確保 1 秒內歸還控制權）；
     - 再更新系統匣視覺，開啟設定視窗並切至「工作久坐護眼」分頁，彈出測試完成確認框（區分自然倒數歸零或長按 3 秒緊急解鎖）。
   - 一般情況：呼叫 `_sedentaryController.ApplySnapshot(snap);` 並刷新系統匣提示文字。

### 6.3 系統匣選單與 Tooltip 更新
- 於 `_trayMenu` 的 `_statusMenuItem` 下方新增 `_workGuardStatusMenuItem`（`Enabled = false`）：
  - `Disabled`：`工作護眼：已停用`
  - `OutsideWorkHours`：`工作護眼：非工作時段（09:00 – 18:00）`
  - `YieldedToNightLock`：`工作護眼：夜間睡眠鎖優先中`
  - `Working`（且 `IsIdleResting`）：`工作護眼：離座重置待命中`
  - `Working`（倍率=1）：`工作護眼：距久坐大休息 {MM:SS}`
  - `Working`（倍率>=2）：`工作護眼：距護眼 {MM:SS} ／ 久坐 {MM:SS}`
  - `EyeCareBanner` / `PreviewEyeCare`：`工作護眼：護眼懸浮提示中（剩 {MM:SS}）`
  - `PreBreakWarning`：`工作護眼：久坐休息 30 秒預告中（剩 {MM:SS}）`
  - `SedentaryBreakLock` / `TestSedentaryBreak`：`工作護眼：久坐大休息中（剩 {MM:SS}）`
- 開啟設定選單鎖定規則：`_openSettingsMenuItem.Enabled = !_lockController.IsLocked && !_sedentaryController.IsOverlayActive;`（霸屏期間禁止透過系統匣偷開設定視窗）。
- `NotifyIcon.Text`（嚴格截斷 `<= 63` 字元）：依序反映夜間鎖定、久坐大休息中、或待機雙守護狀態。

---

## 7. 深色雙分頁設定介面設計（`SettingsForm.cs`）

### 7.1 解決開放問題（`requirements.md` §7）
放棄原生 WinForms `TabControl`（在深色主題下會產生無法消除的白色系統邊框），改採**自繪深色雙分頁切換列（Segmented Dark Tab Bar）＋ 雙 Panel 容器切換 ＋ 共用底部 Footer**，兼具現代質感、零白邊、低記憶體與完美相容既有 `EnsureFitsWithinWorkingArea()` 高 DPI 防裁切捲動保護。

### 7.2 視窗規格與座標配置（96 DPI 基準）
- `ClientSize = new Size(560, 812)`（`AutoScaleMode = AutoScaleMode.Dpi`，`AutoScaleDimensions = new SizeF(96F, 96F)`）。
- 標題：`SleepEnforcer — 全天候健康守護設定`（Header 主標：`SleepEnforcer 全天候健康守護`）。
- 區塊 Y 軸配置：
  - `y = 12..62`：Header 標題 ＋ 動態狀態橫幅（`_statusBanner`，隨當前分頁切換顯示夜間下次鎖定倒數或工作久坐守護即時狀態）。
  - `y = 68..106`（高 38px）：雙分頁切換列（`cardWidth = 524`，兩顆按鈕各寬 `260px`，間距 `4px`）：
    - `_btnTabNight`：`🌙 夜間睡眠守護`（選中態 `AccentBlue`，未選中態 `CardColor`）
    - `_btnTabWork`：`☀️ 工作久坐護眼`（選中態 `AccentTeal = Color.FromArgb(13, 148, 136)`，未選中態 `CardColor`）
  - `y = 114..750`（高 636px）：內容區，同時放置兩個座標與尺寸完全相同的容器 Panel（`Location = (18, 114), Size = (524, 636)`），切換分頁時透過 `Visible` 互換：
    - **分頁 1：`_panelNightTab`**（100% 完整保留現有 3 張卡片與全部控制項、事件、舒眠音樂試聽與夜間霸屏測試）：
      - Card 1（`y = 0, h = 212`）：`1. 睡眠鎖定排程`
      - Card 2（`y = 224, h = 282`）：`2. 提醒、舒眠音樂與防繞過保護`
      - Card 3（`y = 518, h = 112`）：`3. 立即測試睡眠霸屏（無需等待半夜）`
    - **分頁 2：`_panelWorkTab`**（3 張對稱深色卡片，總高 630px）：
      - **Card A（`y = 0, h = 176`）：`1. 工作時間區間`**
        - 總開關：`_chkSedentaryEnabled`（`啟用工作時段久坐與護眼守護`，位置右側對齊）
        - 時間列：`開始工作：` `_dtpWorkStart`（`HH:mm` `ShowUpDown=true`）～ `結束工作：` `_dtpWorkEnd`（`HH:mm` `ShowUpDown=true`）＋ 即時班表標籤 `_lblWorkWindowHint`（如 `工作時段 09:00 – 18:00`、`（跨午夜班表）`，或當起訖相同時以紅字警示 `開始與結束時間不可相同`）
        - 星期列：`啟用星期：` 一～日 7 顆 `_workDayCheckBoxes[0..6]` ＋ `平日` / `每天` 快捷鍵
        - 註解小字：`支援跨午夜班表（例 22:00 – 06:00），依開始工作時所屬星期判定。`
      - **Card B（`y = 188, h = 304`）：`2. 雙軌休息節奏與全參數`**
        - 快速預設列：`推薦節奏：` 三顆快捷按鈕：
          - `心流平衡 (25分/×2)` → `25 / 40 / 2 / 5`
          - `嚴格衛教 (20分/×3)` → `20 / 40 / 3 / 5`
          - `深度心流 (50分/×1)` → `50 / 40 / 1 / 5`
        - 2×2 參數調整網格（皆附範圍提示，即時更新換算摘要）：
          - 左上：`護眼間隔：` `_nudEyeInterval` (`10..120`, Increment `5`) `分鐘`
          - 右上：`護眼時長：` `_nudEyeDuration` (`15..180`, Increment `5`) `秒`
          - 左下：`久坐倍率：` `_nudSedentaryMultiplier` (`1..6`, Increment `1`) `倍（每第 N 次）`
          - 右下：`久坐休息：` `_nudSedentaryBreakMinutes` (`1..30`, Increment `1`) `分鐘`
        - 即時換算摘要盒（深底 `InputBgColor` 內框，高度 42px，文字 `_lblSedentarySummary` 採亮青色粗體 `Color.FromArgb(94, 234, 212)`）：
          - 即時顯示 `draft.FormatSedentaryRhythmSummary()`
        - 說明文（2 行 `TextSecondary` 8.3pt）：
          - `• 護眼採主螢幕底部正中央不搶焦點提示條；久坐前 30 秒預告後全螢幕霸屏（不殺背景程式、不靜音、長按 3 秒可緊急解鎖）。`
          - `• 離座超過久坐時長或鎖屏／休眠喚醒自動重置計時；夜間睡眠鎖優先權永遠最高。`
      - **Card C（`y = 504, h = 126`）：`3. 即時預覽與安全測試（免等 50 分鐘）`**
        - 說明文：`立即驗證護眼懸浮條位置與不搶焦點效果，或啟動 15 秒久坐霸屏實測「長按 3 秒緊急解鎖」（絕不關閉任何背景程式、不動系統音量）。`
        - 左按鈕 `_btnPreviewEyeCare`：`👀 預覽護眼懸浮條（10 秒）`（`AccentTeal`）
        - 右按鈕 `_btnTestSedentaryBreak`：`🚶 立即測試久坐霸屏（15 秒）`（`AccentAmber`）
  - `y = 758..800`：共用 Footer（`_lblSaveFeedback` ＋ `儲存設定` ＋ `縮小至系統匣`）。

### 7.3 互動細節
- **儲存設定**：一次打包兩分頁全部控制項生成 `AppSettings` 並透過 `_onSaveSettings(updated)` 寫入 `settings.json`，立即套用至夜間排程與日間狀態機。
- **預覽護眼懸浮條（10 秒）**：
  - 不需隱藏 `SettingsForm`，直接觸發 `_onRequestPreviewEyeCare()`！使用者可以馬上看到主螢幕底部正中央浮出翡翠色護眼條，同時可以繼續在設定視窗裡點選或打字，直觀驗證「零搶焦點」與小 `×` 收起。
- **立即測試久坐霸屏（15 秒）**：
  - 先跳 `MessageBox` 簡短說明（將全螢幕覆蓋 15 秒、背景程式與音量皆不受影響、滑鼠保持可見、可長按底部按鈕 3 秒測試緊急解鎖，或等待 15 秒自動歸還），確認後停止試聽音樂、隱藏 `SettingsForm`、呼叫 `_onRequestTestSedentaryBreak(15)`。
- **分頁記憶與切換 API**：
  - 提供 `public void SelectTab(bool workTab)` 供 `SleepEnforcerAppContext` 在 15 秒久坐測試結束後自動帶回「工作久坐護眼」分頁。

---

## 8. 版本升級與發布方案

- **版本號升級**：`src/AssemblyInfo.cs`
  - `[assembly: AssemblyVersion("2.2.0.0")]`
  - `[assembly: AssemblyFileVersion("2.2.0.0")]`
  - `[assembly: AssemblyDescription("Windows Forced Sleep Guardian & Workday Sedentary/Eye-Care Daemon with GUI Settings")]`
- **建置與鎖檔保護**：
  - 建置指令：`.\build.ps1 -OutPath "dist\SleepEnforcer-v2.2.0.exe"`（保護本機現役 `dist\SleepEnforcer.exe` 不被覆寫或終止）。
  - 測試指令：`.\test.ps1`（將 `WorkSchedulePolicy.cs`, `SedentaryBreakStateMachine.cs`, `HoldToUnlockTracker.cs` 加入 `test.ps1` 的 `$sources` 清單）。
- **GitHub Release 發布**：
  - Tag：`v2.2.0`（設為 Latest，不影響 `android-v1.1.0`）。
  - 上傳資產：`dist\SleepEnforcer-v2.2.0.exe#SleepEnforcer.exe`（確保下載連結為標準 `SleepEnforcer.exe`）。
  - 發布後實測 Release 頁與直連下載 URL 皆回傳 HTTP 200，並紀錄檔案大小與 SHA-256。

---

## 9. 建議子任務拆解清單（T1～T4）

| 子任務 | 範圍與修改檔案 | 相依 | 可驗證驗收條件 |
|---|---|---|---|
| **T1：設定擴充與純領域排程／狀態機引擎** | **修改**：`src/AppSettings.cs`, `src/DisplayLayoutHelper.cs`, `test.ps1`, `tests/SleepEnforcerTests.cs`<br>**新增**：`src/WorkSchedulePolicy.cs`, `src/SedentaryBreakStateMachine.cs`, `src/HoldToUnlockTracker.cs` | 無 | 1. `AppSettings` 支援 9 個新欄位、`v2.1.0` 舊檔無損升級、4 項參數夾限、3 組預設與摘要格式化。<br>2. `WorkSchedulePolicy` 通過同日、跨午夜、星期篩選、`Start==End` 邊界測試。<br>3. `SedentaryBreakStateMachine` 通過雙軌整數倍（`N=1,2,3`）、30 秒預告、手動收起 `×`（護眼推進／預告不跳過霸屏）、離座超時與喚醒重置＋防重複累計、夜間鎖最高優先權讓位（含中斷預覽與測試）、預覽與測試模式測試。<br>4. `HoldToUnlockTracker` 通過 1.5s 放開歸零、3.0s 解鎖測試。<br>5. `DisplayLayoutHelper.CalculateBottomCenterBannerLocation` 通過標準/負座標/高 DPI 斷言位於底部正中央且遠離右上角。<br>6. `.\test.ps1` 全數通過、`/warn:4 /warnaserror+` 零警告。 |
| **T2：Win32 擴充、不搶焦點懸浮條、久坐霸屏視窗與主程序協調** | **修改**：`src/NativeMethods.cs`, `src/SleepEnforcerAppContext.cs`<br>**新增**：`src/FloatingCareBannerForm.cs`, `src/SedentaryBreakOverlayForm.cs`, `src/SedentaryBreakController.cs` | 依賴 T1 | 1. `NativeMethods` 補齊 `GetLastInputInfo`（防 24.9 天溢位）、`ShowWindow(SW_SHOWNOACTIVATE)`、`WS_EX_NOACTIVATE`、`WM_MOUSEACTIVATE`、`GetPrimaryMonitorWorkArea()`。<br>2. `FloatingCareBannerForm` 具備 5 層零搶焦點防護、雙視覺風格與自繪不搶焦點 `×` 按鈕。<br>3. `SedentaryBreakOverlayForm` 多螢幕深靛藍覆蓋、可見滑鼠、4 項衛教行動、倒數與平滑 3 秒長按解鎖按鈕。<br>4. `SedentaryBreakController` **零參照** `MouseLocker` / `ProcessBlocker` / `WindowsMuteGuard`；`LockOverlayForm.cs` 與 `LockSessionController.cs` **零異動**。<br>5. `SleepEnforcerAppContext` 整合日間狀態機、夜間鎖讓位、系統鎖屏／休眠喚醒重置與系統匣雙狀態顯示。<br>6. `.\build.ps1 -OutPath "dist\SleepEnforcer-v2.2.0.exe"` 與 `.\test.ps1` 全部通過零警告。 |
| **T3：雙分頁深色設定介面重構與升版 `v2.2.0`** | **修改**：`src/SettingsForm.cs`, `src/SleepEnforcerAppContext.cs`, `src/AssemblyInfo.cs` | 依賴 T2 | 1. `SettingsForm` 改為無白邊深色雙分頁切換列（`🌙 夜間睡眠守護` \| `☀️ 工作久坐護眼`），夜間分頁功能 100% 保留無回歸。<br>2. 工作分頁完整提供工作區間＋跨午夜提示、星期勾選＋平日／每天、3 組衛教預設按鈕、4 組全範圍 `NumericUpDown`、即時換算摘要盒、10 秒護眼預覽與 15 秒久坐霸屏測試按鈕。<br>3. 共用 Footer 一次儲存雙分頁設定；高 DPI `EnsureFitsWithinWorkingArea()` 完整防裁切。<br>4. `AssemblyInfo.cs` 升版至 `2.2.0.0`，`.\build.ps1 -OutPath "dist\SleepEnforcer-v2.2.0.exe"` 成功產出單檔且 `FileVersion == 2.2.0.0`。 |
| **T4：獨立 QA 規格驗收、紅線稽核與 `v2.2.0` GitHub Release 發布** | **修改**：`tests/SleepEnforcerTests.cs`（視需補 QA 驗收案例）<br>**發布**：GitHub Release `v2.2.0`（Latest） | 依賴 T3 | 1. 逐條核驗 `requirements.md` 故事 1～5 與反目標（靜態稽核確認無 `ProcessBlocker`/靜音/滑鼠鎖定於久坐路徑、`LockOverlayForm` 無緊急解鎖、無 `android/` 異動、無終止現役 `dist\SleepEnforcer.exe`）。<br>2. `.\test.ps1` 與 `.\build.ps1 -OutPath "dist\SleepEnforcer-v2.2.0.exe"` 全數通過零警告。<br>3. 發布 GitHub Release `v2.2.0`（資產命名 `SleepEnforcer.exe`），實測 Release 頁與下載連結 HTTP 200 並產出驗收報告與 SHA-256。 |

---

## 10. 風險與緩解對策

| 風險 | 緩解策略 |
|---|---|
| 護眼懸浮條彈出或點擊 `×` 搶走編輯器焦點 | 採用 5 層零搶焦點設計（`ShowWithoutActivation` + `WS_EX_NOACTIVATE` + `SW_SHOWNOACTIVATE` + `WM_MOUSEACTIVATE -> MA_NOACTIVATE` + 自繪無子控制項 `×`）。 |
| 夜間鎖與日間久坐同時觸發造成雙 `KeyboardHook` 或雙全螢幕重疊 | `EvaluateState()` 永遠先判定 `isNightLockActive`，為 `true` 時立即先呼叫 `SedentaryBreakController.ForceReleaseAll()` 再啟動夜間鎖，從排程與執行順序雙重杜絕衝突。 |
| 午休離座超過 50 分鐘，計時重置後又在無人狀態下重新累計並鎖定 | 狀態機引入 `_isIdleResting` 鎖存：空閒達門檻重置為 0 後鎖住不累加，直到 `idleDuration` 降回門檻以下（使用者真正回座操作）才重新起算。 |
| C# 5.0 舊編譯器 `/warnaserror+` 編譯失敗 | 設計書明列禁止語法清單；每張子任務都必須實際執行 `.\test.ps1` 與 `.\build.ps1 -OutPath ...` 驗證零警告。 |
| 高 DPI（125%/150%/175%）或 1366×768 螢幕導致雙分頁視窗底部裁切 | 沿用並驗證 `AutoScaleMode.Dpi` 與 `EnsureFitsWithinWorkingArea()` 自動捲動與置中機制，且雙分頁高度與原 `v2.1.0` 視窗接近。 |
| 覆寫使用中 `dist\SleepEnforcer.exe` 導致檔案鎖定失敗或中斷現役守護 | 全程透過 `build.ps1 -OutPath "dist\SleepEnforcer-v2.2.0.exe"` 建置，發布時以 `#SleepEnforcer.exe` 指定下載檔名。 |
