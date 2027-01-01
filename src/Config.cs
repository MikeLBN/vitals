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
        public List<string> groups = new List<string>();       // dashboard groups in order: "id|name|1" (1 = collapsed)
        public List<string> tiles = new List<string>();        // dashboard layout in order: "gauge:CpuLoad|s", "chart:net|w", "sensor:<id>|s" …; empty = default
        public bool chartFill = true;                          // filled area under chart lines
        public bool liveTiles = true;                          // small tiles turn to their other side now and then, like Windows 8
        public bool shareEnabled = false;                      // serve this PC's data to other Vitals windows and browsers
        public int sharePort = 8086;
        public bool shareActions = false;    // other devices may use the controls (volume, media, power, end task)
        public string shareKey = "";         // optional password for them, as a salted PBKDF2 hash ("pbkdf2$iterations$salt$hash")
        public string remoteKey = "";        // a remote window: the other PC's password, DPAPI-encrypted
        public int winX = int.MinValue, winY = int.MinValue, winW = 0, winH = 0;
        public bool winMax = false;
        public string updateToken = "";      // DPAPI-encrypted GitHub token (the repository is private)
        public bool autoUpdateCheck = true;  // Vitals and Libre Hardware Monitor
        public bool procSteady = false;      // Processes: rows keep their places instead of following the sort
        public int scaleMode = 0;            // dashboard: 0 off, 1 scale to the window's width, 2 fit the whole window
        public int scaleCols = 0;            // the columns the layout keeps while scaled (taken from the window when turned on)
        public List<string> cardOpts = new List<string>();     // each placed tile's own settings: "tileKey|name|…", "tileKey|hide|id", "tileKey|sort|mem"
        public int themeLevel = 1;           // colors: 0 near black, 1 dark gray, 2 medium gray, 3 light gray
        public bool minimizeToTray = false;  // minimized, the window goes to the notification area (sharing keeps running)
        public string lhmExe = "";           // where Libre Hardware Monitor was last seen running (for its update check)

        // Portable: settings live next to Vitals.exe (any folder, a USB drive …). Only when that folder can't be written to
        // (such as Program Files) do they go to %APPDATA%\Vitals instead, and Settings says so.
        static string dir;
        public static bool Portable { get; private set; }
        public static string ExeDir { get { return AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/'); } }
        public static string Dir
        {
            get
            {
                if (dir == null)
                {
                    if (Writable(ExeDir)) { dir = ExeDir; Portable = true; }
                    else dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Vitals");
                }
                return dir;
            }
        }

        static bool Writable(string d)
        {
            try
            {
                string probe = Path.Combine(d, ".vitals-write-test-" + System.Diagnostics.Process.GetCurrentProcess().Id);
                File.WriteAllText(probe, "");
                File.Delete(probe);
                return true;
            }
            catch { return false; }
        }

        /// <summary>Settings file: Vitals.settings.json, or Vitals.&lt;machine&gt;.settings.json for a window watching another PC.</summary>
        public static string FilePath { get { return Path.Combine(Dir, "Vitals" + (Profile == null ? "" : "." + Profile) + ".settings.json"); } }
        public static string Profile;     // set for remote windows (the address, made safe for a file name)

        public static Config Load(string path)
        {
            try
            {
                if (!File.Exists(path))
                {
                    // v1.0.1–1.0.3 kept settings in %APPDATA%\Vitals: take them over once (that file is left alone)
                    string old = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Vitals", "settings.json");
                    if (Profile == null && File.Exists(old)) path = old; else return new Config();
                }
                return FromJson(File.ReadAllText(path, Encoding.UTF8));
            }
            catch { return new Config(); }
        }

        public static Config FromJson(string json)
        {
            var c = new Config();
            try
            {
                var d = Json.Parse(json) as Dictionary<string, object>;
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
                c.tiles = Strings(d, "tiles");
                for (int i = 0; i < c.tiles.Count; i++)
                    if (SizeOf(c.tiles[i]) == 'e') { int k = c.tiles[i].IndexOf('|'); c.tiles[i] = c.tiles[i].Substring(0, k + 1) + "x" + c.tiles[i].Substring(k + 2); }
                c.groups = Strings(d, "groups");
                foreach (var id in Strings(d, "pinned")) c.Pin(id);       // v1.0.1–1.0.4 kept pinned sensors in their own list
                c.chartFill = Json.Bool(d, "chartFill", true);
                c.liveTiles = Json.Bool(d, "liveTiles", true);
                c.shareEnabled = Json.Bool(d, "shareEnabled", false);
                c.sharePort = Clamp((int)Json.Num(d, "sharePort", 8086), 1024, 65535);
                c.shareActions = Json.Bool(d, "shareActions", false);
                c.shareKey = Json.Str(d, "shareKey") ?? "";
                c.remoteKey = Json.Str(d, "remoteKey") ?? "";
                c.winX = (int)Json.Num(d, "winX", int.MinValue);
                c.winY = (int)Json.Num(d, "winY", int.MinValue);
                c.winW = (int)Json.Num(d, "winW", 0);
                c.winH = (int)Json.Num(d, "winH", 0);
                c.winMax = Json.Bool(d, "winMax", false);
                c.updateToken = Json.Str(d, "updateToken") ?? "";
                c.autoUpdateCheck = Json.Bool(d, "autoUpdateCheck", true);
                c.lhmExe = Json.Str(d, "lhmExe") ?? "";
                c.procSteady = Json.Bool(d, "procSteady", false);
                c.scaleMode = Clamp((int)Json.Num(d, "scaleMode", 0), 0, 2);
                c.scaleCols = Clamp((int)Json.Num(d, "scaleCols", 0), 0, 40);
                c.minimizeToTray = Json.Bool(d, "minimizeToTray", false);
                c.themeLevel = Clamp((int)Json.Num(d, "themeLevel", 1), 0, 3);
                c.cardOpts = Strings(d, "cardOpts");
            }
            catch { }
            return c;
        }

        // ---- dashboard tiles: "key|size", "key|size|col,row" or "key|size|col,row|group" ----
        // size: s small 1x1, w wide 2x1, b big 2x2, x big wide 4x2 (shows everything; 1.0.7–1.0.10's "e" expanded loads as x).
        // col,row: where it was put by hand;
        // tiles without a place fill the first free spot.

        public static readonly string[] DefaultTiles =
        {
            "gauge:CpuLoad|s", "gauge:CpuTemp|s", "gauge:GpuLoad|s", "gauge:GpuTemp|s", "gauge:MemLoad|s", "gauge:CpuClock|s",
            "gauge:CpuPower|s", "gauge:GpuPower|s", "gauge:Battery|s",
            "chart:cpu|b", "chart:gpu|w", "chart:net|w", "chart:disk|w",
            "card:threads|w", "card:coreclocks|w", "card:fans|w", "card:drives|w", "card:system|w", "card:memory|w",
            "card:battery|w", "card:health|w", "card:nics|w", "chart:power|w", "chart:clocks|w", "chart:mem|w"
        };

        /// <summary>Back to the default tiles: pinned sensors and groups go too.</summary>
        public void ResetLayout() { tiles.Clear(); groups.Clear(); cardOpts.Clear(); }

        // ---- each placed tile's own settings; a second copy of a tile has its own key: "card:drives#2" ----
        public static string BaseOf(string key) { int i = key.IndexOf('#'); return i > 0 ? key.Substring(0, i) : key; }
        public bool HasBase(string baseKey) { foreach (var e in Layout) if (BaseOf(KeyOf(e)) == baseKey) return true; return false; }
        /// <summary>The key for one more copy of a tile: the plain key if none is placed, else key#2, key#3 …</summary>
        public string NewCopyKey(string baseKey)
        {
            if (IndexOf(baseKey) < 0) return baseKey;
            for (int n = 2; ; n++) if (IndexOf(baseKey + "#" + n) < 0) return baseKey + "#" + n;
        }
        public string Opt(string key, string opt)
        {
            string p = key + "|" + opt + "|";
            foreach (var o in cardOpts) if (o.StartsWith(p, StringComparison.Ordinal)) return o.Substring(p.Length);
            return null;
        }
        public void SetOpt(string key, string opt, string value)
        {
            string p = key + "|" + opt + "|";
            cardOpts.RemoveAll(o => o.StartsWith(p, StringComparison.Ordinal));
            if (!string.IsNullOrEmpty(value)) cardOpts.Add(p + value);
        }
        /// <summary>The ids a tile's settings leave out.</summary>
        public List<string> HiddenOf(string key)
        {
            var l = new List<string>(); string p = key + "|hide|";
            foreach (var o in cardOpts) if (o.StartsWith(p)) l.Add(o.Substring(p.Length));
            return l;
        }

        public bool IsHidden(string key, string id) { return cardOpts.Contains(key + "|hide|" + id); }
        public void SetHidden(string key, string id, bool hide)
        {
            string e = key + "|hide|" + id;
            cardOpts.Remove(e);
            if (hide) cardOpts.Add(e);
        }
        public void DropOpts(string key) { string p = key + "|"; cardOpts.RemoveAll(o => o.StartsWith(p, StringComparison.Ordinal)); }

        /// <summary>The dashboard layout (tiles and groups) as a file of its own.</summary>
        public string LayoutJson()
        {
            var d = new Dictionary<string, object>();
            d["vitalsLayout"] = 1.0;
            d["tiles"] = new List<object>(Layout.ToArray());
            d["groups"] = new List<object>(groups.ToArray());
            d["cardOpts"] = new List<object>(cardOpts.ToArray());
            return Json.Write(d);
        }

        /// <summary>Loads a layout file written by LayoutJson. Returns null, or why it couldn't.</summary>
        public string ApplyLayoutJson(string json)
        {
            Dictionary<string, object> d;
            try { d = Json.Parse(json) as Dictionary<string, object>; }
            catch (FormatException) { return "That file isn't a Vitals layout."; }
            if (d == null || !d.ContainsKey("tiles")) return "That file isn't a Vitals layout.";
            var t = Strings(d, "tiles");
            t.RemoveAll(e => KeyOf(e).Length == 0 || e.IndexOf(':') < 0);
            if (t.Count == 0) return "That layout has no tiles.";
            for (int i = 0; i < t.Count; i++)
                if (SizeOf(t[i]) == 'e') { int k = t[i].IndexOf('|'); t[i] = t[i].Substring(0, k + 1) + "x" + t[i].Substring(k + 2); }
            var g = Strings(d, "groups");
            g.RemoveAll(e => GroupId(e).Length == 0);
            tiles = t; groups = g;
            cardOpts = Strings(d, "cardOpts");
            return null;
        }

        public List<string> Layout { get { if (tiles.Count == 0) tiles.AddRange(DefaultTiles); return tiles; } }

        public static string KeyOf(string tile) { int i = tile.IndexOf('|'); return i > 0 ? tile.Substring(0, i) : tile; }
        public static char SizeOf(string tile) { int i = tile.IndexOf('|'); return i > 0 && i + 1 < tile.Length ? tile[i + 1] : 's'; }

        /// <summary>The tile's place on the grid when it was put there by hand.</summary>
        public static bool PlaceOf(string tile, out int col, out int row)
        {
            col = row = -1;
            var parts = tile.Split('|');
            if (parts.Length < 3) return false;
            var cr = parts[2].Split(',');
            return cr.Length == 2 && int.TryParse(cr[0], out col) && int.TryParse(cr[1], out row) && col >= 0 && row >= 0 && col < 64 && row < 1000;
        }

        public static string Entry(string key, char size, int col, int row) { return Entry(key, size, col, row, null); }

        public static string Entry(string key, char size, int col, int row, string group)
        {
            bool place = col >= 0 && row >= 0;
            return key + "|" + size + (place || !string.IsNullOrEmpty(group) ? "|" + (place ? col + "," + row : "") : "") +
                   (string.IsNullOrEmpty(group) ? "" : "|" + group);
        }

        /// <summary>The id of the dashboard group a tile is in ("" = none).</summary>
        public static string GroupOf(string tile)
        {
            var parts = tile.Split('|');
            return parts.Length >= 4 ? parts[3] : "";
        }

        // dashboard groups: "id|name|collapsed"
        public static string GroupId(string g) { return g.Split('|')[0]; }
        public static string GroupName(string g) { var p = g.Split('|'); return p.Length > 1 ? p[1] : "Group"; }
        public static bool GroupCollapsed(string g) { var p = g.Split('|'); return p.Length > 2 && p[2] == "1"; }
        public static string Group(string id, string name, bool collapsed) { return Group(id, name, collapsed, false); }
        /// <summary>below: the group sits under the one before it, in the same column (like the Windows 8 Start screen); otherwise it starts a column.</summary>
        public static string Group(string id, string name, bool collapsed, bool below) { return id + "|" + (name ?? "").Replace("|", "/").Trim() + "|" + (collapsed ? "1" : "0") + (below ? "|b" : ""); }
        public static bool GroupBelow(string g) { var p = g.Split('|'); return p.Length > 3 && p[3] == "b"; }

        public string NewGroup(string name)
        {
            int n = 1;
            while (groups.Exists(g => GroupId(g) == "g" + n)) n++;
            groups.Add(Group("g" + n, name, false));
            return "g" + n;
        }

        public int IndexOf(string key) { var l = Layout; for (int i = 0; i < l.Count; i++) if (KeyOf(l[i]) == key) return i; return -1; }
        public bool IsPinned(string sensorId) { return IndexOf("sensor:" + sensorId) >= 0; }
        public void Pin(string sensorId) { if (!IsPinned(sensorId)) Layout.Add("sensor:" + sensorId + "|s"); }
        public void Unpin(string sensorId) { int i = IndexOf("sensor:" + sensorId); if (i >= 0) Layout.RemoveAt(i); }

        static List<string> Strings(Dictionary<string, object> d, string key)
        {
            var l = new List<string>();
            object p;
            if (d.TryGetValue(key, out p) && p is List<object>)
                foreach (var x in (List<object>)p) if (x is string && !l.Contains((string)x)) l.Add((string)x);
            return l;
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
                d["tiles"] = new List<object>(tiles.ToArray());
                d["groups"] = new List<object>(groups.ToArray());
                d["chartFill"] = chartFill; d["liveTiles"] = liveTiles; d["shareEnabled"] = shareEnabled; d["sharePort"] = sharePort;
                d["winX"] = winX; d["winY"] = winY; d["winW"] = winW; d["winH"] = winH; d["winMax"] = winMax;
                d["updateToken"] = updateToken; d["autoUpdateCheck"] = autoUpdateCheck; d["lhmExe"] = lhmExe; d["procSteady"] = procSteady; d["scaleMode"] = (double)scaleMode; d["scaleCols"] = (double)scaleCols; d["minimizeToTray"] = minimizeToTray; d["themeLevel"] = (double)themeLevel;
                d["cardOpts"] = new List<object>(cardOpts.ToArray());
                d["shareActions"] = shareActions; d["shareKey"] = shareKey; d["remoteKey"] = remoteKey;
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

        /// <summary>A salted, slow hash of the sharing password; only the hash is saved.</summary>
        public static string HashKey(string password)
        {
            var salt = new byte[16];
            using (var rng = new System.Security.Cryptography.RNGCryptoServiceProvider()) rng.GetBytes(salt);
            const int n = 120000;
            using (var kdf = new System.Security.Cryptography.Rfc2898DeriveBytes(password, salt, n, System.Security.Cryptography.HashAlgorithmName.SHA256))
                return "pbkdf2$" + n + "$" + Convert.ToBase64String(salt) + "$" + Convert.ToBase64String(kdf.GetBytes(32));
        }

        public static bool CheckKey(string stored, string password)
        {
            if (string.IsNullOrEmpty(stored) || password == null) return false;
            var parts = stored.Split('$');
            int n;
            if (parts.Length != 4 || parts[0] != "pbkdf2" || !int.TryParse(parts[1], out n)) return false;
            try
            {
                byte[] salt = Convert.FromBase64String(parts[2]), want = Convert.FromBase64String(parts[3]);
                byte[] got;
                using (var kdf = new System.Security.Cryptography.Rfc2898DeriveBytes(password, salt, n, System.Security.Cryptography.HashAlgorithmName.SHA256)) got = kdf.GetBytes(want.Length);
                int diff = 0;
                for (int i = 0; i < want.Length; i++) diff |= want[i] ^ got[i];
                return diff == 0;
            }
            catch { return false; }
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
