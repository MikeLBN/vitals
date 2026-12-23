// Vitals - settings, kept in %APPDATA%\Vitals\settings.json.
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Vitals
{
    sealed class Config
    {
        public string lhmUrl = "http://localhost:8085";
        public string lhmUser = "";
        public string lhmPassword = "";      // DPAPI-encrypted for the current Windows user ("dpapi:…")
        public bool lhmEnabled = true;
        public int intervalMs = 1000;
        public int historyMinutes = 60;
        public int chartSeconds = 300;
        public bool fahrenheit = false;
        public bool alwaysOnTop = false;
        public List<string> pinned = new List<string>();
        public int winX = int.MinValue, winY = int.MinValue, winW = 0, winH = 0;
        public bool winMax = false;
        public string updateToken = "";      // DPAPI-encrypted GitHub token (the repository is private)
        public bool autoUpdateCheck = true;

        public static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Vitals"); } }
        public static string FilePath { get { return Path.Combine(Dir, "settings.json"); } }

        public static Config Load(string path)
        {
            var c = new Config();
            try
            {
                if (!File.Exists(path)) return c;
                var d = Json.Parse(File.ReadAllText(path, Encoding.UTF8)) as Dictionary<string, object>;
                if (d == null) return c;
                c.lhmUrl = Json.Str(d, "lhmUrl") ?? c.lhmUrl;
                c.lhmUser = Json.Str(d, "lhmUser") ?? "";
                c.lhmPassword = Json.Str(d, "lhmPassword") ?? "";
                c.lhmEnabled = Json.Bool(d, "lhmEnabled", true);
                c.intervalMs = Clamp((int)Json.Num(d, "intervalMs", 1000), 250, 10000);
                c.historyMinutes = Clamp((int)Json.Num(d, "historyMinutes", 60), 5, 180);
                c.chartSeconds = Clamp((int)Json.Num(d, "chartSeconds", 300), 30, 3 * 3600);
                c.fahrenheit = Json.Bool(d, "fahrenheit", false);
                c.alwaysOnTop = Json.Bool(d, "alwaysOnTop", false);
                object p;
                if (d.TryGetValue("pinned", out p) && p is List<object>)
                    foreach (var x in (List<object>)p) if (x is string && !c.pinned.Contains((string)x)) c.pinned.Add((string)x);
                c.winX = (int)Json.Num(d, "winX", int.MinValue);
                c.winY = (int)Json.Num(d, "winY", int.MinValue);
                c.winW = (int)Json.Num(d, "winW", 0);
                c.winH = (int)Json.Num(d, "winH", 0);
                c.winMax = Json.Bool(d, "winMax", false);
                c.updateToken = Json.Str(d, "updateToken") ?? "";
                c.autoUpdateCheck = Json.Bool(d, "autoUpdateCheck", true);
            }
            catch { }
            return c;
        }

        static int Clamp(int v, int lo, int hi) { return v < lo ? lo : v > hi ? hi : v; }

        public void Save(string path)
        {
            try
            {
                var d = new Dictionary<string, object>();
                d["lhmUrl"] = lhmUrl; d["lhmUser"] = lhmUser; d["lhmPassword"] = lhmPassword; d["lhmEnabled"] = lhmEnabled;
                d["intervalMs"] = intervalMs; d["historyMinutes"] = historyMinutes; d["chartSeconds"] = chartSeconds;
                d["fahrenheit"] = fahrenheit; d["alwaysOnTop"] = alwaysOnTop;
                d["pinned"] = new List<object>(pinned.ToArray());
                d["winX"] = winX; d["winY"] = winY; d["winW"] = winW; d["winH"] = winH; d["winMax"] = winMax;
                d["updateToken"] = updateToken; d["autoUpdateCheck"] = autoUpdateCheck;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, Json.Write(d), new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
            }
            catch { }
        }

        public static string Protect(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            try { return "dpapi:" + Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(s), null, DataProtectionScope.CurrentUser)); }
            catch { return ""; }
        }

        public static string Unprotect(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (!s.StartsWith("dpapi:")) return s;
            try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(s.Substring(6)), null, DataProtectionScope.CurrentUser)); }
            catch { return ""; }
        }
    }
}
