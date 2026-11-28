using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace AdaptiveBeamUI
{
    internal static class Nat
    {
        public const uint PROCESS_QUERY_INFORMATION = 0x0400;
        public const uint PROCESS_VM_READ = 0x0010;
        public const uint PROCESS_VM_WRITE = 0x0020;
        public const uint PROCESS_VM_OPERATION = 0x0008;
        public const uint MEM_COMMIT = 0x1000;
        public const uint MEM_PRIVATE = 0x20000;
        public const uint PAGE_GUARD = 0x100;
        public const uint PAGE_NOACCESS = 0x01;

        [StructLayout(LayoutKind.Sequential)]
        public struct MBI
        {
            public IntPtr BaseAddress;
            public IntPtr AllocationBase;
            public uint AllocationProtect;
            public UIntPtr RegionSize;
            public uint State;
            public uint Protect;
            public uint Type;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool ReadProcessMemory(IntPtr h, IntPtr addr, byte[] buf, IntPtr size, out IntPtr read);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool WriteProcessMemory(IntPtr h, IntPtr addr, byte[] buf, IntPtr size, out IntPtr written);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr VirtualQueryEx(IntPtr h, IntPtr addr, out MBI mbi, IntPtr len);

        [DllImport("kernel32.dll")]
        public static extern bool CloseHandle(IntPtr h);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr OpenFileMappingW(uint access, bool inherit, string name);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr MapViewOfFile(IntPtr h, uint access, uint offHigh, uint offLow, UIntPtr bytes);

        [DllImport("kernel32.dll")]
        public static extern bool UnmapViewOfFile(IntPtr p);
    }

    internal sealed class Shm : IDisposable
    {
        private IntPtr _h, _view;
        public readonly int Size;
        public Shm(string name, int size)
        {
            Size = size;
            _h = Nat.OpenFileMappingW(0x0004, false, name);
            if (_h == IntPtr.Zero) throw new InvalidOperationException("找不到共享内存 " + name + "（游戏里需要 scs-telemetry 插件）");
            _view = Nat.MapViewOfFile(_h, 0x0004, 0, 0, new UIntPtr((ulong)size));
            if (_view == IntPtr.Zero) throw new InvalidOperationException("映射共享内存失败");
        }
        public float Float(int offset)
        {
            var buf = new byte[4];
            Marshal.Copy(_view + offset, buf, 0, 4);
            return BitConverter.ToSingle(buf, 0);
        }
        public void Dispose()
        {
            if (_view != IntPtr.Zero) Nat.UnmapViewOfFile(_view);
            if (_h != IntPtr.Zero) Nat.CloseHandle(_h);
        }
    }

    internal sealed class Beam
    {
        public long Base;
        public float Range, Angle, Aspect;
        public float RLx, RLy, RLz, RRx, RRy, RRz;
        public long LAddr { get { return Base + 0x20; } }
        public long RAddr { get { return Base + 0x2C; } }
    }

    internal sealed class Mem : IDisposable
    {
        private IntPtr _h;
        public readonly int Pid;

        public Mem(int pid)
        {
            Pid = pid;
            _h = Nat.OpenProcess(Nat.PROCESS_QUERY_INFORMATION | Nat.PROCESS_VM_READ | Nat.PROCESS_VM_WRITE | Nat.PROCESS_VM_OPERATION, false, (uint)pid);
            if (_h == IntPtr.Zero)
                throw new InvalidOperationException("无法打开游戏进程（需要以管理员身份运行）");
        }

        public void Dispose() { Nat.CloseHandle(_h); }

        public byte[] Read(long addr, int size)
        {
            var buf = new byte[size];
            IntPtr read;
            if (!Nat.ReadProcessMemory(_h, new IntPtr(addr), buf, new IntPtr(size), out read)) return null;
            if (read.ToInt64() != size) return null;
            return buf;
        }

        public float ReadFloat(long addr)
        {
            var b = Read(addr, 4);
            return b == null ? float.NaN : BitConverter.ToSingle(b, 0);
        }

        public bool WriteFloat(long addr, float v)
        {
            var buf = BitConverter.GetBytes(v);
            IntPtr written;
            return Nat.WriteProcessMemory(_h, new IntPtr(addr), buf, new IntPtr(4), out written) && written.ToInt64() == 4;
        }

        public IEnumerable<long[]> Regions(long maxSize)
        {
            long addr = 0;
            var mbi = new Nat.MBI();
            int sz = Marshal.SizeOf(typeof(Nat.MBI));
            while (true)
            {
                if (Nat.VirtualQueryEx(_h, new IntPtr(addr), out mbi, new IntPtr(sz)) == IntPtr.Zero) break;
                long b = mbi.BaseAddress.ToInt64();
                long s = (long)mbi.RegionSize.ToUInt64();
                if (mbi.State == Nat.MEM_COMMIT && mbi.Protect != Nat.PAGE_NOACCESS && (mbi.Protect & Nat.PAGE_GUARD) == 0
                    && mbi.Type == Nat.MEM_PRIVATE && (maxSize <= 0 || s <= maxSize))
                    yield return new[] { b, s };
                addr = b + s;
                if (addr <= b) break;
            }
        }
    }

    internal sealed class MainForm : Form
    {
        private const long MAX_REGION = 8L << 20;
        private const int RANGE_OFF = 0x60;
        private const int GROUP = 0x20;

        private Mem _mem;
        private Shm _shm;
        private List<Beam> _beams = new List<Beam>();
        private readonly List<int> _units = new List<int>();
        private readonly List<double[]> _targets = new List<double[]>();

        private readonly Label _status = new Label();
        private readonly ComboBox _wheelAngle = new ComboBox();
        private readonly TrackBar _maxYaw = new TrackBar();
        private readonly TrackBar _smooth = new TrackBar();
        private readonly CheckBox _chkFollow = new CheckBox();
        private readonly Button _btnScan = new Button();
        private readonly Button _btnLocate = new Button();
        private readonly Label _lblSteer = new Label();
        private readonly Label _lblYaw = new Label();
        private readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer();
        private readonly StringBuilder _log = new StringBuilder();
        private float _curYaw;
        private bool _following;
        private string _cfgPath;

        public MainForm()
        {
            Text = "欧卡2 夜间车灯随方向盘转动  v1.0";
            ClientSize = new Size(560, 470);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            BackColor = Color.FromArgb(30, 32, 38);
            ForeColor = Color.Gainsboro;
            Font = new Font("Microsoft YaHei UI", 9f);
            _cfgPath = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "adaptivebeam.ini");

            var title = new Label
            {
                Text = "夜间车灯随动",
                Font = new Font("Microsoft YaHei UI", 14f, FontStyle.Bold),
                ForeColor = Color.White,
                Location = new Point(18, 12),
                AutoSize = true
            };
            Controls.Add(title);

            _status = new Label
            {
                Text = "未连接游戏",
                Location = new Point(20, 48),
                Size = new Size(510, 40),
                ForeColor = Color.FromArgb(160, 200, 255)
            };
            Controls.Add(_status);

            AddLabel("方向盘总转角", 20, 96);
            _wheelAngle.Items.AddRange(new object[] { "900°", "1080°", "1440°", "1800°" });
            _wheelAngle.DropDownStyle = ComboBoxStyle.DropDownList;
            _wheelAngle.Location = new Point(150, 92);
            _wheelAngle.Width = 110;
            _wheelAngle.SelectedIndex = 1;
            _wheelAngle.SelectedIndexChanged += (s, e) => SaveCfg();
            Controls.Add(_wheelAngle);

            AddLabel("光束最大偏转", 290, 96);
            _maxYaw = new TrackBar { Minimum = 0, Maximum = 45, Value = 22, TickFrequency = 5, Location = new Point(390, 88), Width = 140 };
            Controls.Add(_maxYaw);
            var lblMax = new Label { Text = "22°", Location = new Point(395, 118), AutoSize = true, ForeColor = Color.Gainsboro };
            Controls.Add(lblMax);
            _maxYaw.ValueChanged += (s, e) => { lblMax.Text = _maxYaw.Value + "°"; };

            AddLabel("跟随平滑", 20, 140);
            _smooth = new TrackBar { Minimum = 5, Maximum = 100, Value = 25, TickFrequency = 10, Location = new Point(120, 132), Width = 200 };
            Controls.Add(_smooth);
            var lblSmooth = new Label { Text = "25%", Location = new Point(330, 140), AutoSize = true };
            Controls.Add(lblSmooth);
            _smooth.ValueChanged += (s, e) => { lblSmooth.Text = _smooth.Value + "%"; };

            _btnScan = new Button { Text = "① 扫描灯光", Location = new Point(20, 190), Size = new Size(150, 34) };
            _btnScan.Click += (s, e) => DoScan();
            Controls.Add(_btnScan);

            _btnLocate = new Button { Text = "② 定位我的车(自动)", Location = new Point(185, 190), Size = new Size(190, 34) };
            _btnLocate.Click += (s, e) => DoLocate();
            Controls.Add(_btnLocate);

            _chkFollow = new CheckBox
            {
                Text = "③ 启动跟随（F8 开关）",
                Location = new Point(20, 240),
                Size = new Size(300, 28),
                FlatStyle = FlatStyle.Flat
            };
            _chkFollow.CheckedChanged += (s, e) => { _following = _chkFollow.Checked; };
            Controls.Add(_chkFollow);

            _lblSteer = new Label { Text = "方向盘：—", Location = new Point(20, 286), Size = new Size(250, 24), ForeColor = Color.FromArgb(140, 220, 160) };
            Controls.Add(_lblSteer);

            _lblYaw = new Label { Text = "光束偏转：—", Location = new Point(290, 286), Size = new Size(250, 24), ForeColor = Color.FromArgb(255, 200, 120) };
            Controls.Add(_lblYaw);

            var logBox = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Location = new Point(20, 320),
                Size = new Size(520, 130),
                BackColor = Color.FromArgb(22, 24, 28),
                ForeColor = Color.FromArgb(170, 190, 210),
                BorderStyle = BorderStyle.FixedSingle
            };
            Controls.Add(logBox);
            _logBox = logBox;

            _timer.Interval = 16;
            _timer.Tick += (s, e) => OnTick();
            _timer.Start();
            LoadCfg();
            Log("程序已启动。请以管理员身份运行，且游戏里已装 scs-telemetry 插件。");
            Log("顺序：① 扫描灯光 → ② 定位我的车 → ③ 勾选启动跟随");
        }

        private TextBox _logBox;

        private void AddLabel(string text, int x, int y)
        {
            Controls.Add(new Label { Text = text, Location = new Point(x, y), AutoSize = true, ForeColor = Color.Gainsboro });
        }

        private void Log(string s)
        {
            _log.AppendLine(DateTime.Now.ToString("HH:mm:ss") + "  " + s);
            if (_log.Length > 8000) _log.Remove(0, 2000);
            if (_logBox != null) { _logBox.Text = _log.ToString(); _logBox.SelectionStart = _logBox.TextLength; _logBox.ScrollToCaret(); }
        }

        private Process GameProc()
        {
            var ps = Process.GetProcessesByName("eurotrucks2");
            return ps.Length > 0 ? ps[0] : null;
        }

        private bool EnsureGame()
        {
            if (_mem != null) return true;
            var p = GameProc();
            if (p == null) { _status.Text = "未找到游戏进程 eurotrucks2"; return false; }
            try
            {
                _mem = new Mem(p.Id);
                _status.Text = "已连接游戏 pid=" + p.Id;
                return true;
            }
            catch (Exception ex)
            {
                _status.Text = ex.Message;
                Log(ex.Message);
                return false;
            }
        }

        private bool EnsureShm()
        {
            if (_shm != null) return true;
            try { _shm = new Shm("SCSTelemetry", 16384); return true; }
            catch (Exception ex) { Log("遥测不可用：" + ex.Message); return false; }
        }

        private void DoScan()
        {
            if (!EnsureGame()) return;
            _beams.Clear();
            _units.Clear();
            _targets.Clear();
            Log("开始扫描灯光记录…");
            long total = 0;
            foreach (var reg in _mem.Regions(MAX_REGION))
            {
                long b = reg[0], s = reg[1];
                long off = 0;
                while (off < s)
                {
                    int want = (int)Math.Min(32L << 20, s - off);
                    var data = _mem.Read(b + off, want);
                    if (data != null)
                    {
                        total += data.Length;
                        for (int i = 0; i + 12 <= data.Length; i += 4)
                        {
                            if (BitConverter.ToInt32(data, i + 4) != 0x42820000) continue;  // 65.0f
                            if (BitConverter.ToInt32(data, i + 8) != 0x40000000) continue;  // 2.0f
                            float r = BitConverter.ToSingle(data, i);
                            if (r < 40f || r > 400f) continue;
                            long cb = b + off + i - RANGE_OFF;
                            var rl = _mem.Read(cb + GROUP, 12);
                            var rr = _mem.Read(cb + GROUP + 12, 12);
                            if (rl == null || rr == null) continue;
                            var f0 = BitConverter.ToSingle(rl, 0);
                            var f1 = BitConverter.ToSingle(rl, 4);
                            var f2 = BitConverter.ToSingle(rl, 8);
                            if (Math.Abs(f0) > 60 || Math.Abs(f1) > 60 || Math.Abs(f2) > 60) continue;
                            _beams.Add(new Beam
                            {
                                Base = cb, Range = r, Angle = 65f, Aspect = 2f,
                                RLx = f0, RLy = f1, RLz = f2,
                                RRx = BitConverter.ToSingle(rr, 0), RRy = BitConverter.ToSingle(rr, 4), RRz = BitConverter.ToSingle(rr, 8)
                            });
                        }
                    }
                    off += want;
                }
            }
            for (int i = 0; i + 4 < _beams.Count; i += 5) _units.Add(i / 5);
            Log(string.Format("扫描完成：{0:F0} MB，{1} 个灯组，{2} 套 unit", total / 1048576.0, _beams.Count, _units.Count));
            _status.Text = string.Format("已找到 {0} 套灯光 unit", _units.Count);
        }

        private double ScreenBrightness(Process p)
        {
            try
            {
                var b = Screen.PrimaryScreen.Bounds;
                int x0 = b.Left + (int)(b.Width * 0.15), y0 = b.Top + (int)(b.Height * 0.45);
                int cw = (int)(b.Width * 0.70), ch = (int)(b.Height * 0.35);
                using (var bmp = new Bitmap(cw, ch))
                using (var g = Graphics.FromImage(bmp))
                {
                    g.CopyFromScreen(x0, y0, 0, 0, new Size(cw, ch));
                    double sum = 0; int n = 0;
                    var data = bmp.LockBits(new Rectangle(0, 0, cw, ch), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                    var buf = new byte[Math.Abs(data.Stride) * ch];
                    Marshal.Copy(data.Scan0, buf, 0, buf.Length);
                    bmp.UnlockBits(data);
                    for (int i = 0; i < buf.Length; i += 16)
                    {
                        sum += (buf[i] + buf[i + 1] + buf[i + 2]) / 3.0;
                        n++;
                    }
                    return n == 0 ? 0 : sum / n;
                }
            }
            catch { return 0; }
        }

        private void DoLocate()
        {
            if (_beams.Count == 0) { Log("请先点 ① 扫描灯光"); return; }
            var p = GameProc();
            if (p == null) return;
            Log("开始自动定位：逐套 unit 掰一下，看画面亮度变化（约 30-60 秒，请保持游戏画面可见、车灯开着）");
            this.WindowState = FormWindowState.Minimized;
            Application.DoEvents();
            Thread.Sleep(600);
            var results = new List<Tuple<int, double>>();
            double baseline = ScreenBrightness(p);
            Log(string.Format("基线亮度 = {0:F2}", baseline));
            for (int u = 0; u < _beams.Count / 5; u++)
            {
                int li = u * 5;
                var g = _beams[li];
                _mem.WriteFloat(g.LAddr + 4, g.RLy + 40f);
                _mem.WriteFloat(g.RAddr + 4, g.RRy + 40f);
                Thread.Sleep(140);
                double b = ScreenBrightness(p);
                _mem.WriteFloat(g.LAddr + 4, g.RLy);
                _mem.WriteFloat(g.RAddr + 4, g.RRy);
                results.Add(Tuple.Create(u, Math.Abs(b - baseline)));
                _status.Text = string.Format("定位中… {0}/{1}", u + 1, _beams.Count / 5);
                Application.DoEvents();
                Thread.Sleep(60);
            }
            results.Sort((a, b) => b.Item2.CompareTo(a.Item2));
            _units.Clear();
            foreach (var t in results) if (t.Item2 > 0.5) _units.Add(t.Item1);
            if (_units.Count == 0 && results.Count > 0) { _units.Add(results[0].Item1); }
            var parts = new List<string>();
            foreach (var t in results)
            {
                if (t.Item2 > 0.5) parts.Add("unit" + t.Item1 + "=" + t.Item2.ToString("F2"));
            }
            Log("定位结果（亮度差）：" + string.Join(", ", parts.ToArray()));
            RebuildTargets();
            SaveCfg();
            this.WindowState = FormWindowState.Normal;
            this.Activate();
            _status.Text = "定位完成，可用 unit：" + string.Join(",", _units.ConvertAll(x => x.ToString()).ToArray());
        }

        private void RebuildTargets()
        {
            _targets.Clear();
            foreach (var u in _units)
            {
                for (int gi = 0; gi < 5; gi++)
                {
                    int idx = u * 5 + gi;
                    if (idx >= _beams.Count) break;
                    var g = _beams[idx];
                    _targets.Add(new double[] { g.LAddr + 4, g.RAddr + 4, g.RLy, g.RRy });
                }
            }
        }

        private void OnTick()
        {
            bool on = _following || _chkFollow.Checked;
            if (NativeMethods.GetAsyncKeyState(0x77) != 0 && _f8Latch == false)
            {
                _f8Latch = true;
                _chkFollow.Checked = !_chkFollow.Checked;
            }
            else if (NativeMethods.GetAsyncKeyState(0x77) == 0) _f8Latch = false;
            on = _chkFollow.Checked;
            if (!on || _targets.Count == 0) { _lblSteer.Text = "方向盘：待机"; _lblYaw.Text = "光束偏转：—"; return; }
            float steer = 0f;
            bool haveSteer = false;
            if (EnsureShm())
            {
                try { steer = _shm.Float(0x3BC); haveSteer = true; }
                catch { haveSteer = false; }
            }
            if (!haveSteer)
            {
                steer = 0f;
                if ((NativeMethods.GetAsyncKeyState(0x41) & 0x8000) != 0) steer -= 1f;
                if ((NativeMethods.GetAsyncKeyState(0x44) & 0x8000) != 0) steer += 1f;
            }
            if (steer < -1f) steer = -1f;
            if (steer > 1f) steer = 1f;
            float smooth = _smooth.Value / 100f;
            _curYaw += (steer * _maxYaw.Value - _curYaw) * smooth;
            foreach (var t in _targets)
            {
                _mem.WriteFloat((long)t[0], (float)t[2] + _curYaw);
                _mem.WriteFloat((long)t[1], (float)t[3] + _curYaw);
            }
            float wheelDeg = steer * (WheelTotal() / 2f);
            _lblSteer.Text = string.Format("方向盘：{0:+0;-0;0}°  ({1:+0.00;-0.00;0.00})", wheelDeg, steer);
            _lblYaw.Text = string.Format("光束偏转：{0:+0.0;-0.0;0.0}°", _curYaw);
        }

        private bool _f8Latch;

        private float WheelTotal()
        {
            switch (_wheelAngle.SelectedIndex)
            {
                case 0: return 900f;
                case 2: return 1440f;
                case 3: return 1800f;
                default: return 1080f;
            }
        }

        private void LoadCfg()
        {
            try
            {
                if (!File.Exists(_cfgPath)) return;
                foreach (var line in File.ReadAllLines(_cfgPath))
                {
                    var kv = line.Split('=');
                    if (kv.Length != 2) continue;
                    switch (kv[0].Trim())
                    {
                        case "wheel": _wheelAngle.SelectedIndex = int.Parse(kv[1]); break;
                        case "maxyaw": _maxYaw.Value = Math.Max(_maxYaw.Minimum, Math.Min(_maxYaw.Maximum, int.Parse(kv[1]))); break;
                        case "smooth": _smooth.Value = Math.Max(_smooth.Minimum, Math.Min(_smooth.Maximum, int.Parse(kv[1]))); break;
                        case "units":
                            _units.Clear();
                            foreach (var u in kv[1].Split(',')) if (u.Trim().Length > 0) _units.Add(int.Parse(u));
                            break;
                    }
                }
            }
            catch { }
        }

        private void SaveCfg()
        {
            try
            {
                File.WriteAllText(_cfgPath, string.Format("wheel={0}\nmaxyaw={1}\nsmooth={2}\nunits={3}\n",
                    _wheelAngle.SelectedIndex, _maxYaw.Value, _smooth.Value,
                    string.Join(",", _units.ConvertAll(x => x.ToString()).ToArray())));
            }
            catch { }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (_mem != null && _targets.Count > 0)
            {
                foreach (var t in _targets)
                {
                    _mem.WriteFloat((long)t[0], (float)t[2]);
                    _mem.WriteFloat((long)t[1], (float)t[3]);
                }
            }
            SaveCfg();
        }

        internal static class NativeMethods
        {
            [StructLayout(LayoutKind.Sequential)]
            public struct RECT { public int Left, Top, Right, Bottom; }

            [DllImport("user32.dll")]
            public static extern bool GetWindowRect(IntPtr h, out RECT r);
            [DllImport("user32.dll")]
            public static extern short GetAsyncKeyState(int vk);
        }
    }

    internal static class Program
    {
        [STAThread]
        public static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}