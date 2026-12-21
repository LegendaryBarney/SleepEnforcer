# R-20261218-audio-experience 技術設計書：跨平台睡前舒眠音樂提醒與鎖屏自動靜音

> 對應需求規格：[requirements.md](requirements.md)　　關聯任務：#12  
> 適用平台：Windows 10/11（`v2.1.0` / .NET Framework 4.x）＋ Android 16/17（`android-v1.1.0` / `minSdk=36, targetSdk=36`）  
> 撰寫角色：系統架構師　　狀態：定稿待派工

---

## 1. 總覽與核心架構約束

本設計將 **階段 2（Windows 電腦版）** 與 **階段 3（Android 手機版）** 的音訊體驗整合為一套行為完全對稱的跨平台架構，核心達成四項能力：

1. **三段式睡前提醒方式**：`AudioOnly`（僅舒眠音樂，新預設）、`AudioAndNotification`（音樂＋通知）、`NotificationOnly`（僅通知）。
2. **完全離線程式內合成舒眠旋律**：零外部音檔、零第三方依賴；主提醒 `11.0` 秒、最後 1 分鐘收尾 `5.5` 秒，支援 `10%..100%` 音量控制、設定頁即時試聽／停止、進入鎖屏即時中斷。
3. **鎖屏自動靜音與跨重開機 1 秒內精準還原**：Windows 透過 Core Audio COM Interop 控制系統主音量靜音；Android 嚴格僅控制 `AudioManager.STREAM_MUSIC`（媒體聲道），絕不動來電鈴聲、通話音量與鬧鐘。
4. **無損升級與同步發布**：完整向下相容舊版 `settings.json` 與 Android `v1.0.0` DataStore；同步交付 Windows `v2.1.0`（Latest）與 Android `android-v1.1.0`（`versionCode = 3`，支援覆蓋升級）。

### 1.1 不可違反的環境與合規紅線

| 平台 | 紅線約束 | 落實機制 |
|---|---|---|
| **Windows 編譯與語法** | 使用原生 `.NET Framework 4.x` `csc.exe`（**C# 5.0 語法上限**）且啟用 `/warn:4 /warnaserror+` | 嚴禁使用 `?.`、`$"..."`、`nameof()`、expression-bodied `=>`、auto-property initializer、`out var`、value tuple、pattern matching 等 C# 6+ 語法。 |
| **Windows 零相依單檔** | 僅引用 `System.dll`、`System.Drawing.dll`、`System.Windows.Forms.dll`、`System.Runtime.Serialization.dll` | 舒眠音樂採純 C# PCM/WAV 記憶體串流＋`System.Media.SoundPlayer`；主音量靜音採手寫 COM Interop（`IMMDeviceEnumerator` / `IAudioEndpointVolume`），維持單一 `SleepEnforcer.exe`。 |
| **Windows 現役鎖檔防護** | 使用者本機 `dist\SleepEnforcer.exe` 目前常駐守護運行中 | `build.ps1` 新增可選 `-OutPath` 參數（預設仍為 `dist\SleepEnforcer.exe`），CI／本機驗證與 Release 打包編譯至暫存路徑，絕不暴力 `Stop-Process` 終止使用者現役程式。 |
| **Android 16/17 離線隱私** | `compileSdk = 36, minSdk = 36, targetSdk = 36`；100% 離線零新增敏感權限 | 嚴禁新增 `INTERNET`、`ACCESS_NETWORK_STATE`、`READ_PHONE_STATE`、`QUERY_ALL_PACKAGES`、`ACCESS_NOTIFICATION_POLICY`（勿擾特權）；Manifest 維持零新增 `<uses-permission>`。 |
| **Android 聲道隔離底線** | 鎖屏靜音絕對不可影響來電、緊急通話與隔天起床鬧鐘 | 程式碼中傳給 `AudioManager.setStreamVolume` 的唯一合法 stream 為 `AudioManager.STREAM_MUSIC`；通話／響鈴檢查僅讀免權限之 `AudioManager.mode`。 |

### 1.2 跨平台模組全景圖

```mermaid
flowchart LR
    subgraph WIN["Windows (.NET Framework 4.x / C# 5.0)"]
        W_UI["SettingsForm.cs<br/>(提醒方式/音量滑桿/試聽/自動靜音)"]
        W_SET["AppSettings.cs + ReminderMode.cs<br/>(settings.json + OnDeserializing 相容)"]
        W_SYN["SleepMelodySynthesizer.cs<br/>(22.05kHz 16-bit PCM/WAV)"]
        W_PLY["WindowsSleepMelodyPlayer.cs<br/>(SoundPlayer + MemoryStream)"]
        W_MUT["WindowsMuteGuard.cs<br/>(mute-state.json 跨重開機復原)"]
        W_COM["CoreAudioMuteBackend.cs<br/>(IMMDeviceEnumerator / IAudioEndpointVolume)"]
        W_CTX["SleepEnforcerAppContext.cs<br/>(核心排程與生命週期中樞)"]

        W_UI --> W_CTX
        W_CTX --> W_SET
        W_CTX --> W_PLY --> W_SYN
        W_CTX --> W_MUT --> W_COM
    end

    subgraph AND["Android 16/17 (:core-domain + :app)"]
        A_DOM[":core-domain<br/>SleepSettings / ReminderMode /<br/>SleepMelodySynthesizer"]
        A_REPO["SettingsRepository.kt<br/>(DataStore 設定 + 靜音復原快照)"]
        A_PLY["AndroidSleepMelodyPlayer.kt<br/>(AudioTrack MODE_STREAM + AudioFocus)"]
        A_MUT["MediaMuteGuard.kt<br/>(STREAM_MUSIC 隔離 + 跨重開機復原)"]
        A_CRD["SleepEngineCoordinator.kt<br/>(Mutex 狀態流 + BootRecoveryWorker)"]
        A_UI["MainActivity / MainViewModel /<br/>ScheduleConfigCard / SafeTestCard"]

        A_UI --> A_CRD
        A_CRD --> A_DOM
        A_CRD --> A_REPO
        A_CRD --> A_PLY --> A_DOM
        A_CRD --> A_MUT --> A_REPO
    end
```

---

## 2. 跨平台統一領域模型與向下相容升級策略

### 2.1 統一參數規格表

| 概念 | Windows (`AppSettings.cs`) | Android (`SleepSettings.kt`) | 型別／枚舉值 | 合法範圍 | 預設值 | 非法值正規化規則 |
|---|---|---|---|---|---|---|
| **睡前提醒方式** | `ReminderMode`（JSON 存字串，搭配 `ReminderModeKind` 枚舉） | `reminderMode: ReminderMode`（DataStore 存 `name` 字串） | `AudioOnly`、`AudioAndNotification`、`NotificationOnly` | 上述 3 值 | `AudioOnly` | `null`、空白或未知字串 → 降級為 `AudioOnly`（絕不拋出反序列化例外） |
| **舒眠音樂音量** | `MusicVolumePercent` (`int`) | `musicVolumePercent: Int` | 整數百分比 | `10..100` | `60` | `< 10` 或 `> 100` → 回落為安全預設值 **`60`**（對齊需求故事 2） |
| **鎖屏自動靜音** | `AutoMuteOnLock` (`bool`) | `autoMuteOnLock: Boolean` | 布林值 | `true` / `false` | `true` | 舊檔缺失此鍵時維持 `true` |

> **設計強調（越界音量規則）**：需求規格故事 2 明訂「輸入或讀取到超出範圍（如 `<10` 或 `>100`）的音量值或無效提醒方式，系統自動正規化為安全預設值（音量 `60%`、僅舒眠音樂）」。因此 `Sanitize()` / `sanitized()` 必須對 `< 10 || > 100` 回落為 `60`（而非夾限至 10 或 100），與既有 `StartHour`（回落 `1`）及 `PreWarningMinutes`（回落 `5`）保持完全一致的語意；UI 滑桿本身範圍固定為 `10..100`，確保正常拖曳皆在合法範圍內。

