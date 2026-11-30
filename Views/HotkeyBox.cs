using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CaptureMate.Services;

namespace CaptureMate.Views;

/// <summary>Read-only text box that records the pressed key combination as a hotkey string.</summary>
public sealed class HotkeyBox : TextBox
{
    public HotkeyBox()
    {
        IsReadOnly = true;
        IsReadOnlyCaretVisible = false;
        Padding = new Thickness(6, 4, 6, 4);
        VerticalContentAlignment = VerticalAlignment.Center;
        ToolTip = "여기를 클릭하고 단축키를 누르세요. Backspace/Delete: 해제";
    }

    public string Gesture
    {
        get => Text;
        set => Text = value;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e) => Capture(e);

    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        // PrintScreen only reports key-up.
        if (e.Key == Key.Snapshot) Capture(e);
    }

    void Capture(KeyEventArgs e)
    {
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.ImeProcessed) key = e.ImeProcessedKey;

        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
            or Key.LWin or Key.RWin or Key.None)
            return;

        var mods = Keyboard.Modifiers;
        if (mods == ModifierKeys.None && key is Key.Back or Key.Delete)
        {
            Text = "";
            return;
        }

        bool standalone = key == Key.Snapshot || (key >= Key.F1 && key <= Key.F12) || key == Key.Pause || key == Key.Scroll;
        if (mods == ModifierKeys.None && !standalone) return;

        Text = HotkeyGesture.Format(mods, key);
    }
}
