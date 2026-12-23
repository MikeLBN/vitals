// Vitals - reads Libre Hardware Monitor through its Remote Web Server (http://localhost:8085/data.json).
// (Libre Hardware Monitor 0.9.x has no WMI provider any more; the web server is the way it shares its sensors.)
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;

namespace Vitals
{
    sealed class LhmClient
    {
        public string BaseUrl = "http://localhost:8085";
        public bool Discover = true;           // also look at 127.0.0.1 and this PC's own addresses (off when watching another PC)
        public string MachineName { get; private set; }
        public string User = "", Password = "";
        public bool Connected { get; private set; }
        public string Error { get; private set; }
        public int SensorCount { get; private set; }
        public string Version { get; private set; }

        DateTime nextTry = DateTime.MinValue;
        string lastHead = "", lastType = ""; int lastStatus;

        public LhmClient() { Error = "Not checked yet"; }

        /// <summary>Forget the backoff so the next round tries straight away (after settings change or "Try again").</summary>
        public void RetryNow() { nextTry = DateTime.MinValue; ActiveUrl = null; }

        public string DataUrl
        {
            get
            {
                string b = (BaseUrl ?? "").Trim();
                if (b.Length == 0) b = "http://localhost:8085";
                if (!b.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !b.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) b = "http://" + b;
                b = b.TrimEnd('/');
                if (b.EndsWith("/data.json", StringComparison.OrdinalIgnoreCase)) return b;
                return b + "/data.json";
            }
        }

        /// <summary>The address that answered last (the one in Settings, 127.0.0.1 or one of this PC's own addresses).</summary>
        public string ActiveUrl { get; private set; }

        /// <summary>Where to look: the address in Settings, then 127.0.0.1 and each of this PC's own IPv4 addresses on the
        /// same port. Libre Hardware Monitor's Interface / Port setting can tie its web server to one network address,
        /// and then "localhost" gets no answer.</summary>
        public List<string> Candidates()
        {
            var l = new List<string>();
            string conf = DataUrl;
            l.Add(conf);
            if (!Discover) return l;
            int port = 8085; string path = "/data.json";
            Uri u;
            if (Uri.TryCreate(conf, UriKind.Absolute, out u)) { port = u.Port; path = u.AbsolutePath; }
            Add(l, "http://127.0.0.1:" + port + path);
            foreach (var ip in OwnAddresses()) Add(l, "http://" + ip + ":" + port + path);
            return l;
        }

        static void Add(List<string> l, string url) { foreach (var x in l) if (string.Equals(x, url, StringComparison.OrdinalIgnoreCase)) return; l.Add(url); }

