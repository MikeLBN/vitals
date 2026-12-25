// Vitals - optional sharing: a small web server (off by default). Another Vitals started with "--host this-pc" reads
// /vitals.json; a browser gets a live web dashboard at /. View only, unless "Allow actions" is on: then POST /action
// runs a control (volume, media, power plan, power, end task), with the password when one is set. Requests that a page
// of another website makes in a browser on the network are refused (Origin, Host and a header that page can't send).
// Plain TCP, so it needs no administrator rights; Windows Firewall asks once whether to allow it.
using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Collections.Generic;

namespace Vitals
{
    sealed class Server : IDisposable
    {
        public const int DefaultPort = 8086;
        TcpListener listener;
        Thread thread;
        volatile bool stopping;
        public int Port { get; private set; }
        public bool Running { get { return listener != null; } }
        public string Error { get; private set; }
        public DateTime LastRequest = DateTime.MinValue;    // UTC; the hub builds the data only while someone is reading
        public volatile string Json = "{\"app\":\"Vitals\",\"sensors\":[]}";
        /// <summary>Draws the dashboard as a window of (width, height) would show it, at dpr device pixels per pixel; PNG bytes or null.</summary>
        public Func<int, int, float, byte[]> Picture;
        readonly object picLock = new object();
        byte[] picBytes; string picKey; DateTime picAt;
        static string page;
        // actions from other devices
        public volatile bool ActionsOn;                 // "Allow actions" is on
        public volatile string KeyHash = "";
        /// <summary>Runs a control (act, arg): null, or why it failed.</summary>
        public Func<string, string, string> Act;
        readonly object keyLock = new object();
        string goodFor; byte[] goodDigest;              // the last password that matched (as a digest), so it isn't hashed slowly every time
        readonly System.Collections.Generic.Dictionary<string, KeyValuePair<int, DateTime>> fails = new System.Collections.Generic.Dictionary<string, KeyValuePair<int, DateTime>>();

        public bool Wanted { get { return Running && (DateTime.UtcNow - LastRequest).TotalSeconds < 15; } }

        public void Start(int port)
        {
            Stop();
            Port = port;
            try
            {
                listener = new TcpListener(IPAddress.Any, port);
                listener.Start(16);
                Error = null;
                stopping = false;
                thread = new Thread(Loop) { IsBackground = true, Name = "Vitals sharing" };
                thread.Start();
            }
            catch (Exception ex)
            {
                listener = null;
                var se = ex as SocketException;
                Error = se != null && se.SocketErrorCode == SocketError.AddressAlreadyInUse ? "Port " + port + " is already used by another program. Pick another port." : ex.Message;
            }
        }

        public void Stop()
        {
            stopping = true;
            var l = listener; listener = null;
            if (l != null) try { l.Stop(); } catch { }
        }

        void Loop()
        {
            var l = listener;
            while (!stopping && l != null)
            {
                TcpClient c;
                try { c = l.AcceptTcpClient(); } catch { break; }
                ThreadPool.QueueUserWorkItem(_ => Handle(c));
            }
        }

        void Handle(TcpClient c)
        {
            try
            {
                using (c)
                {
                    c.ReceiveTimeout = 3000; c.SendTimeout = 5000;
                    var s = c.GetStream();
                    var buf = new byte[8192]; int n = 0;
                    while (n < buf.Length)
                    {
                        int r = s.Read(buf, n, buf.Length - n);
                        if (r <= 0) break;
                        n += r;
                        if (Encoding.ASCII.GetString(buf, 0, n).Contains("\r\n\r\n")) break;
                    }
                    string req = Encoding.ASCII.GetString(buf, 0, n);
                    string line = req.Split('\n')[0].Trim();
                    var parts = line.Split(' ');
                    string method = parts.Length > 0 ? parts[0] : "", path = parts.Length > 1 ? parts[1] : "/";
                    string query = ""; int q = path.IndexOf('?'); if (q >= 0) { query = path.Substring(q + 1); path = path.Substring(0, q); }
                    if (method == "POST" && path == "/action")
                    {
                        int he = req.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                        int len = 0; int.TryParse(Header(req, "Content-Length"), out len);
                        if (he < 0 || len < 0 || len > 4096) { SendJson(s, 400, false, "Bad request."); return; }
                        var body = new byte[len];
                        int have = Math.Min(len, n - (he + 4));
                        Array.Copy(buf, he + 4, body, 0, have);
                        while (have < len) { int r = s.Read(body, have, len - have); if (r <= 0) break; have += r; }
                        string ip = ((IPEndPoint)c.Client.RemoteEndPoint).Address.ToString();
                        if (!SameSite(req)) { SendJson(s, 403, false, "Not allowed from another website."); return; }
                        Action(s, ip, Header(req, "X-Vitals-Password"), Encoding.UTF8.GetString(body, 0, have));
                        return;
                    }
                    if (method != "GET" && method != "HEAD") { Send(s, 405, "text/plain", "Not allowed.", method == "HEAD"); return; }
                    if (path == "/vitals.json")
                    {
                        LastRequest = DateTime.UtcNow;
                        Send(s, 200, "application/json; charset=utf-8", Json, method == "HEAD");
                    }
                    else if (path == "/dashboard.png")
                    {
                        LastRequest = DateTime.UtcNow;
                        byte[] png = DashboardPng(query);
                        if (png == null) Send(s, 404, "text/plain", "Not available", method == "HEAD");
                        else SendBytes(s, "image/png", png, method == "HEAD");
                    }
                    else if (path == "/" || path == "/index.html") { LastRequest = DateTime.UtcNow; Send(s, 200, "text/html; charset=utf-8", Page(), method == "HEAD"); }
                    else Send(s, 404, "text/plain", "Not found", method == "HEAD");
                }
            }
            catch { }
        }

