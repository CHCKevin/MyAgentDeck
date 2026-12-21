# AgentDeck 開發交接

## 目前接手點 · 本機交付版本

2026-12-21 使用者指定第一次在 feature/dark-theme-session-layout（7c4c039）直接實作。見[規格](docs/superpowers/specs/2026-12-21-local-version-management-design.md)與[計畫](docs/superpowers/plans/2026-12-21-local-version-management.md)。進度見檔末，勿把本機版號紀錄加入 Git。

## 深色介面與工作階段清單

2026-12-21 從 6b0d308 建立 feature/dark-theme-session-layout。使用者核准[設計](docs/superpowers/specs/2026-12-21-dark-theme-session-layout-design.md)，直接依[計畫](docs/superpowers/plans/2026-12-21-dark-theme-session-layout.md)開發。測試輸出限 bin/test-dark-ui/，進度見檔末。

## Phase 2C 開發紀錄

2026-12-21 PR #4 已合併。從最新 develop 的 8e442ae 建立 feature/phase-2c-session-grouping。已確認[分組規格](docs/superpowers/specs/2026-12-21-phase-2c-session-grouping-design.md)及直接開發，依[計畫](docs/superpowers/plans/2026-12-21-phase-2c-session-grouping.md)執行。最新進度見檔末。已授權獨立送審 2C。

## Codex 狀態修正（2026-12-21）

