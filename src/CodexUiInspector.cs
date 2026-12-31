using System;
using System.Diagnostics;
using System.Threading;
using System.Windows.Automation;

namespace DeepSeekQuotaBar
{
    /// <summary>
    /// 只读检查 Codex 主窗口当前界面状态（Windows UI Automation）：
    /// - 主聊天页：存在类名包含 ProseMirror 的消息输入框（Edit）；设置页及其他页面没有该输入框；
    /// - 左下角个人资料菜单：UIA 树中出现 Name 为「打开个人资料菜单」的 ControlType.Menu 时视为弹出；
    ///   同一按钮的 BoundingRectangle 左右边缘直接作为额度条左右边界（不含侧栏内边距）。
    ///
    /// 稳定性约束（v2.4.1 起）：所有 UIA 调用只在独立后台 MTA 线程中执行，额度条 UI 线程绝不同步等待。
    ///
    /// v2.5.0 提速 / v2.6.0 自适应宽度：
    /// - 分层轮询：账号菜单只做一次 FindFirst(Menu)，约 100 ms 一次；主聊天页/设置页需要枚举 Edit，约 300 ms 一次；
    /// - 非聊天页（设置页等）不再查询账号菜单；Codex 不可见时目标句柄为 0，后台线程完全不调用 UIA；
    /// - 有效显示状态变化时通过 StateChanged 事件立即通知 UI 线程（由 UI 线程 Dispatcher 隐藏/显示），
    ///   不再等待 220 ms 的 UI 定时器读取；该定时器只作为低频兜底；
    /// - 菜单查询同时读取账号按钮 BoundingRectangle，取其左右物理像素边缘并通过 BoundsChanged 推送；
    ///   边界连续变化时菜单查询临时提速到约 50 ms，停止变化 500 ms 后恢复 100 ms。
    /// </summary>
    internal sealed class CodexUiInspector
    {
        private const int MenuQueryIntervalMs = 100;
        private const int FastMenuQueryIntervalMs = 50;
        private const int PageQueryIntervalMs = 300;
        private const int LoopSliceMs = 10;
        private static readonly string[] ProfileMenuNames = { "打开个人资料菜单", "Open profile menu" };

        /// <summary>参数：目标 Codex 窗口句柄（long）与是否允许显示。事件在后台线程触发，订阅者需自行切回 UI 线程。</summary>
        public event Action<long, bool> StateChanged;

        /// <summary>参数：目标 Codex 窗口句柄（long）、侧边栏左边界物理像素、右边界物理像素。后台线程触发。</summary>
        public event Action<long, int, int> BoundsChanged;

        private readonly Thread _worker;
        private readonly object _boundsGate = new object();
        private long _targetHandle;
        private long _resultHandle;
        private long _boundsHandle;
        private int _boundsLeft;
        private int _boundsRight;
        private volatile bool _allowed;
        private volatile bool _stopping;

        public CodexUiInspector()
        {
            _worker = new Thread(WorkerLoop);
            _worker.IsBackground = true;
            _worker.Name = "CodexUiInspector";
            try { _worker.SetApartmentState(ApartmentState.MTA); } catch { }
            _worker.Start();
        }

        /// <summary>UI 线程调用：告知后台线程当前要检测的 Codex 窗口句柄（0 表示 Codex 不可见/最小化）。</summary>
        public void SetTarget(IntPtr codexHandle)
        {
            long value = codexHandle.ToInt64();
            long old = Interlocked.Exchange(ref _targetHandle, value);
            if (old != value)
            {
                Interlocked.Exchange(ref _resultHandle, 0);
                _allowed = false;
            }
        }

        /// <summary>UI 线程调用：只读、非阻塞；仅当后台线程已针对该句柄完成检测时返回结果。</summary>
        public bool IsAllowedFor(IntPtr codexHandle)
        {
            long handle = codexHandle.ToInt64();
            if (handle == 0) return false;
            return Interlocked.Read(ref _resultHandle) == handle && _allowed;
        }

        /// <summary>UI 线程调用：只读、非阻塞；返回后台线程最近一次读到的该句柄侧边栏左右边界（物理像素）。</summary>
        public bool TryGetSidebarBounds(IntPtr codexHandle, out int left, out int right)
        {
            left = 0;
            right = 0;
            long handle = codexHandle.ToInt64();
            if (handle == 0) return false;
            lock (_boundsGate)
            {
                if (_boundsHandle != handle || _boundsRight <= _boundsLeft) return false;
                left = _boundsLeft;
                right = _boundsRight;
                return true;
            }
        }

