# AgentDeck 系統架構

最後核對日期為 2026-12-30。程式基準為 PR #17 與本分支的終端機中文組字與 Antigravity 狀態修正。本文件持續更新，記錄目前行為及已核准的設計決策。

| 範圍 | 進度 | 閱讀重點 |
|---|---|---|
| Phase 1 與 PR #2 | 已實作 | 終端機、工作階段、目錄補完與畫面推估 |
| Phase 2A | 使用者回報測試通過，程式基準為 `2bc23cd` | 各 CLI 的支援範圍見[能力表](phase-2a-capabilities.md) |
| Phase 2B | 已實作，桌面互動待驗收 | Windows Toast 與工作列提醒 |
| Phase 2C | 已實作 | 側欄分組、收合、快捷鍵與定位 |

建置及測試方式見 [README](../README.md)。

## 1. 目前架構

一個 WPF 視窗管理多個頁籤。所有終端機共用單一 WebView2，每個已啟動的頁籤有獨立的 xterm.js 實例與 ConPTY。切換頁籤時，背景程序繼續運作。

每個 xterm.js 5.5.0 實例在首次輸出前載入離線的 `@xterm/addon-unicode11` 0.8.0，透過 `allowProposedApi` 選用 Unicode 11。所有 CLI 與渲染器共用此欄寬規則，不改寫 ConPTY 輸出。套件無法啟用時，終端保留預設欄寬並在主控台警告。[欄寬回歸測試](../tests/terminal/unicode.test.cjs) 驗證連續滿欄輸出、切換、縮放及回退。Unicode 11 不涵蓋所有新版或組合 Emoji。

在 [終端鍵盤處理器](../src/AgentDeck/Assets/terminal/terminal.js) 中，Caps Lock 按下時略過 xterm.js 的組字處理，保留系統預設行為。實機驗收時，中文組字途中按 Caps Lock 應能繼續看到組字，確認時只輸入一次，英文大小寫切換仍正常。

```text
WPF MainWindow ── SessionManager ── SessionTab（可尚未啟動）
                                       │
                                TerminalSession
                                       │
                                   PtyProcess ── ConPTY ── CLI

輸出   PtyProcess → TerminalOutputPump → TerminalBridge → xterm.js
確認   xterm.js 寫入回呼 → ack → 放行同一代次的下一批輸出
輸入   目前頁籤 → TerminalBridge → TerminalSession → PtyProcess
活動   activity.js → TerminalBridge → SessionTab.UpdateActivity
```

| 元件 | 責任與邊界 |
|---|---|
| [AgentDeck.Core](../src/AgentDeck.Core) | .NET 8 類別庫。CommandResolver 解析指令，PtyProcess 封裝 Porta.Pty 1.0.7。TerminalSession 管理啟動、退出、重啟與取消。 |
| [AgentDeck](../src/AgentDeck) | .NET 8 WPF。MainWindow 協調 UI 與生命週期。SessionManager 保存頁籤集合、選取項目，依 SessionKey 尋找對應頁籤。 |
| [TerminalBridge](../src/AgentDeck/TerminalBridge.cs) | 限定 WebView2 入口為 `https://app.local/index.html`。以 JSON 訊息傳遞輸入、尺寸、快捷鍵、活動及輸出確認。 |
| [離線終端機](../src/AgentDeck/Assets/terminal) | terminal.js 管理各 xterm.js 實例、啟用序號、焦點與縮放。input.js 處理終端機右鍵複製與貼上。activity.js 依輸入及畫面推估狀態。 |
| [設定與還原](../src/AgentDeck/ProfileStore.cs) | ProfileStore 載入啟動範本。SessionStore 在正常關閉時以暫存檔替換工作階段紀錄。 |

**程序與頁籤。** 每次重啟都沿用頁籤並增加 Generation。SessionKey 由頁籤 ID 和 Generation 組成，輸出再加批次序號。舊代次的輸出確認不能解除新程序的等待。程序自然退出後保留畫面並顯示退出碼。

