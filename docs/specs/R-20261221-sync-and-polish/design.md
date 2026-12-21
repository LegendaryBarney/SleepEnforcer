# 技術設計書：R-20261221-sync-and-polish

> 關聯需求：[requirements.md](file:///d:/barney/SleepEnforcer/docs/specs/R-20261221-sync-and-polish/requirements.md)（`#32`）  
> 專案規範：[CONVENTIONS.md](file:///d:/barney/SleepEnforcer/.harness/CONVENTIONS.md)  
> 視覺原圖：`BarneyDevSocial/assets/sleep-enforcer/ig-card-1.png` ～ `ig-card-4.png`  
> 目標版本：Windows **`v2.4.0`**（Latest）｜ Android **`android-v1.3.0`**（`versionCode = 5`, `versionName = "1.3.0"`, `--latest=false`）  
> 狀態：**設計定稿（2026-12-21）**　　撰寫角色：系統架構師（SleepEnforcer｜架構 2 號）

---

## 1. 關鍵架構拍板（解決 `requirements.md` §7 開放問題）

| 議題 | 拍板決策 | 選擇理由與被放棄方案 |
|---|---|---|
| **跨裝置傳輸層** | **Raw `TcpListener` / `Socket` 長度前綴二進位封包**，預設 TCP 埠 **`47821`**（若被佔用則自動改綁埠 `0` 並由 QR／UDP 廣播公告實際埠號） | **嚴禁使用 Windows `HttpListener`**：綁定非 `localhost` 需系統管理員 `netsh http add urlacl`，違反免 admin 單檔執行原則。Raw TCP 零依賴、雙端原生 API 一致、可控逾時與封包上限。 |
| **區網自動發現** | **混合策略**：① Android 優先直連快取之 `lastPeerIp:lastPeerPort`；② 失敗或 IP 變動時，Android 主動送出 28-byte **UDP 廣播探針 `"SEP1"`** 至區網子網廣播位址（埠 **`47822`**），Windows 收到後以 **UDP 單播 `"SEB1"`** 回覆實際 TCP 埠（Windows 亦於未連線待命時每 3 秒廣播 `"SEB1"`）。**封包零明文裝置名、零排程、零固定識別碼**（僅含隨機 nonce 與 HMAC tag）。 | 同時解決兩個 Android 實務坑：① Android 接收非單播廣播在省電模式下需 `MulticastLock`，但 `MulticastLock` 額外要求 `CHANGE_WIFI_MULTICAST_STATE` 權限；改由「Android 發廣播探針 → Windows 單播回覆＋快取直連」完全不需要 `CHANGE_WIFI_MULTICAST_STATE` 或 `ACCESS_WIFI_STATE`！② 放棄 mDNS/NSD（跨品牌路由器與 Windows 防火牆穿透率差且易洩漏裝置名稱）。 |
| **認證加密演算法** | **Encrypt-then-MAC：`AES-256-CBC`（PKCS7 + 隨機 16B IV）+ `HMAC-SHA256`（常數時間驗簽）**，封包標頭、時間戳、nonce、IV、ciphertext 全部納入 MAC。 | `.NET Framework 4.x` **無內建 `AesGcm`**，零第三方 DLL 紅線下禁止引入 BouncyCastle。Encrypt-then-MAC 使用 Windows `AesCryptoServiceProvider`（`System.Core.dll`，通過 FIPS）與 Android `javax.crypto.Cipher("AES/CBC/PKCS5Padding")` 原生 100% 互通。 |
| **配對金鑰交換** | **雙軌統一 ECDH P-256 + 雙因子認證**：① **主軌 QR Code**（帶 256-bit 一次性 `tempPairKey`）；② **備援 6 位數 PIN 碼**（5 分鐘 TTL、單次配對階段最多 **5 次失敗即立即鎖定銷毀**）。兩軌皆先執行臨時 **ECDH P-256** 協商前向保密 `ecdhHash = SHA256(Z_x_BE32)`，再綁定 `tempPairKey` 或 `pin6` 與 `transcriptHash` 派生配對認證金鑰。 | 徹底消除純 6 位數 PIN 被被動側錄後離線暴力破解的風險；被動側錄者無法破解 ECDH，主動 MITM 在線最多猜 5 次即鎖死。Windows `ECDiffieHellmanCng` 與 Android `KeyPairGenerator("EC")/secp256r1` 皆為系統原生零外掛。 |
| **Android QR 掃描** | **CameraX (`1.5.2`)**（`camera-core`、`camera-camera2`、`camera-lifecycle`、`camera-view`）＋ **`com.google.zxing:core:3.5.3`**（純 Java 解碼器，約 600 KB）。 | CameraX `1.5.2` 已修復 Android 17（API 37）未知 dynamic range profile 崩潰問題且支援 `compileSdk = 36` / Java 17。不含 `camera-video`（絕不引入 `RECORD_AUDIO`）。**放棄 Google Play Services Code Scanner / ML Kit**（違反零 GMS／零追蹤紅線）；**放棄手寫解碼器**（反光與透視變形辨識率低）。APK 增幅預估約 **2.0–3.5 MB**（總大小仍遠低於 `150 MB` 更新上限）。 |
| **Windows QR 生成** | **純 C# 輕量 QR Code Encoder**（`src/QrCodeEncoder.cs`）：Byte Mode、Error Correction Level **M**、自動選用 Version **1–10**、GF(256) Reed-Solomon、8 組 Mask Penalty 評分、繪製至 `System.Drawing.Bitmap`（含 4 模組白色靜區）。 | 零第三方 DLL、單檔 `.exe` 增加 < 15 KB。精簡 URI Payload `SE1|...`（約 85–95 ASCII 字元）僅需 **Version 6-M（41×41 模組）**，於 245px 區域渲染時每模組 5px，螢幕翻拍秒掃。 |
| **私網邊界** | 強制限制 **RFC 1918 私人 IPv4 網段**（`10.0.0.0/8`、`172.16.0.0/12`、`192.168.0.0/16`）；正式環境拒收公網 IP、link-local 與非配對裝置。單元測試僅透過 DI `allowLoopbackForTest = true` 注入 `127.0.0.1`。 | 杜絕公網暴露與跨網攻擊，並確保單元測試可純本機隔離實測。 |
| **Windows 金鑰保護** | **`ProtectedData.Protect(..., DataProtectionScope.CurrentUser)`**（`System.Security.dll`，DPAPI），Base64 儲存於 `settings.json` 之 `SyncPairedKeyProtected`。 | 零明文金鑰落地；透過 `ISyncKeyProtector` 介面解耦單元測試。 |
| **Android 金鑰保護** | **Android Keystore `AES-256-GCM`**（alias `sleepenforcer_sync_wrap_v1`，純 `java.security.KeyStore`），僅將 `ivB64:cipherB64` 存入 DataStore（零 Jetpack Security 額外依賴）。 | 與既有 `data_extraction_rules.xml`（排除 `root "."` 備份與裝置轉移）雙重防護，金鑰永不出本機。 |
| **Windows 眼休／久坐前通知** | 護眼微休息前 **`15 秒`** 與久坐大休息前 **`30 秒`** 皆先透過 **`NotifyIcon.ShowBalloonTip`** 於右下角發出不搶焦點通知；`SleepEnforcerAppContext` 追蹤 `_lastBalloonKind`，避免遊戲中誤點右下角彈出設定視窗。 | 100% 不搶焦點、不把全螢幕遊戲踢回桌面；保留底部正中央零搶焦點懸浮條（嚴禁右上角）。 |
| **Windows 夜間鎖高 DPI** | `LockOverlayForm.cs` 全面改用 **`GraphicsUnit.Pixel`**（`pt * (96f/72f) * scale`），比照 `SedentaryBreakOverlayForm.cs` 實作，並升級為 `ig-card-1` 中央預覽卡視覺。 | 根治既有 `LockOverlayForm.cs`（第 195–198 行）使用 `GraphicsUnit.Point` 在 150%–200%/4K 下雙重縮放溢出的 bug。 |
| **背景測試零打擾** | 所有 Windows 測試與獨立 QA **嚴禁呼叫 `.Show()` / `ShowDialog()` / `MessageBox.Show()` 或啟動真 `SleepEnforcer.exe`**；UI 多解析度驗證一律採離屏 `Bitmap` 實繪，網路與同步測試採 DI Transport / Loopback 執行。 | 嚴格杜絕背景驗收搶焦點或喚醒現役 `SleepEnforcer.exe` 踢出使用者的遊戲／工作畫面。 |

---

## 2. 雙平台架構與模組邊界（嚴格隔離）

```mermaid
flowchart LR
    subgraph WIN["Windows (.NET Framework 4.x / C# 5.0 / 零第三方 DLL)"]
        W_CORE["純領域與同步引擎<br/>AppSettings / SchedulePolicy / WorkSchedulePolicy<br/>SedentaryBreakStateMachine / HoldToUnlockTracker<br/>SyncModels / SyncCrypto / SyncProtocol<br/>SyncConflictResolver / QrCodeEncoder"]
        W_PLAT["系統整合與網路層<br/>SyncTransport (TCP/UDP RFC1918)<br/>SyncCoordinator / DPAPI SyncKeyProtector<br/>UpdateCoordinator / WindowsMuteGuard / KeyboardHook"]
        W_UI["午夜質感 WinForms UI<br/>ThemeTokens / SettingsForm (3 分頁)<br/>LockOverlayForm (Pixel DPI)<br/>SedentaryBreakOverlayForm / FloatingCareBannerForm"]
        W_CORE --> W_PLAT --> W_UI
    end

    subgraph LAN["同區網 Wi-Fi 加密直連 (RFC 1918)"]
        P_UDP["UDP 47822<br/>SEP1 探針 / SEB1 單播回覆<br/>(無明文裝置名/排程)"]
        P_TCP["TCP 47821<br/>SES1 二進位框架<br/>ECDH P-256 + AES-256-CBC + HMAC-SHA256"]
    end

    subgraph AND["Android 16/17 (minSdk=36 / Kotlin 2.1.21 / Compose M3)"]
        A_DOM[":core-domain (純 Kotlin, 零 Android 依賴)<br/>SleepSettings / SleepStateMachine / SchedulePolicy<br/>WorkGuardSettings / WorkGuardStateMachine<br/>HoldToUnlockTracker / StepMotionTracker / LocationMoveTracker<br/>SyncModels / SyncJsonCodec / SyncCrypto / SyncConflictResolver"]
        A_PLAT["Android 平台層<br/>SettingsRepository (DataStore) / SyncKeyVault (Keystore)<br/>SyncTransport / SyncCoordinator / QrPayloadParser<br/>WorkGuardSensors (TYPE_STEP_COUNTER + 選配 COARSE)<br/>WorkGuardCoordinator / EyeCareBannerController<br/>SleepEngineCoordinator / NotificationHelper / PermissionChecker"]
        A_UI["Compose M3 午夜質感 UI<br/>SleepTheme / MainActivity (3 分頁)<br/>WorkGuardTab / DeviceSyncTab / QrScannerDialog<br/>LockScreenContent / OverlayShieldController<br/>SedentaryBreakOverlayActivity"]
        A_DOM --> A_PLAT --> A_UI
    end

    W_PLAT <--> P_UDP <--> A_PLAT
    W_PLAT <--> P_TCP <--> A_PLAT
```

### 2.1 Windows 編譯與 C# 5.0 鐵則（實作必查）
- 編譯器：`%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`（**僅支援 C# 5.0**），固定 `/warn:4 /warnaserror+`。
- **禁用語法**：`$""` 字串插補、`?.` / `?[]` / `??=`、`nameof()`、運算式主體 `=>`、`out var`、Pattern Matching、Tuples、`using var`、自動屬性初始值（`= true;`）。
- **新增 BCL 參考**（仍零第三方依賴）：`build.ps1` 與 `test.ps1` 需加入：
  - `/reference:System.Core.dll`（`AesCryptoServiceProvider`、`ECDiffieHellmanCng`、`CngKey`）
  - `/reference:System.Security.dll`（`ProtectedData` DPAPI）
- 保留既有 `v2.3.0` 更新機制（`UpdateApplier.cs`、`UpdateCoordinator.cs`、`UpdateHttpClient.cs`、`UpdatePolicy.cs`、`UpdateModels.cs`）零退化。

### 2.2 Android 技術棧與依賴新增
- `compileSdk = 36`、`minSdk = 36`、`targetSdk = 36`、`applicationId = "com.sleepenforcer.android"`、`versionCode = 5`、`versionName = "1.3.0"`（沿用既有 debug keystore 簽章以保證 `v1.2.0` → `v1.3.0` 原地覆蓋無損升級）。
- `android/gradle/libs.versions.toml` 僅新增：
  ```toml
  camerax = "1.5.2"
  zxingCore = "3.5.3"

  androidx-camera-core = { group = "androidx.camera", name = "camera-core", version.ref = "camerax" }
  androidx-camera-camera2 = { group = "androidx.camera", name = "camera-camera2", version.ref = "camerax" }
  androidx-camera-lifecycle = { group = "androidx.camera", name = "camera-lifecycle", version.ref = "camerax" }
  androidx-camera-view = { group = "androidx.camera", name = "camera-view", version.ref = "camerax" }
  zxing-core = { group = "com.google.zxing", name = "core", version.ref = "zxingCore" }
  ```
  > 若離線/鏡像環境無 `1.5.2`，允許退用 `1.6.0`；**嚴禁引入** `camera-video`、`camera-extensions`、`play-services-*`、`mlkit-*`、任何分析／廣告／雲端 SDK。
- `SchedulePolicy.FormatCountdown(TimeSpan)`（Windows）**保持不變**（避免破壞既有 `MM:SS` 單元測試）；另新增 `SchedulePolicy.FormatCountdownHms(TimeSpan)` 固定輸出 `HH:MM:SS` 供 `LockOverlayForm` 使用（對齊 Android `CountdownFormatter.formatHms`）。

---

## 3. 跨平台統一設計系統（對標 `ig-card-1..4.png`）

### 3.1 Design Tokens（雙平台 100% 一致）

| Token 名稱 | 色碼（Hex） | RGB（Windows `Color.FromArgb`） | 用途說明 |
|---|---|---|---|
| `BgMidnight` | `#0B0F1A` | `(11, 15, 26)` | 主視窗／Scaffold 全域底色（不死黑、不刺眼） |
| `BgAmbientIndigo` | `#0F1426` | `(15, 20, 38)` | 頂部／卡片微層次漸層（Windows 維持純色零效能開銷） |
| `BgLockPure` | `#000000` | `(0, 0, 0)` | 雙端夜間鎖屏全螢幕底色（OLED 節電友善） |
| `BgLockCard` | `#070A12` | `(7, 10, 18)` | Windows `LockOverlayForm` 中央微框卡片底色（對標 `ig-card-1`） |
| `CardSurface` | `#13192B` | `(19, 25, 43)` | 一般圓角卡片底色（12dp / 12px 圓角） |
| `CardElevated` | `#171E38` | `(23, 30, 56)` | 重點／強調卡片底色（對標 `ig-card-2` 中段與 `ig-card-4` 步驟框） |
| `InputSurface` | `#0C1120` | `(12, 17, 32)` | 輸入框、下拉、時間膠囊、進度條軌道 |
| `CardBorder` | `#232D47` | `(35, 45, 71)` | 一般卡片 1px/1dp 細框 |
| `CardBorderAccent` | `#384375` | `(56, 67, 117)` | 重點卡片／作用中分頁細框 |
| `Divider` | `#1E273E` | `(30, 39, 62)` | 水平分隔線與固定底欄頂線 |
| `IceBlue` | `#38BDF8` | `(56, 189, 248)` | 主要按鈕、左豎條重點提示、作用中狀態燈 |
| `IceBlueLight` | `#7DD3FC` | `(125, 211, 252)` | Windows 鎖屏大號倒數、時間膠囊文字、次強調標語 |
| `Lavender` | `#818CF8` | `(129, 140, 248)` | 同步主色、次級高亮 |
| `LavenderLight` | `#A5B4FC` | `(165, 180, 252)` | Android 鎖屏倒數（對標 `ig-card-1` 右側）、編號標籤 |
| `TextPrimary` | `#F8FAFC` | `(248, 250, 252)` | 主標與核心數值 |
| `TextSecondary` | `#94A3B8` | `(148, 163, 184)` | 副標與項目說明 |
| `TextMuted` | `#64748B` | `(100, 116, 139)` | 低存在感附註與頁尾提示 |
| `PillActiveBg / Border / Text` | `#0E2922` / `#1B4D3E` / `#4ADE80` | `(14,41,34)` / `(27,77,62)` / `(74,222,128)` | 運作中／已連線／已通過校驗膠囊 |
| `PillLockBg / Border / Text` | `#2D141C` / `#5A2433` / `#FB7185` | `(45,20,28)` / `(90,36,51)` / `(251,113,133)` | 霸屏鎖定中／錯誤警示膠囊（對標 `ig-card-1` 紅膠囊） |
| `PillWarnBg / Border / Text` | `#2A200E` / `#5C4518` / `#FBBF24` | `(42,32,14)` / `(92,69,24)` / `(251,191,36)` | 測試模式／預告／暫停提醒膠囊 |
| `PillInfoBg / Border / Text` | `#1B2240` / `#2D3860` / `#A5B4FC` | `(27,34,64)` / `(45,56,96)` / `(165,180,252)` | 品牌標籤、步驟標籤（`01`、`STEP 1`） |
| `CalloutBg / Border / Stripe` | `#0F1C2C` / `#1E3550` / `#38BDF8` | `(15,28,44)` / `(30,53,80)` / `(56,189,248)` | 左側 4px/4dp 冰藍豎條摘要卡（對標 `ig-card-2` 底部） |

### 3.2 字體與符號規範（零豆腐方塊）
- **Windows**：UI 字體 `"Microsoft JhengHei UI"`；倒數／時間膠囊／版本號／IP／6 位配對碼一律 `"Consolas"`（等寬）。
- **Android**：Material 3 `Typography` 數字欄位加 `fontFeatureSettings = "tnum"`，倒數／PIN／版本／時間膠囊採 `FontFamily.Monospace`。
- **符號白名單（嚴格 BMP 單碼點，禁止非 BMP Emoji 及 `U+FE0F`）**：
  - `☾` (`U+263E`) 夜間守護｜`☀` (`U+2600`) 久坐護眼｜`⇄` (`U+21C4`) 裝置同步
  - `●` (`U+25CF`) 狀態燈｜`✓` (`U+2713`) 成功｜`↻` (`U+21BB`) 檢查／同步｜`♪` (`U+266A`) 試聽｜`■` (`U+25A0`) 停止｜`◉` (`U+25C9`) 護眼｜`◆` (`U+25C6`) 預告｜`★` (`U+2605`) 新版。
  - **嚴禁** 將參考圖 IG 卡片中的 `😂`、`😴`、`🙏`、`👇` 等非 BMP Emoji 放進 App UI 字串（尤其 Windows GDI 必出方塊缺字）。

### 3.3 雙平台 3 分頁對稱結構與線框配置

#### A. Windows `SettingsForm`（自繪圓角卡片、`rootWidth = 580`, `cardWidth = 544`，零 `TabControl` 白邊）
保留既有 `_scrollHost`（`AutoScrollMargin = Size.Empty` + 停→調尺寸→啟防遲滯）、動態 `_updateBannerPanel`（`_isUpdateBannerVisible`）、底部固定 `_footerBar`（永遠常駐不隨捲動裁切）與 `_cardAppUpdate`。

```text
+-------------------------------------------------------------------+  w=580 (邏輯 px)
|  [● SLEEPENFORCER]                                     [ v2.4.0 ] |  Header (y=12..68)
|  SleepEnforcer 全天候健康守護                                     |
|  [● 夜間守護待命中 · 距下次鎖定 03 小時 12 分]   (語意膠囊狀態列) |
|                                                                   |
|  +-----------------+  +-----------------+  +-----------------+    |  3 分頁分段切換列
|  |   ☾ 夜間守護    |  |   ☀ 久坐護眼    |  |   ⇄ 裝置同步    |    |  每顆 w=178, gap=5, h=38
|  +-----------------+  +-----------------+  +-----------------+    |
|                                                                   |
|  [ (可選) ★ 發現新版本 v2.5.0  更新說明 | 立即更新 | 稍後 | 略過 ]|  _updateBannerPanel (條件顯示)
|                                                                   |
|  +-------------------------------------------------------------+  |  Active Tab Panel
|  | (Tab 1 夜間守護)                                            |  |  - 排程時間與星期卡 (1px #232D47)
|  |   預計時段 [01:30 – 02:30]  啟用開關 / 星期 / 標語          |  |  - 舒眠音樂與自動靜音卡
|  |   舒眠提醒模式 / 音量滑桿 / 試聽按鈕 / 自動靜音             |  |  - 左豎條摘要提示卡 (ig-card-2 底)
|  |   系統守護 (開機自啟 / 封鎖手把映射) / 安全測試 (10/15/30s) |  |  - 安全測試卡
|  +-------------------------------------------------------------+  |
|  | (Tab 2 久坐護眼)                                            |  |  - 工作時段與工作日卡
|  |   [✓] 啟用工作久坐護眼  |  [均衡 25/50] [嚴格 20/60] [深度] |  |  - 護眼/久坐整數倍參數卡
|  |   狀態註記（離座重置／已由手機活動重置）                    |  |  - 左豎條節奏摘要卡
|  |   預告說明：護眼前 15s / 久坐前 30s 先冒右下角通知不搶遊戲  |  |  - 預覽護眼條 / 15s 霸屏測試卡
|  +-------------------------------------------------------------+  |
|  | (Tab 3 裝置同步)                                            |  |  - 配對狀態膠囊 ([● 已連線] / [未配對])
|  |   [QR Code 240x240 純 C#]  配對碼: 482 913 (剩 04:32)       |  |  - 產生配對碼 / 解除配對
|  |   電腦區網 IP: 192.168.1.10 : 47821  [↻ 立即同步]           |  |  - 防火牆提示與手動輸入引導
|  |   自選同步數據（4 組獨立開關，預設全開）：                  |  |  - 雙方皆勾選時才生效（交集原則）
|  |     [✓] 夜間睡眠排程與防反悔鎖定對齊                        |  |
|  |     [✓] 舒眠音樂與靜音偏好                                  |  |
|  |     [✓] 工作時段與久坐／護眼參數                            |  |
|  |     [✓] 即時活動狀態互認（起身／離開重置）                  |  |
|  |   裝置專屬項不跨機同步（開機自啟 / 更新偏好 / 感測器權限）  |  |
|  +-------------------------------------------------------------+  |
|                                                                   |
|  +-------------------------------------------------------------+  |  _cardAppUpdate (共用, h=88)
|  | 版本與更新  [v2.4.0]  [✓] 自動檢查更新     [↻ 檢查更新]     |  |
|  | 狀態 / 進度條 / 立即套用 / 網頁查看                         |  |
|  +-------------------------------------------------------------+  |
+-------------------------------------------------------------------+
| 關閉視窗縮小至系統匣保護              [ 儲存設定 ] [ 縮小至系統匣 ]|  _footerBar (固定 Dock Bottom, h=52)
+-------------------------------------------------------------------+
```

**Windows 視窗高度與高 DPI 核算表（`ReflowVerticalLayout` + `EnsureFitsWithinWorkingArea`）**：
- 邏輯基準內容寬 `580`（卡片 `544`），單一分頁高度統一控管 ≤ **`660px`**（含 Header 114 + Tab 660 + UpdateCard 88 + Gap 24 = `886px`；含 Footer `52px` + 標題列約 `38px` ≈ **`976px`** 理想總高）。
- 多解析度適配（`maxAllowedHeight = floor(workingArea.Height * 0.90)`）：

| 解析度 @ DPI 縮放 | 可用工作區高度 (估算) | `maxAllowedHeight` | 是否啟用 `_scrollHost` | 底部 `_footerBar` 與右側 |
|---|---|---|---|---|
| `1366×768 @ 100%` | `728 px` | `655 px` | 是（自動顯示捲軸，`width + ScrollBarWidth`） | **常駐零裁切** |
| `1920×1080 @ 100%` | `1040 px` | `936 px` | 是（微幅捲動，不吃底） | **常駐零裁切** |
| `1920×1080 @ 125%` | `1030 px` | `927 px` | 是（內容放大 1.25×） | **常駐零裁切** |
| `1920×1080 @ 150%` | `1020 px` | `918 px` | 是（內容放大 1.50×） | **常駐零裁切** |
| `1920×1080 @ 200%` | `1000 px` | `900 px` | 是（內容放大 2.00×，寬度 `<= workingArea.Width - 24`） | **常駐零裁切** |
| `3840×2160 @ 150%` | `2100 px` | `1890 px` | 否（完整一頁展開） | **常駐零裁切** |
| `3840×2160 @ 200%` | `2080 px` | `1872 px` | 否（完整一頁展開） | **常駐零裁切** |

> 注意：當 `1920×1080 @ 200%` 時，有效邏輯寬為 `960 px`；`580 * 2 = 1160 px` 仍遠小於 `1920 - 24 = 1896 px`，水平不裁切。惟所有分頁文字、時間選擇器與 `QR` 圖片均須隨 `_dpiScale` 縮放且不重疊。

#### B. Windows `LockOverlayForm`（對標 `ig-card-1.png` 中央預覽卡 + 修復高 DPI）
- 外背景：`#000000` 覆蓋全部虛擬桌面（含負座標副螢幕）。
- 主螢幕正中央微框容器：`#070A12` 底色、`1px #1E273E` 細框、圓角 `20 * scale` px，寬 `min(760 * scale, primaryRect.Width - 80 * scale)`、高 `min(460 * scale, primaryRect.Height - 100 * scale)`。
- **字級全數改為 `GraphicsUnit.Pixel`**（`const float pxPerPt = 96f / 72f;`, `scale = Clamp(primaryRect.Height / 1080f, 0.65f, 1.5f)`）：
  1. 狀態膠囊（正式：`#2D141C` 底 / `#5A2433` 框 / `#FB7185` 字 `● 01:30 霸屏鎖定中`；測試：`#2A200E` 底 / `#5C4518` 框 / `#FBBF24` 字 `● 測試模式 · 倒數結束自動還原`）：`13pt * pxPerPt * scale`。
  2. 主標語（`_headlineText`）：`42pt * pxPerPt * scale`, Bold, `#F8FAFC`。
  3. 等寬大倒數（`Consolas`, `SchedulePolicy.FormatCountdownHms(remaining)` → `00:59:42`）：`64pt * pxPerPt * scale`, Bold, `#7DD3FC`。
  4. 副說明（`時間到自動解鎖 · Windows 電腦版` 或測試模式提示）：`14pt * pxPerPt * scale`, `#64748B`。
- **絕對紅線**：零關閉鈕、零退出鈕、零緊急解鎖鈕、保留空白游標與鍵鼠鎖。

#### C. Windows `SedentaryBreakOverlayForm` 與 `FloatingCareBannerForm`
- `SedentaryBreakOverlayForm`：底色改 `#0B0F1A`、卡片 `#13192B` + `#232D47` 框（編號膠囊 `01`～`04` 對標 `ig-card-3` `#1B2240` + `#7DD3FC`）、等寬倒數 `#7DD3FC`、底部長按 3 秒緊急解鎖按鈕維持 `HoldToUnlockTracker` 與 `GraphicsUnit.Pixel`。
- `FloatingCareBannerForm`：嚴格固定於主螢幕工作區**底部正中央**（嚴禁右上角），五層零搶焦點不變；視覺改為 `#13192B`（預告 `#2A200E`）+ 左側 `4px` `#38BDF8`（預告 `#FBBF24`）豎條 + `#232D47` 細框 + `Consolas` 等寬倒數。

#### D. Android 主畫面（`MainScreen`）與鎖屏／久坐覆蓋
- `Scaffold(containerColor = BgMidnight)` + `WindowInsets.safeDrawing` + `widthIn(max = 600.dp)` 置中（支援直橫向／摺疊機）。
- 頂部精簡 `StatusHeroCard`（品牌膠囊 `● SleepEnforcer` + 狀態燈膠囊 + 預計鎖定時段與即時倒數）→ `UpdateAvailableBannerChip` → **`SegmentedTabBar`（`☾ 夜間守護` ｜ `☀ 久坐護眼` ｜ `⇄ 裝置同步`）** → 對應分頁卡片 → 底部共用 `UpdateCard`（點擊更新通知 `EXTRA_OPEN_UPDATE_SECTION` 自動捲動至更新卡片，不受分頁影響）。
- `LockScreenContent` 與 `OverlayShieldController`（原生 View 雙層一致）對標 `ig-card-1` 右側手機卡片：`#000000` OLED 底、頂部狀態膠囊（正式 `#2D141C/#FB7185` `● 霸屏鎖定中`、測試 `#2A200E/#FBBF24`）、純白標語 `#F8FAFC`、柔和薰衣草紫等寬倒數 `#A5B4FC`（`tnum`, 56sp）、柔和說明 `#94A3B8` + 安全白名單附註 `#64748B`；**絕無退出／跳過／返回按鈕**。
- `SedentaryBreakOverlayActivity` / `SedentaryBreakScreen`：午夜藍黑 `#0B0F1A`、頂部冰藍膠囊 `● 久坐大休息`、4 張動作小卡（對標 `ig-card-3` 編號膠囊）、等寬倒數 `#7DD3FC`、底部長按 3 秒緊急解鎖按鈕（放開未滿 3 秒歸零）。
- Android 護眼懸浮條：優先使用 `WindowManager` 懸浮窗（`TYPE_ACCESSIBILITY_OVERLAY` 或 `TYPE_APPLICATION_OVERLAY` + `FLAG_NOT_FOCUSABLE | FLAG_NOT_TOUCH_MODAL`），錨定於**底部正中央、高出系統導覽手勢區（`navigationBars` + `displayCutout` insets）`16dp`**，左側冰藍 `4dp` 豎條；若無覆蓋權限則降級為 `CHANNEL_WORK_CARE` 靜音通知。

---

## 4. 完整資料模型、設定欄位與舊檔無損升級

### 4.1 Windows `settings.json`（`AppSettings.cs`，`v2.3.0` → `v2.4.0` 無損升級）
所有新增 `[DataMember]` 均於 `ApplyDefaults()`（`[OnDeserializing]`）填入安全預設值；舊版 `v2.0.0`～`v2.3.0` JSON 缺少欄位時自動無損升級。

| 新增欄位 | 型別 | 預設值 | 說明 / 是否跨機同步 |
|---|---|---|---|
| `DeviceId` | `string` | 首次產生隨機 16 hex 字元 | 本機永久裝置識別（不變） |
| `DeviceName` | `string` | `Environment.MachineName`（截斷 24 字） | 顯示於對端已配對裝置卡 |
| `SyncPaired` | `bool` | `false` | 是否已配對 |
| `SyncPeerDeviceId` | `string` | `""` | 配對對象 ID |
| `SyncPeerDeviceName` | `string` | `""` | 配對對象名稱 |
| `SyncPeerLastIp` | `string` | `""` | 最後成功連線之 RFC 1918 IP |
| `SyncPeerLastPort` | `int` | `47821` | 對端或本機 TCP 埠號 |
| `SyncPairedKeyProtected` | `string` | `""` | **DPAPI 加密**之 32B `masterKey`（Base64），絕不存明文 |
| `SyncListenPort` | `int` | `47821` | 本機區網 TCP 監聽埠（範圍 `1024..65535`） |
| `SyncNightScheduleEnabled` | `bool` | `true` | 開關①：夜間排程與防反悔對齊 |
| `SyncAudioPreferencesEnabled` | `bool` | `true` | 開關②：舒眠音樂與靜音偏好 |
| `SyncWorkGuardEnabled` | `bool` | `true` | 開關③：工作時段與久坐／護眼參數 |
| `SyncActivityResetEnabled` | `bool` | `true` | 開關④：即時活動狀態互認 |
| `NightScheduleUpdatedAtUtc` | `string` | `""`（空=未曾手動修改=0） | 分類① 獨立 LWW 時間戳（ISO-8601 UTC） |
| `NightScheduleSourceDeviceId` | `string` | `""` | 分類① 最後修改來源 |
| `AudioPrefsUpdatedAtUtc` | `string` | `""` | 分類② 獨立 LWW 時間戳 |
| `AudioPrefsSourceDeviceId` | `string` | `""` | 分類② 最後修改來源 |
| `WorkGuardUpdatedAtUtc` | `string` | `""` | 分類③ 獨立 LWW 時間戳 |
| `WorkGuardSourceDeviceId` | `string` | `""` | 分類③ 最後修改來源 |
| `LastSyncUtc` | `string` | `""` | 上次成功同步時間 |
| `AlignedNightLockEndUtc` | `string` | `""` | 來自配對端之即時鎖定對齊結束時刻（防重開機破功，上限 `now + 8h`） |
| `DeferredNightScheduleJson` | `string` | `""` | 鎖屏期間收到之較新夜間排程暫存，待本次鎖定自然結束後自動套用 |
| `DeferredNightUpdatedAtUtc` | `string` | `""` | 暫存排程時間戳 |
| `DeferredNightSourceDeviceId` | `string` | `""` | 暫存排程來源裝置 ID |

> **絕不跨機同步（維持本機獨立）**：`AutoStartEnabled`、`BlockControllerApps`、`AutoCheckUpdates`、`LastUpdateCheckUtc`、`SkippedUpdateVersion`、`SnoozedUpdateVersion`、`SnoozedUntilUtc`。

### 4.2 Android DataStore（`SettingsRepository.kt`，`v1.2.0` → `v1.3.0` 無損升級）
既有 `SleepSettings`、`MuteRecoverySnapshot`、`UpdateSettings` 的所有 Preferences Key **完全不改名、不變更型別**。新增以下三組 Key（缺失時自動退回安全預設值）：

#### A. `WorkGuardSettings`（亮屏護眼 ＋ 久坐 ＋ 移動偵測）
| DataStore Key | 型別 | 預設值 | 邊界／是否同步 |
|---|---|---|---|
| `work_guard_enabled` | `Boolean` | `false` | 同步③ |
| `work_all_day_eye_care` | `Boolean` | `false` | 本機顯示模式（全天監測亮屏護眼，不覆蓋 Windows 工作區間） |
| `work_start_hour` / `work_start_minute` | `Int` | `9` / `0` | 同步③（`0..23` / `0..59`） |
| `work_end_hour` / `work_end_minute` | `Int` | `18` / `0` | 同步③（`0..23` / `0..59`） |
| `work_enabled_days_csv` | `String` | `null`→週一～五；`""`→空集合 | 同步③（區分未設定與明確全空） |
| `work_eye_interval_minutes` | `Int` | `25` | 同步③（`10..120`） |
| `work_eye_duration_seconds` | `Int` | `40` | 同步③（`15..180`） |
| `work_sedentary_multiplier` | `Int` | `2` | 同步③（`1..6`） |
| `work_sedentary_break_minutes` | `Int` | `5` | 同步③（`1..30`） |
| `work_step_detection_enabled` | `Boolean` | `true` | 本機感測器開關（絕不同步） |
| `work_step_threshold` | `Int` | `30` | 本機門檻（`15..100` 步，絕不同步） |
| `work_location_move_enabled` | `Boolean` | `false` | **預設關閉**（開啟才申請 `ACCESS_COARSE_LOCATION`，絕不同步、座標不落地） |

#### B. `SyncSettings`（配對與 4 大開關）
| DataStore Key | 型別 | 預設值 |
|---|---|---|
| `sync_device_id` | `String` | 首次產生隨機 16 hex 字元 |
| `sync_device_name` | `String` | `Build.MODEL`（截斷 24 字） |
| `sync_paired` | `Boolean` | `false` |
| `sync_peer_device_id` / `sync_peer_device_name` | `String` | `""` |
| `sync_peer_last_ip` / `sync_peer_last_port` | `String` / `Int` | `""` / `47821` |
| `sync_paired_key_wrapped` | `String` | `""`（Android Keystore AES-GCM 密文 `ivB64:cipherB64`） |
| `sync_flag_night` / `sync_flag_audio` / `sync_flag_work` / `sync_flag_activity` | `Boolean` | 全部預設 `true` |
| `sync_night_updated_ms` / `sync_night_source` | `Long` / `String` | `0L` / `""` |
| `sync_audio_updated_ms` / `sync_audio_source` | `Long` / `String` | `0L` / `""` |
| `sync_work_updated_ms` / `sync_work_source` | `Long` / `String` | `0L` / `""` |
| `sync_last_sync_epoch_ms` | `Long` | `0L` |
| `sync_aligned_lock_end_epoch_ms` | `Long` | `0L`（對齊鎖定結束時刻，上限 `now + 8h`） |
| `sync_deferred_night_json` / `sync_deferred_night_ms` / `sync_deferred_night_source` | `String` / `Long` / `String` | `""` / `0L` / `""` |

---

## 5. 區網同步加密協定精確合約（雙端一次寫對互通）

### 5.1 金鑰派生（Zero Ambiguity）
令輸入為 UTF-8 編碼之精確位元組，無結尾 null 或額外換行：
- `ecdhHash = SHA256(Z_x_BE32)`（32 bytes；**注意**：`Z_x_BE32` 為 P-256 共享點 X 座標固定 32 位元組大端序，前導 `0x00` 不可省略。Windows `ECDiffieHellmanCng` 設 `KeyDerivationFunction = Hash`, `HashAlgorithm = CngAlgorithm.Sha256`, `SecretPrepend = null`, `SecretAppend = null` 時，`DeriveKeyMaterial()` 輸出即等於 `SHA256(Z_x_BE32)`！）
- `pairSecretBytes`：
  - QR 軌：解碼 Base64url 之 32-byte 隨機 `tempPairKey`（原樣位元組）。
  - PIN 軌：`UTF8(pin6)`（6 位 ASCII 數字，例如 `"482913"`）。
- `transcriptHash = SHA256(UTF8(sessionIdHex) || hostPubSec1_65 || clientPubSec1_65)`（32 bytes）。
- 配對階段臨時金鑰：
  - `pairBaseKey = HMAC-SHA256(ecdhHash, UTF8("SleepEnforcer/v1/pair/") || pairSecretBytes || transcriptHash)`
  - `pairEncKey = HMAC-SHA256(pairBaseKey, UTF8("SleepEnforcer/v1/enc"))`
  - `pairMacKey = HMAC-SHA256(pairBaseKey, UTF8("SleepEnforcer/v1/mac"))`
- 配對完成後永久共享金鑰：
  - `masterKey = HMAC-SHA256(ecdhHash, UTF8("SleepEnforcer/v1/master/") || pairBaseKey || hostNonce16 || clientNonce16)`（32 bytes，持久化於 DPAPI / Keystore）
- 一般同步通訊金鑰：
  - `encKey = HMAC-SHA256(masterKey, UTF8("SleepEnforcer/v1/enc"))`（32 bytes）
  - `macKey = HMAC-SHA256(masterKey, UTF8("SleepEnforcer/v1/mac"))`（32 bytes）

#### 公鑰格式轉換（SEC1 ↔ Windows CNG `ECCPUBLICBLOB`）
- **線上傳輸格式**：一律 **65-byte 未壓縮 SEC1 點** = `0x04 || X(32B BE) || Y(32B BE)`，JSON 中以無填補 Base64url 編碼。
- **Windows CNG 轉出／轉入（72-byte `ECCPUBLICBLOB`）**：
  - `[0..3]` Magic `ECK1`（`0x45, 0x43, 0x4B, 0x31`）
  - `[4..7]` `cbKey` 小端序 `0x20, 0x00, 0x00, 0x00`（32）
  - `[8..39]` `X(32B BE)`
  - `[40..71]` `Y(32B BE)`
  - 轉換只需複製 `[8..71]` 到 `sec1[1..64]`（`sec1[0] = 0x04`），反向亦然。
- **Android Java 轉出／轉入**：
  - `ECPublicKey.w.affineX` / `affineY` 轉固定 32-byte 大端無號陣列（截掉前導符號位 `0x00` 或左側補 `0x00` 至 32B）。
  - 轉入使用 `BigInteger(1, x32)`、`BigInteger(1, y32)` + 本機 P-256 `ECParameterSpec` + `KeyFactory.getInstance("EC").generatePublic(ECPublicKeySpec(...))`。

### 5.2 UDP 發現封包格式（埠 `47822`，固定 28 bytes，零敏感資訊）
| 位移 | 長度 | 內容 |
|---|---|---|
| `0..3` | 4B | Magic：`"SEP1"`（Android 探針）或 `"SEB1"`（Windows 廣播／單播回覆） |
| `4` | 1B | Protocol Version：`0x01` |
| `5` | 1B | Flags：`0x00`（保留） |
| `6..7` | 2B | `tcpPort`：`uint16 BE`（探針填 `0`；回覆填 Windows 實際 TCP 監聽埠） |
| `8..15` | 8B | `beaconNonce`：CSPRNG 隨機 8 bytes（每次重發更新，防跨網追蹤關聯） |
| `16..27` | 12B | `pairTag`：`HMAC-SHA256(macKey, bytes[0..15])[0..11]`（前 12 bytes） |

> 接收端必須驗證來源 IP 屬 RFC 1918 且 `pairTag` 以常數時間比對相符；任何失敗直接靜默丟棄，不寫 log 洪泛。

### 5.3 TCP 未加密握手前導封包（僅限配對模式開啟時）
固定長度前導：`[0..3]` Magic `"SEI1"` + `[4]` Version `0x01` + `[5]` Type（`0x00` = `PairInitReq`，`0x01` = `PairInitResp`）+ `[6..9]` `payloadLen uint32 BE`（上限 `4096` bytes）+ UTF-8 JSON：
- `PairInitReq`（Android → Windows）：
  `{"v":1,"mode":"qr"|"pin","sessionId":"<16hex or empty>","clientPub":"<b64url 65B>","clientNonce":"<b64url 16B>"}`
- `PairInitResp`（Windows → Android，**僅當配對會話有效、未逾期且失敗次數 < 5 時回應，否則直接關閉連線**）：
  `{"v":1,"sessionId":"<16hex>","expiresAtMs":1766323500000,"hostPub":"<b64url 65B>","hostNonce":"<b64url 16B>"}`

### 5.4 TCP `SES1` 認證加密封包（配對請求／回應與全部日常同步）
| 位移 | 長度 | 欄位 | 規則 |
|---|---|---|---|
| `0..3` | 4B | Magic | ASCII `"SES1"` (`0x53 0x45 0x53 0x31`) |
| `4` | 1B | Version | `0x01` |
| `5` | 1B | MsgType | `0x01`=PairRequest, `0x02`=PairResponse, `0x03`=StateExchange, `0x04`=SyncDelta, `0x05`=SyncAck, `0x06`=ActivityReset, `0x07`=LockAlign, `0x08`=Unpair, `0x09`=Ping, `0x0A`=Pong, `0x0F`=Error |
| `6..7` | 2B | Flags | `uint16 BE` (`0x0000`) |
| `8..15` | 8B | `timestampEpochMs` | `int64 BE`（UTC 毫秒） |
| `16..31` | 16B | `nonce` | CSPRNG 16 bytes（防重放識別） |
| `32..47` | 16B | `iv` | CSPRNG 16 bytes（AES-256-CBC IV） |
| `48..51` | 4B | `ciphertextLen` | `uint32 BE`（必須 `16 <= len <= 65536` 且 `len % 16 == 0`，先驗長度再配緩衝） |
| `52..52+L-1` | `L` B | `ciphertext` | `AES-256-CBC/PKCS7(encKey, iv, UTF8(json))` |
| `52+L..52+L+31` | 32B | `hmacTag` | `HMAC-SHA256(macKey, bytes[0 .. 52+L-1])` |

**接收端嚴格驗證順序（不可顛倒）**：
1. 驗證對端 IP 屬 RFC 1918（測試模式注入 loopback 例外）。
2. 驗證 Magic `"SES1"`、Version `0x01`、已知 `MsgType`、Flags `0`、`ciphertextLen` 範圍與 16 倍數。
3. 以 `readTimeout = 5000ms` 讀滿 `ciphertext` 與 `hmacTag`。
4. **先驗證 `HMAC-SHA256`（常數時間比對）**；失敗立即丟棄（配對會話內則 `failedAttempts++`，達 **5** 立刻銷毀會話！）。
5. 驗證 `|localUtcMs - timestampEpochMs| <= 300_000L`（±5 分鐘）。
6. 驗證 `nonce` 不存在於滑動重放快取（TTL 10 分鐘，上限 2048 筆 FIFO 淘汰），通過後寫入快取。
7. 解密 `AES-256-CBC/PKCS7`，嚴格 UTF-8 解碼並驗證 JSON 格式與欄位型別（巢狀深度上限 16、字串上限 64KB）。

### 5.5 QR Code URI Payload 與 JSON 負載合約

**QR Code URI（純 ASCII，約 85–95 bytes → QR Version 6-M, 41×41 模組）**：
```text
SE1|<ipv4>|<port>|<sessionId16Hex>|<tempPairKeyB64url43>|<expiresEpochSec>
```
範例：`SE1|192.168.1.10|47821|a1b2c3d4e5f60708|xY3k9...43chars...|1766323500`
> 嚴禁將 6 位數 PIN、裝置名稱或排程寫入 QR Code。

**`PairRequest`（`0x01`，以 `pairEncKey`/`pairMacKey` 加密）**：
```json
{
  "deviceId": "9f8e7d6c5b4a3210",
  "deviceName": "Galaxy S24",
  "platform": "android",
  "flags": { "night": true, "audio": true, "work": true, "activity": true }
}
```
**`PairResponse`（`0x02`，以 `pairEncKey`/`pairMacKey` 加密）**：
```json
{
  "accepted": true,
  "deviceId": "1a2b3c4d5e6f7890",
  "deviceName": "BARNEY-PC",
  "platform": "windows",
  "tcpPort": 47821,
  "flags": { "night": true, "audio": true, "work": true, "activity": true }
}
```
（雙方收到後立即改用永久 `masterKey`，銷毀配對會話，並發送一次 `StateExchange` 完成初始對齊！）

**`StateExchange`（`0x03`） / `SyncDelta`（`0x04`）JSON**：
```json
{
  "deviceId": "9f8e7d6c5b4a3210",
  "deviceName": "Galaxy S24",
  "sentAtMs": 1766323200123,
  "flags": { "night": true, "audio": true, "work": true, "activity": true },
  "activeScheduledLockEndMs": 0,
  "nightSchedule": {
    "updatedAtMs": 1766323199000,
    "sourceDeviceId": "9f8e7d6c5b4a3210",
    "scheduleEnabled": true,
    "startHour": 1,
    "startMinute": 0,
    "durationMinutes": 60,
    "enabledDaysMask": 127,
    "preWarningMinutes": 5,
    "reminderMessage": "該去睡覺了"
  },
  "audioPrefs": {
    "updatedAtMs": 1766320000000,
    "sourceDeviceId": "1a2b3c4d5e6f7890",
    "reminderMode": "AudioOnly",
    "musicVolumePercent": 60,
    "autoMuteOnLock": true
  },
  "workGuard": {
    "updatedAtMs": 1766322000000,
    "sourceDeviceId": "1a2b3c4d5e6f7890",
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
> **`enabledDaysMask` / `workDaysMask` 位元定義（跨平台零歧義）**：`bit 0 = Sunday`、`bit 1 = Monday`、...、`bit 6 = Saturday`（`127` = 每天，`62` = 週一至週五，對齊 C# `DayOfWeek`）。
> **`reminderMode` 標準字串**：`"AudioOnly"` | `"AudioAndNotification"` | `"NotificationOnly"`（對齊 Windows `ReminderModePolicy`）。

**`ActivityReset`（`0x06`）**：
```json
{
  "deviceId": "9f8e7d6c5b4a3210",
  "eventId": "c1d2e3f4a5b60708",
  "reason": "steps",
  "occurredAtMs": 1766323200000,
  "flags": { "night": true, "audio": true, "work": true, "activity": true }
}
```
`reason` 值：`"steps"` | `"location"` | `"pc_idle"`。

**`LockAlign`（`0x07`）**：
```json
{
  "deviceId": "1a2b3c4d5e6f7890",
  "activeScheduledLockEndMs": 1766340000000,
  "reminderMessage": "該去睡覺了",
  "windowRange": "01:00 – 02:00",
  "flags": { "night": true, "audio": true, "work": true, "activity": true }
}
```
**`SyncAck`（`0x05`）**：`{"deviceId":"...","acceptedCategories":["night","work"],"rejectedNightLockActive":false,"activeScheduledLockEndMs":0}`  
**`Unpair`（`0x08`）**：`{"deviceId":"...","reason":"user_unpair"}`

### 5.6 跨平台測試向量規範（T1/T3 必填，T6 交叉驗證）
實作須於 Windows 與 Android 單元測試同時驗證同一組固定測試向量（`masterKey` = `00..1F` 32B 遞增、`nonce` = `A0..AF` 16B、`iv` = `B0..BF` 16B、`timestampEpochMs` = `1766323200000L`、`MsgType` = `0x06`、`json` = `{"deviceId":"01","eventId":"02","reason":"steps","occurredAtMs":1766323200000,"flags":{"night":true,"audio":true,"work":true,"activity":true}}`）：
1. 比對 `encKey` 與 `macKey` SHA-256 hex 完全一致。
2. 比對 `SES1` 完整封包 Hex 位元組逐 byte 完全一致。
3. 比對固定 SEC1 公鑰 ↔ Windows 72B `ECCPUBLICBLOB` 雙向轉換與 `SHA256(Z_x_BE32)` 完全一致。

---

## 6. 配對、衝突合併、防反悔與離線補齊狀態機

### 6.1 配對與失敗鎖定流程
```mermaid
sequenceDiagram
    participant U as 使用者
    participant W as Windows 主機
    participant A as Android 手機

    U->>W: 切換「裝置同步」→ 產生配對 QR / 6 位碼
    Note over W: 建立 PairingSession (TTL=5min, maxFails=5)<br/>產生 ECDH 金鑰、tempPairKey(32B)、pin6
    alt 主軌：掃描 QR Code
        U->>A: 掃描 QR (需選配 CAMERA 權限)
        A->>W: TCP 連 ip:port → SEI1 PairInitReq(mode="qr", sessionId, clientPub, clientNonce)
    else 備援：手動輸入 6 位碼 (+ 區網 IP:埠)
        U->>A: 輸入 IP、埠(預設47821)、6 位配對碼
        A->>W: TCP 連 ip:port → SEI1 PairInitReq(mode="pin", clientPub, clientNonce)
    end
    W-->>A: SEI1 PairInitResp(sessionId, expiresAtMs, hostPub, hostNonce)
    Note over W,A: 各自計算 ecdhHash → pairBaseKey → pairEncKey / pairMacKey
    A->>W: SES1 PairRequest (HMAC + AES-CBC)
    alt HMAC 驗證失敗
        Note over W: failedAttempts++；達 5 次立即銷毀會話並鎖定
        W-->>A: 關閉連線
    else HMAC 驗證通過
        W-->>A: SES1 PairResponse (accepted=true)
        Note over W,A: 派生並加密儲存永久 masterKey，銷毀配對會話
        W->>A: SES1 StateExchange (初始雙向對齊)
    end
```

### 6.2 衝突合併（嚴格交集原則 + LWW + 防反悔）
對每一類別 `C ∈ {night, audio, work}`：
1. **交集檢查**：僅當 `local.paired && local.flags[C] && remote.flags[C]` 時才進入合併；否則直接跳過（絕不覆蓋未勾選類別）。
2. **LWW 判定**：比較 `(remote.updatedAtMs, remote.sourceDeviceId)` 與 `(local.updatedAtMs, local.sourceDeviceId)`：
   - 若 `local.updatedAtMs == 0 && remote.updatedAtMs == 0`：Windows 主機勝出。
   - 否則較大者勝出；時間戳完全相同時依 `sourceDeviceId` 字典序大者勝出（雙端確定性收斂）。
3. **夜間鎖防反悔閘門（僅針對 `night` 類別）**：
   - 若本機目前處於**正式排程鎖定或已對齊鎖定中**（`localActiveScheduledLockEndMs > nowMs`），且 `incoming` 會造成下列任一結果：
     - `scheduleEnabled == false`，或
     - 新排程於當下不在鎖定時段內，或
     - 新計算之鎖定結束時刻 `< localActiveScheduledLockEndMs`
   - 則本機**拒絕立即覆蓋**，將 `incoming` 存入 `deferredNightSchedule`（維持鎖屏直至 `localActiveScheduledLockEndMs` 自然結束！），回傳 `SyncAck(rejectedNightLockActive = true)`，並立即推送 `LockAlign(localActiveScheduledLockEndMs)` 要求對端同步鎖定至同一結束時間！
   - 待本次鎖定自然結束（`nowMs >= localActiveScheduledLockEndMs`），自動將 `deferredNightSchedule`（若其時間戳仍較新）套用生效。
4. **`LockAlign` 安全驗證**：
   - 僅接收已配對來源、`local.flags.night && remote.flags.night`、`activeScheduledLockEndMs > nowMs` 且 `activeScheduledLockEndMs <= nowMs + 8 * 3600_000L`（硬上限 8 小時）。
   - **僅延長／對齊，絕不縮短既有鎖定**：`effectiveEnd = max(localActiveEnd, incomingEnd)`。
   - 安全測試鎖（`TestLock`）**絕不**發送 `LockAlign`。
5. **變更與回網時效**：
   - 使用者儲存設定後 **立即主動推送 `SyncDelta`**（區網內目標 `< 1 秒`，驗收 `<= 5 秒`）。
   - 離線重連排程：Android `ConnectivityManager.NetworkCallback`（`TRANSPORT_WIFI`）+ 15 秒前景/連線輪詢；Windows 每 3 秒偵測並接受重連，回到同區網 **`15 秒`內**自動完成 `StateExchange` 補齊。
   - **防回音風暴**：收到遠端合併後更新本機狀態與 `updatedAtMs`，**不再反向回播**同內容 `SyncDelta`（僅回 `SyncAck`）。

---

## 7. 雙端專屬模組細節

### 7.1 Windows：15s／30s 右下角通知預告與遠端活動重置
在 `src/SedentaryBreakStateMachine.cs` 採**向下相容擴充**（保留既有建構子簽章，不破壞 `v2.2.0` 測試）：
- 新增常數：`public const int EyeCarePreWarningSeconds = 15;`
- 新增內部旗標：`_eyeCarePreWarningEmittedForCycle`、`_sedentaryPreBreakBalloonEmittedForCycle`、`_localIdleResetEventPending`、`_lastRemoteResetUtc`（60s 有效顯示窗）。
- 新增 `SedentaryTickSnapshot` 唯讀屬性：
  - `ShouldEmitEyeCarePreWarningBalloon`：在 `!isNextBigBreak && remainingInCycle <= 15s && remainingInCycle > 0` 且本輪尚未發送時為 `true`（單次邊緣觸發，不影響原本 `Working` 狀態值！）。
  - `ShouldEmitSedentaryPreBreakBalloon`：在進入 `PreBreakWarning` 且本輪尚未發送時為 `true`（單次邊緣觸發）。
  - `ShouldEmitLocalIdleResetEvent`：在本機 `idleDuration >= idleResetThreshold` 首次觸發離座重置時為 `true`（單次邊緣觸發，杜絕每 250ms 狂發封包）。
  - `IsRecentlyResetByRemote`：`(utcNow - _lastRemoteResetUtc) <= TimeSpan.FromSeconds(60)`，供 `SettingsForm` 與系統匣顯示 **「已由手機活動重置」**。
- 新增 `public bool ApplyRemoteActivityReset(DateTime utcNow)`：
  - 僅在 `Working`、`EyeCareBanner`、`PreBreakWarning` 下生效（不解除正在進行的 `SedentaryBreakLock`、`TestSedentaryBreak`、`YieldedToNightLock`）；重置累積時間、週期數與兩組氣泡旗標，取消待顯示之 30 秒預告，記錄 `_lastRemoteResetUtc = utcNow`。
- `SleepEnforcerAppContext` 追蹤 `private enum BalloonKind { None, Update, PreLock, EyeCarePreWarning, SedentaryPreWarning }`：
  - `EyeCarePreWarning` → `ShowBalloonTip(5000, "SleepEnforcer 護眼微休息預告", "15 秒後護眼微休息，準備讓眼睛看遠方（不搶焦點）。", ToolTipIcon.Info)`。
  - `SedentaryPreWarning` → `ShowBalloonTip(6000, "SleepEnforcer 久坐大休息預告", "30 秒後進入 X 分鐘久坐大休息，請先暫停遊戲或存檔。", ToolTipIcon.Warning)`。
  - `OnNotifyBalloonClicked` 僅在 `BalloonKind.Update` / `PreLock` 時開啟設定視窗（點到眼休／久坐預告氣泡絕不誤彈設定視窗搶遊戲焦點！）。

### 7.2 Android：Manifest 精確 14 權限、亮屏護眼與低耗電移動偵測

#### A. `AndroidManifest.xml` 精確權限集合（供 `ManifestComplianceTest` 鎖定）
既有 11 項 + 新增 3 項選配權限 = **精確 14 項**：
1. `android.permission.SYSTEM_ALERT_WINDOW`
2. `android.permission.POST_NOTIFICATIONS`
3. `android.permission.FOREGROUND_SERVICE`
4. `android.permission.FOREGROUND_SERVICE_SPECIAL_USE`
5. `android.permission.RECEIVE_BOOT_COMPLETED`
6. `android.permission.SCHEDULE_EXACT_ALARM`
7. `android.permission.REQUEST_IGNORE_BATTERY_OPTIMIZATIONS`
8. `android.permission.WAKE_LOCK`
9. `android.permission.INTERNET`
10. `android.permission.ACCESS_NETWORK_STATE`
11. `android.permission.REQUEST_INSTALL_PACKAGES`
12. `android.permission.CAMERA`（選配，僅掃描配對 QR；拒權可手動輸入 6 位碼）
13. `android.permission.ACTIVITY_RECOGNITION`（選配，硬體計步）
14. `android.permission.ACCESS_COARSE_LOCATION`（選配，預設關閉；開啟才申請）

同步宣告可選硬體特徵（避免無相機／計步晶片裝置無法安裝）：
- `<uses-feature android:name="android.hardware.camera" android:required="false" />`
- `<uses-feature android:name="android.hardware.location" android:required="false" />`
- `<uses-feature android:name="android.hardware.sensor.stepcounter" android:required="false" />`

**新增禁止權限清單（`ManifestComplianceTest` 與合併 Manifest 雙重驗證）**：
`ACCESS_FINE_LOCATION`、`ACCESS_BACKGROUND_LOCATION`、`RECORD_AUDIO`、`CHANGE_WIFI_MULTICAST_STATE`、`ACCESS_WIFI_STATE`、`WRITE_EXTERNAL_STORAGE`、`READ_EXTERNAL_STORAGE`、`READ_PHONE_STATE`、`QUERY_ALL_PACKAGES`、`ACCESS_NOTIFICATION_POLICY`。

#### B. 純 Kotlin 狀態機（`android/core-domain/.../work/`）
- **`WorkGuardStateMachine`**：
  - 狀態：`Disabled`、`OutsideWorkHours`、`Working`、`EyeCareBanner`、`PreBreakWarning`、`SedentaryBreakLock`、`PreviewEyeCare`、`TestSedentaryBreak`、`YieldedToNightLock`。
  - 規則：`isNightLockActive == true` 永遠最高優先；僅在 `isInteractive && !isKeyguardLocked` 累積亮屏時間（工作時段內，或 `allDayEyeCare` 模式下全天累積護眼提示）；**關屏連續時間 `>= eyeCareDurationSeconds`**（預設 40s）自動重置護眼計時；關屏 `>= sedentaryBreakMinutes` 自動重置久坐計時。
  - 支援 `applyRemoteActivityReset(nowInstant)`（取消 `PreBreakWarning`、標記 `"已由電腦活動重置"` 60s）與 `completeEmergencyUnlock(nowInstant)`。
- **`HoldToUnlockTracker`**：對齊 Windows `src/HoldToUnlockTracker.cs`（連續按住滿 `3000ms` 才解鎖，途中放開或移出立即歸零）。
- **`StepMotionTracker`**：監聽 `TYPE_STEP_COUNTER` 累計值；120 秒滑動視窗內步數增量 `>= threshold`（預設 `30`，範圍 `15..100`）觸發 `onActiveMoveReset("steps")`，並設 60 秒冷卻避免連發；妥善處理重開機感測器歸零（`current < baseline` 時重設基準點不誤報）。
- **`LocationMoveTracker`**：**預設關閉，絕不使用 `GPS_PROVIDER`**；僅於開關開啟且已授權 `ACCESS_COARSE_LOCATION` 時註冊 `LocationManager.NETWORK_PROVIDER`（`minTimeMs = 120_000L`、`minDistanceM = 25f`）；純記憶體暫存前次 `(lat, lon)`，以 Haversine 公式判定距離 `>= 50.0` 公尺即觸發 `onActiveMoveReset("location")` 並**立即以新座標覆蓋丟棄舊值**（不存檔、不 log、不上傳）；關屏／停用／夜間鎖定時立刻 `removeUpdates` 並清空記憶體座標。

#### C. 通知通道與生命週期安全
- 新增 `NotificationHelper.CHANNEL_WORK_CARE`（`IMPORTANCE_DEFAULT`，低干擾，用於 30 秒大休息預告與無覆蓋權限時的護眼通知備援）。
- **絕不濫用 `LockEnforcerService` (`specialUse`)** 常駐白天計時；亮屏偵測由已存在的 `SleepGuardAccessibilityService` 進程與動態註冊 `ACTION_SCREEN_ON / ACTION_SCREEN_OFF / ACTION_USER_PRESENT` 廣播接收器驅動（關屏立即取消 1Hz 協程計時與感測器註冊，確保極低耗電）。

---

## 8. 建議子任務拆解清單（平行雙軌、嚴格檔案隔離）

> **拓撲順序**：Wave 1（`T1 ∥ T3`）→ Wave 2（`T2 ∥ T4`）→ Wave 3（`T5`）→ Wave 4（`T6` 獨立 QA ＋ 同步發布）

| 子任務 | 平台 / 軌道 | 負責檔案範圍（嚴格不重疊） | 相依 | 可驗證驗收條件 |
|---|---|---|---|---|
| **T1** | Windows 核心／同步引擎／QR／StateMachine | `build.ps1`, `test.ps1`, `src/AppSettings.cs`, `src/SchedulePolicy.cs`, `src/SedentaryBreakStateMachine.cs`, `src/SyncModels.cs`, `src/SyncCrypto.cs`, `src/SyncProtocol.cs`, `src/SyncConflictResolver.cs`, `src/SyncTransport.cs`, `src/SyncCoordinator.cs`, `src/QrCodeEncoder.cs`, `tests/SyncAndQrTests.cs`, `tests/SleepEnforcerTests.cs` | 無 | ① `test.ps1` 全數 PASS（含 `/warn:4 /warnaserror+`）；② `v2.2.0`/`v2.3.0` 舊 JSON 無損升級；③ `SES1` Encrypt-then-MAC、重放阻擋、ECDH P-256 轉換與固定向量、PIN 5 次鎖定、RFC 1918 過濾、Loopback 同步／防反悔／延遲套用、交集原則、QR Version 1–10 編碼；④ 15s/30s 氣泡單次邊緣觸發與 `ApplyRemoteActivityReset`。 |
| **T2** | Windows 午夜視覺升級／3 分頁／DPI 修復／氣泡掛載 | `src/AssemblyInfo.cs` (`2.4.0.0`), `src/ThemeTokens.cs`, `src/SettingsForm.cs`, `src/LockOverlayForm.cs`, `src/SedentaryBreakOverlayForm.cs`, `src/FloatingCareBannerForm.cs`, `src/SleepEnforcerAppContext.cs`, `tests/UiOffscreenRenderTests.cs` | T1 | ① `build.ps1 -OutPath` 與 `test.ps1` PASS；② `SettingsForm` 三分頁（`☾ 夜間守護`｜`☀ 久坐護眼`｜`⇄ 裝置同步`）零白邊、零非 BMP Emoji、保留更新橫幅與 `_footerBar`；③ `LockOverlayForm` 全用 `GraphicsUnit.Pixel` 且套用 `ig-card-1` 紅膠囊＋冰藍 `HH:MM:SS`（零後門）；④ 純離屏 `Bitmap` 驗證 7 組解析度×DPI 零裁切；⑤ **全程零 `.Show()` / `ShowDialog()` / `MessageBox.Show()` / 啟動真 `.exe`**。 |
| **T3** | Android `:core-domain` 純 Kotlin 引擎 | `android/core-domain/src/main/kotlin/com/sleepenforcer/domain/work/*`, `android/core-domain/src/main/kotlin/com/sleepenforcer/domain/sync/*`, 對應 `src/test/...` | 無 | ① `gradlew.bat :core-domain:test` 全數 PASS；② 零 Android Framework 依賴；③ 亮屏累計／關屏 ≥ 40s 重置、跨午夜班表、30s 預告、長按 3s 解鎖、夜間優先、步數重開機防溢位、50m Haversine 即時丟棄座標；④ `SES1` 加密／重放／JSON 解析／ECDH 轉換／固定向量與 T1 定義完全一致；⑤ 交集原則、LWW、防反悔與延遲套用。 |
| **T4** | Android 平台層／Manifest 14 權限／DataStore／感測器／同步 | `android/gradle/libs.versions.toml`, `android/app/build.gradle.kts`, `android/app/src/main/AndroidManifest.xml`, `android/app/src/main/res/values/strings.xml`, `android/app/src/main/kotlin/.../{data,platform,sync,work,engine}/**`, `android/app/src/main/kotlin/.../SleepEnforcerApp.kt`, `android/app/src/test/.../{ManifestComplianceTest,SettingsRepositoryV2Test,SyncCoordinatorAndroidTest}.kt` | T3 | ① `gradlew.bat testDebugUnitTest lintDebug assembleDebug` PASS；② `versionCode = 5`, `versionName = "1.3.0"`，Manifest 精確 14 項權限（無 `FINE_LOCATION`/`BACKGROUND_LOCATION`/`RECORD_AUDIO`/`CHANGE_WIFI_MULTICAST_STATE`）；③ 舊 DataStore Key 100% 無損；④ Keystore 金鑰包裝、CameraX+ZXing 解析、拒絕感測器權限零閃退、關閉定位絕不觸碰 `LocationManager`；⑤ `SedentaryBreakOverlayActivity` 初版可獨立通過 Lint/Build。 |
| **T5** | Android Compose 視覺升級／3 分頁／QR 掃描／覆蓋層 | `android/app/src/main/kotlin/.../ui/**`, `android/app/src/main/kotlin/.../guard/OverlayShieldController.kt`, `android/app/src/main/kotlin/.../work/SedentaryBreakOverlayActivity.kt`（串接 `SedentaryBreakScreen`）, `android/app/src/test/.../MainViewModelSyncAndWorkTest.kt` | T4 | ① `gradlew.bat testDebugUnitTest lintDebug assembleDebug` PASS；② 統一 `ig-card-1..4` 午夜藍黑設計系統、3 分頁結構對稱、Edge-to-Edge、不鎖直向；③ `LockScreenContent` 與 `OverlayShieldController` 對標 `ig-card-1` 右側卡（零後門）；④ `QrScannerDialog` 選配相機權限＋手動 6 位碼保底；⑤ `UpdateCard` 與通知直達功能 100% 保留。 |
| **T6** | 雙平台獨立 QA、跨平台互通驗證、安全稽核與同步發布 | 僅測試報告／獨立驗證腳本（`tests/QaR32*` / `android/app/src/test/.../QaR32*`），發布 `v2.4.0` 與 `android-v1.3.0` | T2, T5 | ① 實測 Windows C# 與 Android Kotlin **固定測試向量互通解密通過**；② 完整執行 Windows `test.ps1` + 隔離 `build.ps1` + 7 組解析度×DPI 離屏視覺人工檢視截圖；③ 完整執行 Android `testDebugUnitTest lintDebug assembleDebug` + **檢查 merged `AndroidManifest.xml`** 零違規權限／零追蹤 SDK + APK 體積與 keystore 簽章一致；④ GitHub 同步發布 Windows `v2.4.0`（Latest）與 Android `android-v1.3.0`（`--latest=false`），附 `SHA256SUMS.txt`、HTTP 200 驗證與 `v2.3.0`/`v1.2.0` 升版政策實測。 |

---

## 9. 風險、紅線稽核與緩解對策

| 風險 | 影響 | 緩解對策 |
|---|---|---|
| **Windows Defender／私人網路防火牆阻擋 TCP 47821 或 UDP 47822** | 兩端找不到彼此或連不上 | 不自動修改系統防火牆（避免提權／防毒誤報）；UI 提供明確「找不到裝置？請確認同 Wi-Fi 並允許 Windows 防火牆私人網路存取」提示＋手動輸入電腦區網 IP/埠保底連線。 |
| **跨語言 ECDH P-256 / AES-CBC / HMAC 細節偏差導致無法互通** | 配對或解密永遠失敗 | §5.1–§5.6 已釘死位元組順序（SEC1 65B ↔ `ECK1` 72B、`SHA256(Z_x_BE32)`、無填補 Base64url、HKDF 字串、Header 52B），並於 T6 強制執行雙端**同一測試向量**實測互通。 |
| **Android 裝置時鐘與電腦偏差超過 ±5 分鐘** | 正常封包被防重放時間窗丟棄 | 錯誤狀態顯示明確友善訊息「兩端裝置時間差異過大（超過 5 分鐘），請開啟自動對時」，不靜默失敗。 |
| **依賴傳遞偷夾帶禁用權限（如 `RECORD_AUDIO` / `ACCESS_FINE_LOCATION`）** | 違反最小權限紅線 | 不引入 `camera-video` / GMS / ML Kit；T6 必檢 `build/intermediates/merged_manifests/.../AndroidManifest.xml` 並對比精確 14 項權限白名單。 |
| **背景測試搶焦點或喚醒現役 `SleepEnforcer.exe`** | 把使用者打電動畫面踢回桌面 | 所有 Windows UI 與整合測試一律採離屏 `Bitmap` + DI Loopback/Mock，禁止 `.Show()` / `ShowDialog()` / `MessageBox.Show()` / 啟動真執行檔；`build.ps1` 一律加 `-OutPath` 至暫存目錄。 |
| **Windows GDI `GraphicsUnit.Point` 縮放或非 BMP Emoji 缺字** | 4K/200% 文字裁切或豆腐方塊 | `LockOverlayForm` 與 `SedentaryBreakOverlayForm` 全改 `GraphicsUnit.Pixel`；T2/T6 以靜態掃描確認 `src/` 無非 BMP 字元與 `U+FE0F`，並檢查 7 組 DPI 離屏圖。 |
| **夜間鎖屏期間遭到遠端覆蓋或異常 `LockAlign` 惡意鎖死 100 小時** | 破防熬夜或手機變磚 | 嚴格實作：① `SyncConflictResolver` 鎖定中拒絕減損並暫存至解鎖後；② `LockAlign` 硬上限 `now + 8h`（480 分鐘）；③ 嚴格交集原則；④ `TestLock` 絕不廣播 `LockAlign`。 |
| **Android 背景受限或感測器權限被拒造成耗電／閃退** | 體驗崩潰或電量飆升 | 關屏立刻停協程與感測器；計步用硬體 batching（5s）；定位預設關閉且僅用 `NETWORK_PROVIDER`（禁 GPS）；所有權限／感測器 API 均包安全防護並平滑降級。 |

### 安全與合規紅線自檢
- [x] 夜間睡眠鎖維持零後門、安全測試上限 60 秒、放行來電與鬧鐘。
- [x] 白天久坐護眼維持「人休息、機器不停工」（不殺背景、不靜音、長按 3 秒緊急解鎖）。
- [x] Windows 懸浮條嚴格置於底部正中央（禁右上角）；眼休前 15s / 久坐前 30s 先冒右下角通知不搶焦點。
- [x] Windows 維持 C# 5.0 零第三方 DLL；Android 零 GMS／零追蹤／零廣告／零資料上傳。
- [x] `v2.3.0` / `android-v1.2.0` 既有設定、權限與一鍵更新功能 100% 無損保留。
