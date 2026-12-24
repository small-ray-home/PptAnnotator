using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Threading;
using PptAnnotator.Models;
using PptAnnotator.Services;
using PptAnnotator.Windows;
using Application = System.Windows.Application;
using MessageBox = System.Windows.MessageBox;

namespace PptAnnotator;

public partial class App : Application
{
    private Mutex? _singleInstanceMutex;
    private NotifyIcon? _trayIcon;
    private ToolStripMenuItem? _trayToggleItem;

    private SettingsService _settingsService = null!;
    private PowerPointService _pptService = null!;
    private InkStore _inkStore = null!;
    private HotkeyService _hotkeyService = null!;

    private OverlayWindow _overlayWindow = null!;
    private ToolbarWindow _toolbarWindow = null!;
    private SettingsWindow? _settingsWindow;

    private DispatcherTimer _pollTimer = null!;
    private bool _isSlideShowActive;
    private bool _hiddenForCurrentSession;
    private bool _handlingExit;

    private NativeMethods.RECT _lastAlignedRect;
    private bool _hasAlignedRect;
    private string _activePresentationKey = string.Empty;
    private int _activeSlideId = -1;
    private ToolMode _currentTool = ToolMode.Mouse;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, "Local\\PptAnnotator_SingleInstance_Mutex", out bool isNew);
        if (!isNew)
        {
            Shutdown();
            return;
        }

        _settingsService = new SettingsService();
        _pptService = new PowerPointService();
        _inkStore = new InkStore();
        _hotkeyService = new HotkeyService();

        _overlayWindow = new OverlayWindow(_settingsService.Current);
        _toolbarWindow = new ToolbarWindow(_settingsService);

        WireEvents();
        SetupTrayIcon();
        RegisterHotkey();

        _settingsService.SettingsChanged += OnSettingsChanged;

        _pollTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(350)
        };
        _pollTimer.Tick += PollTimer_Tick;
        _pollTimer.Start();

        // First launch feedback if not started silently via Windows autostart
        bool isBackground = e.Args.Any(a => a.Equals("--background", StringComparison.OrdinalIgnoreCase));
        if (!isBackground && _trayIcon is not null)
        {
            _trayIcon.ShowBalloonTip(
                3000,
                "PPT 簡報畫筆工具列已啟動",
                "已常駐於系統匣（工具列箭頭區），放映 PowerPoint 時將自動顯示工具列。",
                ToolTipIcon.Info);
        }
    }

    private void WireEvents()
    {
        _toolbarWindow.ToolChanged += mode =>
        {
            _currentTool = mode;
            _overlayWindow.SetToolMode(mode);
            KeepToolbarAboveOverlay();
        };
        _toolbarWindow.ClearSlideRequested += () => _overlayWindow.ClearCurrentSlideInk();
        _overlayWindow.CanvasInputStarted += () => _toolbarWindow.ClosePenPopup();
        _toolbarWindow.WhiteboardToggled += active =>
        {
            _overlayWindow.SetWhiteboardMode(active);
            if (active && _currentTool == ToolMode.Mouse)
            {
                _currentTool = ToolMode.Pen;
                _toolbarWindow.SetActiveTool(ToolMode.Pen, notify: false);
                _overlayWindow.SetToolMode(ToolMode.Pen);
            }
            KeepToolbarAboveOverlay();
        };
        _toolbarWindow.PrevSlideRequested += () => _pptService.PreviousSlide();
        _toolbarWindow.NextSlideRequested += () => _pptService.NextSlide();
        _toolbarWindow.HideSessionRequested += HideForCurrentSession;
        _toolbarWindow.ExitSlideShowRequested += () => HandleExitSlideShow(fromToolbarButton: true);
        _toolbarWindow.OpenSettingsRequested += OpenSettings;
        _toolbarWindow.ExitAppRequested += ExitApplication;

        _hotkeyService.HotkeyPressed += ToggleVisibility;
    }

    private void SetupTrayIcon()
    {
        var menu = new ContextMenuStrip();

        _trayToggleItem = new ToolStripMenuItem($"顯示 / 隱藏工具列 ({_settingsService.Current.ToggleHotkey})");
        _trayToggleItem.Click += (_, _) => ToggleVisibility();

        var settingsItem = new ToolStripMenuItem("設定...");
        settingsItem.Click += (_, _) => OpenSettings();

        var exitItem = new ToolStripMenuItem("結束程式");
        exitItem.Click += (_, _) => ExitApplication();

        menu.Items.Add(_trayToggleItem);
        menu.Items.Add(settingsItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exitItem);

        _trayIcon = new NotifyIcon
        {
            Icon = CreateTrayIcon(),
            Text = "PPT 簡報畫筆工具列",
            ContextMenuStrip = menu,
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => OpenSettings();
    }

    private static Icon CreateTrayIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var bgBrush = new SolidBrush(Color.FromArgb(0, 184, 107));
            g.FillEllipse(bgBrush, 1, 1, 30, 30);

            using var pen = new Pen(Color.White, 3f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            };
            g.DrawLine(pen, 9, 23, 21, 9);
            using var tipBrush = new SolidBrush(Color.FromArgb(255, 235, 59));
            g.FillEllipse(tipBrush, 7, 21, 5, 5);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }

    private void RegisterHotkey()
    {
        _hotkeyService.Register(_settingsService.Current.ToggleHotkey);
        if (_trayToggleItem is not null)
        {
            _trayToggleItem.Text = $"顯示 / 隱藏工具列 ({_settingsService.Current.ToggleHotkey})";
        }
    }

    private void OnSettingsChanged(AppSettings s)
    {
        _overlayWindow.UpdateSettings(s);
        _toolbarWindow.ApplySettings(s);
        RegisterHotkey();
    }

    private void PollTimer_Tick(object? sender, EventArgs e)
    {
        if (_handlingExit) return;

        var snapshot = _pptService.GetCurrentSlideShow();
        if (snapshot is not null && snapshot.IsActive)
        {
            bool justStarted = !_isSlideShowActive;
            _isSlideShowActive = true;

            if (justStarted)
            {
                _hiddenForCurrentSession = false;
                _activePresentationKey = snapshot.PresentationKey;
                _activeSlideId = -1;
                _currentTool = ToolMode.Mouse;
                _overlayWindow.SetWhiteboardMode(false);
                _toolbarWindow.SetWhiteboardActive(false);
                _toolbarWindow.SetActiveTool(ToolMode.Mouse, notify: false);
                _overlayWindow.SetToolMode(ToolMode.Mouse);
                _hasAlignedRect = false;
            }

            // Only move/resize the windows when the slideshow rect actually
            // changed. Re-aligning every 350 ms poll disturbed the z-order
            // of the two topmost windows and could raise the full-screen
            // overlay above the toolbar, eating its clicks.
            if (!_hasAlignedRect || !RectEquals(_lastAlignedRect, snapshot.WindowRect))
            {
                _lastAlignedRect = snapshot.WindowRect;
                _hasAlignedRect = true;
                _overlayWindow.AlignToRect(snapshot.WindowRect);
                _toolbarWindow.AlignToSlideShowRect(snapshot.WindowRect);
                KeepToolbarAboveOverlay();
            }
            _toolbarWindow.UpdatePageIndicator(snapshot.CurrentSlideIndex, snapshot.TotalSlides);

            if (!string.Equals(_activePresentationKey, snapshot.PresentationKey, StringComparison.OrdinalIgnoreCase) ||
                _activeSlideId != snapshot.SlideId)
            {
                _activePresentationKey = snapshot.PresentationKey;
                _activeSlideId = snapshot.SlideId;
                var entry = _inkStore.GetOrCreate(snapshot.PresentationKey, snapshot.SlideId, snapshot.CurrentSlideIndex);
                _overlayWindow.BindSlideInk(entry);
            }

            if (_settingsService.Current.AutoShowOnSlideShow && !_hiddenForCurrentSession)
            {
                EnsureOverlayAndToolbarVisible();
            }
        }
        else if (_isSlideShowActive)
        {
            // PowerPoint slideshow ended externally (e.g., ESC key or end of deck)
            _isSlideShowActive = false;
            HandleExitSlideShow(fromToolbarButton: false);
        }
    }

    private static bool RectEquals(NativeMethods.RECT a, NativeMethods.RECT b)
        => a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;

    /// <summary>
    /// The overlay and the toolbar are both Topmost; nothing previously
    /// guaranteed their relative order. If the overlay ends up on top it
    /// covers the toolbar and (outside click-through mouse mode) swallows
    /// every toolbar click while hover feedback still shows through.
    /// </summary>
    private void KeepToolbarAboveOverlay()
    {
        if (!_toolbarWindow.IsVisible) return;
        NativeMethods.PlaceBelowNoActivate(_overlayWindow.Hwnd, _toolbarWindow.Hwnd);
        _toolbarWindow.BringToFrontNoActivate();
    }

    private void EnsureOverlayAndToolbarVisible()
    {
        bool shown = false;
        if (!_overlayWindow.IsVisible) { _overlayWindow.Show(); shown = true; }
        if (!_toolbarWindow.IsVisible) { _toolbarWindow.Show(); shown = true; }
        // Only re-assert z-order when a window was just shown. Doing it on
        // every 350 ms poll churned SetWindowPos on the toolbar, which
        // closed the pen popup and disturbed in-progress touches.
        if (shown) KeepToolbarAboveOverlay();
    }

    private void HideOverlayAndToolbar()
    {
        _toolbarWindow.ClosePenPopup();
        if (_toolbarWindow.IsVisible)
            _toolbarWindow.Hide();
        if (_overlayWindow.IsVisible)
            _overlayWindow.Hide();
    }

    private void HideForCurrentSession()
    {
        _hiddenForCurrentSession = true;
        _currentTool = ToolMode.Mouse;
        _overlayWindow.SetWhiteboardMode(false);
        _toolbarWindow.SetWhiteboardActive(false);
        _overlayWindow.SetToolMode(ToolMode.Mouse);
        _toolbarWindow.SetActiveTool(ToolMode.Mouse, notify: false);
        HideOverlayAndToolbar();

        _trayIcon?.ShowBalloonTip(
            2000,
            "工具列已暫時隱藏",
            $"本次放映已隱藏，下次放映會自動出現。也可按 {_settingsService.Current.ToggleHotkey} 立即叫回。",
            ToolTipIcon.None);
    }

    private void ToggleVisibility()
    {
        if (!_isSlideShowActive) return;

        if (_toolbarWindow.IsVisible)
        {
            HideForCurrentSession();
        }
        else
        {
            _hiddenForCurrentSession = false;
            EnsureOverlayAndToolbarVisible();
        }
    }

    private void HandleExitSlideShow(bool fromToolbarButton)
    {
        if (_handlingExit) return;
        _handlingExit = true;

        try
        {
            _toolbarWindow.ClosePenPopup();
            var presKey = _activePresentationKey;
            bool hasInk = !string.IsNullOrWhiteSpace(presKey) && _inkStore.HasAnyInk(presKey);

            // Switch to mouse click-through while showing dialog
            _overlayWindow.SetToolMode(ToolMode.Mouse);

            ExitInkAction action = ExitInkAction.DiscardAndExit;
            if (hasInk)
            {
                var slides = _inkStore.GetAnnotatedSlides(presKey);
                switch (_settingsService.Current.SaveMode)
                {
                    case SaveInkMode.OverwriteOriginal:
                        action = ExitInkAction.SaveOriginalAndExit;
                        break;
                    case SaveInkMode.SaveAsCopy:
                        action = ExitInkAction.SaveCopyAndExit;
                        break;
                    default:
                        var dlg = new ExitConfirmDialog(slides.Count, _settingsService.Current.CopySuffix, allowCancel: fromToolbarButton);
                        dlg.ShowDialog();
                        action = dlg.Result;
                        break;
                }

                if (action == ExitInkAction.Cancel)
                {
                    _overlayWindow.SetToolMode(_currentTool);
                    KeepToolbarAboveOverlay();
                    return;
                }

                if (action == ExitInkAction.SaveOriginalAndExit || action == ExitInkAction.SaveCopyAndExit)
                {
                    bool saveCopy = action == ExitInkAction.SaveCopyAndExit;
                    string? savedPath = _pptService.SaveInkToPresentation(
                        presKey,
                        slides,
                        saveCopy,
                        _settingsService.Current.CopySuffix,
                        _settingsService.Current.ExportScale);

                    if (savedPath is not null)
                    {
                        _trayIcon?.ShowBalloonTip(
                            3000,
                            "已將筆跡寫入 PPT",
                            savedPath,
                            ToolTipIcon.Info);
                    }
                    else
                    {
                        MessageBox.Show(
                            "寫入 PPT 失敗，請確認 PowerPoint 尚未關閉且檔案未被鎖定。",
                            "PPT 簡報畫筆工具列",
                            MessageBoxButton.OK,
                            MessageBoxImage.Warning);
                    }
                }
            }

            if (fromToolbarButton)
            {
                _pptService.ExitSlideShow();
            }

            HideOverlayAndToolbar();
            if (!string.IsNullOrWhiteSpace(presKey))
            {
                _inkStore.ClearPresentation(presKey);
            }

            _isSlideShowActive = false;
            _hiddenForCurrentSession = false;
            _activePresentationKey = string.Empty;
            _activeSlideId = -1;
            _currentTool = ToolMode.Mouse;
            _overlayWindow.SetWhiteboardMode(false);
            _toolbarWindow.SetWhiteboardActive(false);
            _toolbarWindow.SetActiveTool(ToolMode.Mouse, notify: false);
        }
        finally
        {
            _handlingExit = false;
        }
    }

    private void OpenSettings()
    {
        if (_settingsWindow is not null && _settingsWindow.IsVisible)
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(_settingsService);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private void ExitApplication()
    {
        _pollTimer.Stop();
        _hotkeyService.Dispose();
        HideOverlayAndToolbar();

        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }

        _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();
        _singleInstanceMutex = null;

        Shutdown();
    }
}
