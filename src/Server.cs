// Vitals - optional sharing: a small read-only web server (off by default). Another Vitals started with
// "--host this-pc" reads /vitals.json; a browser gets a live web dashboard at /. It never changes anything on this PC.
// Plain TCP, so it needs no administrator rights; Windows Firewall asks once whether to allow it.
using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;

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
        static string page;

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
                    int q = path.IndexOf('?'); if (q >= 0) path = path.Substring(0, q);
                    if (method != "GET" && method != "HEAD") { Send(s, 405, "text/plain", "Vitals only shares data: nothing can be changed from here.", method == "HEAD"); return; }
                    if (path == "/vitals.json")
                    {
                        LastRequest = DateTime.UtcNow;
                        Send(s, 200, "application/json; charset=utf-8", Json, method == "HEAD");
                    }
                    else if (path == "/" || path == "/index.html") { LastRequest = DateTime.UtcNow; Send(s, 200, "text/html; charset=utf-8", Page(), method == "HEAD"); }
                    else Send(s, 404, "text/plain", "Not found", method == "HEAD");
                }
            }
            catch { }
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
