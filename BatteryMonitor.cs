// BatteryMonitor — показывает заряд беспроводных устройств (Bluetooth, Xbox, PlayStation).
// Сборка: build.bat  (нужен только встроенный в Windows .NET Framework 4)
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

[assembly: System.Reflection.AssemblyTitle("Battery Monitor")]

public class DeviceBattery {
    public string Name;
    public int Percent;        // 0..100
    public string Source;      // Bluetooth / Xbox / PlayStation / HID
    public bool Charging;
    public ulong BtAddress;    // адрес Bluetooth (0 — неизвестен)
    public bool BtLe;          // Bluetooth LE — Windows не умеет отключать такие устройства обычной командой
    public bool CanDisconnect { get { return BtAddress != 0 && !BtLe; } }
    public string Key { get { return Source + "|" + Name; } }

    public static ulong ParseAddress(string s) {
        if (s == null) return 0;
        var m = System.Text.RegularExpressions.Regex.Match(s, @"([0-9A-Fa-f]{2}[:\-]?){5}[0-9A-Fa-f]{2}(?=(_C0+)?$)");
        if (!m.Success) return 0;
        string hex = System.Text.RegularExpressions.Regex.Replace(m.Value, "[^0-9A-Fa-f]", "");
        return hex.Length == 12 ? Convert.ToUInt64(hex, 16) : 0;
    }
}

// ---------------------------------------------------------------- Native
static class Native {
    [StructLayout(LayoutKind.Sequential)] public struct DEVPROPKEY { public Guid fmtid; public uint pid; }
    [StructLayout(LayoutKind.Sequential)] public struct SP_DEVINFO_DATA { public int cbSize; public Guid ClassGuid; public uint DevInst; public IntPtr Reserved; }
    [StructLayout(LayoutKind.Sequential)] public struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid g; public int flags; public IntPtr r; }
    [StructLayout(LayoutKind.Sequential)] public struct HIDP_CAPS {
        public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes, NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices,
            NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices,
            NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
    }
    [StructLayout(LayoutKind.Sequential)] public struct XINPUT_BATTERY_INFORMATION { public byte BatteryType, BatteryLevel; }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SetupDiGetClassDevs(IntPtr guid, string enumerator, IntPtr hwnd, int flags);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SetupDiGetClassDevs(ref Guid guid, string enumerator, IntPtr hwnd, int flags);
    [DllImport("setupapi.dll")] public static extern bool SetupDiEnumDeviceInfo(IntPtr set, int index, ref SP_DEVINFO_DATA data);
    [DllImport("setupapi.dll")] public static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] public static extern bool SetupDiGetDeviceProperty(IntPtr set, ref SP_DEVINFO_DATA data, ref DEVPROPKEY key, out uint type, byte[] buf, int size, out int req, int flags);
    [DllImport("setupapi.dll")] public static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, int i, ref SP_DEVICE_INTERFACE_DATA data);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] public static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref SP_DEVICE_INTERFACE_DATA d, IntPtr detail, int size, out int req, IntPtr di);

    [DllImport("hid.dll")] public static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("hid.dll")] public static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr p);
    [DllImport("hid.dll")] public static extern bool HidD_FreePreparsedData(IntPtr p);
    [DllImport("hid.dll")] public static extern int HidP_GetCaps(IntPtr p, out HIDP_CAPS c);
    [DllImport("hid.dll")] public static extern int HidP_GetValueCaps(int type, [Out] byte[] caps, ref ushort len, IntPtr p);
    [DllImport("hid.dll")] public static extern int HidP_GetUsageValue(int type, ushort page, ushort link, ushort usage, out uint value, IntPtr p, byte[] report, int len);
    [DllImport("hid.dll")] public static extern bool HidD_GetFeature(SafeFileHandle h, byte[] buf, int len);
    [DllImport("hid.dll")] public static extern bool HidD_GetInputReport(SafeFileHandle h, byte[] buf, int len);
    [DllImport("hid.dll", CharSet = CharSet.Unicode)] public static extern bool HidD_GetProductString(SafeFileHandle h, byte[] buf, int len);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern SafeFileHandle CreateFile(string n, uint access, uint share, IntPtr sa, uint disp, uint flags, IntPtr t);

    [DllImport("xinput1_4.dll")] public static extern int XInputGetBatteryInformation(int user, byte devType, out XINPUT_BATTERY_INFORMATION b);
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] public static extern bool SetupDiGetDeviceInstanceId(IntPtr set, ref SP_DEVINFO_DATA d, System.Text.StringBuilder id, int size, out int req);
    [DllImport("hid.dll")] public static extern bool HidD_GetSerialNumberString(SafeFileHandle h, byte[] buf, int len);

    [StructLayout(LayoutKind.Sequential)] struct BLUETOOTH_FIND_RADIO_PARAMS { public int dwSize; }
    [DllImport("bthprops.cpl", SetLastError = true)] static extern IntPtr BluetoothFindFirstRadio(ref BLUETOOTH_FIND_RADIO_PARAMS p, out IntPtr radio);
    [DllImport("bthprops.cpl")] static extern bool BluetoothFindRadioClose(IntPtr find);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool DeviceIoControl(IntPtr h, uint code, ref ulong inBuf, int inLen, IntPtr outBuf, int outLen, out int ret, IntPtr ov);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    // Разорвать Bluetooth-соединение — геймпад после этого выключается (IOCTL_BTH_DISCONNECT_DEVICE)
    public static bool BluetoothDisconnect(ulong address) {
        var p = new BLUETOOTH_FIND_RADIO_PARAMS { dwSize = 4 }; IntPtr radio;
        IntPtr find = BluetoothFindFirstRadio(ref p, out radio);
        if (find == IntPtr.Zero) return false;
        BluetoothFindRadioClose(find);
        int ret; bool ok = DeviceIoControl(radio, 0x41000C, ref address, 8, IntPtr.Zero, 0, out ret, IntPtr.Zero);
        CloseHandle(radio);
        return ok;
    }

    public static readonly Guid BtBatteryFmt = new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5");   // DEVPKEY_Bluetooth_Battery, pid 2
    public static readonly Guid ConnectedFmt = new Guid("83DA6326-97A6-4088-9453-A1923F573B29");   // pid 15 = is connected
    public static readonly Guid DeviceFmt    = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0");   // pid 14 FriendlyName, pid 2 DeviceDesc

    public static List<string> HidPaths() {
        var res = new List<string>();
        Guid g; HidD_GetHidGuid(out g);
        IntPtr set = SetupDiGetClassDevs(ref g, null, IntPtr.Zero, 0x12); // PRESENT | DEVICEINTERFACE
        if (set == new IntPtr(-1)) return res;
        try {
            var d = new SP_DEVICE_INTERFACE_DATA(); d.cbSize = Marshal.SizeOf(d);
            for (int i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref d); i++) {
                int req; SetupDiGetDeviceInterfaceDetail(set, ref d, IntPtr.Zero, 0, out req, IntPtr.Zero);
                if (req <= 0) continue;
                IntPtr buf = Marshal.AllocHGlobal(req);
                try {
                    Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                    if (SetupDiGetDeviceInterfaceDetail(set, ref d, buf, req, out req, IntPtr.Zero))
                        res.Add(Marshal.PtrToStringUni(new IntPtr(buf.ToInt64() + 4)));
                } finally { Marshal.FreeHGlobal(buf); }
            }
        } finally { SetupDiDestroyDeviceInfoList(set); }
        return res;
    }
}

