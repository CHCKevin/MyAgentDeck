# AgentDeck — 多 AI CLI 統一管理桌面工具規格書（Phase 1 MVP）

> 2026-12-18 修訂版。已採納 [架構評估](20261218_agentdeck_phase_1_architecture_review.md) 的核心改善。本文描述目標，實測進度見 [原型驗證紀錄](../../README.md)。

## 1. 背景與核心需求

### 問題痛點
* 日常工作需同時執行多個不同廠牌的 AI Coding CLI（如 Claude Code、Codex CLI、Antigravity CLI）並搭配本地 Web 看板（`http://127.0.0.1:4173`）。
* 單一螢幕分割多個終端機視窗時，每個視窗可視面積過小，不利閱讀長篇輸出與程式碼 Diff。
* 使用傳統終端機頁籤時，背景頁籤無法即時呈現各 CLI 的執行狀態（執行中、等待確認、已完成），容易漏看卡住的任務。

### 核心目標與設計風格
* **風格參考**：結合 **Claude Squad**（左側高資訊密度垂直清單＋鍵盤優先快速切換）與 **Vibe Kanban**（清晰的任務狀態分群與後續看板視圖）。
* **空間最大化**：主視窗大部分面積固定給單一聚焦終端機使用，透過左側 Sidebar 切換不同工作階段，支援快速新增與關閉。
* **跨 CLI 通用**：不綁定單一廠商，凡可在 Windows 終端機執行的 CLI（Claude、Codex、Antigravity、PowerShell、CMD 等）皆可納入管理。

---

## 2. 整體規劃方向與分階段藍圖

### 技術選型
| 層級 | 選用技術 | 選用理由 |
| :--- | :--- | :--- |
| **桌面框架** | C# / .NET 8 / WPF (`net8.0-windows`) | 原生 Windows 整合度高、記憶體佔用低，後續便於擴充系統通知與工作列提醒。 |
| **MVVM 架構** | `CommunityToolkit.Mvvm` | 簡化 `ObservableObject`、`RelayCommand` 樣板程式碼。 |
| **虛擬終端機 (PTY)** | `Porta.Pty` (Windows ConPTY) | 完整支援 ANSI 色彩、局部重繪、進度條與互動快捷鍵（不可使用 `Process.Start` 重導向 I/O）。 |
| **終端機渲染** | `Microsoft.Web.WebView2` + `xterm.js` | 所有終端機共用**單一 WebView2 實例**，內部以 DOM 切換多個 `xterm.js` 容器，達到保留各頁籤畫面並減少重複初始化。 |
| **前後端通訊** | WebView2 `PostWebMessageAsJson` | 免開本機 WebSocket 埠口、無額外連線與驗證負擔；搭配 16ms 批次輸出與逐批確認避免 UI 卡頓。 |

### 分階段開發路線
* **Phase 1（本次實作目標 — MVP 核心骨架）**：完成 WPF 深色主殼、左側頁籤清單、單一 WebView2 多 `xterm.js` 實例管理、`Porta.Pty` 生命週期與 I/O 雙向橋接、`profiles.json` 快速啟動與鍵盤快捷鍵。
* **Phase 2（狀態監控與通知 — 暫不實作）**：本機 `HttpListener` Hook Server（透過注入環境變數接收 Claude/Codex 精準狀態）、輸出停滯偵測、側邊欄依狀態自動分群（需注意 / 執行中 / 已完成）、Windows Toast 通知與工作列閃爍。
* **Phase 3（看板與工作區整合 — 暫不實作）**：Vibe Kanban 風格三欄總覽模式（顯示各 CLI 最後數行純文字摘要）、內嵌本地 Web 看板頁籤（`127.0.0.1:4173`）、`git worktree` 自動隔離分支。

---

## 3. Phase 1 範圍界定

