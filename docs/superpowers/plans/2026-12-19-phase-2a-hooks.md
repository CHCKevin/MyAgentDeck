# AgentDeck Phase 2A Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 讓同時運行的 CLI 各自回報活動，事件不可用時明示推估，保留既有使用者設定。

**Architecture:** 一個本機 HTTP 入口依每代憑證分派經過篩選的訊號。核心狀態機獨立於 WPF，設定變更只由使用者核准的操作觸發。

**Tech Stack:** .NET 8、WPF、Porta.Pty、System.Text.Json、Windows 本機 HTTP、現有 Smoke 測試。

---

依據 [核准規格](../specs/2026-12-19-phase-2a-hook-activity-design.md) 與 [架構](../../architecture.md)。在專案根目錄執行。每段先新增測試，執行確認缺少行為，再實作、重跑、更新 [交接](../../../handoff.md)。變更集中在目前功能分支，排除 .superpowers/。

### 1. 能力與限制（A01、A09）

- [x] 執行 `claude --version; codex.cmd --version; agy --version` 及各自的 `--help`，對照官方事件與實際可用的 CLI 參數。
- [x] 寫入 docs/phase-2a-capabilities.md，分列設定範圍、主輪次識別、授權、結束事件、不可判斷的情境及逾時預算。僅測無付費、無使用者設定變更的入口。

### 2. 狀態機（A02–A05）

- [x] 在 tests/AgentDeck.Smoke/HookChecks.cs 加入事件重播測試，由 Program.cs 呼叫。執行 `dotnet run --project tests/AgentDeck.Smoke --no-restore`，先確認缺少 ActivityCoordinator。
- [x] 新增 src/AgentDeck.Core/ActivityCoordinator.cs。每代一個協調器，記錄來源、開始與結束時間、未讀及輪次。確認以下事件序列。
```text
Start → Waiting → 畫面 Working → Waiting（維持）→ Resume → Stop → Completed → Viewed → Idle
Start → Failed → Viewed → Failed → Start → Interrupted → 畫面 Idle → Interrupted
```
- [x] 重跑核心測試，確認舊輪次、重送及無法歸屬的 Stop 不更新結果。

### 3. 本機接收與代次（A02、A07、A08）

- [x] 在 HookChecks.cs 驗證兩枚有效憑證、失效憑證、錯誤結構、過大內容及離線返回。先執行核心測試確認缺少接收器。
- [x] 新增 src/AgentDeck.Core/HookServer.cs。僅接受 loopback POST，隨機連接埠，使用 Authorization Bearer，以 SessionKey 綁定 CLI。限制請求與排隊量，撤銷後再核對待處理事件。重跑測試，確認只分派到目標。
- [x] 在 CommandResolver.cs、PtyProcess.cs、TerminalSession.cs 增加每次啟動的環境供應，測試不修改宿主環境且重啟換代。

### 4. 三款轉接器（A01、A08、A09）

- [x] 使用合成輸入測試三款事件格式、子代理及未知事件，驗證序列化後不含合成敏感字串。
- [x] 新增 src/AgentDeck.Core/HookAdapter.cs 與 src/AgentDeck/App.xaml.cs 的轉接入口。從 stdin 讀取受限資料，只傳列舉與去識別化 ID。缺少啟動環境即返回，禁止轉址與代理，逾時時正常結束。重跑核心測試。
```text
CLI stdin → 白名單事件 → POST /activity → 驗證 Token → 依 SessionKey 發布
```

### 5. 設定（A06、A09）

- [x] 在暫存資料夾測試新增、拒絕、預覽後外部變更、保留其他工具、移除與還原。
- [x] 新增 src/AgentDeck.Core/HookConfigManager.cs，預覽封裝原始內容指紋與目標差異。保存原始位元組後以同目錄暫存檔原子替換。無法保證安全時拒絕寫入，重跑核心測試。

### 6. WPF（A01、A03、A05、A06）

- [x] 調整 src/AgentDeck/MainWindow.xaml.cs 內 CheckActivityAsync，先驗證備援有 ≈，原生等待狀態優先，重啟與關閉撤銷憑證。
- [x] 串接 MainWindow.xaml、SessionManager.cs、TerminalBridge.cs 與 Hooks 設定視窗。顯示來源、時間、診斷與設定預覽。以使用者操作觸發寫檔，測試一律隔離。
- [x] 執行 `dotnet build AgentDeck.sln -c Release --no-restore`，應無警告。執行 `dotnet run -c Release --no-build --project src/AgentDeck -- --smoke`，核對本次 smoke.log 為 PASS。

### 7. 整合與交接（A01–A09）

- [x] 執行 `dotnet run -c Release --no-build --project tests/AgentDeck.Smoke -- --cli --agy`，核對各項 PASS。以 `--smoke --cli` 補測桌面。將合成案例與真實 CLI 驗證分開記載。
- [x] 更新 README.md、docs/architecture.md、handoff.md。執行 `git diff --check` 與 `git status -sb`。保留現有功能分支，不推送或合併。
