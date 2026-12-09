# AI Quota Monitor

在 ClassIsland 顶栏实时显示 Codex 与 Antigravity 剩余额度的纯本地监控插件。

[![Release](https://img.shields.io/github/v/release/LongXingLuoLuo/ClassIsland-QuotaPlugin?style=flat-square)](https://github.com/LongXingLuoLuo/ClassIsland-QuotaPlugin/releases)
[![CI](https://img.shields.io/github/actions/workflow/status/LongXingLuoLuo/ClassIsland-QuotaPlugin/ci.yml?style=flat-square&label=CI)](https://github.com/LongXingLuoLuo/ClassIsland-QuotaPlugin/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg?style=flat-square)](./LICENSE)
[![.NET 8](https://img.shields.io/badge/.NET-8.0-512BD4?style=flat-square)](https://dotnet.microsoft.com/)

## 特性

- **双平台额度监控**：在 ClassIsland 顶栏实时展示 Codex（5h / 7d 窗口）与 Antigravity（Gemini Pro / Gemini Flash / Claude）额度。
- **纯本地采集**：不访问外网，也不启动子进程弹窗，避免命令行黑窗闪烁。
- **多种展示样式**：支持 `Ring`、`Pill`、`Badge`、`Stack`、`Minimal` 五种样式，支持剩余/已用百分比切换与品牌图标嵌入。
- **紧凑倒计时与状态分级**：支持紧凑模式下的 5h / 7d 堆叠重置倒计时，并可自定义警告与严重阈值。
- **本地缓存兜底**：无最新记录或本地服务暂不可用时，自动回退至内存与本地脱敏磁盘快照。

## 安装

1. 前往 [Releases](https://github.com/LongXingLuoLuo/ClassIsland-QuotaPlugin/releases) 下载最新的 `.cipx` 插件包。
2. 打开 ClassIsland 设置 → 插件管理 → 从本地安装，选择下载的 `.cipx` 文件并重启应用。
3. 在顶栏组件编辑中添加 `Codex` 或 `Antigravity` 额度组件即可使用。

> 要求 ClassIsland API 版本：`2.1.0.1` 及以上。

## 数据来源与隐私

插件所有采集行为均在本机完成，不向外部服务器发送任何数据：

| 来源 | 采集方式 | 兜底策略 |
| --- | --- | --- |
| **Codex** | 只读 `~/.codex/sessions`（可自定义目录）中最近写入的最多 25 个 JSONL 会话日志 | 依次读取内存缓存与本地脱敏快照 |
| **Antigravity** | 仅访问 `127.0.0.1` 上的本地 Language Server（默认 180 秒间隔，最低 60 秒；手动刷新跳过冷却） | 本地服务不可用时可选启用磁盘快照兜底 |

## 开发与构建

```bash
dotnet build -c Release
dotnet test -c Release
```

## 许可证

本项目基于 [MIT License](./LICENSE) 开源。
