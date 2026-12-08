# AI Quota Monitor

ClassIsland 额度监控插件，支持 Codex 与 Antigravity 额度显示和设置保存。
开启「优先使用 Codex HTTP 用量接口」后，插件读取本机 Codex 登录凭据，优先通过轻量 HTTP 接口查询用量。HTTP 查询无需启动子进程，可避免闪窗。接口不可用或凭据过期时自动回退本地 CLI。关闭该开关后仅使用本地 CLI。
Antigravity 依次读取本机 language_server RPC、官方 `agy usage --json`，最后只读插件自有的脱敏快照缓存。自动刷新默认分别为 180 秒和 600 秒；手动立即刷新跳过冷却。