### 2.2 提醒方式分派語意矩陣

雙平台統一採用以下決策表（當 `ScheduleEnabled == false` 或 `PreWarningMinutes == 0` 時，兩者皆不觸發）：

| `ReminderMode` | `PlaysAudio` | `ShowsNotification` | 主預警（5/10/15 分鐘前） | 最後 1 分鐘提醒 |
|---|---|---|---|---|
| `AudioOnly`（預設） | `true` | `false` | 播放 `11.0s` 主旋律；**不彈系統通知** | 播放 `5.5s` 收尾旋律；**不彈系統通知** |
| `AudioAndNotification` | `true` | `true` | 播放 `11.0s` 主旋律 ＋ 發送系統通知 | 播放 `5.5s` 收尾旋律 ＋ 發送系統通知 |
| `NotificationOnly` | `false` | `true` | 僅發送系統通知（完全不出聲） | 僅發送系統通知（完全不出聲） |

### 2.3 Windows `DataContractJsonSerializer` 向下相容防坑設計（關鍵）

`.NET Framework` 的 `DataContractJsonSerializer.ReadObject()` 底層使用 `FormatterServices.GetUninitializedObject()`，**不會呼叫類別建構子**。若直接新增 `bool AutoMuteOnLock` 與 `int MusicVolumePercent`，讀取舊版 `v2.0.0` 的 `settings.json`（不含這 3 個鍵）會發生嚴重退化：`AutoMuteOnLock` 變成 `false`、`MusicVolumePercent` 變成 `0`。

**強制採用的防護機制**：
1. 在 `AppSettings` 內宣告 `[OnDeserializing]` 回呼：
   ```csharp
   [OnDeserializing]
   private void OnDeserializing(StreamingContext context)
   {
       ApplyDefaults();
   }
   ```
   - 建構子 `AppSettings()` 與 `OnDeserializing()` 共用同一個 `ApplyDefaults()`，在 JSON 欄位寫入前先把所有欄位初始化為預設值（包含 `AutoMuteOnLock = true`、`MusicVolumePercent = DefaultMusicVolumePercent`、`ReminderMode = ReminderModePolicy.AudioOnlyName`）。
   - 當舊版 JSON 缺少新欄位時，該欄位保留預設值；若新版 JSON 明確寫入 `"AutoMuteOnLock":false`，反序列化器會正常覆寫為 `false`。
2. `ReminderMode` 成員於 `AppSettings` 中以 `[DataMember] public string ReminderMode { get; set; }` 序列化，避免未知 enum 字串在 `DataContractJsonSerializer` 階段拋出 `SerializationException`；外部業務邏輯透過 `GetReminderMode()` / `SetReminderMode(ReminderMode)` 操作強型別枚舉，並由 `Sanitize()` 寫回正規化字串。
3. 舊版檔案中已存在的所有欄位（`ScheduleEnabled`, `StartHour`, `StartMinute`, `DurationMinutes`, `EnabledDays`, `PreWarningMinutes`, `ReminderMessage`, `AutoStartEnabled`, `BlockControllerApps`）名稱、型別與語意 100% 維持不變。

### 2.4 Android `DataStore` 向下相容設計

- `SleepSettings` data class 於參數清單尾端新增 3 個具預設值的欄位，保持既有建構呼叫 100% 原始碼相容：
  - `val reminderMode: ReminderMode = ReminderMode.AudioOnly`
  - `val musicVolumePercent: Int = DEFAULT_MUSIC_VOLUME_PERCENT`（`60`）
  - `val autoMuteOnLock: Boolean = true`
- `SettingsRepository` 新增 3 個獨立 Preference Keys：
  - `KEY_REMINDER_MODE = stringPreferencesKey("reminder_mode")`（缺失時 `ReminderMode.AudioOnly`；解析透過 `ReminderMode.fromNameOrDefault(raw)`）
  - `KEY_MUSIC_VOLUME_PERCENT = intPreferencesKey("music_volume_percent")`（缺失時 `60`）
  - `KEY_AUTO_MUTE_ON_LOCK = booleanPreferencesKey("auto_mute_on_lock")`（缺失時 `true`）
- 舊版 `android-v1.0.0` 使用者直接覆蓋安裝 `android-v1.1.0` APK 後，所有舊排程鍵完好保留，3 個新鍵自動採用預設值。

---

## 3. 跨平台舒眠旋律合成與播放架構

### 3.1 共同聲學與波形合成規格（Windows / Android 完全一致）

為確保雙平台聽感一致、體積極致精簡、零外部音檔且無爆音（click/pop），兩端採用完全一致的純數學合成參數：

| 參數 | 規格值 | 說明 |
|---|---|---|
| 取樣率 (`SampleRateHz`) | `22,050 Hz` | 覆蓋舒眠泛音至 11 kHz；11 秒單聲道 16-bit PCM 僅 ~485 KB，合成耗時 < 15 ms |
| 聲道與編碼 | Mono (1ch), Signed 16-bit PCM (Little-Endian) | 範圍 `[-32767, 32767]` |
| 主預警時長 (`Primary`) | **`11.0 秒`**（`242,550` samples） | 符合規格 `10～12 秒` |
| 最後 1 分鐘時長 (`FinalOneMinute`) | **`5.5 秒`**（`121,275` samples） | 符合規格 `5～6 秒` |
| 音色模型（溫暖電鋼琴／豎琴泛音） | 基頻 $0.72 \cdot \sin(2\pi f_0 t) e^{-t/1.55}$ ＋ 二次泛音 $0.20 \cdot \sin(4\pi f_0 t) e^{-t/0.70}$ ＋ 三次泛音 $0.08 \cdot \sin(6\pi f_0 t) e^{-t/0.32}$ | 泛音快速衰減留下溫潤純淨基音，完全無刺耳金屬高頻 |
| 單音包絡（Soft Attack & Tail Fade） | 起音 `0.045s` Raised-Cosine 淡入；尾端 `0.100s` Raised-Cosine 淡出 | $w(u) = 0.5 \cdot (1 - \cos(\pi u))$，一階導數在端點為 0，根除單音 click/pop |
| 全曲淡入／淡出 | 全曲開頭 `0.40s` Raised-Cosine 淡入；結尾 `1.00s`（主提醒）／`0.80s`（1 分鐘）Raised-Cosine 淡出 | 首 sample 與末 sample 嚴格為 `0` |
| 軟限制器與峰值天花板 | 先除以理論峰值係數後套用 $\text{PeakCeiling} \cdot \tanh(x)$，`PeakCeiling = 0.75` | 保留 25% 餘裕（`max |sample| <= 24576`），即使 `100%` 音量也永不數位削波 |
| 感知音量縮放曲線 | $\text{gain}(v) = (v / 100.0)^{1.45}$，$v \in [10, 100]$（先經正規化） | $v=10 \Rightarrow \approx 0.0355$（極輕柔）、$v=60 \Rightarrow \approx 0.477$（舒適清晰）、$v=100 \Rightarrow 1.0$；嚴格單調遞增 |

#### 旋律樂譜設計（F 大調五聲舒眠進行，中低暖音域 `F3..C5`）

為避免半夜高音刺耳，全部音符落於 `146.83 Hz (D3)` 至 `523.25 Hz (C5)` 之間：

