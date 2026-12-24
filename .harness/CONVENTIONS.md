# 本專案專屬規範（AntiGravity Harness 團隊開工必讀）

> 通用守則在 `.harness/core/MANAGER.md` 與 `.harness/core/SALES.md`（不要改）。這裡只寫**這個專案特有**的規則：
> 技術棧、架構鐵則、測試怎麼跑、領域規則、部署注意事項、額外的紅線。

## 技術棧

- **Windows 電腦版（既有核心，本階段嚴禁破壞）**：
  - C# / .NET Framework 4.x（原生 `csc.exe` 編譯 `/target:winexe`，零第三方依賴），程式碼在 `src/`，測試在 `tests/`，產出 `dist/SleepEnforcer.exe`。
- **Android 手機版（`android/` 獨立子目錄，R-20261217-android-mvp 起）**：
  - Kotlin 2.x + Gradle Kotlin DSL + Jetpack Compose Material 3。
  - **支援版本**：`minSdk = 36`（僅支援 Android 16 / API 36 與 Android 17 / API 37，不背負舊版相容包袱）。
  - **最小單向連網與選配權限（R-20261221-auto-update / R-20261221-sync-and-polish 核准更新）**：
    - 更新檢查與下載僅限對接公開 GitHub Releases 白名單網域（`api.github.com`、`github.com`、`objects.githubusercontent.com`、`release-assets.githubusercontent.com`）執行 HTTPS 單向查詢與 SHA-256 校驗（`INTERNET`、`ACCESS_NETWORK_STATE`、`REQUEST_INSTALL_PACKAGES` 與私有 `FileProvider`）。
    - 區網同步（`R-20261221-sync-and-polish`）僅限 RFC 1918 私人網段加密直連（`ECDH P-256` + `AES-256-CBC/HMAC-SHA256`）；新增 3 項**選配**權限：`CAMERA`（僅供 QR 掃碼，拒權可手動輸入 6 位配對碼）、`ACTIVITY_RECOGNITION`（硬體低耗電計步）、`ACCESS_COARSE_LOCATION`（**預設關閉**，開啟才申請、僅本機計算 ≥50m 位移後即丟棄座標）。共精確 **14 項 `android.permission.*`**，嚴禁 `ACCESS_FINE_LOCATION`、`ACCESS_BACKGROUND_LOCATION`、`RECORD_AUDIO`、`CHANGE_WIFI_MULTICAST_STATE`、`ACCESS_WIFI_STATE`、`WRITE_EXTERNAL_STORAGE`、`READ_EXTERNAL_STORAGE`、`READ_PHONE_STATE`、`QUERY_ALL_PACKAGES`、`ACCESS_NOTIFICATION_POLICY`。
    - **仍嚴禁任何 GMS/ML Kit、遙測、追蹤、分析、廣告或使用者資料上傳**；離線與未授權狀態下所有核心守護功能必須 100% 正常運作。
  - **介面語言**：繁體中文（與 Windows 版一致）。

## 怎麼跑測試（驗收閘門）

- **Windows 電腦版回歸驗證（每次變更都必須 100% 通過）**：
  ```powershell
  powershell -ExecutionPolicy Bypass -File .\test.ps1
  powershell -ExecutionPolicy Bypass -File .\build.ps1 -OutPath "$env:TEMP\SleepEnforcer-check\SleepEnforcer.exe"
  ```
  （若無現役 `dist\SleepEnforcer.exe` 運行時才可省略 `-OutPath`；保護現役常駐程序絕不強制 kill。）
- **Android 版單元測試、Lint 與 APK 建置**（在 `android/` 目錄，設定本機 `JAVA_HOME` 與 `ANDROID_HOME`）：
  ```powershell
  .\gradlew.bat testDebugUnitTest lintDebug assembleDebug
  ```
- **跨平台同步真實跨進程 Socket 對打閘門（R-20261224-sync-fix-and-ux-v2 起強制執行）**：
  - 凡涉及跨平台同步協定、連線保活、狀態合併、或同步後 UI 刷新的變更，**嚴禁僅以單邊 Mock/Fake 宣告通過**；獨立 QA 必須於本機同時啟動**真實 Windows C# `SyncCoordinator` + `LanSyncTransport` 進程**與**真實 Android JVM Kotlin `SyncCoordinator` + `LanSyncTransport` 進程**，透過真實本機 TCP/UDP Socket 驗證：① 真實 QR 配對並穩定維持 `Connected` 超過 3 秒不閃跳 `Offline`；② Windows→Android 與 Android→Windows 雙向設定落地（含隱藏態 Windows `SettingsForm` 控制項刷新）；③ 取消勾選類別絕不覆蓋；④ 夜間鎖防反悔與結束時間對齊；⑤ 斷網／超時絕不假報已同步或更新 `LastSyncUtc`。

