using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DrawingColor = System.Drawing.Color;
using DLinearGradientBrush = System.Drawing.Drawing2D.LinearGradientBrush;
using DPen = System.Drawing.Pen;
using WpfPoint = System.Windows.Point;
using Forms = System.Windows.Forms;

namespace DeepSeekQuotaBar
{
    internal sealed class AppController
    {
        // v2.6.0：额度条左右边界直接贴合 Codex 左侧栏左右边界，宽度随侧栏变化；
        // 底部默认位置与图 1 一致：卡片底边距 Codex 窗口底边 62 px，卡片高度 73 px。
        private const double WindowHeightDip = 73.0;
        private const double DefaultBottomVisibleInset = 62.0;
        private const double DefaultBottomInset = WindowHeightDip + DefaultBottomVisibleInset;
        private const double MinSidebarWidthDip = 240.0;
        private const decimal LowBalanceThreshold = 10m;

        private Application _app;
        private Window _window;
        private DispatcherTimer _positionTimer;
        private DispatcherTimer _uiTimer;
        private DispatcherTimer _refreshTimer;
        private DispatcherTimer _clockTimer;
        private DispatcherTimer _themeTimer;
        private Forms.NotifyIcon _tray;
        private Icon _trayIcon;
        private ContextMenu _menu;
        private MenuItem _startupItem;
        private MenuItem _eventFollowItem;
        private IntPtr _codexHandle = IntPtr.Zero;
        private IntPtr _widgetHandle = IntPtr.Zero;
        private IntPtr _moveHook = IntPtr.Zero;
        private IntPtr _hookedCodexHandle = IntPtr.Zero;
        private readonly NativeMethods.WinEventProc _winEventProc;
        private int _moveUpdateQueued;
        private bool _eventFollowEnabled = true;
        private IntPtr _scaleHandle = IntPtr.Zero;
        private long _scaleCheckedAtMs;
        private double _cachedScale = 1.0;
        private IntPtr _lastWidgetHandle = IntPtr.Zero;
        private int _lastWidgetX = Int32.MinValue;
        private int _lastWidgetY = Int32.MinValue;
        private int _lastWidgetWidth = Int32.MinValue;
        private int _lastWidgetHeight = Int32.MinValue;
        private long _lastWindowEnumerationMs;
        private bool _shown;
        private bool _uiAllowed;
        private bool _refreshing;
        private bool _exiting;
        private bool _hoverPill;
        private bool _isPeak;
        private CodexTheme _activeCodexTheme = CodexTheme.Light;
        private ThemePalette _theme = ThemePalette.Light;
        private TextBlock _todayText;
        private TextBlock _todayLabel;
        private TextBlock _monthText;
        private TextBlock _monthLabel;
        private TextBlock _periodText;
        private TextBlock _remainText;
        private TextBlock _balanceText;
        private Border _balancePill;
        private Border _surface;
        private TimelineBar _timelineBar;
        private readonly NativeMethods.LowLevelMouseProc _menuMouseProc;
        private IntPtr _menuMouseHook = IntPtr.Zero;
        private IntPtr _menuPopupHandle = IntPtr.Zero;
        private readonly QuotaSnapshot _snapshot = new QuotaSnapshot();
        private readonly CodexUiInspector _uiInspector = new CodexUiInspector();
        private readonly string _statusFile;
        private readonly string _logFile;

        public AppController(Application app)
        {
            _app = app;
            string dir = Credentials.AppDataDirectory;
            _statusFile = Path.Combine(dir, "status.json");
            _logFile = Path.Combine(dir, "quota.log");
            _menuMouseProc = OnGlobalMenuMouseDown;
            _winEventProc = OnCodexLocationChanged;
            _uiInspector.StateChanged += OnInspectorStateChanged;
            _uiInspector.BoundsChanged += OnInspectorBoundsChanged;
        }

        private static long NowMs()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
        }

        public void Start()
        {
            _window = LoadWindow();
            _surface = (Border)_window.FindName("Surface");
            _todayText = (TextBlock)_window.FindName("TodayText");
            _todayLabel = (TextBlock)_window.FindName("TodayLabel");
            _monthText = (TextBlock)_window.FindName("MonthText");
            _monthLabel = (TextBlock)_window.FindName("MonthLabel");
            _periodText = (TextBlock)_window.FindName("PeriodText");
            _remainText = (TextBlock)_window.FindName("RemainText");
            _balanceText = (TextBlock)_window.FindName("BalanceText");
            _balancePill = (Border)_window.FindName("BalancePill");
            _timelineBar = (TimelineBar)_window.FindName("TimelineBar");
            _activeCodexTheme = ThemeDetector.DetectEffectiveTheme(CodexTheme.Light);
            ApplyTheme(_activeCodexTheme == CodexTheme.Dark ? ThemePalette.Dark : ThemePalette.Light);
            _window.MouseLeftButtonDown += OnMouseDown;
            _window.ContextMenu = BuildMenu();
            _balancePill.MouseEnter += delegate { _hoverPill = true; ApplyBalanceStyle(); };
            _balancePill.MouseLeave += delegate { _hoverPill = false; ApplyBalanceStyle(); };
            _window.ToolTip = "正在连接 DeepSeek…";
            ToolTipService.SetShowDuration(_window, 20000);
            ToolTipService.SetInitialShowDelay(_window, 450);
            _window.Closed += delegate { Shutdown(); };

            CreateTray();

            _refreshTimer = new DispatcherTimer(DispatcherPriority.Background);
            _refreshTimer.Interval = TimeSpan.FromSeconds(60);
            _refreshTimer.Tick += async delegate { await RefreshAsync(false); };
            _refreshTimer.Start();

            // 峰谷状态、剩余时间与刻度条指针每秒按北京时间刷新一次。
            _clockTimer = new DispatcherTimer(DispatcherPriority.Background);
            _clockTimer.Interval = TimeSpan.FromSeconds(1);
            _clockTimer.Tick += delegate { UpdateSchedule(); };
            _clockTimer.Start();
            UpdateSchedule();
            ApplyBalanceStyle();

            // 主题独立高频检测：每 150 ms 检查一次。config.toml 未变化时只比较修改时间与长度，
            // 不重复解析文件；峰谷时钟仍保持 1 秒，互不影响。
            _themeTimer = new DispatcherTimer(DispatcherPriority.Normal);
            _themeTimer.Interval = TimeSpan.FromMilliseconds(150);
            _themeTimer.Tick += delegate { UpdateThemeFromCodex(); };
            _themeTimer.Start();

            // v2.7.0 事件加速跟随：WinEventHook 只作位置变化唤醒（见 OnCodexLocationChanged），回调合并后
            // 立即通过 Dispatcher(Render) 执行 FastFollowTick；这里保留约 250 ms 低频兜底轮询。
            // 若在右键菜单关闭“事件加速跟随”，间隔自动切回 16 ms 纯轮询。UIA 始终只在后台 MTA 线程。
            _positionTimer = new DispatcherTimer(DispatcherPriority.Render);
            _positionTimer.Interval = TimeSpan.FromMilliseconds(250);
            _positionTimer.Tick += delegate { FastFollowTick(); };
            _positionTimer.Start();

            // 低频界面状态检测：约 220 ms 一次，负责查找/校验 Codex 句柄、判断主聊天页与账号菜单状态。
            _uiTimer = new DispatcherTimer(DispatcherPriority.Normal);
            _uiTimer.Interval = TimeSpan.FromMilliseconds(220);
            _uiTimer.Tick += delegate { RefreshCodexStateAndVisibility(); };
            _uiTimer.Start();
            RefreshCodexStateAndVisibility();
            _app.Dispatcher.BeginInvoke(new Action(async delegate { await RefreshAsync(false); }));
        }

