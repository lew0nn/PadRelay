// PadRelay: a tiny tray app that turns a gamepad's extra buttons into Windows shortcuts.
// Add as many buttons as your controller has; each gets a tap and a hold shortcut, plus optional two-button combos.
// Settings live in padrelay.ini next to the exe; "Set up controller..." in the tray menu writes it.
// Works with any controller Windows lists as a joystick or gamepad; tested on the 8BitDo Ultimate 2C (L4/R4).
// Build: build.cmd (uses the C# compiler that ships with Windows).
using System; using System.IO; using System.Linq; using System.Text; using System.Threading; using System.Collections.Generic;
using System.Drawing; using System.Drawing.Drawing2D; using System.Windows.Forms;
using System.Runtime.InteropServices; using Microsoft.Win32; using Microsoft.Win32.SafeHandles;
using System.Reflection;
[assembly: AssemblyTitle("PadRelay")] [assembly: AssemblyProduct("PadRelay")] [assembly: AssemblyDescription("Gamepad extra buttons to Windows shortcuts")] [assembly: AssemblyVersion("1.0.0")]


// ---------- Settings (padrelay.ini next to the exe) ----------
// One self-contained file per setup, so it can later be shared as a preset:
//   device=vid_2dc8&pid_301c
//   [button]  name=L4  input=1:1:0x04 (report:byte:bit)  tap=Alt+Shift+Tab  hold=F12
//   [combo]   buttons=L4+R4  hold_seconds=10  do=Alt+F4
public class ButtonDef { public string Name = "", Tap = "", Hold = ""; public int Report, Byte, Mask; }
public class ComboDef { public string A = "", B = "", Do = ""; public int HoldSeconds = 10; }

public class Config {
    public string Device = "";   // empty = not set up yet
    public List<ButtonDef> Buttons = new List<ButtonDef>();
    public List<ComboDef> Combos = new List<ComboDef>();

    public static Config Parse(string text) {
        var c = new Config();
        var legacy = new Dictionary<string, string>();   // files written before buttons were a list
        ButtonDef b = null; ComboDef m = null;
        foreach (var raw in text.Split('\n')) {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#' || line[0] == ';') continue;
            if (line.StartsWith("[")) {
                string sec = line.Trim('[', ']').Trim().ToLowerInvariant();
                b = null; m = null;
                if (sec == "button") { b = new ButtonDef(); c.Buttons.Add(b); }
                else if (sec == "combo") { m = new ComboDef(); c.Combos.Add(m); }
                continue;
            }
            int eq = line.IndexOf('='); if (eq < 0) continue;
            string k = line.Substring(0, eq).Trim().ToLowerInvariant(), v = line.Substring(eq + 1).Trim();
            try {
                if (b != null) {
                    if (k == "name") b.Name = v;
                    else if (k == "input") { var p = v.Split(':'); b.Report = Num(p[0]); b.Byte = Num(p[1]); b.Mask = Num(p[2]); }
                    else if (k == "tap") b.Tap = v;
                    else if (k == "hold") b.Hold = v;
                } else if (m != null) {
                    if (k == "buttons") { var p = v.Split('+'); m.A = p[0].Trim(); m.B = p[1].Trim(); }
                    else if (k == "hold_seconds") m.HoldSeconds = Math.Max(1, Num(v));
                    else if (k == "do") m.Do = v;
                } else if (k == "device") c.Device = v.ToLowerInvariant();
                else legacy[k] = v;
            } catch { }   // a bad line is skipped; the rest still loads
        }
        if (c.Buttons.Count == 0 && legacy.ContainsKey("button1")) FromLegacy(c, legacy);
        c.Buttons.RemoveAll(x => x.Mask == 0 || x.Byte < 1);   // never learned
        return c;
    }
    // Old two-button format (report_id, button1/2, tap1/2, hold1/2, both) -> two buttons and a 10s combo.
    static void FromLegacy(Config c, Dictionary<string, string> d) {
        Func<string, string, string> get = (key, def) => d.ContainsKey(key) ? d[key] : def;
        int report = Num(get("report_id", "1"));
        for (int i = 1; i <= 2; i++) {
            var p = get("button" + i, "").Split(':'); if (p.Length != 2) continue;
            c.Buttons.Add(new ButtonDef { Name = get("button" + i + "_name", "Button " + i), Report = report, Byte = Num(p[0]), Mask = Num(p[1]),
                                          Tap = get("tap" + i, ""), Hold = get("hold" + i, "") });
        }
        if (c.Buttons.Count == 2 && get("both", "").Length > 0)
            c.Combos.Add(new ComboDef { A = c.Buttons[0].Name, B = c.Buttons[1].Name, HoldSeconds = 10, Do = get("both", "") });
    }
    static int Num(string s) { s = s.Trim(); return s.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? Convert.ToInt32(s.Substring(2), 16) : int.Parse(s); }

    public string ToText() {
        var sb = new StringBuilder();
        sb.Append("# PadRelay settings. Easiest to change with \"Set up controller...\" in the tray menu.\r\n");
        sb.Append("# Shortcuts: modifiers Ctrl, Alt, Shift, Win plus one key, e.g. Alt+Tab, F12, Win+Alt+G. Empty = nothing.\r\n");
        sb.Append("device=").Append(Device).Append("\r\n");
        foreach (var b in Buttons)
            sb.Append("\r\n[button]\r\nname=").Append(b.Name).Append("\r\ninput=").Append(b.Report).Append(':').Append(b.Byte).Append(":0x").Append(b.Mask.ToString("X2"))
              .Append("\r\ntap=").Append(b.Tap).Append("\r\nhold=").Append(b.Hold).Append("\r\n");
        foreach (var m in Combos)
            sb.Append("\r\n[combo]\r\nbuttons=").Append(m.A).Append('+').Append(m.B).Append("\r\nhold_seconds=").Append(m.HoldSeconds)
              .Append("\r\ndo=").Append(m.Do).Append("\r\n");
        return sb.ToString();
    }
    public static string FilePath { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "padrelay.ini"); } }
    public static Config Load() { try { return Parse(File.ReadAllText(FilePath)); } catch { return new Config(); } }
}

// ---------- Shortcuts: "Ctrl+Alt+Del"-style text <-> virtual-key codes ----------
public static class Shortcut {
    public const byte CTRL = 0x11, ALT = 0x12, SHIFT = 0x10, WIN = 0x5B, TAB = 0x09;
    // Returns key codes in press order (modifiers first), or an empty list for "nothing".
    public static List<byte> Parse(string s) {
        var keys = new List<byte>();
        if (string.IsNullOrWhiteSpace(s)) return keys;
        foreach (var raw in s.Split('+')) {
            string t = raw.Trim(); if (t.Length == 0) continue;
            byte vk = Code(t); if (vk == 0) return new List<byte>();   // unknown key: treat the whole shortcut as nothing
            keys.Add(vk);
        }
        return keys;
    }
    public static byte Code(string t) {
        switch (t.ToLowerInvariant()) {
            case "ctrl": case "control": return CTRL;
            case "alt": return ALT;
            case "shift": return SHIFT;
            case "win": case "windows": return WIN;
            case "backspace": return 0x08;
            case "esc": return 0x1B;
            case "del": return 0x2E;
        }
        if (t.Length == 1 && char.IsDigit(t[0])) t = "D" + t;   // "1" -> Keys.D1
        Keys k;
        return Enum.TryParse(t, true, out k) ? (byte)((int)k & 0xFF) : (byte)0;
    }
    public static bool IsModifier(byte vk) { return vk == CTRL || vk == ALT || vk == SHIFT || vk == WIN; }
}