        /// <summary>This PC's IPv4 addresses, those of adapters with a gateway (the main network) first.</summary>
        public static List<string> OwnAddresses()
        {
            var first = new List<string>(); var rest = new List<string>();
            try
            {
                foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback) continue;
                    var props = ni.GetIPProperties();
                    bool gw = props.GatewayAddresses.Count > 0;
                    foreach (var a in props.UnicastAddresses)
                        if (a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !IPAddress.IsLoopback(a.Address))
                            (gw ? first : rest).Add(a.Address.ToString());
                }
            }
            catch { }
            first.AddRange(rest);
            return first;
        }

        /// <summary>Reads all sensors. Keeps using the address that answered; if it stops answering (for example after the
        /// PC got a new address), looks again. When Libre Hardware Monitor can't be found, waits 5 s before the next try,
        /// so a stopped LHM costs nothing.</summary>
        public void Collect(List<Reading> into)
        {
            if (DateTime.UtcNow < nextTry) return;
            string tried = null;
            if (ActiveUrl != null)
            {
                if (TryRead(ActiveUrl, 3000, into)) return;
                tried = ActiveUrl;
            }
            string auth = null, noSensors = null;
            var looked = new List<string>();
            foreach (var url in Candidates())
            {
                if (url == tried) { looked.Add(HostOf(url)); continue; }
                if (TryRead(url, url == DataUrl ? 2500 : 1200, into)) return;
                looked.Add(HostOf(url));
                if (lastAuth && auth == null) auth = url;
                if (lastNoSensors && noSensors == null) noSensors = Error;
            }
            Connected = false;
            ActiveUrl = null;
            if (auth != null) Error = "Libre Hardware Monitor at " + auth.Replace("/data.json", "") + " asks for a user name and password (Authentication is on in its Remote Web Server). Put the same ones under Sign-in.";
            else if (noSensors != null) Error = noSensors;
            else Error = "Libre Hardware Monitor didn't answer at " + string.Join(", ", looked.ToArray()) + ". Is it running, with Options › Remote Web Server › Run ticked?";
            nextTry = DateTime.UtcNow.AddSeconds(5);
        }

        static string HostOf(string url)
        {
            Uri u;
            return Uri.TryCreate(url, UriKind.Absolute, out u) ? u.Host + ":" + u.Port : url;
        }

        bool lastAuth, lastNoSensors;

        bool TryRead(string url, int timeoutMs, List<Reading> into)
        {
            lastAuth = lastNoSensors = false;
            int before = into.Count;
            try
            {
                string json = Fetch(url, timeoutMs);
                MachineName = Parse(json, into);
                SensorCount = into.Count - before;
                if (SensorCount == 0)
                {
                    lastNoSensors = true;
                    throw new Exception("Libre Hardware Monitor answered at " + url + ", but Vitals found no sensors in its answer. " + Answer());
                }
                Connected = true;
                ActiveUrl = url;
                Error = null;
                return true;
            }
            catch (Exception ex)
            {
                if (into.Count > before) into.RemoveRange(before, into.Count - before);
                var we = ex as WebException;
                var hr = we != null ? we.Response as HttpWebResponse : null;
                lastAuth = hr != null && hr.StatusCode == HttpStatusCode.Unauthorized;
                if (ex is FormatException) lastNoSensors = true;
                Error = Describe(ex, url);
                return false;
            }
        }

        string Describe(Exception ex, string url)
        {
            var we = ex as WebException;
            if (we != null)
            {
                var hr = we.Response as HttpWebResponse;
                if (hr != null && hr.StatusCode == HttpStatusCode.Unauthorized) return "Libre Hardware Monitor asks for a user name and password (Authentication is on).";
                if (hr != null) return "Libre Hardware Monitor answered " + (int)hr.StatusCode + " " + hr.StatusDescription + ".";
                if (we.Status == WebExceptionStatus.ConnectFailure) return "Nothing answers at " + url + ".";
                if (we.Status == WebExceptionStatus.Timeout) return "No answer in time from " + url + ".";
                if (we.Status == WebExceptionStatus.NameResolutionFailure) return "The address " + url + " couldn't be found.";
                return we.Message;
            }
            if (ex is FormatException) return "The answer from " + url + " isn't Libre Hardware Monitor data. " + Answer();
            return ex.Message;
        }

        /// <summary>What came back, for the message when it can't be used: status, type and the first characters.</summary>
        string Answer()
        {
            string head = lastHead.Replace("\r", " ").Replace("\n", " ").Replace("\t", " ");
            while (head.Contains("  ")) head = head.Replace("  ", " ");
            if (head.Length > 140) head = head.Substring(0, 140) + "…";
            return "(HTTP " + lastStatus + (lastType.Length > 0 ? ", " + lastType : "") + ", starts with: " + (head.Length == 0 ? "nothing" : head) + ")";
        }

        string Fetch(string url, int timeoutMs)
        {
            var r = (HttpWebRequest)WebRequest.Create(url);
            r.Timeout = timeoutMs;
            r.ReadWriteTimeout = timeoutMs;
            r.KeepAlive = true;
            r.Proxy = null;                       // localhost: never through a system proxy
            r.UserAgent = "Vitals";
            r.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            if (!string.IsNullOrEmpty(User))
                r.Headers["Authorization"] = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(User + ":" + (Password ?? "")));
            using (var resp = (HttpWebResponse)r.GetResponse())
            using (var rd = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            {
                lastStatus = (int)resp.StatusCode;
                lastType = resp.ContentType ?? "";
                string body = rd.ReadToEnd();
                lastHead = body.Length > 300 ? body.Substring(0, 300) : body;
                return body;
            }
        }

        // ---- data.json ----
        // { "id":0, "Text":"Sensor", "Children":[ { "Text":"PC-NAME", "Children":[ hardware… ] } ] }
        // hardware: { "Text":"AMD Ryzen 7 5800X", "HardwareId":"/amdcpu/0", "Children":[ type group… ] }
        // type group: { "Text":"Temperatures", "Children":[ sensor… ] }   (sub-hardware such as a Super I/O chip can sit under a hardware node)
        // sensor: { "Text":"Core (Tctl/Tdie)", "SensorId":"/amdcpu/0/temperature/2", "Type":"Temperature", "Value":"45.3 °C", "RawValue":45.25, … }

        /// <summary>Adds the sensors in a data.json to the list; returns the computer's name.</summary>
        public static string Parse(string json, List<Reading> into)
        {
            var root = Json.Parse(json) as Dictionary<string, object>;
            if (root == null || !root.ContainsKey("Children")) throw new FormatException("No sensor tree");
            Walk(root, 0, null, null, null, HardwareKind.Other, into);
            var kids = Kids(root);
            var pc = kids != null && kids.Count > 0 ? kids[0] as Dictionary<string, object> : null;
            return pc != null ? Json.Str(pc, "Text") : null;
        }

        /// <summary>A plain GET (used for another PC's Vitals too).</summary>
        public static string Get(string url, int timeoutMs, string user, string password)
        {
            var c = new LhmClient { User = user ?? "", Password = password ?? "" };
            return c.Fetch(url, timeoutMs);
        }

        static List<object> Kids(Dictionary<string, object> n)
        {
            object ch;
            return n.TryGetValue("Children", out ch) ? ch as List<object> : null;
        }

        static bool HasSensorChild(Dictionary<string, object> n)
        {
            var kids = Kids(n);
            if (kids != null)
                foreach (var c in kids)
                {
                    var d = c as Dictionary<string, object>;
                    if (d != null && d.ContainsKey("SensorId")) return true;
                }
            return false;
        }

        /// <summary>Walks the tree. Depth 0 is "Sensor", depth 1 the computer; below that every node is hardware, a group of
        /// one sensor type ("Temperatures"), or a sensor. Versions up to 0.9.4 don't mark hardware with a HardwareId, so a node
        /// counts as hardware when it isn't a sensor and doesn't hold sensors directly; its id then comes from its sensors'
        /// ids ("/amdcpu/0/temperature/2" belongs to "/amdcpu/0").</summary>
        static void Walk(Dictionary<string, object> n, int depth, string hwId, string hwName, string topName, HardwareKind hwKind, List<Reading> into)
        {
            string sensorId = Json.Str(n, "SensorId");
            if (sensorId != null)
            {
                var r = new Reading();
                r.Source = "lhm";
                r.Id = "lhm:" + sensorId;
                r.Name = (Json.Str(n, "Text") ?? sensorId).Trim();
                if (r.Name.Length == 0) r.Name = sensorId;
                r.Type = Units.ParseType(Json.Str(n, "Type"));
                if (r.Type == SensorType.Other) r.Type = GuessType(sensorId);
                string ownHw = HardwareOf(sensorId);
                r.HardwareId = hwId ?? ownHw ?? "/unknown";
                r.HardwareName = hwName ?? topName ?? r.HardwareId;
                r.Group = topName;
                r.Kind = hwKind != HardwareKind.Other ? hwKind : KindOf(r.HardwareId, null);
                // RawValue is a number in newer builds, text such as "45,3 °C" in 0.9.5 and 0.9.6; older ones only have Value
                object rv;
                if (n.TryGetValue("RawValue", out rv) && rv != null)
                    r.Value = rv is double ? (float)(double)rv : Units.ParseText(rv as string, r.Type);
                else
                    r.Value = Units.ParseText(Json.Str(n, "Value"), r.Type);
                // without its PawnIO driver, Libre Hardware Monitor sends exactly 0 for temperatures it can't read
                if (r.Type == SensorType.Temperature && r.Value == 0f) r.Value = float.NaN;
                into.Add(r);
                return;
            }

            string id = Json.Str(n, "HardwareId");
            bool isHardware = id != null || (depth >= 2 && !HasSensorChild(n));
            if (isHardware)
            {
                string name = Json.Str(n, "Text") ?? id ?? "Hardware";
                if (id == null) id = FirstSensorHardware(n);
                if (hwName == null) { topName = name; hwName = name; }
                else hwName = topName + " › " + name;
                hwId = id;
                hwKind = KindOf(id, Json.Str(n, "ImageURL"));
            }
            var kids = Kids(n);
            if (kids != null)
                foreach (var c in kids)
                {
                    var d = c as Dictionary<string, object>;
                    if (d != null) Walk(d, depth + 1, hwId, hwName, topName, hwKind, into);
                }
        }

        /// <summary>"/amdcpu/0/temperature/2" -> "/amdcpu/0".</summary>
        static string HardwareOf(string sensorId)
        {
            if (string.IsNullOrEmpty(sensorId)) return null;
            int a = sensorId.LastIndexOf('/');
            if (a <= 0) return null;
            int b = sensorId.LastIndexOf('/', a - 1);
            return b > 0 ? sensorId.Substring(0, b) : null;
        }

        /// <summary>The hardware id of the first sensor that sits directly in this node's own type groups.</summary>
        static string FirstSensorHardware(Dictionary<string, object> n)
        {
            var kids = Kids(n);
            if (kids == null) return null;
            foreach (var c in kids)
            {
                var g = c as Dictionary<string, object>;
                if (g == null || !HasSensorChild(g)) continue;
                foreach (var x in Kids(g))
                {
                    var d = x as Dictionary<string, object>;
                    string sid = d != null ? Json.Str(d, "SensorId") : null;
                    if (sid != null) return HardwareOf(sid);
                }
            }
            return null;
        }

        /// <summary>Older versions don't send "Type"; the sensor id has it ("/amdcpu/0/temperature/2").</summary>
        static SensorType GuessType(string sensorId)
        {
            var parts = sensorId.Split('/');
            if (parts.Length >= 2) return Units.ParseType(parts[parts.Length - 2]);
            return SensorType.Other;
        }

        static readonly string[] StoragePrefixes = { "/hdd", "/ssd", "/nvme", "/storage", "/scsi", "/ata", "/usb", "/sd/", "/mmc", "/raid", "/sas", "/ahci", "/virtual", "/disk" };

        /// <summary>What kind of hardware an LHM hardware id stands for ("/amdcpu/0", "/gpu-nvidia/0", "/lpc/nct6798d/0" …).
        /// The web server's icon name ("images_icon/hdd.png") settles ids that changed between versions.</summary>
        public static HardwareKind KindOf(string hwId, string imageUrl)
        {
            string h = (hwId ?? "").ToLowerInvariant();
            string img = (imageUrl ?? "").ToLowerInvariant();
            if (h.StartsWith("/amdcpu") || h.StartsWith("/intelcpu") || h.StartsWith("/genericcpu") || h.StartsWith("/cpu") || img.EndsWith("/cpu.png")) return HardwareKind.Cpu;
            if (h.StartsWith("/gpu") || img.EndsWith("/nvidia.png") || img.EndsWith("/ati.png") || img.EndsWith("/intel.png")) return HardwareKind.Gpu;
            if (h.StartsWith("/ram") || h.StartsWith("/vram") || h.StartsWith("/memory") || img.EndsWith("/ram.png")) return HardwareKind.Memory;
            if (h.StartsWith("/lpc/ec") || h.Contains("embeddedcontroller")) return HardwareKind.EmbeddedController;
            if (h.StartsWith("/lpc") || h.StartsWith("/superio") || img.EndsWith("/chip.png")) return HardwareKind.SuperIO;
            if (h.StartsWith("/motherboard") || h.StartsWith("/mainboard") || img.EndsWith("/mainboard.png")) return HardwareKind.Motherboard;
            foreach (var p in StoragePrefixes) if (h.StartsWith(p)) return HardwareKind.Storage;
            if (img.EndsWith("/hdd.png")) return HardwareKind.Storage;
            if (h.StartsWith("/nic") || h.StartsWith("/network") || img.EndsWith("/nic.png")) return HardwareKind.Network;
            if (h.StartsWith("/battery") || img.EndsWith("/battery.png")) return HardwareKind.Battery;
            if (h.StartsWith("/psu") || img.EndsWith("/power-supply.png")) return HardwareKind.Psu;
            return (img.EndsWith("/fan.png") || h.StartsWith("/aquacomputer") || h.StartsWith("/nzxt") || h.StartsWith("/heatmaster") || h.StartsWith("/aeolus") || h.StartsWith("/bigng") || h.StartsWith("/tbalancer") || h.StartsWith("/corsair"))
                ? HardwareKind.Cooler : HardwareKind.Other;
        }
    }
}
