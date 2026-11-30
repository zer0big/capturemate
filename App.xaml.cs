using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using CaptureMate.Services;
using CaptureMate.Views;
using Microsoft.Win32;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace CaptureMate;

public partial class App : Application
{
    const string AppKeyName = "CaptureMate";

    public static AppSettings Settings { get; private set; } = new();
    public static App Instance => (App)Current;
    public static bool IsExiting { get; private set; }

    public HotkeyManager Hotkeys { get; private set; } = null!;

    Mutex? _mutex;
    EventWaitHandle? _showEvent;
    WinForms.NotifyIcon? _tray;
    MainWindow? _main;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _mutex = new Mutex(true, "CaptureMate.SingleInstance", out bool created);
        if (!created)
        {
            try { EventWaitHandle.OpenExisting("CaptureMate.Show").Set(); } catch { /* ignore */ }
            Shutdown();
            return;
        }

        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "CaptureMate.Show");
        new Thread(() =>
        {
            while (_showEvent.WaitOne())
                Dispatcher.BeginInvoke(new Action(ShowMain));
        }) { IsBackground = true }.Start();

        DispatcherUnhandledException += (_, args) =>
        {
            LogError(args.Exception);
            Notify("CaptureMate", "오류: " + args.Exception.Message);
            args.Handled = true;
        };

        Settings = AppSettings.Load();
        Hotkeys = new HotkeyManager();
        CreateTray();
        ApplySettings();

        if (!e.Args.Contains("--tray"))
            ShowMain();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        Hotkeys?.Dispose();
        base.OnExit(e);
    }

    public void ShowMain()
    {
        _main ??= new MainWindow();
        if (!_main.IsVisible) _main.Show();
        if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
        _main.Activate();
    }

    public void ExitApp()
    {
        IsExiting = true;
        if (_tray != null) _tray.Visible = false;
        Shutdown();
    }

    public void Notify(string title, string text)
    {
        _tray?.ShowBalloonTip(3500, title, text, WinForms.ToolTipIcon.Info);
    }

    public void ApplySettings()
    {
        Hotkeys.UnregisterAll();
        var failed = new List<string>();
        foreach (var m in CaptureController.Modes)
        {
            string gesture = Settings.HotkeyOf(m.Mode);
            if (string.IsNullOrWhiteSpace(gesture)) continue;
            var mode = m.Mode;
            if (!Hotkeys.Register(gesture, () => CaptureController.Start(mode)))
                failed.Add($"{m.Title}({gesture})");
        }

        if (failed.Count > 0)
            Notify("단축키 등록 실패", string.Join(", ", failed) + " — 다른 프로그램이 사용 중입니다. 설정에서 변경해 주세요.");

        SetAutoStart(Settings.StartWithWindows);
        RebuildTrayMenu();
    }

    void CreateTray()
    {
        var iconUri = new Uri("pack://application:,,,/CaptureMate;component/Assets/app.ico");
        Drawing.Icon icon;
        using (var stream = GetResourceStream(iconUri).Stream)
            icon = new Drawing.Icon(stream, WinForms.SystemInformation.SmallIconSize);

        _tray = new WinForms.NotifyIcon
        {
            Icon = icon,
            Text = "CaptureMate",
            Visible = true
        };
        _tray.MouseClick += (_, a) =>
        {
            if (a.Button == WinForms.MouseButtons.Left) ShowMain();
        };
    }

    void RebuildTrayMenu()
    {
        if (_tray == null) return;
        var menu = new WinForms.ContextMenuStrip();

        foreach (var m in CaptureController.Modes)
        {
            var mode = m.Mode;
            var item = new WinForms.ToolStripMenuItem(m.Title)
            {
                ShowShortcutKeys = true,
                ShortcutKeyDisplayString = Settings.HotkeyOf(mode)
            };
            item.Click += (_, _) => CaptureController.Start(mode);
            menu.Items.Add(item);
        }

        menu.Items.Add(new WinForms.ToolStripSeparator());
        var open = new WinForms.ToolStripMenuItem("CaptureMate 열기");
        open.Click += (_, _) => ShowMain();
        var folder = new WinForms.ToolStripMenuItem("저장 폴더 열기");
        folder.Click += (_, _) => OpenSaveFolder();
        var settings = new WinForms.ToolStripMenuItem("설정");
        settings.Click += (_, _) => ShowSettings();
        var exit = new WinForms.ToolStripMenuItem("종료");
        exit.Click += (_, _) => ExitApp();
        menu.Items.AddRange(new WinForms.ToolStripItem[] { open, folder, settings, new WinForms.ToolStripSeparator(), exit });

        var old = _tray.ContextMenuStrip;
        _tray.ContextMenuStrip = menu;
        old?.Dispose();
    }

    public void ShowSettings()
    {
        var owner = _main is { IsVisible: true } ? _main : null;
        var win = new SettingsWindow { Owner = owner };
        win.ShowDialog();
    }

    public static void OpenSaveFolder()
    {
        try
        {
            Directory.CreateDirectory(Settings.SaveFolder);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = Settings.SaveFolder,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            LogError(ex);
        }
    }

    static void SetAutoStart(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
            if (key == null) return;
            if (enable && Environment.ProcessPath is { } exe)
                key.SetValue(AppKeyName, $"\"{exe}\" --tray");
            else
                key.DeleteValue(AppKeyName, false);
        }
        catch { /* ignore */ }
    }

    public static void LogError(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(AppSettings.ConfigDir);
            File.AppendAllText(Path.Combine(AppSettings.ConfigDir, "error.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch { /* ignore */ }
    }
}