1. **主提醒旋律（`11.0 秒`，兩樂句慢速下行安撫）**：
   - **底層溫暖持續音（Pad，振幅係數 `0.22`）**：
     - `0.10s ~ 5.60s`：F3 (`174.61 Hz`) + C4 (`261.63 Hz`)
     - `5.20s ~ 10.90s`：D3 (`146.83 Hz`) + A3 (`220.00 Hz`) → `7.80s ~ 10.90s`：F3 (`174.61 Hz`) + C4 (`261.63 Hz`)
   - **主琶音聲部（振幅係數 `0.55`）**：
     - 樂句 A（緩緩升起）：`0.30s` F4 (`349.23`, 2.6s)、`1.15s` A4 (`440.00`, 2.6s)、`2.00s` C5 (`523.25`, 2.8s)、`3.10s` A4 (`440.00`, 2.4s)、`4.00s` G4 (`392.00`, 2.6s)
     - 樂句 B（輕柔落定）：`5.30s` F4 (`349.23`, 2.6s)、`6.20s` G4 (`392.00`, 2.5s)、`7.10s` A4 (`440.00`, 2.6s)、`8.15s` G4 (`392.00`, 2.4s)、`9.05s` F4 (`349.23`, 1.90s)
2. **最後 1 分鐘收尾旋律（`5.5 秒`，溫柔下行提醒存檔）**：
   - **底層持續音（振幅係數 `0.22`）**：`0.05s ~ 5.45s` F3 (`174.61 Hz`) + C4 (`261.63 Hz`)
   - **收尾下行樂句（振幅係數 `0.55`）**：`0.20s` C5 (`523.25`, 2.2s)、`1.15s` A4 (`440.00`, 2.2s)、`2.10s` G4 (`392.00`, 2.3s)、`3.15s` F4 (`349.23`, 2.25s)

### 3.2 Windows 播放引擎設計（`SleepMelodySynthesizer` + `WindowsSleepMelodyPlayer`）

- **`SleepMelodySynthesizer.cs`**：
  - `public static short[] SynthesizePcm(MelodyKind kind, int volumePercent)`：純數學計算，易於單元測試驗證長度、峰值、無削波、淡入淡出與音量單調性。
  - `public static byte[] BuildWavBytes(MelodyKind kind, int volumePercent)`：寫入標準 44-byte RIFF/WAVE 標頭（`RIFF`、`WAVE`、`fmt ` PCM=1 / 1ch / 22050Hz / 16-bit、`data`）與 Little-Endian PCM 資料。
- **`ISleepMelodyPlayer` 與 `WindowsSleepMelodyPlayer.cs`**：
  - 介面方法：`bool IsPlaying { get; }`、`event Action<bool> PlaybackStateChanged;`、`void Play(MelodyKind kind, int volumePercent)`、`void Stop()`、`void Dispose()`。
  - **執行緒安全與即時停止設計**：
    - 內部維護 `private readonly object _syncRoot = new object();`、`private int _playbackGeneration;`、`private SoundPlayer _activeSoundPlayer;`、`private MemoryStream _activeStream;`。
    - 呼叫 `Play(kind, volumePercent)`：
      1. 先在鎖內遞增 `_playbackGeneration` 並停止舊的 `_activeSoundPlayer`（若存在），記錄 `int myGen = _playbackGeneration;`。
      2. 設定 `_isPlaying = true`，於鎖外觸發 `PlaybackStateChanged(true)`。
      3. 以 `ThreadPool.QueueUserWorkItem` 於背景執行緒執行：
         - 合成 `byte[] wav = SleepMelodySynthesizer.BuildWavBytes(kind, volumePercent)`。
         - 檢查 `myGen == _playbackGeneration && !_disposed`；若已被新請求或 `Stop()` 取代則直接返回。
         - 建立 `MemoryStream(wav, writable: false)` 與 `new SoundPlayer(ms)`，存入 `_activeSoundPlayer` 與 `_activeStream`，隨後於鎖外呼叫 `player.PlaySync()`。
         - `finally` 中鎖內比對釋放資源；若 `myGen == _playbackGeneration` 仍一致且 `_isPlaying == true`，置 `_isPlaying = false` 並觸發 `PlaybackStateChanged(false)`。
    - 呼叫 `Stop()`：鎖內遞增 `_playbackGeneration`、呼叫 `_activeSoundPlayer.Stop()`（Win32 `PlaySound(null, 0, 0)` 會立刻中斷背景 `PlaySync()`）、若原本 `_isPlaying` 則置為 `false` 並觸發 `PlaybackStateChanged(false)`。
  - **UI 執行緒安全**：`SettingsForm` 訂閱 `PlaybackStateChanged` 時透過 `IsHandleCreated && !IsDisposed` + `BeginInvoke` 更新試聽按鈕文字，避免跨執行緒操作 WinForms 控制項例外。

### 3.3 Android 播放引擎設計（`:core-domain` 合成 ＋ `:app` `AudioTrack` 播放）

- **純領域層合成器（`android/core-domain/.../SleepMelodySynthesizer.kt`）**：
  - 零 Android 依賴，產出 `ShortArray` PCM，參數與音譜與 Windows 完全對齊。
- **平台層介面與實作（`android/app/.../audio/SleepMelodyPlayer.kt`）**：
  ```kotlin
  enum class MelodyKind { PRIMARY, FINAL_ONE_MINUTE }

  interface SleepMelodyPlayer {
      val isPlaying: StateFlow<Boolean>
      fun play(kind: MelodyKind, volumePercent: Int, skipIfInCall: Boolean = true): Boolean
      fun stop()
  }
  ```
  - **通話／來電響鈴防打擾（免敏感權限）**：
    - 注入 `CallStateChecker`（預設實作查詢 `AudioManager.mode`，涵蓋 `MODE_RINGTONE`、`MODE_IN_CALL`、`MODE_IN_COMMUNICATION`、`MODE_CALL_SCREENING`；同時可整合 `DynamicWhitelistResolver.isAudioInCallOrRinging(context)`，並補充 `MODE_CALL_SCREENING`）。
    - `play()` 呼叫前若 `skipIfInCall && callStateChecker.isInCallOrRinging()`，立即回傳 `false` 不出聲、不切換 `isPlaying`。
  - **`AudioTrack` 串流播放與 AudioFocus 生命週期**：
    - 每次 `play()` 先呼叫 `stop()` 取消前一個播放協程並遞增 `AtomicLong` 世代號 `playbackToken`。
    - 在 `CoroutineScope(SupervisorJob() + Dispatchers.IO)` 啟動新 `Job`：
      1. 合成 `ShortArray` PCM。
      2. 建立 `AudioAttributes`：`USAGE_MEDIA`、`CONTENT_TYPE_MUSIC`（確保僅走媒體聲道）。
      3. 申請暫時性 `AudioFocusRequest`（`AUDIOFOCUS_GAIN_TRANSIENT_MAY_DUCK`），讓背景音樂柔和壓低音量。
      4. 建立 `AudioTrack.Builder()`（`MODE_STREAM`、`ENCODING_PCM_16BIT`、`CHANNEL_OUT_MONO`、`sampleRate = 22050`、`bufferSizeInBytes = maxOf(minBufSize, 4096 * 2)`）。
      5. 呼叫 `track.play()`，以 `2048` samples（約 93 ms）分塊呼叫 `track.write(pcm, offset, chunkSize, AudioTrack.WRITE_BLOCKING)`，每次寫入前後檢查 `isActive && currentToken == token`。
      6. 若自然播完最後一塊，短暫等待最後緩衝區播畢（最多剩餘排空時間，遇取消立即跳出）。
      7. `finally` 中一律 `runCatching { track.pause(); track.flush(); track.stop(); track.release() }`、歸還 `abandonAudioFocusRequest`；若 `currentToken == token` 則更新 `_isPlaying.value = false`。
    - `stop()` 同步遞增 `playbackToken`、取消 `playbackJob`、對當前 `activeTrack` 呼叫 `pause()`/`flush()`/`stop()` 以立即中斷阻塞寫入、並立刻將 `_isPlaying.value = false`。
  - **Android 鎖屏競態保護**：`SleepEngineCoordinator.evaluateLocked()` 只要判定 `snapshot.isLocked == true`，在執行任何鎖屏靜音之前，**第一步強制呼叫 `melodyPlayer.stop()`**。

---

## 4. Windows 系統主音量自動靜音與跨重開機復原設計

### 4.1 Core Audio COM Interop（`src/CoreAudioMuteBackend.cs`）