// ---------- Gestures -> shortcuts ----------
// Each button: tap (released before 0.5s) and hold (0.5s). No hold shortcut = the tap fires however long it was held.
// Each combo: two buttons pressed together and held N seconds; letting go earlier cancels it.
public static class Macros {
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);

    public static int AltReleaseMs = 800, HoldMs = 500;
    static bool Extended(byte vk) { return (vk >= 0x21 && vk <= 0x28) || vk == 0x2D || vk == 0x2E || vk == 0x5B || vk == 0x5C || vk == 0x6F || (vk >= 0xA6 && vk <= 0xB7); }
    public static Action<byte, bool> Key = (vk, down) =>
        keybd_event(vk, (byte)MapVirtualKey(vk, 0), (down ? 0u : 2u) | (Extended(vk) ? 1u : 0u), UIntPtr.Zero);

    enum St { Idle, Live, Done, Combo }   // Live = gesture running; Done = fired or cancelled, waiting for release; Combo = part of a combo
    class Btn { public ButtonDef Def; public List<byte> Tap, Hold; public bool Down; public St State; public DateTime Start; }
    class Cmb { public int A, B; public double Ms; public List<byte> Keys; public bool Active, Fired; public DateTime Start; }

    static readonly object gate = new object();
    static List<Btn> buttons = new List<Btn>();
    static List<Cmb> combos = new List<Cmb>();
    static bool altHeld; static DateTime lastTab;
    public static string Device = "";

    public static void Apply(Config c) {
        lock (gate) {
            bool deviceChanged = Device != c.Device;
            ReleaseAlt();
            buttons = c.Buttons.Select(b => new Btn { Def = b, Tap = Shortcut.Parse(b.Tap), Hold = Shortcut.Parse(b.Hold) }).ToList();
            combos = new List<Cmb>();
            foreach (var m in c.Combos) {
                int a = buttons.FindIndex(x => x.Def.Name == m.A), b = buttons.FindIndex(x => x.Def.Name == m.B);
                if (a >= 0 && b >= 0 && a != b) combos.Add(new Cmb { A = a, B = b, Ms = m.HoldSeconds * 1000.0, Keys = Shortcut.Parse(m.Do) });
            }
            Device = c.Device;
            if (deviceChanged) Reconnect();
        }
    }

    static void Tap(byte vk) { Key(vk, true); Key(vk, false); }
    static void ReleaseAlt() { if (altHeld) { Key(Shortcut.ALT, false); altHeld = false; } }

    // Alt+Tab / Alt+Shift+Tab keep Alt held for a moment so quick repeats cycle through windows.
    static int AltTabKind(List<byte> k) {   // 1 = forward, -1 = back, 0 = not an Alt+Tab
        if (k.Count == 2 && k[0] == Shortcut.ALT && k[1] == Shortcut.TAB) return 1;
        if (k.Count == 3 && k[2] == Shortcut.TAB && k.Contains(Shortcut.ALT) && k.Contains(Shortcut.SHIFT)) return -1;
        return 0;
    }
    static void Fire(List<byte> keys, DateTime now) {
        if (keys == null || keys.Count == 0) return;
        int kind = AltTabKind(keys);
        if (kind != 0) {
            if (!altHeld) { Key(Shortcut.ALT, true); altHeld = true; }
            if (kind < 0) Key(Shortcut.SHIFT, true);
            Tap(Shortcut.TAB);
            if (kind < 0) Key(Shortcut.SHIFT, false);
            lastTab = now;
            return;
        }
        ReleaseAlt();   // or F12 would become Alt+F12
        // Keys are held briefly: some apps (NVIDIA overlay) miss presses that are instant.
        for (int i = 0; i < keys.Count - 1; i++) Key(keys[i], true);
        if (keys.Count > 1) Thread.Sleep(40);
        Key(keys[keys.Count - 1], true); Thread.Sleep(80); Key(keys[keys.Count - 1], false);
        if (keys.Count > 1) Thread.Sleep(40);
        for (int i = keys.Count - 2; i >= 0; i--) Key(keys[i], false);
    }

    public static volatile bool Paused, Connected;   // read by the tray icon
    public static int ButtonCount { get { lock (gate) return buttons.Count; } }
    static void ResetStates() { foreach (var b in buttons) { b.Down = false; b.State = St.Idle; } foreach (var m in combos) m.Active = false; }
    public static void SetPaused(bool p) { lock (gate) { Paused = p; ReleaseAlt(); ResetStates(); } }

    public static void OnReport(byte[] rep, DateTime now) {
        lock (gate) {
            if (Paused || rep.Length < 1) return;
            for (int i = 0; i < buttons.Count; i++) {
                var b = buttons[i];
                if (b.Def.Report != rep[0] || rep.Length <= b.Def.Byte) continue;   // another report: leave this button alone
                bool down = (rep[b.Def.Byte] & b.Def.Mask) != 0;
                if (down == b.Down) continue;
                b.Down = down;
                if (down) Pressed(i, now); else Released(i, now);
            }
        }
    }
    static void Pressed(int i, DateTime now) {
        var b = buttons[i];
        if (b.State != St.Idle) return;
        foreach (var m in combos) {   // the other half of a combo is already down and still undecided: start the combo
            int other = m.A == i ? m.B : m.B == i ? m.A : -1;
            if (other < 0 || !buttons[other].Down || buttons[other].State != St.Live) continue;
            m.Active = true; m.Fired = false; m.Start = now;
            b.State = St.Combo; buttons[other].State = St.Combo;
            return;
        }
        b.State = St.Live; b.Start = now;
    }
    static void Released(int i, DateTime now) {
        var b = buttons[i];
        if (b.State == St.Live) {
            bool held = (now - b.Start).TotalMilliseconds >= HoldMs && b.Hold.Count > 0;
            Fire(held ? b.Hold : b.Tap, now);
        } else if (b.State == St.Combo) {
            foreach (var m in combos.Where(x => x.Active && (x.A == i || x.B == i))) {   // let go: combo ends (cancelled if not fired yet)
                m.Active = false;
                var other = buttons[m.A == i ? m.B : m.A];
                if (other.State == St.Combo) other.State = other.Down ? St.Done : St.Idle;
            }
        }
        b.State = St.Idle;
    }
    public static void Tick(DateTime now) {
        lock (gate) {
            foreach (var b in buttons)
                if (b.State == St.Live && b.Hold.Count > 0 && (now - b.Start).TotalMilliseconds >= HoldMs) { Fire(b.Hold, now); b.State = St.Done; }
            foreach (var m in combos)
                if (m.Active && !m.Fired && (now - m.Start).TotalMilliseconds >= m.Ms) { Fire(m.Keys, now); m.Fired = true; }
            if (altHeld && (now - lastTab).TotalMilliseconds >= AltReleaseMs) ReleaseAlt();
        }
    }
    public static void ReleaseAll() { lock (gate) { ReleaseAlt(); ResetStates(); } }
    public static void StartTicker() {
        var t = new Thread(() => { while (true) { Thread.Sleep(50); Tick(DateTime.Now); } });
        t.IsBackground = true; t.Start();
    }

    // Listens on a background thread. While the controller is off (or nothing is set up) it only checks every 2s.
    static volatile HidSession session;
    static readonly AutoResetEvent wake = new AutoResetEvent(false);
    public static void Reconnect() { var s = session; if (s != null) s.Dispose(); wake.Set(); }
    public static void StartDeviceLoop() {
        var t = new Thread(() => {
            while (true) {
                HidSession s = null;
                try {
                    string dev = Device;
                    if (dev.Length > 0)   // not set up yet: don't grab whatever controller happens to be plugged in
                        foreach (var p in Hid.FindPaths(dev)) { s = HidSession.TryOpen(p); if (s != null) break; }
                    if (s != null) { session = s; Connected = true; Program.Log("controller connected: " + dev); s.ReadLoop(r => OnReport(r, DateTime.Now)); Program.Log("controller off or unplugged"); }
                } catch (Exception ex) { Program.Log("ERROR device loop: " + ex.Message); } finally { Connected = false; session = null; ReleaseAll(); if (s != null) s.Dispose(); }
                wake.WaitOne(2000);
            }
        });
        t.IsBackground = true; t.Start();
    }
}

// ---------- Raw HID access ----------
public static class Hid {
    [DllImport("kernel32.dll", SetLastError=true, CharSet=CharSet.Unicode)] static extern SafeFileHandle CreateFile(string n, uint a, uint s, IntPtr sa, uint c, uint f, IntPtr t);
    [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr p);
    [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr p, byte[] caps);
    [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr p);
    [DllImport("hid.dll", CharSet=CharSet.Unicode)] static extern bool HidD_GetProductString(SafeFileHandle h, StringBuilder b, int len);
    [StructLayout(LayoutKind.Sequential)] struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid g; public int flags; public IntPtr reserved; }
    [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("setupapi.dll", CharSet=CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr h, uint flags);
    [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr d, ref Guid g, uint i, ref SP_DEVICE_INTERFACE_DATA data);
    [DllImport("setupapi.dll", CharSet=CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SP_DEVICE_INTERFACE_DATA data, IntPtr detail, int size, out int req, IntPtr info);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

    // Paths of present HID interfaces whose path contains filter (e.g. "vid_2dc8&pid_301c"); null = all.
    public static List<string> FindPaths(string filter) {
        var list = new List<string>(); Guid g; HidD_GetHidGuid(out g);
        IntPtr set = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x12);   // DIGCF_PRESENT | DIGCF_DEVICEINTERFACE
        if (set == new IntPtr(-1)) return list;
        try {
            var d = new SP_DEVICE_INTERFACE_DATA(); d.cbSize = Marshal.SizeOf(d);
            for (uint i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref d); i++) {
                int req; SetupDiGetDeviceInterfaceDetail(set, ref d, IntPtr.Zero, 0, out req, IntPtr.Zero);
                IntPtr mem = Marshal.AllocHGlobal(req);
                try {
                    Marshal.WriteInt32(mem, IntPtr.Size == 8 ? 8 : 6);
                    if (SetupDiGetDeviceInterfaceDetail(set, ref d, mem, req, out req, IntPtr.Zero)) {
                        string p = Marshal.PtrToStringUni(new IntPtr(mem.ToInt64() + 4));
                        if (filter == null || p.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0) list.Add(p);
                    }
                } finally { Marshal.FreeHGlobal(mem); }
            }
        } finally { SetupDiDestroyDeviceInfoList(set); }
        return list;
    }

    // Opens a gamepad/joystick interface for shared reading; null if it isn't one or can't be opened (e.g. controller off).
    public static FileStream Open(string path, out int reportLen) {
        reportLen = 0;
        var h = CreateFile(path, 0x80000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (h.IsInvalid) return null;
        IntPtr pp; var caps = new byte[64];
        if (!HidD_GetPreparsedData(h, out pp)) { h.Dispose(); return null; }
        HidP_GetCaps(pp, caps); HidD_FreePreparsedData(pp);
        int usage = BitConverter.ToUInt16(caps, 0), page = BitConverter.ToUInt16(caps, 2);
        reportLen = BitConverter.ToUInt16(caps, 4);
        if (page != 1 || (usage != 4 && usage != 5) || reportLen < 2) { h.Dispose(); return null; }   // Generic Desktop joystick/gamepad only
        return new FileStream(h, FileAccess.Read, reportLen, false);
    }
    public static string Name(string path) {
        using (var h = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero)) {
            var sb = new StringBuilder(128);
            string product = !h.IsInvalid && HidD_GetProductString(h, sb, 256) ? sb.ToString().Trim() : "";
            if (product.Length > 6 && product.Contains(" ")) return product;   // some receivers report junk like "IDLE"; fall back to the maker
            string vp = VidPid(path) ?? "";
            string maker = vp.StartsWith("vid_2dc8") ? "8BitDo" : vp.StartsWith("vid_045e") ? "Xbox" : vp.StartsWith("vid_054c") ? "PlayStation"
                         : vp.StartsWith("vid_057e") ? "Nintendo" : vp.StartsWith("vid_046d") ? "Logitech" : "";
            return maker.Length > 0 ? maker + " controller" : (product.Length > 0 ? product : "Game controller");
        }
    }
    public static string VidPid(string path) {
        var m = System.Text.RegularExpressions.Regex.Match(path, "vid_[0-9a-f]{4}&pid_[0-9a-f]{4}", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return m.Success ? m.Value.ToLowerInvariant() : null;
    }
}

