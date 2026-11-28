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
        private bool _sawGame;
        private int _gameGoneTicks;
        private DateTime _lastFailToast = DateTime.MinValue;
        private ComboBox _overlayKey;
        private Button _recOverlay;
        private Label _overlayHint;
        private bool _recordingOverlay;
        private volatile bool _showRequested;
        private bool _trayOnly;

        // F1-F12 plus a few keys that ETS2 leaves alone
        private static readonly Keys[] OverlayKeys =
        {
            Keys.F1, Keys.F2, Keys.F3, Keys.F4, Keys.F5, Keys.F6,
            Keys.F7, Keys.F8, Keys.F9, Keys.F10, Keys.F11, Keys.F12,
            Keys.Insert, Keys.Pause, Keys.Scroll
        };

        private void UpdateOverlayHint()
        {
            try
            {
                string name = _overlayKey.Text;
                if (_overlayHint != null) _overlayHint.Text = "游戏里按 " + name + " 呼出/隐藏（Esc 也能关）";
                if (_overlayBar != null) _overlayBar.Text = name + " 隐藏  ·  Esc 隐藏";
            }
            catch { }
        }

        private static readonly Keys[] Hotkeys =
        {
            Keys.F1, Keys.F2, Keys.F3, Keys.F4, Keys.F5, Keys.F6,
            Keys.F7, Keys.F8, Keys.F9, Keys.F10, Keys.F11, Keys.F12
        };

        public Panel(bool startOverlay, bool trayOnly, System.Threading.EventWaitHandle showEvent)
        {
            AdaptiveBeamPanel.Program.LogStart("ctor start overlay=" + startOverlay);
            Text = "欧卡2 车灯随动 · 插件设置  v1.1.0";
            ClientSize = new Size(600, 620);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            BackColor = Color.FromArgb(32, 34, 40);
            ForeColor = Color.Gainsboro;
            Font = new Font("Microsoft YaHei UI", 9f);
            KeyPreview = true;
            _cfg = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "panel.ini");

            Controls.Add(new Label
            {
                Text = "欧卡2 夜间车灯随动  ·  插件设置  v1.1.0",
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

            Controls.Add(new Label { Text = "插件日志（实时）", Location = new Point(18, 404), AutoSize = true, ForeColor = Color.Gray });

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

            var testToast = new Button
            {
                Text = "测试弹窗",
                Location = new Point(420, 342),
                Size = new Size(96, 26)
            };
            testToast.Click += (s, e) => Balloon("测试弹窗", "如果你能看到这个浮层，说明提醒功能正常（游戏里也会这样显示）");
            Controls.Add(testToast);

            var steerCal = new Button
            {
                Text = "转向校准",
                Location = new Point(18, 342),
                Size = new Size(120, 26),
                BackColor = Color.FromArgb(50, 70, 100)
            };
            steerCal.Click += (s, e) => CalibrateSteering();
            Controls.Add(steerCal);

            Controls.Add(new Label { Text = "浮层热键", Location = new Point(18, 378), AutoSize = true });
            _overlayKey = new ComboBox
            {
                Location = new Point(100, 374),
                Width = 96,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            _overlayKey.Items.AddRange(Array.ConvertAll(OverlayKeys, k => (object)k.ToString()));
            _overlayKey.SelectedIndex = 5;   // F6 by default
            _overlayKey.SelectedIndexChanged += (s, e) => { SaveSettings(); UpdateOverlayHint(); };
            Controls.Add(_overlayKey);

            _recOverlay = new Button { Text = "按下按键…", Location = new Point(204, 373), Size = new Size(96, 26) };
            _recOverlay.Click += (s, e) => { _recordingOverlay = true; _recOverlay.Text = "请按键…"; };
            Controls.Add(_recOverlay);

            _overlayHint = new Label
            {
                Text = "游戏里按它呼出/隐藏设置层（Esc 也能关）",
                Location = new Point(310, 378),
                Size = new Size(280, 20),
                ForeColor = Color.FromArgb(150, 160, 175)
            };
            Controls.Add(_overlayHint);

            _tray = new NotifyIcon
            {
                Icon = SystemIcons.Application,
                Text = "欧卡2 车灯随动",
                Visible = true
            };
            _tray.DoubleClick += (s, e) => { Show(); WindowState = FormWindowState.Normal; Activate(); };
            var trayMenu = new ContextMenuStrip();
            trayMenu.Items.Add("显示设置面板", null, (s, e) => { Show(); WindowState = FormWindowState.Normal; Activate(); });
            trayMenu.Items.Add("退出", null, (s, e) => Close());
            _tray.ContextMenuStrip = trayMenu;
            _logBox = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Location = new Point(18, 426),
                Size = new Size(566, 170),
                BackColor = Color.FromArgb(20, 22, 26),
                ForeColor = Color.FromArgb(170, 195, 215),
                Font = new Font("Consolas", 8.5f)
            };
            Controls.Add(_logBox);

            _tick = new System.Windows.Forms.Timer { Interval = 200 };
            _tick.Tick += (s, e) =>
            {
                if (_showRequested) { _showRequested = false; ToggleOverlay(); }
                if (++_tick2 % 5 == 0) Refresh_();
            };
            _tick.Start();

            if (!File.Exists(_cfg)) { _pathBox.Text = DetectPluginDir(); }
            LoadSettings();
            RegisterPanelPath();
            Refresh_();

            AdaptiveBeamPanel.Program.LogStart("ctor end");
            if (trayOnly)
            {
                _trayOnly = true;
                ShowInTaskbar = false;
                Program.LogStart("tray-only mode: staying hidden");
            }
            if (startOverlay)
            {
                AdaptiveBeamPanel.Program.LogStart("startOverlay -> ToggleOverlay");
                _overlay = false;
                ToggleOverlay();
            }
            if (showEvent != null)
            {
                var th = new System.Threading.Thread(() =>
                {
                    while (true)
                    {
                        try
                        {
                            showEvent.WaitOne();
                            _showRequested = true;   // the UI timer picks this up
                        }
                        catch { break; }
                    }
                });
                th.IsBackground = true;
                th.Start();
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (_trayOnly) { Hide(); Program.LogStart("hidden after shown"); }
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
            else if (_recordingOverlay)
            {
                if (e.KeyCode == Keys.Escape) { _recordingOverlay = false; _recOverlay.Text = "按下按键…"; return; }
                SetHotkeyCombo(_overlayKey, e.KeyCode);
                _recordingOverlay = false;
                _recOverlay.Text = "按下按键…";
                UpdateOverlayHint();
                SaveSettings();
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

        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern IntPtr OpenFileMappingW(uint access, bool inherit, string name);

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr h);

        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr MapViewOfFile(IntPtr h, uint access, uint offHigh, uint offLow, UIntPtr bytes);

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern bool UnmapViewOfFile(IntPtr p);

        private void CalibrateSteering()
        {
            _status.Text = "转向校准：请把方向盘向左打满保持几秒，再向右打满保持几秒…（共 12 秒）";
            Balloon("转向校准开始", "现在：方向盘向左打满 4 秒 → 再向右打满 4 秒");
            var t = new System.Threading.Thread(DoSteerCalibration) { IsBackground = true };
            t.Start();
        }

        private void SaveSteerOffset(int offset)
        {
            try
            {
                var ini = IniPath();
                if (ini == null || !File.Exists(ini)) return;
                var lines = new List<string>(File.ReadAllLines(ini));
                lines.RemoveAll(l => l.TrimStart().StartsWith("steer_offset=", StringComparison.OrdinalIgnoreCase));
                lines.Add("steer_offset=" + offset);
                File.WriteAllLines(ini, lines.ToArray());
            }
            catch { }
        }

        private void DoSteerCalibration()
        {
            IntPtr h = IntPtr.Zero, view = IntPtr.Zero;
            string result = "转向校准失败";
            int found = -1;
            try
            {
                h = OpenFileMappingW(0x0004, false, "SCSTelemetry");
                if (h == IntPtr.Zero) result = "打不开 SCSTelemetry（游戏没运行 / 没装 scs-telemetry）";
                else
                {
                    view = MapViewOfFile(h, 0x0004, 0, 0, new UIntPtr(16384));
                    if (view == IntPtr.Zero) result = "映射共享内存失败";
                    else
                    {
                        const int n = 16384 / 4;
                        var min = new float[n];
                        var max = new float[n];
                        for (int i = 0; i < n; i++) { min[i] = float.MaxValue; max[i] = float.MinValue; }
                        var buf = new byte[16384];
                        var sw = Stopwatch.StartNew();
                        while (sw.ElapsedMilliseconds < 12000)
                        {
                            System.Runtime.InteropServices.Marshal.Copy(view, buf, 0, 16384);
                            for (int i = 0; i < n; i++)
                            {
                                float v = BitConverter.ToSingle(buf, i * 4);
                                if (float.IsNaN(v) || float.IsInfinity(v)) continue;
                                if (v < min[i]) min[i] = v;
                                if (v > max[i]) max[i] = v;
                            }
                            System.Threading.Thread.Sleep(120);
                        }
                        double best = 0;
                        for (int i = 0; i < n; i++)
                        {
                            if (max[i] > 1.7f || min[i] < -1.7f) continue;      // steering is normalised to +-1
                            if (max[i] < 0.75f || min[i] > -0.75f) continue;    // must reach both extremes
                            double score = Math.Min(1.0f, Math.Abs(max[i])) * Math.Min(1.0f, Math.Abs(min[i]));
                            if (score > best) { best = score; found = i * 4; }
                        }
                        result = found >= 0
                            ? string.Format("转向字段已找到：0x{0:X}（{1:F2} ~ {2:F2}）", found, min[found / 4], max[found / 4])
                            : "没找到转向字段：请确认游戏里能左右打满，且 scs-telemetry 插件在运行";
                    }
                }
            }
            catch (Exception ex) { result = "转向校准出错：" + ex.Message; }
            finally
            {
                if (view != IntPtr.Zero) UnmapViewOfFile(view);
                if (h != IntPtr.Zero) CloseHandle(h);
            }

            try
            {
                BeginInvoke(new Action(() =>
                {
                    _status.Text = result;
                    if (found >= 0)
                    {
                        SaveSteerOffset(found);
                        Balloon("转向校准完成", "已保存偏移 0x" + found.ToString("X") + "，插件 1 秒内生效");
                    }
                    else Balloon("转向校准失败", result);
                }));
            }
            catch { }
        }

        // The game may run elevated, in which case a non-elevated process cannot always
        // enumerate it. Fall back to the telemetry mapping and the plugin log.
        private string GameStatus(out bool running)
        {
            running = false;
            try
            {
                if (Process.GetProcessesByName("eurotrucks2").Length > 0) { running = true; return "运行中"; }
            }
            catch { }

            try
            {
                var h = OpenFileMappingW(0x0004, false, "SCSTelemetry");
                if (h != IntPtr.Zero) { CloseHandle(h); running = true; return "运行中（遥测）"; }
            }
            catch { }

            try
            {
                var lp = LogPath();
                if (lp != null && File.Exists(lp) && (DateTime.Now - File.GetLastWriteTime(lp)).TotalSeconds < 60)
                {
                    running = true;
                    return "运行中（日志）";
                }
            }
            catch { }
            return "未运行";
        }

        private void Refresh_()
        {
            try
            {
                string d = _pathBox.Text.Trim();
                bool dll = File.Exists(Path.Combine(d, "ETS2AdaptiveBeam.dll"));
                bool running;
                string gameText = GameStatus(out running);
                if (running)
                {
                    _sawGame = true;
                    _gameGoneTicks = 0;
                }
                else if (_sawGame)
                {
                    // the game we were attached to has gone away -> close the panel with it
                    _gameGoneTicks++;
                    if (_gameGoneTicks >= 8)
                    {
                        Close();
                        return;
                    }
                }
                _status.Text = string.Format("插件：{0}   游戏：{1}\r\n目录：{2}",
                    dll ? "已安装 ✓" : "未安装 ✗",
                    gameText,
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
                        case "overlaykey": _overlayKey.SelectedIndex = Clamp(int.Parse(v), 0, OverlayKeys.Length - 1); break;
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
                File.WriteAllText(_cfg, string.Format("dir={0}\r\nmaxyaw={1}\r\nsmooth={2}\r\nenabled={3}\r\nhotkey={4}\r\nrecal={5}\r\ndryrun={6}\r\noverlaykey={7}\r\n",
                    _pathBox.Text, _maxYaw.Value, _smooth.Value, _enabled.Checked ? "1" : "0",
                    _hotkey.SelectedIndex, _recalKey.SelectedIndex, _dryRun.Checked ? "1" : "0", _overlayKey.SelectedIndex));

                var ini = IniPath();
                if (ini == null) return;
                var vk = (int)Hotkeys[_hotkey.SelectedIndex];
                var rk = (int)Hotkeys[_recalKey.SelectedIndex];
                File.WriteAllText(ini, string.Format(
                    "[beam]\r\nmaxyaw={0:F1}\r\nsmooth={1:F2}\r\nenabled={2}\r\nhotkey={3}\r\nrecalhotkey={4}\r\ndryrun={5}\r\npanel={6}\r\npanelkey={7}\r\n",
                    (double)_maxYaw.Value, _smooth.Value / 100.0, _enabled.Checked ? 1 : 0, vk, rk, _dryRun.Checked ? 1 : 0,
                    Application.ExecutablePath,
                    (int)OverlayKeys[Math.Max(0, Math.Min(OverlayKeys.Length - 1, _overlayKey.SelectedIndex))]));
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

            if (line.IndexOf("NOTIFY:", StringComparison.Ordinal) >= 0)
            {
                int i = line.IndexOf("NOTIFY:", StringComparison.Ordinal) + 7;
                string msg = line.Substring(i).Trim();
                if (msg.Length > 0) Balloon("提示", msg);
                return;
            }
            if (line.IndexOf("ready: enabled=1", StringComparison.Ordinal) >= 0)
                Balloon("随动已启用", "插件已就绪。建议把【近光+远光+射灯】全部打开后按 F9 标定一次，这样各组灯都能独立跟随。");
            else if (line.IndexOf("ready: enabled=0", StringComparison.Ordinal) >= 0)
                Balloon("随动处于关闭状态", "请在面板勾选「启用随动」或按 F8 打开");
            else if (line.IndexOf("calibrate: using", StringComparison.Ordinal) >= 0)
            {
                _lastFailToast = DateTime.MinValue;
                Balloon("标定成功", "已锁定你的车灯。近光/远光/射灯之后可各自开关、独立跟随；还有哪组没识别到，就把那组灯打开后按 F9 补上。");
            }
            else if (line.IndexOf("toggle: enabled=1", StringComparison.Ordinal) >= 0)
                Balloon("已开启", "车灯随动已开启");
            else if (line.IndexOf("toggle: enabled=0", StringComparison.Ordinal) >= 0)
                Balloon("已关闭", "车灯随动已关闭");
            else if (line.IndexOf("units invalidated", StringComparison.Ordinal) >= 0)
                Balloon("车辆变化", "正在重新标定，请停车等几秒");
            else if (line.IndexOf("recalibration requested", StringComparison.Ordinal) >= 0)
                Balloon("重新标定", "请停车、把要用的灯（近光/远光/射灯）打开、别动方向盘，等 15~20 秒");
            else if (line.IndexOf("nothing stands out", StringComparison.Ordinal) >= 0)
                FailToast("标定失败：没找到你的车灯",
                    "请确认：①在驾驶状态 ②把近光+远光+射灯全部打开 ③停车、方向盘别动。10 秒后自动重试，也可按 F9 立即重标。");
            else if (line.IndexOf("scene is moving", StringComparison.Ordinal) >= 0)
                FailToast("标定暂停：画面在动",
                    "雨滴/车流让画面一直在变。请停稳、别动方向盘，它会自己重试。");
            else if (line.IndexOf("too unstable", StringComparison.Ordinal) >= 0)
                FailToast("标定失败：画面不稳", "请把车停稳再等一会儿。");
            else if (line.IndexOf("calibrate: 0 groups", StringComparison.Ordinal) >= 0)
                FailToast("还没进入驾驶状态", "上车后会自动开始标定。");
        }

        private void FailToast(string title, string text)
        {
            if ((DateTime.Now - _lastFailToast).TotalSeconds < 45) return;   // no spam
            _lastFailToast = DateTime.Now;
            Balloon(title, text);
        }

        private void RegisterPanelPath()
        {
            try
            {
                var ini = IniPath();
                if (ini == null || !File.Exists(ini)) return;
                var lines = new List<string>(File.ReadAllLines(ini));
                lines.RemoveAll(l => l.TrimStart().StartsWith("panel=", StringComparison.OrdinalIgnoreCase));
                lines.Add("panel=" + Application.ExecutablePath);
                File.WriteAllLines(ini, lines.ToArray());
            }
            catch { }
        }

        private int _tick2;
        private bool _overlay;
        private Label _overlayBar;

        private void ToggleOverlay()
        {
            AdaptiveBeamPanel.Program.LogStart("ToggleOverlay _overlay=" + _overlay);
            if (!_overlay)
            {
                _overlay = true;
                ShowInTaskbar = false;
                FormBorderStyle = FormBorderStyle.None;
                MaximizeBox = false;
                MinimizeBox = false;
                TopMost = true;
                var scr = Screen.PrimaryScreen.Bounds;
                Location = new Point(scr.Left + (scr.Width - Width) / 2, scr.Top + (scr.Height - Height) / 2 - 40);
                BackColor = Color.FromArgb(24, 26, 31);
                if (_overlayBar == null)
                {
                    _overlayBar = new Label
                    {
                        Text = (_overlayKey != null && _overlayKey.SelectedIndex >= 0 ? _overlayKey.Text : "F6") + " 隐藏  ·  Esc 隐藏",
                        ForeColor = Color.FromArgb(150, 160, 175),
                        Location = new Point(18, 8),
                        AutoSize = true
                    };
                    Controls.Add(_overlayBar);
                    _overlayBar.BringToFront();
                }
                _overlayBar.Visible = true;
                Show();
                BringToFront();
                Activate();
            }
            else
            {
                _overlay = false;
                if (_overlayBar != null) _overlayBar.Visible = false;
                Hide();
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (_overlayKey != null && _overlayKey.SelectedIndex >= 0 &&
                keyData == OverlayKeys[Math.Max(0, Math.Min(OverlayKeys.Length - 1, _overlayKey.SelectedIndex))])
            {
                ToggleOverlay();
                return true;
            }
            if (keyData == Keys.Escape && _overlay)
            {
                ToggleOverlay();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void PollOverlayHotkey()
        {
            // global hotkey: works while the game has focus
            if (_overlayKey == null) return;
            int idx = Math.Max(0, Math.Min(OverlayKeys.Length - 1, _overlayKey.SelectedIndex));
            bool down = (NativeGetKeyState((int)OverlayKeys[idx]) & 0x8000) != 0;
            if (down && !_f7WasDown) ToggleOverlay();
            _f7WasDown = down;
        }

        private bool _f7WasDown;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern short NativeGetKeyState(int vk);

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
                try
                {
                    // put a copy of the panel next to the plugin so the plugin can start it
                    // automatically on the next game launch
                    var self = Application.ExecutablePath;
                    var panelCopy = Path.Combine(dir, "BeamPanel.exe");
                    if (!string.Equals(Path.GetFullPath(self), Path.GetFullPath(panelCopy), StringComparison.OrdinalIgnoreCase))
                        File.Copy(self, panelCopy, true);
                }
                catch { }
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

            Controls.Add(new System.Windows.Forms.Panel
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
        internal static void LogStart(string s)
        {
            try
            {
                var p = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.ExecutablePath), "panel-start.log");
                System.IO.File.AppendAllText(p, DateTime.Now.ToString("HH:mm:ss.fff ") + s + "\r\n");
            }
            catch { }
        }

        public static void Main(string[] args)        {
            bool wantOverlay = args != null &&
                (Array.IndexOf(args, "--overlay") >= 0 || Array.IndexOf(args, "--toggle") >= 0);
            bool trayOnly = args != null && Array.IndexOf(args, "--tray") >= 0 &&
                            !wantOverlay;
            LogStart("main start overlay=" + wantOverlay);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => LogStart("UNHANDLED: " + e.ExceptionObject);
            Application.ThreadException += (s, e) => LogStart("UI EXCEPTION: " + e.Exception);

            bool created;
            var showEvent = new System.Threading.EventWaitHandle(
                false, System.Threading.EventResetMode.AutoReset, "ETS2AdaptiveBeamPanel_Show", out created);
            if (!created)
            {
                LogStart("already running -> signal toggle");
                showEvent.Set();
                return;
            }
            LogStart("first instance, creating form");

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Panel(wantOverlay, trayOnly, showEvent));
            GC.KeepAlive(showEvent);
        }
    }
}