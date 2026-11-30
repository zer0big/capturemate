using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using CaptureMate.Services;
using Drawing = System.Drawing;
using IOPath = System.IO.Path;
using SPath = System.Windows.Shapes.Path;
using WinForms = System.Windows.Forms;

namespace CaptureMate.Views;

public partial class EditorWindow : Window
{
    enum Tool { Select, Pen, Line, Arrow, Rect, Ellipse, Highlight, Text, Step, Mosaic, Crop }

    enum StepFormat { Number, Upper, Lower, Roman, Korean }
    enum StepShape { Circle, Rounded, Outline }

    sealed record StepInfo(int Number, StepFormat Format, StepShape Shape, Color Color, double Size);

    static readonly string[] FormatNames = { "1, 2, 3", "A, B, C", "a, b, c", "I, II, III", "가, 나, 다" };
    static readonly string[] ShapeNames = { "채운 원", "둥근 사각", "테두리 원" };
    const string KoreanSeq = "가나다라마바사아자차카타파하";

    const string MosaicTag = "mosaic";

    static readonly Dictionary<Tool, string> Hints = new()
    {
        [Tool.Select] = "도형을 클릭해 선택하고 드래그로 이동합니다. Delete 키로 삭제합니다.",
        [Tool.Pen] = "드래그하여 자유롭게 그립니다.",
        [Tool.Line] = "드래그하여 선을 그립니다. Shift: 45° 고정",
        [Tool.Arrow] = "드래그하여 화살표를 그립니다. Shift: 45° 고정",
        [Tool.Rect] = "드래그하여 사각형을 그립니다. Shift: 정사각형",
        [Tool.Ellipse] = "드래그하여 원을 그립니다. Shift: 정원",
        [Tool.Highlight] = "드래그하여 형광펜 영역을 표시합니다.",
        [Tool.Text] = "클릭 후 글자를 입력하세요. Ctrl+Enter로 확정, Esc로 취소합니다.",
        [Tool.Step] = "클릭하면 번호가 붙고 자동 증가합니다. 번호를 우클릭하면 변경·재정렬, 선택 도구에서 더블클릭하면 번호 수정.",
        [Tool.Mosaic] = "드래그한 영역에 모자이크를 적용합니다. 두께가 클수록 알갱이가 커집니다.",
        [Tool.Crop] = "드래그로 영역을 지정한 뒤 Enter로 자르기, Esc로 취소합니다."
    };

    static readonly Color[] Palette =
    {
        Color.FromRgb(0xE5, 0x39, 0x35), Color.FromRgb(0xFB, 0x8C, 0x00), Color.FromRgb(0xFD, 0xD8, 0x35),
        Color.FromRgb(0x43, 0xA0, 0x47), Color.FromRgb(0x0A, 0x7D, 0x8C), Color.FromRgb(0x1E, 0x88, 0xE5),
        Color.FromRgb(0x8E, 0x24, 0xAA), Color.FromRgb(0x28, 0x30, 0x3A), Colors.White
    };

    BitmapSource _base;
    readonly Image _baseImage = new() { Stretch = Stretch.Fill };
    string? _path;
    bool _dirty, _ready;
    double _zoom = 1, _dpi = 1;
    Tool _tool = Tool.Arrow;
    Color _color = Color.FromRgb(0xE5, 0x39, 0x35);
    Color _hlColor = Color.FromRgb(0xFD, 0xD8, 0x35);

    readonly Stack<(Action Undo, Action Redo)> _undoStack = new();
    readonly Stack<(Action Undo, Action Redo)> _redoStack = new();

    // Interaction state
    bool _dragging, _moved;
    Point _start, _end;
    UIElement? _cur;
    UIElement? _selected;
    Rect? _dragRect, _cropRect;
    double _moveDx0, _moveDy0;
    TextBox? _textBox;
    Point _textPos;
    int _nextNum = 1;
    bool _syncing;

    StepFormat CurFormat => (StepFormat)Math.Max(0, StepFormatBox.SelectedIndex);
    StepShape CurShape => (StepShape)Math.Max(0, StepShapeBox.SelectedIndex);

    Color PenColor => _tool == Tool.Highlight ? _hlColor : _color;
    double Th => ThicknessSlider.Value;
    int W => _base.PixelWidth;
    int H => _base.PixelHeight;

    public EditorWindow(BitmapSource image, string? savedPath = null)
    {
        InitializeComponent();
        _base = ImageUtil.ToBgr32(image);
        _path = savedPath;

        FontBox.ItemsSource = new[] { 14, 18, 24, 32, 48, 64 };
        FontBox.SelectedItem = 24;
        StepFormatBox.ItemsSource = FormatNames;
        StepFormatBox.SelectedIndex = 0;
        StepShapeBox.ItemsSource = ShapeNames;
        StepShapeBox.SelectedIndex = 0;
        NextNumBox.Text = "1";
        BuildColorPanel();
        SetDocument(_base, new List<UIElement>());
        _ready = true;
        ApplyTool();
        UpdateButtons();
    }

    // ---------------------------------------------------------------- document

    void SetDocument(BitmapSource img, List<UIElement> items)
    {
        CommitText();
        _selected = null;
        _cropRect = null;
        _dragRect = null;
        _base = img;
        _baseImage.Source = img;
        _baseImage.Width = img.PixelWidth;
        _baseImage.Height = img.PixelHeight;
        Layer.Width = img.PixelWidth;
        Layer.Height = img.PixelHeight;
        Layer.Children.Clear();
        Layer.Children.Add(_baseImage);
        foreach (var it in items) Layer.Children.Add(it);
        UpdateInfo();
        RefreshOverlay();
    }