不依賴任何外部 NuGet 套件，純 C# 5.0 透過 `System.Runtime.InteropServices` 直接呼叫 Windows Vista/10/11 原生 Core Audio API：

- **介面與 GUID 清單**：
  - `MMDeviceEnumeratorComObject`：`[ComImport, Guid("BCDE0395-E52F-467A-8E3D-C4579291692E")]`
  - `IMMDeviceEnumerator`：`[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]`
    - Slot 3：`EnumAudioEndpoints(int dataFlow, uint dwStateMask, out IntPtr ppDevices)`（佔位）
    - Slot 4：`GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint)`
  - `IMMDevice`：`[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]`
    - Slot 3：`Activate(ref Guid iid, uint dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface)`
  - `IAudioEndpointVolume`：`[ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]`
    - 嚴格按原生 C++ 頭檔 `endpointvolume.h` 宣告 Slot 3 ～ Slot 15，確保 Slot 14 精準對齊 `SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext)`、Slot 15 精準對齊 `GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute)`。
- **裝置選取與錯誤降級**：
  - 先查詢 `eRender (0), eMultimedia (1)`；若失敗（`hr != 0`）再嘗試 `eRender (0), eConsole (0)`。
  - `CLSCTX_ALL = 23` 啟用 `IID_IAudioEndpointVolume`。
  - 所有方法標記 `[PreserveSig]`，每個 COM 物件皆在 `finally` 內透過 `Marshal.ReleaseComObject` 釋放；若系統無音效卡（`0x80070490`）或任何 COM 例外，一律安全回傳 `false` 不拋例外。

### 4.2 靜音狀態機與跨重開機復原（`src/WindowsMuteGuard.cs`）

#### 可測試抽象介面
```csharp
public interface ISystemAudioMuteBackend
{
    bool TryGetMasterMute(out bool isMuted);
    bool TrySetMasterMute(bool mute);
}

public interface IMuteStateStore
{
    MuteRecoveryState Load();
    bool Save(MuteRecoveryState state);
    void Clear();
}
```

#### 持久化模型（`%AppData%\SleepEnforcer\mute-state.json`）
```csharp
[DataContract]
public sealed class MuteRecoveryState
{
    [DataMember] public bool MutedByApp { get; set; }
    [DataMember] public bool PriorMuted { get; set; }
    [DataMember] public long LockEndUtcTicks { get; set; }
    [DataMember] public bool IsTestMode { get; set; }
}
```
- 檔案實作 `FileMuteStateStore` 寫入 `%AppData%\SleepEnforcer\mute-state.json`（先寫入暫存檔再覆蓋，避免寫一半斷電造成 JSON 損毀；讀取失敗安全回傳 `null`）。

#### 狀態轉換與反覆寫保護規則

```mermaid
stateDiagram-v2
    [*] --> Idle
    Idle --> MutedActive: OnEnterLock(autoMute=true)<br/>讀取系統 priorMuted<br/>先存 mute-state.json 再設系統靜音
    MutedActive --> MutedActive: 重開機仍在鎖定窗內 OnEnterLock<br/>沿用既有 priorMuted 絕不覆寫!<br/>僅更新 lockEndUtcTicks 並維持靜音
    MutedActive --> Idle: OnExitLock / 測試結束 / 啟動偵測逾時<br/>若 priorMuted==false 則恢復出聲<br/>若 priorMuted==true 則維持靜音<br/>清除 mute-state.json
```

**關鍵邊界處理清單**：
1. **原本已靜音不誤開聲**：若 `PriorMuted == true`，進入鎖屏時僅紀錄狀態（或不動系統），退出／復原時檢查 `if (!state.PriorMuted)` 才呼叫 `TrySetMasterMute(false)`，確保原本靜音絕對維持靜音。
2. **鎖屏中途重開機（仍在鎖定窗內）**：
   - 啟動順序：`Program.Main` → `SleepEnforcerAppContext` 建構子 → 先判定目前是否處於正式排程鎖定窗內 (`bool inActiveWindow = _schedulePolicy.GetRemainingLockDuration(DateTime.Now) > TimeSpan.Zero`) → 呼叫 `_muteGuard.RecoverOnStartup(DateTime.UtcNow, inActiveWindow)`。
   - 若 `inActiveWindow == true` 且磁碟狀態為正式排程（`!state.IsTestMode`）：**保留原始 `PriorMuted`** 並載入記憶體，接著 `EvaluateState()` 呼叫 `OnEnterLock` 時因偵測到已有 active 狀態而直接沿用原始 `PriorMuted`，僅確保目前系統仍為靜音。
3. **鎖屏中途重開機（開機時已逾鎖定結束時間，或上次為測試模式斷電）**：
   - `RecoverOnStartup(utcNow, isCurrentlyInScheduledLock: false)` 偵測到 `state.MutedByApp == true`，立刻依 `PriorMuted` 還原音量並清除 `mute-state.json`（1 秒內完成）。
4. **程式正常退出 / 測試中異常結束**：
   - `SleepEnforcerAppContext.Dispose()` 與 `AppDomain.CurrentDomain.ProcessExit` 呼叫 `_muteGuard.RestoreOnProcessExit(isStillInScheduledLock)`：若是測試模式或已不在正式鎖定窗內，立刻還原並清檔；若在正式鎖定窗內因系統重開機終止，則刻意保留 `mute-state.json` 讓下次開機依據時間精準決策。
5. **自動靜音開關關閉 (`AutoMuteOnLock == false`)**：
   - `OnEnterLock(autoMuteEnabled: false, ...)` 完全不呼叫 `backend`，不更動任何系統音量。

---

## 5. Android 媒體聲道自動靜音與跨重開機復原設計

### 5.1 嚴格聲道隔離與可測試抽象（`android/app/.../audio/MediaMuteGuard.kt`）

```kotlin
data class MuteRecoverySnapshot(
    val mutedByApp: Boolean,
    val priorMusicVolume: Int,
    val priorMusicMuted: Boolean,
    val lockEndEpochMs: Long,
    val isTestMode: Boolean
)

interface MediaAudioBackend {
    fun getMusicVolume(): Int
    fun getMusicMaxVolume(): Int
    fun isMusicMuted(): Boolean
    fun setMusicVolume(volume: Int)
    fun ensureMusicUnmuted()
}

interface MuteRecoveryStore {
    suspend fun load(): MuteRecoverySnapshot?
    suspend fun save(snapshot: MuteRecoverySnapshot)
    suspend fun clear()
}
```

- **平台實作 `AndroidMediaAudioBackend`**：
  - 所有操作嚴格鎖定 `AudioManager.STREAM_MUSIC`：
    - `getMusicVolume()` → `audioManager.getStreamVolume(AudioManager.STREAM_MUSIC)`
    - `getMusicMaxVolume()` → `audioManager.getStreamMaxVolume(AudioManager.STREAM_MUSIC)`
    - `isMusicMuted()` → `audioManager.isStreamMute(AudioManager.STREAM_MUSIC)`
    - `setMusicVolume(volume)` → `audioManager.setStreamVolume(AudioManager.STREAM_MUSIC, clamped, /* flags = */ 0)`（`flags = 0` 不彈出系統音量條干擾黑屏）
    - `ensureMusicUnmuted()` → 若 `isStreamMute(STREAM_MUSIC)` 為 `true`，呼叫 `audioManager.adjustStreamVolume(AudioManager.STREAM_MUSIC, AudioManager.ADJUST_UNMUTE, 0)`。
  - 全程包覆 `runCatching` 防禦極端裝置例外；**嚴禁出現** `STREAM_RING`、`STREAM_ALARM`、`STREAM_VOICE_CALL`、`STREAM_NOTIFICATION`、`setRingerMode` 或任何 DND 權限呼叫。

### 5.2 DataStore 持久化與跨重開機復原

在既有 `SettingsRepository` 的同一個 DataStore 實例中新增 5 個內部復原鍵（實作 `MuteRecoveryStore` 介面，免額外建立第二個檔案，維持原子交易一致性）：