### 本階段必須完成（In Scope）
1. 啟動後自動載入 `profiles.json` 設定檔（若檔案不存在則自動產生預設範例）。
2. 支援透過「+ New」按鈕或快捷鍵 `Ctrl + N` 從 Profile 選擇（或自訂目錄/指令）開啟新 CLI Session。
3. 左側 Sidebar 顯示所有開啟中的 Session（名稱、CLI 類型標籤、工作目錄摘要、關閉按鈕 `×`），點擊或按 `Alt + 1~9` 秒切頁籤。
4. 右側主舞台完整渲染互動式 `xterm.js` 終端機，完整相容 Claude Code / Codex CLI / Antigravity CLI 的排版、中文顯示、色彩、捲動與快捷鍵（含 `Shift + Tab`、`Ctrl + C`、`Esc`）。
5. 視窗縮放與切換頁籤時，自動重新計算 `cols`/`rows` 並同步通知後端 `IPtyConnection.Resize`。
6. 關閉單一頁籤（`Ctrl + W` 或點 `×`）或關閉主視窗時，確實終止對應 PTY 與子程序，不殘留背景孤兒行程。

### 本階段明確排除（Out of Scope）
* 不實作 Hook Server、ANSI 內容解析狀態機、Toast 通知。
* 不實作 Kanban 三欄看板介面與內嵌網頁頁籤。
* 不實作 Git Branch 偵測或 `git worktree` 操作。

---

## 4. 專案結構與依賴

| 路徑 | 責任 |
|---|---|
| src/AgentDeck.Core | .NET 8 核心。Porta.Pty 固定 1.0.7。封裝 CommandResolver、PtyProcess、TerminalSession、TerminalOutputPump 與後續 SessionManager。 |
| tests/AgentDeck.Smoke | 獨立驗證 Windows ConPTY、關閉、重啟及串流行為。 |
| src/AgentDeck | 預定 WPF 主程式。採 net8.0-windows、CommunityToolkit.Mvvm、Microsoft.Web.WebView2，引用核心專案。 |
| src/AgentDeck/Views、ViewModels | MainWindow、NewSessionDialog 與對應 ViewModel。 |
| src/AgentDeck/Services | ProfileStore、WebViewTerminalHost、TerminalBridge。 |
| src/AgentDeck/Assets/terminal | index.html、terminal.js、terminal.css、vendor 下的離線 xterm.js、FitAddon、WebglAddon 與授權文件。 |

桌面專案須將 Assets 及 profiles.default.json 複製到輸出目錄，固定相依版本。核心專案不得引用 WPF 或 WebView2。

## 5. 核心模組與介面契約

### 5.1 `profiles.json` 格式

首次啟動從 profiles.default.json 初始化 %LOCALAPPDATA%\AgentDeck\profiles.json。更新不得覆蓋使用者設定。驗證必要欄位、目錄與命令，損毀時保留原檔並提示修復。寫入採同目錄暫存檔原子替換。
```json
[
  {
    "name": "PowerShell",
    "cliType": "Shell",
    "workingDir": "D:\\working\\",
    "command": "pwsh.exe",
    "args": ["-NoLogo"],
    "badgeColor": "#64748B"
  },
  {
    "name": "Claude Code (Sample)",
    "cliType": "Claude",
    "workingDir": "D:\\working\\",
    "command": "claude",
    "args": [],
    "badgeColor": "#D97706"
  },
  {
    "name": "Codex CLI (Sample)",
    "cliType": "Codex",
    "workingDir": "D:\\working\\",
    "command": "codex",
    "args": [],
    "badgeColor": "#10B981"
  },
  {
    "name": "Antigravity CLI",
    "cliType": "Antigravity",
    "workingDir": "D:\\working\\",
    "command": "agy",
    "args": [],
    "badgeColor": "#4285F4"
  }
]
```