// One open HID interface plus a blocking read loop that another thread can cancel.
public class HidSession : IDisposable {
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll")] static extern IntPtr OpenThread(uint access, bool inherit, uint id);
    [DllImport("kernel32.dll")] static extern bool CancelSynchronousIo(IntPtr thread);
    [DllImport("kernel32.dll")] static extern bool CancelIoEx(SafeFileHandle h, IntPtr overlapped);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    readonly FileStream fs; public readonly int Length; public readonly string Path;
    volatile uint tid; volatile bool stopped;
    HidSession(FileStream f, int len, string path) { fs = f; Length = len; Path = path; }
    public static HidSession TryOpen(string path) { int len; var f = Hid.Open(path, out len); return f == null ? null : new HidSession(f, len, path); }
    public void ReadLoop(Action<byte[]> onReport) {
        tid = GetCurrentThreadId();
        var buf = new byte[Length];
        try { while (!stopped && fs.Read(buf, 0, Length) > 0) onReport(buf); } catch { }
    }
    public void Dispose() {
        stopped = true;
        try { CancelIoEx(fs.SafeFileHandle, IntPtr.Zero); } catch { }
        if (tid != 0) { IntPtr h = OpenThread(0x0001, false, tid); if (h != IntPtr.Zero) { CancelSynchronousIo(h); CloseHandle(h); } }   // unblocks a waiting Read
        try { fs.Dispose(); } catch { }
    }
}
// ---------- Learning which bit a button sets ----------
// The user presses the button twice; once nothing has changed for 0.6s we pick the bit that flipped on its own the most.
// Ignored: bytes that change while nobody touches the controller (timers, motion sensors), any byte that takes more
// than two values (sticks and triggers drift a little while you press), and changes of several bits in one byte (d-pad hat).
public class BitLearner {
    readonly int quietMs; readonly DateTime started; byte[] prev, jitter;
    readonly Dictionary<int, HashSet<byte>> seen = new Dictionary<int, HashSet<byte>>();   // byte index -> values seen
    readonly Dictionary<long, int> flips = new Dictionary<long, int>();                    // (byte, bit) -> times it changed on its own
    readonly object gate = new object();
    DateTime lastFlip; int reportId;
    const int SettleMs = 600;   // decide once nothing changed for this long
    public BitLearner(DateTime now, int quietMs) { started = now; this.quietMs = quietMs; }
    public bool Quiet(DateTime now) { return (now - started).TotalMilliseconds < quietMs; }

    void See(byte[] rep) {
        for (int k = 1; k < rep.Length; k++) { HashSet<byte> s; if (!seen.TryGetValue(k, out s)) seen[k] = s = new HashSet<byte>(); s.Add(rep[k]); }
    }
    void Remember(byte[] rep) {
        if (jitter == null || jitter.Length != rep.Length) jitter = new byte[rep.Length];
        prev = (byte[])rep.Clone();
    }
    // Feed every report. Returns {reportId, byte, mask} once decided; also call Decide on a timer,
    // because quiet pads (like the 8BitDo 2C) send nothing after the last release.
    public int[] FeedButton(byte[] rep, DateTime now) {
        lock (gate) {
            bool fresh = prev == null || prev.Length != rep.Length || rep[0] != prev[0];
            if (!fresh && Quiet(now)) for (int k = 1; k < rep.Length; k++) jitter[k] |= (byte)(rep[k] ^ prev[k]);
            else if (!fresh) {
                for (int k = 1; k < rep.Length; k++) {
                    int d = (rep[k] ^ prev[k]) & ~jitter[k];
                    if (d == 0 || (d & (d - 1)) != 0) continue;   // only a single bit changing within its byte counts
                    long key = k * 256L + d; int n; flips.TryGetValue(key, out n); flips[key] = n + 1;
                    lastFlip = now; reportId = rep[0];
                }
            }
            Remember(rep); See(rep);
        }
        return Decide(now);
    }
    public int[] Decide(DateTime now) {
        lock (gate) {
            if (flips.Count == 0 || (now - lastFlip).TotalMilliseconds < SettleMs) return null;
            // Pressed and released twice = 3+ flips (the very first press may have had no "before"),
            // in a byte that only ever showed two values (a button, not an analog axis).
            var best = flips.Where(f => f.Value >= 3)
                            .Select(f => new { k = (int)(f.Key / 256), m = (int)(f.Key % 256), n = f.Value })
                            .Where(c => seen[c.k].Count <= 2)
                            .OrderByDescending(c => c.n).ThenBy(c => c.k)   // tie: buttons come before axes in gamepad reports
                            .FirstOrDefault();
            return best == null ? null : new[] { reportId, best.k, best.m };
        }
    }
    // Detecting the controller: true once the user clearly does something (any non-noise change, or a first report from a quiet device).
    public bool FeedAny(byte[] rep, DateTime now) {
        if (Quiet(now)) {
            if (prev != null && prev.Length == rep.Length) for (int k = 1; k < rep.Length; k++) jitter[k] |= (byte)(rep[k] ^ prev[k]);
            Remember(rep); return false;
        }
        if (prev == null || prev.Length != rep.Length) { Remember(rep); return true; }   // silent until now: that was the user
        bool changed = false;
        for (int k = 1; k < rep.Length; k++) if (((rep[k] ^ prev[k]) & ~jitter[k]) != 0) changed = true;
        Remember(rep);
        return changed;
    }
}

// ---------- Tray UI ----------
// The menu is the native Windows menu (same as Discord's), switched to dark mode when Windows apps are dark.

// 16x16 pixel-art gamepad with a gradient body: green = on, orange = paused, light grey = controller off.
public static class Ui {
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
    // gradient top, gradient bottom, bumpers/buttons
    static readonly Color[] Green  = { Color.FromArgb(190, 255, 60), Color.FromArgb(0, 190, 170), Color.FromArgb(255, 60, 200) };   // lime > teal
    static readonly Color[] Orange = { Color.FromArgb(255, 170, 40), Color.FromArgb(210, 20, 30), Color.FromArgb(255, 236, 90) };  // orange > blood red, hellfire-yellow buttons
    static readonly Color[] OffGrey = { Color.FromArgb(175, 180, 200), Color.FromArgb(140, 146, 170), Color.FromArgb(88, 94, 122) };   // darker buttons so they show on the grey body
    static readonly string[] Pad = {
        "................",
        "................",
        "................",
        "...MMM....MMM...",
        "..CCCCCCCCCCCC..",
        ".CCCCCCCCCCCCCC.",
        ".CCNCCCCCCCCMCC.",
        "CCNNNCCCCCCMCMCC",
        "CCCNCCCCCCCCMCCC",
        "CCCCCCCCCCCCCCCC",
        "CCCCCNNCCNNCCCCC",
        "CCCCCC....CCCCCC",
        "CCCCC......CCCCC",
        ".CCC........CCC.",
        "................",
        "................" };   // C = body, M = bumpers/buttons, N = d-pad and sticks
    static readonly Color Navy = Color.FromArgb(18, 22, 58);
    static Color Mix(Color a, Color b, float t) { return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t)); }

    // state: On / Paused / Off.
    public static Bitmap Pixel(string state) {
        var p = state == "On" ? Green : state == "Paused" ? Orange : OffGrey;
        var b = new Bitmap(16, 16);
        for (int y = 0; y < 16; y++) for (int x = 0; x < 16; x++) {
            char ch = Pad[y][x]; if (ch == '.') continue;
            b.SetPixel(x, y, ch == 'M' ? p[2] : ch == 'N' ? Navy : Mix(p[0], p[1], (y - 3) / 10f));
        }
        return b;
    }
    public static Icon StatusIcon(string state) {
        int s = SystemInformation.SmallIconSize.Width;
        using (var px = Pixel(state))
        using (var bmp = new Bitmap(s, s)) {
            using (var g = Graphics.FromImage(bmp)) {   // shortcut: nearest-neighbour scaling; at 150% some pixels come out 1 vs 2 wide, fine at 100%/200%
                g.InterpolationMode = InterpolationMode.NearestNeighbor; g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(px, 0, 0, s, s);
            }
            IntPtr h = bmp.GetHicon();
            var icon = (Icon)Icon.FromHandle(h).Clone(); DestroyIcon(h); return icon;
        }
    }
}