2C 已合併 [PR #5](https://github.com/CHCKevin/MyAgentDeck/pull/5)。fix/codex-activity-detection 從 develop 的 8e442ae 分出。截圖中 Tip 隔開 Working 與輸入框，原本只檢查上一行而誤報 Idle。新增有範圍限制的計時狀態辨識，重測指令為 `node --test tests/terminal/activity.test.cjs`。截圖保留本機，無須納入 Git。使用者已確認修正版狀態正確，分支已同步至 bb1a210。

## 2026-12-21 分支流程決議

採用 [AGENTS.md](AGENTS.md) 的依序合併流程。2A 實際分支為 `feature/phase-2a-architecture`，末端為 `4117b41`。先將 2A 合併至 `develop`。現有 2B 已提前分支，保留其設計提交與未提交成果，待測試確認並提交後同步最新 `develop`，確認 PR 差異只含 2B。2B 合併後才從更新的 `develop` 開 2C。

2026-12-19 · 分支 `feature/phase-2b-notifications`，從 Phase 2A 的 `4117b41` 分出。建立時本機 develop 尚未包含 2A。先讀 [AGENTS.md](AGENTS.md)、[架構](docs/architecture.md) 與 [Phase 2B 設計規格](docs/superpowers/specs/2026-12-19-phase-2b-notifications-design.md)。

## Phase 2B 歷史紀錄與人工驗收項目

已依[設計](docs/superpowers/specs/2026-12-19-phase-2b-notifications-design.md)及[實作計畫](docs/superpowers/plans/2026-12-19-phase-2b-notifications.md)完成六段開發。測試結果見本檔末尾。

下一步請用一般使用者執行 Release，依 B01–B10 補驗實際桌面互動。測試兩個同名工作階段、重新編號後點擊、最小化還原、跨實例與過期點擊、前景工作列閃爍及兩列分別清除。另驗缺 Runtime、系統通知關閉、系統管理員執行與異常終止後清理。自動測試的轉送由程式模擬，未確認真實滑鼠點擊、橫幅可見性及 Windows 是否允許取得前景。

每完成一段更新本檔。接手時執行 `git status -sb` 與 `git diff`，保留工作區未提交的成果。不得加入 .superpowers/、使用者設定及憑證。已授權推送 2B 並送 PR，尚未授權合併 2B。修改實際 CLI 設定前仍須取得同意。

## Phase 2A 歷史紀錄

[2A 規格](docs/superpowers/specs/2026-12-19-phase-2a-hook-activity-design.md) · [2A 實作計畫](docs/superpowers/plans/2026-12-19-phase-2a-hooks.md)

- 計畫已建立。下一步為 2A-1，核對三款 CLI 的版本與設定能力。
- 2A-1　已查版本和 --help，見 docs/phase-2a-capabilities.md。真實互動未測。下一步核心狀態測試。
- 2A-2　ActivityCoordinator 核心重播通過。dotnet run -c Release --project tests/AgentDeck.Smoke -- --hooks。下一步接收端與代次隔離。
- 2A-3　127.0.0.1 接收、拒絕過期憑證及 PTY 兩代獨立環境 PASS。沙箱內 HttpListener.Start 回報 Windows 錯誤 6，請在一般 Windows 使用者環境重跑上述 --hooks。下一步事件過濾與離線測試。
- 2A-4　三款事件解析與敏感欄位過濾、離線回傳 PASS，單次離線實測 508 ms（不含 CLR）。尚待桌面轉接程式端對端。下一步設定預覽與衝突保護。
- 2A-5　設定合併、使用者修改後拒絕套用、移除與還原暫存測試 PASS。未變更實際設定。接續 WPF 與端對端驗證。
- 2A-6　WPF 齒輪、來源標記、代次環境已串接。Release 建置與 --smoke --cli 首輪 PASS。下一步測實際 exe 標準輸入至頁籤，並複核設定保護和狀態衝突。
- 2A-7　自動驗證完成。兩種組態建置零警告零錯誤。離線 504 ms，滿載回應 503，核心與桌面 --smoke --cli 最後一輪 PASS。以下記載真人驗收缺口。

## 交接點：Phase 2A 測試回報與 Phase 2B 規劃

2026-12-19 · 使用者回報 Phase 2A 測試 OK，同意保留此階段成果並繼續。程式基準為 `2bc23cd`。回報未逐項列出 CLI 或案例，下方驗收表保留各項證據與可補測的情境。

側邊欄分群保留到 2C。

先核對 `git log -3 --oneline`、[版本與能力](docs/phase-2a-capabilities.md) 和規格第 8 節。已核准的範圍內可繼續驗證，新增設計仍須依 AGENTS.md 討論。本次沒有修改使用者的 Claude、Codex 或 Antigravity 設定，也沒有發送付費任務。

### 重跑驗證（一般 Windows PowerShell）

```powershell
dotnet build AgentDeck.sln -c Debug
dotnet build AgentDeck.sln -c Release
dotnet run -c Release --no-build --project tests/AgentDeck.Smoke -- --cli --agy
dotnet run -c Release --no-build --project src/AgentDeck -- --smoke --cli
Get-Content src/AgentDeck/bin/Release/net8.0-windows/smoke.log
```

核心輸出需包含 PASS hooks 與各 CLI 的 PASS，桌面最後一行需為本次產生的 PASS。測試使用暫存 JSON 及合成事件。沙箱內若 HttpListener.Start 報錯 6，改在有權啟動 loopback 的一般 Windows 環境執行。不要以關閉防護或自動信任 Hooks 解決問題。

| 驗收 | 已有證據 | 下一步 |
|---|---|---|
| A01、A09 | 三款版本查詢、三款合成解析、實際 exe 接收 Codex 格式假資料經 HTTP 傳到 WPF；還原未啟動 | 在授權的隔離帳號依序測 Claude、Codex、Antigravity 真實送出、等待、恢復及結束。另開外部 CLI 確認不回傳。 |
| A02–A05 | 狀態序列、兩枚憑證、撤銷、重啟換代、主從訊號與已讀測試 | 以兩個同款 CLI 同時工作，驗證交錯事件、取消、工具重試及無 turn_id 的晚到事件。 |
| A06 | 隔離設定合併、移除、還原、原檔損毀與衝突測試 | 在設定頁逐一核對命令、信任流程。需修改真實設定時，先取得使用者對路徑及差異的同意。 |
| A07、A08 | 無效憑證、未知欄位、不同來源、4 KiB 上限、佇列滿載、離線、敏感欄位篩選 | 測真實 CLI 在 AgentDeck 異常退出時的冷啟動延遲、長時間負載及資料流。只記錄事件類型與結果。 |

### 已知風險

- 限定目前已觀察到的事件格式。沒有可靠輪次 ID 時，無法保證隔離同代的延遲事件。無足夠訊號時應保留 ≈ 或 Unknown。
- Codex 和 Antigravity 的設定會綁定當下建置目錄的 AgentDeck.exe。請使用固定位置，移動前先移除整合。Antigravity 共用伺服器是否繼承正確的環境仍需實測。
- CLI 與子程序可見本次憑證，勿將環境傾印寫入附件。備份包含原始設定，禁止提交。未完成實機驗收前不要將 2A 標示為正式完成。

## Phase 2B 進度

- 2B-0　計畫已建立。Windows 一般使用者環境有 Runtime 1.8，開發沙箱只見 CBS。下一步驗證通知套件。
- 2B-1　Release 建置通過。Runtime 1.8 靜默通知探針 present=True、removed=True。實際點擊及缺 Runtime 情境待驗。
- 2B-2　NotificationStore 暫存目錄測試通過，保留其他區段及損毀原檔。
- 2B-3　可控時鐘驗證 2999/3000 ms、來源升級、同名定位、重入、查看、總開關與兩管道清理通過。
- 2B-4　Release 桌面 smoke PASS。靜默通知實測送出與清理，模擬識別碼轉送 routed=True。實際滑鼠點擊、視窗前景及閃爍待人工驗收。
- 2B-5　通知設定、側欄編號、Hooks 與推估共用前景判斷已接上。桌面 smoke PASS，確認總開關連動、Hooks 頁及關閉後重編。
- 2B-6　Debug、Release 建置皆 0 警告 0 錯誤。Release --smoke --cli PASS，包含模擬失焦、已讀取消、合成 Hook 內容檢查與 Locate。核心 --cli --agy 全部通過（含通知、Hooks、pwsh、agy、codex、claude、重啟、背壓與 Unicode、EOF、關閉）。--toast-probe 回報 routed=True、present=True、removed=True。
2026-12-21 已推送 2A 並建立 [PR #3](https://github.com/CHCKevin/MyAgentDeck/pull/3)，已合併至 develop（6934a8b）。2B 以此版本為基準獨立送審，Release 建置及 --notifications 重測通過。
- 2C-1　分類、缺檔預設、通知和側欄偏好交錯寫入、損毀設定保護通過 --grouping。
- 2C-2　側欄分組、收合、偏好、Alt 定位、Ctrl 循環與通知定位接線完成，Release 建置 0 警告 0 錯誤。
- 2C-3　Debug、Release 皆 0 警告 0 錯誤。Release --smoke --cli PASS（群組按鈕、收合、正反切換、同名編號、已讀移組、模擬通知定位、Hooks 與三款 CLI）。核心 --cli --agy 全數通過。README 與架構已更新。下一步人工檢視窄側欄、實際 Toast 點擊、重啟後偏好及終端輸入焦點。Codex 畫面推估誤判另開修正分支。
- Dark UI 1　Profile 新增可選 useDirectoryName，保留舊自訂名稱。兩行顯示與空白重設已建置。
- Dark UI 2　深色視窗、選單、捲軸及兩行側欄已完成。檢視 WPF 渲染與窄側欄長名稱，選取列各狀態最低對比 5.35:1。
- Dark UI 3　Release test-dark-ui 建置 0 警告、0 錯誤。WPF --smoke --cli PASS，驗證舊名稱、留白重設、重載、下拉選單、停用樣式、分組與終端操作。核心 --cli --agy 及 5 個終端測試通過。待人工核對 OS 標題列及不同 DPI。本次提交包含 AGENTS.md 測試目錄規則，原始截圖保留於本機。
- Dark UI 4　依使用者確認調整第一行為專案或自訂名稱，第二行為 CLI · 狀態。保留完整 Tooltip 與空白還原。test-dark-ui Release 0 警告 0 錯誤，桌面 --smoke --cli、分組與通知測試通過，含最窄側欄長名稱與分色文字檢查。本次調整與深色介面一併送審。
- Version 1　隔離取號測試通過，包含台灣午夜、跨日、閏年、三位流水號、鎖定、失敗及損毀保護。
- Version 2　已核對隔離測試版、正式版及 dev 的 Windows 版本資訊，正式取號紀錄仍不存在。
- Version 3　已正式取號 v26355.01-test。src/AgentDeck/bin/test-version/26355.01/AgentDeck.exe 建置 0 警告 0 錯誤。Windows FileVersion 26.355.1.0、ProductVersion 26355.01-test，桌面 --smoke --cli PASS，側欄與 EXE 相符，測試後 version.json 流水號仍為 1。使用者已確認版本功能，於目前分支提交。
