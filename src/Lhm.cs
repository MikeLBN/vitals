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
        public string User = "", Password = "";
        public bool Connected { get; private set; }
        public string Error { get; private set; }
        public int SensorCount { get; private set; }
        public string Version { get; private set; }

        DateTime nextTry = DateTime.MinValue;

        public LhmClient() { Error = "Not checked yet"; }

        /// <summary>Forget the backoff so the next round tries straight away (after settings change or "Try again").</summary>
        public void RetryNow() { nextTry = DateTime.MinValue; }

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

        /// <summary>Reads all sensors. When Libre Hardware Monitor can't be reached, waits 5 s before the next try
        /// so a stopped LHM costs nothing.</summary>
        public void Collect(List<Reading> into)
        {
            if (DateTime.UtcNow < nextTry) return;
            try
            {
                string json = Fetch(DataUrl, 1500);
                int before = into.Count;
                Parse(json, into);
                SensorCount = into.Count - before;
                if (SensorCount == 0) throw new Exception("Libre Hardware Monitor answered, but sent no sensors.");
                Connected = true;
                Error = null;
            }
            catch (Exception ex)
            {
                Connected = false;
                Error = Describe(ex);
                nextTry = DateTime.UtcNow.AddSeconds(5);
            }
        }

        string Describe(Exception ex)
        {
            var we = ex as WebException;
            if (we != null)
            {
                var hr = we.Response as HttpWebResponse;
                if (hr != null && hr.StatusCode == HttpStatusCode.Unauthorized) return "Libre Hardware Monitor asks for a user name and password (Authentication is on).";
                if (hr != null) return "Libre Hardware Monitor answered " + (int)hr.StatusCode + " " + hr.StatusDescription + ".";
                if (we.Status == WebExceptionStatus.ConnectFailure) return "Nothing answers at " + BaseUrl + ". Is Libre Hardware Monitor running with its Remote Web Server on?";
                if (we.Status == WebExceptionStatus.Timeout) return "Libre Hardware Monitor didn't answer in time.";
                if (we.Status == WebExceptionStatus.NameResolutionFailure) return "The address " + BaseUrl + " couldn't be found.";
                return we.Message;
            }
            if (ex is FormatException) return "The answer from " + BaseUrl + " isn't Libre Hardware Monitor data.";
            return ex.Message;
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
                return rd.ReadToEnd();
        }

        // ---- data.json ----
        // { "id":0, "Text":"Sensor", "Children":[ { "Text":"PC-NAME", "Children":[ hardware… ] } ] }
        // hardware: { "Text":"AMD Ryzen 7 5800X", "HardwareId":"/amdcpu/0", "Children":[ type group… ] }
        // type group: { "Text":"Temperatures", "Children":[ sensor… ] }   (sub-hardware such as a Super I/O chip can sit under a hardware node)
        // sensor: { "Text":"Core (Tctl/Tdie)", "SensorId":"/amdcpu/0/temperature/2", "Type":"Temperature", "Value":"45.3 °C", "RawValue":45.25, … }

        public static void Parse(string json, List<Reading> into)
        {
            var root = Json.Parse(json) as Dictionary<string, object>;
            if (root == null || !root.ContainsKey("Children")) throw new FormatException("No sensor tree");
            Walk(root, null, null, null, HardwareKind.Other, into);
        }

        static void Walk(Dictionary<string, object> n, string hwId, string hwName, string topName, HardwareKind hwKind, List<Reading> into)
        {
            string sensorId = Json.Str(n, "SensorId");
            if (sensorId != null && hwId != null)
            {
                var r = new Reading();
                r.Source = "lhm";
                r.Id = "lhm:" + sensorId;
                r.Name = Json.Str(n, "Text") ?? sensorId;
                r.Type = Units.ParseType(Json.Str(n, "Type"));
                r.HardwareId = hwId;
                r.HardwareName = hwName;
                r.Group = topName;
                r.Kind = hwKind;
                // RawValue is a number in newer builds, text such as "45,3 °C" in 0.9.6 and older; very old builds only have Value.
                object rv;
                if (n.TryGetValue("RawValue", out rv))
                    r.Value = rv is double ? (float)(double)rv : rv == null ? float.NaN : Units.ParseLoose(rv as string);
                else
                    r.Value = Units.ParseLoose(Json.Str(n, "Value"));
                if (r.Type == SensorType.Other) r.Type = GuessType(sensorId);
                // without its PawnIO driver, Libre Hardware Monitor sends exactly 0 for temperatures it can't read
                if (r.Type == SensorType.Temperature && r.Value == 0f) r.Value = float.NaN;
                into.Add(r);
                return;
            }
            string id = Json.Str(n, "HardwareId");
            if (id != null)
            {
                string name = Json.Str(n, "Text") ?? id;
                if (hwId == null) { topName = name; hwName = name; }
                else hwName = topName + " › " + name;
                hwId = id;
                hwKind = KindOf(id, Json.Str(n, "ImageURL"));
            }
            object ch;
            if (n.TryGetValue("Children", out ch) && ch is List<object>)
                foreach (var c in (List<object>)ch)
                {
                    var d = c as Dictionary<string, object>;
                    if (d != null) Walk(d, hwId, hwName, topName, hwKind, into);
                }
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
