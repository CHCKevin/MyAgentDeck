# MyAgentDeck <img src="src/AgentDeck/AgentDeck.ico" width="60" alt="系統截圖">
多 AI CLI 統一管理桌面工具

## AgentDeck 桌面原型

[專案架構](docs/architecture.md) · [CLI 能力表](docs/phase-2a-capabilities.md)

### 本機交付版本

使用 PowerShell 7.2 以上在專案根目錄執行下列其中一個指令。第一次交付測試版以 `version` 為代號，後續依功能更換代號。

```powershell
pwsh -File scripts/Build-AgentDeck.ps1 -TestCode version
pwsh -File scripts/Build-AgentDeck.ps1 -Release
```

測試版例如 `v26355.01-test`，執行檔位於 `src/AgentDeck/bin/test-version/26355.01/AgentDeck.exe`。同日下一次若交付正式版，則為 `v26355.02`，位於 `src/AgentDeck/bin/Release/26355.02/AgentDeck.exe`。請保留整個版本目錄，執行時需要其中的相依檔案。

側欄底部顯示版本號。Windows 檔案內容的產品版本省略 v，檔案版本使用數字，例如 `26.355.1.0`。一般編譯顯示 `dev`，不取號。取號測試可用 `pwsh -File tests/version.Tests.ps1`，測試不讀寫正式紀錄。

同一台電腦、同一 Windows 帳戶的各分支共用 `%LOCALAPPDATA%\AgentDeck\version.json`。台灣日期換日後從 01 開始。若另一個交付正在執行，請等它完成再試；若紀錄損毀、日期倒退或目錄已存在，請先核對現有版本，避免重複使用版號。

### 啟動桌面程式

Windows 需支援 ConPTY，並安裝 .NET 8 Desktop Runtime、相容 SDK 與 WebView2 Runtime。首次建置需還原 NuGet 套件。xterm.js、FitAddon 與 WebglAddon 已隨附於 Assets，執行時不需要 Node.js 或 CDN。

```powershell
dotnet run --project src/AgentDeck
```

