# 🌙 SleepEnforcer — Windows 強制睡眠守護程式

> **停止報復性熬夜！** 一款僅 **48 KB**、零外部相依、免費開源的 Windows 10/11 強制睡眠守護工具。時間一到自動全螢幕黑屏、鎖定滑鼠鍵盤與無線手把，時間結束後自動完整歸還系統控制權。
>
> **English Summary:** A lightweight (~48 KB), zero-dependency, open-source Windows 10/11 bedtime enforcer with a native WinForms GUI. At your scheduled bedtime, it covers all monitors (including virtual desktops), pins the cursor, blocks keyboard shortcuts (while preserving `Ctrl+Alt+Del`), stops gamepad-to-desktop mappers like Steam, and cleanly restores full control when the lock window ends.

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![Platform: Windows 10/11](https://img.shields.io/badge/Platform-Windows%2010%2F11-0078D6.svg)](#快速下載與使用)
[![Size: ~48 KB](https://img.shields.io/badge/Single%20EXE-~48%20KB-22C55E.svg)](https://github.com/LegendaryBarney/SleepEnforcer/releases/latest)

---

## 快速下載與使用（Quick Start）

無需安裝 Python、無需額外執行環境，Windows 10/11 開箱即用：

1. 前往 [**Releases 頁面**](https://github.com/LegendaryBarney/SleepEnforcer/releases/latest) 下載單一執行檔 `SleepEnforcer.exe`。
2. 雙擊 `SleepEnforcer.exe` 開啟圖形化設定視窗。
3. 設定你的就寢時間與持續分鐘數（預設每日 `01:30 – 02:30`），點擊 **「儲存設定」**。
4. 點擊下方 **「▶ 立即測試霸屏」**（建議先選 15 秒），免等半夜即可安全驗證多螢幕黑屏與控制權復原！
5. 關閉視窗後會自動縮小至右下角系統匣背景守護；日後隨時雙擊系統匣圖示（或再次雙擊 `.exe`）即可重開設定視窗。

---

## 核心特色（Key Features）

- **極致輕量單一執行檔（~48 KB / Zero Dependencies）**：以 C# / .NET Framework 4.x（Windows 10/11 原生內建）編譯為 `/target:winexe`，雙擊無黑色終端機視窗，啟動極快且免安裝任何套件。
- **直覺圖形化設定介面（Native WinForms GUI）**：
  - 自由調整 **開始鎖定時間**、**持續時間**（含 `30 / 60 / 90 / 120 分` 快速按鈕，支援跨午夜）與 **啟用星期**（每天 / 僅平日）。
  - **睡前存檔預警通知**：鎖定前 `5 / 10 / 15 分鐘` 與最後 `1 分鐘` 彈出 Windows 通知，提醒存檔準備休息。
  - **自訂霸屏提醒標語**：寫一句最能叫醒自己的話（預設「該去睡覺了」）。
  - 設定自動儲存於 `%AppData%\SleepEnforcer\settings.json`，跨重開機完整保留。
- **安全一鍵霸屏測試模式（Safe Instant Test Mode）**：內建 `10 / 15 / 30 秒` 真實霸屏測試（測試模式不會關閉 Steam），倒數結束自動歸還控制權並回報完成。
- **跨重開機持續防護（Reboot Persistence）**：支援開機自動啟動（`HKCU\...\Run` 搭配 `--autostart` 靜默常駐）；若於鎖定時段內強制重開機，登入後立即重新進入鎖定直到時間結束。
- **多螢幕視覺霸屏與防虛擬桌面繞過**：
  - 啟用 Per-Monitor V2 DPI Awareness，完整讀取 Windows 虛擬桌面總尺寸與負座標偏移量（支援主副螢幕左右/上下延伸）。
  - 注入 `WS_EX_TOOLWINDOW` + `WS_EX_TOPMOST`，強制覆蓋所有 Windows 10/11 虛擬桌面，防止透過 `Win + Tab` 繞過。
  - 主螢幕正中央高對比顯示提醒標語與即時倒數計時，避免誤判為硬體黑屏故障。
- **系統層級輸入鎖定與無縫復原**：
  - **滑鼠**：隱藏游標並以 100Hz（每 10ms，搭配 `timeBeginPeriod(1)`）呼叫 `SetCursorPos` + `ClipCursor` 釘選於主螢幕正中央。
  - **鍵盤**：使用低階鍵盤鉤子（`WH_KEYBOARD_LL`）直接吞掉一般鍵與系統組合鍵（`Win`、`Alt+Tab`、`Alt+F4`、`Esc`、`Ctrl+W` 等）；**絕不偽造按住修飾鍵**；僅放行 `Ctrl + Alt + Del` 基礎按鍵確保作業系統不致死鎖，並妥善處理鎖定前已按下按鍵的 `KEYUP` 避免卡鍵。
  - **無線遊戲手把**：鎖定期間自動結束常見的手把桌面映射程序（`steam.exe`、`DS4Windows`、`JoyToKey`、`reWASD` 等，可於設定開關）。
  - **無鎖定中解鎖後門**：系統匣不提供退出按鈕，時間抵達自動卸載鉤子、釋放游標限制與黑屏視窗，所有輸入裝置無需重啟即完全恢復正常。

---

## 從原始碼自行編譯與測試（Build from Source）

直接使用 Windows 內建的 .NET Framework 編譯器（`csc.exe`），無需安裝 Visual Studio 或任何第三方 SDK：

```powershell
# 執行 20 項核心邏輯自動化單元測試
.\test.ps1

# 建置單一獨立執行檔 -> dist\SleepEnforcer.exe
.\build.ps1
```

---

## 專案結構

```text
SleepEnforcer/
├── src/
│   ├── Program.cs                  # 入口點、DPI 設定、單一實例 Mutex、跨實例視窗喚醒
│   ├── AppSettings.cs              # 設定模型與 %AppData%\SleepEnforcer\settings.json 持久化
│   ├── SchedulePolicy.cs           # 鎖定排程、跨午夜、星期篩選與倒數計算純邏輯
│   ├── KeyboardFilterPolicy.cs     # 低階鍵盤攔截與 Ctrl+Alt+Del 放行純邏輯
│   ├── DisplayLayoutHelper.cs      # 多螢幕虛擬桌面負座標與主螢幕中心換算
│   ├── NativeMethods.cs            # Win32 API P/Invoke 宣告
│   ├── AutoStartManager.cs         # HKCU Run 開機自啟動管理
│   ├── ProcessBlocker.cs           # 結束手把桌面模擬程序（steam.exe 等）
│   ├── KeyboardHook.cs             # WH_KEYBOARD_LL 安裝與安全卸載
│   ├── MouseLocker.cs              # 100Hz 游標釘選與 ClipCursor 管理
│   ├── LockOverlayForm.cs          # 多螢幕虛擬桌面全黑置頂視窗與倒數 UI
│   ├── LockSessionController.cs    # 鎖定與測試模式生命週期協調器
│   ├── SettingsForm.cs             # WinForms 圖形化設定與一鍵測試介面
│   ├── TrayIconFactory.cs          # 動態繪製系統匣狀態圖示
│   └── SleepEnforcerAppContext.cs  # 系統匣常駐、睡前通知與排程輪詢主控
├── tests/
│   └── SleepEnforcerTests.cs       # 核心邏輯自動化單元測試（20 項）
├── dist/
│   └── SleepEnforcer.exe           # 編譯完成的單一獨立執行檔
├── build.ps1                       # 一鍵編譯腳本
├── test.ps1                        # 一鍵測試腳本
└── LICENSE                         # MIT License
```

---

## 授權條款（License）

本專案採用 [MIT License](LICENSE) 開源授權，歡迎自由使用、分享與改良。祝大家早睡早起、身體健康！
