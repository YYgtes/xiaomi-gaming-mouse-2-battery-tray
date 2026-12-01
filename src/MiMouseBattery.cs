using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

[assembly: System.Reflection.AssemblyTitle("小米鼠标电量托盘")]
[assembly: System.Reflection.AssemblyDescription("小米电竞鼠标 2（Mi Gaming Mouse 2，VID_2717/PID_5111）电量任务栏显示")]
[assembly: System.Reflection.AssemblyProduct("MiMouseBatteryTray")]
[assembly: System.Reflection.AssemblyVersion("1.0.2.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.0.2.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("1.0.2")]

namespace MiMouseBattery
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            if (args != null && args.Length > 0)
            {
                string a = args[0].Trim().ToLowerInvariant();
                if (a == "--once" || a == "-1") Environment.Exit(Cli.RunOnce());
                if (a == "--debug" || a == "-d") Environment.Exit(Cli.RunDebug());
                if (a == "--help" || a == "-h" || a == "/?") Environment.Exit(Cli.RunHelp());
            }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, "MiMouseBatteryTray_SingleInstance", out createdNew))
            {
                if (!createdNew) return;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrayApp());
            }
        }
    }

    enum BatteryState
    {
        Ok,          // 读到了
        NoResponse,  // 接收器在，但设备没回有效数据（鼠标休眠 / 关机）
        NoDevice     // 根本没找到小米接收器接口
    }

    /* ---------------- HID 通信（小米 0xFFEF 私有协议） ---------------- */
    static class HidMi
    {
        const byte ReportId = 5;
        const int PacketSize = 64;

        [StructLayout(LayoutKind.Sequential)]
        struct SP_DEVICE_INTERFACE_DATA
        {
            public int cbSize;
            public Guid InterfaceClassGuid;
            public int Flags;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct HIDP_CAPS
        {
            public ushort Usage;
            public ushort UsagePage;
            public ushort InputReportByteLength;
            public ushort OutputReportByteLength;
            public ushort FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
            public ushort[] Reserved;
            public ushort NumberLinkCollectionNodes;
            public ushort NumberInputButtonCaps;
            public ushort NumberInputValueCaps;
            public ushort NumberInputDataIndices;
            public ushort NumberOutputButtonCaps;
            public ushort NumberOutputValueCaps;
            public ushort NumberOutputDataIndices;
            public ushort NumberFeatureButtonCaps;
            public ushort NumberFeatureValueCaps;
            public ushort NumberFeatureDataIndices;
        }

        [DllImport("hid.dll")]
        static extern void HidD_GetHidGuid(out Guid g);
        [DllImport("hid.dll")]
        static extern bool HidD_GetPreparsedData(IntPtr h, out IntPtr p);
        [DllImport("hid.dll")]
        static extern bool HidD_FreePreparsedData(IntPtr p);
        [DllImport("hid.dll")]
        static extern int HidP_GetCaps(IntPtr p, ref HIDP_CAPS c);
        [DllImport("hid.dll", CharSet = CharSet.Unicode)]
        static extern bool HidD_GetProductString(IntPtr h, StringBuilder b, int len);
        [DllImport("hid.dll")]
        static extern bool HidD_GetFeature(IntPtr h, byte[] buf, int len);
        [DllImport("hid.dll")]
        static extern bool HidD_SetFeature(IntPtr h, byte[] buf, int len);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr SetupDiGetClassDevs(ref Guid g, string e, IntPtr hwnd, int flags);
        [DllImport("setupapi.dll", SetLastError = true)]
        static extern bool SetupDiEnumDeviceInterfaces(IntPtr h, IntPtr info, ref Guid g, int idx, ref SP_DEVICE_INTERFACE_DATA d);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr h, ref SP_DEVICE_INTERFACE_DATA d, IntPtr detail, int size, ref int required, IntPtr info);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr sa, uint disp, uint flags, IntPtr tmpl);
        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr h);

        static IntPtr handle = IntPtr.Zero;
        static byte preferredDev = 1;
        public static string DeviceName = "小米电竞鼠标 2";

        public static bool IsOpen { get { return handle != IntPtr.Zero; } }

        public static void Close()
        {
            if (handle != IntPtr.Zero)
            {
                try { CloseHandle(handle); } catch { }
                handle = IntPtr.Zero;
            }
        }

        public static bool Open()
        {
            Close();
            Guid hidGuid;
            HidD_GetHidGuid(out hidGuid);
            SP_DEVICE_INTERFACE_DATA did = new SP_DEVICE_INTERFACE_DATA();
            did.cbSize = Marshal.SizeOf(did);
            IntPtr set = SetupDiGetClassDevs(ref hidGuid, null, IntPtr.Zero, 0x12);
            for (int i = 0; i < 400; i++)
            {
                if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hidGuid, i, ref did)) break;
                int required = 0;
                IntPtr mem = Marshal.AllocHGlobal(2048);
                Marshal.WriteInt32(mem, 0, 8);
                bool gotDetail = SetupDiGetDeviceInterfaceDetail(set, ref did, mem, 2048, ref required, IntPtr.Zero);
                string path = gotDetail ? Marshal.PtrToStringUni((IntPtr)(mem.ToInt64() + 4)) : null;
                Marshal.FreeHGlobal(mem);
                if (path == null) continue;
                if (path.IndexOf("vid_2717", StringComparison.OrdinalIgnoreCase) < 0) continue;

                IntPtr h = CreateFile(path, 0x80000000 | 0x40000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                if (h == IntPtr.Zero || h.ToInt64() == -1) continue;

                IntPtr pp;
                if (!HidD_GetPreparsedData(h, out pp)) { CloseHandle(h); continue; }
                HIDP_CAPS caps = new HIDP_CAPS();
                HidP_GetCaps(pp, ref caps);
                HidD_FreePreparsedData(pp);

                if (caps.UsagePage == 0xFFEF && caps.FeatureReportByteLength == PacketSize)
                {
                    handle = h;
                    StringBuilder sb = new StringBuilder(256);
                    HidD_GetProductString(h, sb, 256);
                    if (sb.Length > 0) DeviceName = sb.ToString().Replace("Receiver", "").Trim();
                    return true;
                }
                CloseHandle(h);
            }
            return false;
        }

        public static byte[] Raw(byte dev, byte cmd)
        {
            if (handle == IntPtr.Zero && !Open()) return null;
            byte[] send = new byte[PacketSize];
            send[0] = ReportId;
            send[1] = dev;
            send[2] = cmd;
            if (!HidD_SetFeature(handle, send, PacketSize)) return null;
            Thread.Sleep(90);
            byte[] rec = new byte[PacketSize];
            rec[0] = ReportId;
            if (!HidD_GetFeature(handle, rec, PacketSize)) return null;
            return rec;
        }

        static bool StatusOk(byte s)
        {
            return s == 0 || s == 1 || s == 60;
        }

        public static bool TryReadBattery(out int level, out int status, out int temp, out BatteryState state)
        {
            level = -1;
            status = -1;
            temp = -1;

            if (handle == IntPtr.Zero && !Open())
            {
                state = BatteryState.NoDevice;
                return false;
            }

            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (handle == IntPtr.Zero && !Open())
                {
                    state = BatteryState.NoDevice;
                    return false;
                }

                byte[] order = (preferredDev == 1) ? new byte[] { 1, 0 } : new byte[] { 0, 1 };
                foreach (byte dev in order)
                {
                    byte[] r = Raw(dev, 0x16);
                    if (r == null) continue;
                    if (r[2] != 0x16 || !StatusOk(r[1])) continue;
                    if (r[3] < 3) continue;
                    preferredDev = dev;
                    status = r[4];
                    level = r[5];
                    temp = r[6];
                    if (level >= 0 && level <= 100)
                    {
                        state = BatteryState.Ok;
                        return true;
                    }
                }
                Close();
                Thread.Sleep(150);
            }

            state = BatteryState.NoResponse;
            return false;
        }
    }

    /* ---------------- 命令行模式 ---------------- */
    static class Cli
    {
        [DllImport("kernel32.dll")]
        static extern bool AttachConsole(uint dwProcessId);
        [DllImport("kernel32.dll")]
        static extern IntPtr GetStdHandle(int nStdHandle);
        [DllImport("kernel32.dll")]
        static extern int GetFileType(IntPtr hFile);

        static TextWriter writer;

        static void Begin()
        {
            if (writer != null) return;
            try
            {
                IntPtr h = GetStdHandle(-11);          // STD_OUTPUT_HANDLE
                int type = GetFileType(h);             // 1=磁盘文件 2=控制台 3=管道 0=无效
                if (type == 1 || type == 3)
                {
                    // 被重定向到管道/文件：按 UTF-8 写原始字节，避免乱码
                    FileStream fs = new FileStream(new SafeFileHandle(h, false), FileAccess.Write, 8192, false);
                    StreamWriter sw = new StreamWriter(fs, new UTF8Encoding(false));
                    sw.AutoFlush = true;
                    writer = sw;
                }
                else
                {
                    // 交互式控制台：跟随系统代码页输出
                    AttachConsole(0xFFFFFFFF);
                    writer = Console.Out;
                }
            }
            catch { writer = Console.Out; }
        }

        static void W(string s)
        {
            try { Begin(); writer.WriteLine(s); } catch { }
        }

        static void E(string s)
        {
            try { Begin(); writer.WriteLine(s); } catch { }
        }

        public static int RunOnce()
        {
            Begin();
            int l, s, t;
            BatteryState st;
            bool ok = HidMi.TryReadBattery(out l, out s, out t, out st);
            if (ok)
            {
                W(l.ToString());
                return 0;
            }
            W("-1");
            E(st == BatteryState.NoDevice ? "未检测到小米接收器" : "设备无响应（鼠标可能已关机或休眠）");
            return 1;
        }

        public static int RunDebug()
        {
            Begin();
            W("=== 小米鼠标电量托盘 调试模式 ===");
            W("程序版本 : 1.0.2");
            W("目标设备 : VID_2717 (Xiaomi) / 私有接口 Usage Page 0xFFEF / Report ID 5");
            if (!HidMi.IsOpen && !HidMi.Open())
            {
                E("未找到小米 HID 接口：请确认接收器已插好（VID_2717, 0xFFEF, 64 字节 Feature Report）");
                return 1;
            }
            W("接收器名 : " + HidMi.DeviceName);
            W("");
            W("原始 Feature 报告（每行 64 字节，首字节为 Report ID）：");
            foreach (byte dev in new byte[] { 0, 1 })
            {
                foreach (byte cmd in new byte[] { 0x10, 0x16 })
                {
                    byte[] r = HidMi.Raw(dev, cmd);
                    string hex = r == null ? "(读取失败)" : BitConverter.ToString(r);
                    W(string.Format("  dev={0} cmd=0x{1:X2} -> {2}", dev, cmd, hex));
                }
            }
            W("");
            int l, s, t;
            BatteryState st;
            bool ok = HidMi.TryReadBattery(out l, out s, out t, out st);
            W("解析结果 : " + (ok ? string.Format("电量 {0}% / 状态 {1} / 温度 {2}℃", l, s, t) : "无有效数据 (" + st + ")"));
            return ok ? 0 : 1;
        }

        public static int RunHelp()
        {
            Begin();
            W("小米鼠标电量托盘 v1.0.2 —— 小米电竞鼠标 2（Mi Gaming Mouse 2）任务栏电量显示");
            W("");
            W("用法：");
            W("  小米鼠标电量.exe            正常启动，常驻托盘（默认）");
            W("  小米鼠标电量.exe --once     只读一次电量，输出百分比后退出（读不到输出 -1）");
            W("  小米鼠标电量.exe --debug    打印原始 HID 报告，便于适配其它型号时排查");
            W("  小米鼠标电量.exe --help     显示本帮助");
            W("");
            W("--once 便于被脚本或其它工具（Rainmeter、TrafficMonitor）调用。");
            return 0;
        }
    }

    /* ---------------- 设备热插拔监听 ---------------- */
    class DeviceWatcher : NativeWindow
    {
        const int WM_DEVICECHANGE = 0x0219;
        const int DBT_DEVTYP_DEVICEINTERFACE = 5;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DEV_BROADCAST_DEVICEINTERFACE
        {
            public int dbcc_size;
            public int dbcc_devicetype;
            public int dbcc_reserved;
            public Guid dbcc_classguid;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 255)]
            public string dbcc_name;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr RegisterDeviceNotification(IntPtr hRecipient, IntPtr notificationFilter, int flags);
        [DllImport("hid.dll")]
        static extern void HidD_GetHidGuid(out Guid g);

        IntPtr notify = IntPtr.Zero;
        public event EventHandler Changed;

        public DeviceWatcher()
        {
            CreateParams cp = new CreateParams();
            cp.Caption = "MiMouseBatteryDeviceWatcher";
            cp.Parent = (IntPtr)(-3); // HWND_MESSAGE：只收消息的隐藏窗口
            CreateHandle(cp);

            Guid hidGuid;
            HidD_GetHidGuid(out hidGuid);
            DEV_BROADCAST_DEVICEINTERFACE filter = new DEV_BROADCAST_DEVICEINTERFACE();
            filter.dbcc_size = Marshal.SizeOf(filter);
            filter.dbcc_devicetype = DBT_DEVTYP_DEVICEINTERFACE;
            filter.dbcc_classguid = hidGuid;
            IntPtr buf = Marshal.AllocHGlobal(filter.dbcc_size);
            Marshal.StructureToPtr(filter, buf, false);
            notify = RegisterDeviceNotification(Handle, buf, 0);
            Marshal.FreeHGlobal(buf);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_DEVICECHANGE && Changed != null)
            {
                try { Changed(this, EventArgs.Empty); } catch { }
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            try { if (Handle != IntPtr.Zero) DestroyHandle(); } catch { }
        }
    }

    /* ---------------- 托盘界面 ---------------- */
    class TrayApp : ApplicationContext
    {
        [DllImport("user32.dll")]
        static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr h);

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string AppName = "MiMouseBatteryTray";
        const string AppVersion = "1.0.2";
        const string RepoUrl = "https://github.com/YYgtes/xiaomi-gaming-mouse-2-battery-tray";

        const int LowBatteryThreshold = 20;
        const int LowBatteryReset = 25;

        readonly NotifyIcon tray = new NotifyIcon();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        readonly System.Windows.Forms.Timer debounce = new System.Windows.Forms.Timer();
        readonly ToolStripMenuItem autoItem;
        DeviceWatcher watcher;
        Icon currentIcon;

        int level = -1;
        int status = -1;
        int temp = -1;
        BatteryState state = BatteryState.NoDevice;
        DateTime lastGood = DateTime.MinValue;
        bool lowWarned = false;

        public TrayApp()
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            ToolStripMenuItem head = new ToolStripMenuItem("小米电竞鼠标 2");
            head.Enabled = false;
            menu.Items.Add(head);
            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem refresh = new ToolStripMenuItem("刷新电量");
            refresh.Click += delegate { RefreshNow(true); };
            menu.Items.Add(refresh);

            autoItem = new ToolStripMenuItem("开机自动启动");
            autoItem.Checked = IsAutoStart();
            autoItem.Click += delegate { SetAutoStart(autoItem.Checked); };
            menu.Items.Add(autoItem);

            ToolStripMenuItem about = new ToolStripMenuItem("关于 · v" + AppVersion);
            about.Click += delegate
            {
                MessageBox.Show(
                    "小米鼠标电量托盘  v" + AppVersion + "\n\n" +
                    "适配型号：小米电竞鼠标 2（Mi Gaming Mouse 2）\n" +
                    "接收器：Mi Gaming Mouse 2 Receiver\n" +
                    "USB ID：VID_2717 / PID_5111\n\n" +
                    "命令行：--once 读一次电量、--debug 查看原始报告\n\n" +
                    RepoUrl,
                    "关于",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            };
            menu.Items.Add(about);

            menu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem exit = new ToolStripMenuItem("退出");
            exit.Click += delegate
            {
                timer.Stop();
                debounce.Stop();
                tray.Visible = false;
                tray.Dispose();
                if (watcher != null) watcher.Dispose();
                HidMi.Close();
                ExitThread();
            };
            menu.Items.Add(exit);

            tray.ContextMenuStrip = menu;
            tray.Text = "正在读取电量…";
            tray.Icon = BuildIcon(-1, -1, false, false);
            tray.Visible = true;
            tray.MouseClick += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) ShowBalloon();
            };

            timer.Interval = 30000;
            timer.Tick += delegate { RefreshNow(false); };
            timer.Start();

            debounce.Interval = 600;
            debounce.Tick += delegate { debounce.Stop(); HidMi.Close(); RefreshNow(false); };

            try
            {
                watcher = new DeviceWatcher();
                watcher.Changed += delegate { OnDeviceChanged(); };
            }
            catch { watcher = null; }

            RefreshNow(false);
        }

        void OnDeviceChanged()
        {
            // 插拔会连续触发多次，做一次防抖
            debounce.Stop();
            debounce.Start();
        }

        void RefreshNow(bool manual)
        {
            int l, s, t;
            BatteryState st;
            bool ok = HidMi.TryReadBattery(out l, out s, out t, out st);
            state = st;
            if (ok)
            {
                level = l;
                status = s;
                temp = t;
                lastGood = DateTime.Now;
            }
            CheckLowBattery();
            UpdateUi();
            if (manual && tray.Visible) ShowBalloon();
        }

        void CheckLowBattery()
        {
            if (state != BatteryState.Ok) return;
            if (status == 2) { lowWarned = false; return; }   // 充电中，重置
            if (level >= LowBatteryReset) { lowWarned = false; return; }
            if (level < LowBatteryThreshold && !lowWarned)
            {
                lowWarned = true;
                tray.ShowBalloonTip(6000,
                    "小米电竞鼠标 2",
                    "电量只剩 " + level + "% 了，记得充电。",
                    ToolTipIcon.Warning);
            }
        }

        bool Connected { get { return state == BatteryState.Ok; } }

        bool Stale
        {
            get { return state == BatteryState.NoResponse && level >= 0 && (DateTime.Now - lastGood).TotalMinutes < 30; }
        }

        void UpdateUi()
        {
            string text;
            if (Connected)
            {
                text = "小米电竞鼠标2 · 电量 " + level + "%";
                if (status == 2) text += " · 充电中";
                else if (level < LowBatteryThreshold) text += " · 电量偏低";
                if (temp >= 0) text += " · " + temp + "℃";
            }
            else if (state == BatteryState.NoDevice)
            {
                text = "小米电竞鼠标2 未连接（没检测到接收器，检查 USB）";
            }
            else if (Stale)
            {
                text = "小米电竞鼠标2 · 上次读数 " + level + "%（鼠标可能已关机/休眠）";
            }
            else
            {
                text = "小米电竞鼠标2 无响应（鼠标可能已关机/休眠）";
            }
            tray.Text = text.Length > 63 ? text.Substring(0, 63) : text;

            Icon icon = BuildIcon(Connected || Stale ? level : -1, status, Connected, Stale);
            tray.Icon = icon;
            if (currentIcon != null) currentIcon.Dispose();
            currentIcon = icon;
        }

        void ShowBalloon()
        {
            if (!tray.Visible) return;
            string body;
            if (Connected)
            {
                body = "电量 " + level + "%" + (status == 2 ? "，正在充电" : "") + (temp >= 0 ? "，电池温度 " + temp + "℃" : "");
            }
            else if (state == BatteryState.NoDevice)
            {
                body = "没找到小米接收器。请确认 2.4G 接收器已插好。";
            }
            else if (Stale)
            {
                body = "鼠标暂时没响应，显示的是 " + (int)(DateTime.Now - lastGood).TotalMinutes + " 分钟前的读数。开机/唤醒鼠标后再试。";
            }
            else
            {
                body = "鼠标没有响应。请确认鼠标电源开关已打开（2.4G 模式下关机会读不到）。";
            }
            tray.ShowBalloonTip(4000, "小米电竞鼠标 2", body, ToolTipIcon.None);
        }

        Icon BuildIcon(int lvl, int st, bool ok, bool stale)
        {
            int size = GetSystemMetrics(49);
            if (size <= 0) size = 16;
            using (Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.AntiAlias;
                    g.Clear(Color.Transparent);

                    Color bg;
                    if (!ok) bg = Color.FromArgb(122, 122, 122);
                    else if (st == 2) bg = Color.FromArgb(30, 144, 255);
                    else if (lvl < 0) bg = Color.FromArgb(122, 122, 122);
                    else if (lvl < LowBatteryThreshold) bg = Color.FromArgb(225, 60, 55);
                    else if (lvl < 50) bg = Color.FromArgb(240, 150, 20);
                    else bg = Color.FromArgb(60, 165, 80);
                    if (ok && stale) bg = Color.FromArgb(150, bg);

                    using (GraphicsPath path = RoundRect(0.5f, 0.5f, size - 1.5f, size - 1.5f, size / 4f))
                    using (SolidBrush brush = new SolidBrush(bg))
                    {
                        g.FillPath(brush, path);
                    }

                    string text = ok ? (lvl < 0 ? "--" : lvl.ToString()) : "?";
                    Font font = null;
                    try
                    {
                        StringFormat sf = new StringFormat(StringFormat.GenericTypographic);
                        sf.Alignment = StringAlignment.Center;
                        sf.LineAlignment = StringAlignment.Center;
                        sf.FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip;

                        float f = size * 0.95f;
                        while (true)
                        {
                            Font cand = new Font("Segoe UI", f, FontStyle.Bold, GraphicsUnit.Pixel);
                            SizeF sz = g.MeasureString(text, cand, new PointF(0, 0), sf);
                            if ((sz.Width <= size - 1f && sz.Height <= size - 0.5f) || f <= 4f)
                            {
                                font = cand;
                                break;
                            }
                            cand.Dispose();
                            f -= 0.5f;
                        }

                        using (SolidBrush tb = new SolidBrush(Color.White))
                        {
                            g.DrawString(text, font, tb, new RectangleF(0, 0, size, size), sf);
                        }
                        sf.Dispose();
                    }
                    finally
                    {
                        if (font != null) font.Dispose();
                    }
                }
                IntPtr h = bmp.GetHicon();
                Icon ic = (Icon)Icon.FromHandle(h).Clone();
                DestroyIcon(h);
                return ic;
            }
        }

        static GraphicsPath RoundRect(float x, float y, float w, float h, float r)
        {
            GraphicsPath p = new GraphicsPath();
            if (r < 1f) r = 1f;
            p.AddArc(x, y, r * 2, r * 2, 180, 90);
            p.AddArc(x + w - r * 2, y, r * 2, r * 2, 270, 90);
            p.AddArc(x + w - r * 2, y + h - r * 2, r * 2, r * 2, 0, 90);
            p.AddArc(x, y + h - r * 2, r * 2, r * 2, 90, 90);
            p.CloseFigure();
            return p;
        }

        static bool IsAutoStart()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k != null && k.GetValue(AppName) != null;
            }
            catch { return false; }
        }

        static void SetAutoStart(bool on)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (k == null) return;
                    if (on) k.SetValue(AppName, "\"" + Application.ExecutablePath + "\"");
                    else k.DeleteValue(AppName, false);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("设置开机自启失败：" + ex.Message, "小米电竞鼠标 2 电量");
            }
        }
    }
}
