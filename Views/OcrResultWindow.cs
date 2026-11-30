using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CaptureMate.Services;

namespace CaptureMate.Views;

public sealed class OcrResultWindow : Window
{
    readonly TextBox _box;

    public OcrResultWindow(string text)
    {
        Title = "텍스트 추출 결과";
        Width = 560;
        Height = 420;
        MinWidth = 360;
        MinHeight = 240;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Segoe UI, Malgun Gothic");
        Background = (Brush)Application.Current.FindResource("Surface");
        Topmost = true;

        _box = new TextBox
        {
            Text = text,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontSize = 14,
            Padding = new Thickness(8),
            BorderBrush = (Brush)Application.Current.FindResource("Line")
        };

        var copy = new Button { Content = "모두 복사", Style = (Style)Application.Current.FindResource("PrimaryButton"), Margin = new Thickness(0, 0, 8, 0) };
        copy.Click += (_, _) =>
        {
            ImageUtil.CopyText(_box.Text);
        };
        var close = new Button { Content = "닫기", Padding = new Thickness(16, 6, 16, 6) };
        close.Click += (_, _) => Close();

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 10, 0, 0)
        };
        buttons.Children.Add(copy);
        buttons.Children.Add(close);

        var note = new TextBlock
        {
            Text = "인식된 텍스트가 이미 클립보드에 복사되었습니다. 필요하면 수정 후 다시 복사하세요.",
            Foreground = (Brush)Application.Current.FindResource("Muted"),
            Margin = new Thickness(0, 0, 0, 8)
        };

        var grid = new Grid { Margin = new Thickness(16) };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(note, 0);
        Grid.SetRow(_box, 1);
        Grid.SetRow(buttons, 2);
        grid.Children.Add(note);
        grid.Children.Add(_box);
        grid.Children.Add(buttons);
        Content = grid;
    }
}
