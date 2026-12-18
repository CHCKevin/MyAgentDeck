# MyAgentDeck
多 AI CLI 統一管理桌面工具

## Phase 1 桌面原型

[修訂規格](docs/ref/20261218_agentdeck_phase_1_specification.md) · [原始架構評估](docs/ref/20261218_agentdeck_phase_1_architecture_review.md)

### 啟動桌面程式

Windows 需支援 ConPTY，並安裝 .NET 8 Desktop Runtime、相容 SDK 與 WebView2 Runtime。首次建置需還原 NuGet 套件。xterm.js、FitAddon 與 WebglAddon 已隨附於 Assets，執行時不需要 Node.js 或 CDN。

```powershell
dotnet run --project src/AgentDeck
```

按 **Ctrl + N** 或 **＋ New CLI**，選擇 PowerShell、Claude Code、Codex CLI、Antigravity CLI 或自訂指令。請先安裝要使用的 CLI。預設工作目錄為 `D:\working\`，可在對話框改成專案目錄。參數使用 JSON 字串陣列，例如 `["-NoLogo"]`。

首次啟動會建立 `%LOCALAPPDATA%\AgentDeck\profiles.json`。每次開啟新增對話框時重讀設定。預設檔位於 [profiles.default.json](src/AgentDeck/profiles.default.json)。啟動前請確認指令與目錄可信。

| 操作 | 快捷鍵 |
|---|---|
| 新增、關閉 | Ctrl + N、Ctrl + W |
| 切換到指定頁籤 | Alt + 1–9 |
| 下一個、上一個 | Ctrl + Tab、Ctrl + Shift + Tab |
| 複製選取內容、貼上 | Ctrl + Shift + C、Ctrl + Shift + V |

### 桌面整合測試

```powershell
dotnet run --project src/AgentDeck -- --smoke
```

測試會短暫開啟視窗，自動驗證三個 PowerShell 頁籤的輸出、切換、重啟、中文往返、縮放及關閉。加上 `--cli` 會另檢查三款 AI CLI 的版本輸出。結果寫在建置輸出目錄的 smoke.log。

### 核心測試

在支援 ConPTY 的 Windows 上安裝 .NET 8 SDK 或相容 SDK、.NET 8 執行階段與 PowerShell 7。首次還原需要 NuGet 連線。在專案根目錄執行以下命令。

```powershell
dotnet build AgentDeck.sln
dotnet run --project tests/AgentDeck.Smoke
```

若 PATH 中已有 Claude Code 與 Codex CLI，可加測兩者的版本命令。測試不提交 AI 任務。

```powershell
dotnet run --project tests/AgentDeck.Smoke -- --cli
```

使用 [Antigravity CLI](https://antigravity.google/docs/getting-started/) 時，可單獨加上 `--agy`，或一起驗證三種 CLI。請先確認 `agy --version` 可執行。

```powershell
dotnet run --project tests/AgentDeck.Smoke -- --cli --agy
```

### 原型驗證紀錄

| 項目 | 2026-12-18 驗證範圍 |
|---|---|
| 套件 | .NET 8 搭配 Porta.Pty 1.0.7。2.x 僅提供 .NET 10 組件。 |
| PowerShell | ConPTY 寫入中文、讀回運算結果、呼叫 Resize、關閉後檢查根程序及測試子程序 PID。 |
| CLI | codex.cmd、claude.exe 與 agy.exe 的 --version 輸出與退出碼。 |
| 生命週期 | 同一頁籤執行兩代，確認各代輸出、自然退出及狀態。 |
| 流量控制 | 使用模擬接收端延遲確認，核對跨區塊中文及 emoji、批次順序。實際 PowerShell 持續輸出期間停止確認，驗證重啟與關閉。 |

仍需人工驗證三款 AI CLI 同時互動、實體鍵盤快捷鍵、中文輸入法組字、高 DPI 縮放與長時間使用。終端機預設保存 10,000 行捲動歷史，關閉頁籤或重啟後不保留。
