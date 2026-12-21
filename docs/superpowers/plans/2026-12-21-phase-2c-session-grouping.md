# Phase 2C Session Grouping Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 讓使用者切換原順序與即時分組，保留固定編號及終端狀態。

**Architecture:** Core 管理分類與設定。WPF 投影 SessionManager.Tabs，顯示順序與執行期身分分離。

**Tech Stack:** .NET 8、WPF、System.Text.Json。

依[規格](../specs/2026-12-21-phase-2c-session-grouping-design.md)執行，每段更新 handoff.md。

- [x] 1. 在 tests/AgentDeck.Smoke 新增 --grouping 分類與設定交錯寫入測試。先跑失敗，再於 src/AgentDeck.Core 新增 SessionGroupPolicy、共用 JSON 讀寫，重跑 dotnet run -c Release --project tests/AgentDeck.Smoke -- --grouping。
- [x] 2. 新增 src/AgentDeck/SessionListViewModel.cs，依原集合產生標題及可見列。接入 MainWindow.xaml、MainWindow.xaml.cs、MainWindow.Notifications.cs，分開處理使用者選取和狀態重排。執行 dotnet build AgentDeck.sln -c Release。
- [x] 3. 在桌面 smoke 重播收合、狀態移動、通知定位、正反向及固定編號。執行 Release --smoke --cli、核心 --cli --agy、Debug/Release 建置。更新 README.md、docs/architecture.md 與交接紀錄。