// Flat button with soft rounded corners and hover/pressed shades (Windows 11 look). Also used for the key pickers (Chevron = true).
public class RoundButton : Button {
    public Color Fill = Color.White, Hover = Color.WhiteSmoke, Pressed = Color.Gainsboro, Edge = Color.Silver, Ink = Color.Black, Dim = Color.Gray, Back = Color.White;
    public float Radius = 4, Zoom = 1;   // Zoom = display scaling (1 = 100%)
    public bool Chevron;
    bool hot, down;
    public RoundButton() {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0;
    }
    protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hot = down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { down = true; Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    public static GraphicsPath Round(RectangleF r, float rad) {
        var p = new GraphicsPath(); float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure(); return p;
    }
    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics; g.Clear(Back); g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Radius * Zoom)) {
            using (var b = new SolidBrush(down ? Pressed : hot ? Hover : Fill)) g.FillPath(b, path);
            using (var p = new Pen(Edge)) g.DrawPath(p, path);
        }
        if (Focused && ShowFocusCues)   // keyboard focus ring, only when navigating with Tab
            using (var ring = Round(new RectangleF(2.5f * Zoom, 2.5f * Zoom, Width - 5.5f * Zoom, Height - 5.5f * Zoom), Math.Max(1, Radius - 2) * Zoom))
            using (var p = new Pen(Color.FromArgb(150, Ink), 1.2f * Zoom)) g.DrawPath(p, ring);
        var ink = Enabled ? Ink : Dim;
        if (Chevron) {
            TextRenderer.DrawText(g, Text, Font, new Rectangle((int)(10 * Zoom), 0, Width - (int)(34 * Zoom), Height), ink,
                                  TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            float cx = Width - 15 * Zoom, cy = Height / 2f, s = 3.5f * Zoom;
            using (var p = new Pen(Dim, 1.3f * Zoom)) g.DrawLines(p, new[] { new PointF(cx - s, cy - s / 2), new PointF(cx, cy + s / 2), new PointF(cx + s, cy - s / 2) });
        } else {
            TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width, Height), ink, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
        }
    }
}

// ---------- Look: one palette for light/dark, applied to a whole window ----------
public class Look {
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string idList);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);

    public static bool? ForceLight;   // lets the preview script render either theme
    public static bool AppsLight() {
        if (ForceLight.HasValue) return ForceLight.Value;
        var v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
        return !(v is int) || (int)v != 0;
    }
    public static readonly Color Accent = Color.FromArgb(0, 103, 192), AccentHover = Color.FromArgb(0, 90, 170), AccentPressed = Color.FromArgb(0, 78, 150);
    public bool Dark;
    public Color Bg, Fg, Dim, Field, Border, Hover, Pressed, Line;
    public static Look Current() {
        bool dark = !AppsLight();
        return new Look {
            Dark = dark,
            Bg = dark ? Color.FromArgb(32, 32, 32) : Color.White,
            Fg = dark ? Color.FromArgb(240, 240, 240) : Color.FromArgb(26, 26, 26),
            Dim = dark ? Color.FromArgb(160, 160, 160) : Color.FromArgb(105, 105, 105),
            Field = dark ? Color.FromArgb(45, 45, 45) : Color.FromArgb(251, 251, 251),
            Border = dark ? Color.FromArgb(82, 82, 82) : Color.FromArgb(200, 200, 200),
            Hover = dark ? Color.FromArgb(56, 56, 56) : Color.FromArgb(240, 240, 240),
            Pressed = dark ? Color.FromArgb(66, 66, 66) : Color.FromArgb(228, 228, 228),
            Line = dark ? Color.FromArgb(62, 62, 62) : Color.FromArgb(225, 225, 225) };
    }
    // Tags: "dim" label = secondary text, "line" label = divider, "field" panel = text field host, "on" button = toggled on.
    public void Apply(Form f, RoundButton primary) {
        f.BackColor = Bg; f.ForeColor = Fg;
        int v = Dark ? 1 : 0; DwmSetWindowAttribute(f.Handle, 20, ref v, 4);   // dark title bar (Windows 10 20H1+ / 11)
        Walk(f, primary);
    }
    void Walk(Control parent, RoundButton primary) {
        foreach (Control c in parent.Controls) {
            if (c is Label) { c.BackColor = "line".Equals(c.Tag) ? Line : Bg; c.ForeColor = "dim".Equals(c.Tag) ? Dim : Fg; }
            else if (c is Panel && "field".Equals(c.Tag)) { c.BackColor = Field; foreach (Control t in c.Controls) { t.BackColor = Field; t.ForeColor = Fg; } }
            else if (c is RoundButton) Style((RoundButton)c, c == primary || "on".Equals(c.Tag));
            else if (c is CheckBox) { c.BackColor = Bg; SetWindowTheme(c.Handle, Dark ? "DarkMode_Explorer" : "Explorer", null); }
            else if (c is PictureBox) c.BackColor = Bg;
            if (!(c is RoundButton) && !(c is Panel && "field".Equals(c.Tag))) Walk(c, primary);
            c.Invalidate(true);
        }
    }
    public void Style(RoundButton b, bool accent) {
        b.Back = Bg; b.Fill = accent ? Accent : Field; b.Hover = accent ? AccentHover : Hover; b.Pressed = accent ? AccentPressed : Pressed;
        b.Edge = accent ? Accent : Border; b.Ink = accent ? Color.White : Fg; b.Dim = accent ? Color.FromArgb(200, 220, 240) : Dim;
        b.Invalidate();
    }
}

// Small shared helpers for the two windows.
public static class Kit {
    public static float Dpi(Control c) { using (var g = c.CreateGraphics()) return g.DpiX / 96f; }
    public static RoundButton Button(Control parent, string text, Rectangle r, float k) {
        var b = new RoundButton { Text = text, Bounds = r, Zoom = k }; parent.Controls.Add(b); return b;
    }
    public static Label Label(Control parent, string text, Rectangle r, string tag) {
        var l = new Label { Text = text, Bounds = r, AutoSize = false, TextAlign = ContentAlignment.MiddleLeft, Tag = tag, AutoEllipsis = true };
        parent.Controls.Add(l); return l;
    }
    // Text box inside a rounded field, same corners and border as the buttons.
    public static TextBox Field(Control parent, string text, Rectangle r, float k, Func<Look> look) {
        var host = new Panel { Bounds = r, Tag = "field" };
        host.Paint += (s, e) => {
            var lk = look(); var g = e.Graphics; g.Clear(lk.Bg); g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = RoundButton.Round(new RectangleF(0.5f, 0.5f, host.Width - 1.5f, host.Height - 1.5f), 4 * k)) {
                using (var b = new SolidBrush(lk.Field)) g.FillPath(b, path);
                using (var p = new Pen(lk.Border)) g.DrawPath(p, path);
            }
        };
        var tb = new TextBox { Text = text, MaxLength = 20, BorderStyle = BorderStyle.None, Width = r.Width - (int)(18 * k) };
        tb.Location = new Point((int)(10 * k), (r.Height - tb.PreferredHeight) / 2 + 1);
        host.Controls.Add(tb); parent.Controls.Add(host);
        return tb;
    }
    public static string Pretty(string shortcut) { return string.IsNullOrWhiteSpace(shortcut) ? "nothing" : shortcut.Replace("+", " + "); }

    // Keys offered by the key picker, grouped like a keyboard. First entry of each group is its menu title.
    public static readonly string[][] KeyGroups = {
        new[] { "Common", "Tab", "Enter", "Escape", "Space", "Backspace", "Delete", "Insert", "PrintScreen" },
        new[] { "F1 – F12" }.Concat(Enumerable.Range(1, 12).Select(n => "F" + n)).ToArray(),
        new[] { "F13 – F24" }.Concat(Enumerable.Range(13, 12).Select(n => "F" + n)).ToArray(),
        new[] { "Letters" }.Concat(Enumerable.Range(0, 26).Select(n => ((char)('A' + n)).ToString())).ToArray(),
        new[] { "Numbers" }.Concat(Enumerable.Range(0, 10).Select(n => n.ToString())).ToArray(),
        new[] { "Navigation", "Home", "End", "PageUp", "PageDown", "Up", "Down", "Left", "Right" },
        new[] { "Media", "MediaPlayPause", "MediaNextTrack", "MediaPreviousTrack", "MediaStop", "VolumeUp", "VolumeDown", "VolumeMute" } };
    // Native Windows menu (dark in dark mode, like the tray menu).
    public static ContextMenu KeyMenu(string current, Action<string> pick) {
        var menu = new ContextMenu();
        var none = new MenuItem("(no key)") { RadioCheck = true, Checked = current == null };
        none.Click += (s, e) => pick(null);
        menu.MenuItems.Add(none); menu.MenuItems.Add("-");
        foreach (var grp in KeyGroups) {
            var sub = new MenuItem(grp[0]);
            foreach (var name in grp.Skip(1)) {
                string n = name;
                var it = new MenuItem(n) { RadioCheck = true, Checked = n == current };
                it.Click += (s, e) => pick(n);
                sub.MenuItems.Add(it);
                if (it.Checked) sub.Checked = true;
            }
            menu.MenuItems.Add(sub);
        }
        return menu;
    }
}

