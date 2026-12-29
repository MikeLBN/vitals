// Vitals - watching another PC: reads a Vitals that shares its data (http://pc:8086/vitals.json, everything that PC's
// Vitals shows, processes included) or, failing that, Libre Hardware Monitor's own web server on that PC (http://pc:8085/data.json).
// Started with "Vitals.exe --host <address>".
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;

namespace Vitals
{
    sealed class RemoteClient
    {
        public string Host = "";              // as given: "pc", "pc:9000", "192.168.1.5", "http://pc:9000"
        public string User = "", Password = "";
        public bool Connected { get; private set; }
        public string Error { get; private set; }
        public string MachineName { get; private set; }
        public string Kind { get; private set; }          // "Vitals" or "Libre Hardware Monitor", once connected
        public string Url { get; private set; }
        public List<Proc> Processes { get; private set; } // null unless the other PC's Vitals shares them
        public Controls Controls { get; private set; }    // what its controls choose from (its Vitals only)
        public int SensorCount { get; private set; }
        readonly LhmClient lhm = new LhmClient { Discover = false };
        DateTime nextTry = DateTime.MinValue;

        public RemoteClient() { Error = "Not checked yet"; }

        public void RetryNow() { nextTry = DateTime.MinValue; Kind = null; }

        /// <summary>Host and port as given ("pc" / "pc:9000" / a URL); port 0 when none was given.</summary>
        public static void SplitHost(string given, out string host, out int port)
        {
            string h = (given ?? "").Trim();
            port = 0;
            Uri u;
            if (h.IndexOf("://", StringComparison.Ordinal) > 0 && Uri.TryCreate(h, UriKind.Absolute, out u)) { host = u.Host; port = u.IsDefaultPort && h.IndexOf(":" + u.Port, StringComparison.Ordinal) < 0 ? 0 : u.Port; return; }
            h = h.TrimEnd('/');
            int c = h.LastIndexOf(':');
            if (c > 0 && h.IndexOf(':') == c)
            {
                int p;
                if (int.TryParse(h.Substring(c + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out p)) { port = p; h = h.Substring(0, c); }
            }
            host = h;
        }

        /// <summary>The label for a settings file: "192.168.1.5_8086".</summary>
        public static string ProfileName(string given)
        {
            string host; int port;
            SplitHost(given, out host, out port);
            var sb = new StringBuilder();
            foreach (char ch in (host + (port > 0 ? "_" + port : "")).ToLowerInvariant()) sb.Append(char.IsLetterOrDigit(ch) || ch == '.' || ch == '-' || ch == '_' ? ch : '_');
            return sb.ToString();
        }

        public void Collect(List<Reading> into)
        {
            if (DateTime.UtcNow < nextTry) return;
            string host; int port;
            SplitHost(Host, out host, out port);
            if (host.Length == 0) { Error = "No address given."; Connected = false; return; }
            string hostPart = host.Contains(":") ? "[" + host + "]" : host;
            string err1 = null, err2 = null;
            if (Kind != "Libre Hardware Monitor")
            {
                string url = "http://" + hostPart + ":" + (port > 0 ? port : Server.DefaultPort) + "/vitals.json";
                int before = into.Count;
                try
                {
                    string json = LhmClient.Get(url, 3000, User, Password);
                    string machine;
                    List<Proc> procs; Controls ctl;
                    ParseVitals(json, into, out machine, out procs, out ctl);
                    MachineName = machine; Processes = procs; Controls = ctl; SensorCount = into.Count - before;
                    Kind = "Vitals"; Url = url; Connected = true; Error = null;
                    return;
                }
                catch (Exception ex) { if (into.Count > before) into.RemoveRange(before, into.Count - before); err1 = url + ": " + Short(ex); if (Kind == "Vitals") Kind = null; }
            }
            {
                string url = "http://" + hostPart + ":" + (port > 0 ? port : 8085) + "/data.json";
                lhm.BaseUrl = url; lhm.User = User; lhm.Password = Password;
                lhm.RetryNow();
                int before = into.Count;
                lhm.Collect(into);
                if (lhm.Connected)
                {
                    SensorCount = into.Count - before;
                    AddTotals(into, before);
                    MachineName = lhm.MachineName; Processes = null; Controls = null;
                    Kind = "Libre Hardware Monitor"; Url = url; Connected = true; Error = null;
                    return;
                }
                err2 = lhm.Error;
                if (Kind == "Libre Hardware Monitor") Kind = null;
            }
            Connected = false;
            Error = "Couldn't read " + host + ". " + (err1 != null ? "Vitals: " + err1 + " " : "") + "Libre Hardware Monitor: " + err2;
            nextTry = DateTime.UtcNow.AddSeconds(5);
        }

        static string Short(Exception ex)
        {
            var we = ex as WebException;
            if (we != null && we.Response is HttpWebResponse) return "answered " + (int)((HttpWebResponse)we.Response).StatusCode + ".";
            if (we != null && we.Status == WebExceptionStatus.ConnectFailure) return "nothing answers.";
            if (we != null && we.Status == WebExceptionStatus.Timeout) return "no answer in time.";
            return ex.Message;
        }

        /// <summary>Libre Hardware Monitor alone has no totals for the network and disks: add them from its adapters and drives.</summary>
        static void AddTotals(List<Reading> list, int from)
        {
            double down = 0, up = 0, rd = 0, wr = 0; bool net = false, disk = false;
            for (int i = from; i < list.Count; i++)
            {
                var r = list[i];
                if (r.Type != SensorType.Throughput || float.IsNaN(r.Value)) continue;
                if (r.Kind == HardwareKind.Network) { net = true; if (r.Name.StartsWith("Download", StringComparison.OrdinalIgnoreCase)) down += r.Value; else if (r.Name.StartsWith("Upload", StringComparison.OrdinalIgnoreCase)) up += r.Value; }
                if (r.Kind == HardwareKind.Storage) { disk = true; if (r.Name.StartsWith("Read", StringComparison.OrdinalIgnoreCase)) rd += r.Value; else if (r.Name.StartsWith("Write", StringComparison.OrdinalIgnoreCase)) wr += r.Value; }
            }
            if (net)
            {
                list.Add(Total("net/down", "Download (all adapters)", HardwareKind.Network, "All network adapters", down));
                list.Add(Total("net/up", "Upload (all adapters)", HardwareKind.Network, "All network adapters", up));
            }
            if (disk)
            {
                list.Add(Total("disk/read", "Read speed (all drives)", HardwareKind.Storage, "All drives", rd));
                list.Add(Total("disk/write", "Write speed (all drives)", HardwareKind.Storage, "All drives", wr));
            }
        }

        static Reading Total(string id, string name, HardwareKind k, string hw, double v)
        {
            return new Reading { Id = "all:" + id, Name = name, HardwareId = "all/" + id.Split('/')[0], HardwareName = hw, Group = "Totals", Kind = k, Type = SensorType.Throughput, Value = (float)v, Source = "lhm" };
        }

        // ---- vitals.json ----

        public static void ParseVitals(string json, List<Reading> into, out string machine, out List<Proc> procs)
        {
            Controls ctl;
            ParseVitals(json, into, out machine, out procs, out ctl);
        }

        public static void ParseVitals(string json, List<Reading> into, out string machine, out List<Proc> procs, out Controls controls)
        {
            var o = Json.Parse(json) as Dictionary<string, object>;
            object cv;
            controls = o != null && o.TryGetValue("controls", out cv) ? Controls.From(cv as Dictionary<string, object>) : null;
            if (o == null || Json.Str(o, "app") != "Vitals") throw new FormatException("Not a Vitals answer");
            machine = Json.Str(o, "machine");
            object a;
            if (o.TryGetValue("sensors", out a) && a is List<object>)
                foreach (var x in (List<object>)a)
                {
                    var d = x as Dictionary<string, object>;
                    if (d == null) continue;
                    var r = new Reading
                    {
                        Id = Json.Str(d, "id"), Name = Json.Str(d, "name"), HardwareId = Json.Str(d, "hw") ?? "", HardwareName = Json.Str(d, "hwName") ?? "",
                        Group = Json.Str(d, "group"), Source = Json.Str(d, "src") ?? "lhm", Value = (float)Json.Num(d, "value", double.NaN), Text = Json.Str(d, "text")
                    };
                    if (r.Id == null || r.Name == null) continue;
                    HardwareKind k; SensorType t;
                    r.Kind = Enum.TryParse(Json.Str(d, "kind") ?? "", out k) ? k : HardwareKind.Other;
                    r.Type = Enum.TryParse(Json.Str(d, "type") ?? "", out t) ? t : SensorType.Other;
                    into.Add(r);
                }
            procs = null;
            if (o.TryGetValue("processes", out a) && a is List<object>)
            {
                procs = new List<Proc>();
                foreach (var x in (List<object>)a)
                {
                    var d = x as Dictionary<string, object>;
                    if (d == null) continue;
                    procs.Add(new Proc
                    {
                        Pid = (int)Json.Num(d, "pid", 0), Name = Json.Str(d, "name") ?? "?", Cpu = (float)Json.Num(d, "cpu", 0),
                        PrivateWs = (long)Json.Num(d, "mem", 0), Io = (float)Json.Num(d, "io", 0), Threads = (int)Json.Num(d, "threads", 0),
                        HasWindow = Json.Bool(d, "app", false), WindowTitle = Json.Str(d, "title"), ParentPid = (int)Json.Num(d, "parent", 0)
                    });
                }
            }
        }

        /// <param name="picks">optional: which sensor fills each dashboard spot, as a JSON object (for the web page)</param>
        /// <summary>Runs a control on the other PC (its Vitals, with "Allow actions" on). Null, or why it failed.</summary>
        public string Act(string act, string arg, string password)
        {
            string host; int port;
            SplitHost(Host, out host, out port);
            if (Kind != "Vitals") return "The other PC isn't sharing through Vitals.";
            string url = "http://" + (host.Contains(":") ? "[" + host + "]" : host) + ":" + (port > 0 ? port : Server.DefaultPort) + "/action";
            try
            {
                var rq = (HttpWebRequest)WebRequest.Create(url);
                rq.Method = "POST"; rq.Timeout = 8000; rq.ReadWriteTimeout = 8000; rq.Proxy = null;
                rq.ContentType = "application/x-www-form-urlencoded";
                rq.Headers["X-Vitals"] = "1";
                if (!string.IsNullOrEmpty(password)) rq.Headers["X-Vitals-Password"] = Uri.EscapeDataString(password);
                byte[] body = Encoding.UTF8.GetBytes("act=" + Uri.EscapeDataString(act) + "&arg=" + Uri.EscapeDataString(arg ?? ""));
                rq.ContentLength = body.Length;
                using (var st = rq.GetRequestStream()) st.Write(body, 0, body.Length);
                using (var rs = (HttpWebResponse)rq.GetResponse())
                using (var rd = new System.IO.StreamReader(rs.GetResponseStream(), Encoding.UTF8)) return ActResult(rd.ReadToEnd());
            }
            catch (WebException we)
            {
                var r = we.Response as HttpWebResponse;
                if (r != null) try { using (r) using (var rd = new System.IO.StreamReader(r.GetResponseStream(), Encoding.UTF8)) return ActResult(rd.ReadToEnd()); } catch { }
                return Short(we);
            }
            catch (Exception ex) { return ex.Message; }
        }

        static string ActResult(string json)
        {
            var o = Json.Parse(json) as Dictionary<string, object>;
            if (o == null) return "The other PC answered with something Vitals can't read.";
            return Json.Bool(o, "ok", false) ? null : Json.Str(o, "error") ?? "It didn't work.";
        }

        public static string WriteVitals(string machine, bool lhmConnected, List<Reading> readings, List<Proc> procs, string picks = null, string controls = null)
        {
            var sb = new StringBuilder(64 * 1024);
            var inv = CultureInfo.InvariantCulture;
            sb.Append("{\"app\":\"Vitals\",\"version\":").Append(Q(BuildInfo.Version)).Append(",\"machine\":").Append(Q(machine)).Append(",\"accent\":").Append(Q(Theme.AccentHex)).Append(",\"theme\":").Append(Theme.WebJson)
              .Append(",\"lhm\":").Append(lhmConnected ? "true" : "false").Append(",\"sensors\":[");
            for (int i = 0; i < readings.Count; i++)
            {
                var r = readings[i];
                if (i > 0) sb.Append(',');
                sb.Append("{\"id\":").Append(Q(r.Id)).Append(",\"name\":").Append(Q(r.Name)).Append(",\"hw\":").Append(Q(r.HardwareId))
                  .Append(",\"hwName\":").Append(Q(r.HardwareName)).Append(",\"group\":").Append(Q(r.Group)).Append(",\"src\":").Append(Q(r.Source))
                  .Append(",\"kind\":").Append(Q(r.Kind.ToString())).Append(",\"type\":").Append(Q(r.Type.ToString()))
                  .Append(",\"unit\":").Append(Q(Units.Unit(r.Type))).Append(",\"value\":")
                  .Append(float.IsNaN(r.Value) || float.IsInfinity(r.Value) ? "null" : r.Value.ToString("R", inv));
                if (r.Text != null) sb.Append(",\"text\":").Append(Q(r.Text));
                sb.Append('}');
            }
            sb.Append(']');
            if (picks != null) sb.Append(",\"picks\":").Append(picks);
            if (controls != null) sb.Append(",\"controls\":").Append(controls);
            if (procs != null)
            {
                sb.Append(",\"processes\":[");
                for (int i = 0; i < procs.Count; i++)
                {
                    var p = procs[i];
                    if (i > 0) sb.Append(',');
                    sb.Append("{\"pid\":").Append(p.Pid.ToString(inv)).Append(",\"name\":").Append(Q(p.Name)).Append(",\"cpu\":").Append(p.Cpu.ToString("0.##", inv))
                      .Append(",\"mem\":").Append(p.PrivateWs.ToString(inv)).Append(",\"io\":").Append(p.Io.ToString("0", inv)).Append(",\"threads\":").Append(p.Threads.ToString(inv)).Append(",\"parent\":").Append(p.ParentPid.ToString(inv));
                    if (p.HasWindow) sb.Append(",\"app\":true,\"title\":").Append(Q(p.WindowTitle));
                    sb.Append('}');
                }
                sb.Append(']');
            }
            sb.Append('}');
            return sb.ToString();
        }

        static string Q(string s) { return Json.Write(s ?? ""); }
    }
}