// ---------------------------------------------------------------- Scanners
static class Scanner {
    public static List<DeviceBattery> ScanAll() {
        var list = new List<DeviceBattery>();
        Try(delegate { ScanBluetooth(list); });
        Try(delegate { ScanPlayStation(list); });
        Try(delegate { ScanXInput(list); });
        Try(delegate { ScanHidBatteryUsage(list); });
        list.Sort(delegate (DeviceBattery a, DeviceBattery b) { return a.Percent.CompareTo(b.Percent); });
        return list;
    }
    static void Try(ThreadStart a) { try { a(); } catch { } }

    // --- Bluetooth: то же значение, что Windows показывает в «Параметры → Bluetooth»
    static void ScanBluetooth(List<DeviceBattery> list) {
        IntPtr set = Native.SetupDiGetClassDevs(IntPtr.Zero, null, IntPtr.Zero, 0x6); // ALLCLASSES | PRESENT
        if (set == new IntPtr(-1)) return;
        var seen = new HashSet<string>();
        try {
            var d = new Native.SP_DEVINFO_DATA(); d.cbSize = Marshal.SizeOf(d);
            for (int i = 0; Native.SetupDiEnumDeviceInfo(set, i, ref d); i++) {
                byte[] v = GetProp(set, ref d, Native.BtBatteryFmt, 2);
                if (v == null || v.Length < 1 || v[0] > 100) continue;
                byte[] c = GetProp(set, ref d, Native.ConnectedFmt, 15);
                if (c != null && c.Length > 0 && c[0] == 0) continue;            // сопряжено, но не подключено
                string name = GetString(set, ref d, Native.DeviceFmt, 14) ?? GetString(set, ref d, Native.DeviceFmt, 2) ?? "Bluetooth-устройство";
                if (!seen.Add(name + v[0])) continue;
                var idb = new System.Text.StringBuilder(512); int idLen;
                string inst = Native.SetupDiGetDeviceInstanceId(set, ref d, idb, idb.Capacity, out idLen) ? idb.ToString() : "";
                list.Add(new DeviceBattery { Name = name, Percent = v[0], Source = "Bluetooth",
                    BtAddress = DeviceBattery.ParseAddress(inst), BtLe = inst.StartsWith("BTHLE", StringComparison.OrdinalIgnoreCase) });
            }
        } finally { Native.SetupDiDestroyDeviceInfoList(set); }
    }
    static byte[] GetProp(IntPtr set, ref Native.SP_DEVINFO_DATA d, Guid fmt, uint pid) {
        var key = new Native.DEVPROPKEY { fmtid = fmt, pid = pid };
        uint type; int req; var buf = new byte[512];
        if (!Native.SetupDiGetDeviceProperty(set, ref d, ref key, out type, buf, buf.Length, out req, 0)) return null;
        var r = new byte[req]; Array.Copy(buf, r, req); return r;
    }
    static string GetString(IntPtr set, ref Native.SP_DEVINFO_DATA d, Guid fmt, uint pid) {
        var b = GetProp(set, ref d, fmt, pid);
        if (b == null || b.Length < 2) return null;
        string s = System.Text.Encoding.Unicode.GetString(b).TrimEnd('\0');
        return s.Length == 0 ? null : s;
    }

    // --- Xbox через беспроводной адаптер Xbox (XInput даёт только 4 уровня)
    static void ScanXInput(List<DeviceBattery> list) {
        for (int u = 0; u < 4; u++) {
            Native.XINPUT_BATTERY_INFORMATION b;
            if (Native.XInputGetBatteryInformation(u, 0, out b) != 0) continue;
            if (b.BatteryType != 2 && b.BatteryType != 3) continue; // 2 = батарейки, 3 = аккумулятор; по Bluetooth/проводу — пропускаем
            int[] pct = { 5, 30, 65, 100 };
            list.Add(new DeviceBattery { Name = "Xbox геймпад #" + (u + 1) + " (адаптер)", Percent = pct[Math.Min((int)b.BatteryLevel, 3)], Source = "Xbox" });
        }
    }

    // --- PlayStation: DualShock 4 и DualSense (USB и Bluetooth)
    static void ScanPlayStation(List<DeviceBattery> list) {
        foreach (string path in Native.HidPaths()) {
            string p = path.ToLowerInvariant();
            if (!(p.Contains("vid_054c") || p.Contains("vid&0002054c"))) continue;
            bool ds4 = p.Contains("pid_05c4") || p.Contains("pid_09cc") || p.Contains("pid_0ba0") || p.Contains("pid&05c4") || p.Contains("pid&09cc");
            bool dse = p.Contains("pid_0df2") || p.Contains("pid&0df2");
            bool ds5 = dse || p.Contains("pid_0ce6") || p.Contains("pid&0ce6");
            if (!ds4 && !ds5) continue;
            bool bt = p.Contains("{00001124-");
            var r = ReadPlayStation(path, ds4, bt);
            if (r == null) continue;
            r.Name = ds4 ? "DualShock 4" : (dse ? "DualSense Edge" : "DualSense");
            r.Name += bt ? " (Bluetooth)" : " (USB)";
            list.Add(r);
        }
    }