// ---------- Shortcut editor: Ctrl / Alt / Shift / Win toggles + one key ----------
public class ShortcutDialog : Form {
    static readonly string[] Mods = { "Ctrl", "Alt", "Shift", "Win" };
    readonly float k; Look look;
    readonly RoundButton[] mods = new RoundButton[4];
    readonly RoundButton keyBtn, ok;
    readonly Label sends;
    string key; readonly string original;
    public string Result;   // null = cancelled; "" = nothing

    int S(float v) { return (int)Math.Round(v * k); }
    public ShortcutDialog(string title, string current) {
        k = Kit.Dpi(this); look = Look.Current(); original = current ?? "";
        Text = title; ShowIcon = false; ShowInTaskbar = false; Font = new Font("Segoe UI", 9.75f);
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(S(460), S(196));

        Kit.Label(this, "Hold these", new Rectangle(S(24), S(18), S(200), S(22)), "dim");
        for (int m = 0; m < 4; m++) {
            int i = m;
            mods[m] = Kit.Button(this, Mods[m], new Rectangle(S(24 + m * 70), S(44), S(62), S(32)), k);
            mods[m].Click += (s, e) => { mods[i].Tag = "on".Equals(mods[i].Tag) ? null : "on"; look.Style(mods[i], mods[i].Tag != null); Refresh2(); };
        }
        Kit.Label(this, "and press", new Rectangle(S(310), S(18), S(120), S(22)), "dim");
        keyBtn = Kit.Button(this, "", new Rectangle(S(310), S(44), S(126), S(32)), k); keyBtn.Chevron = true;
        keyBtn.Click += (s, e) => Kit.KeyMenu(key, n => { key = n; Refresh2(); }).Show(keyBtn, new Point(0, keyBtn.Height));
        sends = Kit.Label(this, "", new Rectangle(S(24), S(92), S(412), S(26)), null);

        var clear = Kit.Button(this, "Clear", new Rectangle(S(24), S(144), S(96), S(32)), k);
        var cancel = Kit.Button(this, "Cancel", new Rectangle(S(340), S(144), S(96), S(32)), k);
        ok = Kit.Button(this, "OK", new Rectangle(S(234), S(144), S(96), S(32)), k);
        clear.Click += (s, e) => { foreach (var b in mods) b.Tag = null; key = null; Restyle(); Refresh2(); };
        ok.Click += (s, e) => { Result = Build(); DialogResult = DialogResult.OK; };
        cancel.Click += (s, e) => DialogResult = DialogResult.Cancel;
        AcceptButton = ok; CancelButton = cancel;

        var parts = original.Split('+').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
        for (int m = 0; m < 4; m++) if (parts.Any(x => Shortcut.Code(x) == Shortcut.Code(Mods[m]))) mods[m].Tag = "on";
        string last = parts.LastOrDefault(x => !Shortcut.IsModifier(Shortcut.Code(x)));
        key = last == null ? null : Kit.KeyGroups.SelectMany(g => g.Skip(1)).FirstOrDefault(x => Shortcut.Code(x) == Shortcut.Code(last));
        Refresh2();
        Load += (s, e) => Restyle();
        Shown += (s, e) => ActiveControl = null;
    }
    void Restyle() { look = Look.Current(); look.Apply(this, ok); }
    string Build() {
        if (key == null) return "";
        var p = new List<string>();
        for (int m = 0; m < 4; m++) if ("on".Equals(mods[m].Tag)) p.Add(Mods[m]);
        p.Add(key);
        string s = string.Join("+", p);
        var a = Shortcut.Parse(s); var o = Shortcut.Parse(original);   // same keys as before: keep the user's own spelling/order
        return a.Count == o.Count && !a.Except(o).Any() ? original : s;
    }
    void Refresh2() {
        keyBtn.Text = key ?? "(no key)";
        string s = Build();
        sends.Text = s.Length == 0 ? "Sends nothing" : "Sends   " + Kit.Pretty(s);
        keyBtn.Invalidate();
    }
    public static string Edit(IWin32Window owner, string title, string current) {
        using (var d = new ShortcutDialog(title, current)) return d.ShowDialog(owner) == DialogResult.OK ? d.Result : null;
    }
}

// ---------- Setup window: detect the controller, add buttons one by one, pick shortcuts ----------
public class SetupForm : Form {
    public const int MaxButtons = 8, MaxCombos = 4;
    const int W = 772, Mx = 24, RowH = 40;
    static readonly int[] Seconds = { 1, 2, 3, 5, 10, 15 };

    class BtnRow { public TextBox Name; public Panel Host; public Label Status; public RoundButton Learn, Tap, Hold, Remove; public int[] Input; public string TapKeys = "", HoldKeys = ""; }
    class ComboRow { public RoundButton A, B, Secs, Do, Remove; public Label Plus, Held, Arrow; public BtnRow ARow, BRow; public int Seconds = 10; public string Keys = ""; }

    readonly float k; Look look;
    readonly Config cfg;
    string devicePath;                                  // the controller this setup is for
    readonly List<BtnRow> rows = new List<BtnRow>();
    readonly List<ComboRow> combos = new List<ComboRow>();
    Label devStatus, sec2, sec2Line, colName, colInput, colTap, colHold, emptyNote, sec3, sec3Line, comboNote, hint;
    RoundButton detectBtn, addBtn, addCombo, saveBtn, cancelBtn;
    HidSession[] busy;                                   // controller handles open while detecting/learning
    bool wasPaused;
    public event Action<Config> Saved;

    int S(float v) { return (int)Math.Round(v * k); }