    void UpdateInfo()
    {
        InfoText.Text = $"{W} × {H} px";
        Title = _path == null ? "CaptureMate 편집기" : "CaptureMate 편집기 — " + IOPath.GetFileName(_path);
    }

    // ---------------------------------------------------------------- undo / redo

    void Push(Action undo, Action redo)
    {
        _undoStack.Push((undo, redo));
        _redoStack.Clear();
        _dirty = true;
        UpdateButtons();
    }

    void PushAdded(UIElement el)
    {
        Push(() =>
        {
            if (ReferenceEquals(_selected, el)) _selected = null;
            Layer.Children.Remove(el);
            RefreshOverlay();
        },
        () =>
        {
            if (!Layer.Children.Contains(el)) Layer.Children.Add(el);
        });
    }

    void AddElement(UIElement el)
    {
        Layer.Children.Add(el);
        PushAdded(el);
    }

    void UpdateButtons()
    {
        UndoBtn.IsEnabled = _undoStack.Count > 0;
        RedoBtn.IsEnabled = _redoStack.Count > 0;
    }

    void DoUndo()
    {
        CommitText();
        if (_undoStack.Count == 0) return;
        var a = _undoStack.Pop();
        a.Undo();
        _redoStack.Push(a);
        _dirty = true;
        UpdateButtons();
        RefreshOverlay();
    }

    void DoRedo()
    {
        if (_redoStack.Count == 0) return;
        var a = _redoStack.Pop();
        a.Redo();
        _undoStack.Push(a);
        _dirty = true;
        UpdateButtons();
        RefreshOverlay();
    }

    void Undo_Click(object sender, RoutedEventArgs e) => DoUndo();
    void Redo_Click(object sender, RoutedEventArgs e) => DoRedo();

    // ---------------------------------------------------------------- tools / colors

