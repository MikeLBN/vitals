// Vitals - command-line options, for shortcuts that watch another PC.
using System;

namespace Vitals
{
    sealed class CommandLine
    {
        public string Host, User, Password, Name, Error;
        public bool Help;

        public const string HelpText =
            "Vitals.exe [options]\r\n\r\n" +
            "With no options Vitals watches this PC.\r\n\r\n" +
            "--host ADDRESS       Watch another PC instead. ADDRESS is its name or IP,\r\n" +
            "                     optionally with a port: pc, 192.168.1.20, pc:8086.\r\n" +
            "                     Vitals reads that PC's Vitals sharing (port 8086) or,\r\n" +
            "                     if it has no Vitals, its Libre Hardware Monitor\r\n" +
            "                     Remote Web Server (port 8085).\r\n" +
            "--user NAME          User name, if that Libre Hardware Monitor asks for one.\r\n" +
            "--password TEXT      Password for it.\r\n" +
            "--name TEXT          Name in the window title (default: the PC's own name).\r\n" +
            "--help               This list.\r\n\r\n" +
            "Each watched PC gets its own window and its own settings file\r\n" +
            "(Vitals.<address>.settings.json next to Vitals.exe).\r\n\r\n" +
            "Example shortcut target:\r\n" +
            "\"C:\\Tools\\Vitals\\Vitals.exe\" --host 192.168.1.20";

        public static CommandLine Parse(string[] args)
        {
            var c = new CommandLine();
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i], val = null;
                int eq = a.IndexOf('=');
                if (a.StartsWith("--") && eq > 2) { val = a.Substring(eq + 1); a = a.Substring(0, eq); }
                a = a.ToLowerInvariant();
                if (a.StartsWith("/") || (a.StartsWith("-") && !a.StartsWith("--"))) a = "--" + a.TrimStart('/', '-');
                switch (a)
                {
                    case "--help": case "--?": case "--h": c.Help = true; break;
                    case "--after-update": break;
                    case "--host": case "--user": case "--password": case "--name":
                        if (val == null)
                        {
                            if (i + 1 >= args.Length) { c.Error = a + " needs a value after it."; return c; }
                            val = args[++i];
                        }
                        if (a == "--host") c.Host = val.Trim().Length == 0 ? null : val.Trim();
                        else if (a == "--user") c.User = val;
                        else if (a == "--password") c.Password = val;
                        else c.Name = val.Trim().Length == 0 ? null : val.Trim();
                        break;
                    default:
                        c.Error = "Vitals doesn't know the option \"" + args[i] + "\".";
                        return c;
                }
            }
            return c;
        }
    }
}