| Preference Key | 型別 | 說明 |
|---|---|---|
| `mute_by_app` | `Boolean` | 是否由本 App 執行鎖屏靜音 |
| `mute_prior_music_volume` | `Int` | 鎖屏前 `STREAM_MUSIC` 原始格數 |
| `mute_prior_music_muted` | `Boolean` | 鎖屏前 `STREAM_MUSIC` 是否已為靜音 |
| `mute_lock_end_epoch_ms` | `Long` | 該次鎖定預計結束之 UTC epoch ms |
| `mute_is_test_mode` | `Boolean` | 是否由安全測試模式觸發 |

### 5.3 `SleepEngineCoordinator` 協調流程整合

所有音訊副作用均在 `SleepEngineCoordinator` 的 `stateMutex.withLock` 內執行，確保零競態：

1. **進入鎖屏（`snapshot.isLocked == true`）**：
   - 第一步：`melodyPlayer.stop()`（無論是否原本正在播預警或試聽，立即停止）。
   - 第二步：計算 `lockEndEpochMs`（`ScheduledLock` 由 `windowEnd.atZone(ZoneId.systemDefault()).toInstant().toEpochMilli()` 取得；`TestLock` 由 `endInstant.toEpochMilli()` 取得）。
   - 第三步：若 `snapshot.settings.autoMuteOnLock` 為 `true`，呼叫 `mediaMuteGuard.onEnterLock(lockEndEpochMs, snapshot.isTestMode)`：
     - 若 store 已有 `mutedByApp == true`：沿用既有 `priorMusicVolume` / `priorMusicMuted`，僅更新 `lockEndEpochMs` 並確保目前媒體音量為 `0`。
     - 否則讀取當前媒體音量與靜音狀態，若原本已靜音或音量為 `0` 則記錄 `priorMusicMuted = true, priorMusicVolume = 0`；否則先寫入 DataStore 快照再將 `STREAM_MUSIC` 設為 `0`。
   - 第四步：啟動守護引擎委派 `delegate?.onLockActive(snapshot, triggerSource)`。
2. **鎖屏結束／啟動／重開機逾時（`snapshot.isLocked == false`）**：
   - 釋放守護引擎委派（若有需要）。
   - 呼叫 `mediaMuteGuard.restoreIfNeeded()`（冪等設計：若 DataStore 無 `mutedByApp == true` 紀錄則 O(1) 記憶體快取快速返回，不造成無謂 I/O）：
     - 若 `mutedByApp == true`：
       - 當 `!priorMusicMuted && priorMusicVolume > 0` 時，先 `ensureMusicUnmuted()` 再 `setMusicVolume(priorMusicVolume.coerceIn(0, maxVol))`。
       - 當 `priorMusicMuted || priorMusicVolume == 0` 時，維持靜音不開聲。
       - 清除 DataStore 復原鍵與記憶體快取。
   - **三道重開機恢復路徑全自動覆蓋**：`SleepEnforcerApp.onCreate`（`APP_START`）、`BootCompletedReceiver → BootRecoveryWorker`（`BOOT_RECOVERY`）、`SleepGuardAccessibilityService.onServiceConnected`（`ACCESSIBILITY_CONNECTED`）皆匯流至 `evaluateLocked()`，開機時只要已逾鎖定結束時間就會立刻觸發 `mediaMuteGuard.restoreIfNeeded()`。
3. **待命期觸發睡前預警（`result.warningToEmit != null`）**：
   - `val mode = snapshot.settings.reminderMode`
   - 若 `mode.playsAudio`：呼叫 `melodyPlayer.play(kind = warning.kind.toMelodyKind(), volumePercent = snapshot.settings.musicVolumePercent, skipIfInCall = true)`。
   - 若 `mode.showsNotification`：呼叫 `notificationHelper.showPreWarningNotification(warning)`。
   - 若 `mode == ReminderMode.AudioOnly`：只播放旋律，**完全不發通知**。
4. **使用者修改設定並儲存（`saveSettings`）**：
   - 保持既有 `resetWarnings()` 與 `cancelPreWarningNotifications()`；若使用者關閉 `autoMuteOnLock` 且目前未鎖定，不影響；若目前剛從鎖定退出則正常還原。

### 5.4 Android 17 Background Audio Hardening 防禦強化（架構審查補充）

依據 Android 17（API 37）Background Audio Hardening 規範（即使 `targetSdk = 36` 在 Android 17 裝置上仍生效），App 在純背景無可見 Activity 且無非 `SHORT_SERVICE` 前景服務時，`AudioTrack.write()`、`requestAudioFocus()` 與 `AudioManager.setStreamVolume()` 可能被系統靜默忽略。為確保 Android 16 與 Android 17 雙版本 100% 可靠：

1. **鎖屏靜音順序（先前景、再靜音）**：進入鎖屏時先 `melodyPlayer.stop()`，呼叫 `delegate?.onLockActive(snapshot, triggerSource)` 啟動 `LockEnforcerService`（`specialUse` FGS）與 `LockOverlayActivity`，隨後呼叫 `mediaMuteGuard.onEnterLock(...)`；同時在 `LockOverlayActivity.onCreate()` 與 `LockEnforcerService.onStartCommand()` 處於前景時補呼 `coordinator.ensureLockMuteAppliedIfNeeded()`，確保靜音絕不靜默失效。
2. **鎖屏解除還原順序（先還原、再關前景）**：離開鎖屏時，**必須先執行 `mediaMuteGuard.restoreIfNeeded()`，再執行 `delegate?.onLockReleased(snapshot)`** 停止 `LockEnforcerService`，確保 `setStreamVolume(STREAM_MUSIC, priorVol, 0)` 在前景服務仍存活時生效。
3. **跨重開機／背景還原回讀驗證**：`MediaMuteGuard.restoreIfNeeded()` 呼叫 `backend.setMusicVolume(target)` 後，當 `target > 0` 時立即回讀 `backend.getMusicVolume()`；若系統因無前景靜默忽略而仍為 `0`，則**保留 DataStore 復原快照不清除**，等待下次前景（如 `MainActivity.onResume()`）再次觸發 `restoreIfNeeded()` 完成補還原後再清鍵。
4. **背景排程播放舒眠旋律承載**：`ScheduleAlarmReceiver` 觸發鎖前音樂（且非通話中）時，透過 `LockEnforcerService.startForBedtimeMelodySafely(context, kind, volumePercent)` 以現有靜默低優先通道（`CHANNEL_LOCK_GUARD`，`IMPORTANCE_LOW`，無橫幅、無震動、無系統提示音）啟動 `specialUse` 前景服務承載 11s / 5.5s 播放並於曲畢自動 `stopSelf()`；若受背景啟動限制則安全降級直接呼叫 `melodyPlayer.play(...)` 不崩潰。在 `AudioOnly` 模式下絕不發出任何 `CHANNEL_PRE_WARNING`（`IMPORTANCE_HIGH`）彈窗通知。

---

## 6. 雙平台 UI 佈局與互動合約

### 6.1 Windows `SettingsForm.cs` 佈局規格

維持現有深色現代卡片設計（`BgColor #181C24`、`CardColor #222834`、`InputBgColor #2C3342`），擴充 **Card 2「2. 提醒、舒眠音樂與防繞過保護」**：

