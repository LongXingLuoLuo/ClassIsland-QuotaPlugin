using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace ClassIsland.QuotaPlugin.Models;

public abstract class ObservableSettings : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

public sealed class PluginSettings : ObservableSettings
{
    private int _refresh = 120;
    private double _warning = 40, _critical = 20;
    private string _codexPath = "", _authPath = "", _accountsPath = "";
    private bool _web = true, _cache = true;
    private bool _cloudRealtime = true;
    private AntigravityRealtimeAuthMode _realtimeMode;
    private string _cloudEndpoint = "https://daily-cloudcode-pa.googleapis.com", _oauthClientId = "", _oauthClientSecret = "";
    public int RefreshIntervalSeconds { get => _refresh; set => Set(ref _refresh, Math.Max(30, value)); }
    public double WarningThresholdPercent { get => _warning; set => Set(ref _warning, Math.Clamp(value, 0, 100)); }
    public double CriticalThresholdPercent { get => _critical; set => Set(ref _critical, Math.Clamp(value, 0, 100)); }
    public string CodexExecutablePath { get => _codexPath; set => Set(ref _codexPath, value ?? ""); }
    public bool EnableCodexWebFallback { get => _web; set => Set(ref _web, value); }
    public string CodexAuthFilePath { get => _authPath; set => Set(ref _authPath, value ?? ""); }
    public bool EnableAntigravityCacheFallback { get => _cache; set => Set(ref _cache, value); }
    public string OpenCodeAntigravityAccountsPath { get => _accountsPath; set => Set(ref _accountsPath, value ?? ""); }
    public bool EnableAntigravityCloudRealtime { get => _cloudRealtime; set => Set(ref _cloudRealtime, value); }
    public AntigravityRealtimeAuthMode AntigravityRealtimeAuthMode { get => _realtimeMode; set => Set(ref _realtimeMode, value); }
    public string AntigravityCloudEndpoint { get => _cloudEndpoint; set => Set(ref _cloudEndpoint, value ?? ""); }
    public string AntigravityOAuthClientId { get => _oauthClientId; set => Set(ref _oauthClientId, value ?? ""); }
    public string AntigravityOAuthClientSecret { get => _oauthClientSecret; set => Set(ref _oauthClientSecret, value ?? ""); }
}
