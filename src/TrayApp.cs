using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;

namespace DshDictation
{
    internal sealed class TrayApp : ApplicationContext
    {
        public const string WindowTitle = "DshDictationAssistant.HotkeySink.v1";
        public const int HotkeyId = 1;
        private const string AppDisplayName = "DSH 听写助手";
        private const string StartupLinkName = "DSH听写助手.lnk";

        private readonly string _baseDir;
        private readonly string _settingsPath;
        private AppSettings _settings;
        private bool _hotkeyRegistered;
        private string _registrationError = "";
        private HotkeyWindow _sink;
        private NotifyIcon _tray;
        private ContextMenuStrip _menu;
        private ToolStripMenuItem _statusItem;
        private ToolStripMenuItem _toggleItem;
        private ToolStripMenuItem _enableItem;
        private ToolStripMenuItem _hotkeyItem;
        private ToolStripMenuItem _startupItem;
        private Icon _iconIdle;
        private Icon _iconRecording;
        private Icon _iconPaused;
        private Icon _iconAttention;
        private System.Windows.Forms.Timer _refreshTimer;
        private volatile bool _working;
        private volatile bool _exiting;
        private bool _refreshing;
        private int _stateEpoch;
        private DshPhase _lastPhase = DshPhase.Unknown;
        private string _currentLabel = "检测中…";
        private string _currentTip = "正在检测 DSH 的语音输入状态。";
        private bool _cleanedUp;

        public TrayApp(string baseDir)
        {
            _baseDir = baseDir;
            _settingsPath = Path.Combine(baseDir, "settings.ini");
            _settings = AppSettings.Load(_settingsPath);
            ApplyStartupSettingOnLaunch();
            try { _settings.Save(_settingsPath); }
            catch (Exception ex) { Logger.Write("保存 settings.ini 失败：" + ex.Message); }

            _iconIdle = AppIcons.CreateIdle(32);
            _iconRecording = AppIcons.CreateRecording(32);
            _iconPaused = AppIcons.CreatePaused(32);
            _iconAttention = AppIcons.CreateAttention(32);

            _sink = new HotkeyWindow(this);
            _sink.EnsureHandle();
            Logger.Write("启动 DSH 听写助手；快捷键=" + _settings.Hotkey.Display + "；已启用=" + _settings.Enabled + "；开机自启动=" + (_settings.AutoStart ? "开启" : "关闭"));
            if (_settings.Enabled) RegisterCurrentHotkey();

            BuildMenu();
            _tray = new NotifyIcon();
            _tray.Icon = _iconIdle;
            _tray.Text = AppDisplayName;
            _tray.ContextMenuStrip = _menu;
            _tray.Visible = true;
            _tray.MouseClick += OnTrayMouseClick;

            UpdateTrayState(DshPhase.Unknown);
            _refreshTimer = new System.Windows.Forms.Timer();
            _refreshTimer.Interval = 750;
            _refreshTimer.Tick += delegate { StartRefresh(); };
            _refreshTimer.Start();

            if (!_settings.Enabled)
            {
                LogNotice("听写助手已暂停", "全局快捷键当前已暂停。右键托盘图标可重新启用或修改快捷键。", ToolTipIcon.Info);
            }
            else if (!_hotkeyRegistered)
            {
                LogNotice("快捷键注册失败", "无法注册 " + _settings.Hotkey.Display + "：" + _registrationError + "。请右键托盘图标选择“设置快捷键”换一个组合。", ToolTipIcon.Warning);
            }
            else
            {
                LogNotice(AppDisplayName + "已就绪", _settings.Hotkey.Display + "：按一次开始听写，再按一次停止并识别。识别后在 DSH 按 Enter 发送。", ToolTipIcon.Info);
            }
        }

        private void RegisterCurrentHotkey()
        {
            _hotkeyRegistered = false;
            string error;
            bool ok = Native.RegisterHotKey(_sink.Handle, HotkeyId, (uint)_settings.Hotkey.Modifiers | Native.MOD_NOREPEAT, (uint)_settings.Hotkey.Key);
            if (ok)
            {
                _hotkeyRegistered = true;
                _registrationError = "";
                Logger.Write("全局快捷键已注册：" + _settings.Hotkey.Display);
            }
            else
            {
                int code = Marshal.GetLastWin32Error();
                error = new Win32Exception(code).Message + "（错误码 " + code + "）";
                _registrationError = error;
                Logger.Write("全局快捷键注册失败：" + _settings.Hotkey.Display + "：" + error);
            }
        }

        private void UnregisterCurrentHotkey()
        {
            if (!_hotkeyRegistered) return;
            Native.UnregisterHotKey(_sink.Handle, HotkeyId);
            _hotkeyRegistered = false;
            Logger.Write("已注销全局快捷键：" + _settings.Hotkey.Display);
        }

