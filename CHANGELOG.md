# 更新日志

本文档记录 `AI Quota Monitor` 的主要变更。格式基于 [Keep a Changelog](https://keepachangelog.com/zh-CN/1.1.0/)。

## [Unreleased]

## [0.1.6.0] - 2026-12-09

### 新增
- 在 `Ring` 样式中嵌入平台图标，并采用错落双额度布局。
- 新增 GitHub Actions 持续集成与自动发版（`.cipx` + `CLASSISLAND_PKG_MD5`）工作流，补全仓库文档与 MIT 许可证。

### 变更
- 将 Codex 与 Antigravity 额度采集切换为纯本地模式（不连外网、不启动子进程）。
- 优化 Codex / Antigravity 轮询与本地缓存策略，消除控制台黑窗闪烁。

## [0.1.5.0]

### 新增
- 在紧凑模式下新增 5h / 7d 重置倒计时堆叠显示列。

## [0.1.4.0]

### 新增
- 初始发布 ClassIsland `AI Quota Monitor` 插件，支持在顶栏显示 Codex 与 Antigravity 额度及多种展示样式。