    public SetupForm(Config current, Icon icon) {
        cfg = current; k = Kit.Dpi(this); look = Look.Current();
        Text = "PadRelay setup"; Icon = icon; ShowIcon = false; Font = new Font("Segoe UI", 9.75f);   // plain title bar; the icon goes in the header
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; StartPosition = FormStartPosition.CenterScreen;

        var logo = new Bitmap(S(40), S(40));
        using (var g = Graphics.FromImage(logo)) { g.InterpolationMode = InterpolationMode.NearestNeighbor; g.PixelOffsetMode = PixelOffsetMode.Half; g.DrawImage(global::Ui.Pixel("On"), 0, 0, S(40), S(40)); }
        Controls.Add(new PictureBox { Image = logo, Size = logo.Size, Location = new Point(S(Mx), S(18)) });
        Controls.Add(new Label { Text = "Set up your controller", Font = new Font("Segoe UI Semibold", 13f), AutoSize = true, Location = new Point(S(Mx + 54), S(14)) });
        Kit.Label(this, "Add your extra buttons one by one, then pick what each press does.", new Rectangle(S(Mx + 56), S(44), S(600), S(22)), "dim");

        // 1. Controller
        Section("1.  Controller", 84);
        devStatus = Kit.Label(this, "", new Rectangle(S(Mx), S(116), S(560), S(26)), null);
        detectBtn = Kit.Button(this, "Detect", new Rectangle(S(W - Mx - 100), S(114), S(100), S(32)), k);
        detectBtn.Click += (s, e) => Detect();

        // 2. Buttons (positions set by Relayout)
        sec2 = SectionTitle("2.  Buttons"); sec2Line = SectionLine();
        colName = Kit.Label(this, "Name", Rectangle.Empty, "dim"); colInput = Kit.Label(this, "Signal", Rectangle.Empty, "dim");
        colTap = Kit.Label(this, "Tap", Rectangle.Empty, "dim"); colHold = Kit.Label(this, "Hold (0.5s)", Rectangle.Empty, "dim");
        emptyNote = Kit.Label(this, "No buttons yet. Detect your controller, then add your first button.", Rectangle.Empty, "dim");
        addBtn = Kit.Button(this, "+  Add button", Rectangle.Empty, k); addBtn.Click += (s, e) => { var r = AddRow(null); Relayout(); Learn(r); };

        // 3. Combos (optional)
        sec3 = SectionTitle("3.  Combos  (optional)"); sec3Line = SectionLine();
        comboNote = Kit.Label(this, "Two buttons held together for a few seconds, e.g. both bumpers for 10s = Alt+F4.", Rectangle.Empty, "dim");
        addCombo = Kit.Button(this, "+  Add combo", Rectangle.Empty, k); addCombo.Click += (s, e) => { AddCombo(null); Relayout(); };

        hint = Kit.Label(this, "Use the same shortcut your app (Steam, NVIDIA, Discord...) listens for. Alt+Tab: tap again quickly to keep cycling.", Rectangle.Empty, "dim");
        cancelBtn = Kit.Button(this, "Cancel", Rectangle.Empty, k); saveBtn = Kit.Button(this, "Save", Rectangle.Empty, k);
        saveBtn.Click += (s, e) => Save(); cancelBtn.Click += (s, e) => Close();
        CancelButton = cancelBtn;

        // Existing setup
        var known = (cfg.Device.Length > 0 ? Hid.FindPaths(cfg.Device) : new List<string>()).Select(p => HidSession.TryOpen(p)).FirstOrDefault(x => x != null);
        if (known != null) { devicePath = known.Path; known.Dispose(); }
        foreach (var b in cfg.Buttons) { var r = AddRow(b); r.Status.Text = InputText(r.Input); }
        foreach (var m in cfg.Combos) AddCombo(m);
        ShowDevice();
        Relayout();

        Load += (s, e) => Restyle();
        Shown += (s, e) => ActiveControl = null;   // nothing starts focused, so nothing gets a stray focus outline
        SystemEvents.UserPreferenceChanged += ThemeChanged;
        wasPaused = Macros.Paused;
        Macros.SetPaused(true);   // so pressing buttons while learning doesn't Alt+Tab away from this window
        FormClosed += (s, e) => {
            foreach (var t in timers) { t.Stop(); t.Dispose(); }
            SystemEvents.UserPreferenceChanged -= ThemeChanged; StopBusy(); Macros.SetPaused(wasPaused);
        };
    }
    void ThemeChanged(object s, UserPreferenceChangedEventArgs e) { if (IsHandleCreated) BeginInvoke(new Action(Restyle)); }
    void Restyle() { look = Look.Current(); look.Apply(this, saveBtn); }

    Label SectionTitle(string t) { var l = new Label { Text = t, Font = new Font("Segoe UI Semibold", 10.5f), AutoSize = true }; Controls.Add(l); return l; }
    Label SectionLine() { var l = new Label { Tag = "line", AutoSize = false }; Controls.Add(l); return l; }
    void Section(string text, int y) {
        var t = SectionTitle(text); t.Location = new Point(S(Mx - 2), S(y));
        var l = SectionLine(); l.Bounds = new Rectangle(S(Mx), S(y + 26), S(W - 2 * Mx), Math.Max(1, S(1)));
    }
    static string InputText(int[] input) { return input == null ? "not learned yet" : "byte " + input[1] + "  ·  bit 0x" + input[2].ToString("X2"); }
    void ShowDevice() {
        devStatus.Text = devicePath != null ? Hid.Name(devicePath) + "   (" + (Hid.VidPid(devicePath) ?? "").ToUpperInvariant().Replace("VID_", "").Replace("&PID_", ":") + ")"
                       : cfg.Device.Length > 0 ? "Your controller is off. Turn it on, then press Detect."
                       : "Turn your controller on, press Detect, then press any button on it.";
    }

    // ----- rows -----
    BtnRow AddRow(ButtonDef def) {
        var r = new BtnRow();
        string name = def != null ? def.Name : NextName();
        r.Name = Kit.Field(this, name, new Rectangle(0, 0, S(116), S(32)), k, () => look); r.Host = (Panel)r.Name.Parent;   // real position set by Relayout
        r.Status = Kit.Label(this, "", Rectangle.Empty, "dim");
        r.Learn = Kit.Button(this, "Learn", Rectangle.Empty, k);
        r.Tap = Kit.Button(this, "", Rectangle.Empty, k); r.Tap.Chevron = true;
        r.Hold = Kit.Button(this, "", Rectangle.Empty, k); r.Hold.Chevron = true;
        r.Remove = Kit.Button(this, "✕", Rectangle.Empty, k);
        if (def != null) { r.Input = new[] { def.Report, def.Byte, def.Mask }; r.TapKeys = def.Tap; r.HoldKeys = def.Hold; }
        r.Learn.Click += (s, e) => Learn(r);
        r.Tap.Click += (s, e) => { var v = ShortcutDialog.Edit(this, r.Name.Text.Trim() + " tap", r.TapKeys); if (v != null) { r.TapKeys = v; Texts(); } };
        r.Hold.Click += (s, e) => { var v = ShortcutDialog.Edit(this, r.Name.Text.Trim() + " hold", r.HoldKeys); if (v != null) { r.HoldKeys = v; Texts(); } };
        r.Remove.Click += (s, e) => RemoveRow(r);
        r.Name.TextChanged += (s, e) => Texts();
        rows.Add(r); Texts();
        if (IsHandleCreated) Restyle();
        return r;
    }
    string NextName() { for (int n = 1; ; n++) { string s = "Button " + n; if (!rows.Any(r => r.Name.Text.Trim() == s)) return s; } }
    void RemoveRow(BtnRow r) {
        if (busy != null) return;
        foreach (var c in combos.Where(c => c.ARow == r || c.BRow == r).ToList()) RemoveCombo(c);
        foreach (Control c in new Control[] { r.Host, r.Status, r.Learn, r.Tap, r.Hold, r.Remove }) { Controls.Remove(c); c.Dispose(); }
        rows.Remove(r); Relayout();
    }
    void AddCombo(ComboDef def) {
        var c = new ComboRow();
        c.A = Kit.Button(this, "", Rectangle.Empty, k); c.A.Chevron = true;
        c.Plus = Kit.Label(this, "+", Rectangle.Empty, "dim"); c.Plus.TextAlign = ContentAlignment.MiddleCenter;
        c.B = Kit.Button(this, "", Rectangle.Empty, k); c.B.Chevron = true;
        c.Held = Kit.Label(this, "held", Rectangle.Empty, "dim"); c.Held.TextAlign = ContentAlignment.MiddleCenter;
        c.Secs = Kit.Button(this, "", Rectangle.Empty, k); c.Secs.Chevron = true;
        c.Arrow = Kit.Label(this, "→", Rectangle.Empty, "dim"); c.Arrow.TextAlign = ContentAlignment.MiddleCenter;
        c.Do = Kit.Button(this, "", Rectangle.Empty, k); c.Do.Chevron = true;
        c.Remove = Kit.Button(this, "✕", Rectangle.Empty, k);
        if (def != null) {
            c.ARow = rows.FirstOrDefault(r => r.Name.Text.Trim() == def.A); c.BRow = rows.FirstOrDefault(r => r.Name.Text.Trim() == def.B);
            c.Seconds = def.HoldSeconds; c.Keys = def.Do;
        } else if (rows.Count >= 2) { c.ARow = rows[0]; c.BRow = rows[1]; }
        c.A.Click += (s, e) => RowMenu(c.ARow, r => { c.ARow = r; Texts(); }).Show(c.A, new Point(0, c.A.Height));
        c.B.Click += (s, e) => RowMenu(c.BRow, r => { c.BRow = r; Texts(); }).Show(c.B, new Point(0, c.B.Height));
        c.Secs.Click += (s, e) => {
            var m = new ContextMenu();
            foreach (var sec in Seconds) { int v = sec; var it = new MenuItem(v + " seconds") { RadioCheck = true, Checked = v == c.Seconds }; it.Click += (a, b) => { c.Seconds = v; Texts(); }; m.MenuItems.Add(it); }
            m.Show(c.Secs, new Point(0, c.Secs.Height));
        };
        c.Do.Click += (s, e) => { var v = ShortcutDialog.Edit(this, "Combo shortcut", c.Keys); if (v != null) { c.Keys = v; Texts(); } };
        c.Remove.Click += (s, e) => { RemoveCombo(c); Relayout(); };
        combos.Add(c); Texts();
        if (IsHandleCreated) Restyle();
    }
    void RemoveCombo(ComboRow c) {
        foreach (Control x in new Control[] { c.A, c.Plus, c.B, c.Held, c.Secs, c.Arrow, c.Do, c.Remove }) { Controls.Remove(x); x.Dispose(); }
        combos.Remove(c);
    }
    ContextMenu RowMenu(BtnRow current, Action<BtnRow> pick) {
        var m = new ContextMenu();
        foreach (var r in rows) { var row = r; var it = new MenuItem(r.Name.Text.Trim()) { RadioCheck = true, Checked = r == current }; it.Click += (s, e) => pick(row); m.MenuItems.Add(it); }
        return m;
    }
    void Texts() {   // button captions that depend on names and shortcuts
        foreach (var r in rows) { r.Tap.Text = Kit.Pretty(r.TapKeys); r.Hold.Text = r.HoldKeys.Length == 0 ? "same as tap" : Kit.Pretty(r.HoldKeys); r.Tap.Invalidate(); r.Hold.Invalidate(); }
        foreach (var c in combos) {
            c.A.Text = c.ARow != null ? c.ARow.Name.Text.Trim() : "pick"; c.B.Text = c.BRow != null ? c.BRow.Name.Text.Trim() : "pick";
            c.Secs.Text = c.Seconds + " s"; c.Do.Text = Kit.Pretty(c.Keys);
            foreach (var b in new[] { c.A, c.B, c.Secs, c.Do }) b.Invalidate();
        }
    }