Antigravity 使用 [Google 官方 CLI](https://antigravity.google/docs/getting-started/) 的 `agy`，不啟動 IDE。首次設定及登入由使用者在終端機內操作。找不到指令時提示檢查 PATH 或指定 agy.exe 完整路徑。Phase 2 另行確認可用的狀態事件，不預設支援其他 CLI 的 Hook。

### 5.2 C# ↔ WebView2 JSON 通訊協定

WebView2 初始化時，應使用 `CoreWebView2.SetVirtualHostNameToFolderMapping("app.local", assetsTerminalPath, CoreWebView2HostResourceAccessKind.Allow)` 載入 `https://app.local/index.html`，確保離線載入本地 JS/CSS 不受 `file://` CORS 限制。

只允許上述入口，阻擋外部導航、子框架與新視窗。驗證訊息來源、型別及欄位。僅接受有效頁籤與當前 generation 的訊息。所有帶 id 的訊息都另帶整數 generation，output 另帶遞增序號 sequence。拒絕尺寸超出 1–1000 的 resize。shortcut 僅允許下列動作，new 只能顯示對話框。未來看板需與終端機隔離。

**C# → JS (`PostWebMessageAsJson`)**
| `type` | 欄位 | 說明 |
| :--- | :--- | :--- |
| `create` | `{ type: "create", id: string }` | 建立對應 `div` 與 `xterm.js` 實例（尚未顯示或依後續 `activate` 顯示）。 |
| `activate` | `{ type: "activate", id: string }` | 隱藏其他終端機容器、顯示指定 `id`、執行 `fitAddon.fit()` 與 `term.focus()`，並回傳最新 `resize`。 |
| `output` | `{ type: "output", id: string, data: string }` | 將 UTF-8 解碼後的終端機輸出寫入指定 `xterm.js` 實例（背景頁籤也持續寫入）。 |
| `dispose` | `{ type: "dispose", id: string }` | 銷毀該 `xterm.js` 實例並移除對應 DOM 節點。 |

**JS → C# (`window.chrome.webview.postMessage`)**
| `type` | 欄位 | 說明 |
| :--- | :--- | :--- |
| `ack` | { type, id, generation, sequence } | xterm.write 回呼後確認，忽略重複或過期的確認。 |
| `ready` | `{ type: "ready" }` | `index.html` 與 `xterm.js` 載入完成，通知 C# 可以開始送出 `create` 指令。 |
| `input` | `{ type: "input", id: string, data: string }` | 使用者在 `xterm.js` 的鍵盤輸入或貼上內容，C# 轉成 UTF-8 bytes 寫入 `IPtyConnection.WriterStream`。 |
| `resize` | `{ type: "resize", id: string, cols: number, rows: number }` | 容器尺寸改變時回傳（需加 50ms debounce），C# 呼叫 `PtyProcess.Resize(cols, rows)`。 |
| `shortcut` | `{ type: "shortcut", action: string, index?: number }` | 轉發被 WebView2 攔截的全域快捷鍵（`new`、`close`、`switch`、`next`、`prev`）。 |

### 5.3 模組契約與狀態轉換

- SessionManager 管理頁籤集合與當前選取項目。WebViewTerminalHost 負責初始化及處理瀏覽器失效。TerminalBridge 驗證、序列化及分派訊息。ViewModel 不直接操作 WebView2。
- TerminalSession 保留頁籤 ID、名稱與設定。啟動依序為 Created → Starting → Running。自然退出時顯示 Exited、退出碼並保留畫面。失敗時顯示 Failed 及重試入口。停止經 Stopping 轉為 Exited。執行期間側邊欄依 xterm 畫面與輸入推估活動，辨識不到時顯示「狀態未明」。原生 Hook 整合延至 Phase 2。
- Restart 先結束舊程序再遞增 generation，建立新 PtyProcess。序列化生命週期操作，重複點擊不重複啟動。關閉可取消尚未完成的啟動。新舊代次不得共用輸出佇列。
- PtyProcess 封裝 ConPTY，透過 StreamReader 進行 UTF-8 串流解碼。每個程序的輸入須循序寫入。自然退出須排空尾端資料。
- TerminalOutputPump 每代獨立使用 64 個區塊的有界佇列，每塊最多 4096 個 UTF-16 碼元。每 16 ms 合併最多 16384 個碼元，避免拆開代理對。每代最多一批等待 ack。佇列滿時暫停讀取，其他頁籤可繼續。取消或前端失效須解除等待並清理讀取工作。
- 切換時保留終端機實例及捲動歷史。歷史上限須經記憶體測試後確認，不預設將終端機內容寫入磁碟。

* **`MainWindow.xaml` 佈局規格**：
  * 深色風格（背景參考 `#0F1117`、側邊欄 `#161922`、選中項 `#232838`、終端機背景 `#0D1117`）。
  * 左側 Sidebar 預設寬度為 `250px`，可用 `GridSplitter` 調整。AgentDeck 右側說明圖示以 Tooltip 顯示快捷鍵，下方為 `[+ New CLI]` 按鈕與 Session 列表。右鍵選單提供 Restart 與 Rename，作用於點選的列。
  * 右側標題列顯示目前 Session 名稱、工作目錄完整路徑、狀態點及 `[×]` 按鈕，下方填滿單一 `WebView2` 控制項。
  * 正常關閉主視窗時將保留的頁籤依序寫入 `%LOCALAPPDATA%\AgentDeck\sessions.json`。下次只載入名稱與啟動設定，選取時不啟動程序。使用者按 Restart 後才解析指令並啟動。Rename 只更新該頁籤的名稱。已關閉頁籤、終端機輸出與程序狀態不保存。

---

## 6. Windows 平台關鍵避坑指引

1. **Windows `.cmd` / npm Shim 啟動相容性**
   * 透過 npm 或全域安裝的 `claude`、`codex` 在 Windows 上常是 `.cmd` 或 `.ps1` 腳本，`Porta.Pty` 底層呼叫 `CreateProcess` 直接傳入 `"claude"` 可能會找不到執行檔。
   * CommandResolver 先驗證工作目錄，依 PATH、PATHEXT 尋找受支援檔案。exe 直接執行，ps1 使用 pwsh -NoProfile -File，cmd/bat 使用系統 cmd.exe /d /v:off /s /c。逐參數處理引號，拒絕無法可靠轉義的批次參數。不可直接拼接未驗證的使用者輸入。
2. **WebView2 吃掉快捷鍵問題**
   * 當焦點在 `xterm.js` 內時，WPF 層的 `KeyBindings` 不會觸發。
   * **建議做法**：在 `xterm.js` 使用 `term.attachCustomKeyEventHandler(ev => ...)`：
     * 攔截 `Ctrl+N`、`Ctrl+W`、`Alt+1`~`Alt+9`、`Ctrl+Tab`、`Ctrl+Shift+Tab`，呼叫 `postMessage({ type: "shortcut", ... })` 並回傳 `false`。
     * 支援 `Ctrl+Shift+C`（有選取文字時複製）與 `Ctrl+Shift+V`（貼上）。
     * **切勿攔截** `Ctrl+C`（無選取時需送中斷訊號給 CLI）、`Shift+Tab`（Claude Code 切換模式用）、`Esc`、`Ctrl+R` 等終端機原生按鍵。
3. **終端機字型與中文渲染**
   * `xterm.js` 預設字型應設定為 `'Cascadia Mono', 'JetBrains Mono', 'Consolas', 'Microsoft JhengHei UI', monospace`，確保盒狀繪圖字元與繁體中文對齊不破版。
   * 若 `WebglAddon` 在某些顯卡或遠端桌面環境拋錯，需以 `try/catch` 自動降級回預設 Canvas/DOM 渲染。
4. **關閉時徹底清除子行程**
   * MainWindow.Closing 等待所有 Session 非同步清理後才釋放 WebView2。停止接受輸入、解除 ack 等待、嘗試中斷程序，逾時時終止所屬程序樹。以本次 PID 驗證清理，禁止按名稱終止其他程序。

---

## 7. Phase 1 驗收標準（Definition of Done）

* [ ] 執行 `dotnet build` 與 `dotnet run --project src/AgentDeck` 無錯誤，視窗正常以深色主題開啟且 WebView2 載入成功（離線可用，不依賴外部 CDN）。
* [ ] 可同時開啟至少 3 個不同 Session（例如 Claude Code + Codex CLI + Antigravity CLI），互動、輸入中文、色彩與 `Shift+Tab` 皆正常。
* [ ] 點擊左側清單或按 `Alt + 1~3` 切換頁籤為即時切換，背景頁籤持續運作且切回時保留完整輸出內容。
* [ ] 拖拉調整主視窗大小或側邊欄寬度時，終端機自動重排且無文字錯位。
* [ ] 關閉單一頁籤與關閉主視窗後，工作管理員中無殘留的 `conhost` / CLI 子行程。
* [ ] 啟動中關閉、快速重啟、晚到的舊代次事件均不污染新頁籤。
* [ ] 兩個頁籤持續輸出時第三個仍可操作。記錄延遲及記憶體，驗證輸出順序、尾端資料及前端停止確認時的關閉流程。
* [ ] 損毀設定、無效命令及 WebView2 失效均有可理解的提示。拒絕非預期來源及無效訊息。
