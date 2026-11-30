using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CaptureMate.Views;

/// <summary>Minimal single-line input dialog.</summary>
public sealed class PromptWindow : Window
{
    readonly TextBox _box = new() { Padding = new Thickness(6, 4, 6, 4), FontSize = 15 };

    PromptWindow(string title, string label, string initial)
    {
        Title = title;
        Width = 320;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = (Brush)Application.Current.FindResource("Surface");
        FontFamily = new FontFamily("Segoe UI, Malgun Gothic");

        var ok = new Button { Content = "확인", IsDefault = true, Padding = new Thickness(18, 5, 18, 5), Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "취소", IsCancel = true, Padding = new Thickness(18, 5, 18, 5) };
        ok.Click += (_, _) => DialogResult = true;

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);

        var root = new StackPanel { Margin = new Thickness(18) };
        root.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 6) });
        root.Children.Add(_box);
        root.Children.Add(buttons);
        Content = root;

        _box.Text = initial;
        Loaded += (_, _) =>
        {
            _box.Focus();
            _box.SelectAll();
        };
    }

    public static string? Ask(Window owner, string title, string label, string initial)
    {
        var w = new PromptWindow(title, label, initial) { Owner = owner };
        return w.ShowDialog() == true ? w._box.Text : null;
    }
}