        private Window LoadWindow()
        {
            Assembly assembly = Assembly.GetExecutingAssembly();
            using (Stream stream = assembly.GetManifestResourceStream("DeepSeekQuotaBar.MainWindow.xaml"))
            {
                if (stream == null) throw new InvalidOperationException("Missing MainWindow.xaml resource");
                using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
                {
                    return (Window)System.Windows.Markup.XamlReader.Parse(reader.ReadToEnd());
                }
            }
        }

        private ContextMenu BuildMenu()
        {
            _menu = new ContextMenu();
            _menu.Placement = PlacementMode.MousePoint;
            _menu.StaysOpen = false;
            MenuItem refresh = new MenuItem { Header = "立即刷新" };
            refresh.Click += async delegate { await RefreshAsync(true); };
            MenuItem open = new MenuItem { Header = "打开 DeepSeek 用量页面" };
            open.Click += delegate { OpenUsage(); };
            MenuItem reset = new MenuItem { Header = "重新贴合 Codex 侧边栏" };
            reset.Click += delegate { RefreshCodexStateAndVisibility(); };
            _eventFollowItem = new MenuItem { Header = "事件加速跟随", IsCheckable = true, IsChecked = true };
            _eventFollowItem.Click += delegate
            {
                _eventFollowEnabled = _eventFollowItem.IsChecked;
                ApplyFollowMode();
                WriteLog("event follow " + (_eventFollowEnabled ? "enabled" : "disabled (16 ms polling)"));
            };
            _startupItem = new MenuItem { Header = "开机自动启动", IsCheckable = true };
            _startupItem.Click += delegate { ToggleStartup(); };
            MenuItem exit = new MenuItem { Header = "退出额度条" };
            exit.Click += delegate { Shutdown(); };
            _menu.Items.Add(refresh);
            _menu.Items.Add(open);
            _menu.Items.Add(reset);
            _menu.Items.Add(_eventFollowItem);
            _menu.Items.Add(new Separator());
            _menu.Items.Add(_startupItem);
            _menu.Items.Add(new Separator());
            _menu.Items.Add(exit);
            _menu.Opened += delegate
            {
                _eventFollowItem.IsChecked = _eventFollowEnabled;
                _startupItem.IsChecked = File.Exists(StartupShortcutPath);
                StartMenuDismissHook();
            };
            _menu.Closed += delegate { StopMenuDismissHook(); };
            return _menu;
        }

        private void CreateTray()
        {
            _trayIcon = MakeTrayIcon();
            _tray = new Forms.NotifyIcon();
            _tray.Icon = _trayIcon;
            _tray.Text = "SideQuota";
            _tray.Visible = true;
            _tray.MouseClick += delegate(object sender, Forms.MouseEventArgs e)
            {
                if (e.Button == Forms.MouseButtons.Right)
                {
                    _app.Dispatcher.BeginInvoke(new Action(delegate { _menu.IsOpen = true; }));
                }
            };
            _tray.MouseDoubleClick += delegate(object sender, Forms.MouseEventArgs e)
            {
                if (e.Button == Forms.MouseButtons.Left) _app.Dispatcher.BeginInvoke(new Action(async delegate { await RefreshAsync(true); }));
            };
        }