    static DeviceBattery ReadPlayStation(string path, bool ds4, bool bt) {
        using (SafeFileHandle h = Native.CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000000 /*OVERLAPPED*/, IntPtr.Zero)) {
            if (h.IsInvalid) return null;
            IntPtr pp; if (!Native.HidD_GetPreparsedData(h, out pp)) return null;
            Native.HIDP_CAPS caps; Native.HidP_GetCaps(pp, out caps); Native.HidD_FreePreparsedData(pp);
            if (caps.UsagePage != 1 || caps.InputReportByteLength < 10) return null;
            using (var fs = new FileStream(h, FileAccess.ReadWrite, caps.InputReportByteLength, true)) {
                var buf = new byte[caps.InputReportByteLength];
                bool requestedFull = false;
                for (int attempt = 0; attempt < 8; attempt++) {
                    int n = ReadWithTimeout(fs, buf, 1000);
                    if (n <= 0) return null;
                    int off = -1;
                    if (ds4) {
                        if (buf[0] == 0x01 && !bt && n >= 31) off = 30;
                        else if (buf[0] == 0x11 && n >= 33) off = 32;
                    } else {
                        if (buf[0] == 0x01 && !bt && n >= 54) off = 53;
                        else if (buf[0] == 0x31 && n >= 55) off = 54;
                    }
                    if (off < 0) {
                        // По Bluetooth геймпад сначала шлёт «короткий» отчёт без батареи.
                        // Чтение отчёта калибровки (как делают Steam/Linux) переключает его в полный режим.
                        if (bt && !requestedFull && caps.FeatureReportByteLength > 0) {
                            requestedFull = true;
                            var f = new byte[caps.FeatureReportByteLength];
                            f[0] = 0x05; // калибровка (BT) у DS4 и DualSense
                            if (!Native.HidD_GetFeature(h, f, f.Length) && ds4) { f = new byte[caps.FeatureReportByteLength]; f[0] = 0x02; Native.HidD_GetFeature(h, f, f.Length); }
                        }
                        continue;
                    }
                    byte s = buf[off];
                    var res = new DeviceBattery { Source = "PlayStation" };
                    if (bt) {   // по Bluetooth серийный номер геймпада = его MAC-адрес
                        var sn = new byte[256];
                        if (Native.HidD_GetSerialNumberString(h, sn, sn.Length))
                            res.BtAddress = DeviceBattery.ParseAddress(System.Text.Encoding.Unicode.GetString(sn).TrimEnd('\0'));
                    }
                    if (ds4) {
                        int lvl = s & 0x0F; bool cable = (s & 0x10) != 0;
                        res.Charging = cable && lvl <= 10;
                        res.Percent = cable ? (lvl >= 11 ? 100 : Math.Min(lvl * 10 + 5, 100)) : Math.Min(lvl * 10 + 5, 100);
                    } else {
                        int lvl = s & 0x0F, st = (s & 0xF0) >> 4;
                        res.Charging = st == 1;
                        res.Percent = st == 2 ? 100 : Math.Min(lvl * 10 + 5, 100);
                    }
                    return res;
                }
            }
        }
        return null;
    }

    static int ReadWithTimeout(FileStream fs, byte[] buf, int ms) {
        try {
            IAsyncResult ar = fs.BeginRead(buf, 0, buf.Length, null, null);
            if (!ar.AsyncWaitHandle.WaitOne(ms)) return -1; // дескриптор закроется в using и отменит чтение
            return fs.EndRead(ar);
        } catch { return -1; }
    }

    // --- Любые HID-устройства, сообщающие стандартный «Battery Strength» (некоторые 2.4G мыши/клавиатуры)
    static void ScanHidBatteryUsage(List<DeviceBattery> list) {
        foreach (string path in Native.HidPaths()) {
            string p = path.ToLowerInvariant();
            if (p.Contains("{00001124-") || p.Contains("{00001812-") || p.Contains("054c")) continue; // BT и PS уже учтены
            using (SafeFileHandle h = Native.CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero)) {
                if (h.IsInvalid) continue;
                IntPtr pp; if (!Native.HidD_GetPreparsedData(h, out pp)) continue;
                try {
                    Native.HIDP_CAPS caps; Native.HidP_GetCaps(pp, out caps);
                    int? v = ReadBatteryUsage(h, pp, 2, caps.NumberFeatureValueCaps, caps.FeatureReportByteLength);
                    if (v == null) v = ReadBatteryUsage(h, pp, 0, caps.NumberInputValueCaps, caps.InputReportByteLength);
                    if (v == null) continue;
                    var nb = new byte[256]; string name = "HID-устройство";
                    if (Native.HidD_GetProductString(h, nb, nb.Length)) { string s = System.Text.Encoding.Unicode.GetString(nb).TrimEnd('\0'); if (s.Length > 0) name = s; }
                    list.Add(new DeviceBattery { Name = name, Percent = v.Value, Source = "HID" });
                } finally { Native.HidD_FreePreparsedData(pp); }
            }
        }
    }

    static int? ReadBatteryUsage(SafeFileHandle h, IntPtr pp, int type, ushort count, ushort len) {
        if (count == 0 || len == 0) return null;
        const int SZ = 72; var vc = new byte[SZ * count]; ushort n = count;
        if (Native.HidP_GetValueCaps(type, vc, ref n, pp) != 0x00110000) return null;
        for (int i = 0; i < n; i++) {
            int o = i * SZ;
            ushort page = BitConverter.ToUInt16(vc, o); byte rid = vc[o + 2];
            ushort usage = BitConverter.ToUInt16(vc, o + 56);
            bool battery = (page == 0x06 && usage == 0x20) || (page == 0x85 && (usage == 0x65 || usage == 0x66)); // Battery Strength / RemainingCapacity
            if (!battery) continue;
            int lmin = BitConverter.ToInt32(vc, o + 40), lmax = BitConverter.ToInt32(vc, o + 44);
            var rep = new byte[len]; rep[0] = rid;
            bool ok = type == 2 ? Native.HidD_GetFeature(h, rep, len) : Native.HidD_GetInputReport(h, rep, len);
            if (!ok) continue;
            uint val; if (Native.HidP_GetUsageValue(type, page, 0, usage, out val, pp, rep, len) != 0x00110000) continue;
            if (lmax > lmin && lmax != 100) val = (uint)((val - lmin) * 100 / (lmax - lmin));
            if (val > 100) continue;
            return (int)val;
        }
        return null;
    }
}

