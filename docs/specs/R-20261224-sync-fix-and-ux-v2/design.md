# R-20261224-sync-fix-and-ux-v2：技術設計書（雙平台同步徹底修復＋跨進程 Socket 對打＋自動偵測＋HP 血條＋收折瘦身＋可拖曳護眼條）

> 關聯規格：[requirements.md](file:///d:/barney/SleepEnforcer/docs/specs/R-20261224-sync-fix-and-ux-v2/requirements.md)（#40）　　目標版本：**Windows `v2.5.0`（Latest）** ／ **Android `android-v1.4.0`（`versionCode = 6`）**　　角色：系統架構師

---

## 1. 實證根因診斷（P0 三大同步實機缺陷，含真實程式碼行號）

經逐行檢視雙端現行程式碼，實機驗收出現的所有同步異常皆有明確可重現之程式碼根因：

### Bug 1：Windows 端短連線 EOF 秒切 `Offline`、掃碼後立刻變離線、每 15 秒閃綠一次
| 位置 | 實證行為 |
|---|---|
| `android/app/src/main/kotlin/com/sleepenforcer/android/sync/SyncTransport.kt:247-398` | Android 配對時以 `Socket().use { ... }` 讀完 `PairResponse` 後**立即關閉 TCP 連線**，不會保留長連線，亦不讀取主機後續主動寫入之初始 `StateExchange`。 |
| `src/SyncCoordinator.cs:795-827` | Windows 在 `HandlePairingHandshake` 成功後設定 `_state = Connected`，隨即進入 `ReadAuthenticatedLoop(connection, null, true, true)` 等待下一幀。Android 一關 socket，迴圈立刻讀到 EOF。 |
| `src/SyncCoordinator.cs:969-980` | `ReadAuthenticatedLoop` 一遇到 EOF 且 `!_transport.HasActivePeerConnection`，**立即將 `_state` 改寫為 `SyncConnectionState.Offline`**！因此掃碼配對成功的瞬間，桌面就立刻跳回「離線」。 |
| `android/app/src/main/kotlin/com/sleepenforcer/android/sync/SyncTransport.kt:448-469` & `SyncCoordinator.kt:1020-1021` | 日常同步採短連線（送 1 幀、讀 1 幀、關閉 socket）；Android 前景 `5s`／背景 `15s` 每輪連上時，Windows 短暫切 `Connected`（閃綠），數毫秒後 EOF 又立刻切 `Offline`。 |
| `src/SyncCoordinator.cs:285-286` | `firewallHint` 亦直接檢查 `!_transport.HasActivePeerConnection`，短連線結束後會誤亮防火牆提示。 |

**治本修復**：改採 **`LastPeerContactUtc` 45 秒存活視窗（Liveness Window）**，徹底解耦「單次 TCP socket 生命週期」與「裝置在線狀態」。

---

### Bug 2：Windows 先回不含資料的 `SyncAck`（第 1 幀），Android 讀完即關連線丟棄第 2 幀 `StateExchange` ＋ 假報已同步
| 位置 | 實證行為 |
|---|---|
| `src/SyncCoordinator.cs:1017-1070` | 收到 `StateExchange` 或 `SyncDelta` 後，Windows **先寫出 `SyncAck`（第 1 幀，無任何設定資料）**，再視情況寫出 `LockAlign`（第 2 幀），最後才（且**僅限 `StateExchange`**，不包含 `SyncDelta`）寫出 `StateExchange`（第 3 幀）。 |
| `android/app/src/main/kotlin/com/sleepenforcer/android/sync/SyncTransport.kt:462-468` | `sendAndReceive` 僅呼叫 `readAndDecodeSes1(...)` **一次**便離開 `Socket().use {}` 關閉連線。因此 Android 永遠只讀到空的 `SyncAck`，**真正的設定 `StateExchange` 與 `LockAlign` 100% 被丟棄**。 |
| `android/app/src/main/kotlin/com/sleepenforcer/android/sync/SyncCoordinator.kt:705-744` | 收到 `SyncAck` 分支（`:713-735`）甚至未知訊息 `else ->` 分支（`:740-744`）皆**無條件寫入 `lastSyncEpochMs = nowMsProvider()` 並顯示 `"已連線 · 剛才同步"`**，造成嚴重的「沒拿到資料卻假報同步成功」。 |
| `src/SyncConflictResolver.cs:78-88, 247` & `src/SyncCoordinator.cs:1072-1076` | ① 雙端皆 `updatedAtMs == 0` 時 Windows 勝出但**未蓋上非零基準時間戳**；② Windows 勝出時 `merge.SettingsChanged == false`，導致 `RemoteSettingsApplied` 未觸發，`LastSyncUtc` **從未持久化到 `settings.json`**。 |

**治本修復**：
1. Windows 處理 `StateExchange` 與 `SyncDelta` 時，合併完成後**直接回傳唯一 1 幀完整 `StateExchange`**（內含最新設定、各類時間戳、`activeScheduledLockEndMs` 與選配 `rejectedNightLockActive`）。不再先發 `SyncAck` 或額外 `LockAlign`。
2. Android **僅在成功接收、驗簽、解密並解析有效 `StateExchange`/`SyncDelta` 後**才允許更新 `lastSyncEpochMs` 與顯示 `"已連線 · 剛才同步"`。收到舊版 `SyncAck` 或異常封包絕不更新 `lastSyncEpochMs`。
3. 雙端 `0 vs 0` 初次配對：Windows 勝出並蓋上非零 `nowUtcMs` 與 `DeviceId` 後寫入回應，Android 1 RTT 內立即收斂到完全一致的值與時間戳。

---

### Bug 3：手機設 `01:30` 已寫入電腦底層（實測兩端同時霸屏），但桌面 `SettingsForm` 仍顯示舊 `02:00`（＋ 掃碼後 QR 變空白框）
| 位置 | 實證行為 |
|---|---|
| `src/SleepEnforcerAppContext.cs:1012-1022` | `OnSyncRemoteSettingsApplied` 當 `_settingsForm.Visible == false`（縮小隱藏在系統匣）時，**刻意跳過 `RefreshFromSettings(savedSnapshot)`，只呼叫 `UpdateBaseSettings`**。因此所有 UI 控制項（`_dtpStartTime` 等）仍殘留舊的 `02:00`。 |
| `src/SleepEnforcerAppContext.cs:937, 1091, 1129, 1507-1511` | `OnSyncPairingCompleted`、`OnSyncRemoteLockAlignReceived`、`OnSyncRemoteUnpaired`、`TickDeferredSchedule` 同樣在隱藏時只呼叫 `UpdateBaseSettings`，未同步刷新控制項與系統匣選單 `_scheduleMenuItem.Text`。 |
| `src/SettingsForm.cs:509-526` | ① `RefreshFromSettings` 缺少 `InvokeRequired` 跨執行緒封送防護；② 缺少 `OnVisibleChanged` 保護，若透過非 `ShowSettingsWindow` 路徑（如工作列還原、`Show()`）顯示，不會與最新 `_baseSettings` 對帳。 |
| `src/SyncCoordinator.cs:744` & `src/SettingsForm.cs:2822` | 配對成功後 `_pairingSession` 清空，`ApplySyncStatusUi` 呼叫 `ShowQrPlaceholder(true)` 把 QR 區域換回 `"點擊右側「產生配對碼」"` 空白提示框，讓使用者誤以為配對失敗或 QR 憑空消失。 |

**治本修復**：統一收斂 `ApplyRemoteSettingsToForm(SettingsForm form, AppSettings snapshot, bool forceReload)` 輔助方法，無論 `SettingsForm` 為「開啟中無未存變更」、「隱藏於系統匣中」或「重新顯示／建立」，**全量控制項與系統匣選單文字一律 100% 即時刷新**；配對成功且無進行中配對工作階段時，隱藏空 QR 佔位框並改顯示清爽的「已配對裝置摘要卡」。

---

## 2. 雙平台架構與模組邊界

嚴格遵守 `.harness/CONVENTIONS.md` 隔離與合規鐵則：

- **Windows（`src/`、`tests/`）**：
  - C# 5.0 / .NET Framework 4.x（`csc.exe /target:winexe /platform:anycpu /optimize+ /warn:4 /warnaserror+`），**零第三方 DLL**，單一執行檔 `dist/SleepEnforcer.exe`（`v2.5.0.0`）。
  - **嚴禁**任何非 BMP Emoji 或 `U+FE0F`（摺疊箭頭一律用 BMP `▸ U+25B8` / `▾ U+25BE`）、零原生 `TabControl`。
  - **零打擾背景測試鐵則**：所有自動化測試／QA／離屏渲染與 `SyncE2eHost.exe` **嚴禁呼叫 `.Show()`、`ShowDialog()`、`MessageBox.Show()`、`Application.Run()`**，亦不得觸發全域單例 Mutex。
  - **保留 `#39` 防護**：`ActiveInputDetector`（XInput 手把＋D3D／無邊框全螢幕前景視窗防誤判）、`SedentaryBreakOverlayForm` 獨佔全螢幕霸屏（絕不殺遊戲、絕不靜音、長按 3 秒緊急解鎖）、`BalloonKind` 區分點擊行為（預告氣泡不開設定視窗）。
- **Android（`android/`）**：
  - Kotlin 2.x + Gradle Kotlin DSL + Jetpack Compose Material 3，`minSdk = 36`、`targetSdk = 36`、`versionCode = 6`、`versionName = "1.4.0"`。
  - **精確維持 14 項 `android.permission.*`**，不新增任何權限；零 GMS / ML Kit / 遙測 / 上傳。
  - 純領域邏輯（`WorkGuardStateMachine`、`WorkGuardSettings`、`DailyHealthStats`、`SyncConflictResolver`、`SyncJsonCodec`）全數駐留 `:core-domain`（零 Android Framework 依賴）。
  - `lintDebug` 零錯誤零警告。
- **版本與更新相容性**：
  - Windows `v2.5.0`（Latest，`SleepEnforcer.exe` + `SHA256SUMS.txt`）；Android `android-v1.4.0`（`--latest=false`，`SleepEnforcer-Android-1.4.0.apk` + `SHA256SUMS.txt`）。
  - 保留既有 `v2.4.0` / `android-v1.3.0` 之所有 `settings.json` / DataStore 鍵名與 `SES1` / `SEI1` / `SEP1` / `SEB1` 加密標頭完全相容，支援一鍵自動更新無損直上。

---

## 3. 支柱 1：跨裝置區網同步徹底修復設計

### 3.1 單一完整 `StateExchange` 回應協定（Wire-Compatible）

保持既有 `ECDH P-256`、`SEI1`、`SES1`（`AES-256-CBC/PKCS7` + `HMAC-SHA256` Encrypt-then-MAC、±5 分鐘時間窗、16-byte Nonce 防重放）與 `SEP1`/`SEB1` 28B UDP 探針**位元組格式完全不變**。

```mermaid
sequenceDiagram
    participant A as Android (短連線客戶端)
    participant W as Windows (TCP 47821 主機)

    Note over A,W: 1. QR / PIN 配對（SEI1 + SES1 ECDH）
    A->>W: SEI1 PairInitReq
    W-->>A: SEI1 PairInitResp
    A->>W: SES1 PairRequest (pairKey)
    W-->>A: SES1 PairResponse (pairKey)
    Note over W: _lastPeerContactUtc = nowUtc<br/>_state = Connected (45s 存活視窗)
    A-xW: Android 關閉配對 socket（Windows 忽略 EOF，維持 Connected）
    A->>W: 立即新連線：SES1 StateExchange (masterKey)
    W-->>A: 單一幀 SES1 StateExchange (最新狀態 + 基準時間戳 + alignedEnd + optional rejectedNightLockActive)
    Note over A: 驗簽→解密→合併→更新 lastSyncEpochMs→顯示「已連線 · 剛才同步」

    Note over A,W: 2. 日常同步（前景 5s / 背景 15s / 修改儲存立即觸發）
    A->>W: SES1 StateExchange 或 SyncDelta
    Note over W: 驗簽→合併(交集+LWW+防反悔)→_lastPeerContactUtc = nowUtc→清空待推旗標
    W-->>A: 單一幀 SES1 StateExchange (唯一回應幀!)
    A-xW: 關閉短連線（Windows 維持 Connected 達 45s）
```

#### `StateExchange` JSON 欄位擴充（向下／向上完全相容）
```json
{
  "deviceId": "a1b2c3d4e5f60708",
  "deviceName": "DESKTOP-PC",
  "sentAtMs": 1766548000000,
  "flags": { "night": true, "audio": true, "work": true, "activity": true },
  "activeScheduledLockEndMs": 0,
  "rejectedNightLockActive": true,
  "nightSchedule": { ... },
  "audioPrefs": { ... },
  "workGuard": {
    "updatedAtMs": 1766548000000,
    "sourceDeviceId": "a1b2c3d4e5f60708",
    "enabled": true,
    "workStartHour": 9,
    "workStartMinute": 0,
    "workEndHour": 18,
    "workEndMinute": 0,
    "workDaysMask": 62,
    "eyeIntervalMinutes": 25,
    "eyeDurationSeconds": 40,
    "sedentaryMultiplier": 2,
    "sedentaryBreakMinutes": 5
  }
}
```
- **`rejectedNightLockActive`**（Boolean，**選填**）：
  - 僅在 `merge.RejectedNightLockActive == true` 時由 Windows 輸出 `"rejectedNightLockActive":true`；`false` 時可省略，確保 `v2.4.0` 舊端解析無虞。
  - `v2.5.0` 雙端解碼器遇缺漏時預設 `false`。
- **`workGuard` 5 個舊工作時段欄位**（向下相容鐵則）：
  - `v2.4.0` 的 C#（`src/SyncProtocol.cs:768-772`）與 Kotlin（`SyncJsonCodec.kt:668-692`）解碼器會**強制要求**這 5 個鍵存在。
  - 因此 `v2.5.0` **編碼器仍保留寫入固定無害預設值**（`9, 0, 18, 0, 62`），不曝露於 UI 亦不參與邏輯判斷；`v2.5.0` **解碼器改為選填並安全忽略**。確保 `v2.4.0 ↔ v2.5.0` 混搭升級期間 100% 不崩潰。

#### Windows 回應行為（`src/SyncCoordinator.cs`）
- `DispatchAuthenticatedMessage` 收到 `StateExchange` 或 `SyncDelta`：
  1. 校驗 `incoming.DeviceId` 相符（若 `_settings.SyncPeerDeviceId` 非空）。
  2. 更新 `_lastPeerContactUtc = nowUtc`（並設 `_state = Connected`、清除 `_lastErrorMessage` / `_isTimeSkewError` / `_isFirewallHintVisible`）。
  3. 呼叫 `SyncConflictResolver.ApplyRemoteState(...)` 執行交集、LWW、`0 vs 0` 基準蓋章與防反悔檢查。
  4. **建構唯一 1 幀 `StateExchangePayload`**（含合併後最新 `_settings`、若 `merge.NightLockAlignEndMsToSend > nowMs` 則帶入該 `ActiveScheduledLockEndMs`、帶入 `RejectedNightLockActive = merge.RejectedNightLockActive`）寫回 `connection`；**絕不再先寫 `SyncAck` 或額外 `LockAlign`**。
  5. 寫出成功後清除 `_hasPendingLocalPush = false`。
  6. 持久化：
     - `merge.SettingsChanged == true` → 觸發 `RemoteSettingsApplied(updated, merge)`（會保存設定＋`LastSyncUtc`＋刷新 UI 與排程）。
     - `merge.SettingsChanged == false` → 仍觸發新事件 `LastSyncUtcUpdated(updated.LastSyncUtc, updated.SyncPeerLastIp)`，讓 `SleepEnforcerAppContext` **將 `LastSyncUtc` 持久化至 `settings.json`**（但不重設睡前提醒記憶體 `_lastPrimaryWarningForStart`）。
- `HandlePairingHandshake`（`src/SyncCoordinator.cs:738-828`）：
  - 成功寫入 `PairResponse` 後即設 `_lastPeerContactUtc = nowUtc` 與 `_state = SyncConnectionState.Connected`。
  - 保留 `try/catch` 寫出初始 `StateExchange`（相容既有 C# `RunPairingClient`），但 Android 關閉 socket 後**不會觸發 `Offline`**。

### 3.2 在線存活視窗（`LastPeerContactUtc = 45s`）

| 常數 / 行為 | Windows | Android |
|---|---|---|
| 存活視窗 | `SyncConstants.PeerLivenessTimeoutMs = 45000`（`45s`） | 以每次實際完成之 `StateExchange` 回應決定 `Connected`；連線失敗／逾時即切 `Offline` |
| 前景輪詢 | 被動接聽 TCP `47821` + UDP `47822`；本地儲存設 `_hasPendingLocalPush = true` | `FOREGROUND_POLL_INTERVAL_MS = 5_000L`（`5s`，確保修改 `< 5s` 收斂） |
| 背景輪詢 | 同上 | `BACKGROUND_WIFI_POLL_INTERVAL_MS = 15_000L`（`15s < 45s`，3 倍存活餘裕） |
| EOF 處理 | `ReadAuthenticatedLoop` 結束時僅 `ClearActivePeerConnectionIfSame(connection)`，**嚴禁立刻改 `_state = Offline`** | N/A |
| 逾時轉態 | `SyncCoordinator.EvaluateLiveness()`（於 `GetStatusSnapshot()` 與 5 秒 `System.Threading.Timer` 檢查）：若 `_settings.SyncPaired && _state == Connected && (utcNow - _lastPeerContactUtc) > 45s` → 轉為 `SyncConnectionState.Offline` 並觸發 `StatusChanged` | 失敗即刻轉 `Offline` / `ClockSkewError` / `Error` |
| 防火牆提示 | 僅在 `!_tcpBound || !_udpBound` 或配對後逾時未曾聯絡超過 `45s` 時亮起 | 同既有友善提示 |
| 立即同步回饋 | `SettingsForm.OnSyncNowClick`：若 `TriggerImmediateSync()` 因無常駐 socket 回傳 `false` 但目前 `_state == Connected`，顯示 `"已排入同步，將於 5 秒內與手機對齊"`；若 `Offline` 才提示檢查 Wi-Fi | 實際等待 TCP 往返，成功並合併 `StateExchange` 才顯示 `"已連線 · 剛才同步"` |

> 補充：Windows `SettingsCoordinator` 在 `StartPairingSession()` 成功配對完成前保持 `Pairing`；一旦配對成功，狀態立即為 `Connected`，45 秒內無論短連線進出幾次，膠囊都穩定綠燈「已連線」。

### 3.3 `0 vs 0` 初次配對收斂與「零假報同步」規則

1. **`ShouldRemoteWin` 規則**（雙端完全一致）：
   - 兩端皆為 `0`：**Windows 主機勝出**（`!localIsWindowsHost`）。
   - 一端 `0`、另一端 `> 0`：**非零者勝出**（保留使用者配對前先改過的設定）。
   - 兩端皆 `> 0`：較大 `updatedAtMs` 勝出；毫秒完全相同時字典序較大之 `sourceDeviceId` 勝出。
2. **Windows `0 vs 0` 基準蓋章**（`src/SyncConflictResolver.cs`）：
   - 當 `localIsWindowsHost == true`、`effectiveFlags[C] == true`、`remote[C] != null`、`local[C]UpdatedAtMs == 0` 且 `remote[C]UpdatedAtMs == 0` 時，**將 Windows 該類別蓋章為 `nowUtcMs` 與 `local.DeviceId`**（並標記 `settingsChanged = true` 以持久化），隨即放進單一 `StateExchange` 回應。
   - Android 收到 `nowUtcMs > 0` 後，嚴格滿足 `remote (nowUtcMs) > local (0)`，1 RTT 內同時落地 Windows 的設定值與相同時間戳、相同 `sourceDeviceId`！
3. **Android 嚴格禁止假報同步**（`android/.../sync/SyncCoordinator.kt`）：
   - **`StateExchange` / `SyncDelta` 分支**：唯一允許更新 `lastSyncEpochMs = nowMs` 並發布 `"已連線 · 剛才同步"`（若 `rejectedNightLockActive` 為真則顯示 `"電腦夜間鎖定進行中，已對齊結束時間"`）的分支。額外校驗 `parsed.deviceId`（若 `peerDeviceId` 非空必須相符）。
   - **`SyncAck` 分支（僅容錯舊版 `v2.4.0` Windows）**：**絕不更新 `lastSyncEpochMs`**、絕不顯示 `"剛才同步"`；若含有效 `activeScheduledLockEndMs` 仍安全執行 `LockAlign`，狀態文案顯示 `"已連上舊版電腦（建議更新電腦版至 v2.5.0）"`。
   - **`else ->`（非預期封包）**：**絕不更新 `lastSyncEpochMs`**，轉為 `SyncConnectionState.Error` 並顯示 `"收到非預期的同步回應格式"`。
   - **斷網／逾時／格式異常**：保持 `lastSyncEpochMs` 原值不動，絕不顯示 `"已連線"` 或 `"剛才同步"`。

### 3.4 隱藏態 Windows `SettingsForm` 全量控制項刷新（Bug 3 根治）

1. **`src/SettingsForm.cs`**：
   - `RefreshFromSettings(AppSettings settings)` 加上 `InvokeRequired` 封送防護（使用 `BeginInvoke` 到 UI 執行緒）；内部呼叫 `LoadFromSettings(_baseSettings)`、`UpdateWindowPreview()`、`RefreshHealthStatsUi(_baseSettings)`（更新雙 HP 血條）並重設 `_hasUnsavedChanges = false`。
   - 新增追蹤欄位 `private bool _hasUnsavedChanges;`（`_isLoadingSettings == true` 時忽略，`ClearSaveFeedback()` 時設為 `true`，`OnSaveClick` 與 `LoadFromSettings` 時設為 `false`）。
   - 覆寫 `OnVisibleChanged(EventArgs e)`：當 `Visible == true` 且 `!_hasUnsavedChanges` 且 `_baseSettings != null` 時，自動呼叫 `RefreshFromSettings(_baseSettings)`，防堵工作列還原等任何繞過 `ShowSettingsWindow` 的路徑。
   - 新增 `internal` 測試存取子：`NightStartTimeTextForTest`（回傳 `"HH:mm"`）、`NightDurationForTest`、`EyeIntervalForTest`、`HasUnsavedChangesForTest`、`MusicVolumeForTest`。
2. **`src/SleepEnforcerAppContext.cs`**：
   - 新增統一私有方法 `RefreshSettingsFormAfterExternalChange(AppSettings savedSnapshot)`：
     - 若 `_settingsForm != null && !_settingsForm.IsDisposed`：
       - 若 `!_settingsForm.Visible || !_settingsForm.HasUnsavedChanges` → **立即呼叫 `_settingsForm.RefreshFromSettings(savedSnapshot)`**（即便隱藏於系統匣中，所有控制項當場更新為 `01:30`！）。
       - 若 `_settingsForm.Visible && _settingsForm.HasUnsavedChanges` → 呼叫 `_settingsForm.UpdateBaseSettings(savedSnapshot)` 並呼叫 `_settingsForm.NotifyRemoteUpdateWhileDirty()`（於底部提示列溫柔顯示 `"收到遠端新設定，儲存或重新開啟將套用"`，不直接沖掉使用者正編輯中的內容；當使用者按 `×`／縮小至系統匣隱藏時不丟失底層，下次重新打開 `ShowSettingsWindow` 時透過 `RefreshFromSettings` 全量顯示最新 `01:30`）。
     - 同時更新 `_scheduleMenuItem.Text` 與 `UpdateTrayVisuals(_lockController.IsLocked)`。
   - 將 `OnSyncRemoteSettingsApplied`（`:1012`）、`OnSyncPairingCompleted`（`:937`）、`OnSyncRemoteLockAlignReceived`（`:1091`）、`OnSyncRemoteUnpaired`（`:1129`）、`TickDeferredSchedule`（`:1507`）與新增之 `OnSyncLastSyncUtcUpdated` **全部改走該統一刷新路徑**。
   - **Android 端對應確認**：`MainViewModel.kt:426-447, 483-509` 已透過 DataStore `Flow` 觀察；當無未儲存變更時即時覆寫 `draftSettings` / `workDraftSettings` 與 `durationInputText`。額外於 `DeviceSyncTab` / `MainViewModel` 確保在配對成功與同步完成當下同步呼叫 `refreshPermissionsAndState()` 並無需等待即可反映最新數值；若 `MainViewModel` 處於有未存變更狀態且收到遠端同步，加入明確 snackbar `"已收到電腦同步新設定，請確認或重新儲存"` 避免靜默脫節。

---

## 4. 真實跨進程 Socket 端對端對打測試架構（強制 QA 硬閘門）

配合同步更新 `.harness/CONVENTIONS.md`，建立**零模擬器、零第三方依賴、純本機 Loopback（`127.0.0.1` + 動態埠 `0`）、零前景視窗**的跨進程對打框架。

### 4.1 元件組成
1. **Windows 實進程宿主：`tests/SyncE2eHost.cs`**（編譯進 `%TEMP%\SleepEnforcer-e2e\SyncE2eHost.exe`，不加入 `dist/SleepEnforcer.exe`）
   - 引用**真實生產類別**：`SyncCoordinator`、`LanSyncTransport`、`SyncCrypto`、`SyncProtocol`、`SyncConflictResolver`、`AppSettings`、`SettingsForm`（`form.Visible == false`，嚴禁 `.Show()` / `Application.Run()`！）。
   - 使用記憶體版 `InMemoryKeyProtector`（不觸碰真實 DPAPI/AppData）與可撥鐘 `clockOffsetSeconds`（用於驗證 45 秒存活逾時）。
   - 建立隱藏 `SettingsForm` 並掛載與 `SleepEnforcerAppContext` 相同的 `RefreshSettingsFormAfterExternalChange` 回呼。
   - 透過 **stdin / stdout 行文字協定**接受控制指令：
     | 指令 | 回應 | 用途 |
     |---|---|---|
     | `START_PAIRING` | `OK sessionId=<hex> qr=<SE1\|...> pin=<6> ip=127.0.0.1 port=<p>` | 開啟一次性配對 |
     | `GET_STATE` | `OK state=<S> paired=<bool> start=<HH:mm> dur=<m> vol=<v> mode=<M> eyeInt=<m> eyeDur=<s> mult=<k> breakMin=<m> nightTs=<ms> lastSync=<iso> formVisible=false formStart=<HH:mm> formEyeInt=<m> alignedEnd=<ms> rejected=<bool>` | 讀取底層與**隱藏 `SettingsForm` 實際控制項文字** |
     | `SET_NIGHT <h> <m> <dur> <tsMs>` | `OK` | 模擬 Windows 儲存夜間排程 |
     | `SET_AUDIO <mode> <vol> <mute> <tsMs>` | `OK` | 模擬 Windows 儲存音訊偏好 |
     | `SET_WORK <en> <eyeInt> <eyeDur> <mult> <breakMin> <tsMs>` | `OK` | 模擬 Windows 儲存護眼久坐參數 |
     | `SET_FLAGS <n> <a> <w> <act>` | `OK` | 切換 Windows 4 組同步開關 |
     | `SET_ACTIVE_LOCK <endMs>` | `OK` | 進入／解除正式夜間鎖防反悔 |
     | `ADVANCE_CLOCK <seconds>` | `OK state=<S>` | 推進虛擬時鐘並呼叫 `EvaluateLiveness()` |
     | `STOP_LISTENER` | `OK` | 關閉 TCP listener 模擬斷網 |
     | `QUIT` | `OK` | 安全釋放 socket 與隱藏視窗並結束 |
2. **Android JVM 真進程測試：`android/app/src/test/kotlin/com/sleepenforcer/android/sync/CrossProcessSyncE2eTest.kt`**
   - 使用真實 `com.sleepenforcer.android.sync.SyncCoordinator` 與 `LanSyncTransport(context = null, allowLoopbackForTest = true)` + 記憶體版 `SyncSettingsStore` / `SyncKeyVault` / `WorkGuardSettingsStore`。
   - 透過 `ProcessBuilder` 啟動由 `tests/run-sync-e2e.ps1` 先行編譯之 `SyncE2eHost.exe`（傳入 JVM system property `-DsyncE2eHostExe=...`；若未指定則由 `test` 略過或由 `tests/run-sync-e2e.ps1` 強制執行並回傳非零 exit code）。

### 4.2 必過 6 大對打劇本（加上 1 項舊版容錯單元測試）
1. **真實 QR 配對與穩定連線不閃跳**：完成配對後靜置 `3.5s`（涵蓋多次 `500ms`/`1s` 輪詢與短連線關閉）→ 斷言 Windows 全程維持 `Connected`（`StatusChanged` 歷史**零次 `Offline` 轉態**），Android 穩定 `Connected`。
2. **`0 vs 0` 初次配對收斂**：起始 Windows `02:00`（`ts=0`）、Android `01:30`（`ts=0`）→ 配對後雙端立即收斂為 `02:00` 且雙方 `nightUpdatedAtMs` 相同並 `> 0`。
3. **雙向實際落地 ＋ 隱藏態 `SettingsForm` 刷新**：
   - Windows 設 `01:45 / 90` → Android `<= 5s` 實得 `01:45 / 90` 且 `lastSyncEpochMs` 前進。
   - Android 設 `01:30 / 60` 與 `eyeIntervalMinutes = 30` → Windows 底層實得 `01:30 / 60 / 30`，**且隱藏 `SettingsForm`（`formVisible == false`）的 `formStart == "01:30"`、`formEyeInt == 30`**。
4. **未勾選類別隔離**：Android 關閉 `audio` 旗標 → Windows 改 `musicVol = 25` → Android 同步後 `musicVol` 仍維持原值 `60`，同時其他已勾選類別仍正常更新。
5. **夜間鎖防反悔單幀回應**：Windows 設 `activeScheduledLockEndMs = now + 3600s` → Android 嘗試關閉排程／改晚 `04:00` → Windows 拒絕覆蓋並於**唯一 1 幀 `StateExchange`** 回傳 `rejectedNightLockActive = true` ＋ `activeScheduledLockEndMs`，Android 暫存 `deferredNightSchedule` 並對齊 `alignedLockEndEpochMs`。
6. **斷網／逾時零假報 ＋ 45s 存活逾時**：
   - Android 執行 `STOP_LISTENER` 後按同步 → 斷言 Android 切 `Offline`、`statusMessage` 不含 `"剛才同步"`、**`lastSyncEpochMs` 與斷網前完全相等**。
   - Windows `ADVANCE_CLOCK 44` 仍為 `Connected`；`ADVANCE_CLOCK 2`（總計 `46s`）平滑切為 `Offline`。
7. **（單元測試）舊版 `SyncAck` 容錯**：Mock 舊版 `v2.4.0` 只回傳 `SyncAck`（不含 `StateExchange`）→ Android 絕不更新 `lastSyncEpochMs`、絕不顯示 `"剛才同步"`。

---

## 5. 支柱 2：移除「工作時間區間」，改為全自動活動偵測

### 5.1 Windows 狀態機（`src/SedentaryBreakStateMachine.cs`）
- **移除時段限制**：`DetermineBaseState()` 與 `Tick()` 不再呼叫 `_workPolicy.IsWithinWorkWindow(localNow)`！
  - `SedentaryGuardEnabled == false` → `Disabled`（完全不計時、不提醒、不霸屏）。
  - `SedentaryGuardEnabled == true` → 一律進入活動偵測（`Working` 或待機 `IsIdleResting`），任何時間／平日假日皆生效。
  - `SedentaryGuardState.OutsideWorkHours` 列舉值**保留**於 enum 中（標註 deprecated）以防既有測試／反射相容，但執行期不再進入。
- **雙階無操作自動停止／歸零規則**（搭配 `ActiveInputDetector`，保留 XInput 手把＋全螢幕遊戲防誤判）：
  - `eyeResetThreshold = TimeSpan.FromSeconds(_settings.EyeCareDurationSeconds)`（預設 `40s`）
  - `idleResetThreshold = TimeSpan.FromMinutes(_settings.SedentaryBreakMinutes)`（預設 `5m`）
  - 當 `Working` / `EyeCareBanner` / `PreBreakWarning` 狀態下：
    - 若 `idleDuration >= eyeResetThreshold`（且 `< idleResetThreshold`）且本輪尚未因短閒置重置過 → **停止並歸零本輪護眼累積計時 `_workElapsed = TimeSpan.Zero`**、清除預告氣泡旗標（若正處 `EyeCareBanner` 或 `PreBreakWarning` 則平滑退回 `Working` 待機，**不扣血**）；並維持待機 latch `_isEyeIdlePaused = true`，直到 `idleDuration < eyeResetThreshold`（使用者再度操作）才開始重新累積 `_workElapsed`！（**保留 `_completedEyeCycles` 不歸零**，直到達久坐門檻 `5m` 才連同久坐一起歸零，避免玩遊戲短暫起身倒水 45 秒就永遠不觸發久坐大休息！）
    - 若 `idleDuration >= idleResetThreshold`（或 `delta >= idleResetThreshold` 休眠喚醒大跳躍）→ **歸零 `_workElapsed = TimeSpan.Zero` 與 `_completedEyeCycles = 0`**，設 `_isIdleResting = true`（UI 顯示 `"待機中 · 偵測到使用自動起算"`），並僅於首次轉入待機時發出 `ShouldEmitLocalIdleResetEvent = true` 通知同區網手機重置。
    - 當使用者恢復操作（`idleDuration < eyeResetThreshold`）→ 清除 `_isIdleResting` / `_isEyeIdlePaused`，從 `00:00` 自動起算。
- **夜間鎖優先權**：`isNightLockActive == true` 時優先進入 `YieldedToNightLock`，立刻收起護眼條、預告氣泡與久坐霸屏，且**不計次、不扣血**。
- **舊檔相容**：`AppSettings.cs` 保留 `WorkStartHour` / `WorkStartMinute` / `WorkEndHour` / `WorkEndMinute` / `WorkEnabledDays` 欄位供舊 `settings.json` 無損載入（不再顯示於 UI、不再參與計時、`DidWorkCategoryChange` 不再比較此 5 欄）。

### 5.2 Android 狀態機（`android/core-domain/.../work/WorkGuardStateMachine.kt`）
- **移除時段限制**：只要 `settings.enabled == true` 且非夜間鎖（`!isNightLockActive`），螢幕點亮且已解鎖（`isInteractive && !isKeyguardLocked`）即自動起算護眼與久坐計時（全天候、不分平日假日）。
  - 保留 `WorkGuardState.OutsideWorkHours` 列舉值（deprecated）但不再進入。
  - **向下相容升級**：舊版 DataStore 若 `work_guard_enabled == false && work_all_day_eye_care == true`，`SettingsRepository` 讀取時維持原值或提示；為簡潔明確且符合 `requirements.md` §3 Pillar 2，僅以 `settings.enabled` 作為唯一總開關（舊 `work_start_*`、`work_end_*`、`work_enabled_days_csv`、`work_all_day_eye_care` 鍵安全忽略不再寫入 UI，也不於 `WorkGuardSettings.sanitized()` 報錯）。
- **關屏／待機與移動重置**：
  - 關屏或鎖定連續 `>= eyeDurationSeconds`（預設 `40s`）→ 自動停止並歸零 `workElapsed`（若正處 `EyeCareBanner` 自然看離螢幕，平滑結束該輪且**不扣血**，僅自然倒數歸零計完成；亦不懲罰！）。
  - 關屏連續 `>= sedentaryBreakMinutes`（預設 `5m`）或硬體計步／選配定位移動達標 → 一併歸零 `completedEyeCycles` 與 `workElapsed` 進入待機。
  - **夜間鎖優先權**：`isNightLockActive == true` → 立即 `YieldedToNightLock`，撤除懸浮條、通知與覆蓋層，停用感測器，**不計次、不扣血**。
- **`WorkGuardCoordinator.kt`**：同步更新 `shouldKeepTicking()` 與 `syncSensorsForSnapshot()`，移除對 `isAllDayEyeCareOnlyMode` 與時段之依賴，只要 `enabled && !isNightLockActive && screenActive` 即啟用 1Hz 計時與（已授權且開啟的）低耗電感測器；關屏立即停協程與感測器。

---

## 6. 支柱 3：雙遊戲血條（HP）獎勵與今日達成統計

### 6.1 資料模型與跨日重置（本機獨立、絕不跨裝置同步）

**Windows（`AppSettings.cs` 新增 `[DataMember]` 欄位，舊檔自動補預設）**：
```csharp
[DataMember] public string HealthStatsDate { get; set; }         // "yyyy-MM-dd" (Local)
[DataMember] public int EyeRemindedCount { get; set; }           // >= 0, default 0
[DataMember] public int EyeCompletedCount { get; set; }          // >= 0, default 0
[DataMember] public int EyeHp { get; set; }                      // 0..100, default 60
[DataMember] public int SedentaryRemindedCount { get; set; }     // >= 0, default 0
[DataMember] public int SedentaryCompletedCount { get; set; }    // >= 0, default 0
[DataMember] public int SedentaryHp { get; set; }                // 0..100, default 60
```

**Android（`core-domain/.../work/DailyHealthStats.kt` ＋ `SettingsRepository.kt` 7 個新 DataStore Key）**：
- `health_stats_date` (`String`)
- `eye_reminded_count` (`Int`)、`eye_completed_count` (`Int`)、`eye_hp` (`Int`, 預設 `60`)
- `sedentary_reminded_count` (`Int`)、`sedentary_completed_count` (`Int`)、`sedentary_hp` (`Int`, 預設 `60`)

### 6.2 單邊緣（Single-Edge）狀態機事件契約

為杜絕 Windows `250ms` / Android `1s` 計時輪詢重複加減血，狀態機**僅在狀態轉移的單一 tick** 發出一次性事件列舉 `HealthRewardEvent`：

| 事件 | 觸發條件（嚴格限定） | 提醒次數 | 完成次數 | HP 變化 | 鉗制範圍 |
|---|---|---|---|---|---|
| `EyeCareCompleted` | **`EyeCareBanner` 自然倒數歸零**（不含 `PreviewEyeCare`） | `+1` | `+1` | **`+10`** | `0..100` |
| `EyeCareSkipped` | **`EyeCareBanner` 顯示中被使用者按 `×` 略過** | `+1` | `+0` | **`-15`** | `0..100` |
| `SedentaryCompleted` | **`SedentaryBreakLock` 自然倒數歸零**（不含 `TestSedentaryBreak`） | `+1` | `+1` | **`+15`** | `0..100` |
| `SedentarySkipped` | **`SedentaryBreakLock` 中完成長按 3 秒緊急解鎖** | `+1` | `+0` | **`-20`** | `0..100` |
| `None`（絕不加減） | 按 `×` 關閉 `EyeCarePreview` 或 `PreBreakWarning`、完成／解鎖 `TestSedentaryBreak`、夜間睡眠鎖搶佔 `YieldedToNightLock`、閒置／關屏重置、遠端活動重置、修改設定 | `+0` | `+0` | **`0`** | — |

> 邊界補強（雙平台統一）：
> - `FloatingCareBannerForm` 與 Android `EyeCareBannerController` 的 `×` 共用於 `EyeCare`、`EyeCarePreview`、`PreBreakWarning`。**狀態機內部**依當前 `_state` 嚴格判斷——只有 `_state == EyeCareBanner` 時才發出 `EyeCareSkipped`！
> - **Windows 拖曳防誤觸**：在拖曳開始後即使滑鼠放開在 `×` 區域上也不會觸發 `DismissRequested`，因此絕不會誤扣 `-15%` HP。
> - **每日 `00:00` 切換**：套用事件前及 UI 每秒刷新時先執行 `RolloverIfNewDay(stats, localTodayStr)`；若日期不同則重置為 `(localTodayStr, 0, 0, 60, 0, 0, 60)`。
> - **Android `Dismiss` 路徑**：`WorkGuardStateMachine.dismissCurrentBanner()` 與 `completeEmergencyUnlock()` 回傳或暫存單次 `pendingHealthEvent`，由 `WorkGuardCoordinator` 取出立即持久化至 DataStore（避免跨程序重啟遺失當日分數）。Windows 端同理：收到事件當下立即呼叫 `AppSettings.Save` 並更新 `_settingsForm.RefreshHealthStatsUi(...)`。

### 6.3 五級色階與動態鼓勵評語（雙端逐字對齊 `requirements.md` §3 支柱 3）

| HP 區間 | 顏色（色票 Token） | 護眼評語 | 久坐評語 |
|---|---|---|---|
| `0%～39%` | 珊瑚紅 `#FB7185`（`PillLockText`） | `不要太辛苦了，還是要顧一下眼睛` | `不要太辛苦了，記得起來走一走` |
| `40%～69%` | 冰藍 `#38BDF8`（`IceBlue`） | 提醒 `0` 次：`今天剛起步，保持好節奏`<br>提醒 `>0` 次：`還不錯，再多休息一下會更穩` | 提醒 `0` 次：`今天剛起步，保持好節奏`<br>提醒 `>0` 次：`還不錯，再多休息一下會更穩` |
| `70%～84%` | 柔翠綠 `#4ADE80`（`PillActiveText`） | `很棒！` | `很棒！` |
| `85%～94%` | 亮翠綠 `#34D399`（新增 `HpEmeraldBright`） | `超棒！` | `超棒！` |
| `95%～100%` | 滿血光澤漸層 `#22C55E` → `#7DD3FC`（新增 `HpFullStart` / `HpFullEnd`） | `超完美！` | `超完美！` |

卡片固定呈現：`今日提醒 X 次 · 完成 Y 次`、圓角平滑進度槽、右側等寬百分比 `XX%`（Windows `Consolas`／Android `FontFamily.Monospace` + `tnum`）。

---

## 7. 支柱 4：雙平台設定介面瘦身（核心常駐、進階預設收折）

### 7.1 三分頁與版本列對稱配置表

| 區塊 | 首屏常駐（展開可見） | 預設收折（點擊展開，箭頭 BMP `▸`/`▾`） |
|---|---|---|
| **`☾ 夜間守護`** | • 總開關 ＋ 動態狀態膠囊（共用頂部）<br>• 開始鎖定時間（高對比可讀）<br>• 持續時間 ＋ `30 / 60 / 90 / 120` 快選<br>• 啟用星期 ＋ `每天 / 平日` ＋ 區間預覽<br>• 單一 **`開啟睡前提醒`** Checkbox（預設勾選；勾選時沿用既有值或預設 `5 分 / 僅舒眠音樂 / 60%`，取消設 `PreWarningMinutes = 0` 並保留原音效參數供還原）<br>• 精簡 **15 秒安全測試** 列 ＋ 儲存鈕 | **① `▸ 調整睡前提醒與舒眠音效`**：鎖定前 `5 / 10 / 15` 分鐘、提醒方式三選一、音量滑桿＋`試聽／停止`（上方 Checkbox 未勾選時淡化停用並提示）<br>**② `▸ 進階保護與個人化設定`**：鎖屏自動靜音、霸屏標語（40 字）、Windows 開機自啟＆封鎖手把映射；Android 權限檢核明細（**若尚缺必要權限，收折標題列右側強制顯示琥珀膠囊「尚缺 X 項」且首屏保留精簡提示條避免卡關**） |
| **`☀ 久坐護眼`** | • 未開總開關之醒目琥珀提示橫幅<br>• 總開關 **`啟用久坐與護眼守護`** ＋ 自動偵測說明（`"偵測到使用自動起算，無需工作時段"`）＋ 遠端重置膠囊<br>• **今日雙 HP 血條獎勵卡片**（護眼 HP ＋ 久坐 HP）<br>• 快速節奏：`心流平衡 (25/×2)` ｜ `嚴格衛教 (20/×3)` ｜ `深度心流 (50/×1)` ＋ 一行摘要<br>• `預覽護眼條 (10s)` ＋ `測試久坐霸屏 (15s)` 鈕 | **`▸ 自訂間隔、時長與偵測細節`**：護眼間隔（`10–120 分`）、護眼時長（`15–180 秒`）、久坐倍率（`×1–6`）、久坐休息時長（`1–30 分`）、自動停止待機說明（無輸入 `≥ 護眼時長` 歸零護眼、`≥ 久坐時長` 歸零待機），以及 Android 步數門檻／選配約略定位開關與隱私承諾 |
| **`⇄ 裝置同步`** | • 穩定連線狀態膠囊<br>• **未配對或配對中**：QR Code ＋ 6 位數 PIN ＋ 倒數 ＋ `產生配對碼 / 取消`<br>• **已配對且非配對中**：**移除空 QR 佔位框！** 改顯示清爽的已連線裝置摘要（電腦／手機名稱、IP:埠、上次同步、`立即同步`、`重新配對`）<br>• 4 大自選同步開關（第 3 項更名：`久坐與護眼參數`） | **`▸ 手動 IP 配對與連線進階`**：Android 手動 IP／埠／6 位數配對碼輸入與連線鈕；Windows 本機 `IP:Port` 與防火牆指引；加密與本機獨立說明；`解除配對` 危險鈕（**若配對失敗，錯誤訊息仍醒目呈現於首屏**） |
| **版本與更新** | **精簡單行版本列**（高度 Windows `38px`）：`v2.5.0`／`v1.4.0` 膠囊 ＋ `自動檢查` mini 開關 ＋ `檢查更新` 小按鈕 | **僅在 `UpdateAvailable` / `Downloading` / `Verifying` / `Applying` / `ReadyToInstall` / `Error` 時自動展開**完整更新橫幅、進度條與「立即更新／稍後／略過」按鈕 |

### 7.2 Windows WinForms 動態重排與高度預算（零重疊、零白邊）
- 於 `src/ThemeTokens.cs` 新增輕量 `CollapsibleHeaderControl`（自繪圓角底、`1px` 細框、左側 BMP `▸`/`▾`、右側選配狀態膠囊、hover 高亮）。
- **收折態邏輯高度（不含 OS 視窗邊框、`96 DPI` 基準）**：
  - Header（`100px`）＋ Segmented Tabs（`42px`）＋ Active Tab（Night `~390px` ／ Work `~440px` ／ Sync `~410px`）＋ 精簡單行版本列（`38px`）＋ 固定 Footer（`52px`）＝ **總計 `622–672px`**！
  - 在 **`1366×768@100%`**（工作區約 `728px` 高）下**全部分頁預設收折態皆免捲動一眼看盡**，底部「儲存設定／縮小至系統匣」常駐固定不消失！
- `ReflowVerticalLayout()` 規則：
  1. 先重設 `_scrollHost.AutoScrollPosition = Point.Empty`（防 WinForms 捲動位移）。
  2. 動態呼叫當前分頁的 `ReflowNightTabLayout()` / `ReflowWorkTabLayout()` / `ReflowSyncTabLayout()`，**以當前可見分頁高度**決定 `_cardUpdateBar.Top` 與 `_contentRoot.Height`。
  3. 切換分頁或展開／收合任何區塊後，呼叫 `ReflowVerticalLayout()` → `ApplyWorkingAreaConstraint(workingArea, false)` → `LayoutFooterControls()`，確保在 `1366×768@100%`、`1080p@100%~200%`、`4K@150%~200%` 全部 7 組視埠零重疊、零裁切、底部 Footer 常駐。
  4. **可選 P3 順手拋光**：在 `SettingsForm` 將 `_dtpStartTime` 以深色高對比外框包裝並確保系統文字清晰；在 `SedentaryBreakController.ApplySnapshot` 建立 `_overlayForm` 後於 `_overlayForm.Show()` **之前**先呼叫 `NativeMethods.GetForegroundWindow()` 捕獲遊戲 HWND（若非自身行程）以提升全螢幕還原準確度。

### 7.3 Android Compose 配置與重構
- 於 `MidnightUiParts.kt` 新增共用 `CollapsibleSection(title, expanded, onToggle, badgeText, content)`，內部採 `AnimatedVisibility` ＋ `rememberSaveable { mutableStateOf(false) }`（螢幕旋轉／重繪保留展開態）。
- 維持 `widthIn(max = 600.dp)`、`WindowInsets.safeDrawing` 與 `enableEdgeToEdge()`。
- 更新 `UpdateCard.kt` 新增精簡 `CompactUpdateBar`（主畫面常駐單行）；當 `state` 非 `Idle` / `UpToDate` / `Checking` 時自動平滑展開完整卡片（或點擊 `scrollToUpdateSectionNonce` 觸發時自動展開並捲動）。

---

## 8. 支柱 5：Windows 護眼懸浮提示條「滑鼠拖曳移位」

### 8.1 本機持久化欄位（`AppSettings.cs`，絕不跨裝置同步）
```csharp
[DataMember] public bool HasCustomEyeCareBannerPos { get; set; }  // default false
[DataMember] public int EyeCareBannerX { get; set; }               // 實體螢幕座標 X
[DataMember] public int EyeCareBannerY { get; set; }               // 實體螢幕座標 Y
```
> 使用獨立 `bool` + 兩個 `int`，避免 .NET 4.x `DataContractJsonSerializer` 處理舊 JSON 缺漏 `int?` 的邊界風險。

### 8.2 純幾何位置夾限與歸位演算法（`src/DisplayLayoutHelper.cs`）
新增兩個可完全離屏單元測試的純函式：
1. `ClampBannerLocationToWorkingAreas(Point desired, Size bannerSize, Rectangle[] allWorkingAreas)`：
   - 若 `allWorkingAreas` 空則原樣回傳或夾限至 `(0, 0)`。
   - 先找出與 `new Rectangle(desired, bannerSize)` 中心點距離最近（或重疊面積最大）之目標螢幕 `WorkingArea`（支援多螢幕負座標 X/Y）。
   - 將 `X` 夾限至 `[area.Left, area.Right - bannerSize.Width]`、`Y` 夾限至 `[area.Top, area.Bottom - bannerSize.Height]`，保證提示條**永遠 100% 落在可視螢幕工作區內，絕不會被拖進螢幕外或兩螢幕死角**。
2. `ResolveEyeCareBannerLocation(bool hasCustomPos, int savedX, int savedY, Size bannerSize, Rectangle primaryWorkingArea, Rectangle[] allWorkingAreas, int bottomMarginPx)`：
   - 若 `!hasCustomPos` → 回傳既有 `CalculateBottomCenterBannerLocation(primaryWorkingArea, bannerSize, bottomMarginPx)`（預設主螢幕底部正中央、工作列上方，嚴格避開右上角）。
   - 若 `hasCustomPos` → 檢查 `new Rectangle(savedX, savedY, bannerSize.Width, bannerSize.Height)` 是否**完全位於** `allWorkingAreas` 任一工作區內；若是則回傳 `new Point(savedX, savedY)`；若解析度變更或外接螢幕拔除導致超界 → **自動歸位回主螢幕底部正中央**！

### 8.3 零搶焦點拖曳互動與防誤觸（`src/FloatingCareBannerForm.cs`）
保留既有五層零搶焦點防線（`ShowWithoutActivation = true`、`WS_EX_NOACTIVATE | WS_EX_TOPMOST | WS_EX_TOOLWINDOW`、`SW_SHOWNOACTIVATE`、`WM_MOUSEACTIVATE → MA_NOACTIVATE`、零子按鈕控制項），新增：
- 常數：`private const int DragThresholdPx = 4;`
- 狀態欄位：`_pressedOnClose`、`_pointerDownOnBody`、`_isDragging`、`_dragStartScreen`、`_dragStartFormOrigin`、`_customLocation`（`Point?`）。
- 滑鼠事件（**嚴禁呼叫 `Activate()` 或 `Focus()`**）：
  1. `OnMouseDown(Left)`：
     - 命中 `_closeButtonRect` → `_pressedOnClose = true`（不進拖曳）。
     - 否則（提示條主體）→ `_pointerDownOnBody = true; _isDragging = false; _dragStartScreen = Cursor.Position; _dragStartFormOrigin = Location; Capture = true;`。
  2. `OnMouseMove`：
     - 若 `_pointerDownOnBody`：`dx = Cursor.Position.X - _dragStartScreen.X`、`dy = Cursor.Position.Y - _dragStartScreen.Y`。
     - 超過 `4px`（`Math.Abs(dx) > DragThresholdPx || Math.Abs(dy) > DragThresholdPx`）→ `_isDragging = true; Cursor = Cursors.SizeAll;`。
     - 若 `_isDragging`：計算 `ClampBannerLocationToWorkingAreas(origin + (dx, dy), Size, allWorkingAreas)`，更新 `_customLocation` 並以 `NativeMethods.SetWindowPos(Handle, HWND_TOPMOST, clamped.X, clamped.Y, Width, Height, SWP_NOACTIVATE | SWP_SHOWWINDOW)` 平滑移動。
  3. `OnMouseUp(Left)`：
     - `Capture = false; Cursor = ...;`
     - 若 `_isDragging` → **絕不觸發 `DismissRequested`（就算放開時滑鼠剛好落在 `×` 上！）**，觸發事件 `BannerPositionChanged(Point finalLocation)` 由 `SedentaryBreakController` → `SleepEnforcerAppContext` 寫回 `AppSettings`（本機存檔，不推同步）。
     - 否則若 `_pressedOnClose && _closeButtonRect.Contains(e.Location)` → 觸發 `DismissRequested`。
     - 清除全部按壓／拖曳狀態。
- 新增 `internal` 測試方法 `SimulateDragForTest(Point downLocal, Point moveLocal, Point upLocal, Rectangle[] workAreas)`（純狀態與座標驗證，**不呼叫 `.Show()`**），方便離屏單元測試斷言：≤4px 不移動、>4px 移動並夾限、放開於 `×` 上不誤觸關閉、點擊 `×` 正常關閉！
- `SedentaryBreakController` 建構 `FloatingCareBannerForm` 時注入目前保存之座標（`HasCustomEyeCareBannerPos`、`EyeCareBannerX`、`EyeCareBannerY`），並於 `OnDisplaySettingsChanged` 呼叫 `RefreshGeometry()` 重新執行 `ResolveEyeCareBannerLocation(...)`。

---

## 9. 並行任務拆解（嚴格檔案不重疊，4 波推進）

| 波次 | 任務 | 負責範圍與精確檔案（嚴禁越界） | 相依 | 關鍵驗收條件 |
|---|---|---|---|---|
| **Wave 1** | **T1**：Windows 核心修復（同步＋自動偵測＋HP＋拖曳純幾何） | `src/SyncModels.cs`、`src/SyncProtocol.cs`、`src/SyncConflictResolver.cs`、`src/SyncCoordinator.cs`、`src/AppSettings.cs`、`src/SedentaryBreakStateMachine.cs`、`src/DisplayLayoutHelper.cs`、`src/AssemblyInfo.cs`（`2.5.0.0`）、對應單元測試 `tests/SyncAndQrTests.cs`、`tests/SleepEnforcerTests.cs` | — | ① 單一 `StateExchange` 回應（無前置 `SyncAck`）＋選填 `rejectedNightLockActive`＋相容舊 `workGuard` 5 鍵；② `LastPeerContactUtc` `45s` 存活視窗＋`EvaluateLiveness()`＋EOF 不切 `Offline`；③ `0 vs 0` Windows 蓋章收斂＋`LastSyncUtcUpdated`；④ 自動偵測無時段（`40s` 眼／`5m` 坐待機）＋單邊緣 `HealthRewardEvent`＋`DailyHealthStats`；⑤ 拖曳夾限與超界歸位純函式；⑥ `csc /warn:4 /warnaserror+` 與既有測試全綠 |
| **Wave 1** | **T3**：Android `:core-domain` 純領域升級 | `android/core-domain/src/main/kotlin/com/sleepenforcer/domain/sync/*`、`android/core-domain/src/main/kotlin/com/sleepenforcer/domain/work/*`（新增 `DailyHealthStats.kt`、更新 `WorkGuardSettings.kt` / `WorkGuardStateMachine.kt`）＋ 對應 `:core-domain` JUnit 測試 | — | ① `SyncJsonCodec` 支援選填 `rejectedNightLockActive` 與選填舊 `workGuard` 5 鍵（編碼仍寫固定預設保相容 `v2.4.0`）；② `SyncConflictResolver` 0 vs 0 對齊；③ `WorkGuardStateMachine` 移除工作時段改亮屏全自動偵測＋單邊緣 `HealthRewardEvent`（預覽/測試/夜間鎖/預告 `×` 零影響）；④ `:core-domain:test` 全綠 |
| **Wave 2** | **T2**：Windows UI 大瘦身＋隱藏態刷新＋HP 血條＋可拖曳護眼條 | `src/ThemeTokens.cs`、`src/SettingsForm.cs`、`src/FloatingCareBannerForm.cs`、`src/SedentaryBreakController.cs`、`src/SleepEnforcerAppContext.cs`、`src/SedentaryBreakOverlayForm.cs`（P3 捕獲前景視窗）、`tests/UiOffscreenRenderTests.cs`、`tests/FullscreenAndGuardTests.cs` | T1 | ① `RefreshSettingsFormAfterExternalChange` 修正 Bug 3（隱藏態立即刷新 `01:30`／`30`）＋無未存覆蓋保護；② 配對後顯示裝置摘要卡（無空白 QR 框）；③ 三分頁預設收折瘦身＋單行版本列（自動展開）＋7 視埠純離屏繪製零重疊／零裁切／零非 BMP／零 `TabControl`；④ 雙 HP 血條與 5 級評語；⑤ 護眼條拖曳（`4px` 門檻、零搶焦點、多螢幕夾限、`×` 防誤觸、座標本機持久化）；⑥ 零前景視窗測試全綠 |
| **Wave 2** | **T4**：Android 平台層同步修復＋HP 持久化＋自動偵測協調器 | `android/app/build.gradle.kts`（`versionCode=6`, `versionName="1.4.0"`）、`android/app/src/main/kotlin/com/sleepenforcer/android/data/SettingsRepository.kt`、`android/app/src/main/kotlin/com/sleepenforcer/android/sync/SyncCoordinator.kt`、`android/app/src/main/kotlin/com/sleepenforcer/android/sync/SyncTransport.kt`、`android/app/src/main/kotlin/com/sleepenforcer/android/work/WorkGuardCoordinator.kt`、`android/app/src/main/kotlin/com/sleepenforcer/android/SleepEnforcerApp.kt` ＋ 對應單元測試 | T3 | ① 嚴格禁止 `SyncAck` / 異常封包假報同步或更新 `lastSyncEpochMs`；② `StateExchange` 正確解析 `rejectedNightLockActive` 與 `deviceId`；③ `SettingsRepository` 新增 7 個 HP 鍵並相容舊 DataStore；④ `WorkGuardCoordinator` 移除時段依賴、持久化單邊緣 HP 事件、支援跨日重置；⑤ `testDebugUnitTest`（含舊 `SyncAck` 不假報測試）全綠 |
| **Wave 3** | **T5**：Android Compose 極簡收折 UI＋HP 血條＋同步刷新 | `android/app/src/main/kotlin/com/sleepenforcer/android/ui/theme/SleepTheme.kt`、`android/app/src/main/kotlin/com/sleepenforcer/android/ui/MainViewModel.kt`、`android/app/src/main/kotlin/com/sleepenforcer/android/ui/MainActivity.kt`、`android/app/src/main/kotlin/com/sleepenforcer/android/ui/components/MidnightUiParts.kt`、`ScheduleConfigCard.kt`、`PermissionCenterCard.kt`、`WorkGuardTab.kt`、`DeviceSyncTab.kt`、`UpdateCard.kt` ＋ `MainViewModel` 單元測試 | T4 | ① 共用 `CollapsibleSection` 預設收折；② 三分頁＋精簡版本列完全對標 §7.1（必要權限缺少時保留琥珀提示與數量徽章）；③ 雙 HP 血條與 5 級評語逐字一致；④ `lintDebug` 零錯誤零警告＋`assembleDebug` 綠燈＋merged Manifest 精確 14 項權限 |
| **Wave 4** | **T6**：規範更新＋真實跨進程 Socket E2E 對打＋獨立 QA＋雙平台發布 | `.harness/CONVENTIONS.md`（若尚未同步確認）、`tests/SyncE2eHost.cs`、`tests/run-sync-e2e.ps1`、`android/app/src/test/kotlin/com/sleepenforcer/android/sync/CrossProcessSyncE2eTest.kt`、雙平台建置與 GitHub Release（`v2.5.0` Latest ＋ `android-v1.4.0` `--latest=false`） | T2, T5 | ① 真實 C# `SyncE2eHost.exe` ↔ Kotlin `SyncCoordinator` 本機 TCP Socket 跑完 §4.2 全部 6 大劇本（含隱藏 `SettingsForm` 實測 `01:30`/`30`）；② Windows `test.ps1`＋離屏 7 視埠檢查全過；③ Android `testDebugUnitTest lintDebug assembleDebug`＋14 權限稽核全過；④ 雙平台 GitHub Release 與 `SHA256SUMS.txt` 實測 HTTP 200 |

---

## 10. 風險與緩解對策

| 風險 | 影響 | 緩解對策 |
|---|---|---|
| **混搭升級（一端 `v2.4.0`、另一端 `v2.5.0`）封包解析失敗** | 舊端找不到 `workStartHour` 等欄位拒收 `workGuard` | `v2.5.0` 編碼器保留輸出固定預設舊 5 欄；解碼器改為選填並安全忽略；`rejectedNightLockActive` 亦採選填（`false` 時省略）。 |
| **Android 單幀收到舊版 `v2.4.0` Windows 的 `SyncAck` 誤以為已同步** | 重現「假報已同步」 | Android 明確拒將 `SyncAck` 視為資料同步完成：不更新 `lastSyncEpochMs`、提示升級電腦版。 |
| **Windows 隱藏視窗有未存變更時遭遠端覆蓋或保留舊值** | 誤按儲存把舊值 `02:00` 反蓋回手機 | 隱藏態一律無條件刷新全部控制項；僅在「開啟可見且使用者正編輯中」時保留輸入並提示遠端有新設定。 |
| **拖曳護眼條誤觸 `×` 扣 `-15%` HP 或把條拖出多螢幕** | 無辜扣血或提示條消失 | 嚴格 `4px` 門檻＋`_isDragging` 鎖死 `DismissRequested`；全虛擬螢幕 `WorkingArea` 夾限＋螢幕變更超界自動歸位底部正中央。 |
| **Windows 摺疊區展開後撐爆 `1366×768` 或遮蓋 Footer** | 無法按「儲存設定」 | 固定 `DockStyle.Bottom` Footer＋每次切換分頁／摺疊即呼叫 `ReflowVerticalLayout()` 重置捲動原點與 `ApplyWorkingAreaConstraint`，並於 7 組視埠離屏量測硬斷言。 |
| **自動偵測誤判手把／全螢幕遊戲為離座（回歸 `#39`）** | 打電動不觸發護眼與久坐 | 保留 `ActiveInputDetector` 完整 XInput＋D3D／無邊框全螢幕前景偵測，並以 `FullscreenAndGuardTests` 回歸把關。 |
| **跨進程測試誤喚醒現役 `SleepEnforcer.exe` 或彈前景視窗** | 打擾使用者作業或遊戲 | `SyncE2eHost.exe` 獨立編譯、使用 `127.0.0.1` 動態埠 `0`、記憶體金鑰保護器、完全不建 Mutex、嚴禁 `.Show()` / `Application.Run()`。 |
| **Android 新增權限或 `lintDebug` 警告** | 破壞隱私邊界與合規紅線 | HP、自動偵測、收折 UI 皆**零新增權限**；T6 以 `aapt2` / merged Manifest 稽核精確 14 項 `android.permission.*`。 |
