using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DshDictation
{
    internal sealed class HotkeyDialog : Form
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        private readonly float _scale;
        private readonly Label _preview;
        private readonly Label _hint;
        private readonly Button _save;
        private HotkeyBinding _current;
        public HotkeyBinding Result;

        public HotkeyDialog(HotkeyBinding current)
        {
            _scale = DetectScale();
            _current = current;
            Result = current;
            Text = "DSH 听写助手 · 设置快捷键";
            Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point);
            BackColor = Color.FromArgb(24, 27, 34);
            ForeColor = Color.FromArgb(235, 239, 246);
            // Point-sized fonts are already rendered at the monitor DPI. Scale
            // only the pixel layout here so the labels never clip at 125-200%.
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = Scaled(472, 356);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ShowInTaskbar = false;
            KeyPreview = true;

            Label title = new Label();
            title.Text = "按一次开始听写，再按一次停止";
            title.Font = new Font("Microsoft YaHei UI", 14f, FontStyle.Bold, GraphicsUnit.Point);
            title.ForeColor = Color.White;
            title.AutoSize = true;
            title.Location = At(26, 24);
            Controls.Add(title);

            Label sub = new Label();
            sub.Text = "请直接按下你想要的快捷键（当前焦点在快捷键框内）";
            sub.ForeColor = Color.FromArgb(166, 176, 194);
            sub.AutoSize = true;
            sub.Location = At(28, 64);
            Controls.Add(sub);

            _preview = new Label();
            _preview.Text = _current.Display;
            _preview.Font = new Font("Microsoft YaHei UI", 23f, FontStyle.Bold, GraphicsUnit.Point);
            _preview.TextAlign = ContentAlignment.MiddleCenter;
            _preview.BackColor = Color.FromArgb(34, 39, 51);
            _preview.ForeColor = Color.FromArgb(125, 211, 252);
            _preview.BorderStyle = BorderStyle.FixedSingle;
            _preview.Location = At(28, 100);
            _preview.Size = Scaled(416, 72);
            _preview.TabStop = true;
            _preview.KeyDown += OnHotkeyKeyDown;
            _preview.MouseDown += delegate(object sender, MouseEventArgs e) { _preview.Focus(); };
            Controls.Add(_preview);

            _hint = new Label();
            _hint.Text = "支持字母、数字、小键盘数字和 F1–F24。\n字母或数字需搭配 Ctrl / Alt / Shift / Win；单独按 F 键也可以。\n按 Esc 取消，点击“保存”后立即生效。";
            _hint.ForeColor = Color.FromArgb(166, 176, 194);
            _hint.AutoSize = false;
            _hint.Location = At(28, 188);
            _hint.Size = Scaled(420, 72);
            Controls.Add(_hint);

            Button reset = MakeButton("恢复默认（Ctrl+Alt+D）", 176);
            reset.Location = At(28, 292);
            reset.Click += delegate
            {
                _current = HotkeyBinding.Default;
                _preview.Text = _current.Display;
                _hint.Text = "已恢复默认快捷键。点击“保存”后生效。";
                _hint.ForeColor = Color.FromArgb(134, 239, 172);
                _preview.Focus();
            };
            Controls.Add(reset);

            Button cancel = MakeButton("取消", 80);
            cancel.Location = At(286, 292);
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);

            _save = MakeButton("保存", 80);
            _save.Location = At(376, 292);
            _save.BackColor = Color.FromArgb(37, 99, 235);
            _save.ForeColor = Color.White;
            _save.FlatAppearance.BorderSize = 0;
            _save.DialogResult = DialogResult.OK;
            _save.Click += delegate { Result = _current; };
            Controls.Add(_save);

            AcceptButton = _save;
            CancelButton = cancel;
            Shown += delegate { Activate(); _preview.Focus(); };
        }

        private static float DetectScale()
        {
            try
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                    return Math.Max(1f, g.DpiX / 96f);
            }
            catch
            {
                return 1f;
            }
        }

        private int S(int logicalPixels)
        {
            return (int)Math.Round(logicalPixels * _scale, MidpointRounding.AwayFromZero);
        }

        private Point At(int x, int y)
        {
            return new Point(S(x), S(y));
        }

        private Size Scaled(int width, int height)
        {
            return new Size(S(width), S(height));
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // Use the dark Windows title bar on Windows 10 2004+ / Windows 11.
            try
            {
                int enabled = 1;
                DwmSetWindowAttribute(Handle, 20, ref enabled, sizeof(int));
                DwmSetWindowAttribute(Handle, 19, ref enabled, sizeof(int));
            }
            catch { }
        }

        private Button MakeButton(string text, int width)
        {
            Button b = new Button();
            b.Text = text;
            b.Size = Scaled(width, 36);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = Color.FromArgb(75, 85, 99);
            b.BackColor = Color.FromArgb(39, 45, 58);
            b.ForeColor = Color.FromArgb(229, 231, 235);
            b.TabStop = true;
            return b;
        }

        private void OnHotkeyKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Tab || e.KeyCode == Keys.Escape) return;
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.ControlKey || e.KeyCode == Keys.ShiftKey || e.KeyCode == Keys.Menu || e.KeyCode == Keys.LWin || e.KeyCode == Keys.RWin)
            {
                return;
            }
            HotkeyModifiers mods = HotkeyModifiers.None;
            if (e.Control) mods |= HotkeyModifiers.Control;
            if (e.Alt) mods |= HotkeyModifiers.Alt;
            if (e.Shift) mods |= HotkeyModifiers.Shift;
            HotkeyBinding candidate = new HotkeyBinding(mods, e.KeyCode);
            e.Handled = true;
            e.SuppressKeyPress = true;
            if (!candidate.IsValid)
            {
                _hint.Text = "这个按键不能单独用作全局快捷键。\n请搭配 Ctrl / Alt / Shift / Win，或改用 F1–F24。";
                _hint.ForeColor = Color.FromArgb(252, 211, 77);
                return;
            }
            _current = candidate;
            _preview.Text = _current.Display;
            _hint.Text = "已捕获快捷键。点击“保存”后立即生效。\n如果该组合已被其他程序占用，会弹出提示并沿用原设置。";
            _hint.ForeColor = Color.FromArgb(134, 239, 172);
        }
    }
}
