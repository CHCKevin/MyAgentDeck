# 本機交付版本管理

2026-12-21 已確認第一次實作留在 feature/dark-theme-session-layout。

- 台灣時間取號。YY 為兩位西元年份，DDD 為一年中的第幾天，NN 是至少兩位的當日流水號。測試版 v26355.01-test、正式版 v26355.02。跨日從 01 起算。
- 同一 Windows 使用者所有分支共用 %LOCALAPPDATA%\AgentDeck\version.json。交付腳本取得獨占鎖後才讀取，以暫存目錄建置、驗證並移至最終位置後才保存日期、流水號和不含後綴的版號。失敗不遞增，無法解析的紀錄不得覆寫。
- src/AgentDeck/bin/test-<代號>/YYDDD.NN/ 或 src/AgentDeck/bin/Release/YYDDD.NN/。保留歷史版本。一般編譯及自動測試不取號。
- 左側欄底部顯示版本。Windows ProductName 為 AgentDeck、ProductVersion 為 26355.01-test、FileVersion 為 26.355.1.0。不附 Git 資訊、複製或提示功能。普通編譯標示 dev。