// ---------------------------------------------------------------- Всплывающее сообщение в углу
// Своё окошко, а не уведомление Windows — показывается даже если уведомления Windows выключены.
public class Toast : Form {
    static readonly List<Toast> open = new List<Toast>();
    readonly string title, text; readonly int percent; readonly Color color;
    readonly System.Windows.Forms.Timer life = new System.Windows.Forms.Timer();
    int ticks;

    public static void Show(string title, string text, int percent, Color color) {
        var t = new Toast(title, text, percent, color);
        open.Add(t); t.Reflow(); t.Show();
    }

    Toast(string title, string text, int percent, Color color) {
        this.title = title; this.text = text; this.percent = percent; this.color = color;
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Size = new Size(330, 76); BackColor = Color.FromArgb(36, 36, 42); Opacity = 0; DoubleBuffered = true;
        Cursor = Cursors.Hand;
        Click += delegate { CloseToast(); };
        life.Interval = 30;
        life.Tick += delegate {
            ticks++;
            if (ticks <= 10) Opacity = ticks / 10.0;                     // появление
            else if (ticks > 330 && ticks <= 345) Opacity = (345 - ticks) / 15.0; // ~10 c, затем исчезание
            else if (ticks > 345) CloseToast();
        };
        life.Start();
    }

    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x08 /*TOPMOST*/ | 0x80 /*TOOLWINDOW*/ | 0x08000000 /*NOACTIVATE*/; return cp; }
    }

    void CloseToast() { life.Stop(); open.Remove(this); Close(); Dispose(); foreach (var t in open) t.Reflow(); }

    void Reflow() {
        var wa = Screen.PrimaryScreen.WorkingArea;
        int i = open.IndexOf(this);
        Location = new Point(wa.Right - Width - 12, wa.Bottom - (Height + 10) * (i + 1) - 2);
    }

    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var b = new SolidBrush(color)) g.FillRectangle(b, 0, 0, 5, Height);       // цветная полоска слева
        using (var p = new Pen(Color.FromArgb(70, 70, 78))) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        var st = g.Save(); g.TranslateTransform(16, 20);
        MainForm.DrawBattery(g, 36, Math.Max(percent, 8), color, Color.White);
        g.Restore(st);
        using (var tf = new Font("Segoe UI Semibold", 10.5f))
        using (var bf = new Font("Segoe UI", 9.5f)) {
            TextRenderer.DrawText(g, title, tf, new Point(62, 14), color);
            TextRenderer.DrawText(g, text, bf, new Rectangle(62, 38, Width - 72, 22), Color.FromArgb(225, 225, 232), TextFormatFlags.EndEllipsis);
        }
        TextRenderer.DrawText(g, "✕", Font, new Point(Width - 22, 6), Color.FromArgb(140, 140, 150));
    }
}

// ---------------------------------------------------------------- UI
public class MainForm : Form {
    readonly NotifyIcon tray = new NotifyIcon();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    readonly Panel listPanel = new Panel();
    readonly Label status = new Label();
    List<DeviceBattery> devices = new List<DeviceBattery>();
    volatile bool scanning;
    bool reallyExit;
    const int LowLevel = 20;
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string AppName = "BatteryMonitor";

    static readonly Color Bg = Color.FromArgb(32, 32, 36), Card = Color.FromArgb(44, 44, 50), Fg = Color.FromArgb(235, 235, 240), Dim = Color.FromArgb(150, 150, 160);

