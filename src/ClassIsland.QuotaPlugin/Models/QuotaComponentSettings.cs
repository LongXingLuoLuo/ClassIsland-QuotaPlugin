namespace ClassIsland.QuotaPlugin.Models;

public class QuotaComponentSettingsBase : ObservableSettings
{
    private QuotaDisplayStyle _style = QuotaDisplayStyle.Ring;
    private PercentDisplayMode _mode = PercentDisplayMode.Remaining;
    private bool _label = true, _secondary = true, _countdown = true, _compact;
    public QuotaDisplayStyle DisplayStyle { get => _style; set => Set(ref _style, value); }
    public PercentDisplayMode PercentMode { get => _mode; set => Set(ref _mode, value); }
    public bool ShowLabel { get => _label; set => Set(ref _label, value); }
    public bool ShowSecondaryMetric { get => _secondary; set => Set(ref _secondary, value); }
    public bool ShowResetCountdown { get => _countdown; set => Set(ref _countdown, value); }
    public bool CompactMode { get => _compact; set => Set(ref _compact, value); }
}

public sealed class CodexComponentSettings : QuotaComponentSettingsBase
{
    private CodexPreferredWindow _window;
    public CodexPreferredWindow PreferredWindow { get => _window; set => Set(ref _window, value); }
}

public sealed class AntigravityComponentSettings : QuotaComponentSettingsBase
{
    private AntigravityPrimaryGroup _group;
    public AntigravityPrimaryGroup PrimaryGroup { get => _group; set => Set(ref _group, value); }
}