    // Places everything for the current number of rows; the window grows instead of scrolling.
    void Relayout() {
        if (IsDisposed) return;   // a late callback after the window closed (Screen.FromControl would throw)
        int y = 164;
        sec2.Location = new Point(S(Mx - 2), S(y)); sec2Line.Bounds = new Rectangle(S(Mx), S(y + 26), S(W - 2 * Mx), Math.Max(1, S(1)));
        y += 36;
        bool any = rows.Count > 0;
        foreach (var l in new[] { colName, colInput, colTap, colHold }) l.Visible = any;
        colName.Bounds = new Rectangle(S(Mx + 2), S(y), S(100), S(20)); colInput.Bounds = new Rectangle(S(148), S(y), S(130), S(20));
        colTap.Bounds = new Rectangle(S(382), S(y), S(150), S(20)); colHold.Bounds = new Rectangle(S(550), S(y), S(150), S(20));
        if (any) y += 24;
        foreach (var r in rows) {
            r.Host.Bounds = new Rectangle(S(Mx), S(y), S(116), S(32));
            r.Name.Width = r.Host.Width - S(18); r.Name.Top = (r.Host.Height - r.Name.PreferredHeight) / 2 + 1;
            r.Status.Bounds = new Rectangle(S(148), S(y), S(138), S(32));
            r.Learn.Bounds = new Rectangle(S(290), S(y), S(80), S(32));
            r.Tap.Bounds = new Rectangle(S(380), S(y), S(160), S(32));
            r.Hold.Bounds = new Rectangle(S(548), S(y), S(160), S(32));
            r.Remove.Bounds = new Rectangle(S(W - Mx - 32), S(y), S(32), S(32));
            y += RowH;
        }
        emptyNote.Visible = !any; emptyNote.Bounds = new Rectangle(S(Mx), S(y), S(600), S(24)); if (!any) y += 30;
        addBtn.Bounds = new Rectangle(S(Mx), S(y + 2), S(140), S(32));
        bool canAdd = rows.Count < MaxButtons;   // (Visible reads false until the window is shown, so keep our own flag)
        addBtn.Visible = canAdd; addBtn.Enabled = devicePath != null && busy == null;
        y += canAdd ? 54 : 16;

        sec3.Location = new Point(S(Mx - 2), S(y)); sec3Line.Bounds = new Rectangle(S(Mx), S(y + 26), S(W - 2 * Mx), Math.Max(1, S(1)));
        y += 36;
        comboNote.Visible = combos.Count == 0; comboNote.Bounds = new Rectangle(S(Mx), S(y), S(W - 2 * Mx), S(24)); if (combos.Count == 0) y += 30;
        foreach (var c in combos) {
            c.A.Bounds = new Rectangle(S(Mx), S(y), S(124), S(32));
            c.Plus.Bounds = new Rectangle(S(Mx + 124), S(y), S(24), S(32));
            c.B.Bounds = new Rectangle(S(Mx + 148), S(y), S(124), S(32));
            c.Held.Bounds = new Rectangle(S(Mx + 272), S(y), S(44), S(32));
            c.Secs.Bounds = new Rectangle(S(Mx + 316), S(y), S(80), S(32));
            c.Arrow.Bounds = new Rectangle(S(Mx + 396), S(y), S(128), S(32));
            c.Do.Bounds = new Rectangle(S(548), S(y), S(160), S(32));
            c.Remove.Bounds = new Rectangle(S(W - Mx - 32), S(y), S(32), S(32));
            y += RowH;
        }
        addCombo.Bounds = new Rectangle(S(Mx), S(y + 2), S(140), S(32));
        bool canCombo = combos.Count < MaxCombos;
        addCombo.Visible = canCombo; addCombo.Enabled = rows.Count >= 2 && busy == null;
        y += canCombo ? 54 : 16;

        hint.Bounds = new Rectangle(S(Mx), S(y), S(W - 2 * Mx), S(22)); y += 34;
        cancelBtn.Bounds = new Rectangle(S(W - Mx - 100), S(y), S(100), S(32));
        saveBtn.Bounds = new Rectangle(S(W - Mx - 210), S(y), S(100), S(32));
        ClientSize = new Size(S(W), S(y + 52));
        var area = Screen.FromControl(this).WorkingArea;
        AutoScroll = Height > area.Height;   // only on very small screens
        if (AutoScroll) Height = area.Height;
        Texts();
        Invalidate(true);
    }

    void SetBusy(bool on) {
        if (IsDisposed) return;
        foreach (var b in new[] { detectBtn, addBtn, addCombo, saveBtn }) b.Enabled = !on;   // Relayout below sets the real state of the Add buttons
        foreach (var r in rows) { r.Learn.Enabled = !on; r.Remove.Enabled = !on; }
        if (!on) Relayout();
    }
    void StopBusy() { var b = busy; busy = null; if (b != null) foreach (var s in b) s.Dispose(); }
    void Ui(Action a) { if (!IsDisposed) try { BeginInvoke(a); } catch { } }
    // Every timer this window starts is stopped when it closes; a late tick on a closed window used to crash PadRelay.
    readonly List<System.Windows.Forms.Timer> timers = new List<System.Windows.Forms.Timer>();
    System.Windows.Forms.Timer Timer(int ms) { var t = new System.Windows.Forms.Timer { Interval = ms }; timers.Add(t); return t; }

    // Step 1: open every gamepad, wait for a quiet second, then the one that reacts is the user's.
    void Detect() {
        var sessions = Hid.FindPaths(null).Select(p => HidSession.TryOpen(p)).Where(s => s != null).ToArray();
        if (sessions.Length == 0) { devStatus.Text = "No controller found. Turn it on (or plug it in) and try again."; return; }
        busy = sessions; SetBusy(true);
        devStatus.Text = "Hands off the controller for a second...";
        var started = DateTime.Now; int done = 0;
        var t = Timer(1000);
        t.Tick += (s, e) => { t.Stop(); if (done == 0) devStatus.Text = "Now press any button on your controller..."; };
        t.Start();
        var timeout = Timer(15000);
        timeout.Tick += (s, e) => { timeout.Stop(); if (Interlocked.CompareExchange(ref done, 1, 0) == 0) { StopBusy(); SetBusy(false); devStatus.Text = "Nothing pressed. Click Detect to try again."; } };
        timeout.Start();
        foreach (var sess in sessions) {
            var s = sess; var learner = new BitLearner(started, 1000);
            new Thread(() => s.ReadLoop(rep => {
                if (learner.FeedAny(rep, DateTime.Now) && Interlocked.CompareExchange(ref done, 1, 0) == 0)
                    Ui(() => {
                        timeout.Stop(); StopBusy();
                        if (devicePath != null && Hid.VidPid(devicePath) != Hid.VidPid(s.Path)) foreach (var r in rows) { r.Input = null; r.Status.Text = InputText(null); }   // other controller: relearn
                        devicePath = s.Path; ShowDevice(); SetBusy(false); Program.Log("detected " + Hid.VidPid(s.Path) + " (" + Hid.Name(s.Path) + ")");
                    });
            })) { IsBackground = true }.Start();
        }
    }

    // Step 2: watch the controller while the user presses one button twice.
    void Learn(BtnRow r) {
        if (devicePath == null) { r.Status.Text = "Detect your controller first."; return; }
        var sess = HidSession.TryOpen(devicePath);
        if (sess == null) { r.Status.Text = "Controller is off. Turn it on."; return; }
        busy = new[] { sess }; SetBusy(true);
        r.Status.Text = "Hands off for a second...";
        var started = DateTime.Now; int done = 0; var learner = new BitLearner(started, 1000);
        var t = Timer(1000);
        t.Tick += (s, e) => { t.Stop(); if (done == 0) r.Status.Text = "Press it twice..."; };
        t.Start();
        var timeout = Timer(20000);
        timeout.Tick += (s, e) => {
            timeout.Stop();
            if (Interlocked.CompareExchange(ref done, 1, 0) == 0) { StopBusy(); SetBusy(false); r.Status.Text = "Nothing came through"; Program.Log("learn timed out for " + r.Name.Text.Trim()); }
        };
        timeout.Start();
        Action<int[]> found = bit => {   // runs on the UI thread
            if (IsDisposed) return;
            if (Interlocked.CompareExchange(ref done, 1, 0) != 0) return;
            timeout.Stop(); StopBusy(); SetBusy(false);
            var dup = rows.FirstOrDefault(o => o != r && o.Input != null && o.Input.SequenceEqual(bit));
            if (dup != null) { r.Status.Text = "Same as " + dup.Name.Text.Trim(); return; }
            r.Input = bit; r.Status.Text = InputText(bit);
            Program.Log("learned " + r.Name.Text.Trim() + " = report " + bit[0] + " byte " + bit[1] + " bit 0x" + bit[2].ToString("X2"));
        };
        var poll = Timer(100);   // quiet pads send nothing after the last release, so check on a timer too
        poll.Tick += (s, e) => { if (done != 0) { poll.Stop(); return; } var b = learner.Decide(DateTime.Now); if (b != null) found(b); };
        poll.Start();
        new Thread(() => sess.ReadLoop(rep => { var b = learner.FeedButton(rep, DateTime.Now); if (b != null) Ui(() => found(b)); })) { IsBackground = true }.Start();
    }

