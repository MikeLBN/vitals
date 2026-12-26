// Vitals tests: the Fluent UI System Icons parse and fill their 20 by 20 box.
using System;
using System.Drawing;

namespace Vitals
{
    static partial class TestMain
    {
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
