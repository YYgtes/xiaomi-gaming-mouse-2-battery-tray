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
[assembly: System.Reflection.AssemblyVersion("1.2.2.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.2.2.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("1.2.2")]

namespace MiMouseBattery
{
    // 全程序共用的版本号：直接从程序集读，改 AssemblyVersion 就同步生效
    // 轻量配置：%APPDATA%\MiMouseBatteryTray\settings.ini
    static class Config
    {
        static readonly string Dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MiMouseBatteryTray");
        public static readonly string FilePath = Path.Combine(Dir, "settings.ini");
        static readonly System.Collections.Generic.Dictionary<string, string> map = Load();

        static System.Collections.Generic.Dictionary<string, string> Load()
        {
            System.Collections.Generic.Dictionary<string, string> d =
                new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!File.Exists(FilePath)) return d;
                foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    string s = line.Trim();
                    if (s.Length == 0 || s.StartsWith("#") || s.StartsWith(";")) continue;
                    int eq = s.IndexOf('=');
                    if (eq <= 0) continue;
                    d[s.Substring(0, eq).Trim()] = s.Substring(eq + 1).Trim();
                }
            }
            catch { }
            return d;
        }

        public static int GetInt(string key, int def)
        {
            string v = null;
            int n = 0;
            if (map.ContainsKey(key)) v = map[key];
            if (v != null && int.TryParse(v, out n)) return n;
            return def;
        }

        public static void SetInt(string key, int value)
        {
            map[key] = value.ToString();
            Save();
        }

        public static void Save()
        {
            try
            {
                if (!Directory.Exists(Dir)) Directory.CreateDirectory(Dir);
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# 小米鼠标电量托盘 配置文件（自动生成，删掉就恢复默认）");
                sb.AppendLine("# PollSeconds 刷新间隔秒数 / LowNotify 低电量提醒 1开0关 / WinX WinY 设置窗口位置");
                System.Collections.Generic.Dictionary<string, string>.Enumerator e = map.GetEnumerator();
                while (e.MoveNext())
                    sb.AppendLine(e.Current.Key + "=" + e.Current.Value);
                File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }
    }
    static class Ver
    {
        public static readonly string Text = Detect();

        static string Detect()
        {
            try
            {
                Version v = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
                if (v.Build <= 0) return v.Major + "." + v.Minor;
                return v.Major + "." + v.Minor + "." + v.Build;
            }
            catch { return "1.2.1"; }
        }
    }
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
                if (a == "--status" || a == "-s") Environment.Exit(Cli.RunStatus());
                if (a == "--dpi") Environment.Exit(Cli.RunSetDpi(args.Length > 1 ? args[1] : null, args.Length > 2 ? args[2] : null));
                if (a == "--rate") Environment.Exit(Cli.RunSetRate(args.Length > 1 ? args[1] : null));
                if (a == "--config") Environment.Exit(Cli.RunConfig());
                if (a == "--autostart") Environment.Exit(Cli.RunAutoStart(args.Length > 1 ? args[1] : null));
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

        /* ---------------- 灵敏度(DPI) / 回报率 ---------------- */

        public const byte CmdProfileGet = 0x80;    // 128 读当前配置档
        public const byte CmdDpiMode = 0x2B;       // 43  读档位数量/当前档/模式
        public const byte CmdDpiSetMode = 0x2C;    // 44  写档位数量+模式
        public const byte CmdDpiGet = 0x2D;        // 45  读某一档 DPI
        public const byte CmdDpiSet = 0x2E;        // 46  写某一档 DPI
        public const byte CmdRateGet = 0x25;       // 37  读回报率
        public const byte CmdRateSet = 0x26;       // 38  写回报率

        static byte profileId = 1;

        public struct DpiInfo
        {
            public byte Total;     // 启用档位数量（5 档）
            public byte Mode;      // 2 默认 / 3 性能 / 4 竞技
        }

        public struct DpiLevel
        {
            public byte Index;
            public int Value;      // DPI
            public bool EnableY;   // 是否 X/Y 分开
            public int ValueY;
            public byte R, G, B;   // 该档灯光颜色
        }

        public struct RateInfo
        {
            public byte Code;      // 1/2/4/8/16/32/64 -> 125..8000Hz
            public byte Mode;
            public byte MotionSync;
        }

        /* 带负载的原始读写：负载从第 4 字节开始（[3]=长度） */
        public static byte[] RawEx(byte dev, byte cmd, byte[] payload)
        {
            if (handle == IntPtr.Zero && !Open()) return null;
            byte[] send = new byte[PacketSize];
            send[0] = ReportId;
            send[1] = dev;
            send[2] = cmd;
            if (payload != null)
            {
                int n = payload.Length;
                if (n > PacketSize - 3) n = PacketSize - 3;
                for (int i = 0; i < n; i++) send[3 + i] = payload[i];
            }
            if (!HidD_SetFeature(handle, send, PacketSize)) return null;
            Thread.Sleep(110);
            byte[] rec = new byte[PacketSize];
            rec[0] = ReportId;
            if (!HidD_GetFeature(handle, rec, PacketSize)) return null;
            return rec;
        }

        static bool CmdOk(byte[] r, byte cmd)
        {
            if (r == null || r[2] != cmd) return false;
            byte s = r[1];
            return s == 0 || s == 1 || s == 0x11 || s == 0x60;   // 0x11 = 写入受理
        }

        /* 读当前配置档号（配置档 id 通常为 1） */
        public static byte ProfileId
        {
            get
            {
                if (handle == IntPtr.Zero) return profileId;
                byte[] r = RawEx(preferredDev, CmdProfileGet, null);
                if (CmdOk(r, CmdProfileGet)) profileId = r[4];
                return profileId;
            }
        }

        public static bool TryReadDpiInfo(out DpiInfo info)
        {
            info = new DpiInfo();
            if (handle == IntPtr.Zero && !Open()) return false;
            byte[] r = RawEx(preferredDev, CmdDpiMode, new byte[] { 1, ProfileId });
            if (!CmdOk(r, CmdDpiMode) || r[3] < 3) return false;
            info.Total = r[5];
            info.Mode = r[6];
            if (info.Total == 0 || info.Total > 8) return false;
            return true;
        }

        public static bool TryReadDpiLevel(byte index, out DpiLevel lv)
        {
            lv = new DpiLevel();
            if (handle == IntPtr.Zero && !Open()) return false;
            byte[] r = RawEx(preferredDev, CmdDpiGet, new byte[] { 2, ProfileId, index });
            if (!CmdOk(r, CmdDpiGet) || r[3] < 9) return false;
            lv.Index = r[5];
            lv.Value = r[6] | (r[7] << 8);
            lv.R = r[8];
            lv.G = r[9];
            lv.B = r[10];
            lv.EnableY = r[11] == 1;
            lv.ValueY = r[12] | (r[13] << 8);
            if (lv.Value < 100) return false;
            return true;
        }

        /* 写某一档 DPI，其余字段（颜色、X/Y 分开、Y 值）原样保留；写完回读校验 */
        public static bool TryWriteDpiLevel(byte index, int value, DpiLevel keep)
        {
            if (value < 100 || value > 6000) return false;
            if (handle == IntPtr.Zero && !Open()) return false;
            byte[] p = new byte[] {
                10, ProfileId, index,
                (byte)(value & 0xFF), (byte)((value >> 8) & 0xFF),
                keep.R, keep.G, keep.B,
                (byte)(keep.EnableY ? 1 : 0),
                (byte)(keep.ValueY & 0xFF), (byte)((keep.ValueY >> 8) & 0xFF)
            };
            byte[] r = RawEx(preferredDev, CmdDpiSet, p);
            if (!CmdOk(r, CmdDpiSet)) return false;
            Thread.Sleep(120);
            DpiLevel back;
            if (!TryReadDpiLevel(index, out back)) return false;
            return back.Value == value;
        }

        public static bool TryReadRate(out RateInfo ri)
        {
            ri = new RateInfo();
            if (handle == IntPtr.Zero && !Open()) return false;
            byte[] r = RawEx(preferredDev, CmdRateGet, new byte[] { 1, ProfileId });
            if (!CmdOk(r, CmdRateGet) || r[3] < 5) return false;
            ri.Code = r[6];
            ri.Mode = r[9];
            ri.MotionSync = r[10];
            return ri.Code > 0;
        }

        /* 写回报率，保留原有模式与运动同步；写完回读校验 */
        public static bool TryWriteRate(byte code, byte mode, byte motionSync)
        {
            if (code == 0) return false;
            if (handle == IntPtr.Zero && !Open()) return false;
            byte[] p = new byte[] { 7, ProfileId, 7, code, 0, 0, mode, motionSync };
            byte[] r = RawEx(preferredDev, CmdRateSet, p);
            if (r == null || r[2] != CmdRateSet) return false;
            byte s = r[1];
            if (!(s == 0 || s == 1 || s == 0x11 || s == 0x60)) return false;
            Thread.Sleep(150);
            RateInfo back;
            if (!TryReadRate(out back)) return false;
            return back.Code == code;
        }
    }

    /* ---------------- 档位 / 回报率取值表 ---------------- */
    static class Rates
    {
        public static readonly int[] Hz = { 125, 250, 500, 1000, 2000, 4000, 8000 };
        public static readonly byte[] Code = { 1, 2, 4, 8, 16, 32, 64 };

        public static byte CodeOf(int hz)
        {
            for (int i = 0; i < Hz.Length; i++) if (Hz[i] == hz) return Code[i];
            return 0;
        }

        public static int HzOf(byte code)
        {
            for (int i = 0; i < Code.Length; i++) if (Code[i] == code) return Hz[i];
            return 0;
        }

        public static string Text(byte code)
        {
            int hz = HzOf(code);
            return hz > 0 ? hz + "Hz" : ("未知(" + code + ")");
        }
    }

    static class Dpi
    {
        public const int MinValue = 100;
        public const int MaxValue = 6000;
        public static readonly int[] Presets = { 400, 800, 1000, 1200, 1600, 2000, 2400, 3200, 4000, 4800, 6000 };

        public static string ModeText(byte mode)
        {
            switch (mode)
            {
                case 2: return "默认模式";
                case 3: return "性能模式";
                case 4: return "竞技模式";
                default: return "模式 " + mode;
            }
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
            W("程序版本 : " + Ver.Text);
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
            W("DPI / 回报率 原始报告：");
            byte[] p80 = null;
            byte[] r80 = HidMi.RawEx(1, HidMi.CmdProfileGet, p80);
            W("  cmd=0x80(配置档) -> " + (r80 == null ? "(读取失败)" : BitConverter.ToString(r80)));
            byte[] r2b = HidMi.RawEx(1, HidMi.CmdDpiMode, new byte[] { 1, 1 });
            W("  cmd=0x2B(档位状态) -> " + (r2b == null ? "(读取失败)" : BitConverter.ToString(r2b)));
            byte[] r25 = HidMi.RawEx(1, HidMi.CmdRateGet, new byte[] { 1, 1 });
            W("  cmd=0x25(回报率)   -> " + (r25 == null ? "(读取失败)" : BitConverter.ToString(r25)));
            byte[] r2d = HidMi.RawEx(1, HidMi.CmdDpiGet, new byte[] { 2, 1, 0 });
            W("  cmd=0x2D(档位1)    -> " + (r2d == null ? "(读取失败)" : BitConverter.ToString(r2d)));
            W("");
            int l, s, t;
            BatteryState st;
            bool ok = HidMi.TryReadBattery(out l, out s, out t, out st);
            W("解析结果 : " + (ok ? string.Format("电量 {0}% / 状态 {1} / 温度 {2}℃", l, s, t) : "无有效数据 (" + st + ")"));
            return ok ? 0 : 1;
        }

        public static int RunStatus()
        {
            Begin();
            int l, s, t;
            BatteryState st;
            if (!HidMi.TryReadBattery(out l, out s, out t, out st))
            {
                W("电量   : 读不到（" + (st == BatteryState.NoDevice ? "未检测到接收器" : "鼠标无响应") + "）");
                return 1;
            }
            W("电量   : " + l + "%" + (s == 2 ? "（充电中）" : "") + (t >= 0 ? "，电池温度 " + t + "℃" : ""));

            HidMi.DpiInfo di;
            if (HidMi.TryReadDpiInfo(out di))
            {
                W("档位   : 共 " + di.Total + " 档（" + Dpi.ModeText(di.Mode) + "），按鼠标 DPI 键切换");
                for (byte i = 0; i < di.Total; i++)
                {
                    HidMi.DpiLevel lv;
                    if (HidMi.TryReadDpiLevel(i, out lv))
                        W(string.Format("  档位{0} : {1} DPI", i + 1, lv.Value));
                }
            }
            else W("档位   : 读不到");

            HidMi.RateInfo ri;
            if (HidMi.TryReadRate(out ri))
                W("回报率 : " + Rates.Text(ri.Code) + (ri.MotionSync == 1 ? "（运动同步开）" : ""));
            else W("回报率 : 读不到");
            return 0;
        }

        public static int RunSetDpi(string arg, string levelArg)
        {
            Begin();
            int v = 0;
            try { v = int.Parse((arg == null ? "" : arg.Trim())); }
            catch { }
            if (v < Dpi.MinValue || v > Dpi.MaxValue)
            {
                E("DPI 需在 " + Dpi.MinValue + " ~ " + Dpi.MaxValue + " 之间，例如：--dpi 1600 2");
                return 2;
            }
            HidMi.DpiInfo di;
            if (!HidMi.TryReadDpiInfo(out di)) { E("读不到档位信息（鼠标可能已关机或休眠）"); return 1; }

            int levelNo = 1;
            if (levelArg != null)
            {
                try { levelNo = int.Parse(levelArg.Trim()); }
                catch { levelNo = 0; }
                if (levelNo < 1 || levelNo > di.Total)
                {
                    E("档位号需在 1 ~ " + di.Total + " 之间");
                    return 2;
                }
            }
            byte index = (byte)(levelNo - 1);

            HidMi.DpiLevel lv;
            if (!HidMi.TryReadDpiLevel(index, out lv)) { E("读不到第 " + levelNo + " 档的 DPI"); return 1; }
            bool ok = HidMi.TryWriteDpiLevel(index, v, lv);
            W("第 " + levelNo + " 档 DPI：" + lv.Value + " -> " + v + (ok ? "  已生效" : "  写入失败"));
            if (!ok) { E("写入失败：设备拒绝该数值，或写入后回读不一致"); return 1; }
            return 0;
        }

        public static int RunSetRate(string arg)
        {
            Begin();
            string t = arg == null ? "" : arg.Trim().ToLowerInvariant().Replace("hz", "");
            int hz = 0;
            try { hz = int.Parse(t); }
            catch { }
            byte code = Rates.CodeOf(hz);
            if (code == 0)
            {
                E("回报率只支持 125 / 250 / 500 / 1000 / 2000 / 4000 / 8000 Hz，例如：--rate 1000");
                return 2;
            }
            HidMi.RateInfo ri;
            if (!HidMi.TryReadRate(out ri)) { E("读不到当前回报率（鼠标可能已关机或休眠）"); return 1; }
            if (hz > 1000 && ri.Mode == 2) { E("当前为默认模式，最高 1000Hz；请先在网页驱动里切到性能/竞技模式"); return 3; }
            if (hz == 8000 && ri.Mode == 3) { E("当前为性能模式，不支持 8000Hz；请先切到竞技模式"); return 3; }
            bool ok = HidMi.TryWriteRate(code, ri.Mode, ri.MotionSync);
            W("回报率：" + Rates.Text(ri.Code) + " -> " + hz + "Hz" + (ok ? "  已生效" : "  写入失败"));
            if (!ok) { E("写入失败：设备拒绝，或写入后回读不一致"); return 1; }
            return 0;
        }

        public static int RunAutoStart(string arg)
        {
            Begin();
            string t = arg == null ? "" : arg.Trim().ToLowerInvariant();
            if (t == "" || t == "status" || t == "?")
            {
                bool hasValue = TrayApp.AutoStartRaw().Length > 0;
                bool active = TrayApp.AutoStartActive();
                byte[] blob = TrayApp.ApprovedBlob();
                string state = !hasValue ? "未开启（菜单里不打勾）"
                             : !active ? "已被禁用（StartupApproved 标记为 03，菜单里不打勾）"
                             : "已开启（菜单里会打勾）";
                W("开机自动启动：" + state);
                W("注册表项    ：HKCU\\" + TrayApp.RunKeyPath + "\\" + TrayApp.RunValueName);
                W("当前值      ：" + (hasValue ? TrayApp.AutoStartRaw() : "（无）"));
                W("启用标记    ：" + (blob == null
                    ? (hasValue ? "（无，下次启动会自动补 02）" : "（无）")
                    : (blob[0] == 0x02 ? "02 …（已启用）" : blob[0].ToString("X2") + " …（已被禁用）")));
                if (!hasValue) W("任务管理器  ：未开启，启动列表里不会出现");
                else if (!active) W("任务管理器  ：显示为「已禁用」（你自己关的，程序不会擅自改回来）");
                else W("任务管理器  ：会列为「已启用」");
                if (hasValue && !TrayApp.AutoStartPointsHere())
                    W("注意        ：该项指向的不是当前这个 exe，菜单打开时会自动改回当前路径");
                return 0;
            }
            if (t == "on" || t == "1" || t == "true")
            {
                TrayApp.SetAutoStart(true);
                bool ok = TrayApp.AutoStartActive() && TrayApp.AutoStartPointsHere();
                W("开机自动启动：" + (ok ? "已开启" : "开启失败"));
                return ok ? 0 : 1;
            }
            if (t == "off" || t == "0" || t == "false")
            {
                TrayApp.SetAutoStart(false);
                bool ok = TrayApp.AutoStartRaw().Length == 0 && TrayApp.ApprovedBlob() == null;
                W("开机自动启动：" + (ok ? "已关闭（Run 值与启用标记都已删除）" : "关闭失败"));
                return ok ? 0 : 1;
            }
            E("用法：--autostart            查看是否开启");
            E("      --autostart on|off     开启 / 关闭");
            return 2;
        }

        public static int RunConfig()
        {
            W("配置文件 : " + Config.FilePath + (File.Exists(Config.FilePath) ? "（存在）" : "（还没生成，运行一次托盘程序即可）"));
            W("刷新间隔 : " + Config.GetInt("PollSeconds", 10) + " 秒");
            W("低电量提醒: " + (Config.GetInt("LowNotify", 1) != 0 ? "开" : "关"));
            int wx = Config.GetInt("WinX", -1);
            int wy = Config.GetInt("WinY", -1);
            W("设置窗口 : " + (wx >= 0 && wy >= 0 ? ("记住位置 " + wx + "," + wy) : "还没记录，下次打开会居中"));
            return 0;
        }

        public static int RunHelp()
        {
            Begin();
            W("小米鼠标电量托盘 v" + Ver.Text + " —— 小米电竞鼠标 2（Mi Gaming Mouse 2）任务栏电量 / DPI / 回报率");
            W("");
            W("用法：");
            W("  小米鼠标电量.exe              正常启动，常驻托盘（默认）");
            W("  小米鼠标电量.exe --once       只读一次电量，输出百分比后退出（读不到输出 -1）");
            W("  小米鼠标电量.exe --status     输出电量、各档 DPI、档位数量、回报率");
            W("  小米鼠标电量.exe --dpi 1600   把第 1 档 DPI 改成 1600（100~6000）");
            W("  小米鼠标电量.exe --dpi 1600 3 把第 3 档 DPI 改成 1600");
            W("  小米鼠标电量.exe --rate 1000  把回报率改成 1000Hz（125/250/500/1000/2000/4000/8000）");
            W("  小米鼠标电量.exe --autostart 查看是否已设为开机自动启动");
            W("  小米鼠标电量.exe --autostart on|off  开启 / 关闭开机自动启动");
            W("  小米鼠标电量.exe --config    查看配置文件位置和当前设置");
            W("  小米鼠标电量.exe --debug      打印原始 HID 报告，便于适配其它型号时排查");
            W("  小米鼠标电量.exe --help       显示本帮助");
            W("");
            W("说明：DPI 改动只作用于指定档位（默认第 1 档）；切换档位请按鼠标上的 DPI 键。");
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
        public event EventHandler VisualChanged;   // 主题/配色变了，图标要重画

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
            // 0x001A = WM_SETTINGCHANGE，0x031A = WM_THEMECHANGED：任务栏明暗变了要换字色
            if ((m.Msg == 0x001A || m.Msg == 0x031A) && VisualChanged != null)
            {
                try { VisualChanged(this, EventArgs.Empty); } catch { }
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
        const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        const string AppName = "MiMouseBatteryTray";

        const string IconFont = "Segoe UI Black";
        const string RepoUrl = "https://github.com/YYgtes/xiaomi-gaming-mouse-2-battery-tray";

        internal static string RunKeyPath { get { return RunKey; } }
        internal static string RunValueName { get { return AppName; } }

        const int LowBatteryThreshold = 20;
        const int LowBatteryReset = 25;

        readonly NotifyIcon tray = new NotifyIcon();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        readonly System.Windows.Forms.Timer debounce = new System.Windows.Forms.Timer();
        readonly System.Windows.Forms.Timer retry = new System.Windows.Forms.Timer();
        readonly ToolStripMenuItem autoItem;
        DeviceWatcher watcher;
        Icon currentIcon;

        int pollSeconds = 10;          // 正常刷新间隔，可在右键菜单改，自动存进 settings.ini
        bool lowNotify = true;         // 低电量气泡提醒开关，同样持久化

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

            ToolStripMenuItem tuning = new ToolStripMenuItem("灵敏度 (DPI) 与回报率…");
            tuning.Click += delegate { OpenTuning(); };
            menu.Items.Add(tuning);

            // 刷新间隔与低电量提醒：选择会写进 settings.ini，下次启动自动恢复
            pollSeconds = ClampPoll(Config.GetInt("PollSeconds", 10));
            lowNotify = Config.GetInt("LowNotify", 1) != 0;
            if (!File.Exists(Config.FilePath))
            {
                Config.SetInt("PollSeconds", pollSeconds);
                Config.SetInt("LowNotify", lowNotify ? 1 : 0);
            }

            ToolStripMenuItem intervalMenu = new ToolStripMenuItem("刷新间隔");
            int[] pollOptions = new int[] { 10, 30, 60 };
            ToolStripMenuItem[] pollItems = new ToolStripMenuItem[pollOptions.Length];
            for (int i = 0; i < pollOptions.Length; i++)
            {
                int sec = pollOptions[i];
                ToolStripMenuItem it = new ToolStripMenuItem(sec + " 秒");
                it.Checked = (pollSeconds == sec);
                it.Click += delegate
                {
                    pollSeconds = sec;
                    Config.SetInt("PollSeconds", sec);
                    for (int k = 0; k < pollItems.Length; k++)
                        pollItems[k].Checked = (pollOptions[k] == sec);
                    timer.Interval = Connected ? pollSeconds * 1000 : 2500;
                    RefreshNow(false);
                };
                pollItems[i] = it;
                intervalMenu.DropDownItems.Add(it);
            }
            menu.Items.Add(intervalMenu);

            ToolStripMenuItem notifyItem = new ToolStripMenuItem("低电量提醒（低于 20% 弹气泡）");
            notifyItem.CheckOnClick = true;
            notifyItem.Checked = lowNotify;
            notifyItem.Click += delegate
            {
                lowNotify = notifyItem.Checked;
                Config.SetInt("LowNotify", lowNotify ? 1 : 0);
                if (lowNotify) lowWarned = false;
            };
            menu.Items.Add(notifyItem);

            autoItem = new ToolStripMenuItem("开机自动启动");
            autoItem.CheckOnClick = true;                 // 点击要能自己翻转勾，否则永远取消不掉
            autoItem.Checked = AutoStartActive();
            autoItem.Click += delegate
            {
                // 以注册表真实状态为准：当前是开的就关，是关的就开
                SetAutoStart(!AutoStartActive());
                autoItem.Checked = AutoStartActive();
            };
            menu.Items.Add(autoItem);

            // 每次打开菜单都按注册表里的真实状态重画勾选，避免状态过期
            menu.Opening += delegate
            {
                if (AutoStartRaw().Length > 0 && !AutoStartPointsHere()) RepairAutoStartPath();
                if (AutoStartRaw().Length > 0) MarkApprovedIfMissing();
                autoItem.Checked = AutoStartActive();
            };

            ToolStripMenuItem about = new ToolStripMenuItem("关于 · v" + Ver.Text);
            about.Click += delegate
            {
                MessageBox.Show(
                    "小米鼠标电量托盘  v" + Ver.Text + "\n\n" +
                    "适配型号：小米电竞鼠标 2（Mi Gaming Mouse 2）\n" +
                    "接收器：Mi Gaming Mouse 2 Receiver\n" +
                    "USB ID：VID_2717 / PID_5111\n\n" +
                    "命令行：--once 读电量、--status 查 DPI/回报率\n" +
                    "--dpi 1600 改当前档 DPI、--rate 1000 改回报率\n\n" +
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
                retry.Stop();
                tray.Visible = false;
                tray.Dispose();
                if (watcher != null) watcher.Dispose();
                HidMi.Close();
                ExitThread();
            };
            menu.Items.Add(exit);

            tray.ContextMenuStrip = menu;

            // 自启项指向旧路径（程序被移动过）时，启动后就顺手修回当前路径
            if (AutoStartRaw().Length > 0 && !AutoStartPointsHere()) RepairAutoStartPath();
            if (AutoStartRaw().Length > 0) MarkApprovedIfMissing();
            tray.Text = "正在读取电量…";
            tray.Icon = BuildIcon(-1, -1, false, false);
            tray.Visible = true;
            tray.MouseClick += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) ShowBalloon();
            };

            timer.Interval = pollSeconds * 1000;
            timer.Tick += delegate { if (!Connected) StartProbe(); else RefreshNow(false); };
            timer.Start();

            debounce.Interval = 600;
            debounce.Tick += delegate { debounce.Stop(); StartProbe(); };

            retry.Tick += delegate { retry.Stop(); StepProbe(); };

            try
            {
                watcher = new DeviceWatcher();
                watcher.Changed += delegate { OnDeviceChanged(); };
                watcher.VisualChanged += delegate { UpdateUi(); };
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

        // 换模式（USB 有线 -> 2.4G）时设备要重新枚举/重新配对，几秒内读不到很正常。
        // 所以插拔事件后不读一次就拉倒，而是按下面的节奏持续补试，直到读到为止。
        static readonly int[] ProbeSteps = { 800, 1500, 2500, 4000, 6000, 9000, 12000 };
        int probeIndex = 0;

        void StartProbe()
        {
            retry.Stop();
            probeIndex = 0;
            HidMi.Close();          // 丢掉旧句柄，逼它重新枚举设备路径
            RefreshNow(false);
            if (Connected) return;
            ScheduleNextProbe();
        }

        void StepProbe()
        {
            HidMi.Close();
            RefreshNow(false);
            if (Connected) { probeIndex = 0; return; }
            ScheduleNextProbe();
        }

        void ScheduleNextProbe()
        {
            if (probeIndex >= ProbeSteps.Length) return;
            retry.Interval = ProbeSteps[probeIndex];
            probeIndex++;
            retry.Start();
        }

        void RefreshNow(bool manual)
        {
            int l, s, t;
            BatteryState st;
            bool wasConnected = Connected;
            int prevLevel = level;
            bool ok = HidMi.TryReadBattery(out l, out s, out t, out st);
            state = st;
            if (ok)
            {
                // 刚连上（尤其从关机状态唤醒）的头一包常是占位值，实测会出现先跳 100% 再回真实电量。
                // 所以读数可疑时多读两遍，等它稳定了再显示，避免任务栏上闪一下假数字。
                bool suspect = !wasConnected
                    || (prevLevel >= 0 && l > prevLevel + 15)
                    || (l == 100 && prevLevel >= 0 && prevLevel < 95);
                if (suspect)
                {
                    int tries = (!wasConnected && l == 100) ? 5 : 2;
                    for (int i = 0; i < tries; i++)
                    {
                        Thread.Sleep(400);
                        int l2, s2, t2;
                        BatteryState st2;
                        if (!HidMi.TryReadBattery(out l2, out s2, out t2, out st2) || st2 != BatteryState.Ok) continue;
                        bool moved = l2 != l;
                        l = l2;
                        s = s2;
                        t = t2;
                        if (!moved) break;   // 两次读数一致就认为稳定了
                    }
                }
                level = l;
                status = s;
                temp = t;
                lastGood = DateTime.Now;
                if (!wasConnected) probeIndex = 0;
            }
            // 读不到时轮询缩到 2.5 秒，鼠标一开机就能马上读到；正常时 10 秒一读，
            // 这样关机/开机之间最多也就 10 秒的空档，不必干等半分钟。
            int want = ok ? pollSeconds * 1000 : 2500;
            if (timer.Interval != want) timer.Interval = want;
            CheckLowBattery();
            UpdateUi();
            if (manual && tray.Visible) ShowBalloon();
        }

        static int ClampPoll(int sec)
        {
            if (sec < 5 || sec > 120) return 10;
            return sec;
        }

        static bool IsOnScreen(int x, int y)
        {
            Rectangle vs = SystemInformation.VirtualScreen;
            return x >= vs.Left - 40 && x <= vs.Right - 120 && y >= vs.Top - 10 && y <= vs.Bottom - 80;
        }

        void OpenTuning()
        {
            using (SettingsForm f = new SettingsForm())
            {
                f.ShowDialog();
            }
            RefreshNow(false);
        }

        void CheckLowBattery()
        {
            if (!lowNotify) return;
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
            using (Bitmap bmp = RenderIcon(lvl, st, ok, stale, size))
            {
                IntPtr h = bmp.GetHicon();
                Icon ic = (Icon)Icon.FromHandle(h).Clone();
                DestroyIcon(h);
                return ic;
            }
        }

        // 托盘图标：只写数字，透明底，不再用底色区分。低于 20% 时字变红
        internal static Bitmap RenderIcon(int lvl, int st, bool ok, bool stale, int size)
        {
            Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAlias;
                g.Clear(Color.Transparent);

                bool lightBar = LightTaskbar();
                Color fg;
                if (!ok || lvl < 0)
                    fg = lightBar ? Color.FromArgb(105, 105, 105) : Color.FromArgb(175, 175, 175);
                else if (lvl < LowBatteryThreshold)
                    fg = lightBar ? Color.FromArgb(196, 30, 30) : Color.FromArgb(255, 72, 72);
                else
                    fg = lightBar ? Color.FromArgb(26, 26, 26) : Color.FromArgb(245, 245, 245);
                if (ok && stale) fg = Color.FromArgb(150, fg);

                string text = !ok ? "?" : (lvl < 0 ? "--" : lvl.ToString());
                RectangleF area = new RectangleF(0, 0, size, size);

                Font font = null;
                try
                {
                    StringFormat sf = new StringFormat(StringFormat.GenericTypographic);
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    sf.FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip;

                    float f = size * 1.05f;
                    while (true)
                    {
                        Font cand = new Font(IconFont, f, FontStyle.Bold, GraphicsUnit.Pixel);
                        SizeF sz = g.MeasureString(text, cand, new PointF(0, 0), sf);
                        float marginW = text.Length >= 3 ? Math.Max(3.2f, size * 0.24f) : 0.4f;
                        if ((sz.Width <= size - marginW && sz.Height <= size + 0.5f) || f <= 3.5f)
                        {
                            font = cand;
                            break;
                        }
                        cand.Dispose();
                        f -= 0.5f;
                    }

                    using (SolidBrush tb = new SolidBrush(fg))
                    {
                        g.DrawString(text, font, tb, area, sf);
                    }
                    sf.Dispose();
                }
                finally
                {
                    if (font != null) font.Dispose();
                }
            }
            return bmp;
        }

        // 任务栏是浅色还是深色：决定数字用深色还是浅色，否则会跟任务栏糊在一起
        static bool LightTaskbar()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (k == null) return false;
                    object v = k.GetValue("SystemUsesLightTheme");
                    return v is int && (int)v == 1;
                }
            }
            catch { return false; }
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

        internal static bool IsAutoStart()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k != null && k.GetValue(AppName) != null;
            }
            catch { return false; }
        }

        internal static string CurrentCommand()
        {
            return "\"" + Application.ExecutablePath + "\"";
        }

        // 读注册表里的路径，判断是否还是「这个 exe」
        internal static string AutoStartRaw()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                {
                    if (k == null) return "";
                    object v = k.GetValue(AppName);
                    return v == null ? "" : v.ToString().Trim();
                }
            }
            catch { return ""; }
        }

        internal static bool AutoStartPointsHere()
        {
            string s = AutoStartRaw();
            if (s.Length == 0) return false;
            return s.Trim('"').Equals(Application.ExecutablePath, StringComparison.OrdinalIgnoreCase);
        }

        // 程序被移动过之后，把自启项重新指向当前 exe
        internal static void RepairAutoStartPath()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (k == null) return;
                    if (k.GetValue(AppName) == null) return;
                    k.SetValue(AppName, CurrentCommand());
                }
                MarkApprovedIfMissing();
            }
            catch { }
        }

        // 任务管理器 / 设置里的「启动」列表认的是 StartupApproved 里的二进制状态：
        // 02 00 00 ... = 已启用，03 ... = 已被禁用；没有这个值时不保证在列表里显示
        internal static void MarkApproved(bool on)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(ApprovedKey))
                {
                    if (k == null) return;
                    if (on)
                    {
                        byte[] blob = new byte[12];
                        blob[0] = 0x02;
                        k.SetValue(AppName, blob, RegistryValueKind.Binary);
                    }
                    else k.DeleteValue(AppName, false);
                }
            }
            catch { }
        }

        internal static bool IsApprovedEnabled()
        {
            byte[] b = ApprovedBlob();
            return b != null && b.Length > 0 && b[0] == 0x02;
        }

        internal static byte[] ApprovedBlob()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(ApprovedKey))
                {
                    if (k == null) return null;
                    return k.GetValue(AppName) as byte[];
                }
            }
            catch { return null; }
        }

        // 真正「会不会开机启动」：Run 值存在，且没有被任务管理器/设置标记成禁用（03）
        internal static bool AutoStartActive()
        {
            if (AutoStartRaw().Length == 0) return false;
            byte[] b = ApprovedBlob();
            if (b != null && b.Length > 0 && b[0] != 0x02) return false;  // 03 = 已被禁用
            return true;
        }

        // 只在缺少标记时补一个「启用」，绝不覆盖 03（否则用户在任务管理器里禁用会被程序改回来）
        internal static void MarkApprovedIfMissing()
        {
            if (ApprovedBlob() != null) return;
            MarkApproved(true);
        }

        internal static void SetAutoStart(bool on)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (k == null)
                        throw new Exception("打不开注册表启动项");
                    if (on) k.SetValue(AppName, CurrentCommand());
                    else k.DeleteValue(AppName, false);
                }
                if (on) MarkApproved(true);
                else MarkApproved(false);
            }
            catch (Exception ex)
            {
                MessageBox.Show("设置开机自启失败：" + ex.Message, "小米电竞鼠标 2 电量");
            }
        }
    }

    /* ---------------- 灵敏度(DPI) / 回报率 设置窗口 ---------------- */
    class SettingsForm : Form
    {
        const int MaxLevels = 5;

        readonly Label head = new Label();
        readonly Label[] nowLabels = new Label[MaxLevels];
        readonly ComboBox[] dpiBoxes = new ComboBox[MaxLevels];
        readonly ComboBox rateBox = new ComboBox();
        readonly Label rateNow = new Label();
        readonly Label hint = new Label();

        HidMi.DpiInfo info;
        readonly HidMi.DpiLevel[] levels = new HidMi.DpiLevel[MaxLevels];
        HidMi.RateInfo rate;
        bool ok;

        public SettingsForm()
        {
            Text = "小米电竞鼠标 2 · 灵敏度与回报率";
            ClientSize = new Size(430, 462);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ShowIcon = false;
            BackColor = Color.White;

            head.SetBounds(14, 12, 402, 24);
            head.Font = new Font(Font, FontStyle.Bold);
            Controls.Add(head);

            GroupBox dpiGroup = new GroupBox();
            dpiGroup.Text = "各档 DPI（这里改数值，切档请按鼠标上的 DPI 键）";
            dpiGroup.SetBounds(14, 42, 402, 268);
            Controls.Add(dpiGroup);

            for (int i = 0; i < MaxLevels; i++)
            {
                Label l1 = new Label();
                l1.Text = "档位" + (i + 1);
                l1.SetBounds(14, 28 + i * 44, 46, 22);
                dpiGroup.Controls.Add(l1);

                ComboBox cb = new ComboBox();
                cb.DropDownStyle = ComboBoxStyle.DropDownList;
                cb.SetBounds(64, 24 + i * 44, 120, 24);
                dpiGroup.Controls.Add(cb);
                dpiBoxes[i] = cb;

                Label l2 = new Label();
                l2.Text = "";
                l2.SetBounds(196, 28 + i * 44, 190, 22);
                dpiGroup.Controls.Add(l2);
                nowLabels[i] = l2;
            }

            GroupBox rateGroup = new GroupBox();
            rateGroup.Text = "回报率（每秒向电脑上报的次数）";
            rateGroup.SetBounds(14, 318, 402, 76);
            Controls.Add(rateGroup);

            rateBox.DropDownStyle = ComboBoxStyle.DropDownList;
            rateBox.SetBounds(14, 28, 120, 24);
            rateGroup.Controls.Add(rateBox);

            rateNow.SetBounds(146, 32, 240, 22);
            rateGroup.Controls.Add(rateNow);

            hint.SetBounds(14, 400, 402, 34);
            hint.ForeColor = Color.FromArgb(90, 90, 90);
            hint.Text = "改完按鼠标上的 DPI 键切到该档即生效；默认模式最高 1000Hz，性能模式不支持 8000Hz。";
            Controls.Add(hint);

            Button apply = new Button();
            apply.Text = "应用";
            apply.SetBounds(150, 432, 80, 26);
            apply.Click += delegate { Apply(); };
            Controls.Add(apply);

            Button reload = new Button();
            reload.Text = "重新读取";
            reload.SetBounds(238, 432, 80, 26);
            reload.Click += delegate { LoadState(); };
            Controls.Add(reload);

            Button close = new Button();
            close.Text = "关闭";
            close.SetBounds(326, 432, 80, 26);
            close.Click += delegate { Close(); };
            Controls.Add(close);

            LoadState();
        }

        void LoadState()
        {
            Cursor = Cursors.WaitCursor;
            try
            {
                ok = HidMi.TryReadDpiInfo(out info);
                if (ok)
                {
                    if (info.Total > MaxLevels) info.Total = (byte)MaxLevels;
                }
                for (int i = 0; i < MaxLevels; i++)
                {
                    levels[i] = new HidMi.DpiLevel();
                    if (ok && i < info.Total) HidMi.TryReadDpiLevel((byte)i, out levels[i]);
                }
                ok = ok && levels[0].Value > 0;
                HidMi.TryReadRate(out rate);

                if (!ok)
                {
                    head.Text = "读不到设备：请确认鼠标已开机，并试拔插一次接收器";
                    head.ForeColor = Color.Firebrick;
                    for (int i = 0; i < MaxLevels; i++)
                    {
                        dpiBoxes[i].Enabled = false;
                        nowLabels[i].Text = "";
                    }
                    rateBox.Enabled = false;
                    rateNow.Text = "读不到";
                    return;
                }

                head.ForeColor = Color.Black;
                head.Text = "共 " + info.Total + " 档 · " + Dpi.ModeText(info.Mode) + " · 用鼠标 DPI 键切换档位";

                for (int i = 0; i < MaxLevels; i++)
                {
                    FillDpiBox(dpiBoxes[i], levels[i].Value);
                    if (i < info.Total && levels[i].Value > 0)
                    {
                        nowLabels[i].Text = "现 " + levels[i].Value + " DPI";
                        nowLabels[i].ForeColor = Color.FromArgb(110, 110, 110);
                        dpiBoxes[i].Enabled = true;
                    }
                    else
                    {
                        nowLabels[i].Text = "该档未启用";
                        nowLabels[i].ForeColor = Color.FromArgb(160, 160, 160);
                        dpiBoxes[i].Enabled = false;
                    }
                }

                FillRateBox(rateBox, Rates.HzOf(rate.Code));
                rateNow.Text = "当前 " + Rates.Text(rate.Code) + (rate.MotionSync == 1 ? "（运动同步开）" : "");
                rateBox.Enabled = true;
            }
            finally { Cursor = Cursors.Default; }
        }

        static void FillDpiBox(ComboBox cb, int current)
        {
            cb.Items.Clear();
            bool has = false;
            for (int i = 0; i < Dpi.Presets.Length; i++)
            {
                cb.Items.Add(Dpi.Presets[i] + " DPI");
                if (Dpi.Presets[i] == current) has = true;
            }
            if (current > 0 && !has) cb.Items.Add(current + " DPI");
            cb.SelectedItem = current + " DPI";
            if (cb.SelectedIndex < 0) cb.SelectedIndex = 0;
        }

        static void FillRateBox(ComboBox cb, int current)
        {
            cb.Items.Clear();
            for (int i = 0; i < Rates.Hz.Length; i++) cb.Items.Add(Rates.Hz[i] + " Hz");
            if (current > 0) cb.SelectedItem = current + " Hz";
            if (cb.SelectedIndex < 0) cb.SelectedIndex = 0;
        }

        static int ComboNumber(ComboBox cb)
        {
            string s = cb.SelectedItem == null ? "" : cb.SelectedItem.ToString();
            int n = 0;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c >= '0' && c <= '9') n = n * 10 + (c - '0');
                else if (n > 0) break;
            }
            return n;
        }

        void Apply()
        {
            if (!ok)
            {
                MessageBox.Show("还没读到设备状态，先点「重新读取」。", "小米电竞鼠标 2");
                return;
            }

            Cursor = Cursors.WaitCursor;
            int changed = 0;
            string errs = "";
            try
            {
                for (int i = 0; i < info.Total && i < MaxLevels; i++)
                {
                    if (!dpiBoxes[i].Enabled) continue;
                    int want = ComboNumber(dpiBoxes[i]);
                    if (want < Dpi.MinValue || want > Dpi.MaxValue)
                    {
                        errs += "档位" + (i + 1) + "：数值需在 " + Dpi.MinValue + "~" + Dpi.MaxValue + "\r\n";
                        continue;
                    }
                    if (want == levels[i].Value) continue;
                    if (HidMi.TryWriteDpiLevel((byte)i, want, levels[i])) changed++;
                    else errs += "档位" + (i + 1) + "：写入失败\r\n";
                }
                int wantHz = ComboNumber(rateBox);
                byte code = Rates.CodeOf(wantHz);
                if (code == 0) errs += "回报率：不支持的数值\r\n";
                else if (code != rate.Code)
                {
                    if (HidMi.TryWriteRate(code, rate.Mode, rate.MotionSync)) changed++;
                    else errs += "回报率：写入失败（默认模式最高 1000Hz，性能模式不支持 8000Hz）\r\n";
                }
            }
            finally { Cursor = Cursors.Default; }

            LoadState();

            if (errs.Length == 0)
            {
                MessageBox.Show("已写入 " + changed + " 项修改，立即生效。\r\n可用 小米鼠标电量.exe --status 复查。",
                    "小米电竞鼠标 2", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                MessageBox.Show("以下修改没有成功：\r\n\r\n" + errs + "\r\n请确认鼠标已开机、未被网页驱动占用后重试。",
                    "小米电竞鼠标 2", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }
}
