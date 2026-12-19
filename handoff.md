# AgentDeck 開發交接

2026-12-19 · 分支 `feature/phase-2b-notifications`，從 Phase 2A 的 `4117b41` 分出。建立時本機 develop 尚未包含 2A。先讀 [AGENTS.md](AGENTS.md)、[架構](docs/architecture.md) 與 [Phase 2B 設計規格](docs/superpowers/specs/2026-12-19-phase-2b-notifications-design.md)。

## 目前接手點：Phase 2B 文件審閱

三項設計決策已確認，六個交付階段與 B01–B10 驗收案例已寫入規格。使用者審閱文件後，使用 superpowers:writing-plans 撰寫實作計畫。尚未改動程式或加入 Windows App SDK。首項技術驗證為未封裝 WPF 的通知啟動分流，不得讓點擊開第二個主視窗或讓 Hook 轉接程序初始化通知。

每完成一段更新本檔。接手時執行 `git status -sb` 與 `git diff`，保留工作區未提交的成果。不得加入 .superpowers/、使用者設定及憑證。未要求推送或合併。修改實際 CLI 設定前仍須取得同意。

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