        private static Icon MakeTrayIcon()
        {
            using (Bitmap bitmap = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bitmap))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(DrawingColor.Transparent);
                using (GraphicsPath path = new GraphicsPath())
                {
                    path.AddEllipse(2, 2, 28, 28);
                    using (DLinearGradientBrush brush = new DLinearGradientBrush(new Rectangle(2, 2, 28, 28), DrawingColor.FromArgb(42, 207, 143), DrawingColor.FromArgb(0, 143, 103), 55f))
                        g.FillPath(brush, path);
                    using (DPen pen = new DPen(DrawingColor.FromArgb(100, 255, 255, 255), 5f))
                    {
                        pen.StartCap = LineCap.Round;
                        pen.EndCap = LineCap.Round;
                        g.DrawCurve(pen, new[] { new PointF(7, 14), new PointF(11, 10), new PointF(16, 13), new PointF(21, 10), new PointF(25, 12) });
                    }
                    using (DPen pen = new DPen(DrawingColor.FromArgb(210, 230, 255, 246), 2.4f))
                    {
                        pen.StartCap = LineCap.Round;
                        pen.EndCap = LineCap.Round;
                        g.DrawCurve(pen, new[] { new PointF(8, 20), new PointF(13, 22), new PointF(19, 20), new PointF(24, 18) });
                    }
                }
                IntPtr hIcon = bitmap.GetHicon();
                return (Icon)Icon.FromHandle(hIcon).Clone();
            }
        }

        /// <summary>
        /// 低频（约 220 ms）界面状态检测：只在缓存句柄失效或定期兜底时枚举窗口，
        /// UI Automation 只在这里调用；位置跟随走 FastFollowTick 的 16 ms 轻量路径。
        /// </summary>
        private void RefreshCodexStateAndVisibility()
        {
            if (_exiting || _window == null) return;
            try
            {
                NativeMethods.RECT rect;
                IntPtr found = ResolveCodexWindow(out rect);
                if (found == IntPtr.Zero)
                {
                    // Codex 已关闭、最小化、被隐藏或移出屏幕：完全隐藏，只保留托盘。
                    RemoveMoveHook();
                    _lastWidgetHandle = IntPtr.Zero;
                    _uiInspector.SetTarget(IntPtr.Zero);
                    HideWidget(false);
                    _codexHandle = IntPtr.Zero;
                    _uiAllowed = false;
                    return;
                }
                _codexHandle = found;
                EnsureMoveHook(found);
                _uiInspector.SetTarget(found);
                // 只在 Codex 主聊天页显示；设置页、插件页等其他页面以及左下角个人资料菜单
                // 展开期间隐藏额度条，避免遮住 Codex 自己的弹出菜单。
                _uiAllowed = _uiInspector.IsAllowedFor(found);
                if (!_uiAllowed)
                {
                    HideWidget(true);
                    return;
                }
                FastFollowTick();
            }
            catch { }
        }

        /// <summary>
        /// 后台 UIA 线程检测到显示状态变化时立即调用（可能来自后台线程）。
        /// 这里只把布尔结果投递到 UI 线程 Dispatcher(Render)，UI 线程不做任何 UIA 调用。
        /// </summary>
        private void OnInspectorStateChanged(long handle, bool allowed)
        {
            if (_exiting) return;
            try
            {
                _app.Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(delegate
                {
                    if (_exiting) return;
                    if (handle != _codexHandle.ToInt64()) return;
                    _uiAllowed = allowed;
                    if (!allowed)
                    {
                        HideWidget(true);
                    }
                    else
                    {
                        FastFollowTick();
                    }
                }));
            }
            catch { }
        }

        /// <summary>
        /// 后台 UIA 线程检测到左侧栏左右边界变化（拖动分隔线、展开/收起侧栏等）时立即调用。
        /// 仅投递到 UI 线程重新读取缓存边界并调整额度条位置与宽高，不做任何跨进程调用。
        /// </summary>
        private void OnInspectorBoundsChanged(long handle, int left, int right)
        {
            if (_exiting) return;
            try
            {
                _app.Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(delegate
                {
                    if (_exiting) return;
                    if (handle != _codexHandle.ToInt64()) return;
                    if (!_uiAllowed) return;
                    FastFollowTick();
                }));
            }
            catch { }
        }

        /// <summary>
        /// 高频（约 16 ms）位置跟随：只使用缓存句柄 + GetWindowRect + SetWindowPos，
        /// 不枚举进程/窗口，不调用 UI Automation。
        /// </summary>
        private void FastFollowTick()
        {
            if (_exiting || _window == null) return;
            IntPtr found = _codexHandle;
            if (found == IntPtr.Zero || !_uiAllowed)
            {
                HideWidget(false);
                return;
            }
            NativeMethods.RECT rect;
            if (!IsUsableCodexWindow(found, out rect))
            {
                HideWidget(false);
                return;
            }
            int sidebarLeft;
            int sidebarRight;
            if (!_uiInspector.TryGetSidebarBounds(found, out sidebarLeft, out sidebarRight))
            {
                HideWidget(false);
                return;
            }
            double scale = GetCachedScale(found);
            double widthDip = (sidebarRight - sidebarLeft) / scale;
            // 侧边栏折叠成很窄的图标栏时隐藏额度条，展开后自动恢复。
            if (widthDip < MinSidebarWidthDip)
            {
                HideWidget(false);
                return;
            }
            if (!_shown || !_window.IsVisible)
            {
                ShowWidget(found, rect, sidebarLeft, sidebarRight, scale);
            }
            MoveWidgetNative(found, rect, sidebarLeft, sidebarRight, scale);
        }

        /// <summary>为当前 Codex 主窗口注册位置变化事件钩子（仅监听该进程的顶层窗口位置变化）。</summary>
        private void EnsureMoveHook(IntPtr codexHandle)
        {
            if (!_eventFollowEnabled || codexHandle == IntPtr.Zero) return;
            if (_moveHook != IntPtr.Zero && _hookedCodexHandle == codexHandle) return;
            RemoveMoveHook();
            try
            {
                uint pid;
                NativeMethods.GetWindowThreadProcessId(codexHandle, out pid);
                if (pid == 0) return;
                IntPtr hook = NativeMethods.SetWinEventHook(
                    NativeMethods.EVENT_OBJECT_LOCATIONCHANGE, NativeMethods.EVENT_OBJECT_LOCATIONCHANGE,
                    IntPtr.Zero, _winEventProc, pid, 0,
                    NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);
                if (hook == IntPtr.Zero)
                {
                    WriteLog("move hook install failed error=" + Marshal.GetLastWin32Error());
                    return;
                }
                _moveHook = hook;
                _hookedCodexHandle = codexHandle;
            }
            catch (Exception ex)
            {
                WriteLog("move hook install error " + ex.GetType().Name);
            }
        }

        private void RemoveMoveHook()
        {
            IntPtr hook = _moveHook;
            _moveHook = IntPtr.Zero;
            _hookedCodexHandle = IntPtr.Zero;
            if (hook != IntPtr.Zero)
            {
                try { NativeMethods.UnhookWinEvent(hook); } catch { }
            }
        }

        /// <summary>事件加速开：250 ms 兜底 + WinEventHook；关闭：退回稳定的 16 ms 纯轮询。</summary>
        private void ApplyFollowMode()
        {
            if (_eventFollowEnabled)
            {
                if (_positionTimer != null) _positionTimer.Interval = TimeSpan.FromMilliseconds(250);
                EnsureMoveHook(_codexHandle);
            }
            else
            {
                RemoveMoveHook();
                if (_positionTimer != null) _positionTimer.Interval = TimeSpan.FromMilliseconds(16);
            }
            _lastWidgetHandle = IntPtr.Zero;
            FastFollowTick();
        }

        /// <summary>
        /// WinEventHook 回调：Codex 顶层窗口每次移动/缩放都会触发。回调只过滤并合并同帧通知，
        /// 不做任何 UIA 或 SetWindowPos 调用；实际更新在 UI 线程 Dispatcher(Render) 中执行。
        /// </summary>
        private void OnCodexLocationChanged(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint eventThread, uint eventTime)
        {
            if (!_eventFollowEnabled || hwnd != _codexHandle || idObject != 0 || idChild != 0 || _exiting || !_uiAllowed) return;
            if (Interlocked.Exchange(ref _moveUpdateQueued, 1) != 0) return;
            try
            {
                _app.Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(delegate
                {
                    Interlocked.Exchange(ref _moveUpdateQueued, 0);
                    FastFollowTick();
                }));
            }
            catch
            {
                Interlocked.Exchange(ref _moveUpdateQueued, 0);
            }
        }

        private IntPtr ResolveCodexWindow(out NativeMethods.RECT rect)
        {
            rect = new NativeMethods.RECT();
            IntPtr cached = _codexHandle;
            long now = NowMs();
            if (cached != IntPtr.Zero && IsUsableCodexWindow(cached, out rect)
                && now - _lastWindowEnumerationMs < 1500)
                return cached;
            _lastWindowEnumerationMs = now;
            return FindCodexWindow(out rect);
        }

        private static bool IsUsableCodexWindow(IntPtr hwnd, out NativeMethods.RECT rect)
        {
            rect = new NativeMethods.RECT();
            if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd)) return false;
            if (!NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd)) return false;
            int cloaked;
            if (NativeMethods.DwmGetWindowAttribute(hwnd, 14, out cloaked, 4) == 0 && cloaked != 0) return false;
            if (!NativeMethods.GetWindowRect(hwnd, out rect)) return false;
            if (!RectIntersectsAnyScreen(rect)) return false;
            return rect.Right - rect.Left >= 500 && rect.Bottom - rect.Top >= 350;
        }

        private void HideWidget(bool logReason)
        {
            if (_shown || (_window != null && _window.IsVisible))
            {
                try { _window.Hide(); } catch { }
                if (logReason) WriteLog("widget hidden: Codex is not on main chat or profile menu is open");
            }
            _shown = false;
            _lastWidgetHandle = IntPtr.Zero;
        }

        private void ShowWidget(IntPtr codexHandle, NativeMethods.RECT rect, int sidebarLeft, int sidebarRight, double scale)
        {
            WindowInteropHelper helper = new WindowInteropHelper(_window);
            helper.Owner = codexHandle;
            _window.Width = (sidebarRight - sidebarLeft) / scale;
            _window.Height = WindowHeightDip;
            _window.Left = sidebarLeft / scale;
            _window.Top = rect.Bottom / scale - DefaultBottomInset;
            _window.Show();
            _widgetHandle = helper.Handle;
            _lastWidgetHandle = IntPtr.Zero;
            _shown = true;
            WriteLog("widget shown: Codex main chat");
        }

        private IntPtr EnsureWidgetHandle()
        {
            if (_widgetHandle != IntPtr.Zero) return _widgetHandle;
            WindowInteropHelper helper = new WindowInteropHelper(_window);
            _widgetHandle = helper.Handle;
            if (_widgetHandle == IntPtr.Zero) _widgetHandle = helper.EnsureHandle();
            return _widgetHandle;
        }

        /// <summary>每帧用 Win32 SetWindowPos 直接设置额度条原生窗口的位置与宽高（物理像素）。</summary>
        private void MoveWidgetNative(IntPtr codexHandle, NativeMethods.RECT rect, int sidebarLeft, int sidebarRight, double scale)
        {
            IntPtr widgetHandle = EnsureWidgetHandle();
            if (widgetHandle == IntPtr.Zero) return;
            int widthPx = sidebarRight - sidebarLeft;
            int heightPx = (int)Math.Round(WindowHeightDip * scale);
            int bottomInsetPx = (int)Math.Round(DefaultBottomVisibleInset * scale);
            int y = rect.Bottom - bottomInsetPx - heightPx;
            if (widgetHandle == _lastWidgetHandle && sidebarLeft == _lastWidgetX && y == _lastWidgetY
                && widthPx == _lastWidgetWidth && heightPx == _lastWidgetHeight)
                return;
            if (NativeMethods.SetWindowPos(widgetHandle, IntPtr.Zero, sidebarLeft, y, widthPx, heightPx,
                NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE))
            {
                _lastWidgetHandle = widgetHandle;
                _lastWidgetX = sidebarLeft;
                _lastWidgetY = y;
                _lastWidgetWidth = widthPx;
                _lastWidgetHeight = heightPx;
            }
        }

        private double GetCachedScale(IntPtr hwnd)
        {
            long now = NowMs();
            if (hwnd == _scaleHandle && now - _scaleCheckedAtMs < 250) return _cachedScale;
            _cachedScale = GetScale(hwnd);
            _scaleHandle = hwnd;
            _scaleCheckedAtMs = now;
            return _cachedScale;
        }

        private static double GetScale(IntPtr hwnd)
        {
            try
            {
                uint dpi = NativeMethods.GetDpiForWindow(hwnd);
                return dpi > 0 ? dpi / 96.0 : 1.0;
            }
            catch { return 1.0; }
        }

        private static IntPtr FindCodexWindow(out NativeMethods.RECT bestRect)
        {
            IntPtr best = IntPtr.Zero;
            NativeMethods.RECT foundRect = new NativeMethods.RECT();
            long bestArea = 0;
            HashSet<uint> codexProcessIds = new HashSet<uint>();
            foreach (string processName in new[] { "ChatGPT", "Codex" })
            {
                try
                {
                    foreach (Process process in Process.GetProcessesByName(processName))
                    {
                        try { codexProcessIds.Add((uint)process.Id); }
                        finally { process.Dispose(); }
                    }
                }
                catch { }
            }
            NativeMethods.EnumWindows(delegate(IntPtr hwnd, IntPtr unused)
            {
                try
                {
                    if (!NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd)) return true;
                    int cloaked;
                    if (NativeMethods.DwmGetWindowAttribute(hwnd, 14, out cloaked, 4) == 0 && cloaked != 0) return true;
                    int titleLength = NativeMethods.GetWindowTextLength(hwnd);
                    if (titleLength == 0) return true;
                    uint pid;
                    NativeMethods.GetWindowThreadProcessId(hwnd, out pid);
                    bool isCodex = pid != 0 && codexProcessIds.Contains(pid);
                    if (!isCodex)
                    {
                        System.Text.StringBuilder title = new System.Text.StringBuilder(titleLength + 1);
                        NativeMethods.GetWindowText(hwnd, title, title.Capacity);
                        string text = title.ToString();
                        isCodex = String.Equals(text, "ChatGPT", StringComparison.OrdinalIgnoreCase) ||
                                  String.Equals(text, "Codex", StringComparison.OrdinalIgnoreCase);
                    }
                    if (!isCodex) return true;
                    NativeMethods.RECT rect;
                    if (!NativeMethods.GetWindowRect(hwnd, out rect)) return true;
                    if (!RectIntersectsAnyScreen(rect)) return true;
                    long area = (long)(rect.Right - rect.Left) * (rect.Bottom - rect.Top);
                    if (rect.Right - rect.Left < 500 || rect.Bottom - rect.Top < 350 || area <= bestArea) return true;
                    best = hwnd;
                    foundRect = rect;
                    bestArea = area;
                }
                catch { }
                return true;
            }, IntPtr.Zero);
            bestRect = foundRect;
            return best;
        }

        private static bool RectIntersectsAnyScreen(NativeMethods.RECT rect)
        {
            foreach (Forms.Screen screen in Forms.Screen.AllScreens)
            {
                Rectangle area = screen.Bounds;
                if (rect.Right > area.Left && rect.Left < area.Right && rect.Bottom > area.Top && rect.Top < area.Bottom) return true;
            }
            return false;
        }

        private void OnMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;
            if (e.ClickCount == 2)
            {
                RefreshCodexStateAndVisibility();
                _app.Dispatcher.BeginInvoke(new Action(async delegate { await RefreshAsync(true); }));
            }
        }

        private void UpdateSchedule()
        {
            if (_exiting) return;
            try
            {
                long nowMs = NowMs();
                PeriodSpan span = QuotaSchedule.GetSpan(nowMs);
                PricingPeriod kind = span != null ? span.Kind : QuotaSchedule.CurrentPeriod(nowMs);
                bool peak = kind == PricingPeriod.Peak;
                _isPeak = peak;
                if (_periodText != null)
                {
                    _periodText.Text = peak ? "高峰" : "空闲";
                    _periodText.Foreground = peak ? _theme.PeakText : _theme.OffPeakText;
                }
                if (_remainText != null)
                    _remainText.Text = span == null ? "" : "剩 " + QuotaSchedule.FormatRemain(span.RemainMs);
                if (_timelineBar != null)
                    _timelineBar.Update(QuotaSchedule.GetPeakHours(nowMs), QuotaSchedule.PointerFraction(nowMs));
            }
            catch { }
        }

        /// <summary>应用整套浅色 / 深色调色板到卡片底色、文字、余额胶囊与刻度条。</summary>
        private void ApplyTheme(ThemePalette palette)
        {
            if (palette == null) palette = ThemePalette.Light;
            _theme = palette;
            if (_surface != null) _surface.Background = palette.Surface;
            if (_todayLabel != null) _todayLabel.Foreground = palette.MutedText;
            if (_monthLabel != null) _monthLabel.Foreground = palette.MutedText;
            if (_todayText != null) _todayText.Foreground = palette.MutedText;
            if (_monthText != null) _monthText.Foreground = palette.MutedText;
            if (_remainText != null) _remainText.Foreground = palette.MutedText;
            if (_periodText != null) _periodText.Foreground = _isPeak ? palette.PeakText : palette.OffPeakText;
            if (_timelineBar != null) _timelineBar.SetPalette(palette);
            ApplyBalanceStyle();
        }

        /// <summary>每 150 ms 只读检测 Codex 的 appearanceTheme（system 时跟随 Windows 应用深浅色）。</summary>
        private void UpdateThemeFromCodex()
        {
            if (_exiting) return;
            CodexTheme detected = ThemeDetector.DetectEffectiveTheme(_activeCodexTheme);
            if (detected == _activeCodexTheme) return;
            _activeCodexTheme = detected;
            ApplyTheme(detected == CodexTheme.Dark ? ThemePalette.Dark : ThemePalette.Light);
            WriteLog("theme switched to " + (detected == CodexTheme.Dark ? "dark" : "light"));
        }

        private async Task RefreshAsync(bool manual)
        {
            if (_refreshing) return;
            _refreshing = true;
            BeginRefreshUi();
            DateTime attempt = DateTime.Now;
            _snapshot.LastAttemptAt = attempt;
            try
            {
                BalanceReading official = null;
                BalanceReading platformBalance = null;
                CostReading today = null;
                CostReading month = null;
                string officialError = null;
                string platformError = null;
                string apiKey = null;
                string platformToken = null;
                try { apiKey = Credentials.ReadApiKey(); }
                catch (Exception ex) { officialError = "无法读取 Codex 配置：" + ex.Message; }
                try { platformToken = Credentials.ReadPlatformToken(); }
                catch { platformError = "本机账单会话无法解密"; }

                if (!String.IsNullOrWhiteSpace(apiKey))
                {
                    try { official = await DeepSeekClient.GetOfficialBalanceAsync(apiKey); }
                    catch (Exception ex) { officialError = FriendlyError(ex); }
                }
                else if (officialError == null) officialError = "未在 Codex 配置中找到 DeepSeek API Key";

                if (!String.IsNullOrWhiteSpace(platformToken))
                {
                    long todayStart, tomorrow, monthStart, nextMonth;
                    DeepSeekClient.GetBeijingMonthToDate(out todayStart, out tomorrow, out monthStart, out nextMonth);
                    Task<BalanceReading> balanceTask = DeepSeekClient.GetPlatformBalanceAsync(platformToken);
                    Task<CostReading> todayTask = DeepSeekClient.GetCostAsync(platformToken, todayStart, tomorrow);
                    Task<CostReading> monthTask = DeepSeekClient.GetCostAsync(platformToken, monthStart, nextMonth);
                    try { platformBalance = await balanceTask; } catch (Exception ex) { platformError = FriendlyError(ex); }
                    try { today = await todayTask; } catch (Exception ex) { if (platformError == null) platformError = FriendlyError(ex); }
                    try { month = await monthTask; } catch (Exception ex) { if (platformError == null) platformError = FriendlyError(ex); }
                }
                else if (platformError == null) platformError = "尚未保存 DeepSeek 平台账单会话";

                bool balanceLive = false;
                if (official != null)
                {
                    _snapshot.Balance = official.Amount;
                    _snapshot.BalanceCurrency = official.Currency;
                    _snapshot.BalanceAvailable = official.Available;
                    balanceLive = true;
                }
                else if (platformBalance != null)
                {
                    _snapshot.Balance = platformBalance.Amount;
                    _snapshot.BalanceCurrency = platformBalance.Currency;
                    _snapshot.BalanceAvailable = platformBalance.Available;
                    balanceLive = true;
                }

                bool costsLive = today != null && month != null;
                if (costsLive)
                {
                    _snapshot.TodayCost = today.Amount;
                    _snapshot.MonthCost = month.Amount;
                    _snapshot.CostCurrency = today.Currency;
                    _snapshot.UpdatedAt = DateTime.Now;
                }

                bool hadCosts = _snapshot.TodayCost.HasValue && _snapshot.MonthCost.HasValue;
                if (balanceLive && costsLive)
                {
                    _snapshot.Health = DataHealth.Live;
                    _snapshot.Message = "实时数据 · 更新于 " + _snapshot.UpdatedAt.ToString("HH:mm:ss");
                }
                else if (balanceLive && !hadCosts)
                {
                    _snapshot.Health = DataHealth.BalanceOnly;
                    _snapshot.Message = "余额实时；今日/本月账单暂不可用：" + (platformError ?? "未知原因");
                }
                else if (balanceLive || hadCosts)
                {
                    _snapshot.Health = DataHealth.Stale;
                    _snapshot.Message = (balanceLive ? "余额已更新；消费为上次账单。" : "暂时无法连接，显示上次数据。") + (platformError ?? officialError ?? "");
                }
                else
                {
                    _snapshot.Health = DataHealth.Error;
                    _snapshot.Message = officialError ?? platformError ?? "暂时无法读取 DeepSeek 数据";
                }
                UpdateUi();
                WriteStatus();
                WriteLog("refresh ok health=" + _snapshot.Health + " balance=" + FmtRaw(_snapshot.Balance) + " today=" + FmtRaw(_snapshot.TodayCost) + " month=" + FmtRaw(_snapshot.MonthCost) + (platformError != null ? " platform=" + platformError : ""));
            }
            catch (Exception ex)
            {
                _snapshot.Message = "刷新失败：" + ex.Message;
                if (_snapshot.Health == DataHealth.Live) _snapshot.Health = DataHealth.Stale;
                UpdateUi();
                WriteLog("refresh error " + ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                _refreshing = false;
                EndRefreshUi();
            }
        }

        private static string FriendlyError(Exception ex)
        {
            QuotaException q = ex as QuotaException;
            return q != null ? q.Message : ex.Message;
        }

        private static string FormatBalanceNumber(decimal amount)
        {
            // 与参考实现一致：≥1000 取整，<1000 保留两位小数。
            if (Math.Abs(amount) >= 1000m) return Math.Round(amount, 0, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture);
            return amount.ToString("0.00", CultureInfo.InvariantCulture);
        }

        private static double BalanceFontSize(string numberText)
        {
            string intPart = numberText.Split('.')[0].TrimStart('-');
            int digits = 0;
            foreach (char c in intPart) { if (c >= '0' && c <= '9') digits++; }
            if (digits >= 7) return 11.5;
            if (digits >= 3) return 13.0;
            return 16.0;
        }

        private void ApplyBalanceStyle()
        {
            if (_balancePill == null || _balanceText == null) return;
            decimal? amount = _snapshot.Balance;
            bool depleted = amount.HasValue && (!_snapshot.BalanceAvailable || amount.Value <= 0m);
            bool low = amount.HasValue && !depleted && amount.Value > 0m && amount.Value < LowBalanceThreshold;
            string currency = String.IsNullOrWhiteSpace(_snapshot.BalanceCurrency) ? "CNY" : _snapshot.BalanceCurrency.ToUpperInvariant();
            SolidColorBrush fg;
            SolidColorBrush bg;
            string display;
            if (depleted)
            {
                display = "充值";
                fg = _theme.DepletedText;
                bg = _hoverPill ? _theme.DepletedHoverBack : _theme.DepletedBack;
                _balanceText.FontSize = 16.0;
            }
            else if (!amount.HasValue)
            {
                display = "— " + currency;
                fg = _snapshot.Health == DataHealth.Error ? _theme.DepletedText : _theme.MutedText;
                bg = _snapshot.Health == DataHealth.Error
                    ? (_hoverPill ? _theme.DepletedHoverBack : _theme.DepletedBack)
                    : _theme.HealthyBack;
                _balanceText.FontSize = 16.0;
            }
            else
            {
                string numberText = FormatBalanceNumber(amount.Value);
                display = numberText + " " + currency;
                fg = low ? _theme.LowText : _theme.HealthyText;
                bg = low
                    ? (_hoverPill ? _theme.LowHoverBack : _theme.LowBack)
                    : (_hoverPill ? _theme.HealthyHoverBack : _theme.HealthyBack);
                _balanceText.FontSize = BalanceFontSize(numberText);
            }
            _balanceText.Text = display;
            _balanceText.Foreground = fg;
            _balancePill.Background = bg;
        }

        private void UpdateUi()
        {
            if (_window == null) return;
            if (_todayText != null)
                _todayText.Text = _snapshot.TodayCost.HasValue ? FormatMoney(_snapshot.TodayCost.Value, _snapshot.CostCurrency) : CurrencySymbol(_snapshot.CostCurrency) + "—";
            if (_monthText != null)
                _monthText.Text = _snapshot.MonthCost.HasValue ? FormatMoney(_snapshot.MonthCost.Value, _snapshot.CostCurrency) : CurrencySymbol(_snapshot.CostCurrency) + "—";
            ApplyBalanceStyle();

            string balanceText = _snapshot.Balance.HasValue ? FormatMoney(_snapshot.Balance.Value, _snapshot.BalanceCurrency) : "—";
            string todayText = _snapshot.TodayCost.HasValue ? FormatMoney(_snapshot.TodayCost.Value, _snapshot.CostCurrency) : "—";
            string monthText = _snapshot.MonthCost.HasValue ? FormatMoney(_snapshot.MonthCost.Value, _snapshot.CostCurrency) : "—";
            _window.ToolTip = "余额 " + balanceText + " · 今日 " + todayText + " · 本月 " + monthText + "\n" + _snapshot.Message
                + "\n北京时间自然日 / 自然月 · 双击刷新，右键菜单";
            if (_tray != null)
                _tray.Text = Truncate("SideQuota  " + balanceText + " · 今日 " + todayText, 63);
        }

        private void BeginRefreshUi()
        {
            try { if (_window != null) _window.ToolTip = "正在刷新 DeepSeek 余额与账单…"; } catch { }
        }

        private void EndRefreshUi()
        {
            UpdateUi();
        }

        private static string CurrencySymbol(string currency)
        {
            if (String.Equals(currency, "CNY", StringComparison.OrdinalIgnoreCase)) return "¥";
            if (String.Equals(currency, "USD", StringComparison.OrdinalIgnoreCase)) return "$";
            return (currency ?? "") + " ";
        }

        private static string FormatMoney(decimal amount, string currency)
        {
            string symbol = CurrencySymbol(currency);
            string number = Math.Abs(amount).ToString("N2", CultureInfo.InvariantCulture);
            return amount < 0 ? "-" + symbol + number : symbol + number;
        }

        private static string Truncate(string value, int max) { return value.Length <= max ? value : value.Substring(0, max); }
        private static string FmtRaw(decimal? value) { return value.HasValue ? value.Value.ToString("0.########", CultureInfo.InvariantCulture) : "null"; }

        private void WriteStatus()
        {
            try
            {
                long nowMs = NowMs();
                PeriodSpan span = QuotaSchedule.GetSpan(nowMs);
                Dictionary<string, object> status = new Dictionary<string, object>();
                status["updatedAt"] = _snapshot.UpdatedAt == DateTime.MinValue ? null : _snapshot.UpdatedAt.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture);
                status["attemptAt"] = _snapshot.LastAttemptAt.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture);
                status["health"] = _snapshot.Health.ToString();
                status["balance"] = _snapshot.Balance;
                status["balanceCurrency"] = _snapshot.BalanceCurrency;
                status["todayCost"] = _snapshot.TodayCost;
                status["monthCost"] = _snapshot.MonthCost;
                status["costCurrency"] = _snapshot.CostCurrency;
                status["message"] = _snapshot.Message;
                status["timeBasis"] = "Beijing UTC+8 natural day/month";
                status["period"] = span != null && span.Kind == PricingPeriod.Peak ? "peak" : "offpeak";
                status["periodRemainMs"] = span != null ? (object)span.RemainMs : null;
                status["periodRemainText"] = span != null ? QuotaSchedule.FormatRemain(span.RemainMs) : "";
                status["theme"] = _theme != null && _theme.IsDark ? "dark" : "light";
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                string temp = _statusFile + ".tmp";
                File.WriteAllText(temp, serializer.Serialize(status), new UTF8Encoding(false));
                if (File.Exists(_statusFile)) File.Replace(temp, _statusFile, null); else File.Move(temp, _statusFile);
            }
            catch { }
        }

        private void WriteLog(string message)
        {
            try
            {
                if (File.Exists(_logFile) && new FileInfo(_logFile).Length > 512 * 1024)
                {
                    string old = _logFile + ".old";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(_logFile, old);
                }
                File.AppendAllText(_logFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "  " + message + Environment.NewLine, new UTF8Encoding(false));
            }
            catch { }
        }

        private static string StartupShortcutPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "SideQuota.lnk"); }
        }

        private void ToggleStartup()
        {
            try
            {
                string path = StartupShortcutPath;
                if (File.Exists(path)) { File.Delete(path); return; }
                string exe = Process.GetCurrentProcess().MainModule.FileName;
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                object shell = Activator.CreateInstance(shellType);
                object link = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { path });
                Type linkType = link.GetType();
                linkType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, link, new object[] { exe });
                linkType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, link, new object[] { Path.GetDirectoryName(exe) });
                linkType.InvokeMember("Description", BindingFlags.SetProperty, null, link, new object[] { "SideQuota · DeepSeek 余额与峰谷时段" });
                linkType.InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
            }
            catch (Exception ex) { _tray.ShowBalloonTip(3500, "SideQuota", "无法修改开机启动：" + ex.Message, Forms.ToolTipIcon.Warning); }
        }

        private void OpenUsage()
        {
            try { Process.Start(new ProcessStartInfo("https://platform.deepseek.com/usage") { UseShellExecute = true }); }
            catch { }
        }

        private void StartMenuDismissHook()
        {
            HwndSource source = PresentationSource.FromVisual(_menu) as HwndSource;
            if (source != null) _menuPopupHandle = source.Handle;
            if (_menuMouseHook != IntPtr.Zero) return;
            try
            {
                IntPtr module = NativeMethods.GetModuleHandle(null);
                _menuMouseHook = NativeMethods.SetWindowsHookEx(14, _menuMouseProc, module, 0);
                if (_menuMouseHook == IntPtr.Zero) WriteLog("menu dismiss hook failed error=" + Marshal.GetLastWin32Error());
            }
            catch { _menuMouseHook = IntPtr.Zero; }
        }

        private void StopMenuDismissHook()
        {
            if (_menuMouseHook == IntPtr.Zero) return;
            try { NativeMethods.UnhookWindowsHookEx(_menuMouseHook); } catch { }
            _menuMouseHook = IntPtr.Zero;
        }

        private IntPtr OnGlobalMenuMouseDown(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && _menu != null && _menu.IsOpen)
            {
                try
                {
                    int message = wParam.ToInt32();
                    bool mouseDown = message == 0x0201 || message == 0x0204 || message == 0x0207 || message == 0x020B;
                    bool mouseUp = message == 0x0202 || message == 0x0205 || message == 0x0208 || message == 0x020C;
                    if (mouseDown || mouseUp)
                    {
                        NativeMethods.MSLLHOOKSTRUCT info = (NativeMethods.MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(NativeMethods.MSLLHOOKSTRUCT));
                        bool insideMenu = false;
                        HwndSource source = PresentationSource.FromVisual(_menu) as HwndSource;
                        NativeMethods.RECT menuRect;
                        if (source != null && source.Handle != IntPtr.Zero && NativeMethods.GetWindowRect(source.Handle, out menuRect))
                        {
                            insideMenu = info.Pt.X >= menuRect.Left && info.Pt.X < menuRect.Right && info.Pt.Y >= menuRect.Top && info.Pt.Y < menuRect.Bottom;
                        }
                        if (mouseDown && !insideMenu)
                        {
                            WriteLog("context menu dismissed by outside mouse down");
                            _app.Dispatcher.BeginInvoke(new Action(delegate
                            {
                                ForceHideMenu();
                            }));
                        }
                        else if (mouseDown && insideMenu)
                        {
                            WriteLog("context menu pointer down inside");
                            int virtualKey = message == 0x0201 ? 0x01 : message == 0x0204 ? 0x02 : message == 0x0207 ? 0x04 : 0x05;
                            ScheduleMenuCloseAfterRelease(virtualKey);
                        }
                        else if (mouseUp && insideMenu)
                        {
                            DispatcherTimer closeTimer = new DispatcherTimer(DispatcherPriority.Normal, _app.Dispatcher);
                            closeTimer.Interval = TimeSpan.FromMilliseconds(70);
                            closeTimer.Tick += delegate
                            {
                                closeTimer.Stop();
                                ForceHideMenu();
                            };
                            closeTimer.Start();
                        }
                    }
                }
                catch { }
            }
            return NativeMethods.CallNextHookEx(_menuMouseHook, nCode, wParam, lParam);
        }

        private void ScheduleMenuCloseAfterRelease(int virtualKey)
        {
            DispatcherTimer releasePoll = new DispatcherTimer(DispatcherPriority.Normal, _app.Dispatcher);
            releasePoll.Interval = TimeSpan.FromMilliseconds(35);
            int releasedTicks = 0;
            releasePoll.Tick += delegate
            {
                bool held = (NativeMethods.GetAsyncKeyState(virtualKey) & 0x8000) != 0;
                if (held) { releasedTicks = 0; return; }
                releasedTicks++;
                if (releasedTicks < 2) return;
                releasePoll.Stop();
                ForceHideMenu();
                WriteLog("context menu dismissed after selection");
            };
            releasePoll.Start();
        }

        private void ForceHideMenu()
        {
            try { if (_menu != null && _menu.IsOpen) _menu.IsOpen = false; } catch { }
            try
            {
                if (_menuPopupHandle != IntPtr.Zero)
                {
                    if (NativeMethods.IsWindow(_menuPopupHandle)) NativeMethods.ShowWindow(_menuPopupHandle, 0);
                    _menuPopupHandle = IntPtr.Zero;
                }
            }
            catch { _menuPopupHandle = IntPtr.Zero; }
            StopMenuDismissHook();
        }

        private void Shutdown()
        {
            if (_exiting) return;
            _exiting = true;
            StopMenuDismissHook();
            RemoveMoveHook();
            _uiInspector.Stop();
            try
            {
                if (_refreshTimer != null) _refreshTimer.Stop();
                if (_positionTimer != null) _positionTimer.Stop();
                if (_uiTimer != null) _uiTimer.Stop();
                if (_clockTimer != null) _clockTimer.Stop();
                if (_themeTimer != null) _themeTimer.Stop();
            }
            catch { }
            try { if (_tray != null) { _tray.Visible = false; _tray.Dispose(); } } catch { }
            try { if (_trayIcon != null) _trayIcon.Dispose(); } catch { }
            try { if (_window != null && _window.IsVisible) _window.Close(); } catch { }
            _app.Shutdown();
        }
    }
}
