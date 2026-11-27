namespace ClassIsland.QuotaPlugin.Models;

public enum QuotaDisplayStyle { Ring, Pill, Badge, Stack, Minimal }
public enum PercentDisplayMode { Remaining, Used }
public enum QuotaFetchStatus { Idle, Loading, Ok, Cached, Unavailable, Error }
public enum QuotaHealthLevel { Normal, Warning, Critical, Unknown }
public enum CodexPreferredWindow { Auto, FiveHour, SevenDay }
public enum AntigravityPrimaryGroup { Lowest, GeminiPro, GeminiFlash, Claude }
public enum AntigravityRealtimeAuthMode { Auto, StandaloneOnly, OpenCodeReuseOnly }