    public MainForm(bool startHidden) {
        Text = "Заряд устройств";
        Font = new Font("Segoe UI", 10f);
        BackColor = Bg; ForeColor = Fg;
        FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false;
        ClientSize = new Size(380, 200);
        StartPosition = FormStartPosition.Manual;
        var wa = Screen.PrimaryScreen.WorkingArea;
        Location = new Point(wa.Right - Width - 12, wa.Bottom - Height - 12);

        listPanel.Dock = DockStyle.Fill; listPanel.BackColor = Bg;
        listPanel.Paint += PaintList;
        var tips = new ToolTip();
        int hotRow = -1;
        listPanel.MouseMove += delegate (object s, MouseEventArgs e) {
            int row = -1;
            for (int i = 0; i < devices.Count; i++) if (devices[i].CanDisconnect && PowerButtonRect(i, listPanel.ClientSize.Width).Contains(e.Location)) row = i;
            listPanel.Cursor = row >= 0 ? Cursors.Hand : Cursors.Default;
            if (row != hotRow) { hotRow = row; listPanel.Invalidate(); tips.SetToolTip(listPanel, row >= 0 ? "Выключить геймпад" : null); }
        };
        listPanel.MouseLeave += delegate { if (hotRow >= 0) { hotRow = -1; listPanel.Invalidate(); } };
        listPanel.MouseClick += delegate (object s, MouseEventArgs e) {
            for (int i = 0; i < devices.Count; i++)
                if (devices[i].CanDisconnect && PowerButtonRect(i, listPanel.ClientSize.Width).Contains(e.Location)) { DisconnectDevice(devices[i]); return; }
        };
        status.Dock = DockStyle.Bottom; status.Height = 26; status.ForeColor = Dim; status.Padding = new Padding(10, 4, 0, 0);
        status.Font = new Font("Segoe UI", 8.5f);
        var refresh = new Button { Text = "⟳ Обновить", Dock = DockStyle.Right, Width = 110, FlatStyle = FlatStyle.Flat, ForeColor = Fg, BackColor = Card };
        refresh.FlatAppearance.BorderSize = 0;
        refresh.Click += delegate { Refresh_(); };
        status.Controls.Add(refresh);
        Controls.Add(listPanel); Controls.Add(status);
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { Icon = MakeIcon(null); }

        var menu = new ContextMenuStrip();
        menu.Items.Add("Показать", null, delegate { ShowWindow(); });
        menu.Items.Add("Обновить", null, delegate { Refresh_(); });
        menu.Items.Add("Проверить уведомление", null, delegate { Toast.Show("Низкий заряд", "Так будет выглядеть предупреждение — 15%", 15, LevelColor(15)); });
        var auto = new ToolStripMenuItem("Запускать вместе с Windows") { Checked = IsAutoStart() };
        auto.Click += delegate { SetAutoStart(!auto.Checked); auto.Checked = IsAutoStart(); };
        menu.Items.Add(auto);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Выход", null, delegate { reallyExit = true; Close(); });
        trayMenu = menu;
        // Пункты «Выключить …» для подключённых геймпадов — собираются заново при каждом открытии меню
        var dynamicItems = new List<ToolStripItem>();
        menu.Opening += delegate {
            foreach (var it in dynamicItems) { menu.Items.Remove(it); it.Dispose(); }
            dynamicItems.Clear();
            int pos = 0;
            foreach (var d in devices) {
                ToolStripItem it;
                if (d.CanDisconnect) {
                    var dev = d;
                    it = new ToolStripMenuItem("⏻  Выключить: " + d.Name, null, delegate { DisconnectDevice(dev); });
                } else if (d.BtLe && KindOf(d) == "xbox") {
                    it = new ToolStripMenuItem("⏻  " + d.Name + ": держите кнопку Xbox 6 сек") { Enabled = false };
                } else continue;
                menu.Items.Insert(pos++, it); dynamicItems.Add(it);
            }
            if (pos > 0) { var sep = new ToolStripSeparator(); menu.Items.Insert(pos, sep); dynamicItems.Add(sep); }
        };
        tray.ContextMenuStrip = menu;
        tray.Icon = Icon; tray.Text = "Заряд устройств"; tray.Visible = true;
        tray.MouseClick += TrayClick;

        // Панель живёт только в трее: без кнопки на панели задач, прячется, когда кликаете в другое место
        ShowInTaskbar = false; TopMost = true;
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        Deactivate += delegate { if (Visible) { Hide(); lastAutoHide = DateTime.Now; } };

        timer.Interval = 30 * 1000; timer.Tick += delegate { Refresh_(); }; timer.Start();
        deviceTimer.Interval = 3000; deviceTimer.Tick += delegate { deviceTimer.Stop(); Refresh_(); };
        allowShow = !startHidden;
        CreateHandle();       // окно должно существовать до первого поиска, иначе результат некуда отдать
        Refresh_();

        // Повторный запуск exe открывает панель уже работающей программы
        var showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        var t = new Thread(delegate () { while (showSignal.WaitOne()) { try { BeginInvoke((MethodInvoker)ShowWindow); } catch { } } });
        t.IsBackground = true; t.Start();
    }

    ContextMenuStrip trayMenu;

    void DisconnectDevice(DeviceBattery d) {
        bool ok = Native.BluetoothDisconnect(d.BtAddress);
        if (!ok) Toast.Show("Не удалось выключить", d.Name + " — выключите кнопкой на геймпаде", 0, Color.FromArgb(240, 180, 50));
        deviceTimer.Stop(); deviceTimer.Interval = 2000; deviceTimer.Start();   // обновить список через 2 секунды
    }

    // Кнопка ⏻ в строке панели: прямоугольник для строки i
    static Rectangle PowerButtonRect(int i, int panelWidth) {
        var rc = new Rectangle(8, 8 + i * 62, panelWidth - 16, 54);
        return new Rectangle(rc.Right - 158, rc.Y + 13, 28, 28);
    }
    // Отдельный значок в трее для каждого устройства: его процент виден сразу, без наведения мыши
    readonly Dictionary<string, NotifyIcon> deviceIcons = new Dictionary<string, NotifyIcon>();

    void TrayClick(object s, MouseEventArgs e) {
        if (e.Button != MouseButtons.Left) return;
        if (Visible) Hide();
        else if ((DateTime.Now - lastAutoHide).TotalMilliseconds > 300) ShowWindow(); // клик по значку сам скрывает панель — не открываем её снова
    }

    static string KindOf(DeviceBattery d) {
        if (d.Source == "PlayStation") return "ps";
        if (d.Source == "Xbox" || d.Name.IndexOf("Xbox", StringComparison.OrdinalIgnoreCase) >= 0) return "xbox";
        return "other";
    }

    void UpdateDeviceIcons() {
        var alive = new HashSet<string>();
        foreach (var d in devices) {
            alive.Add(d.Key);
            NotifyIcon ni;
            if (!deviceIcons.TryGetValue(d.Key, out ni)) {
                ni = new NotifyIcon { ContextMenuStrip = trayMenu };
                ni.MouseClick += TrayClick;
                deviceIcons[d.Key] = ni;
            }
            var old = ni.Icon;
            ni.Icon = MakeDeviceIcon(KindOf(d), d.Percent, d.Charging);
            if (old != null) { Native.DestroyIcon(old.Handle); old.Dispose(); }
            string tip = d.Name + ": " + d.Percent + "%" + (d.Charging ? " (заряжается)" : "");
            ni.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
            ni.Visible = true;
        }
        foreach (var key in new List<string>(deviceIcons.Keys)) {
            if (alive.Contains(key)) continue;
            deviceIcons[key].Visible = false; deviceIcons[key].Dispose(); deviceIcons.Remove(key);
        }
        tray.Visible = devices.Count == 0;   // общий значок-батарейка — только когда устройств нет
    }

    public const string ShowEventName = "BatteryMonitor_ShowWindow";
    readonly System.Windows.Forms.Timer deviceTimer = new System.Windows.Forms.Timer();
    bool allowShow;
    DateTime lastAutoHide;

    protected override void SetVisibleCore(bool value) {
        if (!allowShow) { value = false; if (!IsHandleCreated) CreateHandle(); }
        base.SetVisibleCore(value);
    }

