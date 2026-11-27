using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using ClassIsland.Core.Abstractions.Controls;
using ClassIsland.QuotaPlugin.Models;

namespace ClassIsland.QuotaPlugin.Components;

public partial class AntigravityQuotaSettingsControl : ComponentBase<AntigravityComponentSettings>
{
    private AntigravityComponentSettings? _subscribedSettings;
    private bool _isSyncing;

    public AntigravityQuotaSettingsControl()
    {
        InitializeComponent();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_subscribedSettings is not null)
            _subscribedSettings.PropertyChanged -= OnSettingsPropertyChanged;

        _subscribedSettings = Settings;
        if (_subscribedSettings is not null)
            _subscribedSettings.PropertyChanged += OnSettingsPropertyChanged;

        SyncFromSettings();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_subscribedSettings is not null)
        {
            _subscribedSettings.PropertyChanged -= OnSettingsPropertyChanged;
            _subscribedSettings = null;
        }
    }

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        Dispatcher.UIThread.Post(SyncFromSettings);
    }

    private void SyncFromSettings()
    {
        var settings = Settings;
        if (settings is null)
            return;

        _isSyncing = true;
        try
        {
            StyleComboBox.SelectedIndex = (int)settings.DisplayStyle;
            PercentModeComboBox.SelectedIndex = (int)settings.PercentMode;
            GroupComboBox.SelectedIndex = (int)settings.PrimaryGroup;
            ShowLabelSwitch.IsChecked = settings.ShowLabel;
            ShowSecondarySwitch.IsChecked = settings.ShowSecondaryMetric;
            ShowCountdownSwitch.IsChecked = settings.ShowResetCountdown;
            CompactModeSwitch.IsChecked = settings.CompactMode;
        }
        finally
        {
            _isSyncing = false;
        }
    }

    private void OnStyleSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_isSyncing || Settings is null || StyleComboBox.SelectedIndex < 0)
            return;
        Settings.DisplayStyle = (QuotaDisplayStyle)StyleComboBox.SelectedIndex;
    }

    private void OnPercentModeSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_isSyncing || Settings is null || PercentModeComboBox.SelectedIndex < 0)
            return;
        Settings.PercentMode = (PercentDisplayMode)PercentModeComboBox.SelectedIndex;
    }

    private void OnGroupSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_isSyncing || Settings is null || GroupComboBox.SelectedIndex < 0)
            return;
        Settings.PrimaryGroup = (AntigravityPrimaryGroup)GroupComboBox.SelectedIndex;
    }

    private void OnToggleChanged(object? sender, RoutedEventArgs e)
    {
        if (_isSyncing || Settings is null)
            return;

        if (ReferenceEquals(sender, ShowLabelSwitch))
            Settings.ShowLabel = ShowLabelSwitch.IsChecked ?? false;
        else if (ReferenceEquals(sender, ShowSecondarySwitch))
            Settings.ShowSecondaryMetric = ShowSecondarySwitch.IsChecked ?? false;
        else if (ReferenceEquals(sender, ShowCountdownSwitch))
            Settings.ShowResetCountdown = ShowCountdownSwitch.IsChecked ?? false;
        else if (ReferenceEquals(sender, CompactModeSwitch))
            Settings.CompactMode = CompactModeSwitch.IsChecked ?? false;
    }
}