**本機資料。** `%LOCALAPPDATA%\AgentDeck\profiles.json` 保存啟動範本，`sessions.json` 保存仍在清單中的名稱、指令、參數與工作目錄等設定。參數為明文，避免放入機密。重啟應用程式只還原清單，使用者在該列選 Start 才執行指令。Rename 只修改該頁籤。終端機內容不寫入工作階段紀錄。

**目前限制。** Running 僅代表程序存活。畫面推估受語言與版面影響。原生事件也必須核對輪次，未帶輪次的 Stop 不單獨宣告成功。以下章節記錄設計目標，交付差異見第 5 節。

## 2. Phase 2A 已核准的通訊設計

目標是讓使用者不切換頁籤也能判斷哪個任務需要處理。Claude Code、Codex CLI 與 Antigravity CLI 同時納入。PowerShell 與自訂指令保留既有終端機功能。

```text
CLI 原生事件 → 各 CLI 轉接程式 → 本機 HTTP 接收端 → 驗證、分派 ─┐
終端機畫面 → 既有畫面辨識 → 補足缺少的事件 ────────────────────┼→ 狀態協調 → 頁籤
程序啟動、退出與重啟 ─────────────────────────────────────────┘
```

1. 每個 AgentDeck 程序共用一個接收端，只監聽 `127.0.0.1`，動態配置連接埠。現有 WebView2 訊息橋接維持獨立。
2. 每次啟動產生獨立隨機 Token，綁定 SessionKey。重啟、關閉時撤銷舊憑證。Token 不寫入永久設定或診斷紀錄。
3. 轉接程式僅傳遞狀態所需的事件與識別資訊。不得轉送 Prompt、原始碼、完整工具參數或工具結果。非 AgentDeck 啟動的 CLI 不傳送事件。
4. 接收端驗證憑證、代次和事件格式後快速回應，背景處理 UI 更新。接收端不可用時轉接程式須快速返回，不代替使用者作授權決策。
5. 判斷優先順序為程序生命週期、適用的原生事件、畫面推估、Unknown。畫面推估加上 `≈`。只在缺少對應原生訊號時補足，不因動畫覆蓋已確認的 Waiting。

## 3. Phase 2A 已核准的狀態規則

程序、任務與 Hooks 連線各自有狀態。Generation 區分程序，TurnId 區分同一程序內的多輪任務。舊代次、舊輪次和重複事件不得覆蓋當前狀態。

| 顯示 | 進入條件 | 離開條件 |
|---|---|---|
| 未啟動 | 從紀錄還原 | Start |
| Idle | 已確認可接受新指令，或前景本輪正常結束 | 送出新任務 |
| Working | 新任務開始或確認繼續執行 | 需要介入、本輪結束或程序退出 |
| Waiting | 必須由使用者授權、回答或選擇才能繼續 | 確認已繼續或本輪結束 |
| Completed | 背景主任務本輪正常結束，結果尚未查看 | 切回該頁籤即標記已讀並轉 Idle |
| Failed | 確認本輪任務失敗 | 同一程序內保留至下一個新任務 |
| Interrupted | 確認使用者中斷 | 同一程序內保留至下一個新任務 |
| Exited | 程序已退出 | 自然退出顯示退出碼，直到 Start 或移除 |
| Unknown | 無足夠依據 | 收到可信訊號後更新 |

**衝突處理。** 長時間安靜不代表完成。單次工具失敗不代表整輪失敗。按 Esc 不足以確認中斷。子代理結束不能結束主任務。單獨收到 Stop 須依 CLI 語意核對輪次與結果，無法判定時僅能顯示推估或 Unknown。已確認的 Failed 或 Interrupted 不因切換頁籤而清除。

**顯示與追蹤。** 保存 ActivityState、ActivitySource、LastActivityAt、TaskStartedAt、TaskCompletedAt、TurnId、Generation 與 IsUnread。狀態 Tooltip 說明來源、最後事件類型、起始及經過時間，推估狀態顯示最後更新時間。這些執行期資料不隨頁籤還原。

## 4. Phase 2A 已核准的設定流程

標題右側齒輪開啟 Hooks 管理。各 CLI 可獨立偵測、啟用、停用、診斷、移除及還原。已寫入設定不代表連線成功。