    // Подключили/отключили устройство — обновляем через 3 секунды
    protected override void WndProc(ref Message m) {
        if (m.Msg == 0x0219 /*WM_DEVICECHANGE*/ && IsHandleCreated) { deviceTimer.Stop(); deviceTimer.Start(); }
        base.WndProc(ref m);
    }

    void ShowWindow() {
        allowShow = true;
        var wa = Screen.PrimaryScreen.WorkingArea;
        Location = new Point(wa.Right - Width - 12, wa.Bottom - Height - 12);
        Show(); WindowState = FormWindowState.Normal; Activate();
        Refresh_();
    }

    protected override void OnFormClosing(FormClosingEventArgs e) {
        if (!reallyExit && e.CloseReason == CloseReason.UserClosing) {
            e.Cancel = true; Hide();
            return;
        }
        tray.Visible = false;
        foreach (var ni in deviceIcons.Values) { ni.Visible = false; ni.Dispose(); }
        base.OnFormClosing(e);
    }

    void Refresh_() {
        if (scanning) return; scanning = true;
        status.Text = "Обновление…";
        ThreadPool.QueueUserWorkItem(delegate {
            List<DeviceBattery> r;
            try { r = Scanner.ScanAll(); } catch { r = new List<DeviceBattery>(); }
            try { BeginInvoke((MethodInvoker)delegate { Apply(r); }); } catch { scanning = false; }
        });
    }

    void Apply(List<DeviceBattery> r) {
        scanning = false;
        devices = r;
        int rows = Math.Max(devices.Count, 1);
        ClientSize = new Size(380, 16 + rows * 62 + (devices.Count == 0 ? 40 : 0) + status.Height);
        var wa = Screen.FromControl(this).WorkingArea;
        Location = new Point(wa.Right - Width - 12, wa.Bottom - Height - 12);
        status.Text = "Обновлено " + DateTime.Now.ToString("HH:mm");
        listPanel.Invalidate();

        DeviceBattery low = devices.Count > 0 ? devices[0] : null;
        var old = tray.Icon; tray.Icon = MakeIcon(low);
        if (old != null && old != Icon) { Native.DestroyIcon(old.Handle); old.Dispose(); }
        var tip = new System.Text.StringBuilder();
        foreach (var d in devices) { string line = d.Name + ": " + d.Percent + "%\n"; if (tip.Length + line.Length < 127) tip.Append(line); }
        tray.Text = tip.Length > 0 ? tip.ToString().TrimEnd() : "Нет устройств с данными о заряде";
        UpdateDeviceIcons();

        // Предупреждения: при 20% и ещё раз при 10%. Сбрасываются, когда заряд поднялся выше 25%.
        foreach (var d in devices) {
            if (d.Percent > LowLevel + 5) { warnedLevel.Remove(d.Key); continue; }
            if (d.Charging) continue;
            int step = d.Percent <= CriticalLevel ? CriticalLevel : (d.Percent <= LowLevel ? LowLevel : 0);
            if (step == 0) continue;
            int prev; if (warnedLevel.TryGetValue(d.Key, out prev) && prev <= step) continue;
            warnedLevel[d.Key] = step;
            Toast.Show(d.Percent <= CriticalLevel ? "Очень низкий заряд!" : "Низкий заряд",
                       d.Name + " — осталось " + d.Percent + "%", d.Percent, LevelColor(d.Percent));
        }
    }

    readonly Dictionary<string, int> warnedLevel = new Dictionary<string, int>();
    const int CriticalLevel = 10;

    static Color LevelColor(int p) {
        if (p <= 20) return Color.FromArgb(232, 72, 72);
        if (p <= 40) return Color.FromArgb(240, 180, 50);
        return Color.FromArgb(70, 200, 110);
    }

    void PaintList(object sender, PaintEventArgs e) {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        int w = listPanel.ClientSize.Width;
        if (devices.Count == 0) {
            TextRenderer.DrawText(g, scanning ? "Поиск устройств…" : "Не найдено устройств, которые сообщают заряд.\nПодключите геймпад или Bluetooth-устройство.",
                Font, new Rectangle(12, 12, w - 24, 80), Dim, TextFormatFlags.WordBreak);
            return;
        }
        using (var nameFont = new Font("Segoe UI Semibold", 10f))
        using (var pctFont = new Font("Segoe UI", 15f, FontStyle.Bold))
        using (var small = new Font("Segoe UI", 8.5f)) {
            int y = 8;
            foreach (var d in devices) {
                var rc = new Rectangle(8, y, w - 16, 54);
                using (var b = new SolidBrush(Card)) FillRound(g, b, rc, 8);
                string sub = d.Source + (d.Charging ? " · заряжается ⚡" : "");
                if (d.BtLe && KindOf(d) == "xbox") sub += " · выкл.: кнопка Xbox 6 сек";
                TextRenderer.DrawText(g, d.Name, nameFont, new Rectangle(rc.X + 12, rc.Y + 6, rc.Width - (d.CanDisconnect ? 175 : 135), 20), Fg, TextFormatFlags.EndEllipsis);
                if (d.CanDisconnect) {   // кнопка выключения
                    var pb = PowerButtonRect((y - 8) / 62, w);
                    bool hot = pb.Contains(listPanel.PointToClient(Cursor.Position));
                    using (var bb = new SolidBrush(hot ? Color.FromArgb(150, 55, 55) : Color.FromArgb(62, 62, 70))) g.FillEllipse(bb, pb);
                    using (var pen = new Pen(Color.FromArgb(235, 235, 240), 2f)) {
                        var c = new RectangleF(pb.X + 8, pb.Y + 8, pb.Width - 16, pb.Height - 16);
                        g.DrawArc(pen, c, -60, 300);
                        g.DrawLine(pen, pb.X + pb.Width / 2f, pb.Y + 6, pb.X + pb.Width / 2f, pb.Y + pb.Height / 2f);
                    }
                }
                var st = g.Save(); g.TranslateTransform(rc.Right - 118, rc.Y + 8);
                DrawBattery(g, 30, d.Percent, LevelColor(d.Percent), Color.FromArgb(200, 200, 208));
                g.Restore(st);
                TextRenderer.DrawText(g, sub, small, new Point(rc.X + 12, rc.Y + 26), Dim);
                TextRenderer.DrawText(g, d.Percent + "%", pctFont, new Rectangle(rc.Right - 85, rc.Y + 8, 75, 30), LevelColor(d.Percent), TextFormatFlags.Right);
                var bar = new Rectangle(rc.X + 12, rc.Bottom - 9, rc.Width - 24, 4);
                using (var bb = new SolidBrush(Color.FromArgb(70, 70, 78))) g.FillRectangle(bb, bar);
                using (var fb = new SolidBrush(LevelColor(d.Percent))) g.FillRectangle(fb, bar.X, bar.Y, bar.Width * d.Percent / 100, bar.Height);
                y += 62;
            }
        }
    }

