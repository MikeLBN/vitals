// Vitals tests: the Fluent UI System Icons parse and fill their 20 by 20 box.
using System;
using System.Drawing;

namespace Vitals
{
    static partial class TestMain
    {
        static void UserTests()
        {
            var a = new System.Collections.Generic.List<UserSession> {
                new UserSession { Id = 1, User = "alex", State = "active", Idle = 3 },
                new UserSession { Id = 2, User = "OFFICE\\anna", Remote = true, Client = "LAPTOP-TEST", State = "idle", Idle = 720 } };
            var procs = new System.Collections.Generic.List<Proc> { new Proc { Session = 1, Cpu = 4.5f, PrivateWs = 100L << 20 }, new Proc { Session = 2, Cpu = 1.5f, PrivateWs = 50L << 20 }, new Proc { Session = 2, Cpu = 2f, PrivateWs = 10L << 20 } };
            Sessions.Totals(a, procs);
            Check(Math.Abs(a[1].Cpu - 3.5f) < 0.01f && a[1].Mem == 60 << 20, "each user's processes are added up: " + a[1].Cpu + " % " + a[1].Mem);
            var c = Controls.Parse("{\"actions\":false,\"sessions\":" + Sessions.Json(a) + "}");
            Check(c.Sessions.Count == 2 && c.Sessions[1].Remote && c.Sessions[1].Client == "LAPTOP-TEST" && c.Sessions[1].User == "OFFICE\\anna" && c.Sessions[1].State == "idle" && c.Sessions[1].Idle == 720,
                "sessions go through the shared data unchanged");
            Check(Math.Abs(c.Sessions[0].Cpu - 4.5f) < 0.01f && c.Sessions[0].Mem == 100 << 20, "with their CPU and memory");
        }

        static void IconTests()
        {
            string[] names = { "pin", "pinned", "close", "chevron", "chevronup", "chevronright", "search", "cog", "tiles", "speaker", "muted", "prev", "play", "pause", "playpause", "next", "lock", "sleep", "restart", "power", "check" };
            foreach (var n in names)
            {
                Check(Icons.Has(n), n + " is there");
                using (var b = new Bitmap(40, 40))
                using (var g = Graphics.FromImage(b))
                {
                    g.Clear(Color.Black);
                    Icons.Draw(g, n, new RectangleF(0, 0, 40, 40), Color.White);
                    int lit = 0, minX = 40, maxX = -1, minY = 40, maxY = -1;
                    for (int y = 0; y < 40; y++) for (int x = 0; x < 40; x++)
                            if (b.GetPixel(x, y).R > 128) { lit++; minX = Math.Min(minX, x); maxX = Math.Max(maxX, x); minY = Math.Min(minY, y); maxY = Math.Max(maxY, y); }
                    Check(lit > 30 && maxX - minX >= 10 && maxY - minY >= 6, n + " draws a shape (" + lit + " pixels, " + (maxX - minX + 1) + "x" + (maxY - minY + 1) + ")");
                }
            }
        }
    }
}