        static string Header(string req, string name)
        {
            foreach (var l in req.Split('\n'))
            {
                int c = l.IndexOf(':');
                if (c > 0 && string.Equals(l.Substring(0, c).Trim(), name, StringComparison.OrdinalIgnoreCase)) return Uri.UnescapeDataString(l.Substring(c + 1).Trim());
            }
            return null;
        }

        static string FormValue(string form, string key)
        {
            foreach (var kv in form.Split('&'))
            {
                int e = kv.IndexOf('=');
                if (e > 0 && kv.Substring(0, e) == key) return Uri.UnescapeDataString(kv.Substring(e + 1).Replace('+', ' '));
            }
            return null;
        }

        /// <summary>The request comes from Vitals' own page or another Vitals window, not from a page of another website:
        /// the X-Vitals header (which a page can't send to another site without asking first), an Origin, if any, that is
        /// this server, and a Host that is an address or a network name (not a website's name pointed at this PC).</summary>
        static bool SameSite(string req)
        {
            if (Header(req, "X-Vitals") != "1") return false;
            string host = (Header(req, "Host") ?? "").Trim().ToLowerInvariant();
            if (host.Length == 0) return false;
            string origin = Header(req, "Origin");
            if (!string.IsNullOrEmpty(origin))
            {
                Uri o;
                if (!Uri.TryCreate(origin, UriKind.Absolute, out o)) return false;
                if (!string.Equals(o.Authority, host, StringComparison.OrdinalIgnoreCase)) return false;
            }
            string site = Header(req, "Sec-Fetch-Site");
            if (site != null && site != "same-origin" && site != "none") return false;
            string name = host;
            if (name.StartsWith("[")) return true;                                  // IPv6 address
            int colon = name.LastIndexOf(':'); if (colon > 0) name = name.Substring(0, colon);
            IPAddress ipa;
            if (IPAddress.TryParse(name, out ipa)) return true;
            if (name.IndexOf('.') < 0) return true;                                 // localhost, a PC's name
            foreach (var end in new[] { ".local", ".lan", ".home", ".internal", ".localdomain", ".home.arpa" }) if (name.EndsWith(end)) return true;
            return false;
        }

        /// <summary>Whether this is the sharing password. Five wrong ones from an address make it wait half a minute.</summary>
        bool PasswordOk(string ip, string password, out string why)
        {
            why = null;
            lock (keyLock)
            {
                KeyValuePair<int, DateTime> f;
                if (fails.TryGetValue(ip, out f) && f.Key >= 5 && DateTime.UtcNow < f.Value) { why = "Too many wrong passwords. Try again in a minute."; return false; }
                string hash = KeyHash;
                byte[] digest = password == null ? null : System.Security.Cryptography.SHA256.Create().ComputeHash(Encoding.UTF8.GetBytes(password + "\n" + hash));
                bool ok = digest != null && goodFor == hash && goodDigest != null && Same(digest, goodDigest);
                if (!ok && password != null && Config.CheckKey(hash, password)) { ok = true; goodFor = hash; goodDigest = digest; }
                if (ok) { fails.Remove(ip); return true; }
                int count = (fails.TryGetValue(ip, out f) && DateTime.UtcNow < f.Value.AddMinutes(10) ? f.Key : 0) + 1;
                fails[ip] = new KeyValuePair<int, DateTime>(count, DateTime.UtcNow.AddSeconds(count >= 5 ? 30 : 0));
                why = password == null ? "Password needed." : "Wrong password.";
                return false;
            }
        }

