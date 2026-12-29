using System.Windows;
using System.Windows.Threading;
using Dropzone.Model;
using Dropzone.Motion;
using Dropzone.Native;

namespace Dropzone.UI;

/// <summary>Applies settings to the running shelf.</summary>
public partial class ShelfWindow
{
    private SettingsWindow? _settingsWindow;
    private ShakeDetector? _shake;

    Library ISettingsHost.Library => _library;

    private void SettingsClick(object sender, RoutedEventArgs e) => OpenSettings();

    private void OpenSettings(int page = -1)
    {
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(this);
            _settingsWindow.Dismissed += RestartIdle;
        }
        if (page >= 0) _settingsWindow.Go(page);
        Open();
        _settingsWindow.Present(PanelOnScreen());
    }

    public void ApplyAppearance()
    {
        Theme.Apply(_settings);
        Theme.SetAccent(_settings, _library.Active);
        List.RowHeight = _settings.RowHeight;
        if (List.IsGrid != _settings.GridView || List.ItemTemplate is null) ApplyView();
        ApplySize();
        CommitStage();
        QueueSummary();
        _library.Save();
    }

    public void ApplyBehaviour()
    {
        if ((_shake is not null) != _settings.ShakeToSummon) ApplyShake();
        _ownClipboard = Win32.GetClipboardSequenceNumber(); // Never collect what was copied before switching it on.
        Win32.RemoveClipboardFormatListener(_hwnd);
        if (_settings.CaptureClipboard) Win32.AddClipboardFormatListener(_hwnd);
        if (!_settings.HideInFullscreen) SetFullscreen(false);
        Raise();
        Place(true);
        QueueSummary();
        _library.Save();
    }

    private void ApplyShake()
    {
        _shake?.Dispose();
        _shake = _settings.ShakeToSummon ? new ShakeDetector(VisitCursor) : null;
    }

    private void OnSystemSettingsChanged()
    {
        Theme.Apply(_settings);
        Theme.SetAccent(_settings, _library.Active, false);
        if (!_headerDown && !_resizing) Place(false); // The taskbar may have moved or resized.
    }

    public void SuspendHotkey() => Win32.UnregisterHotKey(_hwnd, 1);

    /// <summary>False when another app already owns the shortcut.</summary>
    public bool ResumeHotkey()
    {
        const uint noRepeat = 0x4000;
        Win32.UnregisterHotKey(_hwnd, 1);
        return Win32.RegisterHotKey(_hwnd, 1, (uint)_settings.HotkeyModifiers | noRepeat, (uint)_settings.HotkeyKey);
    }
}
