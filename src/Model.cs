// Vitals - sensors, readings and how their values are shown.
using System;
using System.Globalization;

namespace Vitals
{
    public enum SensorType
    {
        Load, Temperature, Clock, Power, Voltage, Current, Fan, Flow, Control, Level, Factor,
        Data, SmallData, Throughput, Bytes, TimeSpan, Energy, Frequency, Noise, Humidity, Conductivity, Timing, Count, Other,
        Latency, Fps      // Vitals' own: network round trip (ms) and frames per second
    }

    public enum HardwareKind { Cpu, Gpu, Memory, Motherboard, SuperIO, Storage, Network, Battery, Psu, Cooler, EmbeddedController, Windows, Other }

    /// <summary>One value read from a source in one round.</summary>
    public sealed class Reading
    {
        public string Id, Name, HardwareId, HardwareName, Group;
        public HardwareKind Kind;
        public SensorType Type;
        public float Value;
        public string Text;      // for readings that are words (power plan, plugged in …)
        public string Source;    // "lhm" or "win"
    }

    /// <summary>A sensor with its history. History slots line up with the hub's timeline.</summary>
    public sealed class Sensor
    {
        public string Id, Name, HardwareId, HardwareName, Group, Source;
        public HardwareKind Kind;
        public SensorType Type;
        public float Value = float.NaN, Min = float.NaN, Max = float.NaN;
        public string Text;
        public double Sum; public int Samples;
        public float[] Hist;
        public int Order;
        public bool Live;        // seen in the latest round

        public float Avg { get { return Samples > 0 ? (float)(Sum / Samples) : float.NaN; } }

        /// <summary>False for readings a chart or histogram says nothing about: counters, totals, capacities, sizes,
        /// time spans (uptime), hours on, life left, timings and words. Those are shown as plain values.</summary>
        public bool Charted { get { return Units.Charted(Type, Name, Id); } }

        public void ResetMinMax() { Min = Max = Value; Sum = 0; Samples = 0; }
    }

    public static class Units
    {
        public static readonly CultureInfo US = CultureInfo.GetCultureInfo("en-US");
        public static bool Fahrenheit;

        public static string Unit(SensorType t)
        {
            switch (t)
            {
                case SensorType.Load: case SensorType.Control: case SensorType.Level: case SensorType.Humidity: return "%";
                case SensorType.Temperature: return Fahrenheit ? "°F" : "°C";
                case SensorType.Clock: return "MHz";
                case SensorType.Power: return "W";
                case SensorType.Voltage: return "V";
                case SensorType.Current: return "A";
                case SensorType.Fan: return "RPM";
                case SensorType.Flow: return "L/h";
                case SensorType.Data: return "GB";
                case SensorType.SmallData: return "MB";
                case SensorType.Throughput: return "B/s";
                case SensorType.Bytes: return "B";
                case SensorType.Energy: return "mWh";
                case SensorType.Frequency: return "Hz";
                case SensorType.Noise: return "dBA";
                case SensorType.Conductivity: return "µS/cm";
                case SensorType.Timing: return "ns";
                case SensorType.Latency: return "ms";
                case SensorType.Fps: return "FPS";
                default: return "";
            }
        }

        /// <summary>Value as shown (temperature converted when °F is chosen).</summary>
        public static float Display(SensorType t, float v)
        {
            if (t == SensorType.Temperature && Fahrenheit && !float.IsNaN(v)) return v * 9f / 5f + 32f;
            return v;
        }

        public static string Format(Sensor s) { return s == null ? "–" : s.Text ?? Format(s.Type, s.Value); }

        public static string Format(SensorType t, float v)
        {
            string n, u;
            Split(t, v, out n, out u);
            return u.Length == 0 ? n : n + " " + u;
        }

        /// <summary>Number and unit separately (gauges draw them in two sizes).</summary>
        public static void Split(SensorType t, float raw, out string number, out string unit)
        {
            unit = Unit(t);
            if (float.IsNaN(raw) || float.IsInfinity(raw)) { number = "–"; return; }
            float v = Display(t, raw);
            switch (t)
            {
                case SensorType.Load: case SensorType.Control: case SensorType.Level: case SensorType.Humidity:
                    number = v.ToString(v < 10 ? "0.0" : "0", US); break;
                case SensorType.Temperature: number = v.ToString("0", US); break;
                case SensorType.Clock:
                    if (v >= 1000) { number = (v / 1000f).ToString("0.00", US); unit = "GHz"; }
                    else number = v.ToString("0", US);
                    break;
                case SensorType.Power: number = v.ToString(v < 10 ? "0.0" : "0.#", US); break;
                case SensorType.Voltage: number = v.ToString("0.000", US); break;
                case SensorType.Current: number = v.ToString("0.00", US); break;
                case SensorType.Fan: number = v.ToString("#,0", US); break;
                case SensorType.Flow: number = v.ToString("0.0", US); break;
                case SensorType.Data: Bytes((double)v * 1024 * 1024 * 1024, out number, out unit); break;
                case SensorType.SmallData: Bytes((double)v * 1024 * 1024, out number, out unit); break;
                case SensorType.Bytes: Bytes(v, out number, out unit); break;
                case SensorType.Throughput: Bytes(v, out number, out unit); unit += "/s"; break;
                case SensorType.TimeSpan: number = Duration(v); unit = ""; break;
                case SensorType.Energy: number = v.ToString("#,0", US); break;
                case SensorType.Count: number = v.ToString("#,0", US); break;
                case SensorType.Factor: number = v.ToString("0.000", US); break;
                case SensorType.Latency: number = v.ToString(v < 10 ? "0.#" : "0", US); break;
                case SensorType.Fps: number = v.ToString("0", US); break;
                default: number = v.ToString(Math.Abs(v) < 100 ? "0.##" : "#,0", US); break;
            }
        }

