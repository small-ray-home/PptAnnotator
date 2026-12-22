using System.Windows.Input;
using System.Windows.Interop;

namespace PptAnnotator.Services;

public sealed class HotkeyService : IDisposable
{
    private const int HotkeyId = 0x5050; // "PP"
    private HwndSource? _hwndSource;
    private bool _registered;

    public event Action? HotkeyPressed;

    public HotkeyService()
    {
        var parameters = new HwndSourceParameters("PptAnnotatorHotkeyHost")
        {
            Width = 0,
            Height = 0,
            PositionX = -10000,
            PositionY = -10000,
            WindowStyle = 0
        };
        _hwndSource = new HwndSource(parameters);
        _hwndSource.AddHook(WndProc);
    }

    public bool Register(string gestureText)
    {
        Unregister();
        if (_hwndSource is null) return false;
        if (!TryParseHotkey(gestureText, out var modifiers, out var key))
            return false;

        var vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        _registered = NativeMethods.RegisterHotKey(
            _hwndSource.Handle,
            HotkeyId,
            modifiers | NativeMethods.MOD_NOREPEAT,
            vk);
        return _registered;
    }

    public void Unregister()
    {
        if (_registered && _hwndSource is not null)
        {
            NativeMethods.UnregisterHotKey(_hwndSource.Handle, HotkeyId);
            _registered = false;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            HotkeyPressed?.Invoke();
            handled = true;
        }
        return IntPtr.Zero;
    }

    public static bool TryParseHotkey(string text, out uint modifiers, out Key key)
    {
        modifiers = 0;
        key = Key.None;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var part in parts)
        {
            if (part.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) ||
                part.Equals("Control", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= NativeMethods.MOD_CONTROL;
            }
            else if (part.Equals("Shift", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= NativeMethods.MOD_SHIFT;
            }
            else if (part.Equals("Alt", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= NativeMethods.MOD_ALT;
            }
            else if (part.Equals("Win", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= NativeMethods.MOD_WIN;
            }
            else if (Enum.TryParse<Key>(part, ignoreCase: true, out var parsedKey))
            {
                key = parsedKey;
            }
            else
            {
                return false;
            }
        }

        return key != Key.None;
    }

    public void Dispose()
    {
        Unregister();
        _hwndSource?.RemoveHook(WndProc);
        _hwndSource?.Dispose();
        _hwndSource = null;
    }
}
