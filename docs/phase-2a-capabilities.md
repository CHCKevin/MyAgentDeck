# CLI 事件能力紀錄 · 2026-12-19

本機實測版本與說明參數。下表事件來自官方文件，真實登入後的互動事件需逐版本驗收。不得把版本查詢當作事件驗證。

| CLI | 本機 CLI 探測 | 首選整合 | 原生訊號與限制 |
|---|---|---|---|
| [Claude Code](https://code.claude.com/docs/en/hooks) 2.1.352 | --settings 支援檔案或 JSON | 僅在啟動時傳入專用設定，尊重既有 --settings | UserPromptSubmit、PermissionRequest、PostToolUse、Stop、StopFailure、Interrupt。排除 agent_id。無輪次 ID 時 Stop 僅作輔助。 |
| [Codex](https://developers.openai.com/codex/hooks/) 0.179.0 | -c 設定覆寫已標示過時 | 使用者同意後合併 $CODEX_HOME/hooks.json，預設 ~/.codex。信任由使用者確認 | UserPromptSubmit、PermissionRequest、PostToolUse、Stop、Interrupt。turn_id 用於排除舊輪次。缺少整輪失敗證據時不推定 Failed。 |
| [Antigravity](https://antigravity.google/docs/hooks/?tab=cli) 1.6.0 | --settings 僅說明 settings.json，不能據此假設支援 hooks.json | 同意後合併 ~/.gemini/config/hooks.json 的獨立群組，驗證共享伺服器環境隔離 | hookEventName 為 camelCase。PreInvocation 表示模型工作，Stop 只表示執行停止。conversationId 不代表單輪，授權與不明結果保留畫面備援。 |

測試預算為每筆網路傳送最多 500 ms，事件請求最多 4 KiB，接收佇列最多 128 筆。轉接程式不重試。傳送時間不含 CLR 冷啟動；由 Smoke 測試另記錄離線結果。未親測信任流程或各家授權介面，不自動信任、不執行 AI 任務。