        public void Stop()
        {
            _stopping = true;
        }

        private void ResetBounds()
        {
            lock (_boundsGate)
            {
                _boundsHandle = 0;
                _boundsLeft = 0;
                _boundsRight = 0;
            }
        }

        private bool UpdateBounds(long target, int left, int right)
        {
            bool changed = false;
            lock (_boundsGate)
            {
                if (_boundsHandle != target || _boundsLeft != left || _boundsRight != right)
                {
                    _boundsHandle = target;
                    _boundsLeft = left;
                    _boundsRight = right;
                    changed = true;
                }
            }
            if (changed) RaiseBoundsChanged(target, left, right);
            return changed;
        }

        private void WorkerLoop()
        {
            Stopwatch clock = Stopwatch.StartNew();
            IntPtr rootHandle = IntPtr.Zero;
            AutomationElement root = null;
            long activeTarget = 0;
            bool chatPage = false;
            bool menuOpen = false;
            bool menuKnown = false;
            bool hasResult = false;
            bool lastAllowed = false;
            long nextPageQuery = 0;
            long nextMenuQuery = 0;
            long fastMenuUntil = 0;

            while (!_stopping)
            {
                long target = Interlocked.Read(ref _targetHandle);
                if (target == 0)
                {
                    if (hasResult && lastAllowed)
                    {
                        hasResult = false;
                        lastAllowed = false;
                    }
                    activeTarget = 0;
                    chatPage = false;
                    menuOpen = false;
                    menuKnown = false;
                    root = null;
                    rootHandle = IntPtr.Zero;
                    Interlocked.Exchange(ref _resultHandle, 0);
                    _allowed = false;
                    ResetBounds();
                    fastMenuUntil = 0;
                    SleepInterruptible(150);
                    continue;
                }

                long now = clock.ElapsedMilliseconds;
                if (target != activeTarget)
                {
                    // 切换了 Codex 窗口：旧结果立即作废，并从页面查询开始重新判断。
                    activeTarget = target;
                    root = null;
                    rootHandle = IntPtr.Zero;
                    chatPage = false;
                    menuOpen = false;
                    menuKnown = false;
                    hasResult = false;
                    nextPageQuery = now;
                    nextMenuQuery = now;
                    fastMenuUntil = 0;
                    ResetBounds();
                }

                bool queryFailed = false;
                if (now >= nextPageQuery)
                {
                    try
                    {
                        IntPtr handle = new IntPtr(target);
                        if (root == null || rootHandle != handle)
                        {
                            rootHandle = handle;
                            root = AutomationElement.FromHandle(handle);
                        }
                        chatPage = root != null && FindComposer(root) != null;
                    }
                    catch (ElementNotAvailableException)
                    {
                        root = null;
                        rootHandle = IntPtr.Zero;
                        chatPage = false;
                        queryFailed = true;
                    }
                    catch
                    {
                        chatPage = false;
                        queryFailed = true;
                    }
                    nextPageQuery = now + PageQueryIntervalMs;
                    if (!chatPage)
                    {
                        // 设置页/其他非聊天页没有账号资料菜单，跳过菜单查询以降低 UIA 负载。
                        menuOpen = false;
                        menuKnown = true;
                    }
                    else if (!menuKnown || nextMenuQuery < now)
                    {
                        nextMenuQuery = now;
                    }
                }

                if (chatPage && now >= nextMenuQuery)
                {
                    try
                    {
                        IntPtr handle = new IntPtr(target);
                        if (root == null || rootHandle != handle)
                        {
                            rootHandle = handle;
                            root = AutomationElement.FromHandle(handle);
                        }
                        bool menuNow = false;
                        int sidebarLeft = 0;
                        int sidebarRight = 0;
                        bool hasBounds = false;
                        if (root != null)
                            QueryProfileMenu(root, out menuNow, out sidebarLeft, out sidebarRight, out hasBounds);
                        menuOpen = menuNow;
                        menuKnown = true;
                        if (hasBounds)
                        {
                            bool boundsChanged = UpdateBounds(target, sidebarLeft, sidebarRight);
                            // 宽度连续变化期间临时提速，停止变化 500 ms 后恢复 100 ms 常规频率。
                            if (boundsChanged) fastMenuUntil = now + 500;
                        }
                        else
                        {
                            // 侧边栏收起后账号按钮会从 UIA 树中消失；清空旧边界，让额度条随之隐藏。
                            ResetBounds();
                            fastMenuUntil = 0;
                        }
                    }
                    catch (ElementNotAvailableException)
                    {
                        root = null;
                        rootHandle = IntPtr.Zero;
                        menuOpen = false;
                        menuKnown = false;
                        queryFailed = true;
                    }
                    catch
                    {
                        menuOpen = false;
                        menuKnown = false;
                        queryFailed = true;
                    }
                    nextMenuQuery = now + (now < fastMenuUntil ? FastMenuQueryIntervalMs : MenuQueryIntervalMs);
                }

                bool allowed = chatPage && menuKnown && !menuOpen && !queryFailed;
                if (Interlocked.Read(ref _targetHandle) == target)
                {
                    bool changed = !hasResult || allowed != lastAllowed;
                    hasResult = true;
                    lastAllowed = allowed;
                    _allowed = allowed;
                    Interlocked.Exchange(ref _resultHandle, target);
                    if (changed) RaiseStateChanged(target, allowed);
                }

                SleepInterruptible(LoopSliceMs);
            }
        }