    void BuildColorPanel()
    {
        foreach (var c in Palette)
        {
            var color = c;
            var sw = new Border
            {
                Width = 20,
                Height = 20,
                CornerRadius = new CornerRadius(10),
                Margin = new Thickness(2),
                Background = Br(color),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x8A, 0x96, 0xA0)),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand
            };
            sw.MouseLeftButtonUp += (_, _) => SetColor(color);
            ColorPanel.Children.Add(sw);
        }

        var more = new Button
        {
            Content = "…",
            Width = 22,
            Height = 22,
            Margin = new Thickness(3, 0, 0, 0),
            Padding = new Thickness(0),
            ToolTip = "다른 색상 선택",
            Cursor = Cursors.Hand
        };
        more.Click += (_, _) =>
        {
            using var dlg = new WinForms.ColorDialog
            {
                FullOpen = true,
                Color = Drawing.Color.FromArgb(PenColor.R, PenColor.G, PenColor.B)
            };
            if (dlg.ShowDialog() == WinForms.DialogResult.OK)
                SetColor(Color.FromRgb(dlg.Color.R, dlg.Color.G, dlg.Color.B));
        };
        ColorPanel.Children.Add(more);
    }

    void SetColor(Color c)
    {
        if (_tool == Tool.Highlight) _hlColor = c; else _color = c;
        CurColor.Background = Br(PenColor);
    }

    void Tool_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        if (sender is RadioButton rb && rb.Tag is string t && Enum.TryParse(t, out Tool tool))
        {
            _tool = tool;
            ApplyTool();
        }
    }

    void ApplyTool()
    {
        CommitText();
        _cropRect = null;
        _dragRect = null;
        if (_tool != Tool.Select) _selected = null;
        Stage.Cursor = _tool switch
        {
            Tool.Select => Cursors.Arrow,
            Tool.Text => Cursors.IBeam,
            _ => Cursors.Cross
        };
        HintText.Text = Hints[_tool];
        CurColor.Background = Br(PenColor);
        RefreshOverlay();
    }

    void Thickness_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_ready) return;
        ThickText.Text = ((int)ThicknessSlider.Value).ToString();
    }

    static Brush Br(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    Effect? ShadowEffect() => ShadowCheck.IsChecked == true
        ? new DropShadowEffect { Color = Colors.Black, BlurRadius = 6, ShadowDepth = 2, Opacity = 0.5 }
        : null;

    // ---------------------------------------------------------------- mouse

    Point ClampPoint(Point p) => new(Math.Clamp(p.X, 0, W), Math.Clamp(p.Y, 0, H));

    void Stage_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_textBox != null)
        {
            if (_textBox.IsMouseOver) return;
            CommitText();
        }

        Point p = ClampPoint(e.GetPosition(Layer));
        _start = _end = p;
        _moved = false;
        _cur = null;

        switch (_tool)
        {
            case Tool.Select:
                _selected = HitElement(e.GetPosition(Layer));
                if (_selected is Grid sg && sg.Tag is StepInfo si0)
                {
                    SyncStepCombos(si0);
                    if (e.ClickCount == 2)
                    {
                        RefreshOverlay();
                        EditStepNumber(sg);
                        e.Handled = true;
                        return;
                    }
                }
                if (_selected != null && !IsMosaic(_selected))
                {
                    var tt = _selected.RenderTransform as TranslateTransform;
                    _moveDx0 = tt?.X ?? 0;
                    _moveDy0 = tt?.Y ?? 0;
                    _dragging = true;
                }
                RefreshOverlay();
                break;

            case Tool.Text:
                BeginText(p);
                e.Handled = true;
                return;

            case Tool.Step:
                AddStep(p);
                e.Handled = true;
                return;

            case Tool.Mosaic:
            case Tool.Crop:
                _dragRect = new Rect(p, new Size(0, 0));
                _cropRect = null;
                _dragging = true;
                break;

            default:
                _cur = CreatePreview(p);
                if (_cur != null)
                {
                    Layer.Children.Add(_cur);
                    _dragging = true;
                }
                break;
        }

        if (_dragging) Stage.CaptureMouse();
        e.Handled = true;
    }

    UIElement? CreatePreview(Point p)
    {
        bool fill = FillCheck.IsChecked == true;
        switch (_tool)
        {
            case Tool.Pen:
            {
                var pl = new Polyline
                {
                    StrokeLineJoin = PenLineJoin.Round,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round
                };
                StyleStroke(pl);
                pl.Points.Add(p);
                pl.Points.Add(new Point(p.X + 0.1, p.Y));
                return pl;
            }
            case Tool.Line:
            {
                var ln = new Line
                {
                    X1 = p.X, Y1 = p.Y, X2 = p.X, Y2 = p.Y,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round
                };
                StyleStroke(ln);
                return ln;
            }
            case Tool.Arrow:
            {
                var ar = new SPath { Fill = Br(PenColor), StrokeLineJoin = PenLineJoin.Round };
                StyleStroke(ar);
                return ar;
            }
            case Tool.Rect:
            case Tool.Ellipse:
            {
                Shape s = _tool == Tool.Rect ? new Rectangle() : new Ellipse();
                StyleStroke(s);
                if (fill) s.Fill = Br(PenColor);
                Canvas.SetLeft(s, p.X);
                Canvas.SetTop(s, p.Y);
                return s;
            }
            case Tool.Highlight:
            {
                var r = new Rectangle { Fill = Br(Color.FromArgb(0x66, _hlColor.R, _hlColor.G, _hlColor.B)) };
                Canvas.SetLeft(r, p.X);
                Canvas.SetTop(r, p.Y);
                return r;
            }
        }
        return null;
    }

    void StyleStroke(Shape s)
    {
        s.Stroke = Br(PenColor);
        s.StrokeThickness = Th;
        s.Effect = ShadowEffect();
    }

    void Stage_MouseMove(object sender, MouseEventArgs e)
    {
        Point raw = e.GetPosition(Layer);
        Point p = ClampPoint(raw);
        if (!_dragging)
        {
            PosText.Text = $"{(int)p.X}, {(int)p.Y}";
            return;
        }

        _end = p;
        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;

        switch (_tool)
        {
            case Tool.Select:
                if (_selected != null)
                {
                    double dx = p.X - _start.X, dy = p.Y - _start.Y;
                    if (!_moved && Math.Abs(dx) + Math.Abs(dy) < 2) break;
                    _moved = true;
                    _selected.RenderTransform = new TranslateTransform(_moveDx0 + dx, _moveDy0 + dy);
                    RefreshOverlay();
                }
                break;

            case Tool.Pen:
                ((Polyline)_cur!).Points.Add(p);
                break;

            case Tool.Line:
            {
                var end = shift ? Snap45(_start, p) : p;
                _end = end;
                var l = (Line)_cur!;
                l.X2 = end.X;
                l.Y2 = end.Y;
                break;
            }
            case Tool.Arrow:
            {
                var end = shift ? Snap45(_start, p) : p;
                _end = end;
                SetArrow((SPath)_cur!, _start, end, Th);
                break;
            }
            case Tool.Rect:
            case Tool.Ellipse:
            case Tool.Highlight:
            {
                var r = MakeRect(_start, p, shift && _tool != Tool.Highlight);
                var fe = (FrameworkElement)_cur!;
                Canvas.SetLeft(fe, r.X);
                Canvas.SetTop(fe, r.Y);
                fe.Width = r.Width;
                fe.Height = r.Height;
                break;
            }
            case Tool.Mosaic:
            case Tool.Crop:
                _dragRect = MakeRect(_start, p, false);
                PosText.Text = $"{(int)_dragRect.Value.Width} × {(int)_dragRect.Value.Height}";
                RefreshOverlay();
                return;
        }

        PosText.Text = $"{(int)p.X}, {(int)p.Y}";
    }

    void Stage_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        Stage.ReleaseMouseCapture();

        switch (_tool)
        {
            case Tool.Select:
                if (_selected != null && _moved)
                {
                    var el = _selected;
                    double ox = _moveDx0, oy = _moveDy0;
                    var tt = el.RenderTransform as TranslateTransform;
                    double nx = tt?.X ?? 0, ny = tt?.Y ?? 0;
                    Push(() => { el.RenderTransform = new TranslateTransform(ox, oy); },
                         () => { el.RenderTransform = new TranslateTransform(nx, ny); });
                }
                break;

            case Tool.Pen:
                PushAdded(_cur!);
                break;

            case Tool.Line:
            case Tool.Arrow:
                if ((_end - _start).Length < 3) Layer.Children.Remove(_cur);
                else PushAdded(_cur!);
                break;

            case Tool.Rect:
            case Tool.Ellipse:
            case Tool.Highlight:
            {
                var fe = (FrameworkElement)_cur!;
                if (fe.Width < 3 || fe.Height < 3) Layer.Children.Remove(fe);
                else PushAdded(fe);
                break;
            }
            case Tool.Mosaic:
                ApplyMosaic();
                break;

            case Tool.Crop:
                if (_dragRect is Rect r && r.Width >= 4 && r.Height >= 4)
                {
                    _cropRect = r;
                    HintText.Text = $"자르기 영역 {(int)r.Width} × {(int)r.Height} px — Enter로 적용, Esc로 취소";
                }
                _dragRect = null;
                RefreshOverlay();
                break;
        }

        _cur = null;
    }

    static Rect MakeRect(Point a, Point b, bool square)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        if (square)
        {
            double s = Math.Max(Math.Abs(dx), Math.Abs(dy));
            dx = dx < 0 ? -s : s;
            dy = dy < 0 ? -s : s;
        }
        return new Rect(Math.Min(a.X, a.X + dx), Math.Min(a.Y, a.Y + dy), Math.Abs(dx), Math.Abs(dy));
    }

    static Point Snap45(Point a, Point b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        double len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1e-6) return b;
        double step = Math.PI / 4;
        double ang = Math.Round(Math.Atan2(dy, dx) / step) * step;
        return new Point(a.X + len * Math.Cos(ang), a.Y + len * Math.Sin(ang));
    }

    static void SetArrow(SPath path, Point a, Point b, double th)
    {
        Vector v = b - a;
        double len = v.Length;
        if (len < 1)
        {
            path.Data = Geometry.Empty;
            return;
        }
        v.Normalize();
        double head = Math.Min(Math.Max(14, th * 4.5), len);
        double half = head * 0.45;
        Point baseC = b - v * head;
        var n = new Vector(-v.Y, v.X);

        var shaft = new PathFigure { StartPoint = a, IsClosed = false, IsFilled = false };
        shaft.Segments.Add(new LineSegment(baseC + v, true));
        var tip = new PathFigure { StartPoint = b, IsClosed = true, IsFilled = true };
        tip.Segments.Add(new LineSegment(baseC + n * half, true));
        tip.Segments.Add(new LineSegment(baseC - n * half, true));

        var g = new PathGeometry();
        g.Figures.Add(shaft);
        g.Figures.Add(tip);
        path.Data = g;
    }

    // ---------------------------------------------------------------- select / hit test

    static bool IsMosaic(UIElement el) => (el as FrameworkElement)?.Tag as string == MosaicTag;

    UIElement? HitElement(Point p)
    {
        UIElement? found = null;
        VisualTreeHelper.HitTest(Layer, null, result =>
        {
            DependencyObject? v = result.VisualHit;
            while (v != null && !ReferenceEquals(VisualTreeHelper.GetParent(v), Layer))
                v = VisualTreeHelper.GetParent(v);
            if (v is UIElement el && !ReferenceEquals(el, _baseImage) && !ReferenceEquals(el, _textBox))
            {
                found = el;
                return HitTestResultBehavior.Stop;
            }
            return HitTestResultBehavior.Continue;
        }, new GeometryHitTestParameters(new EllipseGeometry(p, 6, 6)));
        return found;
    }

    Rect BoundsOf(UIElement el)
    {
        var b = VisualTreeHelper.GetDescendantBounds(el);
        if (b.IsEmpty) return Rect.Empty;
        try { return el.TransformToAncestor(Layer).TransformBounds(b); }
        catch { return Rect.Empty; }
    }

    void DeleteSelected()
    {
        var el = _selected;
        if (el == null) return;
        int idx = Layer.Children.IndexOf(el);
        if (idx < 0) return;
        Layer.Children.Remove(el);
        _selected = null;
        Push(() => { if (!Layer.Children.Contains(el)) Layer.Children.Insert(Math.Min(idx, Layer.Children.Count), el); },
             () =>
             {
                 if (ReferenceEquals(_selected, el)) _selected = null;
                 Layer.Children.Remove(el);
             });
        if (el is FrameworkElement { Tag: StepInfo }) SetNext(NextStepNumber());
        RefreshOverlay();
    }

    // ---------------------------------------------------------------- text

    void BeginText(Point p)
    {
        _textPos = p;
        int size = FontBox.SelectedItem is int s ? s : 24;
        var tb = new TextBox
        {
            MinWidth = 80,
            FontSize = size,
            FontFamily = new FontFamily("Segoe UI, Malgun Gothic"),
            FontWeight = FontWeights.SemiBold,
            Foreground = Br(_color),
            CaretBrush = Br(_color),
            Background = new SolidColorBrush(Color.FromArgb(40, 128, 128, 128)),
            BorderBrush = (Brush)FindResource("Accent"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(0),
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap
        };
        Canvas.SetLeft(tb, p.X - 1);
        Canvas.SetTop(tb, p.Y - 1);
        tb.PreviewKeyDown += TextBox_PreviewKeyDown;
        tb.LostFocus += (_, _) => CommitText();
        _textBox = tb;
        Layer.Children.Add(tb);
        Dispatcher.BeginInvoke(() =>
        {
            tb.Focus();
            Keyboard.Focus(tb);
        }, DispatcherPriority.Input);
    }

    void TextBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            var tb = _textBox;
            _textBox = null;
            if (tb != null) Layer.Children.Remove(tb);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            CommitText();
            e.Handled = true;
        }
    }

    void CommitText()
    {
        var tb = _textBox;
        if (tb == null) return;
        _textBox = null;
        Layer.Children.Remove(tb);

        string text = tb.Text.TrimEnd();
        if (text.Length == 0) return;

        var t = new TextBlock
        {
            Text = text,
            FontSize = tb.FontSize,
            FontFamily = tb.FontFamily,
            FontWeight = FontWeights.SemiBold,
            Foreground = tb.Foreground,
            Background = Brushes.Transparent,
            Effect = ShadowEffect()
        };
        Canvas.SetLeft(t, _textPos.X);
        Canvas.SetTop(t, _textPos.Y);
        AddElement(t);
    }

    // ---------------------------------------------------------------- step numbers

    static string FormatLabel(int n, StepFormat f)
    {
        if (n <= 0) return n.ToString();
        switch (f)
        {
            case StepFormat.Upper:
            case StepFormat.Lower:
            {
                char baseCh = f == StepFormat.Upper ? 'A' : 'a';
                string s = "";
                for (int m = n; m > 0; m /= 26)
                {
                    m--;
                    s = (char)(baseCh + m % 26) + s;
                }
                return s;
            }
            case StepFormat.Roman:
            {
                if (n > 3999) return n.ToString();
                int[] v = { 1000, 900, 500, 400, 100, 90, 50, 40, 10, 9, 5, 4, 1 };
                string[] r = { "M", "CM", "D", "CD", "C", "XC", "L", "XL", "X", "IX", "V", "IV", "I" };
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < v.Length; i++)
                    while (n >= v[i]) { sb.Append(r[i]); n -= v[i]; }
                return sb.ToString();
            }
            case StepFormat.Korean:
                return n <= KoreanSeq.Length ? KoreanSeq[n - 1].ToString() : n.ToString();
            default:
                return n.ToString();
        }
    }

    static bool TryParseLabel(string? text, StepFormat f, out int n)
    {
        n = 0;
        text = text?.Trim();
        if (string.IsNullOrEmpty(text)) return false;
        if (int.TryParse(text, out n)) return n >= 1 && n <= 9999;

        if ((f == StepFormat.Upper || f == StepFormat.Lower) && text.All(char.IsAsciiLetter))
        {
            int v = 0;
            foreach (char ch in text.ToUpperInvariant()) v = v * 26 + (ch - 'A' + 1);
            n = v;
            return n >= 1 && n <= 9999;
        }
        if (f == StepFormat.Korean && text.Length == 1 && KoreanSeq.Contains(text[0]))
        {
            n = KoreanSeq.IndexOf(text[0]) + 1;
            return true;
        }
        n = 0;
        return false;
    }

    int NextStepNumber()
    {
        int max = 0;
        foreach (UIElement c in Layer.Children)
            if ((c as FrameworkElement)?.Tag is StepInfo s) max = Math.Max(max, s.Number);
        return max + 1;
    }

    void SetNext(int n)
    {
        _nextNum = Math.Max(1, n);
        NextNumBox.Text = FormatLabel(_nextNum, CurFormat);
    }

    /// <summary>Reads the "next number" box (the user may have typed into it).</summary>
    int ReadNext()
    {
        if (TryParseLabel(NextNumBox.Text, CurFormat, out int n)) _nextNum = n;
        NextNumBox.Text = FormatLabel(_nextNum, CurFormat);
        return _nextNum;
    }

    static void BuildStepVisual(Grid g, StepInfo info)
    {
        g.Children.Clear();
        g.Width = g.Height = info.Size;
        g.Tag = info;

        var c = info.Color;
        double lum = 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;
        var ink = Color.FromRgb(0x28, 0x30, 0x3A);
        Color onFill = lum > 160 ? ink : Colors.White;

        Shape bg = info.Shape == StepShape.Rounded
            ? new Rectangle { RadiusX = info.Size * 0.24, RadiusY = info.Size * 0.24 }
            : new Ellipse();

        Color textColor;
        if (info.Shape == StepShape.Outline)
        {
            Color line = lum > 215 ? ink : c;
            bg.Fill = Brushes.White;
            bg.Stroke = Br(line);
            bg.StrokeThickness = Math.Max(2, info.Size * 0.1);
            textColor = line;
        }
        else
        {
            bg.Fill = Br(c);
            bg.Stroke = Br(onFill);
            bg.StrokeThickness = 1.5;
            textColor = onFill;
        }
        g.Children.Add(bg);

        string text = FormatLabel(info.Number, info.Format);
        double factor = text.Length <= 1 ? 0.52 : text.Length == 2 ? 0.42 : 0.32;
        g.Children.Add(new TextBlock
        {
            Text = text,
            FontSize = info.Size * factor,
            FontFamily = new FontFamily("Segoe UI, Malgun Gothic"),
            FontWeight = FontWeights.Bold,
            Foreground = Br(textColor),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        });
    }

    void AddStep(Point p)
    {
        int n = ReadNext();
        var info = new StepInfo(n, CurFormat, CurShape, PenColor, 18 + Th * 3);
        var g = new Grid { Effect = ShadowEffect() };
        BuildStepVisual(g, info);
        Canvas.SetLeft(g, p.X - info.Size / 2);
        Canvas.SetTop(g, p.Y - info.Size / 2);
        Layer.Children.Add(g);
        Push(() =>
        {
            if (ReferenceEquals(_selected, g)) _selected = null;
            Layer.Children.Remove(g);
            SetNext(n);
        },
        () =>
        {
            if (!Layer.Children.Contains(g)) Layer.Children.Add(g);
            SetNext(n + 1);
        });
        SetNext(n + 1);
    }

    void ChangeStep(Grid g, StepInfo next)
    {
        if (g.Tag is not StepInfo old || old == next) return;
        BuildStepVisual(g, next);
        Push(() => { BuildStepVisual(g, old); RefreshOverlay(); },
             () => { BuildStepVisual(g, next); RefreshOverlay(); });
        RefreshOverlay();
    }

    void EditStepNumber(Grid g)
    {
        if (g.Tag is not StepInfo si) return;
        string? input = PromptWindow.Ask(this, "번호 변경", "새 번호 (숫자 또는 문자)", FormatLabel(si.Number, si.Format));
        if (input == null) return;
        if (!TryParseLabel(input, si.Format, out int n))
        {
            HintText.Text = "올바른 번호가 아닙니다. 1 이상의 숫자(알파벳 형식은 문자도 가능)를 입력하세요.";
            return;
        }
        ChangeStep(g, si with { Number = n });
        SetNext(NextStepNumber());
    }

    void RenumberAll()
    {
        var steps = Layer.Children.OfType<Grid>().Where(g => g.Tag is StepInfo).ToList();
        if (steps.Count == 0) return;
        var olds = steps.Select(g => (StepInfo)g.Tag).ToList();
        var news = olds.Select((s, i) => s with { Number = i + 1 }).ToList();

        void Apply(List<StepInfo> infos)
        {
            for (int i = 0; i < steps.Count; i++) BuildStepVisual(steps[i], infos[i]);
            RefreshOverlay();
        }

        Apply(news);
        Push(() => Apply(olds), () => Apply(news));
        SetNext(steps.Count + 1);
        HintText.Text = $"번호 {steps.Count}개를 1부터 다시 매겼습니다.";
    }

    void SyncStepCombos(StepInfo si)
    {
        _syncing = true;
        StepFormatBox.SelectedIndex = (int)si.Format;
        StepShapeBox.SelectedIndex = (int)si.Shape;
        _syncing = false;
    }

    void StepStyle_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _syncing) return;
        if (_tool == Tool.Select && _selected is Grid g && g.Tag is StepInfo si)
            ChangeStep(g, si with { Format = CurFormat, Shape = CurShape });
        NextNumBox.Text = FormatLabel(_nextNum, CurFormat);
    }

    void Stage_RightDown(object sender, MouseButtonEventArgs e)
    {
        if (_textBox != null) CommitText();
        var el = HitElement(e.GetPosition(Layer));
        _selected = el;
        if (el is Grid g && g.Tag is StepInfo si) SyncStepCombos(si);
        RefreshOverlay();

        var menu = new ContextMenu { PlacementTarget = Stage };
        void Add(string header, Action act)
        {
            var mi = new MenuItem { Header = header };
            mi.Click += (_, _) => act();
            menu.Items.Add(mi);
        }

        if (el is Grid sg && sg.Tag is StepInfo cur)
        {
            Add("번호 변경…", () => EditStepNumber(sg));
            Add("번호 +1", () => { ChangeStep(sg, cur with { Number = cur.Number + 1 }); });
            if (cur.Number > 1) Add("번호 −1", () => { ChangeStep(sg, cur with { Number = cur.Number - 1 }); });
        }
        if (Layer.Children.OfType<Grid>().Any(x => x.Tag is StepInfo))
        {
            if (menu.Items.Count > 0) menu.Items.Add(new Separator());
            Add("모든 번호 1부터 다시 매기기", RenumberAll);
        }
        if (el != null)
        {
            if (menu.Items.Count > 0) menu.Items.Add(new Separator());
            Add("삭제", DeleteSelected);
        }

        if (menu.Items.Count > 0) menu.IsOpen = true;
        e.Handled = true;
    }

    // ---------------------------------------------------------------- mosaic / crop

    void ApplyMosaic()
    {
        var r = _dragRect;
        _dragRect = null;
        RefreshOverlay();
        if (r is not Rect rect || rect.Width < 4 || rect.Height < 4) return;

        int cell = Math.Max(6, (int)Th * 3);
        int x0 = (int)(Math.Floor(rect.X / cell) * cell);
        int y0 = (int)(Math.Floor(rect.Y / cell) * cell);
        int x1 = Math.Min(W, (int)(Math.Ceiling((rect.X + rect.Width) / cell) * cell));
        int y1 = Math.Min(H, (int)(Math.Ceiling((rect.Y + rect.Height) / cell) * cell));
        if (x1 - x0 < 1 || y1 - y0 < 1) return;

        var ir = new Int32Rect(x0, y0, x1 - x0, y1 - y0);
        var img = new Image
        {
            Source = MakeMosaic(ir, cell),
            Width = ir.Width,
            Height = ir.Height,
            Stretch = Stretch.Fill,
            Tag = MosaicTag
        };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.NearestNeighbor);
        Canvas.SetLeft(img, ir.X);
        Canvas.SetTop(img, ir.Y);
        AddElement(img);
    }

    BitmapSource MakeMosaic(Int32Rect r, int cell)
    {
        int stride = r.Width * 4;
        var src = new byte[stride * r.Height];
        _base.CopyPixels(r, src, stride, 0);

        int cx = (r.Width + cell - 1) / cell;
        int cy = (r.Height + cell - 1) / cell;
        var dst = new byte[cx * cy * 4];

        for (int gy = 0; gy < cy; gy++)
        {
            for (int gx = 0; gx < cx; gx++)
            {
                long b = 0, g = 0, rr = 0;
                int count = 0;
                int yEnd = Math.Min(r.Height, (gy + 1) * cell);
                int xEnd = Math.Min(r.Width, (gx + 1) * cell);
                for (int y = gy * cell; y < yEnd; y++)
                {
                    int row = y * stride;
                    for (int x = gx * cell; x < xEnd; x++)
                    {
                        int i = row + x * 4;
                        b += src[i];
                        g += src[i + 1];
                        rr += src[i + 2];
                        count++;
                    }
                }
                int o = (gy * cx + gx) * 4;
                if (count == 0) count = 1;
                dst[o] = (byte)(b / count);
                dst[o + 1] = (byte)(g / count);
                dst[o + 2] = (byte)(rr / count);
                dst[o + 3] = 255;
            }
        }

        var bmp = BitmapSource.Create(cx, cy, 96, 96, PixelFormats.Bgr32, null, dst, cx * 4);
        bmp.Freeze();
        return bmp;
    }

    void ApplyCrop()
    {
        if (_cropRect is not Rect cr) return;
        int x = (int)Math.Round(cr.X), y = (int)Math.Round(cr.Y);
        int w = Math.Min(W - x, (int)Math.Round(cr.Width));
        int h = Math.Min(H - y, (int)Math.Round(cr.Height));
        if (w < 4 || h < 4) return;

        var oldBase = _base;
        var oldItems = Layer.Children.Cast<UIElement>().Skip(1).ToList();
        var cropped = ImageUtil.Crop(RenderResult(), new Int32Rect(x, y, w, h));

        SetDocument(cropped, new List<UIElement>());
        Push(() => SetDocument(oldBase, oldItems),
             () => SetDocument(cropped, new List<UIElement>()));
        HintText.Text = Hints[_tool];
    }

    // ---------------------------------------------------------------- overlay

    void RefreshOverlay()
    {
        if (Overlay == null) return;
        Overlay.Children.Clear();
        double px = _dpi / _zoom;

        if (_selected != null)
        {
            var b = BoundsOf(_selected);
            if (!b.IsEmpty)
            {
                b.Inflate(3, 3);
                AddDashedRect(b, px);
            }
        }

        if (_tool == Tool.Crop && (_dragRect ?? _cropRect) is Rect cr)
        {
            var dim = Br(Color.FromArgb(0x99, 0, 0, 0));
            AddOverlayRect(new Rect(0, 0, W, cr.Top), dim);
            AddOverlayRect(new Rect(0, cr.Bottom, W, Math.Max(0, H - cr.Bottom)), dim);
            AddOverlayRect(new Rect(0, cr.Top, cr.Left, cr.Height), dim);
            AddOverlayRect(new Rect(cr.Right, cr.Top, Math.Max(0, W - cr.Right), cr.Height), dim);
            AddDashedRect(cr, px);
        }
        else if (_dragRect is Rect dr)
        {
            AddDashedRect(dr, px);
        }
    }

    void AddOverlayRect(Rect r, Brush fill)
    {
        if (r.Width <= 0 || r.Height <= 0) return;
        var rect = new Rectangle { Width = r.Width, Height = r.Height, Fill = fill };
        Canvas.SetLeft(rect, r.X);
        Canvas.SetTop(rect, r.Y);
        Overlay.Children.Add(rect);
    }

    void AddDashedRect(Rect r, double px)
    {
        var under = new Rectangle
        {
            Width = r.Width, Height = r.Height,
            Stroke = Brushes.White, StrokeThickness = px * 1.5
        };
        var over = new Rectangle
        {
            Width = r.Width, Height = r.Height,
            Stroke = (Brush)FindResource("Accent"), StrokeThickness = px * 1.5,
            StrokeDashArray = new DoubleCollection { 4, 3 }
        };
        foreach (var s in new[] { under, over })
        {
            Canvas.SetLeft(s, r.X);
            Canvas.SetTop(s, r.Y);
            Overlay.Children.Add(s);
        }
    }

    // ---------------------------------------------------------------- zoom

    void Window_Loaded(object sender, RoutedEventArgs e)
    {
        _dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        FitZoom();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        _dpi = newDpi.DpiScaleX;
        SetZoom(_zoom);
    }

    void SetZoom(double z)
    {
        _zoom = Math.Clamp(z, 0.05, 8);
        double s = _zoom / _dpi;
        Stage.LayoutTransform = new ScaleTransform(s, s);
        ZoomText.Text = $"{Math.Round(_zoom * 100)}%";
        RenderOptions.SetBitmapScalingMode(_baseImage, _zoom >= 1 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
        RefreshOverlay();
    }

    void FitZoom()
    {
        double availW = Scroller.ActualWidth - 48 - 20;
        double availH = Scroller.ActualHeight - 48 - 20;
        double z = 1;
        if (availW > 0 && availH > 0)
            z = Math.Min(1, Math.Min(availW * _dpi / W, availH * _dpi / H));
        SetZoom(Math.Max(z, 0.05));
    }

    void ZoomIn_Click(object sender, RoutedEventArgs e) => SetZoom(_zoom * 1.25);
    void ZoomOut_Click(object sender, RoutedEventArgs e) => SetZoom(_zoom / 1.25);
    void ZoomFit_Click(object sender, RoutedEventArgs e) => FitZoom();
    void Zoom100_Click(object sender, RoutedEventArgs e) => SetZoom(1);

    void Scroller_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        SetZoom(_zoom * (e.Delta > 0 ? 1.1 : 1 / 1.1));
        e.Handled = true;
    }

    // ---------------------------------------------------------------- output

    BitmapSource RenderResult()
    {
        CommitText();
        int w = W, h = H;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            var vb = new VisualBrush(Layer)
            {
                Stretch = Stretch.Fill,
                ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = new Rect(0, 0, w, h),
                ViewportUnits = BrushMappingMode.Absolute,
                Viewport = new Rect(0, 0, w, h)
            };
            dc.DrawRectangle(vb, null, new Rect(0, 0, w, h));
        }
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        return ImageUtil.ToBgr32(rtb);
    }

    bool SaveCore(bool saveAs)
    {
        try
        {
            string? target = _path;
            if (saveAs)
            {
                var dlg = new Microsoft.Win32.SaveFileDialog
                {
                    Filter = "PNG 이미지|*.png|JPEG 이미지|*.jpg|비트맵|*.bmp",
                    FilterIndex = App.Settings.ImageFormat == "jpg" ? 2 : 1,
                    AddExtension = true,
                    DefaultExt = App.Settings.ImageFormat == "jpg" ? "jpg" : "png",
                    FileName = target != null ? IOPath.GetFileName(target) : IOPath.GetFileName(ImageUtil.NextAutoPath()),
                    InitialDirectory = System.IO.Directory.Exists(App.Settings.SaveFolder) ? App.Settings.SaveFolder : null
                };
                if (dlg.ShowDialog(this) != true) return false;
                target = dlg.FileName;
            }
            target ??= ImageUtil.NextAutoPath();

            ImageUtil.Save(RenderResult(), target);
            _path = target;
            _dirty = false;
            UpdateInfo();
            HintText.Text = "저장됨: " + target;
            return true;
        }
        catch (Exception ex)
        {
            App.LogError(ex);
            MessageBox.Show(this, "저장하지 못했습니다.\n" + ex.Message, "CaptureMate", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    void Save_Click(object sender, RoutedEventArgs e) => SaveCore(false);
    void SaveAs_Click(object sender, RoutedEventArgs e) => SaveCore(true);

    void Copy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ImageUtil.CopyToClipboard(RenderResult());
            _dirty = false;
            HintText.Text = "클립보드에 복사했습니다.";
        }
        catch (Exception ex)
        {
            App.LogError(ex);
        }
    }

    void Pin_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            new PinWindow(RenderResult()).Show();
            _dirty = false;
        }
        catch (Exception ex)
        {
            App.LogError(ex);
        }
    }

    async void Ocr_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            HintText.Text = "텍스트 인식 중…";
            var img = RenderResult();
            string text = await OcrService.RecognizeAsync(img);
            if (string.IsNullOrWhiteSpace(text))
            {
                HintText.Text = "인식된 텍스트가 없습니다.";
                return;
            }
            HintText.Text = "텍스트를 인식했습니다.";
            new OcrResultWindow(text) { Owner = this }.Show();
        }
        catch (Exception ex)
        {
            App.LogError(ex);
            HintText.Text = "텍스트 인식에 실패했습니다.";
            MessageBox.Show(this, "텍스트 인식에 실패했습니다.\n" + ex.Message, "CaptureMate");
        }
    }

    void NewCapture_Click(object sender, RoutedEventArgs e) => CaptureController.Start(Services.CaptureMode.Region);

    // ---------------------------------------------------------------- keyboard / closing

    void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox) return;

        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (ctrl && key == Key.S)
        {
            SaveCore(shift);
            e.Handled = true;
        }
        else if (ctrl && key == Key.C)
        {
            Copy_Click(this, e);
            e.Handled = true;
        }
        else if (ctrl && key == Key.Z)
        {
            if (shift) DoRedo(); else DoUndo();
            e.Handled = true;
        }
        else if (ctrl && key == Key.Y)
        {
            DoRedo();
            e.Handled = true;
        }
        else if ((key == Key.Delete || key == Key.Back) && _selected != null)
        {
            DeleteSelected();
            e.Handled = true;
        }
        else if (key == Key.Enter && _tool == Tool.Crop && _cropRect != null)
        {
            ApplyCrop();
            e.Handled = true;
        }
        else if (key == Key.Escape)
        {
            if (_tool == Tool.Crop && (_cropRect != null || _dragRect != null))
            {
                _cropRect = null;
                _dragRect = null;
                HintText.Text = Hints[_tool];
                RefreshOverlay();
                e.Handled = true;
            }
            else if (_selected != null)
            {
                _selected = null;
                RefreshOverlay();
                e.Handled = true;
            }
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        CommitText();
        if (_dirty)
        {
            var r = MessageBox.Show(this, "변경 내용을 저장할까요?", "CaptureMate",
                MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (r == MessageBoxResult.Cancel || (r == MessageBoxResult.Yes && !SaveCore(false)))
            {
                e.Cancel = true;
                return;
            }
        }
        base.OnClosing(e);
    }
}
