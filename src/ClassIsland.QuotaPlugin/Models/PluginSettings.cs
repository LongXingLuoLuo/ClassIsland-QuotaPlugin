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
    private string _codexPath = "", _authPath = "";
    private bool _web = true, _localService = true, _cli = true, _localCache = true;
    private int _localInterval = 180, _cliInterval = 600;
    private string _agyPath = "";
    public int RefreshIntervalSeconds { get => _refresh; set => Set(ref _refresh, Math.Max(30, value)); }
    public double WarningThresholdPercent { get => _warning; set => Set(ref _warning, Math.Clamp(value, 0, 100)); }
    public double CriticalThresholdPercent { get => _critical; set => Set(ref _critical, Math.Clamp(value, 0, 100)); }
    public string CodexExecutablePath { get => _codexPath; set => Set(ref _codexPath, value ?? ""); }
    public bool EnableCodexWebFallback { get => _web; set => Set(ref _web, value); }
    public string CodexAuthFilePath { get => _authPath; set => Set(ref _authPath, value ?? ""); }
    public bool EnableAntigravityLocalService { get => _localService; set => Set(ref _localService, value); }
    public int AntigravityLocalServiceIntervalSeconds { get => _localInterval; set => Set(ref _localInterval, Math.Max(60, value)); }
    public bool EnableAntigravityCli { get => _cli; set => Set(ref _cli, value); }
    public int AntigravityCliIntervalSeconds { get => _cliInterval; set => Set(ref _cliInterval, Math.Max(180, value)); }
    public string AntigravityExecutablePath { get => _agyPath; set => Set(ref _agyPath, value ?? ""); }
    public bool EnableAntigravityLocalCacheFallback { get => _localCache; set => Set(ref _localCache, value); }
}