        private void BuildMenu()
        {
            _menu = new ContextMenuStrip();
            _menu.Renderer = new AssistantMenuRenderer();
            _menu.BackColor = AssistantTheme.Background;
            _menu.ForeColor = AssistantTheme.Text;
            _menu.Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point);
            _menu.ShowImageMargin = false;
            _menu.ShowCheckMargin = true;
            _menu.Padding = new Padding(0, 4, 0, 4);
            _statusItem = new ToolStripMenuItem("状态");
            _statusItem.Font = new Font(_menu.Font, FontStyle.Bold);
            _statusItem.ForeColor = AssistantTheme.Accent;
            _statusItem.Click += delegate { };
            _menu.Items.Add(_statusItem);
            _menu.Items.Add(new ToolStripSeparator());

            _toggleItem = new ToolStripMenuItem("开始听写");
            _toggleItem.Click += delegate { BeginOperation(true); };
            _menu.Items.Add(_toggleItem);

            _enableItem = new ToolStripMenuItem("启用全局快捷键");
            _enableItem.Click += delegate { ToggleEnabled(); };
            _menu.Items.Add(_enableItem);

            _hotkeyItem = new ToolStripMenuItem("设置快捷键…");
            _hotkeyItem.Click += delegate { OpenHotkeyDialog(); };
            _menu.Items.Add(_hotkeyItem);

            _startupItem = new ToolStripMenuItem("开机自动启动");
            _startupItem.Click += delegate { ToggleStartup(); };
            _menu.Items.Add(_startupItem);
            _menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem openItem = new ToolStripMenuItem("切换到 DeepSeek Harness");
            openItem.Click += delegate { OpenDshFromTray(); };
            _menu.Items.Add(openItem);

            ToolStripMenuItem readmeItem = new ToolStripMenuItem("查看使用说明");
            readmeItem.Click += delegate { OpenReadme(); };
            _menu.Items.Add(readmeItem);

            ToolStripMenuItem logItem = new ToolStripMenuItem("查看运行日志");
            logItem.Click += delegate { OpenLog(); };
            _menu.Items.Add(logItem);
            _menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem exitItem = new ToolStripMenuItem("退出听写助手");
            exitItem.Click += delegate { ExitApplication(); };
            _menu.Items.Add(exitItem);
            _menu.Opening += delegate { UpdateMenuState(); };
        }

