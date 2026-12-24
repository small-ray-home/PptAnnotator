using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using PptAnnotator.Models;
using PptAnnotator.Services;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using Point = System.Windows.Point;

namespace PptAnnotator.Windows;

public partial class OverlayWindow : Window
{
    private IntPtr _hwnd;
    private AppSettings _settings;
    private ToolMode _toolMode = ToolMode.Mouse;
    private SlideInkEntry? _currentEntry;
    private readonly StrokeCollection _whiteboardStrokes = new();
    private bool _isWhiteboardActive;

    private readonly HashSet<int> _palmTouchIds = new();
    private readonly Dictionary<int, Point> _lastPalmPoints = new();
    private InkCanvasEditingMode _savedEditingMode = InkCanvasEditingMode.None;
    private bool _isPalmErasing;

    public event Action? CanvasInputStarted;

    public IntPtr Hwnd => _hwnd;
    public bool IsWhiteboardActive => _isWhiteboardActive;

    public OverlayWindow(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;
        Stylus.SetIsPressAndHoldEnabled(this, false);
        Stylus.SetIsFlicksEnabled(this, false);
        SourceInitialized += OnSourceInitialized;
        SizeChanged += OnSizeChanged;
        // Do not mark handled: drawing/clicking must continue as normal.
        Canvas.PreviewMouseLeftButtonDown += (_, _) => CanvasInputStarted?.Invoke();
        Canvas.PreviewTouchDown += (_, _) => CanvasInputStarted?.Invoke();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        NativeMethods.AddWindowExStyle(_hwnd, NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE);

        var source = HwndSource.FromHwnd(_hwnd);
        source?.AddHook(WndProc);

        ApplyToolState();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_MOUSEACTIVATE)
        {
            handled = true;
            return new IntPtr(NativeMethods.MA_NOACTIVATE);
        }
        if (msg == NativeMethods.WM_POINTERACTIVATE)
        {
            handled = true;
            return new IntPtr(NativeMethods.PA_NOACTIVATE);
        }
        return IntPtr.Zero;
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_currentEntry is not null && ActualWidth > 10 && ActualHeight > 10)
        {
            _currentEntry.CanvasWidth = ActualWidth;
            _currentEntry.CanvasHeight = ActualHeight;
        }
    }

    public void UpdateSettings(AppSettings settings)
    {
        _settings = settings;
        ApplyToolState();
    }

    public void AlignToRect(NativeMethods.RECT rect)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        double scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        double scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

        Left = rect.Left / scaleX;
        Top = rect.Top / scaleY;
        Width = Math.Max(100, rect.Width / scaleX);
        Height = Math.Max(100, rect.Height / scaleY);

        if (_currentEntry is not null)
        {
            _currentEntry.CanvasWidth = Width;
            _currentEntry.CanvasHeight = Height;
        }
    }

    public void BindSlideInk(SlideInkEntry entry)
    {
        _currentEntry = entry;
        entry.CanvasWidth = Width > 10 ? Width : ActualWidth;
        entry.CanvasHeight = Height > 10 ? Height : ActualHeight;
        if (!_isWhiteboardActive)
        {
            Canvas.Strokes = entry.Strokes;
        }
    }

    public void SetWhiteboardMode(bool enabled)
    {
        ResetPalmErase();
        _isWhiteboardActive = enabled;
        if (enabled)
        {
            Canvas.Strokes = _whiteboardStrokes;
        }
        else if (_currentEntry is not null)
        {
            Canvas.Strokes = _currentEntry.Strokes;
        }
        ApplyToolState();
    }

    public void ClearWhiteboard()
    {
        _whiteboardStrokes.Clear();
    }

    public void SetToolMode(ToolMode mode)
    {
        // A palm-erase touch whose TouchUp was missed would otherwise leave
        // _isPalmErasing stuck on and ApplyToolState() would early-return
        // forever, freezing the background / click-through state.
        ResetPalmErase();
        _toolMode = mode;
        ApplyToolState();
    }

    public void ResetPalmErase()
    {
        _palmTouchIds.Clear();
        _lastPalmPoints.Clear();
        _isPalmErasing = false;
        PalmEraserCursor.Visibility = Visibility.Collapsed;
    }

    public void ClearCurrentSlideInk()
    {
        Canvas.Strokes?.Clear();
    }

    public void ApplyToolState()
    {
        if (_isPalmErasing) return;

        bool clickThrough = !_isWhiteboardActive && _toolMode == ToolMode.Mouse;
        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.SetClickThrough(_hwnd, clickThrough);
        }
        // Mouse click-through (WS_EX_TRANSPARENT) does not stop the
        // InkCanvas from capturing touch/stylus at the WPF level; make the
        // canvas hit-test invisible whenever input should pass through.
        Canvas.IsHitTestVisible = !clickThrough;

        var activeBg = _isWhiteboardActive
            ? new SolidColorBrush(Color.FromRgb(248, 250, 252))
            : new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));

        switch (_toolMode)
        {
            case ToolMode.Mouse:
                Canvas.EditingMode = InkCanvasEditingMode.None;
                Canvas.Background = _isWhiteboardActive ? activeBg : Brushes.Transparent;
                Cursor = System.Windows.Input.Cursors.Arrow;
                break;

            case ToolMode.Pen:
                Canvas.Background = activeBg;
                Canvas.EditingMode = InkCanvasEditingMode.Ink;
                Canvas.DefaultDrawingAttributes = BuildPenAttributes();
                Cursor = System.Windows.Input.Cursors.Pen;
                break;

            case ToolMode.Highlighter:
                Canvas.Background = activeBg;
                Canvas.EditingMode = InkCanvasEditingMode.Ink;
                Canvas.DefaultDrawingAttributes = BuildHighlighterAttributes();
                Cursor = System.Windows.Input.Cursors.Pen;
                break;

            case ToolMode.Eraser:
                Canvas.Background = activeBg;
                double eraserSize = Math.Clamp(_settings.EraserSize, 8, 120);
                Canvas.EraserShape = new EllipseStylusShape(eraserSize, eraserSize);
                Canvas.EditingMode = InkCanvasEditingMode.EraseByPoint;
                Cursor = System.Windows.Input.Cursors.Cross;
                break;
        }
    }

    private DrawingAttributes BuildPenAttributes()
    {
        var color = ParseColor(_settings.LastColorHex, Colors.Red);
        double size = _settings.GetPenSize(_settings.PenThicknessLevel);
        return new DrawingAttributes
        {
            Color = color,
            Width = size,
            Height = size,
            FitToCurve = true,
            IsHighlighter = false,
            StylusTip = StylusTip.Ellipse
        };
    }

    private DrawingAttributes BuildHighlighterAttributes()
    {
        var baseColor = ParseColor(_settings.LastHighlighterColorHex, Colors.Yellow);
        var color = Color.FromArgb(_settings.HighlighterAlpha, baseColor.R, baseColor.G, baseColor.B);
        double size = _settings.GetHighlighterSize(_settings.HighlighterThicknessLevel);
        return new DrawingAttributes
        {
            Color = color,
            Width = size,
            Height = size,
            FitToCurve = true,
            IsHighlighter = true,
            StylusTip = StylusTip.Rectangle
        };
    }

    private static Color ParseColor(string hex, Color fallback)
    {
        try
        {
            var converted = ColorConverter.ConvertFromString(hex);
            if (converted is Color c) return c;
        }
        catch { }
        return fallback;
    }

    private bool IsPalmTouch(TouchPoint tp)
    {
        if (!_settings.EnablePalmErase) return false;
        double threshold = Math.Max(40.0, _settings.PalmEraseThresholdPx);
        return tp.Bounds.Width >= threshold && tp.Bounds.Height >= threshold;
    }

    private void Canvas_PreviewTouchDown(object sender, TouchEventArgs e)
    {
        var tp = e.GetTouchPoint(Canvas);
        if (!IsPalmTouch(tp)) return;

        int id = e.TouchDevice.Id;
        _palmTouchIds.Add(id);
        _lastPalmPoints[id] = tp.Position;

        if (!_isPalmErasing)
        {
            _isPalmErasing = true;
            _savedEditingMode = Canvas.EditingMode;
            Canvas.EditingMode = InkCanvasEditingMode.None;
        }

        double size = Math.Clamp(_settings.PalmEraserSize, 32, 260);
        ShowPalmCursor(tp.Position, size);
        EraseAlongSegment(tp.Position, tp.Position, size);
        e.TouchDevice.Capture(Canvas);
        e.Handled = true;
    }

    private void Canvas_PreviewTouchMove(object sender, TouchEventArgs e)
    {
        int id = e.TouchDevice.Id;
        var tp = e.GetTouchPoint(Canvas);

        if (!_palmTouchIds.Contains(id))
        {
            // Upgrade to palm erase if the user flattened their hand after initial contact.
            if (!IsPalmTouch(tp)) return;
            _palmTouchIds.Add(id);
            _lastPalmPoints[id] = tp.Position;
            if (!_isPalmErasing)
            {
                _isPalmErasing = true;
                _savedEditingMode = Canvas.EditingMode;
                Canvas.EditingMode = InkCanvasEditingMode.None;
            }
            e.TouchDevice.Capture(Canvas);
        }

        double size = Math.Clamp(_settings.PalmEraserSize, 32, 260);
        var prev = _lastPalmPoints.TryGetValue(id, out var p) ? p : tp.Position;
        _lastPalmPoints[id] = tp.Position;

        ShowPalmCursor(tp.Position, size);
        EraseAlongSegment(prev, tp.Position, size);
        e.Handled = true;
    }

    private void Canvas_PreviewTouchUp(object sender, TouchEventArgs e)
    {
        EndPalmTouch(e.TouchDevice.Id, e);
    }

    private void Canvas_LostTouchCapture(object sender, TouchEventArgs e)
    {
        EndPalmTouch(e.TouchDevice.Id, e);
    }

    private void EndPalmTouch(int id, TouchEventArgs e)
    {
        if (!_palmTouchIds.Remove(id)) return;
        _lastPalmPoints.Remove(id);

        if (_palmTouchIds.Count == 0 && _isPalmErasing)
        {
            _isPalmErasing = false;
            PalmEraserCursor.Visibility = Visibility.Collapsed;
            Canvas.EditingMode = _savedEditingMode;
            ApplyToolState();
        }

        e.Handled = true;
    }

    private void EraseAlongSegment(Point from, Point to, double size)
    {
        if (Canvas.Strokes is null || Canvas.Strokes.Count == 0) return;
        var shape = new EllipseStylusShape(size, size);
        var points = from == to ? new[] { from } : new[] { from, to };
        Canvas.Strokes.Erase(points, shape);
    }

    private void ShowPalmCursor(Point center, double size)
    {
        PalmEraserCursor.Width = size;
        PalmEraserCursor.Height = size;
        System.Windows.Controls.Canvas.SetLeft(PalmEraserCursor, center.X - size / 2.0);
        System.Windows.Controls.Canvas.SetTop(PalmEraserCursor, center.Y - size / 2.0);
        PalmEraserCursor.Visibility = Visibility.Visible;
    }
}