| 區塊 | 位置（96 DPI 基準） | 元件與互動規格 |
|---|---|---|
| Header + 狀態橫幅 | `y = 14..66` | 維持現狀 |
| Card 1：睡眠鎖定排程 | `y = 74, h = 212` | 維持現狀 |
| **Card 2：提醒、舒眠音樂與防繞過保護** | `y = 298, h = 282` | 依序由上而下排列：<br/>1. **睡前預警時機**（`_cmbPreWarning`：`關閉睡前提醒` / `鎖定前 5 分鐘與 1 分鐘（推薦）` / `10 分鐘與 1 分鐘` / `15 分鐘與 1 分鐘`）<br/>2. **睡前提醒方式**（`_cmbReminderMode`：`僅播放舒眠音樂（不彈畫面通知，預設）` / `舒眠音樂 ＋ 畫面通知` / `僅畫面通知`）<br/>3. **舒眠音樂音量 ＋ 試聽**：`TrackBar`（`10..100`, `TickFrequency = 10`, `SmallChange = 5`, `LargeChange = 10`）＋ 右側百分比標籤（`"60%"`）＋ 試聽按鈕（`"♪ 試聽舒眠音樂"` ↔ `"■ 停止試聽"`，寬度 134px，防截字）<br/>4. **霸屏顯示標語**（`_txtReminderMessage`，MaxLength 40）<br/>5. **鎖屏自動靜音**（`_chkAutoMuteOnLock`：`"鎖定時自動靜音系統主音量，結束後自動恢復原狀態"`）<br/>6. **開機自動啟動**（`_chkAutoStart`）<br/>7. **關閉手把對應程式**（`_chkBlockControllers`） |
| Card 3：立即測試霸屏 | `y = 592, h = 112` | 說明文字補充「若已開啟自動靜音，將一併驗證靜音與倒數結束恢復原音量」；確認與完成對話框同步更新說明 |
| Footer 操作列 | `y = 716..750` | 儲存狀態回饋 +「儲存設定」+「縮小至系統匣」；總 `ClientSize = new Size(560, 768)` |

- **高 DPI 防裁切保護**：
  - 保留 `AutoScaleDimensions = new SizeF(96F, 96F)`、`AutoScaleMode = AutoScaleMode.Dpi`。
  - 在 `OnLoad` 檢查目前螢幕 `Screen.FromControl(this).WorkingArea.Height`：若表單實體高度超過工作區高度的 `92%`（例如 1080p 筆電設 150%/175% 縮放），自動開啟 `AutoScroll = true`、將視窗高度收斂至工作區 `90%` 並置中，絕不裁切底部「儲存設定」按鈕。
- **試聽生命週期防呆**：
  - 透過建構子注入試聽控制回呼（或 `ISleepMelodyPlayer`）：
    - 點擊試聽：若播放中則 `Stop()`；否則以目前 UI 滑桿值 `Play(MelodyKind.Primary, _trkMusicVolume.Value)`。
    - 視窗按下 X（`Hide()`）、點擊「縮小至系統匣」、按下「立即測試霸屏」確認前、或 `ForceClose()` 時，**一律立即停止試聽**。
    - 旋律 11 秒自然播畢時，透過 `BeginInvoke` 自動將按鈕切回 `"♪ 試聽舒眠音樂"`。

### 6.2 Android Compose UI 佈局規格

維持現有深色護眼 Material 3 四主卡架構（`StatusHeroCard` → `PermissionCenterCard` → `ScheduleConfigCard` → `SafeTestCard`），所有新控制項自然融入 `ScheduleConfigCard`（無須增加過多零散卡片）：

1. **`ScheduleConfigCard.kt`**（於「5. 睡前預警」下方新增音訊體驗段落）：
   - **提醒方式**：3 個 `FilterChip` 置於 `FlowRow`：
     - `僅舒眠音樂（不彈通知）`（對應 `ReminderMode.AudioOnly`）
     - `音樂 ＋ 通知`（對應 `ReminderMode.AudioAndNotification`）
     - `僅畫面通知`（對應 `ReminderMode.NotificationOnly`）
     - 下方動態 1 行輔助說明（例如選中 `AudioOnly` 顯示：「不彈畫面通知，以輕柔旋律提醒準備就寢」）。
   - **舒眠音樂音量與試聽**：
     - 標題列：左側「舒眠音樂音量」、右側 `tnum` 等寬字體百分比（如 `60%`）。
     - Material 3 `Slider`：`value = draftSettings.musicVolumePercent.toFloat()`、`valueRange = 10f..100f`、`steps = 17`（每格 5%，對齊 10..100 精準選取，或直接 `roundToInt().coerceIn(10, 100)`）。
     - 試聽按鈕（`OutlinedButton`，佔滿寬度或右側清晰按鈕）：
       - 未播放：`"試聽舒眠音樂"`（`Icons.Rounded.PlayArrow`）
       - 播放中：`"停止試聽"`（高亮琥珀／靛藍邊框與文字，點擊立即停止）
   - **鎖定時自動靜音開關**（`Surface` + `Row` + `Switch`，與「排程總開關」同款視覺）：
     - 標題：「鎖定時自動靜音」
     - 副標：「僅靜音媒體聲道，結束後自動恢復原音量；絕不影響來電鈴聲與鬧鐘」
2. **`SafeTestCard.kt`**：
   - 卡片說明與 `TestConfirmDialog`、`TestCompletedDialog` 同步補充「（若已開啟鎖屏自動靜音，測試期間將暫時靜音媒體並於結束後自動恢復，來電與鬧鐘完全不受影響）」。
3. **`MainActivity.kt` 與 `MainViewModel.kt`**：
   - `MainActivity` 掛載 `LifecycleEventEffect(Lifecycle.Event.ON_STOP) { viewModel.onStopMelodyPreview() }`，確保離開畫面立即停播。
   - `MainViewModel.onCleared()` 與 `onConfirmStartTest()` 同步呼叫 `gateway.stopMelodyPreview()`。
   - 若試聽時正處於通話／來電中，`startMelodyPreview` 回傳 `false`，顯示 Snackbar 友善提示：「目前正在通話或來電中，暫停播放試聽音樂」。

---

## 7. 版本升級、建置與雙平台同步發布方案

| 項目 | Windows 電腦版 | Android 手機版 |
|---|---|---|
| **版本號設定檔** | `src/AssemblyInfo.cs`：`AssemblyVersion("2.1.0.0")`、`AssemblyFileVersion("2.1.0.0")` | `android/app/build.gradle.kts`：`versionCode = 3`、`versionName = "1.1.0"` |
| **建置指令** | `.\build.ps1 -OutPath "$env:TEMP\SleepEnforcer-v2.1.0\SleepEnforcer.exe"`（保留無參數預設寫入 `dist\SleepEnforcer.exe`） | `cd android; .\gradlew.bat :core-domain:test :app:testDebugUnitTest :app:lintDebug :app:assembleRelease` |
| **發行成品檔名** | `SleepEnforcer.exe`（單檔零依賴） | `SleepEnforcer-Android-v1.1.0.apk`（自 `app-release-unsigned.apk` 或既有簽章流程產出；注意須沿用與 `android-v1.0.0` 相同之簽章金鑰以確保三星 S24 直接覆蓋升級不需解除安裝！） |
| **GitHub Release Tag** | `v2.1.0`（設為倉庫 `Latest`） | `android-v1.1.0`（`--latest=false`） |

> **覆蓋升級簽章提醒**：先前 `android-v1.0.0` 發布使用 `assembleDebug` 產出之標準 debug keystore 簽章 APK（重新命名為 `SleepEnforcer-Android-v1.0.0.apk`，因 `release` 未配置自訂 `signingConfig`）。T6 發布 `android-v1.1.0` 時務必沿用相同簽章方式（與 `v1.0.0` 同一簽章金鑰＋`versionCode = 3 > 2`），否則三星 S24 覆蓋安裝會報簽章不一致錯誤！

---

## 8. 測試與驗收策略

### 8.1 Windows 自動化單元測試（`.\test.ps1`）
在 `tests/SleepEnforcerTests.cs` 保留全部既有 20 項測試並擴充以下測試群組：
1. **設定正規化與向下相容**：
   - 新欄位完整 JSON round-trip（3 種 `ReminderMode`、音量 `10/60/100`、`AutoMuteOnLock` `true/false`）。
   - **舊版 `v2.0.0` JSON 相容測試**：反序列化不含 3 個新欄位的舊版 JSON 字串，斷言所有舊排程欄位 100% 保留，且 `ReminderMode == AudioOnly`、`MusicVolumePercent == 60`、`AutoMuteOnLock == true`。
   - 非法值測試：音量 `0`, `-10`, `9`, `101`, `999` 全數正規化為 `60`；無效 `ReminderMode` 字串（`""`, `"Bogus"`, `null`）正規化為 `AudioOnly`。
   - 提醒方式分派矩陣測試（3 模式 × 開啟/關閉預警）。
