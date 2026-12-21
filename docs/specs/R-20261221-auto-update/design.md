# R-20261221-auto-update：跨平台自動檢查更新與一鍵升級 — 技術設計書

> 狀態：**設計完成（2026-12-21）**　　關聯需求：[requirements.md](file:///d:/barney/SleepEnforcer/docs/specs/R-20261221-auto-update/requirements.md)（#25）　　架構師：SleepEnforcer｜架構 1 號  
> 目標發布：Windows `v2.3.0`（Latest，`AssemblyVersion = 2.3.0.0`）＋ Android `android-v1.2.0`（`--latest=false`，`versionCode = 4`, `versionName = "1.2.0"`）

---

## 0. 關鍵架構拍板（解決 requirements.md §7 開放問題）

| 開放問題 | 拍板決策 | 關鍵理由 |
|---|---|---|
| **Windows 原地替換機制** | 採用 **已校驗暫存新版 `.exe` 自身 `--apply-update` 參數交接**（嚴禁 `.bat` / `.ps1` / `cmd.exe`） | GUI 子系統（`/target:winexe`）天然**零黑窗閃爍**、100% 正確處理 Unicode／空白路徑、大幅降低防毒軟體對隱藏腳本寫入執行檔之誤報，並可於交接前二次驗證 SHA-256 杜絕 TOCTOU 置換。 |
| **Windows `SettingsForm` 更新區塊擺放** | **Header 下方動態更新提示條（平時隱藏、`UpdateAvailable` 時展開）＋ 雙分頁下方固定共用「版本與更新」橫卡（`h=80`）＋ 底部固定 Footer 列（`h=48`，不隨捲動消失）** | 零改動既有夜間／工作 6 張卡片內部座標（零回歸）；平時精簡、有新版時一開啟設定視窗立即看見更新摘要與三顆動作鈕；使用 `_scrollHost`（`AutoScroll`）＋ 底部固定 `_footerBar` 徹底避免 WinForms `AutoScroll` 位移 Bug，並於 `1366×768` 與 100%～200% DPI 皆零裁切、零白邊、零非 BMP Emoji。 |
| **Android 網路與 JSON 技術選型** | **零新增第三方依賴**：使用 JDK `java.net.HttpURLConnection` ＋ `:core-domain` 內建純 Kotlin `GitHubReleaseJsonParser` ＋ 既有 `WorkManager 2.10.1` / `DataStore 1.1.7` / `FileProvider` | 避免引入 OkHttp / Retrofit / kotlinx-serialization 造成 APK 膨脹與離線建置風險；純 Kotlin JSON 解析器可直接於 JVM `testDebugUnitTest` 實測，不受 Android SDK `org.json` stub 限制。 |
| **Windows JSON 解析與 TLS 1.2** | 零新增組件參考：沿用既有 `System.Runtime.Serialization.Json.DataContractJsonSerializer` ＋ `ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072`（與 `12288` 容錯） | 本機已確認 `csc.exe` 為 `14.8.10001.0`、`Tls12 = 3072`、`Tls13 = 12288`，且 `build.ps1` 已參考 `System.Runtime.Serialization.dll`；使用數值常數可跨 .NET 4.x targeting 相容並以 `/warn:4 /warnaserror+` 零警告編譯。 |

---

## 1. 雙平台架構與模組邊界

### 1.1 嚴格隔離原則
- **Windows 端**：所有程式碼僅置於 `src/`，測試僅置於 `tests/`，建置與測試腳本為 `build.ps1` 與 `test.ps1`。嚴守 **C# 5.0 語法**（禁止 `$""` 字串插值、`?.`、`nameof`、`=>` 屬性／方法運算式、inline `out var`）、**零第三方依賴**、`/warn:4 /warnaserror+`、`/target:winexe`、`/platform:anycpu`。
- **Android 端**：所有程式碼僅置於 `android/`（純領域層 `android/core-domain/`、應用層 `android/app/`）。嚴守 **Kotlin 2.x + Gradle Kotlin DSL + Compose Material 3 + `minSdk = 36` / `targetSdk = 36` / `compileSdk = 36` + WorkManager**。
- **既有核心零破壞**：夜間強制睡眠鎖（零後門、殺手把映射、自動靜音）與 Windows 白天久坐護眼（機器不停工、底部正中央不搶焦點懸浮條）之所有行為 100% 保留。

### 1.2 整體架構圖

```mermaid
flowchart LR
    subgraph GH["GitHub Public Releases (HTTPS Whitelist)"]
        API["api.github.com/repos/LegendaryBarney/SleepEnforcer/releases?per_page=20"]
        ASSET["github.com / objects.githubusercontent.com / release-assets.githubusercontent.com"]
    end

    subgraph WIN["Windows (.NET Framework 4.x, C# 5.0)"]
        W_MODEL["UpdateModels.cs + UpdatePolicy.cs (Pure Domain)"]
        W_HTTP["UpdateHttpClient.cs (HttpWebRequest + TLS 1.2 + Manual Redirect)"]
        W_COORD["UpdateCoordinator.cs (StateMachine + 30s/12h + Single-Flight)"]
        W_APPLY["UpdateApplier.cs (--apply-update + SHA-256 + .bak Rollback)"]
        W_UI["SleepEnforcerAppContext.cs + SettingsForm.cs + Program.cs"]
        W_COORD --> W_MODEL
        W_COORD --> W_HTTP
        W_COORD --> W_APPLY
        W_UI --> W_COORD
    end

    subgraph AND["Android (Kotlin 2.x, API 36+, Compose M3)"]
        A_DOM["core-domain: UpdateModels.kt + UpdatePolicy.kt + GitHubReleaseJsonParser.kt"]
        A_HTTP["UpdateHttpClient.kt (HttpURLConnection + Manual Redirect)"]
        A_WORK["UpdateCheckWorker.kt (WorkManager 12h + 30s Delay)"]
        A_COORD["UpdateCoordinator.kt (StateFlow + Mutex + Lock Yield)"]
        A_INST["ApkInstaller.kt (FileProvider + UnknownAppSources Guide)"]
        A_UI["MainViewModel.kt + UpdateCard.kt + NotificationHelper.kt"]
        A_COORD --> A_DOM
        A_COORD --> A_HTTP
        A_COORD --> A_INST
        A_WORK --> A_COORD
        A_UI --> A_COORD
    end

    W_HTTP -- "HTTPS GET (No AutoRedirect)" --> API
    W_HTTP -- "HTTPS GET (SHA-256)" --> ASSET
    A_HTTP -- "HTTPS GET (No AutoRedirect)" --> API
    A_HTTP -- "HTTPS GET (SHA-256)" --> ASSET
```

### 1.3 Windows 模組清單（新增／修改）

| 檔案 | 類型 | 職責 | 是否納入 `test.ps1` |
|---|---|---|---|
| `src/UpdateModels.cs` | 新增 | `SemanticVersion`、`UpdateChannel`、`UpdateState`、`UpdateErrorKind`、`GitHubReleaseDto`、`GitHubAssetDto`、`UpdateCandidate`、`UpdateStatusSnapshot`、`UpdateApplyOptions`、`UpdateApplyResult`、`UpdateException` | 是 |
| `src/UpdatePolicy.cs` | 新增 | 四網域白名單與 Redirect 驗證、通道與穩定版篩選、資產匹配、SHA-256 三層解析與核對、提醒冷卻／略過判斷、排程到期判斷、錯誤友善文案、摘要清理（去除 Markdown 與非 BMP Emoji） | 是 |
| `src/UpdateApplier.cs` | 新增 | `--apply-update` 命令列參數組裝／解析、SHA-256 檔案計算與比對、等待舊 PID、同磁碟區 `.new`/`.bak` 原子替換與重試回滾、重啟原路徑、殘留 `.bak`/`.new`/暫存檔清理 | 是 |
| `src/UpdateHttpClient.cs` | 新增 | TLS 1.2/1.3 啟用、`HttpWebRequest` 手動逐跳 Redirect（最多 5 跳）、大小上限、逾時 15s/30s、進度節流回報、取消（`Abort()`）與錯誤分類 | 否（可透過介面 Fake 測試） |
| `src/UpdateCoordinator.cs` | 新增 | 單一執行保護、啟動延遲 30s 與每 12h 背景排程、狀態機驅動、鎖屏／霸屏讓位與解鎖後補提醒、下載至 `%LocalAppData%\SleepEnforcer\updates\` | 否（透過政策與假實作測） |
| `src/AppSettings.cs` | 修改 | 新增 5 個 `[DataMember]` 更新偏好欄位與預設值（`v2.2.0` 舊檔無損升級） | 是（既有） |
| `src/Program.cs` | 修改 | 在 `SingleInstanceMutex` 之前分流 `--apply-update`；支援 `--updated-from <ver>`；啟動時排入殘留清理 | 否 |
| `src/SleepEnforcerAppContext.cs` | 修改 | 整合 `UpdateCoordinator`、系統匣右鍵「檢查更新...」項目、安全待機氣球通知、更新前平順退出交接（零殘留鉤子／靜音） | 否 |
| `src/SettingsForm.cs` | 修改 | Header 右側版本號、動態更新提示條、共用更新橫卡、`_scrollHost`＋固定 `_footerBar`（零白邊、零非 BMP Emoji、高 DPI 自適應） | 否 |
| `src/AssemblyInfo.cs` | 修改 | `AssemblyVersion("2.3.0.0")`、`AssemblyFileVersion("2.3.0.0")` | 否 |
| `tests/UpdateTests.cs` | 新增 | 雙軌純領域測試 ＋ 隔離暫存目錄 `--apply-update` 正常覆蓋與 `.bak` 失敗回滾實測 | 是（`test.ps1` 加入） |

### 1.4 Android 模組清單（新增／修改）

| 檔案 | 類型 | 職責 |
|---|---|---|
| `android/core-domain/src/main/kotlin/com/sleepenforcer/domain/update/UpdateModels.kt` | 新增 | 純 Kotlin 模型：`SemanticVersion`、`UpdateChannel`、`UpdateState`、`UpdateErrorKind`、`ReleaseAssetInfo`、`ReleaseInfo`、`UpdateCandidate`、`UpdateSettings`、`UpdateCheckResult` |
| `android/core-domain/src/main/kotlin/com/sleepenforcer/domain/update/UpdatePolicy.kt` | 新增 | 與 Windows 100% 規則對齊之純 Kotlin 引擎（白名單、Redirect、通道篩選、三層 SHA-256、冷卻／略過、錯誤文案、摘要清理） |
| `android/core-domain/src/main/kotlin/com/sleepenforcer/domain/update/GitHubReleaseJsonParser.kt` | 新增 | 零外部依賴純 Kotlin JSON Parser（支援 UTF-16 `\uXXXX`、字串跳脫、巢狀陣列／物件、大小與深度上限防 DoS），直接解析 GitHub Releases API JSON |
| `android/app/src/main/res/xml/file_paths.xml` | 新增 | 僅暴露 `<cache-path name="updates" path="updates/" />` |
| `android/app/src/main/AndroidManifest.xml` | 修改 | 宣告最小 3 權限（`INTERNET`, `ACCESS_NETWORK_STATE`, `REQUEST_INSTALL_PACKAGES`）與私有 `FileProvider`（`exported="false"`、`grantUriPermissions="true"`） |
| `android/app/build.gradle.kts` | 修改 | `versionCode = 4`、`versionName = "1.2.0"` |
| `android/app/src/main/res/values/strings.xml` | 修改 | 新增更新通知 Channel 名稱／說明；微調無障礙說明維持誠實透明（無障礙服務本身 100% 本機不讀螢幕內容） |
| `android/app/src/main/kotlin/com/sleepenforcer/android/data/SettingsRepository.kt` | 修改 | 獨立擴充 `updateSettingsFlow`、`getUpdateSettings()`、`saveUpdateSettings()` 等方法，保留既有 `SleepSettings` 與 `MuteRecoverySnapshot` 100% 不變 |
| `android/app/src/main/kotlin/com/sleepenforcer/android/update/UpdateHttpClient.kt` | 新增 | `HttpURLConnection`（禁用自動 Redirect、逐跳驗證、連線檢查、逾時 15s/30s、大小上限、協作取消、SHA-256 串流驗證） |
| `android/app/src/main/kotlin/com/sleepenforcer/android/update/ApkInstaller.kt` | 新增 | `canRequestPackageInstalls()`、跳轉授權頁 Intent、`FileProvider` 拉起系統安裝、`cacheDir/updates/` 暫存清理 |
| `android/app/src/main/kotlin/com/sleepenforcer/android/update/UpdateCoordinator.kt` | 新增 | 單一執行 `Mutex`、狀態機 `StateFlow<UpdateUiSnapshot>`、WorkManager 30s/12h 排程同步、鎖屏讓位與通知觸發 |
| `android/app/src/main/kotlin/com/sleepenforcer/android/update/UpdateCheckWorker.kt` | 新增 | `CoroutineWorker`（僅 `NetworkType.CONNECTED`、關閉自動檢查即結束、所有網路／解析異常皆回 `Result.success()` 不瘋狂重試耗電） |
| `android/app/src/main/kotlin/com/sleepenforcer/android/platform/NotificationHelper.kt` | 修改 | 新增 `CHANNEL_APP_UPDATE`（`IMPORTANCE_LOW` 靜音低打擾）與 `showUpdateAvailableNotification()` |
| `android/app/src/main/kotlin/com/sleepenforcer/android/schedule/BootRecoveryWorker.kt` | 修改 | `MY_PACKAGE_REPLACED` 後清理舊 APK 快取並同步 WorkManager 更新排程 |
| `android/app/src/main/kotlin/com/sleepenforcer/android/SleepEnforcerApp.kt` | 修改 | 初始化 `UpdateCoordinator`、注入 `isLockedProvider`、啟動時清理殘留 APK 並同步排程 |
| `android/app/src/main/kotlin/com/sleepenforcer/android/ui/components/UpdateCard.kt` | 新增 | 深色 Material 3「版本與更新」卡片（進度條、取消、授權引導對話框）與精簡新版提示膠囊 |
| `android/app/src/main/kotlin/com/sleepenforcer/android/ui/components/PermissionCenterCard.kt` | 修改 | 將 L110 文案誠實更新為「從系統設定頁返回後會自動刷新狀態・核心守護離線運作，僅在檢查更新時單向連線 GitHub」 |
| `android/app/src/main/kotlin/com/sleepenforcer/android/ui/MainViewModel.kt` | 修改 | 整合 `UpdateGateway`（供純 JVM 測試注入 Fake）、`UpdateUiSnapshot`、授權返回自動接續 |
| `android/app/src/main/kotlin/com/sleepenforcer/android/ui/MainActivity.kt` | 修改 | 接線 `UpdateCard`、新版提示膠囊、通知 Intent Extra 自動捲動至更新區、`ON_RESUME` 偵測未知來源授權完成並接續 |

---

## 2. 資料模型、設定欄位與舊檔無損升級規格

### 2.1 Windows `settings.json`（`v2.2.0` → `v2.3.0` 無損升級）

在 `src/AppSettings.cs` 新增 5 個 `[DataMember]` 欄位（全部設為字串或布林，**嚴禁用 `DateTime` 型別**以防 `DataContractJsonSerializer` 輸出 `/Date(...)/` 格式）：

| 欄位名稱 | C# 型別 | 預設值 | 正規化規則（`Sanitize()`） | 說明 |
|---|---|---|---|---|
| `AutoCheckUpdates` | `bool` | `true` | 無 | 自動檢查更新總開關 |
| `LastUpdateCheckUtc` | `string` | `""` | 非空時驗證 ISO 8601 UTC 可解析，否則清空為 `""` | 上次檢查完成時間（UTC `"O"` 格式） |
| `SkippedUpdateVersion` | `string` | `""` | 非空時僅接受合法 `major.minor.patch`，否則清空 | 使用者明確點擊「略過此版本」的版號 |
| `SnoozedUpdateVersion` | `string` | `""` | 與 `SnoozedUntilUtc` 成對驗證；若格式非法或過期則留白／忽略 | 使用者點擊「稍後提醒」的目標版號 |
| `SnoozedUntilUtc` | `string` | `""` | 非空時驗證 ISO 8601 UTC 可解析，否則清空 | 「稍後提醒」冷卻截止時間（點擊當下 `UtcNow + 24 小時`） |

> 說明：`SnoozedUpdateVersion` 與 `SnoozedUntilUtc` 分開儲存，確保「對 v2.3.1 點稍後提醒，不壓抑後來發出的 v2.4.0」。
> **舊檔相容保證**：`AppSettings` 已標記 `[OnDeserializing] ApplyDefaults()`；當載入 `v2.2.0` `settings.json`（缺少上述 5 鍵）時，所有既有排程、星期、舒眠音樂音量、標語、久坐護眼參數 100% 保留，新增欄位自動填入預設值（`AutoCheckUpdates = true`、其餘為 `""`）。

### 2.2 Android DataStore（`v1.1.0` → `v1.2.0` 無損升級）

**架構決策**：為避免變動 `SleepSettings` data class 簽名而連動破壞既有測試，更新偏好獨立以 `UpdateSettings`（純 Kotlin data class）存放於同一個 `sleep_enforcer_settings` DataStore：

| Preference Key | 型別 | 預設值 | 說明 |
|---|---|---|---|
| `update_auto_check_enabled` | `Boolean` | `true` | 自動檢查更新總開關 |
| `update_last_check_epoch_ms` | `Long` | `0L` | 上次檢查時間（UTC epoch ms，`< 0` 正規化為 `0L`） |
| `update_skipped_version` | `String` | `""` | 略過之版號（僅存 `major.minor.patch`） |
| `update_snoozed_version` | `String` | `""` | 稍後提醒之目標版號 |
| `update_snoozed_until_epoch_ms` | `Long` | `0L` | 稍後提醒截止時間（點擊當下 `nowEpochMs + 86_400_000L`） |

- **舊檔相容保證**：升級覆蓋安裝後，既有 10 個 `SleepSettings` 鍵與 5 個 `MuteRecoverySnapshot` 鍵 100% 維持原樣不變；讀取欠缺的 `update_*` 鍵自動採用預設值（`autoCheckUpdates = true`）。
- **寫入與 `IOException` 防禦**：沿用 `SettingsRepository` 既有 `.catch { if (it is IOException) emit(emptyPreferences()) else throw it }` 策略，離線／讀寫異常絕不閃退。

---

## 3. 統一版本檢查與安全引擎合約（雙平台 100% 對齊）

### 3.1 API 端點與請求標頭
- **Releases 清單端點**（固定常數，不開放任意自訂 URL）：
  `https://api.github.com/repos/LegendaryBarney/SleepEnforcer/releases?per_page=20`
- **HTTP Headers**：
  - API 請求：`Accept: application/vnd.github+json`、`User-Agent: SleepEnforcer/<version>`（Android：`SleepEnforcer-Android/<versionName>`）、`X-GitHub-Api-Version: 2022-11-28`（可選）
  - 資產／`SHA256SUMS.txt` 下載：`User-Agent: SleepEnforcer/<version>`（Android：`SleepEnforcer-Android/<versionName>`）
- **隱私紅線**：請求中**嚴禁**附加任何裝置識別碼、OS 使用者名稱、排程設定、Cookie、Token 或分析參數。

### 3.2 `SemVer` 與嚴格通道過濾規則
- `SemanticVersion(major: Int, minor: Int, patch: Int)`（均 `>= 0`，`major/minor/patch` 使用 `Int` 解析並防溢位）：
  - 比較順序：`major` → `minor` → `patch`。
  - 僅在 `remote > current`（**嚴格大於**）時判定有更新；同版或較舊一律回報 `UpToDate`。
- **Tag Regex**（區分大小寫、全字串精確匹配）：
  - Windows：`^v(\d+)\.(\d+)\.(\d+)$`（例如 `v2.3.0`；忽略 `v2.3.0-beta.1`、`android-v1.2.0`、`v2.3`）
  - Android：`^android-v(\d+)\.(\d+)\.(\d+)$`（例如 `android-v1.2.0`；忽略 `v2.3.0`、`android-v1.0.0-beta.1`）
- **穩定版過濾**：一律跳過 `draft == true` 或 `prerelease == true`。
- **資產匹配規則**：
  - Windows：精確匹配檔名 `SleepEnforcer.exe`（`OrdinalIgnoreCase`）。
  - Android：優先精確匹配 `SleepEnforcer-Android-v<major>.<minor>.<patch>.apk`（`OrdinalIgnoreCase`）；若無精確匹配，則統計檔名結尾為 `.apk` 之資產，**僅當數量恰為 `1`** 時採用；`0` 個或 `>= 2` 個歧義時跳過該 Release。
  - 若篩選出多個候選 Release，取 `SemanticVersion` **最高者**（不依賴 GitHub API 陣列順序）。
  - 驗證資產 `browser_download_url` 必須通過 §3.3 HTTPS 白名單檢核；若資產 `size <= 0` 或超過平台上限（Windows `50 MB`、Android `150 MB`），判定為不合法並略過或回報 `SizeMismatch`。
- **版本號寫入格式**：`SkippedUpdateVersion` 與 `SnoozedUpdateVersion` 一律存純 `major.minor.patch`（如 `"2.3.1"` / `"1.3.0"`），顯示文案加上前綴 `v`（`v2.3.1` / `android-v1.3.0`）。

### 3.3 HTTPS 四網域白名單與手動逐跳 Redirect 驗證
- **精確主機白名單**（轉小寫比對，**嚴禁**前綴／後綴／萬用字元比對）：
  1. `api.github.com`
  2. `github.com`
  3. `objects.githubusercontent.com`
  4. `release-assets.githubusercontent.com`
- **URI 安全驗證條件（每一跳都必須通過）**：
  1. `uri.Scheme == "https"`（大小寫不敏感；拒絕 `http://`、`file://`、`ftp://` 等）。
  2. `uri.UserInfo` 必須為空（拒絕 `https://api.github.com@evil.com/...`）。
  3. `uri.Port` 必須為預設值（`-1` 或 `443`）。
  4. `uri.Host` 精確存在於上述四網域白名單集合中。
- **手動逐跳 Redirect 協議**：
  - Windows：`request.AllowAutoRedirect = false`；Android：`conn.instanceFollowRedirects = false`。
  - 僅接受 `301`、`302`、`303`、`307`、`308` 狀態碼與非空 `Location` 標頭。
  - 以當前 `Uri` 作為 Base 解析相對或絕對 `Location` → 立即執行上述 URI 安全驗證；違規即中止並回傳 `UpdateErrorKind.RedirectBlocked`。
  - **最大跳轉次數：`5` 次**（超過即回傳 `RedirectBlocked`）。
  - 注意：`HttpWebRequest` / `HttpURLConnection` 重定向時不得轉發非必要敏感標頭，且必須釋放前一個回應連線／串流避免 socket 洩漏。

### 3.4 SHA-256 三層來源與強制校驗規則
針對目標資產 `asset`（例如 `SleepEnforcer.exe` 或 `SleepEnforcer-Android-v1.3.0.apk`），按以下嚴格優先順序解析預期 64 位十六進位 SHA-256（統一轉小寫）：

1. **第一層：GitHub API Asset `digest` 欄位**
   - 若 `asset.digest` 非空且符合 `^sha256:([0-9a-fA-F]{64})$`（trim 後），直接採用該 64 位 hex。
2. **第二層：同 Release 附帶的 `SHA256SUMS.txt` 資產**
   - 若第一層缺失，於同 Release 的 `assets[]` 尋找 `SHA256SUMS.txt`（`OrdinalIgnoreCase`），驗證 URL 通過白名單後下載（上限 `64 KB`）。
   - 逐行解析，支援 GNU 常見格式：`^([0-9a-fA-F]{64})\s+\*?(.+)$`（去除行尾 `\r` 與檔名前導 `./`），精確匹配目標 `asset.name`（`OrdinalIgnoreCase`）。
3. **第三層：Release Notes（`body`）內標註之 SHA-256**
   - 若前兩層仍缺失，掃描 `release.body`：
     - 優先尋找「同一行或前後相鄰一行同時出現目標 `asset.name` 與標準 64 位 hex（`\b([0-9a-fA-F]{64})\b`）」；
     - 若無明確檔名關聯，僅在全文去重後**恰存在唯一一個** 64 位 hex 時才採用（**嚴禁**在同時列有 Windows 與 Android 雜湊卻未關聯檔名時盲猜！）。
4. **強制拒裝政策**：
   - 若三層皆無法取得合法 64 位 hex SHA-256 → 直接判定 **`UpdateErrorKind.MissingChecksum`**，**拒絕自動下載覆蓋／安裝**，UI 顯示明確訊息與「前往 Releases 網頁查看」連結。
   - 下載完成後：先驗 `actualSize == expectedSize`（若不一致 → 刪 `.part` → `SizeMismatch`），再以串流計算真實 `SHA-256`（Windows `SHA256.Create()`、Android `MessageDigest.getInstance("SHA-256")`）並以**固定時間比較**或完整字串比對（全小寫）；**不符立即刪除暫存檔並回報 `ChecksumMismatch`**。

### 3.5 回應大小與逾時上限
| 請求類型 | 連線逾時 | 讀取逾時 | 最大允許回應大小 |
|---|---|---|---|
| GitHub Releases API JSON | `15 秒` | `15 秒` | `2 MB`（`2,097,152` bytes） |
| `SHA256SUMS.txt` | `15 秒` | `15 秒` | `64 KB`（`65,536` bytes） |
| Windows `SleepEnforcer.exe` | `15 秒` | `30 秒` | `50 MB`（`52,428,800` bytes） |
| Android `.apk` | `15 秒` | `30 秒` | `150 MB`（`157,286,400` bytes） |

> 實際串流讀取時即使 `Content-Length` 缺失或偽造，仍累計 `totalRead`；一旦超過上限立即斷流、刪檔並回傳 `SizeMismatch`。

### 3.6 狀態機與單一執行保護

```mermaid
stateDiagram-v2
    [*] --> Idle
    Idle --> Checking: 啟動30s / 週期12h / 手動檢查
    UpToDate --> Checking: 週期 / 手動檢查
    UpdateAvailable --> Checking: 手動檢查
    Error --> Checking: 手動重試 / 週期
    ReadyToInstall --> Checking: 手動檢查

    Checking --> UpToDate: 無更新版 / 全部過濾
    Checking --> UpdateAvailable: 發現 remote > current 且通過 SHA-256 解析
    Checking --> Error: 離線 / 逾時 / 限流 / 5xx / JSON損壞 / 缺SHA-256 / Redirect遭拒

    UpdateAvailable --> Downloading: 使用者點「立即更新」(Android 需先確認安裝權限)
    ReadyToInstall --> Applying: Windows 點「重啟並套用」(非鎖屏)
    ReadyToInstall --> ReadyToInstall: Android 拉起系統安裝頁 / Windows 若正在鎖屏

    Downloading --> Verifying: 下載串流完成
    Downloading --> UpdateAvailable: 使用者取消 (刪 .part)
    Downloading --> Error: 斷網 / 逾時 / Redirect遭拒 / 磁碟不足

    Verifying --> ReadyToInstall: Size 與 SHA-256 皆通過
    Verifying --> Error: SizeMismatch / ChecksumMismatch (刪暫存檔)

    ReadyToInstall --> Applying: Windows 確認非鎖屏立即啟動 --apply-update
    Applying --> Error: Process.Start 失敗 / 覆蓋失敗已回滾
```

- **單一執行保護**：
  - Windows：`UpdateCoordinator` 透過 `lock (_sync)` ＋ `_isBusy`（`Checking` / `Downloading` / `Verifying` / `Applying` 任一狀態下忽略重複觸發）。
  - Android：`UpdateCoordinator` 透過 `kotlinx.coroutines.sync.Mutex` ＋ `tryLock()`（或狀態閘門）避免手動連點與 `UpdateCheckWorker` 併發寫入同一暫存檔。
- **排程與防打擾規則**：
  - 啟動後延遲 `30 秒` 檢查一次（`AutoCheckUpdates == true` 時），之後每 `12 小時` 檢查一次。
  - **時鐘回撥防呆**：若 `nowUtc < lastCheckUtc`，視為到期重新校準而不卡死數年。
  - **「稍後提醒」冷卻**：`snoozedUpdateVersion == remoteVersion && nowUtc < snoozedUntilUtc`（`24 小時`）→ 不彈主動通知／氣球，但設定頁仍顯示更新提示供隨時升級。
  - **「略過此版本」**：`skippedUpdateVersion == remoteVersion` → 背景不彈通知；但手動點擊「檢查更新」仍顯示該版本並可安裝。
  - **鎖屏／霸屏絕對零打擾**：偵測到鎖屏、安全測試或 Windows 久坐大休息霸屏期間：
    - 嚴禁彈出通知／氣球／對話框；
    - 嚴禁啟動 `--apply-update` 或拉起安裝 Intent；
    - 嚴禁退出或重啟程式；
    - 記錄 `pendingReminderForVersion`，待回到安全待機後再補一次溫和提醒。

### 3.7 錯誤分類與友善繁中訊息（雙平台完全對齊）

| `UpdateErrorKind` | 觸發條件 | 手動檢查／下載時顯示訊息 | 背景靜默檢查行為 |
|---|---|---|---|
| `Offline` | 無網路、DNS 解析失敗、連線拒絕 | 「目前無法連線至更新伺服器，請確認網路後再試」 | 靜默忽略 |
| `Timeout` | 連線或讀取逾時（> 15s / 30s） | 「連線更新伺服器逾時，請稍後再試」 | 靜默忽略 |
| `RateLimited` | HTTP `403`（含 `X-RateLimit-Remaining: 0`）或 `429` | 「更新查詢次數已達暫時上限，請稍後再試」 | 靜默忽略 |
| `ServerError` | HTTP `500`～`599` | 「更新伺服器目前暫時忙碌，請稍後再試」 | 靜默忽略 |
| `InvalidResponse` | JSON 損壞、非陣列、超過大小上限 | 「收到的版本資訊格式異常，請稍後再試」 | 靜默忽略 |
| `MissingChecksum` | 三層皆無有效 64 位 SHA-256 | 「此版本未提供完整的安全校驗碼，為確保安全已取消自動安裝，請改由網頁查看」 | 靜默忽略 |
| `ChecksumMismatch` | SHA-256 比對不符（已刪暫存） | 「下載檔案安全校驗失敗，已自動刪除暫存檔，請重新下載或改由網頁查看」 | N/A |
| `SizeMismatch` | 檔案大小與預期不符或超標（已刪暫存） | 「下載檔案大小異常或已損毀，已自動刪除，請稍後再試」 | N/A |
| `RedirectBlocked` | 非 HTTPS、非四網域、含帳密或超過 5 跳 | 「已攔截不安全的重新導向來源，更新已中止」 | 靜默忽略 |
| `DiskError` | 寫入失敗、磁碟空間不足 | 「無法儲存更新檔案，請確認剩餘儲存空間後再試」 | N/A |
| `PermissionDenied` | `UnauthorizedAccessException`（覆蓋目錄受保護） | 「沒有足夠權限覆蓋目前程式目錄，原程式已保留；請開啟下載資料夾手動替換或以管理員權限重試」 | N/A |
| `Cancelled` | 使用者主動點擊「取消」 | 「已取消更新下載」（不顯示紅色錯誤，恢復 `UpdateAvailable`） | N/A |
| `ApplyFailed` | `Process.Start` 失敗、等待逾時或覆蓋失敗已回滾 | 「套用更新失敗，已保留並恢復原本版本；請稍後再試或改由下載資料夾手動替換」 | N/A |

---

## 4. Windows `--apply-update` 原地覆蓋交接與 `.bak` 回滾協議

### 4.1 參數規格
```text
SleepEnforcer-v2.3.0.exe --apply-update ^
  --target "<原執行檔完整路徑>" ^
  --source "<暫存新版完整路徑>" ^
  --wait-pid <舊程序PID> ^
  --expected-sha256 "<64位小寫hex>" ^
  --expected-size <bytes> ^
  --updated-from "<舊版號, 如 2.2.0>"
```
- 啟動設定：`UseShellExecute = false`、`CreateNoWindow = true`、`WorkingDirectory = Path.GetDirectoryName(sourcePath)`。
- Unicode／空白路徑引號跳脫 helper（`QuoteArg`）於 `UpdateApplier.cs` 實作，正確處理結尾反斜線與雙引號。
- `--updated-from "<oldVer>"` 供重啟後的**原路徑新版**辨識剛完成更新，排程殘留清理並於待機時彈出溫和通知「SleepEnforcer 已更新至 v2.3.0（既有設定與開機自啟已完整保留）」。

### 4.2 交接時序圖（`SingleInstanceMutex` 零死鎖保證）

```mermaid
sequenceDiagram
    participant Old as 舊程序 (targetPath)
    participant Mutex as SingleInstanceMutex
    participant Updater as 新版暫存 (--apply-update)
    participant FS as targetPath / .new / .bak
    participant New as 新版 (targetPath)

    Old->>Old: 再次確認非鎖屏/非測試/非久坐霸屏
    Old->>Updater: Process.Start(--apply-update ...)
    Note over Old,Updater: Start 失敗則舊程序絕不退出並報錯
    Old->>Old: ExitForUpdate(): 停計時器、停旋律、ForceReleaseAll 釋放鉤子、非鎖屏恢復音量
    Old->>Mutex: ExitThread() -> finally ReleaseMutex() & Dispose()
    Old-->>Updater: 舊程序退出 (PID 終止)

    Note over Updater: 在 Main() 獲取 Mutex 之前直接分流，絕不互鎖
    Updater->>Updater: 驗證 --source 路徑在 %LocalAppData%\SleepEnforcer\updates\ 且為 .exe
    Updater->>Updater: 二次校驗 --source 大小與 SHA-256
    Updater->>Updater: 等待 --wait-pid 退出 (最多 15 秒, 每 100ms 檢查)
    Updater->>FS: 複製 source -> targetPath.new (同磁碟區保證 Move 原子性)
    Updater->>FS: 刪除舊 .bak (若有) → Move(targetPath, .bak) → Move(.new, targetPath)
    alt 覆蓋失敗 (IOException / UnauthorizedAccessException)
        Updater->>FS: 若 .bak 存在且 targetPath 不存在 → 立刻 Move(.bak, targetPath) 回滾
        Updater->>Old: 重新啟動原 targetPath 維持守護
        Updater->>Updater: 顯示友善錯誤 MessageBox 與下載資料夾路徑
    else 覆蓋成功
        Updater->>New: Process.Start(targetPath, "--updated-from <oldVer>")
        Updater-->>Updater: 退出
        New->>Mutex: 正常獲取 SingleInstanceMutex
        New->>FS: 背景延遲 2 秒後清理 .bak / .new / updates 目錄舊檔
        New->>New: 待機時顯示更新完成氣球通知，並維持 HKCU Run 開機自啟
    end
```

### 4.3 安全與防毒／可靠性設計要點
1. **來源路徑限制**：正式 CLI 執行 `--apply-update` 時，強制驗證 `--source` 的正規化完整路徑必須位於 `%LocalAppData%\SleepEnforcer\updates\` 之下（使用 `StartsWith(allowedRootWithSeparator, OrdinalIgnoreCase)` 防前綴繞過攻擊，如 `updates_evil\`）、副檔名為 `.exe`、且不可與 `--target` 相同。
2. **二次 SHA-256 防 TOCTOU**：在複製前重算 `--source` 的 SHA-256 與大小，不符立即中止並顯示錯誤，絕不觸碰 `--target`。
3. **重試與快速失敗**：對 `IOException`（如 Defender 掃描暫時鎖檔）最多重試 **10 次 × 300ms（約 3 秒）**；遇到 `UnauthorizedAccessException`（受保護目錄如 `Program Files`）立即中止回滾，不空等。
4. **絕不留殘骸與損壞執行檔**：每次覆蓋例外皆於 `catch` / `finally` 確認：若 `.bak` 存在且 `targetPath` 消失，必先還原 `targetPath`；刪除失敗的 `.new`。
5. **保護 `settings.json` 與開機自啟**：
   - 更新程序**完全不讀寫** `%AppData%\SleepEnforcer\settings.json` 與 `mute_state.json`。
   - 新版仍覆蓋於**原 `targetPath`**，因此 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\SleepEnforcer` 之 `"{targetPath}" --autostart` 100% 有效無需更動。
6. **隔離整合測試策略（絕不碰現役 `dist\SleepEnforcer.exe`）**：
   - `UpdateApplier.ExecuteApply(UpdateApplyOptions options)` 接受明確的 `AllowedSourceDirectory`、`TargetPath`、`SourcePath`、`RelaunchAfterApply` 與可注入的 `IFileReplacer`（或真實檔案系統操作於 `%TEMP%\SleepEnforcerUpdateTest_<guid>\`）。
   - `tests/UpdateTests.cs` 實測至少 4 種真實隔離案例：
     1. 正常覆蓋（含等待一個短暫測試子行程退出、驗證新版內容覆蓋、`.bak` 產生、再呼叫 `CleanupResidualFiles` 清除 `.bak` 與暫存）；
     2. 來源 SHA-256 竄改 → 拒絕覆蓋、原目標檔 bytes 完全不變；
     3. `--source` 越界（不在允許目錄或前綴欺騙 `updates_evil\`）→ 拒絕覆蓋；
     4. 模擬 `Move(staging, target)` 拋出 `IOException` / `UnauthorizedAccessException` → 自動將 `.bak` 還原回 `targetPath`，確認原目標檔 bytes 100% 完整且 `.new` 已清理。
7. **禁止強殺與零殘留**：`--apply-update` 等待 `--wait-pid` 時先檢查 `Process.GetProcessById(waitPid)`（捕捉 `ArgumentException` 視為已退出），若 15 秒仍未退出則中止不呼叫 `Kill()`，保留原程式運行。

---

## 5. Android 端權限、元件、排程與 API 36+ 合規設計

### 5.1 權限與 `FileProvider`（精確最小集合）
`android/app/src/main/AndroidManifest.xml` 移除 `INTERNET`、`ACCESS_NETWORK_STATE` 的 `tools:node="remove"`，改為精確宣告以下 **11 項權限**（原有 8 項 ＋ 更新最小 3 項）：
- 原有 8 項：`SYSTEM_ALERT_WINDOW`, `POST_NOTIFICATIONS`, `FOREGROUND_SERVICE`, `FOREGROUND_SERVICE_SPECIAL_USE`, `RECEIVE_BOOT_COMPLETED`, `SCHEDULE_EXACT_ALARM`, `REQUEST_IGNORE_BATTERY_OPTIMIZATIONS`, `WAKE_LOCK`。
- 新增 3 項（僅用於 GitHub Releases 單向更新檢查、連線判斷與拉起系統更新安裝）：
  - `android.permission.INTERNET`
  - `android.permission.ACCESS_NETWORK_STATE`
  - `android.permission.REQUEST_INSTALL_PACKAGES`
- **嚴格禁止**：`WRITE_EXTERNAL_STORAGE`、`READ_EXTERNAL_STORAGE`、`READ_PHONE_STATE`、`QUERY_ALL_PACKAGES`、`ACCESS_NOTIFICATION_POLICY`、以及任何第三方追蹤／分析／廣告／推播 SDK。
- **私有 `FileProvider`**：
  ```xml
  <provider
      android:name="androidx.core.content.FileProvider"
      android:authorities="${applicationId}.fileprovider"
      android:exported="false"
      android:grantUriPermissions="true">
      <meta-data
          android:name="android.support.FILE_PROVIDER_PATHS"
          android:resource="@xml/file_paths" />
  </provider>
  ```
  `res/xml/file_paths.xml`：
  ```xml
  <?xml version="1.0" encoding="utf-8"?>
  <paths>
      <cache-path name="updates" path="updates/" />
  </paths>
  ```
- **雲端備份規則**：`data_extraction_rules.xml` 維持排除 `root` `.`，不將設定或更新暫存上傳雲端。

### 5.2 WorkManager 排程與離線零閃退
- **定期任務**：`PeriodicWorkRequestBuilder<UpdateCheckWorker>(12, TimeUnit.HOURS)`，約束 `NetworkType.CONNECTED`，以 `enqueueUniquePeriodicWork("sleep_enforcer_periodic_update_check", ExistingPeriodicWorkPolicy.KEEP, request)` 註冊。
- **啟動延遲檢查**：`OneTimeWorkRequestBuilder<UpdateCheckWorker>()`，`setInitialDelay(30, TimeUnit.SECONDS)`，約束 `NetworkType.CONNECTED`，以 `enqueueUniqueWork("sleep_enforcer_startup_update_check", ExistingWorkPolicy.KEEP, request)` 註冊（僅在距上次檢查 `>= 12h` 或首次未檢查過時排入，避免頻繁反覆開關 App 轟炸 API）。
- **關閉開關即時取消**：當 `autoCheckUpdates` 設為 `false` 時，同時呼叫 `cancelUniqueWork` 取消上述兩項任務；`UpdateCheckWorker.doWork()` 入口也會再次讀取最新 DataStore 雙重確認。
- **不耗電不瘋狂重試**：`UpdateCheckWorker` 內部捕獲所有網路、逾時、403/429、JSON 與 IO 例外並一律回傳 `Result.success()`，等待下個 12h 週期或使用者手動檢查。
- **離線 100% 正常運作**：`UpdateCoordinator.scheduleBackgroundChecks()` 與 `UpdateHttpClient` 皆安全處理無網路與 `SecurityException`；核心 `SleepEngineCoordinator`、`AlarmManager`、`LockEnforcerService`、`SleepGuardAccessibilityService` 對更新模組**零依賴**，飛航模式下照常鎖屏、播舒眠旋律與靜音。

### 5.3 `canRequestPackageInstalls()` 授權引導與自動接續
1. 使用者點擊「立即更新」時先檢查 `apkInstaller.canRequestPackageInstalls()`：
   - 若為 `false`：設定 `pendingInstallAfterPermissionGrant = true`，顯示簡明 `InstallPermissionGuideDialog`（說明需開啟本 App 的「允許安裝未知應用程式」才能一鍵跳出系統更新頁），提供「前往授權」按鈕呼叫 `Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES`（`data = "package:$packageName"`，失敗降級 `ACTION_APPLICATION_DETAILS_SETTINGS`）。
   - 若為 `true`：直接啟動下載 → SHA-256 校驗 → 非鎖屏狀態下立即呼叫 `apkInstaller.launchApkInstall(context, verifiedApkFile)`。
2. 於 `MainActivity` `ON_RESUME` 時呼叫 `viewModel.onResumeRefreshUpdatePermission()`：
   - 若 `pendingInstallAfterPermissionGrant == true` 且現在 `canRequestPackageInstalls() == true` 且目前**非鎖屏**：
     - 清除旗標；
     - 若狀態為 `ReadyToInstall` 且暫存檔存在 → 直接拉起系統安裝頁；
     - 若狀態為 `UpdateAvailable` → 自動開始下載、驗證並於完成後拉起安裝頁。
   - 若使用者未授權即返回 → 保留「需要授權」提示但不強制重複彈窗。

### 5.4 `MY_PACKAGE_REPLACED` 相容性與暫存清理
- 維持 `applicationId = "com.sleepenforcer.android"`、`versionCode = 4`（嚴格大於 `v1.1.0` 的 `3`）、`versionName = "1.2.0"`，沿用相同簽章支援直接原地覆蓋。
- `BootRecoveryWorker` 在收到 `Intent.ACTION_MY_PACKAGE_REPLACED` 時：
  1. 既有流程：`coordinator.recoverAfterBootOrTimeChange(triggerAction)`（重建精準鬧鐘與鎖定恢復，無障礙權限與 DataStore 設定 100% 保留）。
  2. 新增收尾：`ApkInstaller.cleanupUpdatesDir(applicationContext)` 清除舊 `.apk` 與 `.part` ＋ `UpdateCoordinator.getInstance(applicationContext).syncBackgroundSchedule()`。
- `SleepEnforcerApp.onCreate()` 亦安全清理超過殘留的 `.part` 與舊版本 APK 快取（不誤刪當前正在等待使用者點擊安裝之同版已驗證檔，例如比較檔名版號 `<= BuildConfig.VERSION_NAME` 即刪！）。

### 5.5 低打擾通知設計（Android 16/17 合規）
- 新增 Channel：`CHANNEL_APP_UPDATE = "app_update"`，重要性 `NotificationManager.IMPORTANCE_LOW`（預設靜音、不震動、不顯示圓點徽章）。
- `NOTIF_ID_UPDATE_AVAILABLE = 2004`。
- 發送前必檢查：
  1. `!isLockedProvider()`（鎖屏中絕不發送）；
  2. `hasPostNotificationPermission()`（缺少 `POST_NOTIFICATIONS` 安全回傳 `false`，絕不閃退）；
  3. 以 `try/catch (SecurityException)` 包覆 `notify()`。
- 點擊通知開啟 `MainActivity` 並附帶 `EXTRA_OPEN_UPDATE_SECTION = true`（`PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE`），直達首頁更新區。
- 確保 `MainActivity` 與既有元件維持 `enableEdgeToEdge()`、`WindowInsets.safeDrawing`、`widthIn(max = 600.dp)` 與不鎖螢幕方向。

---

## 6. UI/UX 配置規格

### 6.1 Windows `SettingsForm` 配置與像素核算（`1366×768` 與 100%～200% DPI）

#### 結構重構（徹底避免 WinForms `AutoScroll` 偏移 Bug）
- **外層容器**：
  - `_scrollHost`（`Panel`, `Dock = DockStyle.Fill`, `AutoScroll = true`, `BackColor = BgColor`）
  - `_footerBar`（`Panel`, `Dock = DockStyle.Bottom`, `Height = 48`, `BackColor = BgColor`）：內含頂部 1px `TabBorderColor` 分隔線、`_lblSaveFeedback`、「儲存設定」與「縮小至系統匣」——**永遠固定在視窗底部，任何解析度／DPI 皆不需捲動即可儲存！**
- **內層 `_contentRoot`**（置於 `_scrollHost` 內，`Location = (0, 0)`, `Width = 560`）：
  - Header（`y=12..62`, `h=50`）：
    - 主標題 `SleepEnforcer 全天候健康守護`（左對齊 `x=18`）
    - 右側版本徽章 `_lblCurrentVersion`（`Text = "v2.3.0"`, `TextSecondary`, `x=482, w=60, ContentAlignment.MiddleRight`）
    - `_statusBanner`（`y=42, w=524, h=22`）
  - 分段雙分頁列（`y=68..106`, `h=38`）：`☾ 夜間睡眠守護` 與 `☀ 工作久坐護眼`（既有設計零改動，BMP 符號）。
  - **動態更新提示條 `_updateBannerPanel`**（僅於 `UpdateAvailable` 且有可更新版本時 `Visible = true`，**平時隱藏不佔空間**）：
    - 位置：`x=18, y=114, w=524, h=74`（深靛藍底 `Color.FromArgb(26, 44, 72)` ＋ `AccentBlue` 1px 邊框，零白邊）
    - 第 1 行（`y=8`）：標題 `★ 發現新版本 vX.Y.Z`（粗體 `AccentBlue` 亮色 `Color.FromArgb(147, 197, 253)`）＋ 右側 `更新說明` 連結鈕（點擊彈出完整 Release Notes `MessageBox`）
    - 第 2 行（`y=31`）：單行摘要 Label（`w=256, h=34`，最多截斷顯示重點並附 `ToolTip`）＋ 右側三顆按鈕（固定寬度不重疊，總寬 `240`）：
      - `立即更新`（`x=274, w=82, h=28`, `AccentBlue`）
      - `稍後提醒`（`x=362, w=76, h=28`, `InputBgColor`）
      - `略過此版`（`x=444, w=68, h=28`, `InputBgColor`）
    - 嚴禁使用非 BMP Emoji 或 `U+FE0F`（僅使用純 BMP 符號：`★` `U+2605`, `●` `U+25CF`, `✓` `U+2713`, `↻` `U+21BB`）。
  - 既有雙分頁容器 `_panelNightTab` / `_panelWorkTab`（`w=524, h=636`，內部 6 張卡片零改動）：
    - 平時 `Top = 114`；提示條展開時 `Top = 196`。
  - **共用「版本與更新」橫卡 `_cardAppUpdate`**（`w=524, h=82`, `CardColor`）：
    - 平時 `Top = 758`；提示條展開時 `Top = 840`。
    - 第 1 行（`y=10`）：標題 `版本與更新`（`x=14`）＋ `_lblAppVersionTag`（`v2.3.0`, `x=110`）＋ `_chkAutoCheckUpdates`（「自動檢查更新」，`x=196`）＋ `_btnCheckUpdate`（「檢查更新」，`x=384, w=126, h=28`）。
    - 第 2 行（`y=46, h=26`）：
      - `Idle`/`Checking`/`UpToDate`/`Error`/`ReadyToInstall`：`_lblUpdateStatus`（寬 `376`，靠左顯示狀態或友善錯誤訊息；若為 `Error` 且屬 `MissingChecksum`/`ChecksumMismatch`/`RedirectBlocked`，右側顯示「網頁查看」鈕 `w=110`；若為 `ReadyToInstall` 顯示「立即套用更新」鈕 `w=118`）。
      - `Downloading`/`Verifying`/`Applying`：**自繪深色扁平進度條**（外框 `Panel` `x=14, y=6, w=282, h=14`, `InputBgColor` + 內層 `Panel` `AccentBlue`，零白邊）＋ `_lblDownloadProgress`（`x=304, w=124`，如 `64% (0.1/0.1 MB)`）＋ `_btnCancelUpdate`（`x=434, w=76, h=24`，「取消」，僅 `Downloading` 可按）。

#### DPI 與解析度核算
- **100% DPI（96 DPI）**：
  - 平時 `_contentRoot.Height = 848` ＋ `_footerBar.Height = 48` → 理想 `ClientSize = (560, 896)`。
  - `1366×768` 工作區（高 ≈ `728px`）：`EnsureFitsWithinWorkingArea()` 限高至 `min(idealHeight, floor(workingArea.Height * 0.90))` ≈ `655px`，`_scrollHost` 啟用垂直捲軸並擴寬視窗 `SystemInformation.VerticalScrollBarWidth + 4`（總寬 ≈ `597px` ≪ `1366px`），**無水平捲軸、底部「儲存設定」固定可見**。
  - `1920×1080` 工作區（高 ≈ `1040px`）：完整展開免捲動。
- **125% / 150% / 200% 高 DPI**：
  - **防坑鐵則**：`ReflowVerticalLayout()` 嚴禁寫死 `96 DPI` 像素位移！必須先記錄 `_scrollHost.AutoScrollPosition = Point.Empty`，再以實際縮放後元件的 `.Top` 與 `.Height` 累加間距（`gap = Math.Max(4, (int)Math.Round(8 * currentDpiScale))`），計算 `_contentRoot.Height = _cardAppUpdate.Bottom + gap`；並且在 `UpdateFormLayout` 中對新增卡片文字使用 `GraphicsUnit.Point`（與現有 `SettingsForm` 一致由 `AutoScaleMode.Dpi` 統一放大）並留足水平餘裕（右側內邊距 `>= 12px` 縮放值）。
  - 另確認本批 `SettingsForm` **絕不在螢幕右上角**顯示任何懸浮提示窗（系統匣氣球依 Windows 原生位置右下角）。

#### 系統匣右鍵選單整合
- 於 `_openSettingsMenuItem` 下方新增 `_checkUpdateMenuItem`（`檢查更新...`）：
  - 若已有新版待安裝，文字更新為 `有新版本 vX.Y.Z 可更新...`（粗體或維持清楚易讀）；
  - 點擊時開啟 `SettingsForm` 並觸發手動檢查（或若已有新版直接展現提示條）；
  - 鎖屏／久坐霸屏中 `_checkUpdateMenuItem.Enabled = false`。

### 6.2 Android `MainScreen` 更新卡片與提示設計
- **色票與規範**：完全沿用 `SleepColors`（`CardSurface = #161A22`、`CardBorder = #262C38`、`InputSurface = #1E2430`、`Indigo = #6382FF`、`Emerald = #4CC38A`、`Amber = #FFC450`、`CoralRed = #F87171`），卡片圓角 `20.dp`，外層維持 `widthIn(max = 600.dp)`。
- **擺放位置**：
  1. **新版提示膠囊（條件顯示）**：當處於 `UpdateAvailable` / `ReadyToInstall` 且尚未點進更新區時，於 `StatusHeroCard` 下方顯示一行精簡深藍可點擊膠囊（「發現新版本 `v1.3.0`・點此更新」），點擊平滑捲動至 `UpdateCard`。
  2. **`UpdateCard`（「版本與更新」卡片）**：置於 `SafeTestCard` 正下方（不擠壓既有守護狀態、權限檢核、排程與安全測試視覺動線）。
     - 標題列：「版本與更新」＋ 目前版本膠囊（`v1.2.0`）。
     - 控制列：「自動檢查更新」Switch ＋「檢查更新」OutlinedButton（檢查／下載／驗證中 disabled 並顯示轉圈）。
     - 狀態區（動態切換）：
       - `UpToDate` / `Idle` / `Checking` / `Error`（Error 提供「前往 GitHub Releases」文字按鈕作為安全備援，透過 `Intent.ACTION_VIEW` 開啟固定 HTTPS URL）。
       - `UpdateAvailable`：新版號、`extractReleaseSummary` 精簡重點（最多 4 行）、主鈕「立即更新」（`Indigo`）、次鈕「稍後」與「略過此版」（`TextButton`）。
       - `Downloading` / `Verifying`：`LinearProgressIndicator`、百分比與 MB 進度、`TextButton("取消")`（僅 `Downloading`）。
       - `ReadyToInstall`：顯示「檔案已通過 SHA-256 安全校驗」＋「立即安裝更新」按鈕。
     - 缺少安裝未知來源權限時：彈出 `InstallPermissionGuideDialog`（清楚說明 1 步操作：「開啟本 App 的『允許安裝未知應用程式』後返回即可繼續」，主鈕「前往授權」、次鈕「取消」）。

---

## 7. 建議子任務拆解清單（T1～T6）

> Windows（T1→T2）與 Android（T3→T4→T5）兩條線**完全檔案隔離，可並行派工**，最後匯聚於 T6 獨立 QA 與同步發版。

| 子任務 | 負責角色 | 相依 (`blocked-by`) | 負責檔案 | 可驗證驗收條件 |
|---|---|---|---|---|
| **T1** Windows 更新核心引擎與隔離覆蓋測試 | Windows 工程師 | 無 | `src/UpdateModels.cs`, `src/UpdatePolicy.cs`, `src/UpdateHttpClient.cs`, `src/UpdateApplier.cs`, `src/UpdateCoordinator.cs`, `src/AppSettings.cs`, `tests/UpdateTests.cs`, `test.ps1` | 1. C# 5.0 `/warn:4 /warnaserror+` 零警告零新增 `/reference:`。<br>2. 單元測試覆蓋：`SemVer`、Windows/Android 通道 Regex 隔離、`draft`/`prerelease` 過濾、四網域白名單與假子網域／HTTP／帳密／>5 跳阻擋、SHA-256 三層優先序與歧義拒採、錯誤分類、提醒 24h 冷卻與略過、`v2.2.0` 舊檔無損升級（`AutoCheckUpdates` 預設 `true`）。<br>3. 隔離暫存目錄實測 `UpdateApplier.ExecuteApply`：正常覆蓋＋等待子行程＋`.bak` 清理、SHA-256 竄改拒覆蓋、越界路徑拒覆蓋、模擬寫入失敗自動 `.bak` 回滾。<br>4. `test.ps1` 全數通過。 |
| **T2** Windows 入口交接、系統匣與深色更新 UI 整合（`v2.3.0`） | Windows 工程師 | T1 | `src/Program.cs`, `src/SleepEnforcerAppContext.cs`, `src/SettingsForm.cs`, `src/AssemblyInfo.cs` | 1. `build.ps1 -OutPath "$env:TEMP\SleepEnforcer-check\SleepEnforcer.exe"` 零警告編譯通過，`FileVersion = 2.3.0.0`。<br>2. `Program.cs` 在 `Mutex` 前分流 `--apply-update`，支援 `--updated-from` 清理與待機通知。<br>3. 系統匣右鍵新增「檢查更新...」，鎖屏／霸屏期間停用且絕不發通知／重啟。<br>4. `SettingsForm` 採 `_scrollHost`＋固定 `_footerBar`＋動態提示條＋共用更新卡＋自繪深色進度條；無非 BMP Emoji / `U+FE0F`、無白邊、不佔用右上角。<br>5. 驗證 `1366×768` 與 125%～200% DPI 佈局無裁切、既有夜間／工作分頁功能零回歸。 |
| **T3** Android `:core-domain` 純 Kotlin 更新引擎與 JSON 解析器 | Android 工程師 | 無 | `android/core-domain/src/main/kotlin/com/sleepenforcer/domain/update/UpdateModels.kt`, `UpdatePolicy.kt`, `GitHubReleaseJsonParser.kt` 及對應 `*Test.kt` | 1. 零 Android 依賴、零新增 Gradle 依賴。<br>2. `GitHubReleaseJsonParser` 支援巢狀物件／陣列、UTF-16 跳脫、大小／深度上限保護，損壞 JSON 安全回傳錯誤不崩潰。<br>3. 規則與 Windows T1 **100% 對齊**（四網域、Redirect、`^android-v(\d+)\.(\d+)\.(\d+)$`、唯一 `.apk` 回退、三層 SHA-256、歧義拒採、冷卻／略過、摘要清理）。<br>4. `.\gradlew.bat :core-domain:test` 全數通過。 |
| **T4** Android 最小權限、`FileProvider`、下載驗證、WorkManager 與相容性（`android-v1.2.0`） | Android 工程師 | T3 | `android/app/src/main/AndroidManifest.xml`, `res/xml/file_paths.xml`, `res/values/strings.xml`, `android/app/build.gradle.kts`, `data/SettingsRepository.kt`, `update/UpdateHttpClient.kt`, `update/ApkInstaller.kt`, `update/UpdateCoordinator.kt`, `update/UpdateCheckWorker.kt`, `platform/NotificationHelper.kt`, `schedule/BootRecoveryWorker.kt`, `SleepEnforcerApp.kt`, `ui/components/PermissionCenterCard.kt`, `test/.../ManifestComplianceTest.kt`, `test/.../SettingsRepositoryTest.kt`, 新增更新單元測試 | 1. `versionCode = 4`, `versionName = "1.2.0"`。<br>2. `ManifestComplianceTest` 鎖定精確 11 項權限（含 `INTERNET`, `ACCESS_NETWORK_STATE`, `REQUEST_INSTALL_PACKAGES`），阻擋其他權限與追蹤 SDK；驗證私有 `FileProvider` 與 `file_paths.xml` 僅暴露 `cacheDir/updates/`。<br>3. `SettingsRepository` 無損升級 `v1.1.0` DataStore，`update_*` 鍵獨立不更動 `SleepSettings`。<br>4. `UpdateCheckWorker` 錯誤皆回 `Result.success()` 不瘋狂重試，離線不崩潰、鎖屏禁發通知；`MY_PACKAGE_REPLACED` 清理舊 APK 並同步排程。<br>5. `PermissionCenterCard` 等文案誠實更新。 |
| **T5** Android 更新卡片 UI、`MainViewModel` 狀態與授權返回自動接續 | Android 工程師 | T4 | `android/app/src/main/kotlin/com/sleepenforcer/android/ui/components/UpdateCard.kt`, `ui/MainViewModel.kt`, `ui/MainActivity.kt`, `test/.../MainViewModelTest.kt`（及新增 `UpdateViewModel` 測試） | 1. 沿用 `SleepColors`、Edge-to-Edge、大螢幕 `600.dp` 上限、不鎖直向。<br>2. 含「版本與更新」卡片、新版提示膠囊（點後捲至卡片）、進度條＋取消鈕、缺安裝未知來源權限之 `InstallPermissionGuideDialog`、`ON_RESUME` 授權完成自動接續（非鎖屏前提下）。<br>3. 通知 Intent Extra 可直達更新區。<br>4. `.\gradlew.bat testDebugUnitTest lintDebug assembleDebug` 全數通過零錯誤。 |
| **T6** 雙平台獨立 QA 驗收、安全紅線稽核與同步發布 | 獨立 QA 工程師 | T2, T5 | 稽核報告、GitHub Release `v2.3.0`（Latest）與 `android-v1.2.0`（`--latest=false`）＋ 各自 `SHA256SUMS.txt` | 1. 獨立執行雙平台完整測試與建置（Windows `test.ps1` + `build.ps1 -OutPath`、Android `testDebugUnitTest lintDebug assembleDebug`）。<br>2. 安全紅線稽核：靜態檢查 HTTPS 四網域、手動逐跳 Redirect、強制 SHA-256、無追蹤 SDK、`aapt2 dump permissions` 僅精確 11 項權限、無 `WRITE_EXTERNAL_STORAGE`、無非 BMP Emoji、無 `cmd.exe`/`.bat`/`.ps1`、`CONVENTIONS.md` 一致性。<br>3. 實測隔離目錄 `--apply-update` 與離線／403／損壞 JSON／SHA-256 不符／鎖屏讓位行為。<br>4. 發布 Windows `v2.3.0`（Latest：`SleepEnforcer.exe` + `SHA256SUMS.txt`）與 Android `android-v1.2.0`（`--latest=false`：`SleepEnforcer-Android-v1.2.0.apk` + `SHA256SUMS.txt`），實測 HTTP 200 與真實 SHA-256 吻合。 |

---

## 8. 風險與緩解對策

| 風險 | 嚴重度 | 緩解對策 |
|---|---|---|
| **Windows 防毒軟體誤報自更新覆蓋** | 高 | 放棄外部 `.bat` / `.ps1` 腳本，採 GUI 子系統暫存新版 `.exe --apply-update` 交接；覆蓋前二次校驗 SHA-256；若 `Process.Start` 被攔截，舊程序絕不退出並引導開啟 `%LocalAppData%\SleepEnforcer\updates\` 手動替換。 |
| **Windows `Program Files` 受保護目錄權限拒絕** | 中 | 遇到 `UnauthorizedAccessException` 立即停止重試並回滾 `.bak`、重啟原版維持守護，同時明確提示權限不足與下載資料夾路徑（不靜默吞錯、不留下半套殘檔）。 |
| **WinForms 高 DPI（125%～200%）與 `AutoScroll` 排版偏移／裁切** | 中 | 採用 `_scrollHost` ＋ 底部固定 `_footerBar` 分離結構；`ReflowVerticalLayout()` 先歸零 `AutoScrollPosition` 再依實際縮放後元件高度動態計算；自繪深色進度條取代系統白框 `ProgressBar`；禁用非 BMP Emoji / `U+FE0F`。 |
| **GitHub API 未驗證限流（60 req/hr per IP）** | 中 | 啟動 30s 檢查加上「若距上次檢查 `< 12h` 不重複自動查」節流、週期 `12 小時`；Android `UpdateCheckWorker` 遇 403/429 回 `Result.success()` 不瘋狂重試；UI 顯示友善中文訊息。 |
| **更新過程與夜間鎖屏／久坐霸屏競態** | 高 | `UpdateCoordinator` 雙重閘門：背景發現新版時檢查鎖定狀態決定是否暫緩提醒；Windows 點擊「立即更新」後下載完準備啟動 `--apply-update` 前**再次**檢查鎖定狀態，若剛好進入鎖屏則停留在 `ReadyToInstall` 絕不重啟或殺鉤子。 |
| **下載檔案遭篡改或跳轉至惡意網域** | 高 | 雙平台禁用 HTTP client 自動 Redirect，逐跳強制檢驗 `https://`＋四網域精確白名單＋無 userinfo＋最多 5 跳；強制三層 SHA-256 校驗（無可信雜湊即拒裝）與大小上限檢查，不符即刪暫存檔。 |
| **Android 側載簽章不一致導致無法原地覆蓋** | 高 | T6 發布前必須沿用與 `android-v1.1.0` 相同簽章金鑰（debug keystore 基準檢查若專案目前以 debug 簽章發布，需確認 SHA-256 憑證指紋一致），並驗證 `versionCode = 4 > 3`。 |
| **Android 16/17 缺少 `POST_NOTIFICATIONS` 或 `REQUEST_INSTALL_PACKAGES`** | 低 | 所有通知呼叫前檢查權限並 catch `SecurityException`；安裝前檢查 `canRequestPackageInstalls()` 並引導一鍵跳轉授權頁，返回後自動接續，絕不閃退。 |
| **GitHub Release Notes 混用多平台 SHA-256 造成錯配** | 中 | 第一層優先讀 API asset `digest`、第二層讀 `SHA256SUMS.txt` 精確檔名映射；第三層僅接受同行／鄰行有檔名關聯或全文唯一雜湊，多雜湊無關聯一律判 `MissingChecksum` 拒裝。且本次同步發布兩端皆強制附帶標準 `SHA256SUMS.txt`。 |
