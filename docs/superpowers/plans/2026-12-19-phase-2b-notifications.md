# AgentDeck Phase 2B Notifications Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 在 Windows 提醒使用者尚未查看的 Session 事件，保留原本的 Hooks 操作。

**Architecture:** Core 負責規則、事件身分與偏好，WPF 負責 Windows 服務及前景判斷。每個狀態轉換以不透明識別碼定位，與頁籤排列分離。

**Tech Stack:** C#、.NET 8、WPF、Windows App SDK、FlashWindowEx、System.Text.Json。

---

基準 `c4ddaa1`。[設計規格](../specs/2026-12-19-phase-2b-notifications-design.md) B01–B10。每段完成後更新 [handoff.md](../../../handoff.md)。測試路徑以方案根目錄為準。

### 1. 未封裝 Windows PoC（B05、B08、B09）

- [x] 在 src/AgentDeck/AgentDeck.csproj 及 App.xaml.cs 隔離一般入口、--agentdeck-hook、Toast 啟動，先測 SDK 參考與還原，再確認缺少 Runtime 時能退回原介面。避免自動 bootstrap 影響轉接入口。
- [x] 在 src/AgentDeck/WindowsToastService.cs 先訂閱 NotificationInvoked 再 Register。以獨立測試通知驗證顯示、Tag/Group 清除、解除註冊，不能實測的前景行為分開記錄。
- [x] 執行 `dotnet build AgentDeck.sln -c Release`。預期可載入 Windows API，Hook 路徑不建立主視窗。

### 2. 偏好與保存（B01、B10）

- [x] 在 tests/AgentDeck.Smoke/NotificationChecks.cs 新增暫存檔測試並由 Program.cs 的 --notifications 執行。先驗證型別不存在，再新增 src/AgentDeck.Core/NotificationSettings.cs。
- [x] 讀取 notifications 區段，缺項沿用預設。保留其他區段，以同目錄暫存檔替換。錯誤時拒絕覆寫。
- [x] 執行 `dotnet run --project tests/AgentDeck.Smoke -- --notifications`，確認以下斷言成立。
```csharp
var defaults = new NotificationSettings();
if (!defaults.Waiting || !defaults.Completed || !defaults.Failed || defaults.Exited || defaults.Interrupted)
    throw new Exception("Unexpected notification defaults");
```

### 3. 通知規則與登記（B02–B07）

- [x] 在 NotificationChecks.cs 以可控時間重播下列序列，先確認缺少協調器。
- [x] 在 src/AgentDeck.Core/NotificationCoordinator.cs 實作政策、登記與觸發。每個 SessionKey 只保留目前狀態及一次性識別碼。檢查時間由呼叫者注入，同一事件升級來源時沿用識別碼。
```text
Waiting≈ → 2999 ms 無通知 → 3000 ms 一次 → 同狀態不重送
Waiting≈ → 原生 Waiting 立即一次 → 離開 → 再次 Waiting 可再提醒
兩列同名 → 重新編號 → 點原通知仍選原列 → Restart 後點擊失效
```
- [x] 執行 --notifications，確認取消、兩通道、已讀、停用與重啟都不補發過期事件。

### 4. Windows 通知服務（B05–B09）

- [x] 在 src/AgentDeck/WindowsToastService.cs、TaskbarFlashService.cs 加入精確清理、閃爍停止、錯誤診斷。只傳送顯示欄位和不透明識別碼。異常退出只清理已失效的實例。
- [x] 在 src/AgentDeck/MainWindow.xaml.cs 及通知 partial 串接選取、最小化、失焦、重新啟動及關閉事件。驗證失效 Toast 不啟動新視窗或 CLI。
- [x] 執行 Release 建置及桌面測試，失敗的管道不影響其他管道。

### 5. UI 與狀態來源（B01、B02、B05）

- [x] 修改 src/AgentDeck/SessionManager.cs、TerminalBridge.cs、HookSettingsViewModel.cs 共用前景判斷。修改 MainWindow.xaml 加入 #1 起算編號，移除後重排。
- [x] 修改 src/AgentDeck/HookSettingsDialog.xaml 與 .xaml.cs，保留 Hooks 頁，新增總開關、兩管道、五事件及診斷。驗證關閉總開關後偏好仍保留。
- [x] 以測試設定目錄執行 `dotnet run -c Release --project src/AgentDeck -- --smoke --cli`，確認既有 Hooks、目錄補完及輸出測試通過。

### 6. 驗收與交接

- [x] 執行 Debug、Release 方案建置及 `dotnet run -c Release --project tests/AgentDeck.Smoke -- --cli --agy`，核對完整結果。
- [x] README.md、docs/architecture.md、handoff.md 記錄部署方式、測試證據與未驗收事項，核對相對連結與 git diff --check。不推送或合併。
