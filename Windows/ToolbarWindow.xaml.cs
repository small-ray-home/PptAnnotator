using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using PptAnnotator.Models;
using PptAnnotator.Services;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using Point = System.Windows.Point;
using Rect = System.Windows.Rect;
using Size = System.Windows.Size;

namespace PptAnnotator.Windows;

public partial class ToolbarWindow : Window
{
    private static readonly string[] PresetColors =
    {
        "#E53935", // Red
        "#FB8C00", // Orange
        "#FFEB3B", // Yellow
        "#43A047", // Green
        "#1E88E5", // Blue
        "#8E24AA", // Purple
        "#111827", // Black
        "#FFFFFF"  // White
    };

    private static readonly Brush ActiveBtnBrush = new SolidColorBrush(Color.FromArgb(40, 0, 184, 107));
    private static readonly Brush ActiveChipBrush = new SolidColorBrush(Color.FromRgb(0, 184, 107));
    private static readonly Brush InactiveChipBrush = new SolidColorBrush(Color.FromRgb(241, 245, 249));

    private readonly SettingsService _settingsService;
    private IntPtr _hwnd;
    private ToolMode _activeTool = ToolMode.Mouse;
    private bool _isWhiteboardActive;
    private NativeMethods.RECT _monitorRect;

    private bool _isDragging;
    private double _dragStartScreenX;
    private double _dragStartLeft;

    public event Action<ToolMode>? ToolChanged;
    public event Action? ClearSlideRequested;
    public event Action<bool>? WhiteboardToggled;
    public event Action? PrevSlideRequested;
    public event Action? NextSlideRequested;
    public event Action? HideSessionRequested;
    public event Action? ExitSlideShowRequested;
    public event Action? OpenSettingsRequested;
    public event Action? ExitAppRequested;

    public ToolbarWindow(SettingsService settingsService)
    {
        InitializeComponent();
        _settingsService = settingsService;
        Stylus.SetIsPressAndHoldEnabled(this, false);
        Stylus.SetIsFlicksEnabled(this, false);
        BuildColorSwatches();
        ApplySettings(_settingsService.Current);

        // Activate dock/popup buttons on the tunneling Preview*Down events
        // instead of relying solely on ButtonBase Click generation.
        // This window is WS_EX_NOACTIVATE and floats above a full-screen
        // InkCanvas overlay; in that setup the normal mouse-down -> Click
        // path can be swallowed (hover/tooltip still work, clicks do
        // nothing). Handling the preview event and raising Click ourselves
        // makes mouse and touch activation deterministic, and marking it
        // handled prevents a second Click from ButtonBase / touch promotion.
        foreach (var surface in new UIElement[] { RootBorder, PenPopupRoot })
        {
            Stylus.SetIsPressAndHoldEnabled(surface, false);
            Stylus.SetIsFlicksEnabled(surface, false);
            Stylus.SetIsTapFeedbackEnabled(surface, false);
        }
        RootBorder.PreviewMouseLeftButtonDown += OnPreviewMouseLeftButtonDown;
        RootBorder.PreviewTouchDown += OnPreviewTouchDown;
        RootBorder.PreviewStylusDown += OnPreviewStylusDown;
        PenPopupRoot.PreviewMouseLeftButtonDown += OnPreviewMouseLeftButtonDown;
        PenPopupRoot.PreviewTouchDown += OnPreviewTouchDown;
        PenPopupRoot.PreviewStylusDown += OnPreviewStylusDown;

        SourceInitialized += OnSourceInitialized;
        SizeChanged += (_, _) => RepositionOnCurrentRect();
    }

    public IntPtr Hwnd => _hwnd;
    public bool IsWhiteboardActive => _isWhiteboardActive;

    /// <summary>Keep the toolbar above the full-screen overlay without stealing focus from PowerPoint.</summary>
    public void BringToFrontNoActivate() => NativeMethods.BringToFrontNoActivate(_hwnd);

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        NativeMethods.AddWindowExStyle(_hwnd, NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE);