2. **舒眠旋律波形數學驗證**：
   - `Primary` 時長精確在 `10.0s..12.0s`（實為 `11.0s`）；`FinalOneMinute` 在 `5.0s..6.0s`（實為 `5.5s`）。
   - 有效 RIFF/WAVE 標頭驗證（`RIFF`, `WAVE`, `fmt `, `data`, 位元組長度精確匹配 `44 + samples * 2`）。
   - 零爆音（Anti-Click/Pop）：首 sample 為 `0`、末 sample 為 `0`、前 20ms RMS 遠低於中段、後 100ms 單調收斂至 0、最大振幅 `<= 25000`（無數位削波）。
   - 音量單調性驗證：`RMS(10%) < RMS(60%) < RMS(100%)` 且 `RMS(10%) > 0`。
3. **靜音狀態機與跨重開機復原（使用 `FakeSystemAudioMuteBackend` ＋ `InMemoryMuteStateStore` / 暫存檔 `FileMuteStateStore`）**：
   - 原本未靜音 → 進入鎖屏自動靜音並寫檔 → 鎖屏結束還原未靜音並清檔。
   - 原本已靜音 → 進入鎖屏 → 鎖屏結束**維持靜音絕不誤開聲**並清檔。
   - 關閉 `AutoMuteOnLock` → 進入與退出鎖屏完全不呼叫 backend。
   - 鎖屏期間強制重開機且**仍在鎖定窗內** → `RecoverOnStartup(inActiveWindow: true)` + `OnEnterLock` 沿用原始 `PriorMuted = false` 不被覆寫，解鎖後成功恢復出聲。
   - 鎖屏期間強制重開機且**已逾鎖定結束時間** → `RecoverOnStartup(inActiveWindow: false)` 立即恢復出聲並清檔。
   - 測試模式中途強制關閉 → 重啟 `RecoverOnStartup` 立即恢復出聲並清檔。

### 8.2 Android 自動化單元測試（`./gradlew :core-domain:test :app:testDebugUnitTest :app:lintDebug`）
1. **`:core-domain` 測試**：
   - `ReminderModeTest`：枚舉解析（含大小寫/非法值降級）、`playsAudio` / `showsNotification` 矩陣。
   - `SleepSettingsTest` 擴充：新預設值、越界音量（`<10` / `>100`）回落 `60`。
   - `SleepMelodySynthesizerTest`：時長（`11.0s` / `5.5s`）、首尾歸零、防削波天花板、淡入淡出包絡、音量單調性。
2. **`:app` 測試**：
   - `SettingsRepositoryTest` 擴充：模擬舊版 `v1.0.0` DataStore（僅寫入舊 7 個鍵）讀取後自動補上新預設值；損壞之 `reminder_mode` 與越界 `music_volume_percent` 自動正規化；`MuteRecoveryStore` 讀寫與清除。
   - `MediaMuteGuardTest`（Fake `MediaAudioBackend` + 真實 Temp DataStore）：驗證僅呼叫 `STREAM_MUSIC`、原本有聲→歸0→精準還原原格數、原本音量 0 / 已靜音→絕不誤開聲、中途重開機仍在鎖定窗不覆寫原音量、重開機逾時自動還原、測試模式異常中斷重啟還原、`autoMuteOnLock=false` 不動音量。
   - `AudioAlertBehaviorTest`：驗證 3 種提醒方式對應播放／通知行為、通話中（`MODE_IN_CALL` / `MODE_RINGTONE` / `MODE_IN_COMMUNICATION` / `MODE_CALL_SCREENING`）跳過音樂播放、進入鎖屏立即呼叫 `melodyPlayer.stop()`。
   - `MainViewModelTest` 擴充：提醒方式切換、音量滑桿變更、自動靜音開關、`hasUnsavedChanges` 偵測、試聽／停止切換、通話中試聽友善提示、離開畫面與開始測試時自動停止試聽。
   - `ManifestComplianceTest` 強化：追加斷言禁止 `android.permission.ACCESS_NOTIFICATION_POLICY`，驗證 `versionCode = 3` 與 `versionName = "1.1.0"`。

---

## 9. 建議子任務拆解清單（T1 ～ T6）

> 並行策略：**T1 完成後，Windows 線（T2 → T3）與 Android 線（T4 → T5）檔案完全獨立、可高度並行執行**，最後匯合至 T6 獨立 QA 與同步發版。

```mermaid
flowchart LR
    T1["T1: 雙平台領域模型<br/>＋舒眠旋律合成器"] --> T2["T2: Windows 播放引擎<br/>＋Core Audio 自動靜音"]
    T2 --> T3["T3: Windows 設定 UI<br/>＋2.1.0 升版與 build.ps1"]
    T1 --> T4["T4: Android 播放與靜音<br/>＋DataStore 與協調中樞"]
    T4 --> T5["T5: Android Compose UI<br/>＋ViewModel 與 1.1.0 升版"]
    T3 --> T6["T6: 跨平台獨立 QA 驗收<br/>＋雙平台同步發布"]
    T5 --> T6
```

### T1：跨平台領域設定擴充與舒眠旋律波形合成引擎
- **相依**：無（起點任務）
- **負責檔案**：
  - Windows：`src/ReminderMode.cs`（新增）、`src/AppSettings.cs`、`src/SleepMelodySynthesizer.cs`（新增）、`test.ps1`、`tests/SleepEnforcerTests.cs`
  - Android：`android/core-domain/src/main/kotlin/com/sleepenforcer/domain/ReminderMode.kt`（新增）、`android/core-domain/src/main/kotlin/com/sleepenforcer/domain/SleepSettings.kt`、`android/core-domain/src/main/kotlin/com/sleepenforcer/domain/SleepMelodySynthesizer.kt`（新增）、`android/core-domain/src/test/kotlin/com/sleepenforcer/domain/` 測試
- **驗收條件**：
  1. 雙平台實作完全對稱的 `ReminderMode`（`AudioOnly` / `AudioAndNotification` / `NotificationOnly`）、音量正規化（`<10 || >100` → `60`）與 `AutoMuteOnLock` 預設 `true`。
  2. Windows `AppSettings` 透過 `[OnDeserializing]` 無損升級舊版 `v2.0.0` `settings.json`。
  3. 雙平台 `SleepMelodySynthesizer` 產出 `11.0s` 主提醒與 `5.5s` 1 分鐘收尾 22.05kHz 16-bit Mono PCM，首尾為 0、無削波、音量單調遞增。
  4. Windows `.\test.ps1` 全數綠燈（C# 5.0 `/warn:4 /warnaserror+`）；Android `./gradlew :core-domain:test` 全數綠燈。

### T2：Windows 舒眠音樂播放器、Core Audio 自動靜音與跨重開機復原整合
- **相依**：T1
- **負責檔案**：
  - `src/CoreAudioMuteBackend.cs`（新增）
  - `src/WindowsMuteGuard.cs`（新增）
  - `src/WindowsSleepMelodyPlayer.cs`（新增）
  - `src/SleepEnforcerAppContext.cs`
  - `test.ps1`、`tests/SleepEnforcerTests.cs`
