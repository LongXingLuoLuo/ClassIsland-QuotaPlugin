# AI Quota Monitor

ClassIsland 额度监控插件，支持 Codex 与 Antigravity 额度显示和设置保存。
Codex 优先使用本机 app-server，失败时可选择只读本机凭证查询额度。
Antigravity 依次读取本机 language_server RPC、官方 `agy usage --json`，最后只读插件自有的脱敏快照缓存。自动刷新默认分别为 180 秒和 600 秒；手动立即刷新跳过冷却。
