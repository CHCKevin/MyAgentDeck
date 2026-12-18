# AgentDeck Phase 1 架構評估

2026-12-18 ｜ 設計審查草案 ｜ 對照 [Phase 1 MVP 規格書](20261218_agentdeck_phase_1_specification.md)

> **建議保留現有技術選型，先驗證 PTY 能否可靠啟動與關閉，再定案 Session 生命週期和輸出流量控制。** 目前專案尚無應用程式碼。本文評估規格中的設計風險，所有新增類別、參數及驗收項目均為提案，尚未實測。

## 1. 決策摘要

原規格以 WPF 呈現側邊欄，所有 Session 共用一個 WebView2，每個 Session 各有一個 xterm.js 實例。這個方向符合「前景專注閱讀、背景持續執行」的需求。主要風險集中在多個 Session 同時運作、重新啟動及關閉時。

| 優先級 | 建議 | 要避免的情境 | 原規格 |
|---|---|---|---|
| P0 | 分離頁籤與 PTY 程序 | Restart 後頁籤消失或重複建立 | §5.3 |
| P0 | 定義狀態轉換與執行代次 | 上一次程序的輸出或退出事件覆蓋新狀態 | §4、§5.3 |
| P0 | 限制待處理輸出量 | 背景大量輸出拖慢前景輸入 | §5.2–5.3 |
| P0 | 集中解析 CLI 指令與參數 | npm 啟動腳本或含空白路徑無法執行 | §6.1 |
| P0 | 設計非同步關閉流程 | 關閉時卡住或殘留子程序 | §6.4 |
| P0 | 限制 WebView2 訊息來源 | 非預期頁面能向終端機送出指令 | §5.2 |
| P1 | 隔離 WebView2 實作、分開儲存使用者設定 | 難以測試或更新時覆蓋使用者設定 | §4、§5.1 |

P0 建議在核心介面定案前處理。P1 可在 MVP 整合階段完成。

## 2. 模組與資料流

保留 C#、.NET 8、WPF、CommunityToolkit.Mvvm、ConPTY、離線 xterm.js 與 WebMessage。先維持一個 WPF 主專案和一個測試專案。

```text
MainWindow / MainViewModel
    ├── ProfileStore                   讀取、驗證啟動設定
    └── SessionManager                 協調新增、切換、重啟、關閉
        ├── CommandResolver            解析實際執行檔與參數
        ├── TerminalSession × N        保存頁籤、狀態與執行代次
        │   └── IPtyProcess            管理該次執行的 ConPTY
        └── ITerminalHost              提供終端機操作介面
            └── WebViewTerminalHost    管理共用 WebView2 與離線資源

輸出  PTY → TerminalOutputPump → TerminalBridge → xterm.js
確認  xterm.js → TerminalBridge → TerminalOutputPump
輸入  xterm.js → TerminalBridge → SessionManager → 對應 PTY
```

ViewModel 只處理 UI 狀態與使用者操作。由 SessionManager 協調其他服務，讓單元測試可替換 IPtyProcess 與 ITerminalHost，無須啟動真實 CLI。

### 建議目錄

```text
src/AgentDeck/
├── Models/              CliProfile、TerminalSession、SessionState、ResolvedCommand
├── Services/
│   ├── Sessions/        SessionManager
│   ├── Processes/       PtyProcess、CommandResolver
│   ├── Terminal/        WebViewTerminalHost、TerminalBridge、TerminalOutputPump
│   └── Profiles/        ProfileStore
├── Views/               MainWindow、NewSessionDialog
├── ViewModels/          MainViewModel、SessionItemViewModel、NewSessionViewModel
├── Resources/           色彩、樣式、主題
├── Assets/terminal/     HTML、JS、CSS、離線套件
└── profiles.default.json
tests/AgentDeck.Tests/
```

## 3. 頁籤、程序與重啟

以使用者在 Codex 頁籤按下 Restart 為例。頁籤保留原有名稱、Profile 與 SessionId。SessionManager 先停止舊程序，再增加執行代次並建立新程序。每次只允許一個啟動或停止操作進行。

| 操作或事件 | 預期狀態 | 畫面與資源處理 |
|---|---|---|
| 新增 | Created → Starting → Running | 等待前端 ready，建立終端機後才送出輸出 |
| 啟動失敗 | Starting → Failed | 顯示原因，提供重試並清除部分建立的資源 |
| 自然結束 | Running → Exited | 保留最後輸出及退出碼，允許重啟 |
| 啟動中關閉 | Starting → Stopping → Exited | 取消啟動，清理已建立的程序後移除頁籤 |
| 執行中重啟 | Running → Stopping → Exited → Starting | 沿用頁籤，阻擋重複啟動 |
| 關閉主視窗 | 所有活動程序進入停止流程 | 等待清理完成再釋放共用 WebView2 |

**隔離舊事件。** 每次執行使用一組 `id` 與 `generation`。輸出、輸入、尺寸、確認訊息及退出事件都要核對代次。例如第 2 次執行已開始，晚到的第 1 次退出事件就不能把頁籤改成 Exited。

**分開記錄 AI 任務狀態。** Claude 等待授權時，程序仍在 Running。Phase 2 再引入 AgentActivity 表達 Working、WaitingForInput、Completed 等狀態。

