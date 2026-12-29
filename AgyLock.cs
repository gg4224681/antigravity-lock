// AgyLock - 给 Antigravity 桌面端加一道密码锁（无托盘图标，锁定时任务栏显示锁定窗口）
// 编译：见 build.ps1（.NET Framework 4.x 自带 csc.exe，C# 5 语法）
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AgyLock
{
    static class Native
    {
        public delegate bool EnumWindowsProc(IntPtr h, IntPtr l);
        public delegate void WinEventDelegate(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc f, IntPtr l);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern IntPtr SetFocus(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, uint flags);
        [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] public static extern int GetWindowLong(IntPtr h, int idx);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder sb, int n);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowTextLength(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr hmod, WinEventDelegate f, uint pid, uint tid, uint flags);
        [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr h);
        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int pid);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);

        [StructLayout(LayoutKind.Sequential)]
        public struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
        [DllImport("user32.dll")] public static extern bool GetLastInputInfo(ref LASTINPUTINFO lii);

        public const int SW_HIDE = 0, SW_SHOW = 5, SW_MINIMIZE = 6, SW_SHOWMINNOACTIVE = 7, SW_SHOWNA = 8, SW_RESTORE = 9;

        public static uint IdleMs()
        {
            LASTINPUTINFO l = new LASTINPUTINFO();
            l.cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO));
            if (!GetLastInputInfo(ref l)) return 0;
            return unchecked((uint)Environment.TickCount - l.dwTime);
        }
    }

    // ---------------- 配置 ----------------
    class Config
    {
        public const int FastIterations = 5000;
        const int LegacyIterations = 100000;

        public string Dir;
        public string Salt = "", Hash = "";
        public int Iterations = FastIterations;
        public bool LockOnStartup = true, LockOnMinimize = true, LockOnTray = true, LockOnBlur = false, LockOnIdle = true, AutoStart = true;
        public int BlurDelaySeconds = 10, IdleMinutes = 3;
        public string HotkeyPreset = "Ctrl+Alt+L";

        public string FilePath { get { return Path.Combine(Dir, "config.ini"); } }
        public bool HasPassword { get { return Salt.Length > 0 && Hash.Length > 0; } }

        public static Config Load(string dir)
        {
            Config c = new Config();
            c.Dir = dir;
            bool existed = false, hasMin = false, hasTray = false, hasIter = false;
            try
            {
                if (File.Exists(c.FilePath))
                {
                    existed = true;
                    foreach (string line in File.ReadAllLines(c.FilePath, Encoding.UTF8))
                    {
                        int i = line.IndexOf('=');
                        if (i > 0)
                        {
                            string key = line.Substring(0, i).Trim();
                            if (key == "LockOnMinimize") hasMin = true;
                            else if (key == "LockOnTray") hasTray = true;
                            else if (key == "Iterations") hasIter = true;
                            c.Set(key, line.Substring(i + 1).Trim());
                        }
                    }
                }
            }
            catch { }
            if (existed && c.HasPassword)
            {
                if (!hasIter) c.Iterations = LegacyIterations;
                if (!hasMin) { c.LockOnMinimize = true; c.LockOnBlur = false; }
                if (!hasTray) c.LockOnTray = true;
                if (!hasMin || !hasTray) { try { c.Save(); } catch { } }
            }
            return c;
        }

        public void Set(string k, string v)
        {
            switch (k)
            {
                case "Salt": Salt = v; break;
                case "Hash": Hash = v; break;
                case "Iterations": Iterations = I(v, LegacyIterations, 1000, 200000); break;
                case "LockOnStartup": LockOnStartup = B(v); break;
                case "LockOnMinimize": LockOnMinimize = B(v); break;
                case "LockOnTray": LockOnTray = B(v); break;
                case "LockOnBlur": LockOnBlur = B(v); break;
                case "LockOnIdle": LockOnIdle = B(v); break;
                case "AutoStart": AutoStart = B(v); break;
                case "BlurDelaySeconds": BlurDelaySeconds = I(v, 10, 0, 300); break;
                case "IdleMinutes": IdleMinutes = I(v, 3, 1, 120); break;
                case "HotkeyPreset": if (Array.IndexOf(Hotkeys.Presets, v) >= 0) HotkeyPreset = v; break;
            }
        }

        static bool B(string v) { return v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase); }
        static int I(string v, int def, int min, int max)
        {
            int r;
            if (!int.TryParse(v, out r)) return def;
            return Math.Max(min, Math.Min(max, r));
        }

        public void Save()
        {
            Directory.CreateDirectory(Dir);
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("Salt=" + Salt);
            sb.AppendLine("Hash=" + Hash);
            sb.AppendLine("Iterations=" + Iterations);
            sb.AppendLine("LockOnStartup=" + (LockOnStartup ? "1" : "0"));
            sb.AppendLine("LockOnMinimize=" + (LockOnMinimize ? "1" : "0"));
            sb.AppendLine("LockOnTray=" + (LockOnTray ? "1" : "0"));
            sb.AppendLine("LockOnBlur=" + (LockOnBlur ? "1" : "0"));
            sb.AppendLine("BlurDelaySeconds=" + BlurDelaySeconds);
            sb.AppendLine("LockOnIdle=" + (LockOnIdle ? "1" : "0"));
            sb.AppendLine("IdleMinutes=" + IdleMinutes);
            sb.AppendLine("HotkeyPreset=" + HotkeyPreset);
            sb.AppendLine("AutoStart=" + (AutoStart ? "1" : "0"));
            File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(false));
        }

        public void SetPassword(string pw)
        {
            byte[] salt = new byte[16];
            using (RandomNumberGenerator r = RandomNumberGenerator.Create()) r.GetBytes(salt);
            Iterations = FastIterations;
            Salt = Convert.ToBase64String(salt);
            Hash = Convert.ToBase64String(Derive(pw, salt, Iterations));
        }

        public bool Verify(string pw)
        {
            if (!HasPassword || pw == null) return false;
            try
            {
                byte[] a = Derive(pw, Convert.FromBase64String(Salt), Iterations);
                byte[] b = Convert.FromBase64String(Hash);
                if (a.Length != b.Length) return false;
                int diff = 0;
                for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
                if (diff == 0 && Iterations > FastIterations)
                {
                    SetPassword(pw);
                    try { Save(); } catch { }
                }
                return diff == 0;
            }
            catch { return false; }
        }

        static byte[] Derive(string pw, byte[] salt, int iterations)
        {
            using (Rfc2898DeriveBytes k = new Rfc2898DeriveBytes(Encoding.UTF8.GetBytes(pw), salt, iterations))
                return k.GetBytes(32);
        }
    }

    static class Hotkeys
    {
        public static readonly string[] Presets = { "Ctrl+Alt+L", "Ctrl+Shift+L", "Alt+L", "Ctrl+Alt+K" };
        public static string Display(string p) { return p.Replace("+", " + "); }
        public static void Parse(string p, out uint mods, out uint vk)
        {
            mods = 0x4000; vk = 0; // MOD_NOREPEAT
            foreach (string part in p.Split('+'))
            {
                string s = part.Trim().ToUpperInvariant();
                if (s == "CTRL") mods |= 2;
                else if (s == "ALT") mods |= 1;
                else if (s == "SHIFT") mods |= 4;
                else if (s.Length == 1) vk = (uint)s[0];
            }
        }
    }

    static class AutoStart
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Name = "AgyLock";
        public static void Apply(bool on)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (k == null) return;
                    if (on) k.SetValue(Name, "\"" + Application.ExecutablePath + "\"");
                    else if (k.GetValue(Name) != null) k.DeleteValue(Name, false);
                }
            }
            catch { }
        }
    }

    class PasswordGuard
    {
        readonly Config cfg;
        int fails;
        DateTime lockoutUntil = DateTime.MinValue;
        public PasswordGuard(Config c) { cfg = c; }

        // 返回 null 表示通过，否则是错误提示
        public string Check(string pw)
        {
            if (DateTime.Now < lockoutUntil)
                return "输错次数太多，请 " + (int)Math.Ceiling((lockoutUntil - DateTime.Now).TotalSeconds) + " 秒后再试";
            if (string.IsNullOrEmpty(pw)) return "请输入密码";
            if (cfg.Verify(pw)) { fails = 0; return null; }
            fails++;
            if (fails >= 5)
            {
                fails = 0;
                lockoutUntil = DateTime.Now.AddSeconds(30);
                return "连续输错 5 次，请 30 秒后再试";
            }
            return "密码不对，再试一次";
        }
    }

    // ---------------- 界面公共 ----------------
    static class UI
    {
        public static readonly Color Bg = Color.FromArgb(0x12, 0x14, 0x1A);
        public static readonly Color Card = Color.FromArgb(0x1C, 0x20, 0x2B);
        public static readonly Color Border = Color.FromArgb(0x2D, 0x33, 0x43);
        public static readonly Color InputBg = Color.FromArgb(0x14, 0x17, 0x20);
        public static readonly Color Text = Color.FromArgb(0xEC, 0xEF, 0xF4);
        public static readonly Color Muted = Color.FromArgb(0x94, 0xA0, 0xB8);
        public static readonly Color Accent = Color.FromArgb(0x4F, 0x8C, 0xFF);
        public static readonly Color Hover = Color.FromArgb(0x3B, 0x7A, 0xF5);
        public static readonly Color Error = Color.FromArgb(0xF8, 0x71, 0x71);
        public static readonly Color SecHover = Color.FromArgb(0x26, 0x2B, 0x38);
        public const string FontName = "Microsoft YaHei UI";

        public static Font F(float size) { return new Font(FontName, size, FontStyle.Regular, GraphicsUnit.Point); }
        public static Font FB(float size) { return new Font(FontName, size, FontStyle.Bold, GraphicsUnit.Point); }

        public static Label Lbl(Control p, string t, int x, int y, int w, int h, Font f, Color c, ContentAlignment a)
        {
            Label l = new Label();
            l.AutoSize = false;
            l.Text = t;
            l.SetBounds(x, y, w, h);
            l.Font = f;
            l.ForeColor = c;
            l.BackColor = Color.Transparent;
            l.TextAlign = a;
            p.Controls.Add(l);
            return l;
        }

        public static void StyleButton(Button b, bool primary)
        {
            b.FlatStyle = FlatStyle.Flat;
            b.UseVisualStyleBackColor = false;
            b.Cursor = Cursors.Hand;
            if (primary)
            {
                b.BackColor = Accent;
                b.ForeColor = Color.White;
                b.FlatAppearance.BorderSize = 0;
                b.FlatAppearance.MouseOverBackColor = Hover;
                b.FlatAppearance.MouseDownBackColor = Hover;
            }
            else
            {
                b.BackColor = Card;
                b.ForeColor = Text;
                b.FlatAppearance.BorderColor = Border;
                b.FlatAppearance.BorderSize = 1;
                b.FlatAppearance.MouseOverBackColor = SecHover;
                b.FlatAppearance.MouseDownBackColor = SecHover;
            }
        }

        public static Button Btn(Control p, string t, int x, int y, int w, int h, bool primary)
        {
            Button b = new Button();
            StyleButton(b, primary);
            b.Text = t;
            b.Font = primary ? FB(10.5f) : F(10f);
            b.SetBounds(x, y, w, h);
            p.Controls.Add(b);
            return b;
        }

        public static TextBox Pwd(Control p, int x, int y, int w)
        {
            TextBox tb = new TextBox();
            tb.Font = F(11f);
            tb.UseSystemPasswordChar = true;
            tb.BackColor = InputBg;
            tb.ForeColor = Text;
            tb.BorderStyle = BorderStyle.FixedSingle;
            tb.SetBounds(x, y, w - 62, 28);
            p.Controls.Add(tb);

            Button b = new Button();
            StyleButton(b, false);
            b.Text = "显示";
            b.Font = F(9f);
            b.TabStop = false;
            b.SetBounds(x + w - 56, y, 56, 28);
            p.Controls.Add(b);

            EventHandler align = delegate { b.Top = tb.Top; b.Height = tb.Height; };
            tb.SizeChanged += align;
            tb.LocationChanged += align;
            b.Click += delegate
            {
                tb.UseSystemPasswordChar = !tb.UseSystemPasswordChar;
                b.Text = tb.UseSystemPasswordChar ? "显示" : "隐藏";
                tb.Focus();
            };
            return tb;
        }

        public static CheckBox Chk(Control p, string t, int x, int y, int w, int h, bool val)
        {
            CheckBox c = new CheckBox();
            c.Text = t;
            c.Checked = val;
            c.SetBounds(x, y, w, h);
            c.ForeColor = Text;
            c.BackColor = Color.Transparent;
            c.Font = F(10f);
            c.Cursor = Cursors.Hand;
            p.Controls.Add(c);
            return c;
        }

        public static NumericUpDown Num(Control p, int x, int y, int w, int min, int max, int val)
        {
            NumericUpDown n = new NumericUpDown();
            n.Minimum = min;
            n.Maximum = max;
            n.Value = Math.Max(min, Math.Min(max, val));
            n.Font = F(10f);
            n.BackColor = InputBg;
            n.ForeColor = Text;
            n.BorderStyle = BorderStyle.FixedSingle;
            n.TextAlign = HorizontalAlignment.Center;
            n.SetBounds(x, y, w, 28);
            p.Controls.Add(n);
            return n;
        }

        public static LinkLabel Link(Control p, string t, int x, int y, int w, int h, ContentAlignment a)
        {
            LinkLabel l = new LinkLabel();
            l.AutoSize = false;
            l.Text = t;
            l.SetBounds(x, y, w, h);
            l.Font = F(9.5f);
            l.TextAlign = a;
            l.LinkColor = Accent;
            l.ActiveLinkColor = Hover;
            l.VisitedLinkColor = Accent;
            l.LinkBehavior = LinkBehavior.HoverUnderline;
            l.BackColor = Color.Transparent;
            p.Controls.Add(l);
            return l;
        }

        public static GraphicsPath RoundRect(float x, float y, float w, float h, float r)
        {
            GraphicsPath gp = new GraphicsPath();
            float d = r * 2;
            gp.AddArc(x, y, d, d, 180, 90);
            gp.AddArc(x + w - d, y, d, d, 270, 90);
            gp.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            gp.AddArc(x, y + h - d, d, d, 90, 90);
            gp.CloseFigure();
            return gp;
        }

        public static Icon FindTargetIcon(string target)
        {
            try
            {
                foreach (Process p in Process.GetProcessesByName(target))
                {
                    try
                    {
                        Icon ic = Icon.ExtractAssociatedIcon(p.MainModule.FileName);
                        if (ic != null) return ic;
                    }
                    catch { }
                }
            }
            catch { }
            try
            {
                string def = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\antigravity\Antigravity.exe");
                if (File.Exists(def)) return Icon.ExtractAssociatedIcon(def);
            }
            catch { }
            return SystemIcons.Shield;
        }
    }

    class DarkForm : Form
    {
        public DarkForm(int cw, int ch, string title)
        {
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = UI.F(10f);
            BackColor = UI.Bg;
            ForeColor = UI.Text;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = false;
            ClientSize = new Size(cw, ch);
            Text = title;
            try { Icon = UI.FindTargetIcon("Antigravity"); } catch { }
        }

        // 密码框里按回车时调用；默认等同点击确认按钮
        public virtual void EnterPressed()
        {
            Button b = AcceptButton as Button;
            if (b != null && b.Enabled) InvokeOnClick(b, EventArgs.Empty);
        }

        // 回车在所有键盘处理之前先截住（不依赖 AcceptButton，锁定窗口是原生方式显示的）
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Enter || keyData == (Keys.Enter | Keys.Shift))
            {
                if (!(ActiveControl is Button) && !(ActiveControl is LinkLabel))
                {
                    EnterPressed();
                    return true;
                }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected void Done()
        {
            ResumeLayout(false);
            PerformLayout();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                int on = 1;
                if (Native.DwmSetWindowAttribute(Handle, 20, ref on, 4) != 0)
                    Native.DwmSetWindowAttribute(Handle, 19, ref on, 4);
            }
            catch { }
        }
    }

    class LockGlyph : Control
    {
        public LockGlyph()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = UI.Bg;
            TabStop = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);
            float s = Math.Min(Width, Height) - 1;
            float ox = (Width - s) / 2f, oy = (Height - s) / 2f;
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(45, UI.Accent))) g.FillEllipse(bg, ox, oy, s, s);
            float bw = s * 0.42f, bh = s * 0.32f;
            float bx = ox + (s - bw) / 2f, by = oy + s * 0.45f;
            float sw = s * 0.26f;
            float sx = ox + (s - sw) / 2f, sy = oy + s * 0.22f;
            using (Pen pen = new Pen(UI.Accent, s * 0.07f))
            {
                g.DrawArc(pen, sx, sy, sw, sw, 180, 180);
                g.DrawLine(pen, sx, sy + sw / 2f, sx, by + 2);
                g.DrawLine(pen, sx + sw, sy + sw / 2f, sx + sw, by + 2);
            }
            using (GraphicsPath path = UI.RoundRect(bx, by, bw, bh, s * 0.06f))
            using (SolidBrush br = new SolidBrush(UI.Accent))
                g.FillPath(br, path);
            float kr = s * 0.045f;
            float cx = ox + s / 2f;
            using (SolidBrush kb = new SolidBrush(UI.Bg))
            {
                g.FillEllipse(kb, cx - kr, by + bh * 0.28f, kr * 2, kr * 2);
                g.FillRectangle(kb, cx - kr * 0.45f, by + bh * 0.28f + kr, kr * 0.9f, bh * 0.32f);
            }
        }
    }

    // ---------------- 锁定窗口（任务栏可见） ----------------
    class LockForm : DarkForm
    {
        readonly Controller ctl;
        readonly PasswordGuard guard;
        readonly TextBox tb;
        readonly Label err;
        readonly Label hint;
        public bool ActivateOnShow = true;

        protected override bool ShowWithoutActivation { get { return !ActivateOnShow; } }

        public LockForm(Controller ctl, PasswordGuard guard, Icon icon, string hotkeyText)
            : base(440, 372, "Antigravity (已锁定)")
        {
            this.ctl = ctl;
            this.guard = guard;
            ShowInTaskbar = true;
            MinimizeBox = true;
            if (icon != null) Icon = icon;

            LockGlyph glyph = new LockGlyph();
            glyph.SetBounds(190, 26, 60, 60);
            Controls.Add(glyph);

            UI.Lbl(this, "Antigravity 已锁定", 0, 96, 440, 36, UI.FB(15f), UI.Text, ContentAlignment.MiddleCenter);
            UI.Lbl(this, "请输入密码继续查看对话", 0, 134, 440, 24, UI.F(10f), UI.Muted, ContentAlignment.MiddleCenter);
            tb = UI.Pwd(this, 60, 176, 320);
            err = UI.Lbl(this, "", 60, 212, 320, 24, UI.F(9.5f), UI.Error, ContentAlignment.MiddleCenter);
            Button unlock = UI.Btn(this, "解  锁", 60, 240, 320, 42, true);
            LinkLabel set = UI.Link(this, "设置 / 修改密码", 60, 298, 150, 24, ContentAlignment.MiddleLeft);
            LinkLabel min = UI.Link(this, "最小化", 230, 298, 150, 24, ContentAlignment.MiddleRight);
            hint = UI.Lbl(this, "", 0, 336, 440, 22, UI.F(9f), UI.Muted, ContentAlignment.MiddleCenter);
            SetHint(hotkeyText);

            AcceptButton = unlock;
            unlock.Click += delegate { DoUnlock(); };
            set.LinkClicked += delegate { if (this.ctl != null) this.ctl.RequestSettings(); };
            min.LinkClicked += delegate { WindowState = FormWindowState.Minimized; };
            Activated += delegate { if (IsHandleCreated) BeginInvoke(new MethodInvoker(FocusPassword)); };
            Resize += delegate { if (Visible && WindowState == FormWindowState.Normal && IsHandleCreated) BeginInvoke(new MethodInvoker(FocusPassword)); };
            Done();
        }

        public void SetHint(string hotkeyText)
        {
            hint.Text = "按 " + hotkeyText + " 可随时呼出或上锁";
        }

        public void ResetInput()
        {
            tb.Text = "";
            err.Text = "";
        }

        public void FocusPassword()
        {
            try
            {
                tb.Focus();
                ActiveControl = tb;
                if (tb.IsHandleCreated) Native.SetFocus(tb.Handle);
            }
            catch { }
        }

        public override void EnterPressed()
        {
            DoUnlock();
        }

        void DoUnlock()
        {
            if (ctl == null) return;
            string e = guard.Check(tb.Text);
            if (e == null)
            {
                ResetInput();
                ctl.UnlockNow();
            }
            else
            {
                err.Text = e;
                tb.SelectAll();
                FocusPassword();
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (ctl != null && !ctl.Exiting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                WindowState = FormWindowState.Minimized;
                return;
            }
            base.OnFormClosing(e);
        }
    }

    // ---------------- 首次设置 ----------------
    class FirstRunForm : DarkForm
    {
        readonly Config cfg;
        readonly TextBox p1, p2;
        readonly CheckBox auto;
        readonly Label err;

        public FirstRunForm(Config cfg)
            : base(480, 520, "Antigravity 锁定工具 - 首次设置")
        {
            this.cfg = cfg;
            ShowInTaskbar = true;
            TopMost = true;

            UI.Lbl(this, "设置 Antigravity 锁定密码", 32, 24, 416, 34, UI.FB(14f), UI.Text, ContentAlignment.MiddleLeft);
            UI.Lbl(this, "密码只以加密哈希保存在本机。忘了密码可以双击 agylock 文件夹里的「忘记密码-强制恢复.bat」重置。",
                32, 62, 416, 44, UI.F(9.5f), UI.Muted, ContentAlignment.TopLeft);
            UI.Lbl(this, "密码（至少 4 位）", 32, 114, 416, 22, UI.F(10f), UI.Text, ContentAlignment.MiddleLeft);
            p1 = UI.Pwd(this, 32, 138, 416);
            UI.Lbl(this, "再输一遍", 32, 180, 416, 22, UI.F(10f), UI.Text, ContentAlignment.MiddleLeft);
            p2 = UI.Pwd(this, 32, 204, 416);

            Panel card = new Panel();
            card.SetBounds(32, 250, 416, 128);
            card.BackColor = UI.Card;
            card.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen pen = new Pen(UI.Border)) e.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1);
            };
            Controls.Add(card);
            UI.Lbl(card, "默认上锁规则（之后可在设置里改）：\n" +
                         "·  Ctrl + Alt + L 呼出窗口 / 一键上锁\n" +
                         "·  打开 Antigravity 时先要输密码\n" +
                         "·  最小化或收进后台时立即上锁\n" +
                         "·  电脑 3 分钟没人操作自动锁",
                16, 10, 384, 108, UI.F(9.5f), UI.Text, ContentAlignment.TopLeft);

            auto = UI.Chk(this, "开机自动在后台运行", 32, 392, 416, 26, true);
            err = UI.Lbl(this, "", 32, 422, 416, 24, UI.F(9.5f), UI.Error, ContentAlignment.MiddleLeft);
            Button cancel = UI.Btn(this, "取消", 220, 456, 104, 40, false);
            Button save = UI.Btn(this, "保存并启用", 336, 456, 112, 40, true);
            AcceptButton = save;
            CancelButton = cancel;
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; };
            save.Click += delegate { DoSave(); };
            Shown += delegate { Activate(); p1.Focus(); };
            Done();
        }

        void DoSave()
        {
            if (p1.Text.Length < 4) { err.Text = "密码至少 4 位"; p1.Focus(); return; }
            if (p1.Text != p2.Text) { err.Text = "两次输入的密码不一样"; p2.SelectAll(); p2.Focus(); return; }
            cfg.SetPassword(p1.Text);
            cfg.AutoStart = auto.Checked;
            DialogResult = DialogResult.OK;
        }
    }

    // ---------------- 验证密码 ----------------
    class PasswordPromptForm : DarkForm
    {
        readonly PasswordGuard guard;
        readonly TextBox tb;
        readonly Label err;

        public PasswordPromptForm(PasswordGuard guard)
            : base(400, 216, "Antigravity 锁定工具 - 验证")
        {
            this.guard = guard;
            TopMost = true;
            ShowInTaskbar = true;
            UI.Lbl(this, "请输入锁定密码", 28, 20, 344, 30, UI.FB(12f), UI.Text, ContentAlignment.MiddleLeft);
            UI.Lbl(this, "改设置之前需要先验证一下", 28, 52, 344, 22, UI.F(9.5f), UI.Muted, ContentAlignment.MiddleLeft);
            tb = UI.Pwd(this, 28, 86, 344);
            err = UI.Lbl(this, "", 28, 122, 344, 24, UI.F(9.5f), UI.Error, ContentAlignment.MiddleLeft);
            Button cancel = UI.Btn(this, "取消", 168, 160, 96, 38, false);
            Button ok = UI.Btn(this, "确定", 276, 160, 96, 38, true);
            AcceptButton = ok;
            CancelButton = cancel;
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; };
            ok.Click += delegate
            {
                string e = this.guard.Check(tb.Text);
                if (e == null) DialogResult = DialogResult.OK;
                else { err.Text = e; tb.SelectAll(); tb.Focus(); }
            };
            Shown += delegate { Activate(); tb.Focus(); };
            Done();
        }
    }

    // ---------------- 设置 ----------------
    class SettingsForm : DarkForm
    {
        readonly Config cfg;
        readonly CheckBox cbStartup, cbMin, cbTray, cbBlur, cbIdle, cbAuto;
        readonly NumericUpDown nBlur, nIdle;
        readonly ComboBox combo;
        readonly TextBox np1, np2;
        readonly Label err;

        public SettingsForm(Config cfg, bool hotkeyOk)
            : base(520, 666, "Antigravity 锁定工具 - 设置")
        {
            this.cfg = cfg;
            TopMost = true;
            ShowInTaskbar = true;

            UI.Lbl(this, "锁定设置", 28, 20, 464, 34, UI.FB(14f), UI.Text, ContentAlignment.MiddleLeft);

            UI.Lbl(this, "上锁规则", 28, 64, 464, 22, UI.FB(10f), UI.Muted, ContentAlignment.MiddleLeft);
            cbStartup = UI.Chk(this, "打开 Antigravity 时先要输密码", 28, 92, 464, 28, cfg.LockOnStartup);
            cbMin = UI.Chk(this, "最小化到任务栏时立即上锁", 28, 126, 464, 28, cfg.LockOnMinimize);
            cbTray = UI.Chk(this, "收进托盘 / 关到后台时上锁", 28, 160, 464, 28, cfg.LockOnTray);
            cbBlur = UI.Chk(this, "切到别的软件后，过", 28, 194, 286, 28, cfg.LockOnBlur);
            nBlur = UI.Num(this, 318, 194, 64, 0, 300, cfg.BlurDelaySeconds);
            UI.Lbl(this, "秒自动锁", 390, 196, 120, 24, UI.F(10f), UI.Text, ContentAlignment.MiddleLeft);
            cbIdle = UI.Chk(this, "电脑没人操作，超过", 28, 230, 286, 28, cfg.LockOnIdle);
            nIdle = UI.Num(this, 318, 230, 64, 1, 120, cfg.IdleMinutes);
            UI.Lbl(this, "分钟自动锁", 390, 232, 120, 24, UI.F(10f), UI.Text, ContentAlignment.MiddleLeft);

            UI.Lbl(this, "呼出 / 上锁快捷键", 28, 270, 150, 26, UI.F(10f), UI.Text, ContentAlignment.MiddleLeft);
            combo = new ComboBox();
            combo.DropDownStyle = ComboBoxStyle.DropDownList;
            combo.FlatStyle = FlatStyle.Flat;
            combo.BackColor = UI.InputBg;
            combo.ForeColor = UI.Text;
            combo.Font = UI.F(10f);
            combo.SetBounds(184, 268, 160, 28);
            foreach (string p in Hotkeys.Presets) combo.Items.Add(Hotkeys.Display(p));
            combo.SelectedIndex = Math.Max(0, Array.IndexOf(Hotkeys.Presets, cfg.HotkeyPreset));
            Controls.Add(combo);
            UI.Lbl(this, hotkeyOk ? "" : "当前被别的软件占用", 354, 270, 150, 26, UI.F(9f), UI.Error, ContentAlignment.MiddleLeft);

            UI.Lbl(this, "其他", 28, 314, 464, 22, UI.FB(10f), UI.Muted, ContentAlignment.MiddleLeft);
            cbAuto = UI.Chk(this, "开机自动在后台运行", 28, 340, 464, 28, cfg.AutoStart);

            UI.Lbl(this, "修改密码（不改就留空）", 28, 384, 464, 22, UI.FB(10f), UI.Muted, ContentAlignment.MiddleLeft);
            UI.Lbl(this, "新密码", 28, 414, 80, 28, UI.F(10f), UI.Text, ContentAlignment.MiddleLeft);
            np1 = UI.Pwd(this, 110, 412, 382);
            UI.Lbl(this, "再输一遍", 28, 454, 80, 28, UI.F(10f), UI.Text, ContentAlignment.MiddleLeft);
            np2 = UI.Pwd(this, 110, 452, 382);
            err = UI.Lbl(this, "", 28, 492, 464, 24, UI.F(9.5f), UI.Error, ContentAlignment.MiddleLeft);
            UI.Lbl(this, "以后要改设置：按 Ctrl + Alt + Shift + L，或者双击 agylock 文件夹里的「设置与管理.bat」。",
                28, 520, 464, 44, UI.F(9f), UI.Muted, ContentAlignment.TopLeft);

            Panel line = new Panel();
            line.SetBounds(0, 578, 520, 1);
            line.BackColor = UI.Border;
            Controls.Add(line);

            Button exit = UI.Btn(this, "退出锁定程序", 28, 600, 140, 40, false);
            exit.ForeColor = UI.Error;
            Button cancel = UI.Btn(this, "取消", 288, 600, 96, 40, false);
            Button save = UI.Btn(this, "保存", 396, 600, 96, 40, true);
            AcceptButton = save;
            CancelButton = cancel;
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; };
            save.Click += delegate { DoSave(); };
            exit.Click += delegate
            {
                if (MessageBox.Show(this, "退出后 Antigravity 就不再受密码保护，直到下次开机或手动再启动锁定程序。\n确定退出吗？",
                        "退出锁定程序", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                    DialogResult = DialogResult.Abort;
            };
            Shown += delegate { Activate(); };
            Done();
        }

        void DoSave()
        {
            if (np1.Text.Length > 0 || np2.Text.Length > 0)
            {
                if (np1.Text.Length < 4) { err.Text = "新密码至少 4 位"; np1.Focus(); return; }
                if (np1.Text != np2.Text) { err.Text = "两次输入的新密码不一样"; np2.SelectAll(); np2.Focus(); return; }
                cfg.SetPassword(np1.Text);
            }
            cfg.LockOnStartup = cbStartup.Checked;
            cfg.LockOnMinimize = cbMin.Checked;
            cfg.LockOnTray = cbTray.Checked;
            cfg.LockOnBlur = cbBlur.Checked;
            cfg.BlurDelaySeconds = (int)nBlur.Value;
            cfg.LockOnIdle = cbIdle.Checked;
            cfg.IdleMinutes = (int)nIdle.Value;
            cfg.HotkeyPreset = Hotkeys.Presets[Math.Max(0, combo.SelectedIndex)];
            cfg.AutoStart = cbAuto.Checked;
            DialogResult = DialogResult.OK;
        }
    }

    class HotkeyWindow : NativeWindow
    {
        readonly Controller c;
        public HotkeyWindow(Controller c)
        {
            this.c = c;
            CreateParams cp = new CreateParams();
            cp.Caption = "AgyLock_HotkeyWindow";
            cp.Parent = new IntPtr(-3); // HWND_MESSAGE
            CreateHandle(cp);
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312) { c.OnHotkey(m.WParam.ToInt32()); return; }
            base.WndProc(ref m);
        }
    }

    enum LockState { Unlocked, Armed, Locked }

    // ---------------- 核心控制 ----------------
    class Controller : ApplicationContext
    {
        public static Controller Instance;

        public readonly Config Cfg;
        readonly string target, cls;
        readonly bool isTest;
        readonly EventWaitHandle settingsEvt;
        readonly PasswordGuard guard;
        readonly LockForm lockForm;
        readonly HotkeyWindow hk;
        readonly System.Windows.Forms.Timer timer;
        readonly List<IntPtr> hidden = new List<IntPtr>();
        readonly Dictionary<uint, string> pidNames = new Dictionary<uint, string>();
        readonly uint ownPid;
        readonly string hiddenFile;
        readonly Native.WinEventDelegate winEventProc; // 字段持有，防止被 GC
        readonly List<IntPtr> hooks = new List<IntPtr>();

        LockState state = LockState.Unlocked;
        DateTime pidCacheTime = DateTime.Now;
        DateTime blurStart;
        bool blurring, busy, settingsOpen, wakeTargetOnUnlock;
        int noVisibleTicks;
        IntPtr lastNear = IntPtr.Zero;
        string cachedTargetExe;
        public bool Exiting;
        public bool HotkeyOk;

        public Controller(Config cfg, string target, string cls, bool isTest, EventWaitHandle settingsEvt, bool openSettingsNow, bool justSetUp)
        {
            Instance = this;
            Cfg = cfg;
            this.target = target;
            this.cls = cls;
            this.isTest = isTest;
            this.settingsEvt = settingsEvt;
            ownPid = (uint)Process.GetCurrentProcess().Id;
            hiddenFile = Path.Combine(cfg.Dir, "hidden.txt");
            guard = new PasswordGuard(cfg);

            lockForm = new LockForm(this, guard, UI.FindTargetIcon(target), Hotkeys.Display(cfg.HotkeyPreset));
            ForceHandles(lockForm);

            hk = new HotkeyWindow(this);
            RegisterHotkeys();

            winEventProc = OnWinEvent;
            foreach (uint ev in new uint[] { 0x0003 /*FOREGROUND*/, 0x0016 /*MINIMIZESTART*/, 0x8002 /*OBJECT_SHOW*/ })
            {
                IntPtr h = Native.SetWinEventHook(ev, ev, IntPtr.Zero, winEventProc, 0, 0, 0x0002 /*OUTOFCONTEXT|SKIPOWNPROCESS*/);
                if (h != IntPtr.Zero) hooks.Add(h);
            }

            LoadHidden();
            if (justSetUp)
            {
                if (hidden.Count > 0) RestoreHidden(false);
                state = LockState.Unlocked;
            }
            else if (Cfg.LockOnStartup)
            {
                state = LockState.Armed;
                if (hidden.Count > 0)
                {
                    state = LockState.Locked;
                    lastNear = hidden[0];
                    ShowLockUi(true);
                }
            }
            else
            {
                if (hidden.Count > 0) RestoreHidden(false);
                state = LockState.Unlocked;
            }

            SystemEvents.SessionEnding += delegate { EmergencyRestore(); };

            timer = new System.Windows.Forms.Timer();
            timer.Interval = 500;
            timer.Tick += delegate { OnTick(); };
            timer.Start();

            if (openSettingsNow) RequestSettings();
        }

        static void ForceHandles(Control c)
        {
            IntPtr h = c.Handle;
            foreach (Control child in c.Controls) ForceHandles(child);
        }

        void RegisterHotkeys()
        {
            Native.UnregisterHotKey(hk.Handle, 1);
            Native.UnregisterHotKey(hk.Handle, 2);
            uint m, v;
            Hotkeys.Parse(Cfg.HotkeyPreset, out m, out v);
            HotkeyOk = v != 0 && Native.RegisterHotKey(hk.Handle, 1, m, v);
            Native.RegisterHotKey(hk.Handle, 2, 0x4000 | 1 | 2 | 4, (uint)'L');
            lockForm.SetHint(Hotkeys.Display(Cfg.HotkeyPreset));
        }

        public void OnHotkey(int id)
        {
            if (id == 1)
            {
                if (state == LockState.Locked)
                {
                    if (lockForm.Visible && !Native.IsIconic(lockForm.Handle) && Native.GetForegroundWindow() == lockForm.Handle)
                        lockForm.WindowState = FormWindowState.Minimized;
                    else
                        ShowLockUi(true);
                }
                else if (state == LockState.Armed)
                {
                    List<IntPtr> vis = FindTargets();
                    if (vis.Count > 0) { LockNow(true, vis); return; }
                    List<IntPtr> hid = FindHiddenTargets();
                    if (hid.Count > 0)
                    {
                        busy = true;
                        try
                        {
                            state = LockState.Locked;
                            wakeTargetOnUnlock = false;
                            blurring = false;
                            lastNear = hid[0];
                            foreach (IntPtr h in hid) if (!hidden.Contains(h)) hidden.Add(h);
                            SaveHidden();
                            ShowLockUi(true);
                        }
                        finally { busy = false; }
                    }
                    else if (HasTargetProcess())
                    {
                        busy = true;
                        try
                        {
                            state = LockState.Locked;
                            wakeTargetOnUnlock = true;
                            blurring = false;
                            ShowLockUi(true);
                        }
                        finally { busy = false; }
                    }
                }
                else
                {
                    List<IntPtr> vis = FindTargets();
                    if (vis.Count > 0)
                    {
                        IntPtr fg = Native.GetForegroundWindow();
                        uint fp = 0;
                        if (fg != IntPtr.Zero) Native.GetWindowThreadProcessId(fg, out fp);
                        if (IsTargetPid(fp))
                            LockNow(false, vis);
                        else
                        {
                            if (Native.IsIconic(vis[0])) Native.ShowWindow(vis[0], Native.SW_RESTORE);
                            Native.SetForegroundWindow(vis[0]);
                            blurring = false;
                        }
                    }
                    else
                    {
                        List<IntPtr> hid = FindHiddenTargets();
                        if (hid.Count > 0)
                        {
                            Native.ShowWindow(hid[0], Native.SW_SHOW);
                            if (Native.IsIconic(hid[0])) Native.ShowWindow(hid[0], Native.SW_RESTORE);
                            Native.SetForegroundWindow(hid[0]);
                            blurring = false;
                            noVisibleTicks = 0;
                        }
                        else if (HasTargetProcess())
                        {
                            WakeTargetExe();
                        }
                    }
                }
            }
            else if (id == 2) RequestSettings();
        }

        public void RequestSettings()
        {
            if (settingsOpen || Exiting) return;
            lockForm.BeginInvoke(new MethodInvoker(OpenSettings));
        }

        void OpenSettings()
        {
            if (settingsOpen || Exiting) return;
            settingsOpen = true;
            try
            {
                using (PasswordPromptForm p = new PasswordPromptForm(guard))
                    if (p.ShowDialog() != DialogResult.OK) return;
                using (SettingsForm s = new SettingsForm(Cfg, HotkeyOk))
                {
                    DialogResult r = s.ShowDialog();
                    if (r == DialogResult.OK)
                    {
                        Cfg.Save();
                        if (!isTest) AutoStart.Apply(Cfg.AutoStart);
                        RegisterHotkeys();
                    }
                    else if (r == DialogResult.Abort) ExitApp();
                }
            }
            finally { settingsOpen = false; }
        }

        bool IsTargetPid(uint pid)
        {
            if (pid == 0 || pid == ownPid) return false;
            string n;
            if (!pidNames.TryGetValue(pid, out n))
            {
                try { using (Process p = Process.GetProcessById((int)pid)) n = p.ProcessName; }
                catch { n = ""; }
                pidNames[pid] = n;
            }
            return string.Equals(n, target, StringComparison.OrdinalIgnoreCase);
        }

        bool IsTargetWindow(IntPtr h, bool requireVisible)
        {
            if (requireVisible && !Native.IsWindowVisible(h)) return false;
            uint pid;
            Native.GetWindowThreadProcessId(h, out pid);
            if (!IsTargetPid(pid)) return false;
            if (Native.GetAncestor(h, 2 /*GA_ROOT*/) != h) return false;
            if (Native.GetWindow(h, 4 /*GW_OWNER*/) != IntPtr.Zero) return false;
            if ((Native.GetWindowLong(h, -20) & 0x80 /*WS_EX_TOOLWINDOW*/) != 0) return false;
            if (Native.GetWindowTextLength(h) == 0) return false;
            if (cls != null)
            {
                StringBuilder sb = new StringBuilder(256);
                Native.GetClassName(h, sb, 256);
                if (!string.Equals(sb.ToString(), cls, StringComparison.Ordinal)) return false;
            }
            return true;
        }

        List<IntPtr> FindTargets()
        {
            List<IntPtr> list = new List<IntPtr>();
            Native.EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                if (IsTargetWindow(h, true)) list.Add(h);
                return true;
            }, IntPtr.Zero);
            return list;
        }

        void OnWinEvent(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
        {
            if (idObject != 0 || idChild != 0 || hwnd == IntPtr.Zero || busy || Exiting) return;
            try
            {
                if (evt == 0x8002)
                {
                    if (state == LockState.Unlocked) return;
                    if (!IsTargetWindow(hwnd, true)) return;
                    if (state == LockState.Locked)
                    {
                        busy = true;
                        try { HideTarget(hwnd); SaveHidden(); ShowLockUi(true); }
                        finally { busy = false; }
                    }
                    else LockNow(true, null);
                }
                else Evaluate();
            }
            catch (Exception ex) { Program.Log("winevent: " + ex); }
        }

        void OnTick()
        {
            try
            {
                if (settingsEvt != null && settingsEvt.WaitOne(0)) RequestSettings();
                Evaluate();
            }
            catch (Exception ex) { Program.Log("tick: " + ex); }
        }

        bool HasTargetProcess()
        {
            Process[] ps = Process.GetProcessesByName(target);
            bool any = ps.Length > 0;
            if (any && string.IsNullOrEmpty(cachedTargetExe))
            {
                for (int i = 0; i < ps.Length; i++)
                {
                    try { cachedTargetExe = ps[i].MainModule.FileName; break; }
                    catch { }
                }
            }
            for (int i = 0; i < ps.Length; i++) ps[i].Dispose();
            return any;
        }

        List<IntPtr> FindHiddenTargets()
        {
            List<IntPtr> list = new List<IntPtr>();
            Native.EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                if (!Native.IsWindowVisible(h) && IsTargetWindow(h, false) &&
                    (Native.GetWindowLong(h, -16) & 0x00C00000) != 0)
                    list.Add(h);
                return true;
            }, IntPtr.Zero);
            return list;
        }

        string GetTargetExePath()
        {
            if (!string.IsNullOrEmpty(cachedTargetExe) && File.Exists(cachedTargetExe)) return cachedTargetExe;
            HasTargetProcess();
            if (!string.IsNullOrEmpty(cachedTargetExe) && File.Exists(cachedTargetExe)) return cachedTargetExe;
            if (target.Equals("Antigravity", StringComparison.OrdinalIgnoreCase))
            {
                string def = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\antigravity\Antigravity.exe");
                if (File.Exists(def)) return def;
            }
            return null;
        }

        void WakeTargetExe()
        {
            string exe = GetTargetExePath();
            if (string.IsNullOrEmpty(exe)) return;
            try { Process.Start(exe); }
            catch (Exception ex) { Program.Log("wake: " + ex); }
        }

        void Evaluate()
        {
            if (busy || Exiting) return;
            if ((DateTime.Now - pidCacheTime).TotalSeconds > 60) { pidNames.Clear(); pidCacheTime = DateTime.Now; }
            List<IntPtr> vis = FindTargets();

            if (state == LockState.Armed)
            {
                if (vis.Count > 0) LockNow(true, vis);
                return;
            }

            if (state == LockState.Locked)
            {
                if (vis.Count > 0)
                {
                    busy = true;
                    try { foreach (IntPtr h in vis) HideTarget(h); SaveHidden(); ShowLockUi(true); }
                    finally { busy = false; }
                }
                int before = hidden.Count;
                hidden.RemoveAll(delegate(IntPtr h) { return !Native.IsWindow(h); });
                if (hidden.Count == 0 && !(wakeTargetOnUnlock && HasTargetProcess()))
                {
                    // 目标窗口已消失：根据进程是否还在（托盘 vs 完全退出）决定下次是否先锁
                    wakeTargetOnUnlock = false;
                    lockForm.Hide();
                    bool procAlive = HasTargetProcess();
                    state = ((procAlive && Cfg.LockOnTray) || (!procAlive && Cfg.LockOnStartup)) ? LockState.Armed : LockState.Unlocked;
                }
                if (hidden.Count != before) SaveHidden();
                return;
            }

            // Unlocked
            if (vis.Count == 0)
            {
                blurring = false;
                if (++noVisibleTicks >= 2)
                {
                    bool procAlive = HasTargetProcess();
                    if ((procAlive && Cfg.LockOnTray) || (!procAlive && Cfg.LockOnStartup))
                        state = LockState.Armed;
                }
                return;
            }
            noVisibleTicks = 0;

            if (Cfg.LockOnIdle && Native.IdleMs() >= (uint)Cfg.IdleMinutes * 60000u)
            {
                LockNow(false, vis);
                return;
            }

            if (Cfg.LockOnMinimize)
            {
                bool allIconic = true;
                foreach (IntPtr h in vis) if (!Native.IsIconic(h)) { allIconic = false; break; }
                if (allIconic) { LockNow(false, vis); return; }
            }

            if (Cfg.LockOnBlur)
            {
                IntPtr fg = Native.GetForegroundWindow();
                if (fg == IntPtr.Zero) return;
                uint fp;
                Native.GetWindowThreadProcessId(fg, out fp);
                if (fp == ownPid || IsTargetPid(fp)) blurring = false;
                else
                {
                    if (!blurring) { blurring = true; blurStart = DateTime.Now; }
                    if ((DateTime.Now - blurStart).TotalSeconds >= Cfg.BlurDelaySeconds) LockNow(false, vis);
                }
            }
            else blurring = false;
        }

        void HideTarget(IntPtr h)
        {
            if (!hidden.Contains(h)) hidden.Add(h);
            Native.ShowWindow(h, Native.SW_HIDE);
        }

        void LockNow(bool showUi, List<IntPtr> vis)
        {
            if (Exiting) return;
            if (vis == null) vis = FindTargets();
            hidden.RemoveAll(delegate(IntPtr h) { return !Native.IsWindow(h); });
            if (vis.Count == 0 && hidden.Count == 0) { state = LockState.Armed; return; }
            busy = true;
            try
            {
                state = LockState.Locked;
                blurring = false;
                lastNear = vis.Count > 0 ? vis[0] : hidden[0];
                foreach (IntPtr h in vis) HideTarget(h);
                SaveHidden();
                ShowLockUi(showUi);
            }
            finally { busy = false; }
        }

        void CenterLockForm()
        {
            Screen s;
            try { s = lastNear != IntPtr.Zero ? Screen.FromHandle(lastNear) : Screen.PrimaryScreen; }
            catch { s = Screen.PrimaryScreen; }
            Rectangle wa = s.WorkingArea;
            lockForm.Location = new Point(wa.Left + (wa.Width - lockForm.Width) / 2, wa.Top + (wa.Height - lockForm.Height) / 2);
        }

        void ShowLockUi(bool activate)
        {
            if (!lockForm.Visible) lockForm.ResetInput();
            if (activate)
            {
                lockForm.ActivateOnShow = true;
                if (!lockForm.Visible)
                {
                    lockForm.WindowState = FormWindowState.Normal;
                    CenterLockForm();
                    lockForm.Show();
                }
                else if (lockForm.WindowState == FormWindowState.Minimized)
                {
                    lockForm.WindowState = FormWindowState.Normal;
                }
                lockForm.TopMost = true;
                Native.SetForegroundWindow(lockForm.Handle);
                lockForm.Activate();
                lockForm.FocusPassword();
                lockForm.TopMost = false;
            }
            else if (!lockForm.Visible)
            {
                lockForm.ActivateOnShow = false;
                CenterLockForm();
                lockForm.WindowState = FormWindowState.Minimized;
                lockForm.Show();
            }
        }

        public void UnlockNow()
        {
            busy = true;
            try
            {
                bool needWake = wakeTargetOnUnlock && hidden.Count == 0;
                wakeTargetOnUnlock = false;
                state = LockState.Unlocked;
                blurring = false;
                noVisibleTicks = 0;
                RestoreHidden(true);
                lockForm.Hide();
                if (needWake) WakeTargetExe();
            }
            finally { busy = false; }
        }

        void RestoreHidden(bool activate)
        {
            IntPtr first = IntPtr.Zero;
            foreach (IntPtr h in hidden)
            {
                if (!Native.IsWindow(h)) continue;
                Native.ShowWindow(h, Native.SW_SHOWNA);
                if (Native.IsIconic(h)) Native.ShowWindow(h, Native.SW_RESTORE);
                if (first == IntPtr.Zero) first = h;
            }
            hidden.Clear();
            SaveHidden();
            if (activate && first != IntPtr.Zero) Native.SetForegroundWindow(first);
        }

        public void EmergencyRestore()
        {
            try { RestoreHidden(false); } catch { }
        }

        void SaveHidden()
        {
            try
            {
                if (hidden.Count == 0) { if (File.Exists(hiddenFile)) File.Delete(hiddenFile); return; }
                Directory.CreateDirectory(Cfg.Dir);
                StringBuilder sb = new StringBuilder();
                foreach (IntPtr h in hidden) sb.AppendLine(h.ToInt64().ToString());
                File.WriteAllText(hiddenFile, sb.ToString());
            }
            catch { }
        }

        void LoadHidden()
        {
            try
            {
                if (!File.Exists(hiddenFile)) return;
                foreach (string line in File.ReadAllLines(hiddenFile))
                {
                    long v;
                    if (!long.TryParse(line.Trim(), out v)) continue;
                    IntPtr h = new IntPtr(v);
                    if (!Native.IsWindow(h) || Native.IsWindowVisible(h)) continue;
                    uint pid;
                    Native.GetWindowThreadProcessId(h, out pid);
                    if (IsTargetPid(pid) && !hidden.Contains(h)) hidden.Add(h);
                }
                SaveHidden();
            }
            catch { }
        }

        public void ExitApp()
        {
            if (Exiting) return;
            Exiting = true;
            try { timer.Stop(); } catch { }
            RestoreHidden(true);
            foreach (IntPtr h in hooks) Native.UnhookWinEvent(h);
            hooks.Clear();
            try
            {
                Native.UnregisterHotKey(hk.Handle, 1);
                Native.UnregisterHotKey(hk.Handle, 2);
                hk.DestroyHandle();
            }
            catch { }
            try { lockForm.Close(); } catch { }
            ExitThread();
        }
    }

    // ---------------- 入口 ----------------
    static class Program
    {
        static string logDir;

        public static void Log(string s)
        {
            try
            {
                if (logDir == null) return;
                Directory.CreateDirectory(logDir);
                File.AppendAllText(Path.Combine(logDir, "agylock.log"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + s + Environment.NewLine);
            }
            catch { }
        }

        static string ShortHash(string s)
        {
            using (MD5 md5 = MD5.Create())
            {
                byte[] b = md5.ComputeHash(Encoding.UTF8.GetBytes(s.ToLowerInvariant()));
                return BitConverter.ToString(b, 0, 6).Replace("-", "");
            }
        }

        [STAThread]
        static int Main(string[] args)
        {
            try { Native.SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            string configDir = null, target = "Antigravity", cls = null, preview = null, setPw = null;
            bool wantSettings = false, clsGiven = false, startUnlocked = false;
            List<string> sets = new List<string>();
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i].ToLowerInvariant();
                string next = i + 1 < args.Length ? args[i + 1] : null;
                if (a == "--settings") wantSettings = true;
                else if (a == "--start-unlocked") startUnlocked = true;
                else if (a == "--target" && next != null) { target = next; i++; }
                else if (a == "--class" && next != null) { cls = next; clsGiven = true; i++; }
                else if (a == "--config-dir" && next != null) { configDir = next; i++; }
                else if (a == "--preview-ui" && next != null) { preview = next; i++; }
                else if (a == "--set-password" && next != null) { setPw = next; i++; }
                else if (a == "--set" && next != null) { sets.Add(next); i++; }
            }
            if (!clsGiven && target.Equals("Antigravity", StringComparison.OrdinalIgnoreCase)) cls = "Chrome_WidgetWin_1";
            bool isTest = configDir != null;
            string dir = configDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AgyLock");
            logDir = dir;

            if (preview != null) { Preview.Run(preview); return 0; }

            if (setPw != null || sets.Count > 0)
            {
                Config c = Config.Load(dir);
                if (setPw != null) { c.SetPassword(setPw); c.AutoStart = false; }
                foreach (string kv in sets)
                {
                    int k = kv.IndexOf('=');
                    if (k > 0) c.Set(kv.Substring(0, k), kv.Substring(k + 1));
                }
                c.Save();
                return 0;
            }

            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e) { Log("ui: " + e.Exception); };
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                Log("fatal: " + e.ExceptionObject);
                if (Controller.Instance != null) Controller.Instance.EmergencyRestore();
            };

            string key = ShortHash(dir + "|" + target);
            bool created;
            Mutex mutex = new Mutex(true, "Local\\AgyLock_" + key, out created);
            EventWaitHandle evt = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\AgyLock_Settings_" + key);
            if (!created)
            {
                // 已经在运行：再启动一次就是打开设置
                try { Native.AllowSetForegroundWindow(-1); } catch { }
                evt.Set();
                return 0;
            }

            try
            {
                Config cfg = Config.Load(dir);
                bool justSetUp = false;
                if (!cfg.HasPassword)
                {
                    using (FirstRunForm f = new FirstRunForm(cfg))
                        if (f.ShowDialog() != DialogResult.OK) return 0;
                    cfg.Save();
                    if (!isTest) AutoStart.Apply(cfg.AutoStart);
                    justSetUp = true;
                }
                Controller ctl = new Controller(cfg, target, cls, isTest, evt, wantSettings && !justSetUp, justSetUp || startUnlocked);
                Application.Run(ctl);
            }
            catch (Exception ex)
            {
                Log("main: " + ex);
                if (Controller.Instance != null) Controller.Instance.EmergencyRestore();
            }
            finally
            {
                GC.KeepAlive(mutex);
            }
            return 0;
        }
    }

    static class Preview
    {
        public static void Run(string outDir)
        {
            Directory.CreateDirectory(outDir);
            Config c = new Config();
            c.Dir = outDir;
            PasswordGuard g = new PasswordGuard(c);
            Snap(new FirstRunForm(c), Path.Combine(outDir, "setup.png"));
            Snap(new LockForm(null, g, UI.FindTargetIcon("Antigravity"), "Ctrl + Alt + L"), Path.Combine(outDir, "lock.png"));
            Snap(new SettingsForm(c, true), Path.Combine(outDir, "settings.png"));
            Snap(new PasswordPromptForm(g), Path.Combine(outDir, "prompt.png"));
        }

        static void Snap(Form f, string path)
        {
            f.ShowInTaskbar = false;
            f.TopMost = false;
            f.StartPosition = FormStartPosition.Manual;
            f.Location = new Point(-20000, -20000);
            f.Show();
            Application.DoEvents();
            using (Bitmap bmp = new Bitmap(f.Width, f.Height))
            {
                f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
                bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            }
            f.Close();
            f.Dispose();
        }
    }
}