        private void SleepInterruptible(int milliseconds)
        {
            int slept = 0;
            while (slept < milliseconds && !_stopping)
            {
                Thread.Sleep(10);
                slept += 10;
            }
        }

        private void RaiseStateChanged(long handle, bool allowed)
        {
            Action<long, bool> handler = StateChanged;
            if (handler == null) return;
            try { handler(handle, allowed); } catch { }
        }

        private void RaiseBoundsChanged(long handle, int left, int right)
        {
            Action<long, int, int> handler = BoundsChanged;
            if (handler == null) return;
            try { handler(handle, left, right); } catch { }
        }

        /// <summary>
        /// 一次 Name 查询同时得到账号菜单是否展开，以及账号按钮的 BoundingRectangle。
        /// v2.6.1：按钮左右边缘直接作为额度条左右边界，不再向外扩 8 px；
        /// 按物理像素向内取整，避免小数 DPI 下出现亚像素向外超出。
        /// </summary>
        private static void QueryProfileMenu(AutomationElement root, out bool menuOpen,
            out int sidebarLeft, out int sidebarRight, out bool hasBounds)
        {
            menuOpen = false;
            sidebarLeft = 0;
            sidebarRight = 0;
            hasBounds = false;
            foreach (string name in ProfileMenuNames)
            {
                try
                {
                    PropertyCondition condition = new PropertyCondition(AutomationElement.NameProperty, name);
                    AutomationElementCollection matches = root.FindAll(TreeScope.Descendants, condition);
                    foreach (AutomationElement element in matches)
                    {
                        try
                        {
                            var info = element.Current;
                            if (info.ControlType == ControlType.Menu)
                            {
                                menuOpen = true;
                            }
                            else if (info.ControlType == ControlType.Button && !hasBounds)
                            {
                                var rect = info.BoundingRectangle;
                                if (!rect.IsEmpty
                                    && !Double.IsNaN(rect.Left) && !Double.IsInfinity(rect.Left)
                                    && !Double.IsNaN(rect.Right) && !Double.IsInfinity(rect.Right)
                                    && rect.Width > 100 && rect.Height > 10)
                                {
                                    int left = (int)Math.Ceiling(rect.Left);
                                    int right = (int)Math.Floor(rect.Right);
                                    if (right > left)
                                    {
                                        sidebarLeft = left;
                                        sidebarRight = right;
                                        hasBounds = true;
                                    }
                                }
                            }
                        }
                        catch { }
                    }
                    if (menuOpen || hasBounds) break;
                }
                catch { }
            }
        }

        /// <summary>
        /// 消息输入框的类名在未聚焦时为 "ProseMirror"，聚焦后会追加 " ProseMirror-focused"，
        /// 因此不能用完整类名精确匹配，改为在所有 Edit 控件中检查类名是否包含 ProseMirror。
        /// </summary>
        private static AutomationElement FindComposer(AutomationElement root)
        {
            try
            {
                PropertyCondition editCondition = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit);
                AutomationElementCollection edits = root.FindAll(TreeScope.Descendants, editCondition);
                foreach (AutomationElement edit in edits)
                {
                    try
                    {
                        string className = edit.Current.ClassName;
                        if (!String.IsNullOrEmpty(className)
                            && className.IndexOf("ProseMirror", StringComparison.Ordinal) >= 0)
                            return edit;
                    }
                    catch { }
                }
            }
            catch { }
            return null;
        }
    }
}