## 4. 大量輸出與畫面回應

原規格的 16 ms 計時器可以減少傳送次數，但無法得知前端已處理多少資料。依 [xterm.js 流量控制文件](https://xtermjs.org/docs/guides/flowcontrol/)，write 會先將資料排入緩衝區。若長期寫入過快，可能出現輸入延遲或資料遺失。

1. 每個程序使用獨立的 UTF-8 Decoder，跨讀取區塊保留未完成的中文字元。
2. 每個 Session 使用有容量上限的佇列。若用 Channel，需限制單一區塊大小或另計位元組總量。ConcurrentDictionary 本身無法保護內部 StringBuilder 的並行寫入。
3. TerminalOutputPump 每輪依序服務各 Session，限制每次送出的資料量。
4. 前端在 xterm.write 回呼中回傳本批序號。後端依序號核銷該批位元組數，達上限時暫停該 Session 的傳送，佇列滿時讓讀取端等待。
5. 關閉或前端失效時解除等待，避免清理流程永遠等不到確認。正常執行期間避免任意截斷 ANSI 資料。

| 參數 | 起始值 | 依據 |
|---|---|---|
| 批次傳送間隔 | 16 ms | 原規格 |
| Resize 防抖 | 50 ms | 原規格 |
| 每批輸出 | 32–64 KiB | 壓力測試候選值 |
| 每個 Session 未確認輸出上限 | 256 KiB | 壓力測試候選值 |
| 每個 Session 佇列容量 | 1–4 MiB | 壓力測試候選值 |

**需釐清「完整輸出」的保存範圍。** 原規格 §7 要求切回時保留完整輸出。若採用 10,000 行捲動歷史，超過上限的舊內容就無法回看。建議先決定是否要求整場逐字留存，再決定是否需要額外記錄檔。傳輸不漏資料與歷史保存期限應分開驗收。

## 5. Windows 啟動與關閉

### 啟動前解析

CommandResolver 接收 Profile，驗證工作目錄，解析 PATH、PATHEXT 與腳本類型，回傳執行檔、參數陣列及工作目錄。PtyProcess 只執行解析完成的結果。

| 類型 | 建議處理 |
|---|---|
| .exe | 直接啟動並保留參數邊界 |
| .cmd、.bat | 透過 cmd.exe 啟動，獨立測試引號與特殊字元 |
| .ps1 | 使用 PowerShell 的 -File 模式 |
| 找不到指令或目錄 | 顯示有問題的欄位並允許修正 |

### 關閉與清理

停止接受新輸入後，要求程序退出並持續排空輸出。逾時時終止該 Session 的程序樹，再釋放 PTY、背景工作與前端實例。關閉操作應可重複呼叫，避免使用者關閉頁籤的同時程序自行退出而重複釋放資源。

優先驗證 Pty.Net 的套件來源、版本、取消啟動與子程序控制能力。若實測仍留下子程序，再評估 Windows Job Object。用本次啟動的程序識別碼驗收，避免誤判或終止其他終端機的程序。

## 6. WebView2 與設定檔

- **限制頁面來源。** 終端機只載入受信任的 https://app.local/index.html，限制導航與新視窗。接收訊息時檢查來源、類型、Session、代次及尺寸範圍。參考 [Microsoft WebView2 安全指引](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/security)。
- **限制前端權限。** 快捷鍵只能要求開啟新增對話框。程序啟動仍由應用程式控制。Phase 3 的看板使用隔離的瀏覽器控制項，不授予終端機橋接權限。
- **分開預設值與使用者資料。** 建議隨程式提供 profiles.default.json，首次啟動複製至 `%LOCALAPPDATA%\AgentDeck\profiles.json`。解析失敗時保留原檔並提示修正，儲存時採原子替換。此項會改變原規格 §4 的部署方式。

## 7. 建議驗證順序

先完成最小可執行原型，再投入完整 UI。以下清單補充原規格 §7，尚未執行。

- [ ] **套件與程序**　確認 NuGet 套件識別碼、版本與 API，鎖定可還原及編譯的版本。實際啟動 PowerShell、Claude Code、Codex CLI。
- [ ] **生命週期**　測試啟動中關閉、連續 Restart、程序自然退出及主視窗關閉，確認沒有跨代事件與殘留程序。
- [ ] **終端機互動**　驗證繁中輸入法、ANSI 重繪、Shift+Tab、Ctrl+C、Esc、貼上與視窗縮放。
- [ ] **背景負載**　讓兩個背景 Session 持續輸出，在第三個輸入及切換。記錄延遲、記憶體、佇列峰值，核對輸出序號是否連續。
- [ ] **故障情境**　模擬 WebView2 未就緒、確認訊息中斷及頁面異常終止，確認可提示錯誤並正常關閉。
- [ ] **設定與邊界**　測試損毀 JSON、含空白路徑、特殊字元參數及非預期來源訊息。

**範圍維持 Phase 1。** 目前先不導入 Hook Server、看板、Git worktree、資料庫、外掛框架或獨立終端機伺服器。優先用原型確認程序能可靠回收，以及多個 Session 同時輸出時前景仍可操作。
