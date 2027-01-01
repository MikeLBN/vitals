// Vitals - checks whether a newer Libre Hardware Monitor is out, and updates the copy that runs on this PC.
// The update: download the official zip from LibreHardwareMonitor/LibreHardwareMonitor's GitHub releases, check it
// (GitHub's SHA-256 for the file, or its size; the exe inside must carry the release's version), close Libre Hardware
// Monitor, write the new files over the old ones in the same folder (its settings file stays), and start it again.
// Libre Hardware Monitor normally runs as administrator, so that last part runs in a short elevated copy of Vitals
// (Vitals.exe --lhm-swap …), which is the one time Windows asks. Anything that fails is put back as it was.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;

namespace Vitals
{
    sealed class LhmInstall
    {
        public string Exe, Dir;
        public Version Version;
        public int Pid;              // 0 = not running
        public bool Elevated;        // runs as administrator (or Vitals can't tell, which means the same)
        public bool DotNet;          // the .NET (not .NET Framework) build: has LibreHardwareMonitor.runtimeconfig.json
        public string VersionText { get { return Version == null ? "unknown version" : LhmUpdate.Short(Version); } }
    }

    sealed class LhmRelease
    {
        public string Tag, PageUrl, AssetName, AssetUrl, Sha256;   // Sha256: GitHub's digest of the zip, when it gives one
        public long Size;
        public Version Latest;
    }

    static class LhmUpdate
    {
        public const string Repo = "LibreHardwareMonitor/LibreHardwareMonitor";
        public const string ExeName = "LibreHardwareMonitor.exe";
        public const string SettingsName = "LibreHardwareMonitor.config";   // its own settings: never replaced
        public static string ReleasesUrl { get { return "https://github.com/" + Repo + "/releases"; } }
        public static string LatestUrl { get { return ReleasesUrl + "/latest"; } }

        /// <summary>The Vitals.exe that does the elevated part (the tests point it at the real one).</summary>
        public static string HelperExe = null;
        /// <summary>Only the build's test sets this (GitHub limits unsigned checks from its shared machines).</summary>
        public static string ApiToken = null;

        public static string Short(Version v) { return v.Major + "." + v.Minor + "." + Math.Max(0, v.Build); }

        static Version Three(Version v) { return v == null ? null : new Version(v.Major, v.Minor, Math.Max(0, v.Build)); }

        public static bool IsNewer(LhmRelease r, LhmInstall i)
        {
            return r != null && i != null && i.Version != null && Three(r.Latest) > Three(i.Version);
        }

