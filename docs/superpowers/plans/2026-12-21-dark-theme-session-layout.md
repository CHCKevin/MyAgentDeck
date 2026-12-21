# Dark Theme and Session Layout Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 統一深色顯示，讓工作階段只佔兩行並釋放終端上方空間。

**Architecture:** Profile 保存命名選擇，SessionTab 提供側欄顯示。WPF 共用資源處理各視窗與控制項。見[核准規格](../specs/2026-12-21-dark-theme-session-layout-design.md)。

**Tech Stack:** WPF、.NET 8、WebView2。

- [x] 1. 在 src/AgentDeck 的桌面 smoke 加入工作目錄、自訂、空白、舊資料與保存測試。確認先失敗，再調整 ProfileStore、SessionManager、NewSession 和 RenameDialog。
- [x] 2. MainWindow.xaml 移除上方列，接上兩行及 Tooltip。App.xaml 和共用資源處理視窗、對話框與選單，檢查配色。
- [x] 3. 執行 dotnet build AgentDeck.sln -c Release -p:OutputPath=bin/test-dark-ui/，從同目錄執行桌面 --smoke --cli、核心 --cli --agy。檢查介面與文件連結，更新 README、架構及交接。