    static void FillRound(Graphics g, Brush b, Rectangle r, int rad) {
        using (var p = new GraphicsPath()) {
            p.AddArc(r.X, r.Y, rad * 2, rad * 2, 180, 90); p.AddArc(r.Right - rad * 2, r.Y, rad * 2, rad * 2, 270, 90);
            p.AddArc(r.Right - rad * 2, r.Bottom - rad * 2, rad * 2, rad * 2, 0, 90); p.AddArc(r.X, r.Bottom - rad * 2, rad * 2, rad * 2, 90, 90);
            p.CloseFigure(); g.FillPath(b, p);
        }
    }

    // Рисует батарейку в квадрате size×size, заполненную на percent процентов.
    public static void DrawBattery(Graphics g, int size, int percent, Color fill, Color outline) {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = size;
        float t = Math.Max(1.5f, s / 11f);                         // толщина корпуса
        var body = new RectangleF(s * 0.04f + t / 2, s * 0.24f + t / 2, s * 0.80f - t, s * 0.52f - t);
        float r = Math.Max(1f, s * 0.09f);
        using (var path = RoundRect(body, r)) {
            using (var pen = new Pen(outline, t)) g.DrawPath(pen, path);
        }
        // «плюсовой» контакт
        using (var nub = RoundRect(new RectangleF(s * 0.86f, s * 0.38f, s * 0.10f, s * 0.24f), Math.Max(0.5f, s * 0.03f)))
        using (var b = new SolidBrush(outline)) g.FillPath(b, nub);
        // уровень заряда
        float pad = t * 0.5f + Math.Max(1f, s * 0.045f);
        var inner = RectangleF.Inflate(body, -pad, -pad);
        float w = inner.Width * Math.Max(0, Math.Min(100, percent)) / 100f;
        if (w > 0.5f)
            using (var fp = RoundRect(new RectangleF(inner.X, inner.Y, Math.Max(w, 1f), inner.Height), Math.Max(0.5f, r - pad)))
            using (var b = new SolidBrush(fill)) g.FillPath(b, fp);
    }

    static GraphicsPath RoundRect(RectangleF rc, float rad) {
        var p = new GraphicsPath(); float d = Math.Min(rad * 2, Math.Min(rc.Width, rc.Height));
        p.AddArc(rc.X, rc.Y, d, d, 180, 90); p.AddArc(rc.Right - d, rc.Y, d, d, 270, 90);
        p.AddArc(rc.Right - d, rc.Bottom - d, d, d, 0, 90); p.AddArc(rc.X, rc.Bottom - d, d, d, 90, 90);
        p.CloseFigure(); return p;
    }

    // Значок в трее: батарейка, заполненная по заряду самого разряженного устройства
    static Icon MakeIcon(DeviceBattery low) {
        using (var bmp = new Bitmap(32, 32)) {
            using (var g = Graphics.FromImage(bmp)) {
                int p = low == null ? 0 : Math.Max(low.Percent, 8);   // чтобы даже 5% было заметно
                DrawBattery(g, 32, p, low == null ? Color.Gray : LevelColor(low.Percent), Color.White);
            }
            return Icon.FromHandle(bmp.GetHicon());
        }
    }

    // ---- Значки геймпадов для трея: сверху силуэт геймпада, снизу процент
    static readonly Color XboxColor = Color.FromArgb(82, 196, 72);
    static readonly Color PsColor = Color.FromArgb(60, 140, 255);

    // Силуэт в системе координат 64×36
    static void DrawPadShape(Graphics g, string kind) {
        if (kind == "ps") {                                     // DualShock 4: две вытянутые ручки, световая панель, симметричные стики
            using (var body = new GraphicsPath()) {
                body.AddPath(RoundRect(new RectangleF(5, 5, 54, 17), 6), false);
                body.AddEllipse(1, 9, 21, 27);
                body.AddEllipse(42, 9, 21, 27);
                using (var b = new SolidBrush(PsColor)) { g.FillRegion(b, new Region(body)); }
            }
            using (var lb = new SolidBrush(Color.FromArgb(170, 215, 255))) g.FillRectangle(lb, 21, 1, 22, 3);   // световая панель
            using (var d = new SolidBrush(Color.FromArgb(20, 50, 110))) {
                g.FillRectangle(d, 22, 7, 20, 10);                                                             // тачпад
                g.FillEllipse(d, 18, 19, 10, 10); g.FillEllipse(d, 36, 19, 10, 10);                            // стики рядом
            }
        } else if (kind == "xbox") {                            // Xbox: широкий корпус, стики по диагонали
            using (var body = new GraphicsPath()) {
                body.AddPath(RoundRect(new RectangleF(4, 3, 56, 22), 10), false);
                body.AddEllipse(0, 8, 25, 28);
                body.AddEllipse(39, 8, 25, 28);
                using (var b = new SolidBrush(XboxColor)) { g.FillRegion(b, new Region(body)); }
            }
            using (var d = new SolidBrush(Color.FromArgb(20, 70, 20))) {
                g.FillEllipse(d, 9, 8, 11, 11);                                                                // левый стик выше
                g.FillEllipse(d, 37, 17, 10, 10);                                                              // правый стик ниже
                g.FillEllipse(d, 28, 5, 8, 8);                                                                 // центральная кнопка
            }
        } else {
            DrawBattery(g, 64, 70, Color.FromArgb(200, 200, 200), Color.White);
        }
    }

