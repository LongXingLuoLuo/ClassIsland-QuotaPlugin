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
    private string _codexSessionsDirectory = "";
    private bool _localService = true, _localCache = true;
    private int _localInterval = 180;
    public int RefreshIntervalSeconds { get => _refresh; set => Set(ref _refresh, Math.Max(30, value)); }
    public double WarningThresholdPercent { get => _warning; set => Set(ref _warning, Math.Clamp(value, 0, 100)); }
    public double CriticalThresholdPercent { get => _critical; set => Set(ref _critical, Math.Clamp(value, 0, 100)); }
    public string CodexSessionsDirectory { get => _codexSessionsDirectory; set => Set(ref _codexSessionsDirectory, value ?? ""); }
    public bool EnableAntigravityLocalService { get => _localService; set => Set(ref _localService, value); }
    public int AntigravityLocalServiceIntervalSeconds { get => _localInterval; set => Set(ref _localInterval, Math.Max(60, value)); }
    public bool EnableAntigravityLocalCacheFallback { get => _localCache; set => Set(ref _localCache, value); }
}
