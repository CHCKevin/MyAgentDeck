# AgentDeck 開發流程

## 分支與合併

- 每個 Phase 獨立提交與送 PR，目標分支固定為 `develop`。同一 Phase 可包含多個 Commit。
- 上一階段 PR 合併後，先同步最新的 `origin/develop`，再從更新後的 `develop` 建立 `feature/<功能說明>`。不得從尚未合併的功能分支開下一階段。
- 送 PR 前核對相對於 `origin/develop` 的提交與檔案差異，只納入本階段變更。保留既有未提交工作，依使用者授權推送、送 PR 及合併。

## 測試建置與清理

- 使用者要求建置交付或提供測試執行檔時，執行 `pwsh -File scripts/Build-AgentDeck.ps1 -TestCode <代號>`。只有明確要求交付正式版才使用 `-Release`。回報版號及完整執行檔路徑，不手動修改版本紀錄或覆蓋既有交付。
- 測試版位於 `src/AgentDeck/bin/test-<代號>/YYDDD.NN/`，正式版位於 `src/AgentDeck/bin/Release/YYDDD.NN/`。功能代號例如 `2b`、`3c`、`dark-ui`，修正代號例如 `bug06fix` 或 `bug-codex-idle-fix`。
- 日常開發與自動驗證使用一般建置，不呼叫交付腳本，不消耗流水號。
- 例如 `dotnet build AgentDeck.sln -c Release -p:OutputPath=bin/test-3c/`。直接從該目錄啟動測試執行檔或 DLL，讓 smoke 與通知探針的記錄檔也留在同一目錄。不要覆蓋既有 Debug、Release 或註冊為 Hook 的執行檔。
- 清理前核對目標代號、完整路徑及使用狀態，只刪除已確認不再使用的測試目錄，保留正式輸出與使用者資料。

## 設計與文件

- 開發新功能、修改行為或調整設定前，先讀取 [專案架構](docs/architecture.md)，使用 `superpowers:brainstorming` 釐清目標、比較方案並分段確認設計。取得使用者核准後才能實作。
- 每次設計定案或程式變更都檢查架構文件。若影響模組責任、資料流、通訊協定、狀態、設定、安全邊界或驗收條件，在同一批變更更新 `docs/architecture.md` 與決策紀錄。區分已實作、已核准但未實作與待確認的提案。
- 提交前核對架構文件的相對連結與程式現況。不要將本機設定、憑證或視覺討論暫存檔加入版本控制。
