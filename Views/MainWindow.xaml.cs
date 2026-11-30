using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CaptureMate.Services;

namespace CaptureMate.Views;

public sealed class RecentItem
{
    public string Path { get; init; } = "";
    public string Name { get; init; } = "";
    public BitmapSource? Thumb { get; init; }
}

public partial class MainWindow : Window
{
    bool _loading;

    public MainWindow()
    {
        InitializeComponent();
        _loading = true;
        BuildCards();
        SelectDelay(App.Settings.DelaySeconds);
        CursorCheck.IsChecked = App.Settings.IncludeCursor;
        _loading = false;

        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) { BuildCards(); LoadRecent(); }
        };
        Activated += (_, _) => LoadRecent();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!App.IsExiting)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnClosing(e);
    }

    void BuildCards()
    {
        CardGrid.Children.Clear();
        foreach (var m in CaptureController.Modes)
        {
            var mode = m.Mode;
            string hk = App.Settings.HotkeyOf(mode);
            CardGrid.Children.Add(MakeCard(m.Title, m.Desc, hk, () => CaptureController.Start(mode)));
        }
        CardGrid.Children.Add(MakeCard("저장 폴더", "캡처 파일 위치 열기", "", App.OpenSaveFolder));
        CardGrid.Children.Add(MakeCard("설정", "단축키 · 저장 · 동작", "", () => App.Instance.ShowSettings()));
    }

    Button MakeCard(string title, string desc, string hotkey, Action onClick)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("Ink")
        });
        panel.Children.Add(new TextBlock
        {
            Text = desc,
            FontSize = 11.5,
            Foreground = (Brush)FindResource("Muted"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 3, 0, 0)
        });
        panel.Children.Add(new TextBlock
        {
            Text = string.IsNullOrEmpty(hotkey) ? " " : hotkey,
            FontSize = 11,
            Foreground = (Brush)FindResource("Accent"),
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 6, 0, 0)
        });

        var btn = new Button
        {
            Style = (Style)FindResource("CardButton"),
            Content = panel,
            Height = 92
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    void SelectDelay(int seconds)
    {
        foreach (ComboBoxItem item in DelayBox.Items)
        {
            if (item.Tag?.ToString() == seconds.ToString())
            {
                DelayBox.SelectedItem = item;
                return;
            }
        }
        DelayBox.SelectedIndex = 0;
    }

    void DelayBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || DelayBox.SelectedItem is not ComboBoxItem item) return;
        App.Settings.DelaySeconds = int.Parse(item.Tag.ToString()!);
        App.Settings.Save();
    }

    void CursorCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        App.Settings.IncludeCursor = CursorCheck.IsChecked == true;
        App.Settings.Save();
    }

    void OpenFolder_Click(object sender, RoutedEventArgs e) => App.OpenSaveFolder();

    void LoadRecent()
    {
        var items = new List<RecentItem>();
        try
        {
            string dir = App.Settings.SaveFolder;
            if (Directory.Exists(dir))
            {
                var files = new DirectoryInfo(dir).EnumerateFiles()
                    .Where(f => f.Extension.ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".bmp")
                    .OrderByDescending(f => f.LastWriteTime)
                    .Take(12);

                foreach (var f in files)
                {
                    try
                    {
                        var bi = new BitmapImage();
                        bi.BeginInit();
                        bi.CacheOption = BitmapCacheOption.OnLoad;
                        bi.DecodePixelWidth = 264;
                        bi.UriSource = new Uri(f.FullName);
                        bi.EndInit();
                        bi.Freeze();
                        items.Add(new RecentItem { Path = f.FullName, Name = f.Name, Thumb = bi });
                    }
                    catch { /* skip unreadable file */ }
                }
            }
        }
        catch { /* ignore */ }

        RecentList.ItemsSource = items;
        EmptyText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void RecentList_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (RecentList.SelectedItem is not RecentItem item) return;
        try
        {
            var editor = new EditorWindow(ImageUtil.Load(item.Path), item.Path);
            editor.Show();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "이미지를 열 수 없습니다.\n" + ex.Message, "CaptureMate");
        }
    }
}
