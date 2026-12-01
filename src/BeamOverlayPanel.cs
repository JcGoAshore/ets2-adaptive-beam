// BeamOverlayPanel - in-game overlay settings panel for ETS2AdaptiveBeam.
// Borderless topmost window, summoned with SHIFT+INSERT (global hotkey, works while the
// game has focus). Writes the plugin ini, which the plugin reloads within a second.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace AdaptiveBeamOverlay
{
    internal static class Program
    {
        [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
        [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);

        private const uint MOD_SHIFT = 0x0000;   // F6 alone, no modifier
        private const uint VK_INSERT = 0x75;    // VK_F6
        private const int HOTKEY_ID = 0xBEEF;

        internal static string ExeDir
        {
            get { return Path.GetDirectoryName(Application.ExecutablePath); }
        }

        // exit as soon as the game process disappears, otherwise Steam keeps showing
        // the game as running because we were started as its child process
        private static void WatchGameProcess(int pid)
        {
            var t = new System.Threading.Thread(() =>
            {
                try
                {
                    var h = System.Diagnostics.Process.GetProcessById(pid).Handle;
                    var p = System.Diagnostics.Process.GetProcessById(pid);
                    p.WaitForExit();
                }
                catch { }
                Environment.Exit(0);
            });
            t.IsBackground = true;
            t.Start();
        }

        [STAThread]
        public static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var argv = Environment.GetCommandLineArgs();
            bool hidden = Array.IndexOf(argv, "--hidden") >= 0;
            int gamePid = 0;
            int pi = Array.IndexOf(argv, "--pid");
            if (pi >= 0 && pi + 1 < argv.Length) int.TryParse(argv[pi + 1], out gamePid);
            if (gamePid > 0) WatchGameProcess(gamePid);
            Application.Run(new OverlayForm(hidden));
        }

        internal static bool Hotkey(IntPtr h, bool on)
        {
            if (on) return RegisterHotKey(h, HOTKEY_ID, MOD_SHIFT, VK_INSERT);
            return UnregisterHotKey(h, HOTKEY_ID);
        }
    }

    internal class OverlayForm : Form
    {
        private const int WM_HOTKEY = 0x0312;

        // colours
        private static readonly Color Bg = Color.FromArgb(18, 20, 24);
        private static readonly Color Bg2 = Color.FromArgb(26, 29, 35);
        private static readonly Color Fg = Color.FromArgb(226, 232, 240);
        private static readonly Color Dim = Color.FromArgb(140, 150, 165);
        private static readonly Color Accent = Color.FromArgb(70, 200, 160);

        private readonly string _ini;
        private readonly string _log;
        private readonly string _cfg;

        private TrackBar _yaw, _smooth;
        private Label _lblYaw, _lblSmooth, _status, _hint;
        private CheckBox _enabled;
        private int _dragX, _dragY;
        private bool _dragging;

        public OverlayForm(bool startHidden)
        {
            _ini = FindIni();
            _log = Path.ChangeExtension(_ini, ".log");
            _cfg = Path.Combine(Program.ExeDir, "overlay.ini");

            Text = "ETS2 Adaptive Beam";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Bg;
            ClientSize = new Size(520, 300);
            DoubleBuffered = true;
            Font = new Font("Microsoft YaHei UI", 9f);

            LoadPosition();
            BuildUi();
            LoadValues();

            if (startHidden) { Opacity = 0; ShowInTaskbar = false; }
            var timer = new Timer { Interval = 700 };
            timer.Tick += (s, e) => RefreshStatus();
            timer.Start();
            if (startHidden) BeginInvoke(new Action(() => { Opacity = 1; Hide(); }));
        }

        // ---------------------------------------------------------------- ui

        private void BuildUi()
        {
            var title = new Label
            {
                Text = "车灯随动  ·  设置",
                ForeColor = Fg,
                Font = new Font("Microsoft YaHei UI", 11f, FontStyle.Bold),
                Location = new Point(20, 16),
                AutoSize = true
            };
            Controls.Add(title);

            var close = new Label
            {
                Text = "✕",
                ForeColor = Dim,
                Font = new Font("Segoe UI", 12f),
                Location = new Point(ClientSize.Width - 40, 12),
                Size = new Size(30, 30),
                TextAlign = ContentAlignment.MiddleCenter,
                Cursor = Cursors.Hand
            };
            close.Click += (s, e) => HideOverlay();
            close.MouseEnter += (s, e) => close.ForeColor = Color.FromArgb(235, 110, 110);
            close.MouseLeave += (s, e) => close.ForeColor = Dim;
            Controls.Add(close);

            title.MouseDown += DragStart;
            title.MouseMove += DragMove;
            title.MouseUp += (s, e) => _dragging = false;

            // yaw
            Controls.Add(new Label { Text = "偏转幅度", ForeColor = Dim, Location = new Point(20, 66), AutoSize = true });
            _lblYaw = new Label { Text = "22.0°", ForeColor = Accent, Location = new Point(420, 66), AutoSize = true };
            Controls.Add(_lblYaw);
            _yaw = new TrackBar
            {
                Minimum = 0, Maximum = 40, TickFrequency = 5, LargeChange = 5,
                Location = new Point(16, 86), Width = 430, Height = 34,
                BackColor = Bg
            };
            _yaw.ValueChanged += (s, e) => { _lblYaw.Text = (_yaw.Value / 1.0).ToString("F0") + "°"; SaveValues(); };
            Controls.Add(_yaw);

            // smooth
            Controls.Add(new Label { Text = "平滑", ForeColor = Dim, Location = new Point(20, 130), AutoSize = true });
            _lblSmooth = new Label { Text = "0.25", ForeColor = Accent, Location = new Point(420, 130), AutoSize = true };
            Controls.Add(_lblSmooth);
            _smooth = new TrackBar
            {
                Minimum = 5, Maximum = 100, TickFrequency = 10, LargeChange = 10,
                Location = new Point(16, 150), Width = 430, Height = 34,
                BackColor = Bg
            };
            _smooth.ValueChanged += (s, e) => { _lblSmooth.Text = (_smooth.Value / 100.0).ToString("F2"); SaveValues(); };
            Controls.Add(_smooth);

            // enabled + rescan
            _enabled = new CheckBox
            {
                Text = "启用随动",
                ForeColor = Fg,
                Location = new Point(20, 200),
                Size = new Size(120, 26),
                FlatStyle = FlatStyle.Flat
            };
            _enabled.CheckedChanged += (s, e) => SaveValues();
            Controls.Add(_enabled);

            var rescan = MakeButton("重新扫描", new Point(150, 198), 110, 30);
            rescan.Click += (s, e) => RequestRescan();
            Controls.Add(rescan);

            var reset = MakeButton("恢复默认", new Point(270, 198), 110, 30);
            reset.Click += (s, e) =>
            {
                _yaw.Value = 22; _smooth.Value = 25; _enabled.Checked = true;
                SaveValues();
            };
            Controls.Add(reset);

            _status = new Label
            {
                Text = "状态：读取中…",
                ForeColor = Dim,
                Location = new Point(20, 246),
                Size = new Size(480, 22)
            };
            Controls.Add(_status);

            _hint = new Label
            {
                Text = "F6 隐藏  ·  拖动标题移动",
                ForeColor = Color.FromArgb(105, 115, 130),
                Location = new Point(20, 270),
                Size = new Size(480, 20)
            };
            Controls.Add(_hint);
        }

        private Button MakeButton(string text, Point p, int w, int h)
        {
            var b = new Button
            {
                Text = text,
                Location = p,
                Size = new Size(w, h),
                FlatStyle = FlatStyle.Flat,
                BackColor = Bg2,
                ForeColor = Fg
            };
            b.FlatAppearance.BorderColor = Color.FromArgb(60, 66, 78);
            return b;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var p = new Pen(Color.FromArgb(52, 58, 70)))
                e.Graphics.DrawRectangle(p, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
            using (var b = new SolidBrush(Accent))
                e.Graphics.FillRectangle(b, 0, 0, ClientSize.Width, 3);
            using (var p = new Pen(Color.FromArgb(40, 45, 55)))
                e.Graphics.DrawLine(p, 20, 44, ClientSize.Width - 20, 44);
        }

        // ---------------------------------------------------------------- behaviour

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Program.Hotkey(Handle, true);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            Program.Hotkey(Handle, false);
            base.OnFormClosing(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312 && m.WParam.ToInt32() == 0xBEEF)
            {
                Toggle();
                return;
            }
            base.WndProc(ref m);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { HideOverlay(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private bool _visible;

        private void Toggle()
        {
            if (_visible) HideOverlay();
            else ShowOverlay();
        }

        private void ShowOverlay()
        {
            _visible = true;
            Show();
            TopMost = true;
            BringToFront();
            Activate();
            Cursor.Show();
            RefreshStatus();
        }

        private void HideOverlay()
        {
            _visible = false;
            SavePosition();
            Hide();
        }

        private void DragStart(object s, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            _dragging = true;
            _dragX = Cursor.Position.X - Left;
            _dragY = Cursor.Position.Y - Top;
        }

        private void DragMove(object s, MouseEventArgs e)
        {
            if (!_dragging) return;
            Left = Cursor.Position.X - _dragX;
            Top = Cursor.Position.Y - _dragY;
        }

        // ---------------------------------------------------------------- files

        private static string FindIni()
        {
            var dirs = new List<string>();
            var self = Program.ExeDir;
            dirs.Add(self);
            dirs.Add(Path.Combine(self, "plugin"));
            dirs.Add(Path.GetFullPath(Path.Combine(self, "..", "plugin")));
            try
            {
                using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                    @"SOFTWARE\WOW6432Node\Valve\Steam"))
                {
                    var steam = k != null ? k.GetValue("InstallPath") as string : null;
                    if (!string.IsNullOrEmpty(steam))
                    {
                        var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
                        if (File.Exists(vdf))
                        {
                            foreach (var line in File.ReadAllLines(vdf))
                            {
                                var m = Regex.Match(line, "\"path\"\\s+\"(.+?)\"");
                                if (!m.Success) continue;
                                dirs.Add(Path.Combine(m.Groups[1].Value.Replace(@"\\", @"\"),
                                    @"steamapps\common\Euro Truck Simulator 2\bin\win_x64\plugins"));
                            }
                        }
                    }
                }
            }
            catch { }
            foreach (var d in dirs)
            {
                try
                {
                    var p = Path.Combine(d, "ETS2AdaptiveBeam.ini");
                    if (File.Exists(p)) return p;
                }
                catch { }
            }
            return Path.Combine(self, "ETS2AdaptiveBeam.ini");
        }

        private void LoadValues()
        {
            try
            {
                if (File.Exists(_cfg))
                {
                    foreach (var line in File.ReadAllLines(_cfg))
                    {
                        var kv = line.Split('=');
                        if (kv.Length != 2) continue;
                        int v;
                        if (!int.TryParse(kv[1].Trim(), out v)) continue;
                        if (kv[0].Trim() == "yaw") _yaw.Value = Math.Max(0, Math.Min(_yaw.Maximum, v));
                        if (kv[0].Trim() == "smooth") _smooth.Value = Math.Max(_smooth.Minimum, Math.Min(_smooth.Maximum, v));
                        if (kv[0].Trim() == "enabled") _enabled.Checked = v != 0;
                    }
                    return;
                }
            }
            catch { }
            // first run: take the values from the plugin ini
            try
            {
                if (!File.Exists(_ini)) return;
                foreach (var line in File.ReadAllLines(_ini))
                {
                    var kv = line.Split('=');
                    if (kv.Length < 2) continue;
                    string k = kv[0].Trim(), val = kv[1].Split(';')[0].Trim();
                    double d;
                    if (!double.TryParse(val, System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out d)) continue;
                    if (k == "maxyaw") _yaw.Value = (int)Math.Round(Math.Max(0, Math.Min(40, d)));
                    if (k == "smooth") _smooth.Value = (int)Math.Round(Math.Max(5, Math.Min(100, d * 100)));
                    if (k == "enabled") _enabled.Checked = d != 0;
                }
            }
            catch { }
        }

        private void SaveValues()
        {
            try
            {
                File.WriteAllText(_cfg,
                    "yaw=" + _yaw.Value + "\r\nsmooth=" + _smooth.Value + "\r\nenabled=" +
                    (_enabled.Checked ? 1 : 0) + "\r\n");
            }
            catch { }
            WriteIni();
        }

        private void WriteIni()
        {
            try
            {
                if (!File.Exists(_ini)) return;
                var lines = new List<string>(File.ReadAllLines(_ini));
                SetKey(lines, "maxyaw", (_yaw.Value).ToString(System.Globalization.CultureInfo.InvariantCulture));
                SetKey(lines, "smooth", (_smooth.Value / 100.0).ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
                SetKey(lines, "enabled", _enabled.Checked ? "1" : "0");
                File.WriteAllLines(_ini, lines.ToArray());
            }
            catch { }
        }

        private void RequestRescan()
        {
            try
            {
                if (!File.Exists(_ini)) return;
                var lines = new List<string>(File.ReadAllLines(_ini));
                SetKey(lines, "recalnow", "1");
                File.WriteAllLines(_ini, lines.ToArray());
                _status.Text = "状态：已请求重新扫描…";
            }
            catch { }
        }

        private static void SetKey(List<string> lines, string key, string value)
        {
            bool found = false;
            for (int i = 0; i < lines.Count; i++)
            {
                var t = lines[i].TrimStart();
                if (!t.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase)) continue;
                lines[i] = key + "=" + value;
                found = true;
                break;
            }
            if (!found) lines.Add(key + "=" + value);
        }

        private void RefreshStatus()
        {
            try
            {
                if (!File.Exists(_log)) { _status.Text = "状态：找不到插件日志（插件未加载？）"; return; }
                var text = ReadTail(_log, 4000);
                var scans = Regex.Matches(text, @"scan: (\d+) records -> (\d+) light runs");
                var idle = text.Contains("lights off");
                if (scans.Count > 0)
                {
                    var m = scans[scans.Count - 1];
                    int recs = int.Parse(m.Groups[1].Value), runs = int.Parse(m.Groups[2].Value);
                    _status.Text = "状态：已找到 " + runs + " 组车灯（记录 " + recs + "）" +
                                   (idle ? "  ·  灯未开" : "  ·  跟随中");
                    _status.ForeColor = runs > 0 ? Accent : Color.FromArgb(220, 160, 90);
                }
                else
                {
                    _status.Text = "状态：等待插件扫描…（进车后开灯）";
                    _status.ForeColor = Dim;
                }
            }
            catch { }
        }

        private static string ReadTail(string path, int bytes)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                if (fs.Length > bytes) fs.Seek(-bytes, SeekOrigin.End);
                using (var sr = new StreamReader(fs)) return sr.ReadToEnd();
            }
        }

        // ---------------------------------------------------------------- position

        private string PosFile { get { return Path.Combine(Program.ExeDir, "overlay.pos"); } }

        private void LoadPosition()
        {
            try
            {
                if (File.Exists(PosFile))
                {
                    var p = File.ReadAllText(PosFile).Split(',');
                    Location = new Point(int.Parse(p[0]), int.Parse(p[1]));
                    return;
                }
            }
            catch { }
            var scr = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(scr.Left + (scr.Width - ClientSize.Width) / 2,
                                 scr.Top + (scr.Height - ClientSize.Height) / 2);
        }

        private void SavePosition()
        {
            try { File.WriteAllText(PosFile, Left + "," + Top); } catch { }
        }
    }
}