        public static void Bytes(double b, out string number, out string unit)
        {
            string[] u = { "B", "KB", "MB", "GB", "TB", "PB" };
            int i = 0;
            double a = Math.Abs(b);
            while (a >= 1000 && i < u.Length - 1) { a /= 1024; b /= 1024; i++; }
            number = i == 0 ? b.ToString("0", US) : b.ToString(Math.Abs(b) < 10 ? "0.0" : "0", US);
            unit = u[i];
        }

        public static string Duration(double seconds)
        {
            if (double.IsNaN(seconds)) return "–";
            var t = System.TimeSpan.FromSeconds(Math.Max(0, seconds));
            if (t.TotalDays >= 1) return ((int)t.TotalDays).ToString(US) + " d " + t.Hours + " h";
            if (t.TotalHours >= 1) return t.Hours + " h " + t.Minutes + " min";
            if (t.TotalMinutes >= 1) return t.Minutes + " min";
            return t.Seconds + " s";
        }

        static readonly string[] staticNames =
        {
            "Life", "Remaining Life", "Available Spare", "Available Spare Threshold", "Percentage Used", "Degradation Level", "Wear",
            "Designed Capacity", "Full Charged Capacity", "Fully-Charged Capacity", "Installed", "Size", "Commit limit", "Total Memory",
            "Power On Hours", "Power On Count", "Power Cycles", "Unsafe Shutdowns", "Media Errors", "Error Info Log Entries",
            "Write Amplification", "Total Bytes Written", "Total Bytes Read", "Data Written", "Data Read", "Host Writes", "Host Reads",
            "Uptime", "Processes", "Threads", "Handles", "Power plan"
        };

        /// <summary>Whether a chart and a histogram mean something for this reading (see Sensor.Charted).</summary>
        public static bool Charted(SensorType t, string name, string id)
        {
            switch (t)
            {
                case SensorType.TimeSpan: case SensorType.Data: case SensorType.Factor: case SensorType.Energy:
                case SensorType.Timing: case SensorType.Count: case SensorType.Other:
                    return false;
            }
            if (id != null && id.Contains("audio/")) return false;     // volume: a setting, not something to chart
            if (id != null && (id.EndsWith("/total") || id.EndsWith("/free") || id.EndsWith("/commitlimit"))) return false;
            if (name != null)
                foreach (var n in staticNames) if (string.Equals(name, n, StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        /// <summary>Parses a number written as text by Libre Hardware Monitor ("45.3 °C", "45,3 °C", "1234,5 B/s").
        /// LHM writes these with its own computer's language settings and without thousands separators, so a single
        /// '.' or ',' is the decimal mark. Several of the same mark are thousands separators.</summary>
        public static float ParseLoose(string s)
        {
            if (string.IsNullOrEmpty(s)) return float.NaN;
            int i = 0;
            while (i < s.Length && !(char.IsDigit(s[i]) || ((s[i] == '-' || s[i] == '.' || s[i] == ',') && i + 1 < s.Length && char.IsDigit(s[i + 1])))) i++;
            int st = i;
            while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '-' || s[i] == '.' || s[i] == ',' || s[i] == 'E' || s[i] == 'e' || s[i] == '+' ||
                                    ((s[i] == '\u00A0' || s[i] == '\u202F') && i + 1 < s.Length && char.IsDigit(s[i + 1])))) i++;
            string n = s.Substring(st, i - st).Replace("\u00A0", "").Replace("\u202F", "");
            if (n.Length == 0) return float.NaN;
            int dots = 0, commas = 0;
            foreach (char c in n) { if (c == '.') dots++; else if (c == ',') commas++; }
            if (dots > 0 && commas > 0)
            {
                if (n.LastIndexOf('.') > n.LastIndexOf(',')) n = n.Replace(",", ""); else n = n.Replace(".", "").Replace(',', '.');
            }
            else if (commas > 1) n = n.Replace(",", "");
            else if (dots > 1) n = n.Replace(".", "");
            else if (commas == 1) n = n.Replace(',', '.');
            float r;
            return float.TryParse(n, NumberStyles.Float, CultureInfo.InvariantCulture, out r) ? r : float.NaN;
        }

        /// <summary>A value written as text with its unit ("45,3 °C", "113,5 °F", "1,2 MB/s") in the sensor's base unit
        /// (°C, bytes per second …). Older Libre Hardware Monitor versions only send such text.</summary>
        public static float ParseText(string s, SensorType t)
        {
            float v = ParseLoose(s);
            if (float.IsNaN(v) || s == null) return v;
            string u = s.ToLowerInvariant();
            if (t == SensorType.Temperature && u.Contains("°f")) return (v - 32f) * 5f / 9f;
            if (t == SensorType.Throughput)
            {
                if (u.Contains("gb/s") || u.Contains("gbps")) return v * 1073741824f;
                if (u.Contains("mb/s") || u.Contains("mbps")) return v * 1048576f;
                if (u.Contains("kb/s") || u.Contains("kbps")) return v * 1024f;
            }
            return v;
        }

        public static SensorType ParseType(string s)
        {
            SensorType t;
            if (!string.IsNullOrEmpty(s) && Enum.TryParse(s, true, out t)) return t;
            return SensorType.Other;
        }
    }
}
