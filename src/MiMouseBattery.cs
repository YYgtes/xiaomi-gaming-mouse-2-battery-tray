using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("小米鼠标电量托盘")]
[assembly: System.Reflection.AssemblyDescription("小米电竞鼠标 2（Mi Gaming Mouse 2，VID_2717/PID_5111）电量任务栏显示")]
[assembly: System.Reflection.AssemblyProduct("MiMouseBatteryTray")]
[assembly: System.Reflection.AssemblyVersion("1.0.1.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.0.1.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("1.0.1")]

namespace MiMouseBattery
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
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

        public static void Close()
        {
            if (handle != IntPtr.Zero)
            {
                try { CloseHandle(handle); } catch { }
                handle = IntPtr.Zero;
            }
        }

        static bool Open()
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

        static byte[] Query(byte dev, byte cmd)
        {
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

        /// <summary>读取电量。返回 false 表示没读到（未连接 / 鼠标休眠 / 非小米接收器）。</summary>
        public static bool TryReadBattery(out int level, out int status, out int temp)
        {
            level = -1;
            status = -1;
            temp = -1;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (handle == IntPtr.Zero && !Open()) return false;

                byte[] order = (preferredDev == 1) ? new byte[] { 1, 0 } : new byte[] { 0, 1 };
                foreach (byte dev in order)
                {
                    byte[] r = Query(dev, 0x16);
                    if (r == null) continue;
                    if (r[2] != 0x16 || !StatusOk(r[1])) continue;
                    if (r[3] < 3) continue;
                    preferredDev = dev;
                    status = r[4];
                    level = r[5];
                    temp = r[6];
                    if (level >= 0 && level <= 100) return true;
                }
                Close();
                Thread.Sleep(150);
            }
            return false;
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
        const string AppVersion = "1.0.1";
        const string RepoUrl = "https://github.com/YYgtes/xiaomi-gaming-mouse-2-battery-tray";

        readonly NotifyIcon tray = new NotifyIcon();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        readonly ToolStripMenuItem autoItem;
        Icon currentIcon;

        int level = -1;
        int status = -1;
        int temp = -1;
        bool connected = false;
        DateTime lastGood = DateTime.MinValue;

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
                tray.Visible = false;
                tray.Dispose();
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

            RefreshNow(false);
        }

        void RefreshNow(bool manual)
        {
            int l, s, t;
            bool ok = HidMi.TryReadBattery(out l, out s, out t);
            if (ok)
            {
                level = l; status = s; temp = t;
                connected = true;
                lastGood = DateTime.Now;
            }
            else
            {
                connected = false;
            }
            UpdateUi();
            if (manual && tray.Visible) ShowBalloon();
        }

        bool Stale
        {
            get { return !connected && level >= 0 && (DateTime.Now - lastGood).TotalMinutes < 30; }
        }

        void UpdateUi()
        {
            string text;
            if (connected)
            {
                text = "小米电竞鼠标2 · 电量 " + level + "%";
                if (status == 2) text += " · 充电中";
                else if (level < 20) text += " · 电量偏低";
                if (temp >= 0) text += " · " + temp + "℃";
            }
            else if (Stale)
            {
                text = "小米电竞鼠标2 · 上次读数 " + level + "%（鼠标可能已休眠）";
            }
            else
            {
                text = "小米电竞鼠标2 未连接（检查接收器与鼠标开关）";
            }
            tray.Text = text.Length > 63 ? text.Substring(0, 63) : text;

            Icon icon = BuildIcon(connected || Stale ? level : -1, status, connected, Stale);
            tray.Icon = icon;
            if (currentIcon != null) currentIcon.Dispose();
            currentIcon = icon;
        }

        void ShowBalloon()
        {
            if (!tray.Visible) return;
            string body;
            if (connected)
            {
                body = "电量 " + level + "%" + (status == 2 ? "，正在充电" : "") + (temp >= 0 ? "，电池温度 " + temp + "℃" : "");
            }
            else if (Stale)
            {
                body = "暂时读不到数据，显示的是 " + (int)(DateTime.Now - lastGood).TotalMinutes + " 分钟前的读数。";
            }
            else
            {
                body = "没找到接收器或鼠标未开机。请确认 2.4G 接收器已插好、鼠标电源开关已打开。";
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
                    else if (lvl < 20) bg = Color.FromArgb(225, 60, 55);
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
