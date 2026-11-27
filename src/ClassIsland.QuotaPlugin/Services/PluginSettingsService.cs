using System.ComponentModel;
using System.Text.Json;
using ClassIsland.QuotaPlugin.Models;

namespace ClassIsland.QuotaPlugin.Services;

public sealed class PluginSettingsService : IDisposable
{
    private readonly string _path;
    private readonly object _gate = new();
    private readonly Timer _timer;
    private bool _disposed;
    public PluginSettings Settings { get; }

    public PluginSettingsService(string configFolder)
    {
        _path = Path.Combine(configFolder, "Settings.json");
        try { Settings = File.Exists(_path) ? JsonSerializer.Deserialize<PluginSettings>(File.ReadAllText(_path)) ?? new() : new(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { Settings = new(); }
        _timer = new Timer(_ => Save(), null, Timeout.Infinite, Timeout.Infinite);
        Settings.PropertyChanged += Changed;
    }

    private void Changed(object? sender, PropertyChangedEventArgs e)
    {
        lock (_gate) if (!_disposed) _timer.Change(500, Timeout.Infinite);
    }

    public void Save()
    {
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                var json = JsonSerializer.Serialize(Settings, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(_path, json);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            Settings.PropertyChanged -= Changed;
            _timer.Dispose();
            Save();
        }
    }
}
