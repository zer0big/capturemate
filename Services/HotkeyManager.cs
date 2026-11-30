using System;
using System.Collections.Generic;
using System.Windows.Input;
using System.Windows.Interop;

namespace CaptureMate.Services;

public static class HotkeyGesture
{
    public static string Format(ModifierKeys mods, Key key)
    {
        var parts = new List<string>();
        if (mods.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (mods.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (mods.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (mods.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        parts.Add(key == Key.Snapshot ? "PrintScreen" : key.ToString());
        return string.Join("+", parts);
    }

    public static bool TryParse(string? text, out uint mods, out uint vk)
    {
        mods = 0; vk = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var tokens = text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0) return false;

        for (int i = 0; i < tokens.Length - 1; i++)
        {
            switch (tokens[i].ToLowerInvariant())
            {
                case "ctrl": case "control": mods |= NativeMethods.MOD_CONTROL; break;
                case "alt": mods |= NativeMethods.MOD_ALT; break;
                case "shift": mods |= NativeMethods.MOD_SHIFT; break;
                case "win": case "windows": mods |= NativeMethods.MOD_WIN; break;
                default: return false;
            }
        }

        if (!Enum.TryParse<Key>(tokens[^1], true, out var key)) return false;
        vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        return vk != 0;
    }
}

/// <summary>Global hotkeys via a message-only window.</summary>
public sealed class HotkeyManager : IDisposable
{
    readonly HwndSource _source;
    readonly Dictionary<int, Action> _actions = new();
    int _next = 0x100;

    public HotkeyManager()
    {
        var p = new HwndSourceParameters("CaptureMateHotkeys")
        {
            ParentWindow = new IntPtr(-3), // HWND_MESSAGE
            WindowStyle = 0
        };
        _source = new HwndSource(p);
        _source.AddHook(WndProc);
    }

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY && _actions.TryGetValue(wParam.ToInt32(), out var action))
        {
            handled = true;
            action();
        }
        return IntPtr.Zero;
    }

    /// <summary>Returns the hotkey id, or 0 on failure.</summary>
    public int Register(uint mods, uint vk, Action callback)
    {
        int id = _next++;
        if (!NativeMethods.RegisterHotKey(_source.Handle, id, mods | NativeMethods.MOD_NOREPEAT, vk))
            return 0;
        _actions[id] = callback;
        return id;
    }

    public bool Register(string? gesture, Action callback) =>
        HotkeyGesture.TryParse(gesture, out var mods, out var vk) && Register(mods, vk, callback) != 0;

    public void Unregister(int id)
    {
        if (id == 0) return;
        NativeMethods.UnregisterHotKey(_source.Handle, id);
        _actions.Remove(id);
    }

    public void UnregisterAll()
    {
        foreach (var id in new List<int>(_actions.Keys))
            NativeMethods.UnregisterHotKey(_source.Handle, id);
        _actions.Clear();
    }

    public void Dispose()
    {
        UnregisterAll();
        _source.Dispose();
    }
}
