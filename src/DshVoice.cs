using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;

namespace DshDictation
{
    internal enum DshPhase
    {
        Closed,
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
                    case DshPhase.Feedback: return "等待处理识别结果";
                    case DshPhase.Pending: return "文字已识别，待插入";
                    case DshPhase.Transcribing: return "正在识别";
                    case DshPhase.Unavailable: return "语音输入不可用";
                    case DshPhase.Closed: return "DSH 未运行";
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
            Process[] processes;
            try { processes = Process.GetProcessesByName("DeepSeek Harness"); }
            catch { return IntPtr.Zero; }
            foreach (Process p in processes)
            {
                try
                {
                    if (p.MainWindowHandle != IntPtr.Zero)
                    {
                        string t = p.MainWindowTitle;
                        if (!string.IsNullOrEmpty(t) && t.EndsWith("DeepSeek Harness", StringComparison.OrdinalIgnoreCase))
                        {
                            title = t;
                            processId = p.Id;
                            return p.MainWindowHandle;
                        }
                    }
                }
                catch { }
                finally { p.Dispose(); }
            }
            return IntPtr.Zero;
        }

        public static DshSnapshot Read(IntPtr hwnd)
        {
            DshSnapshot s = new DshSnapshot();
            s.Window = hwnd;
            if (hwnd == IntPtr.Zero) { s.Phase = DshPhase.Closed; return s; }
            try
            {
                s.IsForeground = Native.GetForegroundWindow() == hwnd;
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

        public static bool BringToFront(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return false;
            if (Native.GetForegroundWindow() == hwnd) return true;
            try
            {
                if (Native.IsIconic(hwnd)) Native.ShowWindow(hwnd, Native.SW_RESTORE);
                else Native.ShowWindow(hwnd, Native.SW_SHOW);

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
                    if (Native.GetForegroundWindow() == hwnd) return true;
                    Thread.Sleep(35);
                }
            }
            catch (Exception ex) { Logger.Write("激活 DSH 窗口失败：" + ex.Message); }
            return Native.GetForegroundWindow() == hwnd;
        }
    }
}