- **驗收條件**：
  1. `CoreAudioMuteBackend` 以純 .NET Framework 4.x COM Interop 讀寫主音量靜音，零第三方依賴，無音訊裝置時安全降級不崩潰。
  2. `WindowsMuteGuard` 持久化 `%AppData%\SleepEnforcer\mute-state.json`，完整涵蓋：正常鎖定靜音與還原、原本已靜音絕不誤開聲、中途重開機仍在鎖定窗沿用原 `PriorMuted`、重開機逾時自動解除靜音、測試模式異常中斷重啟還原。
  3. `SleepEnforcerAppContext` 依 `ReminderMode` 正確分派音樂與氣泡通知（`AudioOnly` 絕不彈氣泡）；進入鎖屏（含測試模式）立即停止播放並觸發靜音；退出鎖屏或程式退出 1 秒內復原。
  4. `.\test.ps1` 全數通過（涵蓋所有靜音狀態機與重開機模擬測試）且 C# 5.0 `/warn:4 /warnaserror+` 零警告。

### T3：Windows 設定視窗 UI 整合、版本升版與 `build.ps1 -OutPath`
- **相依**：T2
- **負責檔案**：
  - `src/SettingsForm.cs`
  - `src/SleepEnforcerAppContext.cs`（傳遞試聽控制介面至 `SettingsForm`）
  - `src/AssemblyInfo.cs`（升級至 `2.1.0.0`）
  - `build.ps1`（新增可選 `-OutPath` 參數）
- **驗收條件**：
  1. `SettingsForm` Card 2 完整呈現提醒方式下拉、音量滑桿（`10%..100%`）＋即時百分比＋試聽／停止按鈕、鎖屏自動靜音核取方塊，具高 DPI 高度溢出保護（不裁切底部按鈕）。
  2. 點擊試聽立即以目前滑桿音量播放主旋律並切為「停止試聽」；播完自動復原；關閉視窗、縮小系統匣或啟動測試前立即停止試聽。
  3. 測試模式確認與完成視窗文案同步涵蓋自動靜音與復原說明。
  4. `.\build.ps1 -OutPath "$env:TEMP\SleepEnforcer-t3\SleepEnforcer.exe"` 成功編譯（0 errors / 0 warnings，未碰觸使用者現役 `dist\SleepEnforcer.exe`），產出執行檔版本號為 `2.1.0.0`，且 `.\test.ps1` 全數通過。

### T4：Android 舒眠音樂播放器、媒體聲道自動靜音與協調中樞整合
- **相依**：T1（可與 T2、T3 並行）
- **負責檔案**：
  - `android/app/src/main/kotlin/com/sleepenforcer/android/data/SettingsRepository.kt`
  - `android/app/src/main/kotlin/com/sleepenforcer/android/audio/SleepMelodyPlayer.kt`（新增）
  - `android/app/src/main/kotlin/com/sleepenforcer/android/audio/MediaMuteGuard.kt`（新增）
  - `android/app/src/main/kotlin/com/sleepenforcer/android/guard/DynamicWhitelistResolver.kt`
  - `android/app/src/main/kotlin/com/sleepenforcer/android/engine/SleepEngineCoordinator.kt`
  - `android/app/src/test/kotlin/com/sleepenforcer/android/SettingsRepositoryTest.kt`、`MediaMuteGuardTest.kt`（新增）、`AudioAlertBehaviorTest.kt`（新增）
- **驗收條件**：
  1. `SettingsRepository` 向下相容舊版 `v1.0.0` DataStore，並實作 `MuteRecoveryStore` 原子讀寫與清除。
  2. `AndroidSleepMelodyPlayer` 透過 `AudioTrack(MODE_STREAM)` ＋ `USAGE_MEDIA` ＋ `AudioFocus` 播放，支援即時停止與免敏感權限之通話／響鈴跳過（含 `MODE_CALL_SCREENING`）。
  3. `MediaMuteGuard` 嚴格僅操作 `AudioManager.STREAM_MUSIC`，絕不碰觸鈴聲／通話／鬧鐘，並完整通過跨重開機復原（含 `BootRecoveryWorker` 與 `APP_START`）及原本靜音不誤開聲測試。
  4. `SleepEngineCoordinator` 依 `ReminderMode` 正確分派音樂與通知，進入鎖屏瞬間先停播再靜音，離開鎖屏 1 秒內精準還原。
  5. `AndroidManifest.xml` 零新增權限；`./gradlew :core-domain:test :app:testDebugUnitTest :app:lintDebug` 全數綠燈（0 errors, 0 warnings）。

### T5：Android Jetpack Compose UI 整合、`MainViewModel` 串接與版本升版
- **相依**：T4
- **負責檔案**：
  - `android/app/src/main/kotlin/com/sleepenforcer/android/ui/MainViewModel.kt`
  - `android/app/src/main/kotlin/com/sleepenforcer/android/ui/MainActivity.kt`
  - `android/app/src/main/kotlin/com/sleepenforcer/android/ui/components/ScheduleConfigCard.kt`
  - `android/app/src/main/kotlin/com/sleepenforcer/android/ui/components/SafeTestCard.kt`
  - `android/app/build.gradle.kts`（`versionCode = 3`, `versionName = "1.1.0"`）
  - `android/app/src/test/kotlin/com/sleepenforcer/android/MainViewModelTest.kt`
- **驗收條件**：
  1. `ScheduleConfigCard` 完整融入提醒方式 3 晶片、舒眠音樂音量 `Slider`（`10%..100%`）＋「試聽舒眠音樂／停止試聽」按鈕、鎖屏自動靜音開關（明示僅靜音媒體不影響來電與鬧鐘）。
  2. `MainActivity` 於 `ON_STOP`、`MainViewModel` 於 `onCleared()` 與開始測試時自動停止試聽；通話中試聽顯示友善 Snackbar。
  3. `SafeTestCard` 與測試確認／完成對話框同步說明自動靜音驗證。
  4. `MainViewModelTest` 擴充測試全數綠燈，`./gradlew :app:testDebugUnitTest :app:lintDebug` 0 errors / 0 warnings。

### T6：跨平台獨立 QA 驗收、成品合規檢查與雙平台同步發布
- **相依**：T3、T5
- **負責檔案**：
  - `android/app/src/test/kotlin/com/sleepenforcer/android/ManifestComplianceTest.kt`（強化禁 `ACCESS_NOTIFICATION_POLICY` 與版本檢查）
  - `android/app/src/test/kotlin/com/sleepenforcer/android/QaTask12AcceptanceTest.kt`（新增獨立 QA 驗收測試）
  - `tests/SleepEnforcerTests.cs`（補齊跨情境獨立 QA 邊界驗證）
- **驗收條件**：
  1. 獨立 QA 逐條驗證 `requirements.md` 故事 1～4 所有驗收條件與反目標清單（絕不卡死靜音、絕不靜音來電／鬧鐘、無爆音、零網路權限、舊設定檔無損升級）。
  2. Windows `.\test.ps1` 全數綠燈、`.\build.ps1 -OutPath ...` 編譯出 `SleepEnforcer.exe`（檔案版本 `2.1.0.0`）零警告；Android `./gradlew :core-domain:test :app:testDebugUnitTest :app:lintDebug :app:assembleDebug`（延用與 `v1.0.0` 相同簽章確保覆蓋升級）全數綠燈，並以 `aapt2 dump badging/permissions` 實證 `versionCode='3'`、`versionName='1.1.0'`、`minSdkVersion:'36'`、`targetSdkVersion:'36'` 且完全不含 `INTERNET`、`ACCESS_NETWORK_STATE`、`READ_PHONE_STATE`、`ACCESS_NOTIFICATION_POLICY`、`QUERY_ALL_PACKAGES`。
  3. 推送 `main` 至 `origin`，同步建立並發布 GitHub Releases：
     - Windows `v2.1.0`（設為倉庫 `Latest`，附 `SleepEnforcer.exe`）
     - Android `android-v1.1.0`（`--latest=false`，附 `SleepEnforcer-Android-v1.1.0.apk`）
  4. 驗證兩個 Release 頁面與下載直連皆回傳 HTTP 200，且 `/releases/latest` 指向 Windows `v2.1.0`，附 SHA-256 校驗碼與完整驗收報告。