| 狀態 | 意義 |
|---|---|
| Configured / Connected | 已設好、尚待驗證／已收到有效事件 |
| Pending / Fallback | 等待授權或信任／改用畫面推估 |
| Disabled / Error | 使用者停用／設定或通訊異常 |

優先採用單次啟動注入。若需持久設定，先顯示完整路徑、影響範圍、實際命令與差異。取得同意後才備份並合併，保留其他 Hooks。拒絕時繼續提供畫面辨識。遵守 CLI 本身的信任審查。移除時只清理 AgentDeck 管理的項目，若有外部修改衝突則停止寫入。還原備份前再次確認差異。

**整合驗證入口。** 依安裝版本逐一驗證啟動注入、事件欄位、授權與結束語意。不可預設三者支援相同事件或設定範圍。

- [Claude Code Hooks](https://code.claude.com/docs/en/hooks)
- [Codex Hooks](https://developers.openai.com/codex/hooks/)
- [Antigravity CLI Hooks](https://antigravity.google/docs/hooks/?tab=cli)

## 5. Phase 2A 模組邊界與故障處理

| 模組 | 責任 |
|---|---|
| HookServer | 綁定本機動態連接埠，驗證請求、限制接收量並快速回應。啟動失敗時保留終端機操作與畫面推估。 |
| HookSessionRegistry | 將每次啟動的 Token 對應至 SessionKey。重啟前撤銷舊對應，拒絕錯誤憑證。 |
| ClaudeHookAdapter、CodexHookAdapter、AntigravityHookAdapter | 分別處理事件差異，轉成共用活動事件。未知格式只記錄去識別化的診斷原因。 |
| ActivityCoordinator | 位於 AgentDeck.Core，依頁籤與輪次協調程序、Hooks、畫面及已讀事件，發布狀態快照。可脫離 WPF 測試。 |
| HookConfigManager | 偵測安裝能力，預覽、備份、合併、移除及還原設定。遇到格式錯誤或外部修改時停止寫入。 |
| HookSettingsViewModel | 顯示各 CLI 的授權、診斷與連線狀態。側邊欄依快照更新，不另行判斷任務結果。 |

開發順序為三款 CLI 能力驗證 → 狀態機 → 本機接收與身分驗證 → 三款轉接器 → 設定管理 → WPF 與 Tooltip → 整合和故障測試。

### 目前交付與待驗證項目

- [狀態機](../src/AgentDeck.Core/ActivityCoordinator.cs)、[接收端與憑證](../src/AgentDeck.Core/HookServer.cs)、[三款轉接器](../src/AgentDeck.Core/HookAdapter.cs) 已接入 WPF。每次啟動獨立協調器，WPF Dispatcher 序列化快照更新。使用 HttpListener、16 個並行請求上限、4 KiB 請求限制及 128 筆有界佇列。
- [轉接入口](../src/AgentDeck/App.xaml.cs) 在 WPF 初始化前處理 --agentdeck-hook。環境變數由 ConPTY 子程序繼承。CLI 及其子程序屬於同一信任範圍，Token 只用來隔離工作階段，不防範惡意子程序。網路預算 500 ms，外層等待 750 ms，不含程序冷啟動。
- [設定視窗](../src/AgentDeck/HookSettingsDialog.xaml) 與 [設定管理](../src/AgentDeck.Core/HookConfigManager.cs) 支援啟停、預覽、備份與還原。Claude 使用本次 --settings，Codex 和 Antigravity 須各自確認寫入。停用後仍可能載入既有轉接命令，需另行移除。
- 原生訊號覆蓋依版本而異，詳見 [CLI 能力紀錄](phase-2a-capabilities.md)。無輪次識別時無法完整排除同一程序內晚到事件。合成回放可驗證程式行為，仍需登入後驗證實際事件、授權、共用伺服器的環境傳遞、負載及異常終止。
- [README](../README.md) 提供測試指令。原型驗證不代表整份 2A 驗收完成。

## 6. Phase 2B 通知架構（已實作）

NotificationCoordinator 接收活動快照。NotificationPolicy 結合 NotificationSettings、視窗與選取狀態判定資格，NotificationRegistry 追蹤待發及已發事件。WindowsToastService 與 TaskbarFlashService 分別管理兩種提醒方式。總開關關閉保留個別偏好，狀態監控繼續運作。

- 只有視窗位於前景、未最小化且選中該列，才視為正在查看。此規則也用於判斷本輪結束後是 Idle 或 Completed。
- 預設提醒 Waiting、Completed、Failed。Interrupted 和 Exited 預設關閉。原生事件立即通知，推估事件持續 3 秒才通知並標示 ≈。每次進入該狀態最多提醒一次。
- 顯示清單編號、名稱與 CLI。點擊依 SessionKey 定位，還原視窗並切換頁籤。查看、事件失效、重啟、關閉頁籤或正常結束應用程式時清理對應通知。
- 齒輪設定視窗提供一般、Hooks 與通知頁。通知頁提供總開關、Toast 與工作列兩個獨立開關、五種事件開關。預設開啟總開關與兩個通知管道，變更自動儲存並跨重啟保留。
- Sidebar 自 1 起依序編號，移除頁籤後重新編號，前九列對應 Alt + 1–9。Toast 顯示發送時的編號、工作階段名稱、CLI 類型與事件，省略工作目錄與終端機輸出。
- 每個 SessionKey 只保留目前狀態，每次轉換產生新的 16 位十六進位隨機 Tag 作為事件識別。推估升級為原生時沿用 Tag，取消剩餘倒數，已通知則不重送。WPF 只在有待發事件時以 100 ms 間隔檢查單調時鐘。
- 未封裝 WPF 明確初始化 Windows App Runtime 1.8，維持既有輸出目錄與 WebView2 WPF 介面。Hook 轉接入口不初始化通知。AppNotificationManager 依 Tag、程序群組清理，啟動時略過其他仍在執行的 PID。FlashWindowEx 彙整整個視窗的需求。任一管道失效僅使用其他已啟用管道。
- Windows 點擊由本機具名 EventWaitHandle 轉送至持有 Tag 的實例。Dispatcher 再核對登記與 SessionKey。過期或無主的啟動要求直接結束。靜默探針可驗證收件、模擬轉送及清理，仍須實機確認點擊通知後能切換到正確工作階段。
- 偏好以 System.Text.Json 存放在 `%LOCALAPPDATA%\AgentDeck\settings.json` 的 notifications 區段。讀取損毀時保留原檔並提示。

## 7. Phase 2C 側欄分組（已實作）

SessionManager 保留原始集合，SessionListViewModel 依 SessionGroupPolicy 建立可見清單。切換檢視不變更終端或通知識別。

- 依開啟順序顯示時，背景列的非 Idle 狀態變動會在固定編號下方顯示同色圓點。切入該列或狀態回到 Idle 時清除。初始載入及目前列不新增提示，分組檢視隱藏圓點，提示不寫入設定。
- SessionTab.Status 改變時重新分類。滑鼠點選造成跨組時，已讀與終端切換仍立即生效，該列在原組保留 3 秒，期滿依最新狀態歸組。各列獨立計時，其他列照常更新。移除列或切換檢視時取消計時，快捷鍵與通知定位維持即時分類。分組只處理顯示順序，保留原始物件、開啟順序與編號。群組順序固定，組內按最近一次 Status 實際變更由新到舊排列。同組變更立即重排，重複回報不移動。兩種檢視共用本次執行的變更序號，未變更者依開啟順序排在最後。延遲期間沿用原排序鍵，期滿按實際變更順序歸組，即使回到原組也重新排序。移除列時清除序號，不寫入設定。更新 ListBox 時暫停選取回寫，收合目前列不會關閉終端或清除 Active。
- Alt + 編號讀原始集合，通知查有效 SessionKey。定位後再次檢查已讀造成的分類改變。正反向循環僅包含可見且未關閉的工作階段。
- SettingsStore 共用 settings.json 的原子替換。sessionList.grouped 預設 false，sessionList.collapsed 預設空陣列，記錄手動收合的群組名稱。自動展開只改本次顯示。通知與清單分別保存自己的區段，損毀時提示並保留原檔。

## 8. 深色介面與工作階段名稱

各 WPF Window 明確引用 App.xaml 的 DeckWindow，DarkControls.xaml 提供選單、選項、捲軸與提示樣式。應用程式錯誤由 ErrorDialog 顯示。標題列向 DWM 請求深色，高對比模式保留系統設定。終端機保留原有 ANSI 顏色。

- SessionTab.Title 僅包含自訂名稱或專案目錄末段。第二行分別繫結 Profile.CliType 與 DisplayStatus，保留 CLI 識別色和狀態色。Details 提供 CLI、完整名稱、路徑及可用的狀態來源與時間。關閉沿用側欄 × 與 Ctrl + W。
- sessions.json 的 useDirectoryName 為可選欄位。true 表示畫面取工作目錄末段，false 表示使用明確輸入的 Name。舊檔未提供時，以內建名稱或 CLI 類型視為預設，其他名稱保留。空白重設後 Name 回到範本預設名稱，通知仍讀 Name，不會自動帶入工作目錄。

## 9. 本機交付版本

Visual Studio 的 AgentDeck Release Build 與 Rebuild 在 SDK 產生組件屬性前，由 MSBuild 呼叫 PowerShell 7.2 以上的 Reserve-VsVersion.ps1，透過 DeliveryVersion.ps1 共用交付鎖與流水號。先原子寫入保留號碼，再將產品及檔案版本注入主程式，保留原本的 bin/Release/net8.0-windows 輸出位置。取號失敗時停止建置，取號後編譯失敗可能跳號。驗收時確認視窗顯示 vYYDDD.NN，EXE 與 DLL 的產品及檔案版本一致。VS 判定為最新而略過建置、設計期、WPF 暫存專案、Debug 與一般 CLI 不取號。交付腳本仍自行指定版本。

交付版本採台灣時間取號。DeliveryVersion.ps1 在 version.json.lock 上取得獨占檔案鎖，讀取同帳戶跨分支共用的日期及流水號。另一個交付同時進入會收到鎖定錯誤。日期倒退、紀錄不一致或目錄衝突時停止。單日上限 65534，配合 Windows 數字版號欄位。

Build-AgentDeck.ps1 注入 FileVersion 及 InformationalVersion，核對 EXE 與 DLL 資源後才將暫存目錄移至交付位置，再以同目錄暫存檔替換紀錄。寫入失敗會嘗試退回暫存目錄。程序若在兩次移動之間異常中止，應先核對交付目錄與紀錄，再繼續取號。MainWindow 從自身組件讀版本，舊執行檔不會因後續取號而改變顯示。

## 終端機焦點交接

[MainWindow](../src/AgentDeck/MainWindow.xaml.cs) 在前景切換工作階段或世代時，先將鍵盤焦點移至 TerminalHost，等 WPF 版面更新後再將焦點交回共用的 WebView2，最後發送 activate。延後執行前核對切換序號、頁籤及世代，避免快速切換、關閉或重啟後舊請求搶回焦點。視窗在背景時仍切換終端，回到前景才重試有效的聚焦請求。

[terminal.js](../src/AgentDeck/Assets/terminal/terminal.js) 讓不同的舊終端失焦，等文件取得焦點後才聚焦目標 xterm.js。新啟用請求取代舊請求，移除終端時取消待處理的聚焦。桌面 smoke 檢查快速連切與往返後的輸入框。實機驗收以滑鼠和 Ctrl + Tab 切回已啟動的工作階段，確認注音組字與候選字跟隨游標。

## Session 右鍵操作（已實作）

依程序存活狀態顯示 Stop 或 Start。Stop 確認後終止程序並保留畫面。Edit 在原目錄切換 CLI，執行中確認後停舊啟新，已停止時只保存設定。SessionManager 保留原列，TerminalSession 序列化生命週期操作，SessionStore 保存新設定。啟動時重新解析指令並更新代次，隔離舊輸出、通知與 Hook。

[右鍵操作](../src/AgentDeck/MainWindow.SessionActions.cs)在開啟選單時記住目標列、程序代次和設定，確認後重新檢查。Edit 讀取 profiles.json 中首個符合目標 CLI 的範本，沿用原目錄與命名模式。目標指令無法解析時保留原程序。先確認退出，再原子寫入 sessions.json 並更新原列。保存失敗保留舊設定，啟動失敗保留新設定供重試。工作階段紀錄無法安全寫入時禁止切換。

[桌面驗收](../src/AgentDeck/MainWindow.SessionActionsSmoke.cs)使用暫存紀錄與 PowerShell 替身，檢查動態選單、取消、保留終端、保存與切換失敗處理。真實 CLI 的互動對話與原生輸入法需另做實機驗收。

## 工作階段權限

主程式以一般權限啟動，WPF、WebView2、通知、HookServer 留在主程序。新增、還原後 Start、重啟與切換 CLI 共用 MainWindow.StartAsync。個別 Profile.RunAsAdministrator 優先於 settings.json 的全域預設。全域設定 sessionLaunch.defaultRunAsAdministrator 缺少時預設開啟，無法解析時暫以一般權限為預設並提示。新增時保存勾選值，切換 CLI 保留個別權限。還原只載入清單。執行時的盾牌由 TerminalSession.IsElevated 決定。

一般模式直接建立 PtyProcess。若主程序已有管理員權限，拒絕啟動一般工作階段，提示使用者以一般權限重開。管理員模式由 Entry.Main 在 WPF 前分流，一次啟動一個獨立的提權程序持有 ConPTY。終端代理傳送輸入、視窗大小及停止請求，回傳輸出與退出狀態，沿用代次和輸出確認機制。每次實際啟動均可能觸發 UAC。拒絕時撤銷 Hook 登記，保留原列供重試，不自動降權。

信任範圍包含主程序、可驅動終端的介面與提權後執行的 CLI、腳本及 Hooks。具名管道限本機同帳戶，核對兩端程序後才交換啟動參數及 Hook Token。輔助程序檢查父程序映像路徑。使用 dotnet AgentDeck.dll 時只能確認 dotnet.exe 路徑，無法藉此識別受控組件，建議使用 AgentDeck.exe。禁止在提權程序命令列或診斷中傳遞 Token。獨立的第二條管道負責偵測關閉與斷線，避免輸入阻塞延誤清理。提權程序與子程序納入 Windows Job Object，斷線後若 6 秒仍未停止，輔助程序退出並由 Windows 清理程序樹。

自動 smoke 強制以一般權限啟動工作階段。實機驗收需核對權杖、盾牌、同時使用兩種權限、拒絕 UAC 後重試、跨帳戶拒絕、切換與退出清理，以及 Hooks、Toast、拖放與縮放。

## 10. 維護與決策紀錄

每次功能設計定案時更新對應章節。實作完成後，依實際程式與測試結果把已驗證部分移入現況，保留未完成項目的限制。架構修改與文件一起提交，更新核對日期、基準與下表。勿將 Token、使用者設定或暫存預覽檔納入文件。

| 日期 | 決策 | 原因 |
|---|---|---|
| 2026-12-18 | 以 PR #2 為現況基準 | 同時記錄現有的畫面推估和工作階段還原行為 |
| 2026-12-18 | 2A 採本機 HTTP、每代獨立憑證與各 CLI 轉接 | 同一 CLI 可並行多個頁籤，重啟後隔離晚到事件 |
| 2026-12-18 | 以原生事件優先，推估標示 ≈ | 避免把畫面推測當成已確認結果 |
| 2026-12-18 | 設定採混合模式並保留使用者審查 | 減少對既有 CLI 環境的影響 |
| 2026-12-19 | 2A 由 ActivityCoordinator 統一裁決狀態，先驗證各 CLI 能力再整合 | 防止跨頁籤污染，讓異常、備援與狀態規則可獨立驗證 |
| 2026-12-19 | 2A 以同一個 AgentDeck.exe 作為無視窗轉接入口，依各 CLI 選擇設定範圍 | 共用部署版本，避免永久保存每次啟動的憑證 |
| 2026-12-19 | 2B 共用前景判斷、分離通知政策與 Windows 服務 | 防止漏掉最小化期間的結果，並讓去重和取消規則可獨立測試 |
| 2026-12-19 | 2B 以一次性隨機 Tag 取代外露轉換序號，Runtime 採手動初始化 | 同名及重排後仍可定位，通知服務失效時保留終端與 Hook 功能 |
| 2026-12-21 | 2C 分離開啟順序和畫面順序，保存手動收合偏好 | 狀態即時變動時，固定編號、通知定位與重啟還原仍有一致的依據 |
| 2026-12-21 | Codex 畫面推估在 › 上方最多六個非空行辨識計時與中斷提示，遇上一輪輸入或 Worked for 即停止 | 避免 Tip 與工具進度遮住執行訊號，保留等待操作與原生事件優先權 |
| 2026-12-21 | 工作階段採兩行與明確的自動命名選項 | 保留原始編號與通知隱私，釋放終端空間並支援空白還原 |
| 2026-12-21 | 第一行只放名稱與編號，CLI 移到第二行狀態前 | 增加長專案名稱的可見字數，保留 CLI 與狀態的辨識色 |
| 2026-12-21 | 本機交付才取號，測試與正式版共用當日流水號 | 支援提交前交付，維持一般編譯及自動測試不消耗版號 |
| 2026-12-21 | Antigravity 畫面推估須同時看到 > 下方的 esc to cancel 與上方六個非空行內的 Running command... 或 Running command…，計時可省略，遇前一個提示列即停止 | 指令剛啟動尚未顯示秒數時也判為 Working，保留 Waiting 優先權 |
| 2026-12-22 | 終端區攔截右鍵，有選取時複製，成功且選取未變才清除。無選取時透過 term.paste 貼上純文字，保留 CLI 的 Ctrl + V | 非同步操作完成時核對工作階段實例與啟用序號，避免切換或重啟後誤貼或清除新選取。剪貼簿拒絕存取時不變更終端內容 |
| 2026-12-22 | 保留共用 WebView2，切換工作階段時由 WPF 先交接原生焦點，再啟用網頁終端 | 單獨調整輸入框位置或分離 WebView2 都曾重現問題。實機驗證原生焦點交接後，切回工作階段的注音定位恢復正常 |
| 2026-12-23 | Start／Stop 共用選項及 Edit 子選單已實作 | 保留工作目錄和原列，切換 CLI 時維持原執行狀態，中斷程序前先確認 |
| 2026-12-23 | VS Release 實際建置與交付共用流水號，取代僅交付取號的限制 | 支援直接從 IDE 執行並辨識版本，編譯失敗可跳號，避免並行重號 |
| 2026-12-23 | 側欄狀態提示與點擊延遲分組（已實作） | 開啟順序下，背景狀態變更在編號下方顯示同色圓點，切入或回到 Idle 清除。狀態分組下，點擊造成跨組時僅該列保留原分組 3 秒，再按最新狀態歸組。終端、已讀與其他列即時更新 |
| 2026-12-28 | 狀態分組內排序（已實作） | 使用 Status 變更事件序號穩定降冪排序，避免重複回報或延遲歸組計時器改變先後順序 |
| 2026-12-28 | 工作階段預設提權，允許逐列覆寫 | 每次啟動使用獨立的同帳戶管理員程序，讓主視窗和通知維持一般權限。接受每次啟動可能出現 UAC 的成本 |
| 2026-12-29 | 所有 CLI 採用離線 Unicode 11 欄寬規則（已實作） | Unicode 6 將 ✅ 算成一欄。改用兩欄後，連續輸出填滿每列的表格時，下一列仍從第一欄開始 |
| 2026-12-30 | 由系統處理 Caps Lock | xterm.js 5.5.0 會把此鍵當作組字結束。即使事件未標記組字中，也要避免提前送出待確認文字 |
| 2026-12-30 | 擴充 Antigravity 的 Working 判定 | 沿用 12 月 21 日的掃描範圍、取消提示及 Waiting 優先順序。除執行指令外，也辨識以點字旋轉符號開頭、含思考文字且以耗時結尾的進度列，僅依 xterm.js 的 isWrapped 合併進度列的自動換行，避免輸入框可見時誤判 Idle。 |