    public static Bitmap RenderDeviceBitmap(int size, string kind, int percent, bool charging) {
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp)) {
            // силуэт: рисуем крупно и уменьшаем — так он получается гладким
            int sw = size * 4, sh = (int)(size * 4 * 36f / 64f);
            using (var big = new Bitmap(sw, sh)) {
                using (var bg = Graphics.FromImage(big)) {
                    bg.SmoothingMode = SmoothingMode.AntiAlias;
                    bg.ScaleTransform(sw / 64f, sh / 36f);
                    if (kind == "other") { bg.ResetTransform(); bg.ScaleTransform(sw / 64f, sw / 64f); bg.TranslateTransform(0, -14); }
                    DrawPadShape(bg, kind);
                }
                g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(big, new Rectangle(0, 0, size, (int)Math.Round(size * 36f / 64f)));
            }
            // процент
            string t = percent >= 100 ? "100" : percent.ToString();
            Color c = charging ? Color.FromArgb(120, 220, 255) : percent <= 20 ? Color.FromArgb(255, 80, 80) : percent <= 40 ? Color.FromArgb(255, 200, 60) : Color.White;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.SingleBitPerPixelGridFit;
            float fs = t.Length >= 3 ? size * 0.5f : size * 0.72f;
            using (var f = new Font("Segoe UI", fs, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Far, FormatFlags = StringFormatFlags.NoWrap })
            using (var b = new SolidBrush(c))
            using (var ob = new SolidBrush(Color.FromArgb(230, 10, 10, 10))) {
                var rc = new RectangleF(-3, 0, size + 6, size + size * 0.2f);
                for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++)    // тёмная обводка, чтобы цифры читались поверх силуэта
                    if (dx != 0 || dy != 0) g.DrawString(t, f, ob, new RectangleF(rc.X + dx, rc.Y + dy, rc.Width, rc.Height), sf);
                g.DrawString(t, f, b, rc, sf);
            }
        }
        return bmp;
    }

    static Icon MakeDeviceIcon(string kind, int percent, bool charging) {
        int size = SystemInformation.SmallIconSize.Width;
        using (var bmp = RenderDeviceBitmap(size, kind, percent, charging)) return Icon.FromHandle(bmp.GetHicon());
    }

    // Значок приложения (для exe): зелёная батарейка на тёмной плашке
    static void SaveAppIcon(string file) {
        int[] sizes = { 16, 24, 32, 48, 64, 128, 256 };
        var pngs = new List<byte[]>();
        foreach (int s in sizes) {
            using (var bmp = new Bitmap(s, s))
            using (var g = Graphics.FromImage(bmp)) {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var bg = RoundRect(new RectangleF(0, 0, s, s), s * 0.22f)) using (var b = new SolidBrush(Bg)) g.FillPath(b, bg);
                int inset = s >= 32 ? (int)(s * 0.12f) : 1;
                var st = g.Save(); g.TranslateTransform(inset, inset);
                DrawBattery(g, s - inset * 2, 75, Color.FromArgb(70, 200, 110), Color.White);
                g.Restore(st);
                using (var ms = new MemoryStream()) {
                    if (s >= 256) bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                    else {  // классический 32-битный DIB — читается везде, включая старый код .NET
                        var bw = new BinaryWriter(ms);
                        bw.Write(40); bw.Write(s); bw.Write(s * 2); bw.Write((short)1); bw.Write((short)32);
                        bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0);
                        for (int y = s - 1; y >= 0; y--) for (int x = 0; x < s; x++) bw.Write(bmp.GetPixel(x, y).ToArgb());
                        int maskRow = ((s + 31) / 32) * 4; bw.Write(new byte[maskRow * s]);
                        bw.Flush();
                    }
                    pngs.Add(ms.ToArray());
                }
            }
        }
        using (var w = new BinaryWriter(File.Create(file))) {
            w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++) {
                w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i])); w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32);
                w.Write(pngs[i].Length); w.Write(offset); offset += pngs[i].Length;
            }
            foreach (var p in pngs) w.Write(p);
        }
    }

    // Автозапуск — ярлык в папке «Автозагрузка» (shell:startup)
    static string StartupLink { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Battery Monitor.lnk"); } }
    static bool IsAutoStart() { return File.Exists(StartupLink); }
    static void SetAutoStart(bool on) {
        // убрать старый способ через реестр, если остался
        using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true)) if (k != null) k.DeleteValue(AppName, false);
        using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", true)) if (k != null) k.DeleteValue(AppName, false);
        if (!on) { if (File.Exists(StartupLink)) File.Delete(StartupLink); return; }
        Type t = Type.GetTypeFromProgID("WScript.Shell");
        object shell = Activator.CreateInstance(t);
        object lnk = t.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { StartupLink });
        Type lt = lnk.GetType();
        lt.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, lnk, new object[] { Application.ExecutablePath });
        lt.InvokeMember("Arguments", System.Reflection.BindingFlags.SetProperty, null, lnk, new object[] { "--hidden" });
        lt.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, lnk, new object[] { Path.GetDirectoryName(Application.ExecutablePath) });
        lt.InvokeMember("Description", System.Reflection.BindingFlags.SetProperty, null, lnk, new object[] { "Заряд устройств" });
        lt.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, lnk, null);
    }

    // Режим для проверки из консоли: BatteryMonitor.exe --list
    [STAThread]
    static void Main(string[] args) {
        if (args.Length == 2 && args[0] == "--make-icon") { SaveAppIcon(args[1]); return; }
        if (Array.IndexOf(args, "--install-autostart") >= 0) { SetAutoStart(true); return; }
        if (Array.IndexOf(args, "--list") >= 0) {
            foreach (var d in Scanner.ScanAll()) Console.WriteLine("{0,-40} {1,3}%  {2}{3}  addr={4:X12} le={5} canOff={6}", d.Name, d.Percent, d.Source, d.Charging ? " (charging)" : "", d.BtAddress, d.BtLe, d.CanDisconnect);
            return;
        }
        bool created;
        using (var m = new Mutex(true, "BatteryMonitor_SingleInstance", out created)) {
            if (!created) {   // уже запущена — просто показать её панель
                if (Array.IndexOf(args, "--hidden") < 0)
                    try { EventWaitHandle.OpenExisting(MainForm.ShowEventName).Set(); } catch { }
                return;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm(Array.IndexOf(args, "--hidden") >= 0));
        }
    }
}