        // ---- finding it ----

        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder name, ref int size);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr h, int access, out IntPtr token);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool GetTokenInformation(IntPtr token, int cls, out int info, int len, out int ret);
        const int PROCESS_QUERY_LIMITED_INFORMATION = 0x1000, TOKEN_QUERY = 0x0008, TokenElevation = 20;

        static string PathOf(int pid)
        {
            IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024);
                int size = sb.Capacity;
                return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString(0, size) : null;
            }
            finally { CloseHandle(h); }
        }

        /// <summary>True when the process runs as administrator, or when Windows won't tell (which only happens then).</summary>
        static bool ElevatedProcess(int pid)
        {
            IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return true;
            try
            {
                IntPtr tok;
                if (!OpenProcessToken(h, TOKEN_QUERY, out tok)) return true;
                try { int e, ret; return !GetTokenInformation(tok, TokenElevation, out e, 4, out ret) || e != 0; }
                finally { CloseHandle(tok); }
            }
            finally { CloseHandle(h); }
        }

        public static bool SelfElevated
        {
            get { try { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); } catch { return false; } }
        }

        public static Version FileVersion(string exe)
        {
            try
            {
                var fv = FileVersionInfo.GetVersionInfo(exe);
                if (fv.FileMajorPart == 0 && fv.FileMinorPart == 0 && fv.FileBuildPart == 0) return null;
                return new Version(fv.FileMajorPart, fv.FileMinorPart, fv.FileBuildPart);
            }
            catch { return null; }
        }

        public static LhmInstall Describe(string exe, int pid)
        {
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) return null;
            var i = new LhmInstall { Exe = Path.GetFullPath(exe), Pid = pid };
            i.Dir = Path.GetDirectoryName(i.Exe);
            i.Version = FileVersion(i.Exe);
            i.Elevated = pid != 0 && ElevatedProcess(pid);
            i.DotNet = File.Exists(Path.Combine(i.Dir, "LibreHardwareMonitor.runtimeconfig.json"));
            return i;
        }

        /// <summary>The running Libre Hardware Monitor (the one at the remembered path first), or the remembered copy
        /// when it isn't running. Null when there's neither.</summary>
        public static LhmInstall Find(string remembered)
        {
            LhmInstall first = null;
            foreach (var p in Process.GetProcessesByName("LibreHardwareMonitor"))
            {
                try
                {
                    string path = PathOf(p.Id);
                    if (path == null) continue;
                    var i = Describe(path, p.Id);
                    if (i == null) continue;
                    if (remembered != null && string.Equals(i.Exe, remembered, StringComparison.OrdinalIgnoreCase)) return i;
                    if (first == null) first = i;
                }
                finally { p.Dispose(); }
            }
            return first ?? Describe(remembered, 0);
        }

        // ---- the newest release ----

        static HttpWebRequest Request(string url, string accept)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var r = (HttpWebRequest)WebRequest.Create(url);
            r.UserAgent = "Vitals/" + BuildInfo.Version;
            r.Accept = accept;
            r.Timeout = 30000;
            return r;
        }

        public static LhmRelease Latest(bool dotNet)
        {
            try
            {
                var req = Request("https://api.github.com/repos/" + Repo + "/releases/latest", "application/vnd.github+json");
                if (!string.IsNullOrEmpty(ApiToken)) req.Headers["Authorization"] = "Bearer " + ApiToken;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var rd = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return FromJson(rd.ReadToEnd(), dotNet);
            }
            catch (WebException ex)
            {
                var hr = ex.Response as HttpWebResponse;
                if (hr != null && hr.StatusCode == HttpStatusCode.Forbidden) throw new Exception("GitHub asked to wait a little (too many checks from this network). Vitals tries again later.");
                throw new Exception("Couldn't reach GitHub to check Libre Hardware Monitor's releases: " + ex.Message);
            }
        }

        /// <summary>Reads a release. Picks the zip that matches the installed build: the .NET Framework one
        /// (LibreHardwareMonitor.zip, or a name with net4…) unless the installed copy is the .NET one.</summary>
        public static LhmRelease FromJson(string json, bool dotNet)
        {
            var o = Json.Parse(json) as Dictionary<string, object>;
            var r = new LhmRelease { Tag = Json.Str(o, "tag_name"), PageUrl = Json.Str(o, "html_url") };
            r.Latest = Updater.ParseTag(r.Tag);
            object a;
            Dictionary<string, object> best = null; int bestScore = -1;
            if (o != null && o.TryGetValue("assets", out a) && a is List<object>)
                foreach (var x in (List<object>)a)
                {
                    var d = x as Dictionary<string, object>;
                    string name = Json.Str(d, "name") ?? "";
                    string n = name.ToLowerInvariant();
                    if (!n.EndsWith(".zip") || !n.StartsWith("librehardwaremonitor")) continue;
                    bool net = n.Contains("net") && !n.Contains("net4") && !n.Contains("framework");
                    int score = net == dotNet ? 2 : 1;
                    if (score > bestScore) { best = d; bestScore = score; }
                }
            if (best != null)
            {
                r.AssetName = Json.Str(best, "name");
                r.AssetUrl = Json.Str(best, "browser_download_url");
                r.Size = (long)Json.Num(best, "size", 0);
                string dg = Json.Str(best, "digest");
                if (dg != null && dg.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) r.Sha256 = dg.Substring(7).Trim().ToLowerInvariant();
            }
            if (string.IsNullOrEmpty(r.PageUrl)) r.PageUrl = LatestUrl;
            return r;
        }

        // ---- the update ----

        public static string Sha256Hex(byte[] data)
        {
            using (var sha = SHA256.Create())
            {
                var h = sha.ComputeHash(data);
                var sb = new StringBuilder(64);
                foreach (byte b in h) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        /// <summary>Downloads the zip and checks it. Returns the zip's bytes; throws with a readable reason.</summary>
        public static byte[] Download(LhmRelease r, Action<string> status)
        {
            if (string.IsNullOrEmpty(r.AssetUrl)) throw new Exception("Libre Hardware Monitor's " + r.Tag + " release has no zip to download.");
            if (!r.AssetUrl.StartsWith("https://github.com/" + Repo + "/releases/download/", StringComparison.OrdinalIgnoreCase))
                throw new Exception("The release's download address isn't on Libre Hardware Monitor's own GitHub page.");
            if (status != null) status("Downloading Libre Hardware Monitor " + r.Tag + "…");
            byte[] data;
            using (var resp = Request(r.AssetUrl, "application/octet-stream").GetResponse())
            using (var ms = new MemoryStream())
            {
                resp.GetResponseStream().CopyTo(ms);
                data = ms.ToArray();
            }
            if (status != null) status("Checking the download…");
            if (r.Sha256 != null)
            {
                if (Sha256Hex(data) != r.Sha256) throw new Exception("The download doesn't match the SHA-256 that GitHub lists for " + r.AssetName + ", so Vitals didn't use it.");
            }
            else if (r.Size > 0 && data.LongLength != r.Size)
                throw new Exception("The download is " + data.LongLength + " bytes, but GitHub lists " + r.Size + " for " + r.AssetName + ", so Vitals didn't use it.");
            Version inside = ExeVersionInZip(data);
            if (inside == null) throw new Exception(r.AssetName + " has no " + ExeName + " inside.");
            if (Three(inside) != Three(r.Latest)) throw new Exception("The " + ExeName + " inside " + r.AssetName + " is " + Short(inside) + ", not " + r.Tag + ", so Vitals didn't use it.");
            return data;
        }

        /// <summary>The zip's entries to write, by path relative to Libre Hardware Monitor's folder (the folder that
        /// holds the exe inside the zip). Rejects names that would land outside the folder.</summary>
        public static List<KeyValuePair<string, ZipArchiveEntry>> Entries(ZipArchive za)
        {
            ZipArchiveEntry exe = null;
            foreach (var e in za.Entries)
            {
                string n = e.FullName.Replace('\\', '/');
                if (n.EndsWith("/" + ExeName, StringComparison.OrdinalIgnoreCase) || n.Equals(ExeName, StringComparison.OrdinalIgnoreCase))
                    if (exe == null || n.Length < exe.FullName.Length) exe = e;
            }
            if (exe == null) throw new Exception("The zip has no " + ExeName + " inside.");
            string ex = exe.FullName.Replace('\\', '/');
            string prefix = ex.Substring(0, ex.Length - ExeName.Length);
            var list = new List<KeyValuePair<string, ZipArchiveEntry>>();
            foreach (var e in za.Entries)
            {
                string n = e.FullName.Replace('\\', '/');
                if (!n.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || n.EndsWith("/")) continue;
                string rel = n.Substring(prefix.Length);
                if (rel.Length == 0 || rel.StartsWith("/") || rel.Contains(":") || Array.IndexOf(rel.Split('/'), "..") >= 0)
                    throw new Exception("The zip has a file name that points outside its folder (" + e.FullName + "), so Vitals didn't use it.");
                list.Add(new KeyValuePair<string, ZipArchiveEntry>(rel.Replace('/', Path.DirectorySeparatorChar), e));
            }
            return list;
        }

        static Version ExeVersionInZip(byte[] data)
        {
            string tmp = Path.Combine(Path.GetTempPath(), "Vitals-lhm-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".exe");
            try
            {
                using (var za = new ZipArchive(new MemoryStream(data), ZipArchiveMode.Read))
                    foreach (var kv in Entries(za))
                        if (kv.Key.Equals(ExeName, StringComparison.OrdinalIgnoreCase)) { kv.Value.ExtractToFile(tmp, true); return FileVersion(tmp); }
                return null;
            }
            finally { try { File.Delete(tmp); } catch { } }
        }

        static bool CanWrite(string dir)
        {
            try
            {
                string f = Path.Combine(dir, ".vitals-write-test-" + Guid.NewGuid().ToString("N").Substring(0, 6));
                File.WriteAllText(f, "");
                File.Delete(f);
                return true;
            }
            catch { return false; }
        }

        /// <summary>The whole update. Needs Windows' permission (asked once) when Libre Hardware Monitor runs as
        /// administrator or its folder needs it. Throws with a readable reason; nothing is left half done.</summary>
        public static void Install(LhmInstall inst, LhmRelease r, Action<string> status, bool forceHelper)
        {
            byte[] zip = Download(r, status);
            string sha = Sha256Hex(zip);
            bool admin = SelfElevated;
            bool needHelper = forceHelper || (!admin && ((inst.Pid != 0 && inst.Elevated) || !CanWrite(inst.Dir)));
            if (!needHelper)
            {
                Swap(zip, inst.Dir, inst.Pid, inst.Pid != 0, status);
                return;
            }

            // the elevated part: Vitals.exe --lhm-swap <zip> <sha256> <folder> <pid> <restart> <result file>
            string work = Path.Combine(Config.Dir, "Vitals-lhm-update-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(work);
            try
            {
                string zipPath = Path.Combine(work, r.AssetName ?? "LibreHardwareMonitor.zip");
                string result = Path.Combine(work, "result.txt");
                File.WriteAllBytes(zipPath, zip);
                if (status != null) status("Waiting for Windows' permission…");
                string exe = HelperExe ?? Assembly.GetEntryAssembly().Location;
                var psi = new ProcessStartInfo(exe, Quote("--lhm-swap") + " " + Quote(zipPath) + " " + sha + " " + Quote(inst.Dir) + " " + inst.Pid + " " + (inst.Pid != 0 ? "1" : "0") + " " + Quote(result))
                { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe), WindowStyle = ProcessWindowStyle.Hidden };
                if (!admin) psi.Verb = "runas";
                Process p;
                try { p = Process.Start(psi); }
                catch (Win32Exception ex)
                {
                    if (ex.NativeErrorCode == 1223) throw new Exception("Windows didn't get permission (the question was answered No), so Libre Hardware Monitor wasn't changed.");
                    throw;
                }
                if (status != null) status("Updating Libre Hardware Monitor…");
                using (p)
                {
                    if (!p.WaitForExit(180000)) throw new Exception("The update took too long and was stopped.");
                    string msg = File.Exists(result) ? File.ReadAllText(result).Trim() : "";
                    if (p.ExitCode != 0 || msg != "ok") throw new Exception(msg.Length > 0 && msg != "ok" ? msg : "The update stopped with code " + p.ExitCode + ".");
                }
            }
            finally { try { Directory.Delete(work, true); } catch { } }
        }

        static string Quote(string s) { return "\"" + s.Replace("\"", "") + "\""; }

        /// <summary>Vitals.exe --lhm-swap … (run by Install, elevated when needed). Writes "ok" or the reason to the result file.</summary>
        public static int SwapMain(string[] args)
        {
            string result = args.Length > 6 ? args[6] : null;
            string msg = "ok";
            try
            {
                if (args.Length < 7) throw new Exception("Missing arguments.");
                byte[] zip = File.ReadAllBytes(args[1]);
                if (Sha256Hex(zip) != args[2].ToLowerInvariant()) throw new Exception("The downloaded zip changed after it was checked, so Vitals didn't use it.");
                int pid; int.TryParse(args[4], out pid);
                Swap(zip, args[3], pid, args[5] == "1", null);
            }
            catch (Exception ex) { msg = ex.Message; }
            try { if (result != null) File.WriteAllText(result, msg); } catch { }
            return msg == "ok" ? 0 : 1;
        }

        // closing Libre Hardware Monitor: ask its windows first (so it saves its settings), end it if it doesn't
        delegate bool EnumWindowsProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, int msg, IntPtr w, IntPtr l, int flags, int timeout, out IntPtr result);
        const int WM_CLOSE = 0x0010, WM_QUERYENDSESSION = 0x0011, WM_ENDSESSION = 0x0016, SMTO_ABORTIFHUNG = 0x0002;

        static List<IntPtr> WindowsOf(int pid)
        {
            var list = new List<IntPtr>();
            EnumWindows((h, l) => { int p; GetWindowThreadProcessId(h, out p); if (p == pid) list.Add(h); return true; }, IntPtr.Zero);
            return list;
        }

        static void Close(int pid, string dir)
        {
            Process p;
            try { p = Process.GetProcessById(pid); } catch (ArgumentException) { return; }   // already gone
            using (p)
            {
                string path = PathOf(pid);
                if (path == null || !string.Equals(Path.GetDirectoryName(path), dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    throw new Exception("The running Libre Hardware Monitor isn't the one in " + dir + " any more.");
                foreach (var h in WindowsOf(pid)) PostMessage(h, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                if (p.WaitForExit(4000)) return;
                // "Minimize on close" hides it instead: tell it Windows is shutting down, which closes it for real
                IntPtr res;
                foreach (var h in WindowsOf(pid)) SendMessageTimeout(h, WM_QUERYENDSESSION, IntPtr.Zero, IntPtr.Zero, SMTO_ABORTIFHUNG, 2000, out res);
                foreach (var h in WindowsOf(pid)) SendMessageTimeout(h, WM_ENDSESSION, (IntPtr)1, IntPtr.Zero, SMTO_ABORTIFHUNG, 2000, out res);
                if (p.WaitForExit(4000)) return;
                try { p.Kill(); } catch (Exception ex) { throw new Exception("Couldn't close Libre Hardware Monitor: " + ex.Message); }
                if (!p.WaitForExit(10000)) throw new Exception("Libre Hardware Monitor didn't close.");
            }
        }

        static void Retry(Action a)
        {
            for (int i = 0; ; i++)
            {
                try { a(); return; }
                catch (IOException) { if (i >= 20) throw; Thread.Sleep(250); }        // a file still held for a moment after it closed
                catch (UnauthorizedAccessException) { if (i >= 20) throw; Thread.Sleep(250); }
            }
        }

        /// <summary>Closes Libre Hardware Monitor, writes the zip's files into its folder (keeping its settings file),
        /// and starts it again. If any file can't be written, the old files are put back and it starts as it was.</summary>
        public static void Swap(byte[] zip, string dir, int pid, bool restart, Action<string> status)
        {
            dir = Path.GetFullPath(dir).TrimEnd('\\');
            if (!File.Exists(Path.Combine(dir, ExeName))) throw new Exception("There's no " + ExeName + " in " + dir + ".");
            using (var za = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read))
            {
                var entries = Entries(za);
                if (status != null) status("Closing Libre Hardware Monitor…");
                if (pid != 0) Close(pid, dir);

                string backup = Path.Combine(dir, ".vitals-backup-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                var moved = new List<string>();     // relative paths moved to the backup
                var added = new List<string>();     // files that didn't exist before
                try
                {
                    if (status != null) status("Replacing its files…");
                    foreach (var kv in entries)
                    {
                        string rel = kv.Key;
                        string target = Path.Combine(dir, rel);
                        if (rel.Equals(SettingsName, StringComparison.OrdinalIgnoreCase) && File.Exists(target)) continue;   // keep its settings
                        Directory.CreateDirectory(Path.GetDirectoryName(target));
                        if (File.Exists(target))
                        {
                            string b = Path.Combine(backup, rel);
                            Directory.CreateDirectory(Path.GetDirectoryName(b));
                            Retry(() => File.Move(target, b));
                            moved.Add(rel);
                        }
                        else added.Add(rel);
                        var entry = kv.Value;
                        Retry(() => entry.ExtractToFile(target, true));
                    }
                }
                catch (Exception ex)
                {
                    // put everything back as it was
                    foreach (var rel in added) { try { File.Delete(Path.Combine(dir, rel)); } catch { } }
                    foreach (var rel in moved)
                    {
                        try { string t = Path.Combine(dir, rel); if (File.Exists(t)) File.Delete(t); File.Move(Path.Combine(backup, rel), t); } catch { }
                    }
                    try { Directory.Delete(backup, true); } catch { }
                    if (restart) Start(dir);
                    throw new Exception("Couldn't replace Libre Hardware Monitor's files (" + ex.Message + "). The old version was put back.");
                }
                try { Directory.Delete(backup, true); } catch { }
            }
            if (restart)
            {
                if (status != null) status("Starting Libre Hardware Monitor…");
                Start(dir);
            }
        }

        /// <summary>Starts Libre Hardware Monitor from where it was seen. False when Windows' permission prompt was cancelled or it failed.</summary>
        public static bool Open(string exe)
        {
            try
            {
                if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) return false;
                var p = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) });
                if (p != null) p.Dispose();
                return true;
            }
            catch { return false; }     // the prompt was cancelled: nothing to say
        }

        static void Start(string dir)
        {
            Process.Start(new ProcessStartInfo(Path.Combine(dir, ExeName)) { UseShellExecute = true, WorkingDirectory = dir }).Dispose();
        }

        public static void OpenReleasePage(LhmRelease r) { Updater.OpenInBrowser(r != null && !string.IsNullOrEmpty(r.PageUrl) ? r.PageUrl : LatestUrl); }
    }
}
