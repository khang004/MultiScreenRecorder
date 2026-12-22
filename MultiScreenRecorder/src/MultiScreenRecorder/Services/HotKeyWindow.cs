using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace MultiScreenRecorder.Services;

public sealed class HotKeyWindow : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const int StopAllHotkeyId = 4;
    private const uint ModAlt = 0x0001, ModControl = 0x0002, ModShift = 0x0004, ModNoRepeat = 0x4000;
    private readonly HwndSource _source;
    private readonly List<int> _registeredIds = new();
    private bool _stopHotkeyRegistered;
    private bool _disposed;

    public IReadOnlyList<int> FailedIds { get; }
    public bool StopHotkeyFailed { get; private set; }
    public event Action<int>? DisplayToggleRequested;
    public event Action? StopAllRequested;

    public HotKeyWindow(Window owner, string stopAllHotkey)
    {
        var helper = new WindowInteropHelper(owner);
        _source = HwndSource.FromHwnd(helper.Handle) ?? throw new InvalidOperationException("Không tạo được hotkey window.");
        _source.AddHook(WndProc);
        var failed = new List<int>();
        for (int i = 1; i <= 3; i++)
        {
            if (RegisterHotKey(_source.Handle, i, ModControl | ModAlt | ModNoRepeat, (uint)(0x30 + i)))
                _registeredIds.Add(i);
            else
                failed.Add(i);
        }
        FailedIds = failed;
        UpdateStopHotkey(stopAllHotkey);
    }

    public bool UpdateStopHotkey(string hotkeyText)
    {
        if (_disposed) return false;

        if (_stopHotkeyRegistered)
        {
            UnregisterHotKey(_source.Handle, StopAllHotkeyId);
            _stopHotkeyRegistered = false;
        }
        StopHotkeyFailed = false;

        if (string.IsNullOrWhiteSpace(hotkeyText) ||
            string.Equals(hotkeyText, "None", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!TryParseHotkey(hotkeyText, out var modifiers, out var vk))
        {
            StopHotkeyFailed = true;
            return false;
        }

        if (RegisterHotKey(_source.Handle, StopAllHotkeyId, modifiers | ModNoRepeat, vk))
        {
            _stopHotkeyRegistered = true;
            return true;
        }

        StopHotkeyFailed = true;
        return false;
    }

    private static bool TryParseHotkey(string text, out uint modifiers, out uint vk)
    {
        modifiers = 0;
        vk = 0;
        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return false;

        foreach (var part in parts)
        {
            switch (part.ToUpperInvariant())
            {
                case "CTRL":
                case "CONTROL":
                    modifiers |= ModControl;
                    break;
                case "ALT":
                    modifiers |= ModAlt;
                    break;
                case "SHIFT":
                    modifiers |= ModShift;
                    break;
                default:
                    vk = ParseVirtualKey(part);
                    break;
            }
        }

        return vk != 0;
    }

    private static uint ParseVirtualKey(string key)
    {
        var upper = key.ToUpperInvariant();
        if (upper.Length == 1)
        {
            var ch = upper[0];
            if ((ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9'))
                return ch;
        }

        if (upper.StartsWith('F') && int.TryParse(upper[1..], out var fNum) && fNum is >= 1 and <= 12)
            return (uint)(0x70 + fNum - 1);

        return upper switch
        {
            "ESC" or "ESCAPE" => 0x1B,
            "SPACE" => 0x20,
            _ => 0
        };
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey)
        {
            var id = wParam.ToInt32();
            if (id == StopAllHotkeyId)
                StopAllRequested?.Invoke();
            else
                DisplayToggleRequested?.Invoke(id);
            handled = true;
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var id in _registeredIds)
            UnregisterHotKey(_source.Handle, id);
        _registeredIds.Clear();
        if (_stopHotkeyRegistered)
        {
            UnregisterHotKey(_source.Handle, StopAllHotkeyId);
            _stopHotkeyRegistered = false;
        }
        _source.RemoveHook(WndProc);
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