        private void OnTrayMouseClick(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && !_exiting)
            {
                try { _menu.Show(Cursor.Position); } catch { }
            }
        }

        // State changes are shown only by the tray icon and its menu.
        // Never show balloon tips/toasts: dictation must stay silent and unobtrusive.
        private void LogNotice(string title, string text, ToolTipIcon icon)
        {
            try { Logger.Write("状态：" + title + " — " + text); }
            catch { }
        }

        private static string Fit(string text, int max)
        {
            if (text == null) return "";
            return text.Length <= max ? text : text.Substring(0, max - 1) + "…";
        }

        private void UpdateTrayState(DshPhase phase)
        {
            if (_exiting) return;
            _lastPhase = phase;
            Icon icon;
            string label;
            string tip;
            if (!_settings.Enabled)
            {
                icon = _iconPaused;
                label = "已暂停";
                tip = "全局快捷键已暂停。右键托盘图标可重新启用。";
            }
            else if (!_hotkeyRegistered)
            {
                icon = _iconAttention;
                label = "快捷键被占用";
                tip = "无法注册 " + _settings.Hotkey.Display + "：" + _registrationError + "。请右键设置快捷键。";
            }
            else
            {
                switch (phase)
                {
                    case DshPhase.Idle:
                        icon = _iconIdle; label = "待命";
                        tip = "已就绪。按 " + _settings.Hotkey.Display + " 开始听写。";
                        break;
                    case DshPhase.Background:
                        icon = _iconIdle; label = "后台待命";
                        tip = "DSH 已收纳到后台或最小化。按 " + _settings.Hotkey.Display + " 会自动唤出 DSH 并开始听写。";
                        break;
                    case DshPhase.Recording:
                        icon = _iconRecording; label = "正在录音";
                        tip = "正在听写。再按 " + _settings.Hotkey.Display + " 停止并识别。";
                        break;
                    case DshPhase.Transcribing:
                        icon = _iconAttention; label = "识别中…";
                        tip = "DSH 正在识别刚才的录音，请稍候。";
                        break;
                    case DshPhase.Feedback:
                        icon = _iconAttention; label = "上一轮未识别到文字";
                        tip = "DSH 没有插入文字。按 " + _settings.Hotkey.Display + " 可重新录音，或查看 DSH 内的提示。";
                        break;
                    case DshPhase.Pending:
                        icon = _iconAttention; label = "文字待插入";
                        tip = "识别出了文字，但草稿有改动。按 " + _settings.Hotkey.Display + " 插入文字，或点击 DSH 的“插入文字”。";
                        break;
                    case DshPhase.Unavailable:
                        icon = _iconAttention; label = "语音输入不可用";
                        tip = "DSH 的语音输入尚未就绪。请打开 DSH 语音输入引导或检查语音插件设置。";
                        break;
                    case DshPhase.Closed:
                        icon = _iconPaused; label = "未找到 DSH";
                        tip = "未找到 DeepSeek Harness 窗口。请先打开 DSH，再按快捷键。";
                        break;
                    default:
                        icon = _iconIdle; label = "检测中…";
                        tip = "正在检测 DSH 的语音输入状态。";
                        break;
                }
            }
            _currentLabel = label;
            _currentTip = tip;
            try { _tray.Icon = icon; } catch { }
            try { _tray.Text = Fit(AppDisplayName + " · " + label + " · " + _settings.Hotkey.Display, 63); } catch { }
            UpdateMenuState();
        }

        private void UpdateMenuState()
        {
            if (_menu == null || _toggleItem == null) return;
            _statusItem.Text = "● " + _currentLabel + "  |  " + _settings.Hotkey.Display;
            _statusItem.ToolTipText = _currentTip;
            _enableItem.Checked = _settings.Enabled;
            _enableItem.Enabled = !_working;
            _hotkeyItem.Enabled = !_working;
            _startupItem.Enabled = !_working;
            try { _startupItem.Checked = File.Exists(StartupLinkPath); } catch { _startupItem.Checked = false; }
            _toggleItem.Enabled = !_working;
            if (_working)
            {
                _toggleItem.Text = "处理中，请稍候…";
                return;
            }
            switch (_lastPhase)
            {
                case DshPhase.Background: _toggleItem.Text = "● 唤出 DSH 并开始听写"; break;
                case DshPhase.Recording: _toggleItem.Text = "■ 停止并识别"; break;
                case DshPhase.Feedback: _toggleItem.Text = "● 重新录音"; break;
                case DshPhase.Pending: _toggleItem.Text = "插入识别文字"; break;
                case DshPhase.Transcribing: _toggleItem.Text = "识别中…"; break;
                default: _toggleItem.Text = "● 开始听写"; break;
            }
        }

        private void OnHotkeyMessage()
        {
            BeginOperation(true);
        }

        private void BeginOperation(bool fromHotkeyOrTrayToggle)
        {
            if (_exiting) return;
            if (!fromHotkeyOrTrayToggle)
            {
                MessageBox.Show("请使用托盘菜单中的“开始听写”或快捷键。", AppDisplayName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (_working)
            {
                LogNotice("正在处理，请稍候", "上一个听写操作还在进行中。等它完成后再按一次。", ToolTipIcon.Info);
                return;
            }
            if (!_hotkeyRegistered)
            {
                LogNotice("快捷键当前未启用", _settings.Enabled ? "快捷键注册失败，请右键托盘图标重新设置。" : "请右键托盘图标，勾选“启用全局快捷键”。", ToolTipIcon.Info);
                return;
            }
            _working = true;
            _stateEpoch++;
            UpdateMenuState();
            Logger.Write("收到快捷键：" + _settings.Hotkey.Display);
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { RunToggle(); }
                catch (Exception ex)
                {
                    Logger.Write("听写操作异常：" + ex);
                    PostUi(delegate { LogNotice("听写助手遇到了错误", "详细原因已写入运行日志。可以在托盘菜单里点“查看运行日志”。", ToolTipIcon.Error); });
                }
                finally
                {
                    PostUi(delegate
                    {
                        _working = false;
                        UpdateMenuState();
                    });
                }
            });
        }

        private void PostUi(Action action)
        {
            try
            {
                if (_exiting || _sink == null || !_sink.IsHandleCreated) return;
                _sink.BeginInvoke(action);
            }
            catch { }
        }

        private void PostPhase(DshPhase phase)
        {
            PostUi(delegate { UpdateTrayState(phase); });
        }

        private void StartRefresh()
        {
            if (_exiting || _working || _refreshing) return;
            _refreshing = true;
            int epoch = _stateEpoch;
            ThreadPool.QueueUserWorkItem(delegate
            {
                DshPhase phase = DshPhase.Unknown;
                try
                {
                    string title;
                    int pid;
                    IntPtr hwnd = DshVoice.FindDshWindow(out title, out pid);
                    if (hwnd == IntPtr.Zero) phase = DshPhase.Closed;
                    else if (DshVoice.IsHiddenOrMinimized(hwnd)) phase = DshPhase.Background;
                    else phase = DshVoice.Read(hwnd).Phase;
                }
                catch { phase = DshPhase.Unknown; }
                PostUi(delegate
                {
                    _refreshing = false;
                    if (_exiting || _working || epoch != _stateEpoch) return;
                    UpdateTrayState(phase);
                });
            });
        }

        private void RunToggle()
        {
            string title;
            int pid;
            IntPtr hwnd = DshVoice.FindDshWindow(out title, out pid);
            if (hwnd == IntPtr.Zero)
            {
                Logger.Write("未找到 DeepSeek Harness 主窗口");
                PostUi(delegate
                {
                    UpdateTrayState(DshPhase.Closed);
                    LogNotice("未找到 DeepSeek Harness", "请先打开 DSH，并保持它的主窗口存在，再按 " + _settings.Hotkey.Display + "。", ToolTipIcon.Warning);
                });
                return;
            }

            bool wasHidden = !Native.IsWindowVisible(hwnd);
            bool wasMinimized = Native.IsIconic(hwnd);
            DshSnapshot snap = null;
            if (wasHidden || wasMinimized || !DshVoice.IsForegroundFor(hwnd))
            {
                if (wasHidden) Logger.Write("检测到 DSH 已收纳在后台（PID=" + pid + "），正在唤出");
                else if (wasMinimized) Logger.Write("检测到 DSH 已最小化（PID=" + pid + "），正在唤出");
                else Logger.Write("DSH 不在前台，正在切到前台");
                bool front = DshVoice.BringToFront(hwnd);
                Logger.Write("将 DSH 切到前台：" + front);
                if (front)
                {
                    // A hidden Electron window can take a moment to repaint and expose its UIA tree.
                    snap = WaitForDshReady(hwnd, wasHidden || wasMinimized ? 4000 : 2200);
                }
            }
            if (snap == null) snap = DshVoice.Read(hwnd);
            if (snap.Phase == DshPhase.Unknown || snap.Phase == DshPhase.Closed)
            {
                Thread.Sleep(180);
                snap = DshVoice.Read(hwnd);
            }

            if (!snap.IsForeground)
            {
                if (snap.Phase != DshPhase.Closed)
                {
                    bool front = DshVoice.BringToFront(hwnd);
                    Logger.Write("再次将 DSH 切到前台：" + front);
                    if (front) snap = WaitForDshReady(hwnd, 2200);
                }
            }
            if (!snap.IsForeground)
            {
                PostUi(delegate
                {
                    UpdateTrayState(snap.Phase);
                    LogNotice("请先切回 DSH", "请点击 DeepSeek Harness 窗口，让它显示在前台并保持输入框可见，再按 " + _settings.Hotkey.Display + "。", ToolTipIcon.Warning);
                });
                return;
            }

            Logger.Write("操作前状态=" + snap.Phase + "；窗口=" + title + "；PID=" + pid);
            PostPhase(snap.Phase);
            switch (snap.Phase)
            {
                case DshPhase.Idle:
                    StartDictation(hwnd, snap, false);
                    break;
                case DshPhase.Feedback:
                    StartDictation(hwnd, snap, true);
                    break;
                case DshPhase.Recording:
                    StopAndWait(hwnd, snap);
                    break;
                case DshPhase.Pending:
                    InsertPending(hwnd, snap);
                    break;
                case DshPhase.Transcribing:
                    PostUi(delegate { LogNotice("正在识别，请稍候", "DSH 还在处理录音。等输入框里出现文字或状态恢复后，再按快捷键。", ToolTipIcon.Info); });
                    break;
                case DshPhase.Unavailable:
                    PostUi(delegate { LogNotice("DSH 语音输入尚未就绪", "请打开 DSH 的语音输入引导，或到插件设置中检查麦克风与识别服务。", ToolTipIcon.Warning); });
                    break;
                case DshPhase.Closed:
                    PostUi(delegate { LogNotice("未找到 DeepSeek Harness", "DSH 窗口已关闭。请重新打开 DSH，再按快捷键。", ToolTipIcon.Warning); });
                    break;
                default:
                    PostUi(delegate { LogNotice("没有找到 DSH 的语音按钮", "请确认当前窗口是 DeepSeek Harness 的主对话界面，并且语音输入功能已开启。", ToolTipIcon.Warning); });
                    break;
            }
        }

        private DshSnapshot WaitForDshReady(IntPtr hwnd, int timeoutMs)
        {
            DshSnapshot last = null;
            DateTime begin = DateTime.UtcNow;
            while (!_exiting && (DateTime.UtcNow - begin).TotalMilliseconds < timeoutMs)
            {
                last = DshVoice.Read(hwnd);
                if (last.IsForeground && last.Phase != DshPhase.Closed && last.Phase != DshPhase.Unknown) return last;
                Thread.Sleep(120);
            }
            return last ?? DshVoice.Read(hwnd);
        }

        private void StartDictation(IntPtr hwnd, DshSnapshot snap, bool retry)
        {
            AutomationElement button = retry ? snap.RetryButton : snap.StartButton;
            string actionName = retry ? "重新录音" : "开始录音";
            string err;
            if (!DshVoice.Invoke(button, out err))
            {
                Logger.Write(actionName + "失败：" + err);
                PostUi(delegate { LogNotice("无法" + actionName, "DSH 的语音按钮没有响应：" + err + "。请查看 DSH 是否弹出了提示。", ToolTipIcon.Warning); });
                return;
            }
            Logger.Write("已调用 DSH 的“" + actionName + "”");
            DshPhase original = snap.Phase;
            DateTime begin = DateTime.UtcNow;
            DshPhase last = original;
            while (!_exiting && (DateTime.UtcNow - begin).TotalMilliseconds < 12000)
            {
                Thread.Sleep(90);
                DshSnapshot now = DshVoice.Read(hwnd);
                if (now.Phase != last)
                {
                    Logger.Write("录音启动状态变化：" + last + " → " + now.Phase);
                    last = now.Phase;
                    PostPhase(now.Phase);
                }
                if (now.Phase == DshPhase.Recording)
                {
                    Thread.Sleep(70);
                    string focusErr;
                    bool focused = DshVoice.TryFocusComposer(hwnd, out focusErr);
                    Logger.Write("开始录音后聚焦输入框：" + (focused ? "成功" : "失败：" + focusErr));
                    PostUi(delegate
                    {
                        if (focused) LogNotice("正在听写", "再按一次 " + _settings.Hotkey.Display + " 停止并识别；识别完成后按 Enter 发送。", ToolTipIcon.Info);
                        else LogNotice("正在听写，但输入框没有取得焦点", "录音已开始。请点击 DSH 输入框，否则停止后按 Enter 不会发送。", ToolTipIcon.Warning);
                    });
                    return;
                }
                double elapsed = (DateTime.UtcNow - begin).TotalMilliseconds;
                if ((now.Phase == original || now.Phase == DshPhase.Idle || now.Phase == DshPhase.Feedback) && elapsed > 750)
                {
                    Logger.Write("录音未能开始：停留在 " + now.Phase);
                    PostUi(delegate { LogNotice("未能开始录音", "DSH 没有进入录音状态。请查看 DSH 语音栏里的提示（可能是麦克风权限、识别服务或余额问题）。", ToolTipIcon.Warning); });
                    return;
                }
                if (now.Phase == DshPhase.Closed)
                {
                    PostUi(delegate { UpdateTrayState(DshPhase.Closed); LogNotice("DSH 窗口已关闭", "听写没有开始。", ToolTipIcon.Warning); });
                    return;
                }
                if (now.Phase == DshPhase.Unavailable)
                {
                    PostUi(delegate { LogNotice("DSH 语音输入尚未就绪", "请打开 DSH 的语音输入引导，或到插件设置中检查麦克风与识别服务。", ToolTipIcon.Warning); });
                    return;
                }
            }
            if (!_exiting)
            {
                Logger.Write("等待录音启动超时，最后状态=" + last);
                PostUi(delegate { LogNotice("等待录音启动超时", "请查看 DSH 的语音栏提示。第一次使用可能需要允许麦克风权限。", ToolTipIcon.Warning); });
            }
        }

        private void StopAndWait(IntPtr hwnd, DshSnapshot snap)
        {
            string err;
            if (!DshVoice.Invoke(snap.StopButton, out err))
            {
                Logger.Write("停止并识别失败：" + err);
                PostUi(delegate { LogNotice("无法停止录音", "DSH 的停止按钮没有响应：" + err + "。", ToolTipIcon.Warning); });
                return;
            }
            Logger.Write("已调用 DSH 的“停止并识别”");
            DateTime begin = DateTime.UtcNow;
            Thread.Sleep(90);
            string focusErr;
            bool focusedDuring = DshVoice.TryFocusComposer(hwnd, out focusErr);
            Logger.Write("停止后立即聚焦输入框：" + (focusedDuring ? "成功" : "失败：" + focusErr));
            DshPhase last = DshPhase.Recording;
            bool leftRecording = false;
            bool announcedTranscribing = false;

            while (!_exiting && (DateTime.UtcNow - begin).TotalMilliseconds < 180000)
            {
                Thread.Sleep(150);
                DshSnapshot now = DshVoice.Read(hwnd);
                if (now.Phase != last)
                {
                    Logger.Write("停止后状态变化：" + last + " → " + now.Phase);
                    last = now.Phase;
                    PostPhase(now.Phase);
                }
                if (now.Phase != DshPhase.Recording) leftRecording = true;
                if (now.Phase == DshPhase.Recording || now.Phase == DshPhase.Unknown) continue;

                if (now.Phase == DshPhase.Transcribing)
                {
                    if (!announcedTranscribing)
                    {
                        announcedTranscribing = true;
                        Logger.Write("录音已停止，正在识别…");
                    }
                    continue;
                }
                if (now.Phase == DshPhase.Closed)
                {
                    PostUi(delegate { UpdateTrayState(DshPhase.Closed); LogNotice("DSH 窗口已关闭", "听写已中断，没有得到识别结果。", ToolTipIcon.Warning); });
                    return;
                }
                if (now.Phase == DshPhase.Unavailable)
                {
                    PostUi(delegate { LogNotice("DSH 语音输入已不可用", "请查看 DSH 的语音输入提示。", ToolTipIcon.Warning); });
                    return;
                }
                if (now.Phase == DshPhase.Idle)
                {
                    if (!leftRecording) continue;
                    Thread.Sleep(90);
                    string focusAfter;
                    bool focusedAfter = DshVoice.TryFocusComposer(hwnd, out focusAfter);
                    Logger.Write("识别完成，文字已插入输入框；最终聚焦：" + (focusedAfter ? "成功" : "失败：" + focusAfter));
                    PostUi(delegate
                    {
                        UpdateTrayState(DshPhase.Idle);
                        if (focusedAfter) LogNotice("识别完成，文字已插入", "检查一下文字，按 Enter 发送。再按 " + _settings.Hotkey.Display + " 可以继续听写。", ToolTipIcon.Info);
                        else LogNotice("识别完成，请点击 DSH 输入框", "文字已插入，但输入框没有取得键盘焦点。点击输入框后才能按 Enter 发送。", ToolTipIcon.Warning);
                    });
                    return;
                }
                if (now.Phase == DshPhase.Feedback)
                {
                    string focusAfter;
                    DshVoice.TryFocusComposer(hwnd, out focusAfter);
                    Logger.Write("识别结束但没有插入文字（feedback）；聚焦=" + focusAfter);
                    PostUi(delegate
                    {
                        UpdateTrayState(DshPhase.Feedback);
                        LogNotice("没有听清或识别失败", "DSH 没有插入文字。请查看 DSH 语音栏中的提示；按 " + _settings.Hotkey.Display + " 可以重新录音。", ToolTipIcon.Warning);
                    });
                    return;
                }
                if (now.Phase == DshPhase.Pending)
                {
                    string focusAfter;
                    DshVoice.TryFocusComposer(hwnd, out focusAfter);
                    Logger.Write("识别完成，但草稿已改动，文字处于待插入状态");
                    PostUi(delegate
                    {
                        UpdateTrayState(DshPhase.Pending);
                        LogNotice("已识别文字，待确认插入", "听写期间输入框内容有改动，DSH 没有自动插入。再按一次 " + _settings.Hotkey.Display + " 插入文字，或点击 DSH 的“插入文字”。", ToolTipIcon.Warning);
                    });
                    return;
                }
            }
            if (!_exiting)
            {
                Logger.Write("等待识别结果超时，最后状态=" + last);
                PostUi(delegate { LogNotice("等待识别结果超时", "请查看 DSH 的语音栏。如果还在识别，请等它完成；也可以点击取消后重试。", ToolTipIcon.Warning); });
            }
        }

        private void InsertPending(IntPtr hwnd, DshSnapshot snap)
        {
            string err;
            if (!DshVoice.Invoke(snap.InsertButton, out err))
            {
                Logger.Write("插入识别文字失败：" + err);
                PostUi(delegate { LogNotice("无法插入识别文字", err, ToolTipIcon.Warning); });
                return;
            }
            DateTime begin = DateTime.UtcNow;
            while (!_exiting && (DateTime.UtcNow - begin).TotalMilliseconds < 2500)
            {
                Thread.Sleep(100);
                DshSnapshot now = DshVoice.Read(hwnd);
                if (now.Phase == DshPhase.Idle)
                {
                    string focusErr;
                    bool focused = DshVoice.TryFocusComposer(hwnd, out focusErr);
                    Logger.Write("待插入文字已插入输入框；聚焦：" + (focused ? "成功" : "失败：" + focusErr));
                    PostUi(delegate
                    {
                        UpdateTrayState(DshPhase.Idle);
                        if (focused) LogNotice("识别文字已插入", "检查一下文字，按 Enter 发送。", ToolTipIcon.Info);
                        else LogNotice("识别文字已插入，请点击 DSH 输入框", "点击输入框后才能按 Enter 发送。", ToolTipIcon.Warning);
                    });
                    return;
                }
                if (now.Phase == DshPhase.Pending) continue;
                PostPhase(now.Phase);
                PostUi(delegate { LogNotice("没有插入识别文字", "请查看 DSH 的语音栏提示。", ToolTipIcon.Warning); });
                return;
            }
            if (!_exiting) PostUi(delegate { LogNotice("插入文字超时", "请点击 DSH 的“插入文字”按钮，或查看 DSH 提示。", ToolTipIcon.Warning); });
        }

        private void ToggleEnabled()
        {
            if (_working) return;
            if (_settings.Enabled)
            {
                UnregisterCurrentHotkey();
                _settings.Enabled = false;
                SaveSettings();
                Logger.Write("已暂停全局快捷键");
                UpdateTrayState(_lastPhase);
                LogNotice("全局快捷键已暂停", "听写助手仍在运行。右键托盘图标勾选“启用全局快捷键”即可恢复。", ToolTipIcon.Info);
            }
            else
            {
                _settings.Enabled = true;
                RegisterCurrentHotkey();
                if (!_hotkeyRegistered)
                {
                    _settings.Enabled = false;
                    SaveSettings();
                    UpdateTrayState(_lastPhase);
                    MessageBox.Show("无法启用 " + _settings.Hotkey.Display + "：\n" + _registrationError + "\n\n这个组合可能已被其他程序占用。请先选择“设置快捷键…”换一个组合。", AppDisplayName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                SaveSettings();
                UpdateTrayState(_lastPhase);
                LogNotice("全局快捷键已启用", _settings.Hotkey.Display + "：按一次开始听写，再按一次停止并识别。", ToolTipIcon.Info);
            }
        }

        private void SaveSettings()
        {
            try { _settings.Save(_settingsPath); }
            catch (Exception ex)
            {
                Logger.Write("保存 settings.ini 失败：" + ex.Message);
                LogNotice("设置保存失败", "无法写入设置文件：" + ex.Message, ToolTipIcon.Warning);
            }
        }

        private void OpenHotkeyDialog()
        {
            if (_working) { LogNotice("正在处理，请稍候", "等当前听写操作完成后再修改快捷键。", ToolTipIcon.Info); return; }
            HotkeyBinding original = _settings.Hotkey;
            HotkeyBinding chosen;
            using (HotkeyDialog dialog = new HotkeyDialog(original))
            {
                if (dialog.ShowDialog() != DialogResult.OK) return;
                chosen = dialog.Result;
            }
            if (chosen.Display == original.Display) return;

            bool wasRegistered = _hotkeyRegistered;
            if (wasRegistered) UnregisterCurrentHotkey();
            HotkeyBinding previous = _settings.Hotkey;
            _settings.Hotkey = chosen;
            if (_settings.Enabled)
            {
                RegisterCurrentHotkey();
                if (!_hotkeyRegistered)
                {
                    string failure = _registrationError;
                    _settings.Hotkey = previous;
                    RegisterCurrentHotkey();
                    Logger.Write("新快捷键不可用，已恢复原设置：" + chosen.Display + "：" + failure);
                    MessageBox.Show("无法注册 " + chosen.Display + "：\n" + failure + "\n\n这个组合可能已被其他程序占用。已保留原来的 " + previous.Display + "。", AppDisplayName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    UpdateTrayState(_lastPhase);
                    return;
                }
                SaveSettings();
                UpdateTrayState(_lastPhase);
                LogNotice("快捷键已更新", "现在使用 " + chosen.Display + "：按一次开始听写，再按一次停止并识别。", ToolTipIcon.Info);
            }
            else
            {
                SaveSettings();
                _hotkeyRegistered = false;
                UpdateTrayState(_lastPhase);
                LogNotice("快捷键已保存", "新的快捷键是 " + chosen.Display + "。启用全局快捷键后生效。", ToolTipIcon.Info);
            }
        }

        private string StartupLinkPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), StartupLinkName); }
        }

        private void ToggleStartup()
        {
            if (_working) return;
            string link = StartupLinkPath;
            try
            {
                if (File.Exists(link))
                {
                    File.Delete(link);
                    _settings.AutoStart = false;
                    SaveSettings();
                    Logger.Write("已关闭开机自启动，已移除启动快捷方式：" + link);
                    LogNotice("已关闭开机自启动", "之后需要时可以从开始菜单或本文件夹打开听写助手。", ToolTipIcon.Info);
                }
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(link));
                    CreateStartupShortcut(link);
                    _settings.AutoStart = true;
                    SaveSettings();
                    Logger.Write("已开启开机自启动，已创建启动快捷方式：" + link + " → " + Application.ExecutablePath);
                    LogNotice("已开启开机自启动", "以后登录 Windows 时会自动在托盘运行听写助手。", ToolTipIcon.Info);
                }
            }
            catch (Exception ex)
            {
                Logger.Write("设置开机自启动失败：" + ex.Message);
                MessageBox.Show("设置开机自启动失败：\n" + ex.Message, AppDisplayName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            UpdateMenuState();
        }

        private void ApplyStartupSettingOnLaunch()
        {
            string link = StartupLinkPath;
            try
            {
                if (_settings.AutoStart)
                {
                    // Recreate the shortcut on every launch so it always points at the current exe.
                    Directory.CreateDirectory(Path.GetDirectoryName(link));
                    CreateStartupShortcut(link);
                    Logger.Write("开机自启动已开启，启动快捷方式：" + link + " → " + Application.ExecutablePath);
                }
                else if (File.Exists(link))
                {
                    File.Delete(link);
                    Logger.Write("开机自启动已关闭，已移除旧的启动快捷方式：" + link);
                }
            }
            catch (Exception ex)
            {
                Logger.Write("应用开机自启动设置失败：" + ex.Message);
            }
        }

        private void CreateStartupShortcut(string link)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) throw new InvalidOperationException("系统未提供 WScript.Shell。");
            object shell = null;
            object shortcut = null;
            try
            {
                shell = Activator.CreateInstance(shellType);
                shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { link });
                Type shortcutType = shortcut.GetType();
                shortcutType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { Application.ExecutablePath });
                shortcutType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { _baseDir });
                shortcutType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { "DSH 听写助手 - 快捷键触发 DSH 语音输入" });
                shortcutType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { Application.ExecutablePath + ",0" });
                shortcutType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
            }
            finally
            {
                if (shortcut != null) { try { Marshal.FinalReleaseComObject(shortcut); } catch { } }
                if (shell != null) { try { Marshal.FinalReleaseComObject(shell); } catch { } }
            }
        }

        private void OpenDshFromTray()
        {
            try
            {
                string title;
                int pid;
                IntPtr hwnd = DshVoice.FindDshWindow(out title, out pid);
                if (hwnd == IntPtr.Zero)
                {
                    MessageBox.Show("未找到 DeepSeek Harness 窗口。请先手动打开 DSH。", AppDisplayName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                if (!DshVoice.BringToFront(hwnd)) LogNotice("未能切换窗口", "请手动点击任务栏中的 DeepSeek Harness。", ToolTipIcon.Info);
            }
            catch (Exception ex) { Logger.Write("切换 DSH 窗口失败：" + ex.Message); }
        }

        private void OpenReadme()
        {
            try
            {
                string path = Path.Combine(_baseDir, "README.md");
                if (File.Exists(path)) Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                else MessageBox.Show("没有找到使用说明 README.md。", AppDisplayName, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) { Logger.Write("打开使用说明失败：" + ex.Message); }
        }

        private void OpenLog()
        {
            try
            {
                Logger.Init(_baseDir);
                string dir = Path.GetDirectoryName(Logger.FilePath);
                Directory.CreateDirectory(dir);
                if (File.Exists(Logger.FilePath)) Process.Start("explorer.exe", "/select,\"" + Logger.FilePath + "\"");
                else Process.Start("explorer.exe", "\"" + dir + "\"");
            }
            catch (Exception ex) { Logger.Write("打开日志失败：" + ex.Message); }
        }

        private void ExitApplication()
        {
            if (_exiting) return;
            Logger.Write("用户退出听写助手");
            _exiting = true;
            CleanUp();
            ExitThread();
        }

        private void CleanUp()
        {
            if (_cleanedUp) return;
            _cleanedUp = true;
            try { if (_refreshTimer != null) { _refreshTimer.Stop(); _refreshTimer.Dispose(); } } catch { }
            try { if (_hotkeyRegistered) Native.UnregisterHotKey(_sink.Handle, HotkeyId); } catch { }
            _hotkeyRegistered = false;
            try { if (_tray != null) { _tray.Visible = false; _tray.Dispose(); } } catch { }
            try { if (_menu != null) _menu.Dispose(); } catch { }
            try { if (_sink != null) _sink.Dispose(); } catch { }
            try { if (_iconIdle != null) _iconIdle.Dispose(); } catch { }
            try { if (_iconRecording != null) _iconRecording.Dispose(); } catch { }
            try { if (_iconPaused != null) _iconPaused.Dispose(); } catch { }
            try { if (_iconAttention != null) _iconAttention.Dispose(); } catch { }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) CleanUp();
            base.Dispose(disposing);
        }

        private sealed class HotkeyWindow : Form
        {
            private readonly TrayApp _owner;
            public HotkeyWindow(TrayApp owner)
            {
                _owner = owner;
                Text = WindowTitle;
                ShowInTaskbar = false;
                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                Location = new Point(-32000, -32000);
                Size = new Size(1, 1);
            }
            public void EnsureHandle()
            {
                IntPtr created = Handle;
            }
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == Native.WM_HOTKEY && m.WParam.ToInt64() == HotkeyId)
                {
                    _owner.OnHotkeyMessage();
                    return;
                }
                base.WndProc(ref m);
            }
            protected override void SetVisibleCore(bool value)
            {
                // The message sink is never shown. The tray icon is the UI.
                base.SetVisibleCore(false);
            }
        }
    }
}
