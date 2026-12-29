// Vitals - sound (output device, volume, mute), media keys, power plans and power actions, network latency.
// All through Windows itself: Core Audio, powrprof, user32 and ICMP. No administrator rights needed.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Vitals
{
    /// <summary>A choice with an id and a name: an output device or a power plan.</summary>
    public sealed class Choice
    {
        public string Id, Name;
        public Choice(string id, string name) { Id = id; Name = name; }
    }

    /// <summary>What the dashboard's controls choose from, and whether other devices may use them.</summary>
    public sealed class Controls
    {
        public bool Actions;                 // the PC allows actions from other devices
        public string Output, Plan, FpsNote;
        public List<Choice> Outputs = new List<Choice>(), Plans = new List<Choice>();
        public List<UserSession> Sessions = new List<UserSession>();     // who is signed in
        public bool HasSessions;                                         // the PC's Vitals sends them (v1.0.34 and later)

        public static Controls Parse(string json) { return From(Json.Parse(json) as Dictionary<string, object>); }

        public static Controls From(Dictionary<string, object> d)
        {
            if (d == null) return null;
            var c = new Controls { Actions = Json.Bool(d, "actions", false), Output = Json.Str(d, "output"), Plan = Json.Str(d, "plan"), FpsNote = Json.Str(d, "fps") };
            if (c.FpsNote == "") c.FpsNote = null;
            List(d, "outputs", c.Outputs);
            List(d, "plans", c.Plans);
            object sv; if (d.TryGetValue("sessions", out sv)) { c.Sessions = Vitals.Sessions.Parse(sv); c.HasSessions = true; }
            return c;
        }

        static void List(Dictionary<string, object> d, string key, List<Choice> into)
        {
            object a;
            if (!d.TryGetValue(key, out a) || !(a is List<object>)) return;
            foreach (var x in (List<object>)a)
            {
                var e = x as Dictionary<string, object>;
                if (e != null && Json.Str(e, "id") != null) into.Add(new Choice(Json.Str(e, "id"), Json.Str(e, "name") ?? Json.Str(e, "id")));
            }
        }

        public string NameOf(List<Choice> list, string id) { foreach (var c in list) if (c.Id == id) return c.Name; return null; }
    }

    // ---- sound ----

    static class Audio
    {
        const int eRender = 0, eConsole = 0, eMultimedia = 1, eCommunications = 2, DEVICE_STATE_ACTIVE = 1, CLSCTX_ALL = 23;
        static readonly Guid IID_IAudioEndpointVolume = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A");
        static PropertyKey FriendlyName = new PropertyKey { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }
        [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")] class PolicyConfigClient { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
            [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int Item(int index, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
            [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
            [PreserveSig] int GetState(out int state);
        }

        [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int GetAt(int index, out PropertyKey key);
            [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int GetChannelCount(out int count);
            [PreserveSig] int SetMasterVolumeLevel(float db, ref Guid context);
            [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
            [PreserveSig] int GetMasterVolumeLevel(out float db);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
            [PreserveSig] int SetChannelVolumeLevel(int channel, float db, ref Guid context);
            [PreserveSig] int SetChannelVolumeLevelScalar(int channel, float level, ref Guid context);
            [PreserveSig] int GetChannelVolumeLevel(int channel, out float db);
            [PreserveSig] int GetChannelVolumeLevelScalar(int channel, out float level);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }

        // not documented, but how Windows' own sound settings choose the default device (Windows 7 to 11)
        [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPolicyConfig
        {
            [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr format);
            [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, int dflt, IntPtr format);
            [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id);
            [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr endpointFormat, IntPtr mixFormat);
            [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, int dflt, IntPtr dfltPeriod, IntPtr minPeriod);
            [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr period);
            [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr mode);
            [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr mode);
            [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr key, IntPtr value);
            [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr key, IntPtr value);
            [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
            [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string id, int visible);
        }

        [StructLayout(LayoutKind.Sequential)] struct PropertyKey { public Guid fmtid; public int pid; }
        [StructLayout(LayoutKind.Sequential)] struct PropVariant { public ushort vt; ushort r1, r2, r3; public IntPtr p; IntPtr p2; }
        [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVariant pv);

        static IMMDeviceEnumerator Enumerator() { return (IMMDeviceEnumerator)new MMDeviceEnumerator(); }

        static void Release(object o) { if (o != null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o); }

        static string NameOf(IMMDevice d)
        {
            IPropertyStore ps = null;
            try
            {
                if (d.OpenPropertyStore(0, out ps) != 0 || ps == null) return null;
                PropVariant v;
                if (ps.GetValue(ref FriendlyName, out v) != 0) return null;
                try { return v.vt == 31 ? Marshal.PtrToStringUni(v.p) : null; }   // VT_LPWSTR
                finally { PropVariantClear(ref v); }
            }
            finally { Release(ps); }
        }

        static IAudioEndpointVolume VolumeOf(IMMDevice d)
        {
            var iid = IID_IAudioEndpointVolume;
            object o;
            return d.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out o) == 0 ? o as IAudioEndpointVolume : null;
        }

        /// <summary>The default output device: its id, name, volume (0–1) and whether it's muted. False when there's none.</summary>
        public static bool Read(out string id, out string name, out float volume, out bool muted)
        {
            id = name = null; volume = float.NaN; muted = false;
            IMMDeviceEnumerator en = null; IMMDevice d = null; IAudioEndpointVolume v = null;
            try
            {
                en = Enumerator();
                if (en.GetDefaultAudioEndpoint(eRender, eMultimedia, out d) != 0 || d == null) return false;
                d.GetId(out id);
                name = NameOf(d) ?? "Speakers";
                v = VolumeOf(d);
                if (v != null)
                {
                    float l; bool m;
                    if (v.GetMasterVolumeLevelScalar(out l) == 0) volume = l;
                    if (v.GetMute(out m) == 0) muted = m;
                }
                return true;
            }
            catch { return false; }
            finally { Release(v); Release(d); Release(en); }
        }

        /// <summary>Every output device that's plugged in and turned on.</summary>
        public static List<Choice> Devices()
        {
            var list = new List<Choice>();
            IMMDeviceEnumerator en = null; IMMDeviceCollection c = null;
            try
            {
                en = Enumerator();
                if (en.EnumAudioEndpoints(eRender, DEVICE_STATE_ACTIVE, out c) != 0 || c == null) return list;
                int n; c.GetCount(out n);
                for (int i = 0; i < n; i++)
                {
                    IMMDevice d = null;
                    try
                    {
                        if (c.Item(i, out d) != 0 || d == null) continue;
                        string id; d.GetId(out id);
                        list.Add(new Choice(id, NameOf(d) ?? id));
                    }
                    finally { Release(d); }
                }
            }
            catch { }
            finally { Release(c); Release(en); }
            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            return list;
        }

        static string WithVolume(Func<IAudioEndpointVolume, int> f)
        {
            IMMDeviceEnumerator en = null; IMMDevice d = null; IAudioEndpointVolume v = null;
            try
            {
                en = Enumerator();
                if (en.GetDefaultAudioEndpoint(eRender, eMultimedia, out d) != 0 || d == null) return "No sound output.";
                v = VolumeOf(d);
                if (v == null) return "This output has no volume control.";
                int hr = f(v);
                return hr == 0 ? null : "Windows refused (0x" + hr.ToString("X8") + ").";
            }
            catch (Exception ex) { return ex.Message; }
            finally { Release(v); Release(d); Release(en); }
        }

        /// <summary>Volume 0–1 on the default output. Null, or why it failed.</summary>
        public static string SetVolume(float level)
        {
            level = Math.Max(0, Math.Min(1, level));
            return WithVolume(v => { var g = Guid.Empty; return v.SetMasterVolumeLevelScalar(level, ref g); });
        }

        public static string SetMute(bool mute) { return WithVolume(v => { var g = Guid.Empty; return v.SetMute(mute, ref g); }); }

        /// <summary>Makes this device the default output (for apps, media and calls, like Windows' sound settings).</summary>
        public static string SetDefault(string id)
        {
            object pc = null;
            try
            {
                bool known = false;
                foreach (var c in Devices()) if (c.Id == id) known = true;
                if (!known) return "That output isn't connected.";
                pc = new PolicyConfigClient();
                var p = (IPolicyConfig)pc;
                int hr = p.SetDefaultEndpoint(id, eConsole);
                if (hr == 0) hr = p.SetDefaultEndpoint(id, eMultimedia);
                if (hr == 0) hr = p.SetDefaultEndpoint(id, eCommunications);
                return hr == 0 ? null : "Windows refused (0x" + hr.ToString("X8") + ").";
            }
            catch (Exception ex) { return ex.Message; }
            finally { Release(pc); }
        }
    }

    // ---- media keys ----

    static class Media
    {
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, int flags, IntPtr extra);
        const int KEYEVENTF_EXTENDEDKEY = 1, KEYEVENTF_KEYUP = 2;

        /// <summary>Presses a media key: "play" (play/pause), "next" or "prev". The app playing (Spotify, a browser …) reacts.</summary>
        public static string Press(string which)
        {
            byte vk = which == "next" ? (byte)0xB0 : which == "prev" ? (byte)0xB1 : which == "play" ? (byte)0xB3 : (byte)0;
            if (vk == 0) return "Unknown media key.";
            keybd_event(vk, 0, KEYEVENTF_EXTENDEDKEY, IntPtr.Zero);
            keybd_event(vk, 0, KEYEVENTF_EXTENDEDKEY | KEYEVENTF_KEYUP, IntPtr.Zero);
            return null;
        }
    }

    // ---- power ----

    static class PowerCtl
    {
        [DllImport("powrprof.dll")] static extern uint PowerEnumerate(IntPtr root, IntPtr schemeGuid, IntPtr subGroup, int accessFlags, uint index, byte[] buffer, ref uint size);
        [DllImport("powrprof.dll")] static extern uint PowerReadFriendlyName(IntPtr root, ref Guid scheme, IntPtr sub, IntPtr setting, IntPtr buffer, ref uint size);
        [DllImport("powrprof.dll")] static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr guid);
        [DllImport("powrprof.dll")] static extern uint PowerSetActiveScheme(IntPtr root, ref Guid scheme);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
        [DllImport("user32.dll")] static extern bool LockWorkStation();
        const int ACCESS_SCHEME = 16;

        static string Name(Guid g)
        {
            uint size = 0;
            PowerReadFriendlyName(IntPtr.Zero, ref g, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, ref size);
            if (size == 0) return null;
            IntPtr b = Marshal.AllocHGlobal((int)size);
            try { return PowerReadFriendlyName(IntPtr.Zero, ref g, IntPtr.Zero, IntPtr.Zero, b, ref size) == 0 ? Marshal.PtrToStringUni(b) : null; }
            finally { Marshal.FreeHGlobal(b); }
        }

        /// <summary>The power plans Windows has (Balanced, High performance …).</summary>
        public static List<Choice> Plans()
        {
            var list = new List<Choice>();
            try
            {
                for (uint i = 0; i < 32; i++)
                {
                    var buf = new byte[16]; uint size = 16;
                    if (PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, ACCESS_SCHEME, i, buf, ref size) != 0) break;
                    var g = new Guid(buf);
                    list.Add(new Choice(g.ToString(), Name(g) ?? g.ToString()));
                }
            }
            catch { }
            return list;
        }

        public static string ActivePlan()
        {
            IntPtr p = IntPtr.Zero;
            try { return PowerGetActiveScheme(IntPtr.Zero, out p) == 0 ? ((Guid)Marshal.PtrToStructure(p, typeof(Guid))).ToString() : null; }
            catch { return null; }
            finally { if (p != IntPtr.Zero) LocalFree(p); }
        }

        public static string SetPlan(string id)
        {
            Guid g;
            try { g = new Guid(id); } catch { return "Unknown power plan."; }
            bool known = false;
            foreach (var c in Plans()) if (c.Id == g.ToString()) known = true;
            if (!known) return "Unknown power plan.";
            uint r = PowerSetActiveScheme(IntPtr.Zero, ref g);
            return r == 0 ? null : new System.ComponentModel.Win32Exception((int)r).Message;
        }

        /// <summary>"lock", "sleep", "restart" or "shutdown". Null, or why it failed.</summary>
        public static string Do(string what)
        {
            try
            {
                switch (what)
                {
                    case "lock": return LockWorkStation() ? null : "Windows refused.";
                    case "sleep": return Application.SetSuspendState(PowerState.Suspend, false, false) ? null : "Windows refused.";
                    case "restart": Shutdown("/r /t 0"); return null;
                    case "shutdown": Shutdown("/s /t 0"); return null;
                }
                return "Unknown action.";
            }
            catch (Exception ex) { return ex.Message; }
        }

        static void Shutdown(string args)
        {
            var psi = new ProcessStartInfo("shutdown.exe", args) { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden };
            using (Process.Start(psi)) { }
        }
    }

    // ---- latency ----

    /// <summary>Pings the router and the internet (1.1.1.1) every two seconds on its own thread, only while asked to.</summary>
    sealed class Pinger : IDisposable
    {
        public static string Internet = "1.1.1.1";
        public float Router = float.NaN, Net = float.NaN;
        public string RouterAddress;
        Thread thread;
        volatile bool stopping;
        DateTime wantedUntil;
        readonly AutoResetEvent wake = new AutoResetEvent(false);

        /// <summary>Keeps pinging for the next few seconds.</summary>
        public void Want()
        {
            wantedUntil = DateTime.UtcNow.AddSeconds(10);
            if (thread == null) { thread = new Thread(Loop) { IsBackground = true, Name = "Vitals latency", Priority = ThreadPriority.BelowNormal }; thread.Start(); }
            else wake.Set();
        }

        public bool Active { get { return DateTime.UtcNow < wantedUntil; } }

        static IPAddress Gateway()
        {
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    foreach (var g in ni.GetIPProperties().GatewayAddresses)
                        if (g.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)) return g.Address;
                }
            }
            catch { }
            return null;
        }

        static float Once(Ping p, IPAddress a)
        {
            if (a == null) return float.NaN;
            try
            {
                var r = p.Send(a, 1000);
                return r.Status == IPStatus.Success ? Math.Max(0.5f, r.RoundtripTime) : float.NaN;
            }
            catch { return float.NaN; }
        }

        void Loop()
        {
            using (var p = new Ping())
            {
                IPAddress inet = IPAddress.Parse(Internet);
                DateTime nextGw = DateTime.MinValue; IPAddress gw = null;
                while (!stopping)
                {
                    if (!Active) { Router = Net = float.NaN; wake.WaitOne(5000); continue; }
                    if (DateTime.UtcNow >= nextGw) { gw = Gateway(); RouterAddress = gw != null ? gw.ToString() : null; nextGw = DateTime.UtcNow.AddSeconds(30); }
                    Router = Once(p, gw);
                    Net = Once(p, inet);
                    wake.WaitOne(2000);
                }
            }
        }

        public void Dispose() { stopping = true; wake.Set(); }
    }

    // ---- what the dashboard's controls need: collected with the readings ----

    sealed class Extras : IDisposable
    {
        public readonly Pinger Ping = new Pinger();
        public readonly Fps Fps = new Fps();
        List<Choice> devices = new List<Choice>(), plans = new List<Choice>();
        DateTime nextLists = DateTime.MinValue;
        string audioId, plan;
        const string Group = "Windows";

        static Reading R(string id, string name, string hwId, string hwName, SensorType t, float v, string text)
        {
            return new Reading { Source = "win", Id = "win:" + id, Name = name, HardwareId = hwId, HardwareName = hwName, Group = Group, Kind = HardwareKind.Windows, Type = t, Value = v, Text = text };
        }

        /// <summary>Sound, latency and FPS readings; latency and FPS only while something shows them.</summary>
        public void Collect(List<Reading> into, bool wantPing, bool wantFps)
        {
            string id, name; float vol; bool muted;
            if (Audio.Read(out id, out name, out vol, out muted))
            {
                audioId = id;
                into.Add(R("audio/volume", "Volume", "win/audio", "Windows · Sound", SensorType.Level, float.IsNaN(vol) ? float.NaN : (float)Math.Round(vol * 100), null));
                into.Add(R("audio/device", "Output", "win/audio", "Windows · Sound", SensorType.Other, float.NaN, name));
                into.Add(R("audio/mute", "Muted", "win/audio", "Windows · Sound", SensorType.Other, muted ? 1 : 0, muted ? "Yes" : "No"));
            }
            else audioId = null;
            plan = PowerCtl.ActivePlan();
            if (DateTime.UtcNow >= nextLists)
            {
                devices = Audio.Devices();
                plans = PowerCtl.Plans();
                nextLists = DateTime.UtcNow.AddSeconds(5);
            }
            if (wantPing) Ping.Want();
            if (Ping.Active)
            {
                into.Add(R("net/ping/router", "Router", "win/latency", "Windows · Latency", SensorType.Latency, Ping.Router, null));
                into.Add(R("net/ping/internet", "Internet", "win/latency", "Windows · Latency", SensorType.Latency, Ping.Net, null));
            }
            if (wantFps) Fps.Want();
            Fps.Collect(into);
            if (WantUsers || WantProcs) ReadUsers(); else if (usersProcs != null) { usersProcs.Dispose(); usersProcs = null; users = new List<UserSession>(); }
        }

        // ---- who is signed in (only while a tile shows it or someone reads the shared data) ----
        public volatile bool WantUsers, WantProcs;

        /// <summary>A copy of the process list, for the Top processes card (null while no tile wants it).</summary>
        public List<Proc> ProcsSnapshot()
        {
            var p = usersProcs;
            if (!WantProcs || p == null) return null;
            var l = new List<Proc>();
            foreach (var x in p.List) l.Add(new Proc { Pid = x.Pid, Name = x.Name, Cpu = x.Cpu, PrivateWs = x.PrivateWs, Session = x.Session });
            return l;
        }
        List<UserSession> users = new List<UserSession>();
        ProcSampler usersProcs;
        DateTime nextUsers = DateTime.MinValue;

        void ReadUsers()
        {
            try
            {
                if (usersProcs == null) usersProcs = new ProcSampler();
                usersProcs.Sample();            // CPU needs two samples: the first round counts it as 0
                if (!WantUsers) return;
                if (DateTime.UtcNow < nextUsers) { var u = new List<UserSession>(users); Sessions.Totals(u, usersProcs.List); users = u; return; }
                nextUsers = DateTime.UtcNow.AddSeconds(2);
                users = Sessions.Read(usersProcs.List);
            }
            catch (Exception ex) { App.LogQuiet(ex); }
        }

        /// <summary>Refreshes the device and plan lists on the next round (after a change).</summary>
        public void Soon() { nextLists = DateTime.MinValue; }

        /// <summary>The lists the controls choose from, as JSON for the shared data.</summary>
        public string ControlsJson(bool actions)
        {
            var sb = new System.Text.StringBuilder(512);
            sb.Append("{\"actions\":").Append(actions ? "true" : "false");
            sb.Append(",\"output\":").Append(Json.Write(audioId ?? "")).Append(",\"outputs\":[");
            var d = devices;
            for (int i = 0; i < d.Count; i++) sb.Append(i > 0 ? "," : "").Append("{\"id\":").Append(Json.Write(d[i].Id)).Append(",\"name\":").Append(Json.Write(d[i].Name)).Append('}');
            sb.Append("],\"plan\":").Append(Json.Write(plan ?? "")).Append(",\"plans\":[");
            var p = plans;
            for (int i = 0; i < p.Count; i++) sb.Append(i > 0 ? "," : "").Append("{\"id\":").Append(Json.Write(p[i].Id)).Append(",\"name\":").Append(Json.Write(p[i].Name)).Append('}');
            sb.Append("],\"fps\":").Append(Json.Write(Fps.Note ?? "")).Append(",\"sessions\":").Append(Sessions.Json(users)).Append('}');
            return sb.ToString();
        }

        public List<Choice> Outputs { get { return devices; } }
        public List<Choice> PlansList { get { return plans; } }
        public string Output { get { return audioId; } }
        public string Plan { get { return plan; } }

        public void Dispose() { Ping.Dispose(); Fps.Dispose(); if (usersProcs != null) usersProcs.Dispose(); }
    }

    /// <summary>Everything a dashboard control can do, by name, here or for another device (the shared page, a remote window).
    /// Returns null, or why it failed.</summary>
    static class Actions
    {
        public static string Run(string act, string arg)
        {
            arg = arg ?? "";
            switch (act)
            {
                case "volume":
                    float v;
                    if (!float.TryParse(arg, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v)) return "Volume must be 0 to 100.";
                    return Audio.SetVolume(v / 100f);
                case "mute": return Audio.SetMute(arg == "1" || arg == "true");
                case "output": return Audio.SetDefault(arg);
                case "media": return Media.Press(arg);
                case "plan": return PowerCtl.SetPlan(arg);
                case "power": return PowerCtl.Do(arg);
                case "end":
                    int failed = 0, n = 0; string why = null;
                    foreach (var s in arg.Split(','))
                    {
                        int pid;
                        if (!int.TryParse(s, out pid) || pid <= 4) continue;
                        n++;
                        string e = ProcSampler.Kill(new Proc { Pid = pid });
                        if (e != null) { failed++; why = e; }
                    }
                    if (n == 0) return "No process.";
                    return failed == 0 ? null : (n > 1 ? "Ended " + (n - failed) + " of " + n + ". " : "") + why;
            }
            return "Unknown action.";
        }
    }
}
