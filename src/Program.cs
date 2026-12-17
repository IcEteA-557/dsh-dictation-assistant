using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace DshDictation
{
    [Flags]
    public enum HotkeyModifiers : uint
    {
        None = 0,
        Alt = 1,
        Control = 2,
        Shift = 4,
        Windows = 8
    }

    public struct HotkeyBinding
    {
        public HotkeyModifiers Modifiers;
        public Keys Key;

        public HotkeyBinding(HotkeyModifiers modifiers, Keys key)
        {
            Modifiers = modifiers & (HotkeyModifiers.Alt | HotkeyModifiers.Control | HotkeyModifiers.Shift | HotkeyModifiers.Windows);
            Key = key & Keys.KeyCode;
        }

        public static HotkeyBinding Default
        {
            get { return new HotkeyBinding(HotkeyModifiers.Control | HotkeyModifiers.Alt, Keys.D); }
        }

        public static bool IsFunctionKey(Keys key)
        {
            return key >= Keys.F1 && key <= Keys.F24;
        }

        public static bool IsSupportedKey(Keys key)
        {
            return (key >= Keys.A && key <= Keys.Z)
                || (key >= Keys.D0 && key <= Keys.D9)
                || (key >= Keys.NumPad0 && key <= Keys.NumPad9)
                || IsFunctionKey(key);
        }

        public bool IsValid
        {
            get
            {
                Keys k = Key & Keys.KeyCode;
                if (!IsSupportedKey(k)) return false;
                // Letters, digits and the numpad must not become global hotkeys on their own.
                if (!IsFunctionKey(k) && Modifiers == HotkeyModifiers.None) return false;
                return true;
            }
        }

        public string KeyName
        {
            get
            {
                Keys k = Key & Keys.KeyCode;
                if (k >= Keys.A && k <= Keys.Z) return ((char)('A' + (int)(k - Keys.A))).ToString();
                if (k >= Keys.D0 && k <= Keys.D9) return ((int)(k - Keys.D0)).ToString(CultureInfo.InvariantCulture);
                if (k >= Keys.NumPad0 && k <= Keys.NumPad9) return k.ToString().Replace("NumPad", "Num");
                return k.ToString();
            }
        }

        public string Display
        {
            get
            {
                List<string> parts = new List<string>();
                if ((Modifiers & HotkeyModifiers.Control) != 0) parts.Add("Ctrl");
                if ((Modifiers & HotkeyModifiers.Alt) != 0) parts.Add("Alt");
                if ((Modifiers & HotkeyModifiers.Shift) != 0) parts.Add("Shift");
                if ((Modifiers & HotkeyModifiers.Windows) != 0) parts.Add("Win");
                parts.Add(KeyName);
                return string.Join("+", parts.ToArray());
            }
        }

        public static bool TryParse(string text, out HotkeyBinding binding)
        {
            binding = new HotkeyBinding();
            if (string.IsNullOrWhiteSpace(text)) return false;
            string[] raw = text.Trim().Split(new char[] { '+' }, StringSplitOptions.RemoveEmptyEntries);
            if (raw.Length == 0) return false;
            HotkeyModifiers mods = HotkeyModifiers.None;
            for (int i = 0; i < raw.Length; i++) raw[i] = raw[i].Trim();
            for (int i = 0; i < raw.Length - 1; i++)
            {
                string token = raw[i].ToLowerInvariant();
                if (token == "ctrl" || token == "control") mods |= HotkeyModifiers.Control;
                else if (token == "alt") mods |= HotkeyModifiers.Alt;
                else if (token == "shift") mods |= HotkeyModifiers.Shift;
                else if (token == "win" || token == "windows") mods |= HotkeyModifiers.Windows;
                else return false;
            }

            string keyToken = raw[raw.Length - 1].Trim();
            if (keyToken.Length == 0) return false;
            Keys key;
            if (keyToken.Length == 1 && char.IsDigit(keyToken[0]))
            {
                key = (Keys)((int)Keys.D0 + (keyToken[0] - '0'));
            }
            else if (keyToken.Length == 1 && char.IsLetter(keyToken[0]))
            {
                key = (Keys)Enum.Parse(typeof(Keys), keyToken.ToUpperInvariant(), true);
            }
            else
            {
                try { key = (Keys)Enum.Parse(typeof(Keys), keyToken, true); }
                catch { return false; }
            }

            HotkeyBinding candidate = new HotkeyBinding(mods, key);
            if (!candidate.IsValid) return false;
            binding = candidate;
            return true;
        }
    }

    public sealed class AppSettings
    {
        public HotkeyBinding Hotkey = HotkeyBinding.Default;
        public bool Enabled = true;
        public bool AutoStart = true;

        public static AppSettings Load(string path)
        {
            AppSettings settings = new AppSettings();
            if (!File.Exists(path)) return settings;
            try
            {
                foreach (string rawLine in File.ReadAllLines(path, Encoding.UTF8))
                {
                    string line = rawLine.Trim();
                    if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal) || line.StartsWith(";", StringComparison.Ordinal)) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string name = line.Substring(0, eq).Trim().ToLowerInvariant();
                    string value = line.Substring(eq + 1).Trim();
                    if (name == "hotkey")
                    {
                        HotkeyBinding parsed;
                        if (HotkeyBinding.TryParse(value, out parsed)) settings.Hotkey = parsed;
                        else Logger.Write("settings.ini 中的快捷键无效，改用默认值：" + value);
                    }
                    else if (name == "enabled")
                    {
                        bool on;
                        if (bool.TryParse(value, out on)) settings.Enabled = on;
                    }
                    else if (name == "autostart")
                    {
                        bool on;
                        if (bool.TryParse(value, out on)) settings.AutoStart = on;
                        else Logger.Write("settings.ini 中的 AutoStart 无效，改用默认值（开启）：" + value);
                    }
                }
            }
            catch (Exception ex) { Logger.Write("读取 settings.ini 失败，使用默认设置：" + ex.Message); }
            return settings;
        }

        public void Save(string path)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# DSH 听写助手设置");
            sb.AppendLine("# 通常不需要手工编辑：右键托盘图标即可修改。");
            sb.AppendLine("Hotkey=" + Hotkey.Display);
            sb.AppendLine("Enabled=" + (Enabled ? "true" : "false"));
            sb.AppendLine("AutoStart=" + (AutoStart ? "true" : "false"));
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }
    }

    public static class Logger
    {
        private static readonly object Gate = new object();
        public static string DirectoryPath;
        public static string FilePath;

        public static void Init(string baseDirectory)
        {
            DirectoryPath = Path.Combine(baseDirectory, "logs");
            FilePath = Path.Combine(DirectoryPath, "dictation-assistant.log");
            try
            {
                System.IO.Directory.CreateDirectory(DirectoryPath);
                FileInfo fi = new FileInfo(FilePath);
                if (fi.Exists && fi.Length > 512 * 1024)
                {
                    string old = FilePath + ".old";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(FilePath, old);
                }
            }
            catch { }
        }

        public static void Write(string message)
        {
            try
            {
                if (FilePath == null) return;
                lock (Gate)
                {
                    File.AppendAllText(FilePath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + "  " + message + Environment.NewLine, new UTF8Encoding(false));
                }
            }
            catch { }
        }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            Logger.Init(baseDir);

            if (args.Length > 0 && string.Equals(args[0], "--toggle", StringComparison.OrdinalIgnoreCase))
            {
                IntPtr sink = Native.FindWindow(null, TrayApp.WindowTitle);
                if (sink == IntPtr.Zero) return 2;
                Native.PostMessage(sink, Native.WM_HOTKEY, new IntPtr(TrayApp.HotkeyId), IntPtr.Zero);
                return 0;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
            {
                Logger.Write("UI 线程异常：" + e.Exception);
                MessageBox.Show("听写助手遇到错误：\n" + e.Exception.Message + "\n\n详细记录在 logs\\dictation-assistant.log。", "DSH 听写助手", MessageBoxButtons.OK, MessageBoxIcon.Error);
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
            {
                Logger.Write("未处理异常：" + e.ExceptionObject);
            };

            bool createdNew;
            using (Mutex mutex = new Mutex(true, "Local\\DshDictationAssistant.SingleInstance.v1", out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show("DSH 听写助手已经在运行。\n请查看屏幕右下角的系统托盘图标。", "DSH 听写助手", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return 0;
                }
                try
                {
                    using (TrayApp app = new TrayApp(baseDir))
                    {
                        Application.Run(app);
                    }
                    return 0;
                }
                catch (Exception ex)
                {
                    Logger.Write("启动失败：" + ex);
                    MessageBox.Show("DSH 听写助手启动失败：\n" + ex.Message, "DSH 听写助手", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 1;
                }
                finally { GC.KeepAlive(mutex); }
            }
        }
    }
}
