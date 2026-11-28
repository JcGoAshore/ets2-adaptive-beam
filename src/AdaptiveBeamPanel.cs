using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace AdaptiveBeamPanel
{
    internal sealed class Panel : Form
    {
        private TextBox _pathBox;
        private Label _status;
        private TrackBar _maxYaw, _smooth;
        private Label _lblMax, _lblSmooth;
        private CheckBox _enabled;
        private CheckBox _dryRun;
        private ComboBox _hotkey, _recalKey;
        private Button _recHot, _recRecal;
        private TextBox _logBox;
        private System.Windows.Forms.Timer _tick;
        private bool _recordingHot, _recordingRecal;
        private string _cfg;
        private NotifyIcon _tray;
        private CheckBox _notifyBox;
        private int _logSeen = -1;

        private static readonly Keys[] Hotkeys =
        {
            Keys.F1, Keys.F2, Keys.F3, Keys.F4, Keys.F5, Keys.F6,
            Keys.F7, Keys.F8, Keys.F9, Keys.F10, Keys.F11, Keys.F12
        };

        public Panel()
        {
            Text = "欧卡2 车灯随动 · 插件设置";
            ClientSize = new Size(600, 560);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            BackColor = Color.FromArgb(32, 34, 40);
            ForeColor = Color.Gainsboro;
            Font = new Font("Microsoft YaHei UI", 9f);
            KeyPreview = true;
            _cfg = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "panel.ini");

            Controls.Add(new Label
            {
                Text = "欧卡2 夜间车灯随动  ·  插件设置",
                Font = new Font("Microsoft YaHei UI", 13f, FontStyle.Bold),
                ForeColor = Color.White,
                Location = new Point(16, 12),
                AutoSize = true
            });

            _status = new Label { Location = new Point(18, 46), Size = new Size(560, 44), ForeColor = Color.FromArgb(150, 200, 255) };
            Controls.Add(_status);

            Controls.Add(new Label { Text = "插件目录", Location = new Point(18, 96), AutoSize = true });
            _pathBox = new TextBox { Location = new Point(100, 92), Size = new Size(390, 24) };
            Controls.Add(_pathBox);
            var browse = new Button { Text = "…", Location = new Point(496, 91), Size = new Size(30, 26) };
            browse.Click += (s, e) =>
            {
                using (var d = new FolderBrowserDialog())
                    if (d.ShowDialog() == DialogResult.OK) { _pathBox.Text = d.SelectedPath; Refresh_(); }
            };
            Controls.Add(browse);
            var auto = new Button { Text = "自动查找", Location = new Point(530, 91), Size = new Size(52, 26) };
            auto.Click += (s, e) => { _pathBox.Text = DetectPluginDir(); Refresh_(); };
            Controls.Add(auto);

            Controls.Add(new Label { Text = "光束最大偏转", Location = new Point(18, 136), AutoSize = true });
            _maxYaw = new TrackBar { Minimum = 0, Maximum = 45, Value = 22, TickFrequency = 5, Location = new Point(120, 128), Width = 300 };
            Controls.Add(_maxYaw);
            _lblMax = new Label { Text = "22°", Location = new Point(430, 136), AutoSize = true, ForeColor = Color.Orange };
            Controls.Add(_lblMax);
            _maxYaw.ValueChanged += (s, e) => _lblMax.Text = _maxYaw.Value + "°";

            Controls.Add(new Label { Text = "跟随平滑", Location = new Point(18, 180), AutoSize = true });
            _smooth = new TrackBar { Minimum = 5, Maximum = 100, Value = 25, TickFrequency = 10, Location = new Point(120, 172), Width = 300 };
            Controls.Add(_smooth);
            _lblSmooth = new Label { Text = "25%", Location = new Point(430, 180), AutoSize = true, ForeColor = Color.Orange };
            Controls.Add(_lblSmooth);
            _smooth.ValueChanged += (s, e) => _lblSmooth.Text = _smooth.Value + "%";

            _enabled = new CheckBox { Text = "启用随动", Location = new Point(18, 222), Size = new Size(120, 24), Checked = true, FlatStyle = FlatStyle.Flat };
            Controls.Add(_enabled);

            _dryRun = new CheckBox
            {
                Text = "只读测试模式（只扫描记录，绝不改内存）",
                Location = new Point(150, 222),
                Size = new Size(300, 24),
                FlatStyle = FlatStyle.Flat,
                ForeColor = Color.FromArgb(255, 200, 120)
            };
            Controls.Add(_dryRun);

            Controls.Add(new Label { Text = "开关热键", Location = new Point(18, 262), AutoSize = true });
            _hotkey = new ComboBox { Location = new Point(120, 258), Width = 90, DropDownStyle = ComboBoxStyle.DropDownList };
            _hotkey.Items.AddRange(Array.ConvertAll(Hotkeys, k => (object)k.ToString()));
            _hotkey.SelectedIndex = 7;
            Controls.Add(_hotkey);
            _recHot = new Button { Text = "按下按键…", Location = new Point(216, 257), Size = new Size(96, 26) };
            _recHot.Click += (s, e) => { _recordingHot = true; _recHot.Text = "请按键…"; };
            Controls.Add(_recHot);

            Controls.Add(new Label { Text = "重标定热键", Location = new Point(330, 262), AutoSize = true });
            _recalKey = new ComboBox { Location = new Point(430, 258), Width = 80, DropDownStyle = ComboBoxStyle.DropDownList };
            _recalKey.Items.AddRange(Array.ConvertAll(Hotkeys, k => (object)k.ToString()));
            _recalKey.SelectedIndex = 8;
            Controls.Add(_recalKey);
            _recRecal = new Button { Text = "录制", Location = new Point(516, 257), Size = new Size(64, 26) };
            _recRecal.Click += (s, e) => { _recordingRecal = true; _recRecal.Text = "…"; };
            Controls.Add(_recRecal);

            var save = new Button { Text = "保存并应用", Location = new Point(18, 300), Size = new Size(130, 34), BackColor = Color.FromArgb(60, 110, 70) };
            save.Click += (s, e) => SaveSettings();
            Controls.Add(save);

            var install = new Button { Text = "安装/更新插件", Location = new Point(156, 300), Size = new Size(130, 34) };
            install.Click += (s, e) => InstallPlugin();
            Controls.Add(install);

            var remove = new Button { Text = "卸载插件", Location = new Point(294, 300), Size = new Size(100, 34) };
            remove.Click += (s, e) => RemovePlugin();
            Controls.Add(remove);

            var open = new Button { Text = "打开目录", Location = new Point(402, 300), Size = new Size(90, 34) };
            open.Click += (s, e) => { try { Process.Start("explorer.exe", _pathBox.Text); } catch { } };
            Controls.Add(open);

            var reload = new Button { Text = "重新标定", Location = new Point(500, 300), Size = new Size(84, 34) };
            reload.Click += (s, e) => Recalibrate();
            Controls.Add(reload);

            Controls.Add(new Label { Text = "插件日志（实时）", Location = new Point(18, 348), AutoSize = true, ForeColor = Color.Gray });

            _notifyBox = new CheckBox
            {
                Text = "弹窗提醒（标定成功 / 开 / 关）",
                Location = new Point(150, 344),
                Size = new Size(260, 24),
                Checked = true,
                FlatStyle = FlatStyle.Flat,
                ForeColor = Color.FromArgb(150, 220, 170)
            };
            Controls.Add(_notifyBox);

            _tray = new NotifyIcon
            {
                Icon = SystemIcons.Application,
                Text = "欧卡2 车灯随动",
                Visible = true
            };
            _tray.DoubleClick += (s, e) => { Show(); WindowState = FormWindowState.Normal; Activate(); };
            _logBox = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Location = new Point(18, 370),
                Size = new Size(566, 176),
                BackColor = Color.FromArgb(20, 22, 26),
                ForeColor = Color.FromArgb(170, 195, 215),
                Font = new Font("Consolas", 8.5f)
            };
            Controls.Add(_logBox);

            _tick = new System.Windows.Forms.Timer { Interval = 1000 };
            _tick.Tick += (s, e) => Refresh_();
            _tick.Start();

            if (!File.Exists(_cfg)) { _pathBox.Text = DetectPluginDir(); }
            LoadSettings();
            Refresh_();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (_recordingHot)
            {
                if (e.KeyCode == Keys.Escape) { _recordingHot = false; _recHot.Text = "按下按键…"; return; }
                SetHotkeyCombo(_hotkey, e.KeyCode);
                _recordingHot = false;
                _recHot.Text = "按下按键…";
                e.Handled = true;
            }
            else if (_recordingRecal)
            {
                if (e.KeyCode == Keys.Escape) { _recordingRecal = false; _recRecal.Text = "录制"; return; }
                SetHotkeyCombo(_recalKey, e.KeyCode);
                _recordingRecal = false;
                _recRecal.Text = "录制";
                e.Handled = true;
            }
        }

        private static void SetHotkeyCombo(ComboBox box, Keys k)
        {
            int idx = Array.IndexOf(Hotkeys, k);
            if (idx >= 0) box.SelectedIndex = idx;
        }

        private string IniPath()
        {
            var d = _pathBox.Text.Trim();
            if (d.Length == 0) return null;
            return Path.Combine(d, "ETS2AdaptiveBeam.ini");
        }

        private string LogPath()
        {
            var d = _pathBox.Text.Trim();
            if (d.Length == 0) return null;
            return Path.Combine(d, "ETS2AdaptiveBeam.log");
        }

        private void Refresh_()
        {
            try
            {
                string d = _pathBox.Text.Trim();
                bool dll = File.Exists(Path.Combine(d, "ETS2AdaptiveBeam.dll"));
                bool game = Process.GetProcessesByName("eurotrucks2").Length > 0;
                _status.Text = string.Format("插件：{0}   游戏：{1}\r\n目录：{2}",
                    dll ? "已安装 ✓" : "未安装 ✗",
                    game ? "运行中" : "未运行",
                    d);
                var lp = LogPath();
                if (lp != null && File.Exists(lp))
                {
                    var lines = File.ReadAllLines(lp);
                    int n = Math.Min(lines.Length, 40);
                    var sb = new StringBuilder();
                    for (int i = lines.Length - n; i < lines.Length; i++) sb.AppendLine(lines[i]);
                    if (_logBox.Text != sb.ToString())
                    {
                        _logBox.Text = sb.ToString();
                        _logBox.SelectionStart = _logBox.TextLength;
                        _logBox.ScrollToCaret();
                    }

                    if (_logSeen < 0 || _logSeen > lines.Length) _logSeen = Math.Max(0, lines.Length - 3);
                    for (int i = _logSeen; i < lines.Length; i++) NotifyIfInteresting(lines[i]);
                    _logSeen = lines.Length;
                }
            }
            catch { }
        }

        private static string DetectPluginDir()
        {
            var roots = new List<string>();
            try
            {
                using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
                {
                    var steamPath = key == null ? null : key.GetValue("SteamPath") as string;
                    if (!string.IsNullOrEmpty(steamPath))
                    {
                        steamPath = steamPath.Replace('/', '\\');
                        roots.Add(steamPath);
                        var vdf = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
                        if (File.Exists(vdf))
                        {
                            foreach (var line in File.ReadAllLines(vdf))
                            {
                                var t = line.Trim();
                                if (t.IndexOf("\"path\"", StringComparison.OrdinalIgnoreCase) < 0) continue;
                                var parts = t.Split('"');
                                if (parts.Length >= 4)
                                {
                                    var p = parts[3].Replace("\\\\", "\\");
                                    if (p.Length > 3) roots.Add(p);
                                }
                            }
                        }
                    }
                }
            }
            catch { }
            roots.Add(@"C:\Program Files (x86)\Steam");
            roots.Add(@"C:\Program Files\Steam");

            foreach (var r in roots)
            {
                var p = Path.Combine(r, @"steamapps\common\Euro Truck Simulator 2\bin\win_x64\plugins");
                try { if (Directory.Exists(p)) return p; } catch { }
            }
            return @"C:\Program Files (x86)\Steam\steamapps\common\Euro Truck Simulator 2\bin\win_x64\plugins";
        }

        private void LoadSettings()
        {
            try
            {
                if (!File.Exists(_cfg)) return;
                foreach (var line in File.ReadAllLines(_cfg))
                {
                    var kv = line.Split('=');
                    if (kv.Length != 2) continue;
                    var k = kv[0].Trim(); var v = kv[1].Trim();
                    switch (k)
                    {
                        case "dir": _pathBox.Text = v; break;
                        case "maxyaw": _maxYaw.Value = Clamp(int.Parse(v), _maxYaw.Minimum, _maxYaw.Maximum); break;
                        case "smooth": _smooth.Value = Clamp(int.Parse(v), _smooth.Minimum, _smooth.Maximum); break;
                        case "enabled": _enabled.Checked = v == "1"; break;
                        case "dryrun": _dryRun.Checked = v == "1"; break;
                        case "hotkey": _hotkey.SelectedIndex = Clamp(int.Parse(v), 0, Hotkeys.Length - 1); break;
                        case "recal": _recalKey.SelectedIndex = Clamp(int.Parse(v), 0, Hotkeys.Length - 1); break;
                    }
                }
            }
            catch { }
        }

        private static int Clamp(int v, int lo, int hi) { return v < lo ? lo : (v > hi ? hi : v); }

        private void SaveSettings()
        {
            try
            {
                File.WriteAllText(_cfg, string.Format("dir={0}\r\nmaxyaw={1}\r\nsmooth={2}\r\nenabled={3}\r\nhotkey={4}\r\nrecal={5}\r\ndryrun={6}\r\n",
                    _pathBox.Text, _maxYaw.Value, _smooth.Value, _enabled.Checked ? "1" : "0",
                    _hotkey.SelectedIndex, _recalKey.SelectedIndex, _dryRun.Checked ? "1" : "0"));

                var ini = IniPath();
                if (ini == null) return;
                var vk = (int)Hotkeys[_hotkey.SelectedIndex];
                var rk = (int)Hotkeys[_recalKey.SelectedIndex];
                File.WriteAllText(ini, string.Format(
                    "[beam]\r\nmaxyaw={0:F1}\r\nsmooth={1:F2}\r\nenabled={2}\r\nhotkey={3}\r\nrecalhotkey={4}\r\ndryrun={5}\r\n",
                    (double)_maxYaw.Value, _smooth.Value / 100.0, _enabled.Checked ? 1 : 0, vk, rk, _dryRun.Checked ? 1 : 0));
                _status.Text = "已保存到：" + ini + "\r\n游戏里立刻生效（插件每秒检查一次配置）";
            }
            catch (Exception ex)
            {
                var detail = string.Format(
                    "[{0}] save failed\r\n  cfg={1}\r\n  dir=[{2}]\r\n  ini={3}\r\n  exists(dir)={4}\r\n  {5}\r\n",
                    DateTime.Now.ToString("HH:mm:ss"), _cfg, _pathBox.Text, IniPath(),
                    Directory.Exists(_pathBox.Text.Trim()), ex);
                try
                {
                    File.AppendAllText(Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "panel-error.log"), detail);
                }
                catch { }
                _status.Text = "保存失败：" + ex.Message + "\r\n（详细信息已写入 panel-error.log）";
            }
        }

        private void Balloon(string title, string text)
        {
            try
            {
                var toast = new ToastForm(title, text);
                toast.Show();
            }
            catch
            {
                try
                {
                    _tray.BalloonTipTitle = title;
                    _tray.BalloonTipText = text;
                    _tray.ShowBalloonTip(3000);
                }
                catch { }
            }
        }

        private void NotifyIfInteresting(string line)
        {
            if (_notifyBox == null || !_notifyBox.Checked) return;
            if (line.IndexOf("calibrate: using", StringComparison.Ordinal) >= 0)
                Balloon("标定成功", "已锁定你的车灯，打方向时光束会跟着转");
            else if (line.IndexOf("toggle: enabled=1", StringComparison.Ordinal) >= 0)
                Balloon("已开启", "车灯随动已开启");
            else if (line.IndexOf("toggle: enabled=0", StringComparison.Ordinal) >= 0)
                Balloon("已关闭", "车灯随动已关闭");
            else if (line.IndexOf("units invalidated", StringComparison.Ordinal) >= 0)
                Balloon("车辆变化", "正在重新标定，请停车等几秒");
            else if (line.IndexOf("recalibration requested", StringComparison.Ordinal) >= 0)
                Balloon("重新标定", "请停车、开近光、别动方向盘");
        }

        private void Recalibrate()
        {
            try
            {
                SaveSettings();
                var ini = IniPath();
                if (ini == null) return;
                var text = File.Exists(ini) ? File.ReadAllText(ini) : "[beam]\r\n";
                if (text.Contains("recalnow="))
                    text = System.Text.RegularExpressions.Regex.Replace(text, "recalnow=\\d+", "recalnow=1");
                else
                    text = text.TrimEnd() + "\r\nrecalnow=1\r\n";
                File.WriteAllText(ini, text);
                _status.Text = "已通知插件重新标定。\r\n请在游戏里：停车、开近光、方向盘别动，等它闪几次灯";
            }
            catch (Exception ex)
            {
                _status.Text = "操作失败：" + ex.Message;
            }
        }

        private static string FindDll(string exeDir)
        {
            var cands = new List<string>
            {
                Path.Combine(exeDir, "ETS2AdaptiveBeam.dll"),
                Path.Combine(exeDir, "plugin", "ETS2AdaptiveBeam.dll"),
                Path.Combine(exeDir, "..", "plugin", "ETS2AdaptiveBeam.dll"),
                Path.Combine(exeDir, "..", "..", "plugin", "ETS2AdaptiveBeam.dll")
            };
            foreach (var c in cands)
            {
                try { if (File.Exists(c)) return Path.GetFullPath(c); } catch { }
            }
            return null;
        }

        private void InstallPlugin()
        {
            try
            {
                var dir = _pathBox.Text.Trim();
                if (!Directory.Exists(dir)) { _status.Text = "插件目录不存在：\r\n" + dir; return; }
                var src = FindDll(Path.GetDirectoryName(Application.ExecutablePath));
                if (src == null)
                {
                    _status.Text = "找不到 ETS2AdaptiveBeam.dll。\r\n请把面板和 DLL 放在一起（或保持在压缩包里的 plugin/panel 目录结构）。";
                    return;
                }
                var target = Path.Combine(dir, "ETS2AdaptiveBeam.dll");
                try
                {
                    File.Copy(src, target, true);
                }
                catch (IOException)
                {
                    _status.Text = "无法写入插件（游戏正在运行会占用 DLL）。\r\n请先完全退出游戏，再点一次。";
                    return;
                }
                _status.Text = "插件已安装/更新：" + src + "\r\n重启游戏后生效。";
                Refresh_();
            }
            catch (Exception ex)
            {
                _status.Text = "安装失败：" + ex.Message + "（可能需要以管理员身份运行本程序）";
            }
        }

        private void RemovePlugin()
        {
            try
            {
                var f = Path.Combine(_pathBox.Text.Trim(), "ETS2AdaptiveBeam.dll");
                if (File.Exists(f)) File.Delete(f);
                _status.Text = "插件已卸载（重启游戏后不再加载）";
                Refresh_();
            }
            catch (Exception ex) { _status.Text = "卸载失败：" + ex.Message; }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            try { if (_tray != null) { _tray.Visible = false; _tray.Dispose(); } } catch { }
            base.OnFormClosing(e);
        }
    }

    internal sealed class ToastForm : Form
    {
        private readonly System.Windows.Forms.Timer _timer;

        public ToastForm(string title, string text)
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(16, 18, 22);
            Opacity = 0.93;

            var scr = Screen.PrimaryScreen.Bounds;
            int w = 460, h = 104;
            Location = new Point(scr.Left + (scr.Width - w) / 2, scr.Top + (int)(scr.Height * 0.76));
            Size = new Size(w, h);

            Controls.Add(new Panel
            {
                Location = new Point(0, 0),
                Size = new Size(6, h),
                BackColor = Color.FromArgb(80, 200, 130)
            });
            Controls.Add(new Label
            {
                Text = title,
                Font = new Font("Microsoft YaHei UI", 12.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(130, 230, 170),
                Location = new Point(18, 10),
                AutoSize = true
            });
            Controls.Add(new Label
            {
                Text = text,
                Font = new Font("Microsoft YaHei UI", 9.5f),
                ForeColor = Color.FromArgb(215, 220, 228),
                Location = new Point(18, 44),
                Size = new Size(w - 34, h - 52)
            });

            _timer = new System.Windows.Forms.Timer { Interval = 2600 };
            _timer.Tick += (s, e) => { _timer.Stop(); Close(); };
            _timer.Start();
            Shown += (s, e) => _timer.Start();
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x08000000;  // WS_EX_NOACTIVATE - never steal focus from the game
                cp.ExStyle |= 0x00000008;  // WS_EX_TOPMOST
                cp.ExStyle |= 0x00000080;  // WS_EX_TOOLWINDOW - no taskbar entry
                return cp;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _timer != null) _timer.Dispose();
            base.Dispose(disposing);
        }
    }

    internal static class Program
    {
        [STAThread]
        public static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Panel());
        }
    }
}