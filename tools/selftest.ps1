$ErrorActionPreference = 'Stop'
$dir = Get-ChildItem "$PSScriptRoot\..\bin\Release" -Recurse -Filter CaptureMate.dll | Select-Object -First 1
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase, System.Xaml
[void][System.Reflection.Assembly]::LoadFrom($dir.FullName)
try {
    $app = New-Object CaptureMate.App
    $app.InitializeComponent()
    $bmp = [System.Windows.Media.Imaging.BitmapSource]::Create(400, 300, 96, 96, [System.Windows.Media.PixelFormats]::Bgr32, $null, (New-Object byte[] (400*4*300)), 1600)
    $ed = New-Object CaptureMate.Views.EditorWindow($bmp, $null)
    $ed.Show()
    $ed.Dispatcher.Invoke([Action]{}, 'Background')
    "editor ok: $($ed.Title)"
    $ed.Close()
    $st = New-Object CaptureMate.Views.SettingsWindow
    $st.Show()
    $st.Dispatcher.Invoke([Action]{}, 'Background')
    "settings ok"
    $st.Close()
    $mw = New-Object CaptureMate.Views.MainWindow
    $mw.Show()
    $mw.Dispatcher.Invoke([Action]{}, 'Background')
    "main ok"
    [Environment]::Exit(0)
} catch {
    $_.Exception.ToString()
    if ($_.Exception.InnerException) { $_.Exception.InnerException.ToString() }
    [Environment]::Exit(1)
}
