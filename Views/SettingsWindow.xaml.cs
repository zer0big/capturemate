using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using CaptureMate.Services;
using WinForms = System.Windows.Forms;

namespace CaptureMate.Views;

public partial class SettingsWindow : Window
{
    readonly Dictionary<CaptureMode, HotkeyBox> _boxes = new();

    public SettingsWindow()
    {
        InitializeComponent();
        BuildHotkeyRows();
        LoadFrom(App.Settings);
    }

    void BuildHotkeyRows()
    {
        int row = 0;
        foreach (var m in CaptureController.Modes)
        {
            HotkeyGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new TextBlock { Text = m.Title, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 0, 4) };
            var box = new HotkeyBox { Margin = new Thickness(0, 3, 0, 3) };
            Grid.SetRow(label, row);
            Grid.SetRow(box, row);
            Grid.SetColumn(box, 1);
            HotkeyGrid.Children.Add(label);
            HotkeyGrid.Children.Add(box);
            _boxes[m.Mode] = box;
            row++;
        }
    }

    void LoadFrom(AppSettings s)
    {
        foreach (var (mode, box) in _boxes) box.Gesture = s.HotkeyOf(mode);
        OpenEditorCheck.IsChecked = s.OpenEditor;
        CopyCheck.IsChecked = s.CopyToClipboard;
        AutoSaveCheck.IsChecked = s.AutoSave;
        CursorCheck.IsChecked = s.IncludeCursor;
        FolderBox.Text = s.SaveFolder;
        FormatBox.SelectedIndex = s.ImageFormat == "jpg" ? 1 : 0;
        QualitySlider.Value = s.JpegQuality;
        AutoStartCheck.IsChecked = s.StartWithWindows;
    }

    void Browse_Click(object sender, RoutedEventArgs e)
    {
        using var dlg = new WinForms.FolderBrowserDialog
        {
            Description = "캡처 이미지를 저장할 폴더를 선택하세요.",
            SelectedPath = FolderBox.Text,
            UseDescriptionForTitle = true
        };
        if (dlg.ShowDialog() == WinForms.DialogResult.OK) FolderBox.Text = dlg.SelectedPath;
    }

    void Reset_Click(object sender, RoutedEventArgs e) => LoadFrom(new AppSettings());

    void Save_Click(object sender, RoutedEventArgs e)
    {
        // Reject duplicate hotkeys.
        var seen = new HashSet<string>();
        foreach (var (mode, box) in _boxes)
        {
            if (string.IsNullOrWhiteSpace(box.Gesture)) continue;
            if (!seen.Add(box.Gesture))
            {
                MessageBox.Show(this, $"'{box.Gesture}' 단축키가 중복되었습니다.", "CaptureMate", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }

        var s = App.Settings;
        foreach (var (mode, box) in _boxes) s.Hotkeys[mode.ToString()] = box.Gesture;
        s.OpenEditor = OpenEditorCheck.IsChecked == true;
        s.CopyToClipboard = CopyCheck.IsChecked == true;
        s.AutoSave = AutoSaveCheck.IsChecked == true;
        s.IncludeCursor = CursorCheck.IsChecked == true;
        if (!string.IsNullOrWhiteSpace(FolderBox.Text)) s.SaveFolder = FolderBox.Text.Trim();
        s.ImageFormat = (FormatBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "png";
        s.JpegQuality = (int)QualitySlider.Value;
        s.StartWithWindows = AutoStartCheck.IsChecked == true;

        s.Save();
        App.Instance.ApplySettings();
        DialogResult = true;
    }
}
