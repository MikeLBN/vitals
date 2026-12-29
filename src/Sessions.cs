// Vitals - who is signed in to this PC: each Windows session, at the PC or remote, its state and idle time, and what its
// processes use. Read with the Remote Desktop Services (WTS) functions, which need no administrator.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Vitals
{
    public sealed class UserSession
    {
        public int Id;
        public string User, Client, State;    // State: "active", "idle", "disconnected"
        public bool Remote;
        public double Idle = -1;               // seconds since its last input; -1 when Windows doesn't say
        public float Cpu = float.NaN;          // % of the whole machine
        public double Mem = double.NaN;        // bytes (private working sets)
    }

    static class Sessions
    {
        [StructLayout(LayoutKind.Sequential)] struct WTS_SESSION_INFO { public int SessionId; public IntPtr WinStationName; public int State; }
        [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public int cbSize; public uint dwTime; }

        // the Unicode (W) functions: their strings are read as UTF-16, and WTSINFOW's layout is the one used below
        [DllImport("wtsapi32.dll", EntryPoint = "WTSEnumerateSessionsW", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool WTSEnumerateSessions(IntPtr server, int reserved, int version, out IntPtr info, out int count);
        [DllImport("wtsapi32.dll", EntryPoint = "WTSQuerySessionInformationW", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool WTSQuerySessionInformation(IntPtr server, int session, int cls, out IntPtr buf, out int bytes);
        [DllImport("wtsapi32.dll")] static extern void WTSFreeMemory(IntPtr p);
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO i);
        [DllImport("kernel32.dll")] static extern bool ProcessIdToSessionId(int pid, out int session);

        const int WTSUserName = 5, WTSDomainName = 7, WTSClientName = 10, WTSClientProtocolType = 16, WTSSessionInfo = 24;
        const int Active = 0, Connected = 1, Disconnected = 4, Idle = 5;

        static string Str(int s, int cls)
        {
            IntPtr b; int n;
            if (!WTSQuerySessionInformation(IntPtr.Zero, s, cls, out b, out n)) return "";
            try { return Marshal.PtrToStringUni(b) ?? ""; } finally { WTSFreeMemory(b); }
        }

        /// <summary>The signed-in sessions (not Windows' own session 0 or the listeners), with their processes' totals.</summary>
        public static List<UserSession> Read(IEnumerable<Proc> procs)
        {
            var list = new List<UserSession>();
            IntPtr info; int count;
            if (!WTSEnumerateSessions(IntPtr.Zero, 0, 1, out info, out count)) return list;
            int own = -1;
            try { ProcessIdToSessionId(System.Diagnostics.Process.GetCurrentProcess().Id, out own); } catch { }
            try
            {
                int size = Marshal.SizeOf(typeof(WTS_SESSION_INFO));
                for (int i = 0; i < count; i++)
                {
                    var si = (WTS_SESSION_INFO)Marshal.PtrToStructure(new IntPtr(info.ToInt64() + i * size), typeof(WTS_SESSION_INFO));
                    if (si.State != Active && si.State != Connected && si.State != Disconnected && si.State != Idle) continue;
                    string user = Str(si.SessionId, WTSUserName);
                    if (user.Length == 0) continue;
                    var u = new UserSession { Id = si.SessionId, User = user };
                    string dom = Str(si.SessionId, WTSDomainName);
                    if (dom.Length > 0 && !dom.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase)) u.User = dom + "\\" + user;
                    IntPtr b; int n;
                    if (WTSQuerySessionInformation(IntPtr.Zero, si.SessionId, WTSClientProtocolType, out b, out n)) { try { u.Remote = Marshal.ReadInt16(b) == 2; } finally { WTSFreeMemory(b); } }
                    if (u.Remote) { u.Client = Str(si.SessionId, WTSClientName); if (u.Client.Length == 0) u.Client = null; }
                    // WTSINFOW: LastInputTime at 192, CurrentTime at 208 (FILETIMEs); Windows leaves them 0 for the console
                    if (WTSQuerySessionInformation(IntPtr.Zero, si.SessionId, WTSSessionInfo, out b, out n))
                    {
                        try
                        {
                            if (n >= 216)
                            {
                                long last = Marshal.ReadInt64(b, 192), now = Marshal.ReadInt64(b, 208);
                                if (last > 0 && now >= last) u.Idle = (now - last) / 1e7;
                            }
                        }
                        finally { WTSFreeMemory(b); }
                    }
                    if (u.Idle < 0 && si.SessionId == own)
                    {
                        var li = new LASTINPUTINFO { cbSize = Marshal.SizeOf(typeof(LASTINPUTINFO)) };
                        if (GetLastInputInfo(ref li)) u.Idle = unchecked((uint)Environment.TickCount - li.dwTime) / 1000.0;
                    }
                    u.State = si.State == Disconnected ? "disconnected" : u.Idle >= 300 ? "idle" : "active";
                    list.Add(u);
                }
            }
            finally { WTSFreeMemory(info); }
            Totals(list, procs);
            return list;
        }

        /// <summary>Adds up each session's processes.</summary>
        public static void Totals(List<UserSession> list, IEnumerable<Proc> procs)
        {
            if (procs == null) return;
            foreach (var u in list) { u.Cpu = 0; u.Mem = 0; }
            foreach (var p in procs)
                foreach (var u in list)
                    if (u.Id == p.Session) { if (!float.IsNaN(p.Cpu)) u.Cpu += p.Cpu; u.Mem += p.PrivateWs; break; }
        }

        public static string Json(List<UserSession> list)
        {
            var sb = new System.Text.StringBuilder(256);
            sb.Append('[');
            for (int i = 0; i < list.Count; i++)
            {
                var u = list[i];
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                sb.Append(i > 0 ? "," : "").Append("{\"id\":").Append(u.Id).Append(",\"user\":").Append(Vitals.Json.Write(u.User))
                  .Append(",\"remote\":").Append(u.Remote ? "true" : "false").Append(",\"client\":").Append(Vitals.Json.Write(u.Client ?? ""))
                  .Append(",\"state\":").Append(Vitals.Json.Write(u.State)).Append(",\"idle\":").Append(Math.Round(u.Idle).ToString(inv))
                  .Append(",\"cpu\":").Append(float.IsNaN(u.Cpu) ? "null" : u.Cpu.ToString("0.0", inv))
                  .Append(",\"mem\":").Append(double.IsNaN(u.Mem) ? "null" : u.Mem.ToString("0", inv)).Append('}');
            }
            return sb.Append(']').ToString();
        }

        public static List<UserSession> Parse(object a)
        {
            var list = new List<UserSession>();
            if (!(a is List<object>)) return list;
            foreach (var x in (List<object>)a)
            {
                var e = x as Dictionary<string, object>;
                if (e == null || Vitals.Json.Str(e, "user") == null) continue;
                var u = new UserSession { Id = (int)Vitals.Json.Num(e, "id", 0), User = Vitals.Json.Str(e, "user"), Remote = Vitals.Json.Bool(e, "remote", false),
                    Client = Vitals.Json.Str(e, "client"), State = Vitals.Json.Str(e, "state") ?? "active", Idle = Vitals.Json.Num(e, "idle", -1),
                    Cpu = (float)Vitals.Json.Num(e, "cpu", double.NaN), Mem = Vitals.Json.Num(e, "mem", double.NaN) };
                if (u.Client == "") u.Client = null;
                list.Add(u);
            }
            return list;
        }
    }
}
