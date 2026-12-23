// Vitals - update check and self-update from the GitHub releases of the private repository (needs a read-only token).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Text;

namespace Vitals
{
    sealed class UpdateInfo
    {
        public Version Latest;
        public string Tag, PageUrl, AssetUrl;
        public bool IsNewer;
    }

    static class Updater
    {
        public static string RepoUrl { get { return "https://github.com/" + BuildInfo.Repo; } }
        public static string ReleasesUrl { get { return RepoUrl + "/releases"; } }

        public static Version Current
        {
            get { Version v; return Version.TryParse(BuildInfo.Version, out v) ? v : new Version(0, 0, 0); }
        }

        public static string CurrentText { get { return BuildInfo.Version == "0.0.0" ? "development build" : "v" + BuildInfo.Version; } }

        /// <summary>"v1.0.12" -> 1.0.12; anything else counts as 0.0.0.</summary>
        public static Version ParseTag(string tag)
        {
            Version v;
            string t = (tag ?? "").Trim().TrimStart('v', 'V');
            if (t.Split('.').Length == 2) t += ".0";
            return Version.TryParse(t, out v) ? v : new Version(0, 0, 0);
        }

        static HttpWebRequest Request(string url, string token, string accept)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var r = (HttpWebRequest)WebRequest.Create(url);
            r.UserAgent = "Vitals/" + BuildInfo.Version;
            r.Accept = accept;
            r.Timeout = 20000;
            if (!string.IsNullOrEmpty(token)) r.Headers["Authorization"] = "Bearer " + token;
            return r;
        }

        /// <summary>The newest release. Throws with a readable message.</summary>
        public static UpdateInfo Check(string token)
        {
            if (string.IsNullOrEmpty(token)) throw new Exception("No GitHub token yet. The repository is private, so checking needs one (see the steps below).");
            string json;
            try
            {
                using (var resp = (HttpWebResponse)Request("https://api.github.com/repos/" + BuildInfo.Repo + "/releases/latest", token, "application/vnd.github+json").GetResponse())
                using (var rd = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    json = rd.ReadToEnd();
            }
            catch (WebException ex)
            {
                var hr = ex.Response as HttpWebResponse;
                if (hr != null && (hr.StatusCode == HttpStatusCode.Unauthorized || hr.StatusCode == HttpStatusCode.NotFound || hr.StatusCode == HttpStatusCode.Forbidden))
                    throw new Exception("GitHub refused the token (" + (int)hr.StatusCode + "). It needs read access to the contents of " + BuildInfo.Repo + ".");
                throw new Exception("Couldn't reach GitHub: " + ex.Message);
            }
            return FromJson(json);
        }

        public static UpdateInfo FromJson(string json)
        {
            var o = Json.Parse(json) as Dictionary<string, object>;
            var info = new UpdateInfo { Tag = Json.Str(o, "tag_name"), PageUrl = Json.Str(o, "html_url") };
            info.Latest = ParseTag(info.Tag);
            object a;
            if (o != null && o.TryGetValue("assets", out a) && a is List<object>)
                foreach (var x in (List<object>)a)
                {
                    var d = x as Dictionary<string, object>;
                    string name = Json.Str(d, "name") ?? "";
                    if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) { info.AssetUrl = Json.Str(d, "url"); break; }
                }
            info.IsNewer = info.Latest > Current;
            return info;
        }

        /// <summary>Downloads the release zip, swaps Vitals.exe (a running exe can be renamed, not overwritten)
        /// and starts the new version. The caller then closes this one.</summary>
        public static void Install(UpdateInfo u, string token, Action<string> status)
        {
            if (string.IsNullOrEmpty(u.AssetUrl)) throw new Exception("The release has no zip.");
            string dir = Path.Combine(Config.Dir, "Vitals-update-" + Guid.NewGuid().ToString("N").Substring(0, 8));   // portable: nothing outside the app's folder
            Directory.CreateDirectory(dir);
            try
            {
                string zip = Path.Combine(dir, "Vitals.zip");
                status("Downloading " + u.Tag + "…");
                // GitHub answers with a redirect to storage that must NOT get the token, so follow it by hand
                var r = Request(u.AssetUrl, token, "application/octet-stream");
                r.AllowAutoRedirect = false;
                string location = null;
                using (var resp = (HttpWebResponse)r.GetResponse())
                {
                    if ((int)resp.StatusCode >= 300 && (int)resp.StatusCode < 400) location = resp.Headers["Location"];
                    else using (var f = File.Create(zip)) resp.GetResponseStream().CopyTo(f);
                }
                if (location != null)
                    using (var resp = Request(location, null, "application/octet-stream").GetResponse())
                    using (var f = File.Create(zip)) resp.GetResponseStream().CopyTo(f);

                status("Installing…");
                string newExe = Path.Combine(dir, "Vitals.exe");
                using (var za = ZipFile.OpenRead(zip))
                {
                    var e = za.GetEntry("Vitals.exe");
                    if (e == null) throw new Exception("Vitals.exe isn't in the release zip.");
                    e.ExtractToFile(newExe);
                }

                string exe = Assembly.GetEntryAssembly().Location;
                string old = exe + ".old";
                if (File.Exists(old)) File.Delete(old);
                File.Move(exe, old);
                try { File.Copy(newExe, exe); }
                catch { File.Move(old, exe); throw; }   // put the old one back

                status("Starting " + u.Tag + "…");
                Process.Start(new ProcessStartInfo(exe, "--after-update") { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) });
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        /// <summary>Removes the previous exe left behind by an update.</summary>
        public static void CleanUp()
        {
            try
            {
                string old = Assembly.GetEntryAssembly().Location + ".old";
                if (File.Exists(old)) File.Delete(old);
            }
            catch { }
        }

        public static void OpenInBrowser(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }
    }
}
