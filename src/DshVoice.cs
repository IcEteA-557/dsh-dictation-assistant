using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;

namespace DshDictation
{
    internal enum DshPhase
    {
        Closed,
        Background,
        Unknown,
        Idle,
        Recording,
        Feedback,
        Pending,
        Transcribing,
        Unavailable
    }

    internal sealed class DshSnapshot
    {
        public DshPhase Phase = DshPhase.Unknown;
        public IntPtr Window;
        public string Title = "";
        public bool IsForeground;
        public bool StartEnabled;
        public bool StopEnabled;
        public bool RetryEnabled;
        public bool InsertEnabled;
        public AutomationElement StartButton;
        public AutomationElement StopButton;
        public AutomationElement RetryButton;
        public AutomationElement InsertButton;
        public AutomationElement Composer;

        public bool HasComposer { get { return Composer != null; } }

        public string PhaseText
        {
            get
            {
                switch (Phase)
                {
                    case DshPhase.Idle: return "空闲";
                    case DshPhase.Recording: return "正在录音";
                    case DshPhase.Feedback: return "上一轮未识别到文字";
                    case DshPhase.Pending: return "文字已识别，待插入";
                    case DshPhase.Transcribing: return "正在识别";
                    case DshPhase.Unavailable: return "语音输入不可用";
                    case DshPhase.Closed: return "DSH 未运行";
                    case DshPhase.Background: return "DSH 已收纳到后台";
                    default: return "未识别到语音状态";
                }
            }
        }
    }