## 架構與寫法鐵則

- **平台嚴格隔離**：Android 專案所有檔案只放在 `android/` 目錄內，Windows 端只放在 `src/`、`tests/`、`build.ps1`、`test.ps1`；僅在已批准之跨平台需求單明確涵蓋時才可同時修改兩端。
- **純領域層解耦**：排程計算（`SchedulePolicy`）、設定正規化（`SleepSettings`）、預警追蹤與鎖定狀態機、安全白名單判斷必須為純 Kotlin（無 Android Framework 依賴），確保高覆蓋率 JVM 單元測試與 Windows 版規則完全對齊。
- **Android 16/17 強制合規**：
  - 所有 Activity 呼叫 `enableEdgeToEdge()` 並正確處理 `WindowInsets`；鎖屏介面使用沉浸式系統列隱藏。
  - 鎖屏介面必須使用 `OnBackInvokedDispatcher` + `OnBackPressedDispatcher` 雙重攔截返回手勢（不可依賴已廢棄的 `onBackPressed()`）。
  - 不鎖死 `android:screenOrientation="portrait"`，支援大螢幕與摺疊機自適應。
  - `specialUse` 前景服務必須宣告 `FOREGROUND_SERVICE_SPECIAL_USE` 與 `PROPERTY_SPECIAL_USE_FGS_SUBTYPE`，並妥善處理 API 36+ 背景／`BOOT_COMPLETED` 啟動限制（絕不讓 `ForegroundServiceStartNotAllowedException` 導致閃退）。
- **核心領域規則對齊**：
  - 預設開始時間 `01:30`、持續 `60` 分鐘（範圍 `5..480`）、預警 `0 / 5（預設）/ 10 / 15` 分鐘＋最後 1 分鐘提醒、標語上限 `40` 字（空白自動轉「該去睡覺了」）、星期依鎖定開始時間所屬星期判定、跨午夜、安全測試 `10 / 15 / 30` 秒（上限 `60` 秒）。
  - **安全底線白名單**：鎖定期間必須放行來電、緊急撥號與系統鬧鐘；結束後若仍在鎖定時段內自動恢復鎖屏。
  - **無解鎖後門**：鎖屏介面不提供退出／跳過／提前解鎖按鈕；時間結束於 1 秒內完整歸還手機控制權。

## 額外紅線

- 嚴禁未經批准跨平台改動或破壞既有 Windows 電腦版核心（夜間強制睡眠鎖零後門、日間久坐護眼機器不停工）。
- **Windows 零打擾背景測試鐵則**：任何自動化測試、佈局量測、截圖或獨立 QA **嚴禁呼叫會彈出前景視窗的 `.Show()` / `ShowDialog()` / `MessageBox.Show()` / `Application.Run()`，亦嚴禁啟動任何會觸發全域單例 Mutex 喚醒現役 `SleepEnforcer.exe` 的程序**；所有 UI 驗證一律採純離屏 `Bitmap` 與未顯示控制項（`form.Visible == false`），網路／同步測試一律採 DI Transport 或 Loopback 隔離實測。
- **UI 變更視覺看圖審查硬閘門（#47 / v2.5.1 起強制執行）**：凡修改任何 UI 排版、字型、DPI 縮放、折疊區或條件顯隱面板，**工程師與獨立 QA 都必須**：
  1. 針對**全部受影響分頁 × 全部關鍵狀態**（含初始 `Visible = false` 後切換顯示之子面板與全折疊展開態，如裝置同步「未配對／配對中 QR／已配對＋進階區展開」、更新展開／下載中）產出多組 DPI（含本機真實系統 DPI 與 `100% / 125% / 150% / 200%`）離屏 PNG 截圖；
  2. 以自動化遞迴幾何檢查硬斷言：每個可見子控制項完整位於父容器 `ClientRectangle` 內、同層可見控制項零矩形交集重疊、關鍵按鈕全部 `Visible == true` 且互不重疊；
  3. **親自使用 `read_file` 逐張肉眼看圖審查**，確認零截斷、零重疊、零字元糊疊、零缺字才可判定 `PASS`；並將最終驗收通過之關鍵 PNG 保留路徑供業務複核。
- **嚴禁在 Android 或 Windows 導入任何追蹤／分析／廣告／GMS/ML Kit／遠端資料上傳 SDK**；Android 僅允許上述精確 14 項權限（既有 8 項 ＋ 更新最小 3 項 ＋ 選配感測器／相機 3 項），禁止任何其他非必要權限。
- 嚴禁任何更新流程跳過 HTTPS 白名單或強制 SHA-256 校驗，或於鎖屏／久坐霸屏進行中彈出更新通知／重啟程式。
- 嚴禁將本機絕對路徑（如 `android/local.properties`）或金鑰提交進 Git。