    void Save() {
        var unlearned = rows.FirstOrDefault(r => r.Input == null);
        if (unlearned != null) { MessageBox.Show(this, "\"" + unlearned.Name.Text.Trim() + "\" isn't learned yet. Learn it or remove it.", "PadRelay"); return; }
        if (rows.Count > 0 && devicePath == null && cfg.Device.Length == 0) { MessageBox.Show(this, "Detect your controller first.", "PadRelay"); return; }
        var c = new Config { Device = devicePath != null ? (Hid.VidPid(devicePath) ?? cfg.Device) : cfg.Device };
        var used = new HashSet<string>();
        foreach (var r in rows) {
            string name = r.Name.Text.Trim(); if (name.Length == 0) name = "Button";
            string unique = name; for (int n = 2; used.Contains(unique); n++) unique = name + " " + n;   // names must differ (combos refer to them)
            used.Add(unique); r.Name.Text = unique;
            c.Buttons.Add(new ButtonDef { Name = unique, Report = r.Input[0], Byte = r.Input[1], Mask = r.Input[2], Tap = r.TapKeys, Hold = r.HoldKeys });
        }
        foreach (var m in combos.Where(m => m.ARow != null && m.BRow != null && m.ARow != m.BRow && rows.Contains(m.ARow) && rows.Contains(m.BRow)))
            c.Combos.Add(new ComboDef { A = m.ARow.Name.Text.Trim(), B = m.BRow.Name.Text.Trim(), HoldSeconds = m.Seconds, Do = m.Keys });
        try { File.WriteAllText(Config.FilePath, c.ToText()); }
        catch (Exception ex) { MessageBox.Show(this, "Couldn't save settings: " + ex.Message, "PadRelay"); return; }
        Program.Log("setup saved: " + c.Buttons.Count + " buttons, " + c.Combos.Count + " combos, device " + c.Device);
        if (Saved != null) Saved(c);
        Close();
    }
}

public static class Program {   // public so the window and engine can write to the log
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("psapi.dll")] static extern bool EmptyWorkingSet(IntPtr p);
    // Undocumented but stable since Windows 10 1903; Electron apps (Discord) use the same calls for dark menus.
    [DllImport("uxtheme.dll", EntryPoint = "#135")] static extern int SetPreferredAppMode(int mode);   // 1 = follow the Windows apps setting
    [DllImport("uxtheme.dll", EntryPoint = "#136")] static extern void FlushMenuThemes();
    static void Trim() { GC.Collect(); EmptyWorkingSet(System.Diagnostics.Process.GetCurrentProcess().Handle); }   // drop startup memory; Windows pages back what it needs

    // Anything unexpected goes to padrelay.log next to the exe (newest at the bottom), so problems can be reported.
    public static string LogPath { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "padrelay.log"); } }
    public static void Log(string what) {
        try {
            var fi = new FileInfo(LogPath);
            if (fi.Exists && fi.Length > 256 * 1024) fi.Delete();   // keep it small
            File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + what + "\r\n");
        } catch { }
    }
    static void Crash(Exception ex, bool fatal) {
        Log((fatal ? "CRASH " : "ERROR ") + ex);
        try {
            MessageBox.Show("PadRelay ran into a problem" + (fatal ? " and has to close" : "") + ":\r\n\r\n" + ex.Message +
                            "\r\n\r\nDetails were saved to:\r\n" + LogPath, "PadRelay", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        } catch { }
    }

    [STAThread]
    static void Main() {
        var mutex = new Mutex(false, @"Local\PadRelay");
        if (!mutex.WaitOne(0)) return;   // already running
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (s, e) => Crash(e.Exception, false);   // window code: report, keep running
        AppDomain.CurrentDomain.UnhandledException += (s, e) => Crash(e.ExceptionObject as Exception ?? new Exception("unknown error"), true);
        Log("start " + Assembly.GetExecutingAssembly().GetName().Version + " on " + Environment.OSVersion);
        SetProcessDPIAware();             // sharp icon, menu and setup window at 125%/150% scaling
        Application.EnableVisualStyles();
        try { SetPreferredAppMode(1); FlushMenuThemes(); } catch { }   // older Windows: plain light menu

        var cfg = Config.Load();
        Macros.Apply(cfg);

        var icons = new[] { "On", "Off", "Paused" }.ToDictionary(s => s, s => Ui.StatusIcon(s));
        var heads = new Dictionary<string, string> { { "On", "PadRelay  ·  Controller connected" }, { "Off", "PadRelay  ·  Controller off" },
                                                     { "Paused", "PadRelay  ·  Paused" }, { "Unset", "PadRelay  ·  Not set up yet" } };
        var tips  = new Dictionary<string, string> { { "On", "PadRelay · on" }, { "Off", "PadRelay · controller off" }, { "Paused", "PadRelay · paused" }, { "Unset", "PadRelay · not set up" } };

        var header = new MenuItem("") { Enabled = false };   // greyed title line, like Discord's
        var toggle = new MenuItem("Pause macros");
        var controls = new MenuItem("Controls");
        var setup = new MenuItem("Set up controller...");
        var exit = new MenuItem("Quit PadRelay");
        var tray = new NotifyIcon { ContextMenu = new ContextMenu(new[] { header, new MenuItem("-"), toggle, controls, setup, new MenuItem("-"), exit }) };

        Action fillControls = () => {   // cheat sheet of the current setup; \t right-aligns the shortcut
            controls.MenuItems.Clear();
            foreach (var b in cfg.Buttons) {
                controls.MenuItems.Add(new MenuItem(b.Name + " tap\t" + Kit.Pretty(b.Tap)));
                if (b.Hold.Length > 0) controls.MenuItems.Add(new MenuItem(b.Name + " hold\t" + Kit.Pretty(b.Hold)));
            }
            foreach (var m in cfg.Combos) controls.MenuItems.Add(new MenuItem(m.A + " + " + m.B + " for " + m.HoldSeconds + "s\t" + Kit.Pretty(m.Do)));
            if (controls.MenuItems.Count == 0) controls.MenuItems.Add(new MenuItem("Nothing set up yet") { Enabled = false });
        };
        fillControls();

        string state = null;
        Action update = () => {
            string st = cfg.Buttons.Count == 0 ? "Unset" : Macros.Paused ? "Paused" : Macros.Connected ? "On" : "Off";
            if (st == state) return;
            state = st; tray.Icon = icons[st == "Unset" ? "Off" : st]; tray.Text = tips[st]; header.Text = heads[st];
            toggle.Text = st == "Paused" ? "Resume macros" : "Pause macros"; toggle.Enabled = st != "Unset";
            Trim();
        };

        SetupForm open = null;
        Action showSetup = () => {
            if (open != null) { open.Activate(); return; }
            open = new SetupForm(cfg, icons["On"]);
            open.Saved += c => { cfg = c; Macros.Apply(c); fillControls(); };
            open.FormClosed += (s, e) => { open = null; state = null; update(); };
            open.Show();
        };
        setup.Click += (s, e) => showSetup();

        SystemEvents.UserPreferenceChanged += (s, e) => { try { FlushMenuThemes(); } catch { } };   // menu follows light/dark switches
        EventHandler flip = (s, e) => { if (open == null && cfg.Buttons.Count > 0) { Macros.SetPaused(!Macros.Paused); update(); } };
        toggle.Click += flip;
        tray.MouseDoubleClick += (s, e) => { if (e.Button == MouseButtons.Left) { if (cfg.Buttons.Count == 0) showSetup(); else flip(s, e); } };
        exit.Click += (s, e) => { Log("quit from tray menu"); Macros.SetPaused(true); tray.Visible = false; Application.Exit(); };
        update(); tray.Visible = true;
        var timer = new System.Windows.Forms.Timer { Interval = 1000 }; timer.Tick += (s, e) => update(); timer.Start();
        Macros.StartTicker(); Macros.StartDeviceLoop();
        if (cfg.Buttons.Count == 0) showSetup();   // new users (or an empty setup): walk them through it
        Application.Run();
        GC.KeepAlive(mutex);
    }
}