    /// <summary>
    /// Talks to DSH's own accessible voice buttons. It never types into or sends the draft.
    /// </summary>
    internal static class DshVoice
    {
        private static readonly HashSet<string> StartNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "开始录音", "Start recording"
        };
        private static readonly HashSet<string> StopNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "停止并识别", "Stop and transcribe"
        };
        private static readonly HashSet<string> RetryNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "重新录音", "Record again"
        };
        private static readonly HashSet<string> InsertNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "插入文字", "Insert text"
        };

        public static IntPtr FindDshWindow(out string title, out int processId)
        {
            title = "";
            processId = 0;

            // Process.MainWindowHandle only reports a visible window. When DSH's close button
            // hides its window in the notification area, the HWND still exists: enumerate all
            // top-level windows owned by DSH processes so a hidden or minimized window is found too.
            HashSet<uint> dshProcessIds = new HashSet<uint>();
            try
            {
                foreach (Process p in Process.GetProcessesByName("DeepSeek Harness"))
                {
                    try { dshProcessIds.Add((uint)p.Id); }
                    finally { p.Dispose(); }
                }
            }
            catch { return IntPtr.Zero; }
            if (dshProcessIds.Count == 0) return IntPtr.Zero;

            IntPtr bestWindow = IntPtr.Zero;
            string bestTitle = "";
            uint bestProcessId = 0;
            int bestScore = -1;
            Native.EnumWindows(delegate(IntPtr h, IntPtr lParam)
            {
                uint ownerPid;
                Native.GetWindowThreadProcessId(h, out ownerPid);
                if (!dshProcessIds.Contains(ownerPid)) return true;

                StringBuilder className = new StringBuilder(128);
                if (Native.GetClassName(h, className, className.Capacity) <= 0) return true;
                if (className.ToString() != "Chrome_WidgetWin_1") return true;

                StringBuilder windowTitle = new StringBuilder(1024);
                if (Native.GetWindowText(h, windowTitle, windowTitle.Capacity) <= 0) return true;
                string t = windowTitle.ToString();
                if (!t.EndsWith("DeepSeek Harness", StringComparison.OrdinalIgnoreCase)) return true;

                // Prefer a visible, restored main window if more than one candidate exists.
                int score = 1;
                if (Native.IsWindowVisible(h)) score = Native.IsIconic(h) ? 2 : 3;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestWindow = h;
                    bestTitle = t;
                    bestProcessId = ownerPid;
                }
                return true;
            }, IntPtr.Zero);

            if (bestWindow != IntPtr.Zero)
            {
                title = bestTitle;
                processId = (int)bestProcessId;
            }
            return bestWindow;
        }

        /// <summary>True when DSH is hidden in the notification area or minimized.</summary>
        public static bool IsHiddenOrMinimized(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return false;
            try { return !Native.IsWindowVisible(hwnd) || Native.IsIconic(hwnd); }
            catch { return false; }
        }

        public static DshSnapshot Read(IntPtr hwnd)
        {
            DshSnapshot s = new DshSnapshot();
            s.Window = hwnd;
            if (hwnd == IntPtr.Zero) { s.Phase = DshPhase.Closed; return s; }
            try
            {
                s.IsForeground = IsForegroundFor(hwnd);
                AutomationElement root = AutomationElement.FromHandle(hwnd);
                try { s.Title = root.Current.Name ?? ""; } catch { s.Title = ""; }
                if (root == null) { s.Phase = DshPhase.Closed; return s; }

                bool hasCancel = false;
                bool hasSetupTrigger = false;
                AutomationElementCollection buttons = root.FindAll(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
                for (int i = 0; i < buttons.Count; i++)
                {
                    AutomationElement b = buttons[i];
                    string name;
                    bool enabled;
                    try { name = b.Current.Name ?? ""; enabled = b.Current.IsEnabled; }
                    catch { continue; }
                    if (StartNames.Contains(name)) { s.StartButton = b; s.StartEnabled = enabled; }
                    else if (StopNames.Contains(name)) { s.StopButton = b; s.StopEnabled = enabled; }
                    else if (RetryNames.Contains(name)) { s.RetryButton = b; s.RetryEnabled = enabled; }
                    else if (InsertNames.Contains(name)) { s.InsertButton = b; s.InsertEnabled = enabled; }
                    else if (name == "取消" || name == "Cancel") hasCancel = true;
                    else if (name == "打开语音输入引导" || name == "Open voice input setup") hasSetupTrigger = true;
                }

                if (s.StopButton != null) s.Phase = DshPhase.Recording;
                else if (s.RetryButton != null) s.Phase = DshPhase.Feedback;
                else if (s.InsertButton != null) s.Phase = DshPhase.Pending;
                else if (s.StartButton != null) s.Phase = s.StartEnabled ? DshPhase.Idle : DshPhase.Unavailable;
                else if (hasCancel) s.Phase = DshPhase.Transcribing;
                else if (hasSetupTrigger) s.Phase = DshPhase.Unavailable;
                else s.Phase = DshPhase.Unknown;

                s.Composer = FindComposer(root);
                return s;
            }
            catch (ElementNotAvailableException) { s.Phase = DshPhase.Closed; return s; }
            catch (Exception ex)
            {
                Logger.Write("读取 DSH 控件失败：" + ex.Message);
                s.Phase = DshPhase.Unknown;
                return s;
            }
        }

        private static AutomationElement FindComposer(AutomationElement root)
        {
            AutomationElementCollection edits = root.FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
            AutomationElement widest = null;
            double widestWidth = -1;
            for (int i = 0; i < edits.Count; i++)
            {
                AutomationElement e = edits[i];
                try
                {
                    string name = e.Current.Name ?? "";
                    if (name.Contains("搜索会话") || name.Equals("Search chats", StringComparison.OrdinalIgnoreCase) || name.Equals("Search conversations", StringComparison.OrdinalIgnoreCase)) continue;
                    double width = e.Current.BoundingRectangle.Width;
                    if (name.Contains("发消息或创建任务") || width > widestWidth)
                    {
                        if (widest == null || name.Contains("发消息或创建任务") || width > widestWidth)
                        {
                            widest = e;
                            widestWidth = Math.Max(width, 0);
                        }
                    }
                }
                catch { }
            }
            return widest;
        }

        public static bool IsComposerFocused(AutomationElement composer)
        {
            if (composer == null) return false;
            try
            {
                AutomationElement focused = AutomationElement.FocusedElement;
                if (focused == null) return false;
                if (Automation.Compare(focused, composer)) return true;
                TreeWalker walker = TreeWalker.ControlViewWalker;
                AutomationElement p = focused;
                for (int i = 0; i < 8 && p != null; i++)
                {
                    p = walker.GetParent(p);
                    if (p != null && Automation.Compare(p, composer)) return true;
                }
            }
            catch { }
            return false;
        }

        public static bool TryFocusComposer(IntPtr hwnd, out string error)
        {
            error = null;
            try
            {
                AutomationElement root = AutomationElement.FromHandle(hwnd);
                AutomationElement composer = FindComposer(root);
                if (composer == null)
                {
                    error = "没有找到 DSH 的消息输入框";
                    return false;
                }
                if (!IsComposerFocused(composer))
                {
                    composer.SetFocus();
                    Thread.Sleep(80);
                }
                if (IsComposerFocused(composer)) return true;
                error = "消息输入框没有取得键盘焦点";
                return false;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static bool Invoke(AutomationElement button, out string error)
        {
            error = null;
            if (button == null) { error = "找不到要操作的语音按钮"; return false; }
            try
            {
                object pattern;
                if (!button.TryGetCurrentPattern(InvokePattern.Pattern, out pattern))
                {
                    error = "语音按钮当前不可用";
                    return false;
                }
                ((InvokePattern)pattern).Invoke();
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        /// <summary>
        /// True when DSH (or a Chromium child window inside it) owns the foreground.
        /// Electron may report a Chrome_RenderWidgetHostHWND as the active window.
        /// </summary>
        public static bool IsForegroundFor(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return false;
            IntPtr fg = Native.GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;
            return fg == hwnd || Native.GetAncestor(fg, Native.GA_ROOT) == hwnd;
        }

        private static bool InvokeTrayElement(AutomationElement element, string action)
        {
            if (element == null) return false;
            try
            {
                object pattern;
                if (!element.TryGetCurrentPattern(InvokePattern.Pattern, out pattern)) return false;
                ((InvokePattern)pattern).Invoke();
                return true;
            }
            catch (Exception ex)
            {
                Logger.Write(action + "失败：" + ex.Message);
                return false;
            }
        }

        private static AutomationElement FindHiddenIconsToggle(out AutomationElement taskbar)
        {
            taskbar = null;
            try
            {
                AutomationElementCollection tops = AutomationElement.RootElement.FindAll(TreeScope.Children, Condition.TrueCondition);
                for (int i = 0; i < tops.Count; i++)
                {
                    AutomationElement top = tops[i];
                    string cls;
                    try { cls = top.Current.ClassName ?? ""; }
                    catch { continue; }
                    if (cls != "Shell_TrayWnd" && cls != "Shell_SecondaryTrayWnd") continue;
                    AutomationElementCollection buttons = top.FindAll(TreeScope.Descendants,
                        new AndCondition(
                            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                            new PropertyCondition(AutomationElement.AutomationIdProperty, "SystemTrayIcon")));
                    for (int j = 0; j < buttons.Count; j++)
                    {
                        string name;
                        try { name = buttons[j].Current.Name ?? ""; }
                        catch { continue; }
                        if (name == "显示隐藏的图标" ||
                            name.IndexOf("隐藏的图标", StringComparison.Ordinal) >= 0 ||
                            name.IndexOf("Show hidden icons", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            name.IndexOf("hidden icons", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            taskbar = top;
                            return buttons[j];
                        }
                    }
                }
            }
            catch (Exception ex) { Logger.Write("查找任务栏隐藏图标按钮失败：" + ex.Message); }
            return null;
        }

        private static AutomationElement FindOverflowWindow()
        {
            try
            {
                AutomationElementCollection tops = AutomationElement.RootElement.FindAll(TreeScope.Children, Condition.TrueCondition);
                for (int i = 0; i < tops.Count; i++)
                {
                    string cls;
                    try { cls = tops[i].Current.ClassName ?? ""; }
                    catch { continue; }
                    if (cls.IndexOf("Overflow", StringComparison.OrdinalIgnoreCase) >= 0) return tops[i];
                }
            }
            catch { }
            return null;
        }

        private static AutomationElement FindDshTrayIcon(AutomationElement container)
        {
            if (container == null) return null;
            try
            {
                AutomationElementCollection buttons = container.FindAll(TreeScope.Descendants,
                    new AndCondition(
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                        new PropertyCondition(AutomationElement.AutomationIdProperty, "NotifyItemIcon")));
                for (int i = 0; i < buttons.Count; i++)
                {
                    string name;
                    try { name = buttons[i].Current.Name ?? ""; }
                    catch { continue; }
                    // DSH's Windows tray tooltip is " DeepSeek Harness" (brand name in every locale).
                    if (name.IndexOf("DeepSeek Harness", StringComparison.OrdinalIgnoreCase) >= 0) return buttons[i];
                }
            }
            catch { }
            return null;
        }

        /// <summary>
        /// DSH hides its Electron window to the notification area on close. Native ShowWindow only
        /// reveals the last painted surface; Chromium still considers the page hidden, so its voice
        /// capture never starts. Invoke DSH's own tray button instead: Electron then calls
        /// show()+focus(), repaints the window and makes the composer usable again.
        /// </summary>
        private static bool WakeFromTrayUsingUia(IntPtr hwnd)
        {
            try
            {
                AutomationElement taskbar;
                AutomationElement toggle = FindHiddenIconsToggle(out taskbar);

                // If the user configured tray icons to stay visible, the DSH icon is directly in
                // the taskbar and needs no overflow flyout.
                AutomationElement direct = FindDshTrayIcon(taskbar);
                if (direct != null && InvokeTrayElement(direct, "点击 DSH 托盘图标"))
                {
                    Logger.Write("已通过常驻任务栏的 DSH 托盘图标唤出窗口");
                    return WaitForWindowAfterTrayInvoke(hwnd);
                }

                AutomationElement overflow = FindOverflowWindow();
                if (overflow == null)
                {
                    if (toggle == null) { Logger.Write("找不到任务栏的“显示隐藏的图标”按钮"); return false; }
                    if (!InvokeTrayElement(toggle, "打开隐藏图标面板")) return false;
                    for (int i = 0; i < 16 && overflow == null; i++)
                    {
                        Thread.Sleep(70);
                        overflow = FindOverflowWindow();
                    }
                }
                if (overflow == null) { Logger.Write("隐藏图标面板没有打开"); return false; }

                AutomationElement dshIcon = null;
                for (int i = 0; i < 12 && dshIcon == null; i++)
                {
                    dshIcon = FindDshTrayIcon(overflow);
                    if (dshIcon == null) Thread.Sleep(70);
                }
                if (dshIcon == null)
                {
                    Logger.Write("隐藏图标面板里没有找到 DeepSeek Harness 托盘图标");
                    CloseOverflowIfOpen();
                    return false;
                }

                bool invoked = InvokeTrayElement(dshIcon, "点击 DSH 托盘图标");
                if (!invoked)
                {
                    CloseOverflowIfOpen();
                    return false;
                }
                Logger.Write("已调用 DSH 托盘图标，等待其自身的显示与聚焦处理");
                bool ready = WaitForWindowAfterTrayInvoke(hwnd);
                CloseOverflowIfOpen();
                return ready;
            }
            catch (Exception ex)
            {
                Logger.Write("通过托盘图标唤出 DSH 失败：" + ex.Message);
                CloseOverflowIfOpen();
                return false;
            }
        }

        private static bool WaitForWindowAfterTrayInvoke(IntPtr hwnd)
        {
            for (int i = 0; i < 45; i++)
            {
                if (Native.IsWindowVisible(hwnd) && !Native.IsIconic(hwnd) && IsForegroundFor(hwnd)) return true;
                Thread.Sleep(70);
            }
            return Native.IsWindowVisible(hwnd) && !Native.IsIconic(hwnd);
        }

        private static void CloseOverflowIfOpen()
        {
            try
            {
                // Programmatic UIA invocation leaves the flyout open, so close it again. Check
                // first: toggling blindly when it already auto-closed would reopen it.
                if (FindOverflowWindow() == null) return;
                AutomationElement taskbar;
                AutomationElement toggle = FindHiddenIconsToggle(out taskbar);
                if (toggle != null) InvokeTrayElement(toggle, "收起隐藏图标面板");
            }
            catch { }
        }

        public static bool BringToFront(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return false;
            // After closing to the tray, Windows can briefly keep reporting the now-hidden
            // window (or its render child) as foreground. Only accept foreground ownership when
            // the window is actually visible and restored.
            if (IsForegroundFor(hwnd) && Native.IsWindowVisible(hwnd) && !Native.IsIconic(hwnd)) return true;
            try
            {
                if (!Native.IsWindowVisible(hwnd))
                {
                    bool wokeByDsh = WakeFromTrayUsingUia(hwnd);
                    if (wokeByDsh && IsForegroundFor(hwnd)) return true;
                    if (!wokeByDsh)
                    {
                        // Fallback for unusual shells: make the native window visible in the
                        // placement it already had. Do not use SW_SHOWNORMAL here: calling it
                        // on a hidden maximized window un-maximizes it. Closing the tray flyout
                        // can briefly move foreground to the taskbar, so also never run this
                        // fallback after DSH has already restored its own window.
                        Native.ShowWindowAsync(hwnd, Native.IsZoomed(hwnd)
                            ? Native.SW_SHOWMAXIMIZED : Native.SW_SHOWNORMAL);
                        for (int i = 0; i < 40; i++)
                        {
                            Thread.Sleep(50);
                            if (Native.IsWindowVisible(hwnd) && !Native.IsIconic(hwnd)) break;
                        }
                    }
                }
                else if (Native.IsIconic(hwnd))
                {
                    Native.ShowWindowAsync(hwnd, Native.SW_RESTORE);
                    for (int i = 0; i < 40; i++)
                    {
                        Thread.Sleep(50);
                        if (!Native.IsIconic(hwnd)) break;
                    }
                }

                uint ignoredPid;
                IntPtr fg = Native.GetForegroundWindow();
                uint fgThread = fg == IntPtr.Zero ? 0 : Native.GetWindowThreadProcessId(fg, out ignoredPid);
                uint targetThread = Native.GetWindowThreadProcessId(hwnd, out ignoredPid);
                uint thisThread = Native.GetCurrentThreadId();
                bool attachFg = false;
                bool attachTarget = false;
                try
                {
                    if (fgThread != 0 && fgThread != thisThread) attachFg = Native.AttachThreadInput(thisThread, fgThread, true);
                    if (targetThread != 0 && targetThread != thisThread) attachTarget = Native.AttachThreadInput(thisThread, targetThread, true);
                    Native.BringWindowToTop(hwnd);
                    Native.SetForegroundWindow(hwnd);
                }
                finally
                {
                    if (attachTarget) Native.AttachThreadInput(thisThread, targetThread, false);
                    if (attachFg) Native.AttachThreadInput(thisThread, fgThread, false);
                }
                for (int i = 0; i < 12; i++)
                {
                    if (IsForegroundFor(hwnd)) return true;
                    Thread.Sleep(35);
                }
            }
            catch (Exception ex) { Logger.Write("激活 DSH 窗口失败：" + ex.Message); }
            return IsForegroundFor(hwnd);
        }
    }
}