        static bool Same(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            int d = 0;
            for (int i = 0; i < a.Length; i++) d |= a[i] ^ b[i];
            return d == 0;
        }

        void Action(Stream s, string ip, string password, string form)
        {
            LastRequest = DateTime.UtcNow;
            if (!ActionsOn) { SendJson(s, 403, false, "Actions are off on this PC."); return; }
            string why;
            if (!string.IsNullOrEmpty(KeyHash) && !PasswordOk(ip, password, out why)) { SendJson(s, why.StartsWith("Too") ? 429 : 403, false, why); return; }
            string act = FormValue(form, "act") ?? "", arg = FormValue(form, "arg");
            if (act == "check") { SendJson(s, 200, true, null); return; }
            var f = Act;
            string err;
            try { err = f == null ? "Not available." : f(act, arg); } catch (Exception ex) { err = ex.Message; }
            SendJson(s, 200, err == null, err);
        }

        static void SendJson(Stream s, int code, bool ok, string error)
        {
            string body = "{\"ok\":" + (ok ? "true" : "false") + (error != null ? ",\"error\":" + Vitals.Json.Write(error) : "") + "}";
            byte[] b = Encoding.UTF8.GetBytes(body);
            string status = code == 200 ? "OK" : code == 400 ? "Bad Request" : code == 429 ? "Too Many Requests" : "Forbidden";
            string h = "HTTP/1.1 " + code + " " + status + "\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: " + b.Length +
                       "\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n";
            byte[] hb = Encoding.ASCII.GetBytes(h);
            s.Write(hb, 0, hb.Length);
            s.Write(b, 0, b.Length);
        }

        static int Arg(string query, string key, int dflt, int lo, int hi)
        {
            foreach (var kv in query.Split('&'))
            {
                int e = kv.IndexOf('=');
                if (e > 0 && kv.Substring(0, e) == key)
                {
                    double v;
                    if (double.TryParse(kv.Substring(e + 1), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v))
                        return Math.Max(lo, Math.Min(hi, (int)Math.Round(v)));
                }
            }
            return dflt;
        }

        /// <summary>The dashboard picture for the web page: drawn at most about once a second for the same size.</summary>
        byte[] DashboardPng(string query)
        {
            var f = Picture;
            if (f == null) return null;
            int w = Arg(query, "w", 1280, 240, 3840), h = Arg(query, "h", 800, 200, 2400);
            float dpr = Arg(query, "dpr100", 100, 100, 300) / 100f;
            string key = w + "x" + h + "@" + dpr;
            lock (picLock)
            {
                if (picBytes != null && picKey == key && DateTime.UtcNow < picAt.AddMilliseconds(900)) return picBytes;
                var b = f(w, h, dpr);
                if (b != null) { picBytes = b; picKey = key; picAt = DateTime.UtcNow; }
                return b;
            }
        }

        static void SendBytes(Stream s, string type, byte[] b, bool headOnly)
        {
            string h = "HTTP/1.1 200 OK\r\nContent-Type: " + type + "\r\nContent-Length: " + b.Length +
                       "\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n";
            byte[] hb = Encoding.ASCII.GetBytes(h);
            s.Write(hb, 0, hb.Length);
            if (!headOnly) s.Write(b, 0, b.Length);
        }

        static void Send(Stream s, int code, string type, string body, bool headOnly)
        {
            byte[] b = Encoding.UTF8.GetBytes(body);
            string status = code == 200 ? "OK" : code == 404 ? "Not Found" : "Method Not Allowed";
            string h = "HTTP/1.1 " + code + " " + status + "\r\nContent-Type: " + type + "\r\nContent-Length: " + b.Length +
                       "\r\nCache-Control: no-store\r\nAccess-Control-Allow-Origin: *\r\nConnection: close\r\n\r\n";
            byte[] hb = Encoding.ASCII.GetBytes(h);
            s.Write(hb, 0, hb.Length);
            if (!headOnly) s.Write(b, 0, b.Length);
        }

        static string Page()
        {
            if (page == null)
            {
                try
                {
                    using (var st = Assembly.GetExecutingAssembly().GetManifestResourceStream("web.html"))
                    using (var rd = new StreamReader(st, Encoding.UTF8)) page = rd.ReadToEnd();
                }
                catch { page = "<!doctype html><title>Vitals</title><p>Vitals is sharing <a href=\"/vitals.json\">vitals.json</a>."; }
            }
            return page;
        }

        public void Dispose() { Stop(); }
    }
}