按 **Ctrl + N** 或 **＋ New CLI**，選擇 PowerShell、Claude Code、Codex CLI、Antigravity CLI 或自訂指令。請先安裝要使用的 CLI。預設工作目錄為 `D:\working\`，可在對話框改成專案目錄。參數使用 JSON 字串陣列，例如 `["-NoLogo"]`。

### 工作階段權限

請以一般權限開啟 AgentDeck.exe。若主程式已提權，啟動一般工作階段時會提示重新開啟。新工作階段預設以系統管理員身分執行，舊紀錄未指定權限時沿用全域預設。可在齒輪 →「一般」更改預設，或在新增時取消勾選。既有工作階段請先停止，再用右鍵選單調整權限。執行中的管理員終端會顯示盾牌。

啟動、重新啟動或切換正在執行的 CLI 時可能出現 Windows UAC。只支援目前帳戶提權。取消後可再按 Start，或改用一般權限。若切換時已停止原 CLI，取消不會恢復原程序。還原清單和切換頁籤不會要求提權。

管理員終端中的 AI、建置腳本與安裝工具都可能變更系統。請先確認專案、指令和 Hooks 可信。處理陌生專案時建議取消勾選。

### 啟動範本與工作目錄

首次啟動會建立 `%LOCALAPPDATA%\AgentDeck\profiles.json`。每次開啟新增對話框時重讀設定。預設檔位於 [profiles.default.json](src/AgentDeck/profiles.default.json)。啟動前請確認指令與目錄可信。

在「工作目錄」輸入 `D:\worki`，或使用預設 Profile 時直接輸入 `worki`，即可看到符合的本機資料夾。按 ↑／↓ 選取，再按 Tab 或 Enter 補完，也可直接點選。補完後可繼續輸入下一層。Esc 收起清單，沒有符合項目時 Tab 會移到下一欄。

### 深色介面與工作階段名稱

側欄第一行顯示編號與專案名稱，例如工作目錄為 `D:\working\Utility\` 時顯示 **Utility**。新增時可填入自訂名稱，或按右鍵選 Rename 改為 **Review**。清空名稱或只填空格後儲存，即可恢復目錄名稱。此選擇會隨工作階段保存。

第二行分色顯示 CLI 與狀態，例如 **Codex · Working**。將滑鼠移到該列可查看完整名稱、工作目錄與可用的來源和時間。使用側欄的 × 或 Ctrl + W 關閉工作階段。

### 工作階段狀態

側邊欄以原生 Hooks 與終端機畫面判斷活動。Working 表示工作中，Waiting 表示需要操作。背景本輪完成會顯示 Completed，切回後轉為 Idle。Failed 與 Interrupted 保留至下一輪。≈ 表示推估，滑鼠移到狀態可看來源與時間。程序退出則顯示 Exited 與退出碼。

### 側欄分組

首次依開啟順序顯示。按側欄「狀態分組」後，工作階段會依狀態即時移入「需要注意」、「執行中」、「已完成」、「待命」或「未啟動／已結束」。每組內維持原順序，空組自動隱藏。按「依開啟順序」可切回一般清單。

點群組標題可收合或展開。重新啟動會沿用上次的模式及手動收合偏好。新進入 Waiting 或 Failed 會自動展開「需要注意」。分組移動不改變編號，關閉工作階段仍會重新編號。

Alt + 1–9 或點通知可展開並定位目標。Ctrl + Tab 與 Ctrl + Shift + Tab 依畫面順序循環，只切換未收合的工作階段。全部收合時保留目前選取。

### 工作階段通知

點選齒輪 →「通知」可關閉所有提醒，或分別設定 Windows 通知、工作列閃爍與五種事件。預設提醒等待操作、完成與失敗。中斷和程序退出需自行開啟。偏好自動保存至 `%LOCALAPPDATA%\AgentDeck\settings.json`。

視窗失焦、最小化或正在查看其他列時才提醒。推估事件持續 3 秒才會通知。通知上的編號是發送當下的位置，點擊時會查找原工作階段。名稱會出現在通知中心，請避免使用敏感資訊。

建置目標為 Windows 10 版本 2004（19041）以上。Toast 需要 Windows App Runtime 1.8 及一般使用者權限。無法註冊時可在通知頁查看原因，工作列提醒仍依偏好運作。

### Hooks 設定

點選標題旁的齒輪查看診斷。請先選定一個固定的建置位置。設定中的轉接命令會引用當前 AgentDeck.exe，移動或刪除前應先從原位置預覽並移除整合。

- Claude 直接啟動 claude.exe 時預設加上本次專用的 --settings，已有同名參數則保留原設定。可從齒輪停用。
- Codex、Antigravity 需分別預覽並同意安裝。請檢查路徑及命令，確認其他工具設定均保留。套用後先 Stop 再 Start，再依 CLI 提示完成信任確認。暫不啟用時仍能使用畫面推估。
- 套用會保留上一版備份（同目錄的 .agentdeck-backup 及相關標記）。備份和預覽可能含原有敏感設定，請勿分享。停用會撤銷接收資格，移除與還原則須另行確認。
- Connected 表示已收到事件。個別事件仍可能不支援。若本機 HTTP 被阻擋，請查看診斷；不需要開放外部網路或停用防護。

[架構與驗證範圍](docs/architecture.md) · [各 CLI 能力](docs/phase-2a-capabilities.md)

### 還原工作階段

在左側工作階段按右鍵，可操作該列。

- **Stop / Start** 依程序是否執行顯示。Stop 確認後中斷目前工作並保留畫面。Start 會用目前設定開啟新的終端。
- **Edit** 可在同一工作目錄切換 Claude Code、Codex CLI 或 Antigravity CLI，沿用名稱及編號。執行中須確認，切換後會清空畫面並啟動新 CLI。已停止時只儲存設定。不同 CLI 不會共用對話歷史。
- **Rename** 修改顯示名稱，不影響其他頁籤或預設範本。滑鼠移到 AgentDeck 右方的說明圖示可查看快捷鍵。

正常關閉主視窗時，仍在清單中的工作階段會依序儲存到 `%LOCALAPPDATA%\AgentDeck\sessions.json`。下次啟動只還原清單，點選「未啟動」的頁籤不會執行指令。選 Start 會建立新程序，先前的終端機輸出及 CLI 對話不會還原。

紀錄包含名稱、工作目錄、指令及參數，使用本機純文字 JSON 儲存。請避免在參數中放入密碼或金鑰。要移除紀錄，請先關閉該頁籤，再正常關閉主視窗。

| 操作 | 快捷鍵 |
|---|---|
| 新增、關閉 | Ctrl + N、Ctrl + W |
| 切換到指定頁籤 | Alt + 1–9 |
| 下一個、上一個 | Ctrl + Tab、Ctrl + Shift + Tab |
| 複製選取內容、貼上 | Ctrl + Shift + C、Ctrl + Shift + V |

在終端機內選取文字後按右鍵即可複製，複製成功後會取消選取。沒有選取文字時，按右鍵會貼上純文字。Ctrl + V 保留給各 CLI 處理。

### 桌面整合測試

```powershell
dotnet run --project src/AgentDeck -- --smoke
```

測試會短暫開啟視窗，自動驗證三個 PowerShell 頁籤的輸出、切換、重啟、中文往返、縮放及關閉。加上 `--cli` 會另檢查三款 AI CLI 的版本輸出。結果寫在建置輸出目錄的 smoke.log。

桌面測試請從一般權限啟動。測試固定使用一般權限，避免觸發 UAC。可用 `dotnet run --project tests/AgentDeck.Smoke -- --elevation` 單獨測試模擬拒絕、重試、斷線和管道驗證。

實機驗收時請從一般權限的 AgentDeck.exe 分別開啟勾選及未勾選管理員權限的 PowerShell，執行下列唯讀檢查。管理員頁籤應回傳 True 並顯示盾牌，一般頁籤應回傳 False。另開一列取消 UAC，確認不會啟動 CLI，再按 Start 重試。

```powershell
([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
```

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