        var source = HwndSource.FromHwnd(_hwnd);
        source?.AddHook(WndProc);
    }

    private void OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (TryActivateButton(e.OriginalSource as DependencyObject, sender as FrameworkElement, e.GetPosition(sender as IInputElement)))
            e.Handled = true;
    }

    private void OnPreviewTouchDown(object sender, TouchEventArgs e)
    {
        if (TryActivateButton(e.OriginalSource as DependencyObject, sender as FrameworkElement, e.GetTouchPoint(sender as IInputElement).Position))
            e.Handled = true;
    }

    private void OnPreviewStylusDown(object sender, StylusDownEventArgs e)
    {
        if (TryActivateButton(e.OriginalSource as DependencyObject, sender as FrameworkElement, e.GetPosition(sender as IInputElement)))
            e.Handled = true;
    }

    private static Button? _lastActivatedButton;
    private static long _lastActivatedAtMs;

    private static bool TryActivateButton(DependencyObject? source, FrameworkElement? root, Point point)
    {
        var button = FindAncestorButton(source) ?? FindButtonNearPoint(root, point);
        if (button is null || !button.IsEnabled) return false;

        // One finger tap can arrive twice: once as TouchDown and again as a
        // promoted MouseDown (the toolbar never activates, so Windows mouse
        // promotion is not suppressed). Without this guard a single tap on
        // the pen button toggles its popup open and immediately shut again.
        long now = Environment.TickCount64;
        if (ReferenceEquals(button, _lastActivatedButton) && now - _lastActivatedAtMs < 400)
            return true;
        _lastActivatedButton = button;
        _lastActivatedAtMs = now;

        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
        return true;
    }

    private static Button? FindAncestorButton(DependencyObject? source)
    {
        var current = source;
        while (current is not null)
        {
            if (current is Button button) return button;
            current = VisualTreeHelper.GetParent(current)
                      ?? LogicalTreeHelper.GetParent(current);
        }
        return null;
    }

    // Large touch panels can report a point that misses the button glyph
    // (contact centroid / scaling), leaving OriginalSource on the border.
    // Fall back to the nearest button whose bounds, inflated by a finger
    // tolerance, contain the point.
    private static Button? FindButtonNearPoint(FrameworkElement? root, Point point)
    {
        if (root is null) return null;
        Button? best = null;
        double bestDistance = double.MaxValue;
        foreach (var button in DescendantButtons(root))
        {
            if (!button.IsEnabled || !button.IsVisible) continue;
            var topLeft = button.TranslatePoint(new Point(0, 0), root);
            var bounds = new Rect(topLeft, new Size(button.ActualWidth, button.ActualHeight));
            bounds.Inflate(14, 14);
            if (!bounds.Contains(point)) continue;
            double dx = point.X - (bounds.Left + bounds.Width / 2);
            double dy = point.Y - (bounds.Top + bounds.Height / 2);
            double distance = dx * dx + dy * dy;
            if (distance < bestDistance) { bestDistance = distance; best = button; }
        }
        return best;
    }

    private static IEnumerable<Button> DescendantButtons(DependencyObject parent)
    {
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is Button button) yield return button;
            foreach (var nested in DescendantButtons(child)) yield return nested;
        }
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

    private void BuildColorSwatches()
    {
        ColorPalettePanel.Children.Clear();
        foreach (var hex in PresetColors)
        {
            var btn = new Button
            {
                Style = (Style)FindResource("ColorDot"),
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)),
                BorderBrush = Brushes.Transparent,
                Tag = hex
            };
            btn.Click += ColorSwatch_Click;
            ColorPalettePanel.Children.Add(btn);
        }
    }

    public void ApplySettings(AppSettings s)
    {
        Opacity = Math.Clamp(s.ToolbarOpacity, 0.35, 1.0);
        double scale = Math.Clamp(s.ToolbarScale, 0.75, 1.5);
        ToolbarScaleTransform.ScaleX = scale;
        ToolbarScaleTransform.ScaleY = scale;
        UpdateVisualStates();
    }

    public void AlignToSlideShowRect(NativeMethods.RECT rect)
    {
        _monitorRect = rect;
        RepositionOnCurrentRect();
    }

    private void RepositionOnCurrentRect()
    {
        if (_monitorRect.Width <= 0 || _monitorRect.Height <= 0) return;

        var dpi = VisualTreeHelper.GetDpi(this);
        double scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        double scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

        double monLeft = _monitorRect.Left / scaleX;
        double monTop = _monitorRect.Top / scaleY;
        double monWidth = _monitorRect.Width / scaleX;
        double monHeight = _monitorRect.Height / scaleY;

        double w = ActualWidth > 0 ? ActualWidth : 640;
        double h = ActualHeight > 0 ? ActualHeight : 64;

        double offsetX = 0;
        if (_settingsService.Current.RememberToolbarHorizontalPosition &&
            _settingsService.Current.LastToolbarOffsetFromCenterX.HasValue)
        {
            offsetX = _settingsService.Current.LastToolbarOffsetFromCenterX.Value;
        }

        double desiredLeft = monLeft + (monWidth - w) / 2.0 + offsetX;
        double minLeft = monLeft + 8;
        double maxLeft = monLeft + monWidth - w - 8;

        Left = Math.Clamp(desiredLeft, minLeft, Math.Max(minLeft, maxLeft));
        Top = monTop + monHeight - h - Math.Max(4, _settingsService.Current.ToolbarBottomMargin);
    }

    public void UpdatePageIndicator(int current, int total)
    {
        PageIndicator.Text = $"{Math.Max(1, current)} / {Math.Max(1, total)}";
    }

    public void SetActiveTool(ToolMode mode, bool notify = true)
    {
        _activeTool = mode;
        UpdateVisualStates();
        if (notify)
        {
            ToolChanged?.Invoke(_activeTool);
        }
    }

    public void ClosePenPopup()
    {
        PenPopup.IsOpen = false;
    }

    public void SetWhiteboardActive(bool active)
    {
        _isWhiteboardActive = active;
        UpdateVisualStates();
    }

    private void UpdateVisualStates()
    {
        var s = _settingsService.Current;

        BtnMouse.Background = _activeTool == ToolMode.Mouse ? ActiveBtnBrush : Brushes.Transparent;
        BtnPen.Background = (_activeTool == ToolMode.Pen || _activeTool == ToolMode.Highlighter)
            ? ActiveBtnBrush : Brushes.Transparent;
        BtnEraser.Background = _activeTool == ToolMode.Eraser ? ActiveBtnBrush : Brushes.Transparent;
        BtnWhiteboard.Background = _isWhiteboardActive ? ActiveBtnBrush : Brushes.Transparent;

        bool isHighlighter = _activeTool == ToolMode.Highlighter;
        BtnPenLabel.Text = isHighlighter ? "螢光筆" : "畫筆";

        string activeHex = isHighlighter ? s.LastHighlighterColorHex : s.LastColorHex;
        try
        {
            PenColorBar.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(activeHex));
        }
        catch { }

        BtnTypeNormal.Background = !isHighlighter ? ActiveChipBrush : InactiveChipBrush;
        BtnTypeNormal.Foreground = !isHighlighter ? Brushes.White : new SolidColorBrush(Color.FromRgb(51, 65, 85));
        BtnTypeHighlighter.Background = isHighlighter ? ActiveChipBrush : InactiveChipBrush;
        BtnTypeHighlighter.Foreground = isHighlighter ? Brushes.White : new SolidColorBrush(Color.FromRgb(51, 65, 85));

        int level = isHighlighter ? s.HighlighterThicknessLevel : s.PenThicknessLevel;
        BtnThickThin.Background = level == 0 ? ActiveChipBrush : InactiveChipBrush;
        BtnThickMedium.Background = level == 1 ? ActiveChipBrush : InactiveChipBrush;
        BtnThickThick.Background = level == 2 ? ActiveChipBrush : InactiveChipBrush;

        foreach (var child in ColorPalettePanel.Children)
        {
            if (child is Button b && b.Tag is string hex)
            {
                bool selected = string.Equals(hex, activeHex, StringComparison.OrdinalIgnoreCase);
                b.BorderBrush = selected
                    ? new SolidColorBrush(Color.FromRgb(0, 184, 107))
                    : new SolidColorBrush(Color.FromRgb(203, 213, 225));
            }
        }
    }

    // --- Horizontal dragging ---
    private void RootBorder_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && IsInsideButton(d))
            return;

        _isDragging = true;
        _dragStartScreenX = PointToScreen(e.GetPosition(this)).X;
        _dragStartLeft = Left;
        ((IInputElement)sender).CaptureMouse();
        e.Handled = true;
    }

    private void RootBorder_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isDragging) return;

        var dpi = VisualTreeHelper.GetDpi(this);
        double scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;

        double currentScreenX = PointToScreen(e.GetPosition(this)).X;
        double deltaX = (currentScreenX - _dragStartScreenX) / scaleX;

        double monLeft = _monitorRect.Left / scaleX;
        double monWidth = _monitorRect.Width > 0 ? _monitorRect.Width / scaleX : SystemParameters.PrimaryScreenWidth;
        double minLeft = monLeft + 8;
        double maxLeft = monLeft + monWidth - ActualWidth - 8;

        Left = Math.Clamp(_dragStartLeft + deltaX, minLeft, Math.Max(minLeft, maxLeft));
    }

    private void RootBorder_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging) return;
        _isDragging = false;
        ((IInputElement)sender).ReleaseMouseCapture();

        if (_settingsService.Current.RememberToolbarHorizontalPosition && _monitorRect.Width > 0)
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            double scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
            double monLeft = _monitorRect.Left / scaleX;
            double monWidth = _monitorRect.Width / scaleX;
            double centerOffset = Left - (monLeft + (monWidth - ActualWidth) / 2.0);
            _settingsService.Current.LastToolbarOffsetFromCenterX = centerOffset;
            _settingsService.SaveCurrent();
        }
        e.Handled = true;
    }

    private static bool IsInsideButton(DependencyObject source)
        => FindAncestorButton(source) is not null;

    // --- Button actions ---
    private void BtnMouse_Click(object sender, RoutedEventArgs e)
    {
        PenPopup.IsOpen = false;
        SetActiveTool(ToolMode.Mouse);
    }

    private void BtnPen_Click(object sender, RoutedEventArgs e)
    {
        if (_activeTool == ToolMode.Pen || _activeTool == ToolMode.Highlighter)
        {
            PenPopup.IsOpen = !PenPopup.IsOpen;
        }
        else
        {
            SetActiveTool(ToolMode.Pen);
            PenPopup.IsOpen = true;
        }
    }

    private void BtnTypeNormal_Click(object sender, RoutedEventArgs e)
    {
        SetActiveTool(ToolMode.Pen);
    }

    private void BtnTypeHighlighter_Click(object sender, RoutedEventArgs e)
    {
        SetActiveTool(ToolMode.Highlighter);
    }

    private void BtnThickThin_Click(object sender, RoutedEventArgs e) => SetThickness(0);
    private void BtnThickMedium_Click(object sender, RoutedEventArgs e) => SetThickness(1);
    private void BtnThickThick_Click(object sender, RoutedEventArgs e) => SetThickness(2);

    private void SetThickness(int level)
    {
        if (_activeTool == ToolMode.Highlighter)
            _settingsService.Current.HighlighterThicknessLevel = level;
        else
            _settingsService.Current.PenThicknessLevel = level;

        _settingsService.SaveCurrent();
        UpdateVisualStates();
        ToolChanged?.Invoke(_activeTool);
    }

    private void ColorSwatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string hex) return;

        if (_activeTool == ToolMode.Highlighter)
            _settingsService.Current.LastHighlighterColorHex = hex;
        else
            _settingsService.Current.LastColorHex = hex;

        _settingsService.SaveCurrent();
        UpdateVisualStates();
        ToolChanged?.Invoke(_activeTool);
    }

    private void BtnEraser_Click(object sender, RoutedEventArgs e)
    {
        PenPopup.IsOpen = false;
        SetActiveTool(ToolMode.Eraser);
    }

    private void BtnClear_Click(object sender, RoutedEventArgs e)
    {
        PenPopup.IsOpen = false;
        ClearSlideRequested?.Invoke();
    }

    private void BtnWhiteboard_Click(object sender, RoutedEventArgs e)
    {
        PenPopup.IsOpen = false;
        _isWhiteboardActive = !_isWhiteboardActive;
        UpdateVisualStates();
        WhiteboardToggled?.Invoke(_isWhiteboardActive);
    }

    private void BtnPrev_Click(object sender, RoutedEventArgs e)
    {
        PenPopup.IsOpen = false;
        PrevSlideRequested?.Invoke();
    }

    private void BtnNext_Click(object sender, RoutedEventArgs e)
    {
        PenPopup.IsOpen = false;
        NextSlideRequested?.Invoke();
    }

    private void BtnHideSession_Click(object sender, RoutedEventArgs e)
    {
        PenPopup.IsOpen = false;
        HideSessionRequested?.Invoke();
    }

    private void BtnExitShow_Click(object sender, RoutedEventArgs e)
    {
        PenPopup.IsOpen = false;
        ExitSlideShowRequested?.Invoke();
    }

    // --- Context Menu ---
    private void MenuSettings_Click(object sender, RoutedEventArgs e)
    {
        PenPopup.IsOpen = false;
        OpenSettingsRequested?.Invoke();
    }

    private void MenuHideSession_Click(object sender, RoutedEventArgs e)
    {
        PenPopup.IsOpen = false;
        HideSessionRequested?.Invoke();
    }

    private void MenuExitApp_Click(object sender, RoutedEventArgs e)
    {
        PenPopup.IsOpen = false;
        ExitAppRequested?.Invoke();
    }
}
