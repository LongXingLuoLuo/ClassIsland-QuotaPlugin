# AI Quota Monitor

ClassIsland 额度监控插件，在本机显示 Codex 与 Antigravity 额度。额度采集不访问外网，也不启动子进程。

- **Codex** 只读会话日志，默认目录为 ~/.codex/sessions，可在设置中指定。插件检查最近写入的最多 25 个 JSONL 文件，显示其中最新的有效额度记录。没有可用记录时，依次读取内存和本地脱敏快照。
- **Antigravity** 只访问 127.0.0.1 上的本地 Language Server。自动采集间隔默认 180 秒，最少 60 秒。手动刷新跳过冷却。本地服务不可用时可启用磁盘快照兜底。
