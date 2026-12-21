# Local Version Management Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 本機交付成功後才使用台灣日期版號。

**Architecture:** PowerShell 管理取號、建置與保存，WPF 從自身組件取得顯示文字。未來 CI 可直接提供同一組 MSBuild 屬性。

**Tech Stack:** PowerShell 7、.NET 8、WPF。

依[規格](../specs/2026-12-21-local-version-management-design.md)逐段更新 handoff.md。

- [x] 1. 先寫 tests/version.Tests.ps1，在隔離目錄模擬日期、跨分支、鎖定、損毀與建置失敗。於 scripts/DeliveryVersion.ps1 實作並執行 pwsh -File tests/version.Tests.ps1。
- [x] 2. scripts/Build-AgentDeck.ps1 注入 FileVersion、InformationalVersion，驗證 Win32 資源。更新 AgentDeck.csproj、MainWindow.xaml 與 code-behind。用 test-version 隔離輸出驗證一般編譯及正式格式。
- [x] 3. 用交付腳本建置 Test 版本，比對 EXE、側欄與實際紀錄。更新 README、AGENTS.md、架構與交接文件。
