// Vitals - what Windows itself provides: performance counters (CPU, disks, network, GPU engines, thermal zones),
// memory, drives, uptime and battery. Works without Libre Hardware Monitor and without administrator rights.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Microsoft.Win32;

namespace Vitals
{
    sealed class WinCollector : IDisposable
    {
        Native.PdhQuery pdh;
        IntPtr cpuTotal, cpuCores, cpuPerf, diskRead, diskWrite, diskIdle, netRecv, netSent, gpuEngine, gpuMem, procs, threads, thermal, diskReadEach, diskWriteEach;
        bool primed;
        float baseMhz;
        public string CpuName = "Processor";
        readonly List<KeyValuePair<string, double>> arr = new List<KeyValuePair<string, double>>();
        DateTime nextDrives = DateTime.MinValue, nextPlan = DateTime.MinValue;
        string plan;
        readonly List<Reading> drives = new List<Reading>();

        const string Group = "Windows";

        public WinCollector()
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                {
                    if (k != null)
                    {
                        object mhz = k.GetValue("~MHz");
                        if (mhz is int) baseMhz = (int)mhz;
                        string n = k.GetValue("ProcessorNameString") as string;
                        if (!string.IsNullOrEmpty(n)) CpuName = n.Trim();
                    }
                }
            }
            catch { }

            pdh = new Native.PdhQuery();
            if (!pdh.Ok) return;
            cpuTotal = pdh.Add(@"\Processor Information(_Total)\% Processor Utility");
            if (cpuTotal == IntPtr.Zero) cpuTotal = pdh.Add(@"\Processor(_Total)\% Processor Time");
            cpuCores = pdh.Add(@"\Processor Information(*)\% Processor Utility");
            if (cpuCores == IntPtr.Zero) cpuCores = pdh.Add(@"\Processor(*)\% Processor Time");
            cpuPerf = pdh.Add(@"\Processor Information(_Total)\% Processor Performance");
            diskRead = pdh.Add(@"\PhysicalDisk(_Total)\Disk Read Bytes/sec");
            diskWrite = pdh.Add(@"\PhysicalDisk(_Total)\Disk Write Bytes/sec");
            diskIdle = pdh.Add(@"\PhysicalDisk(_Total)\% Idle Time");
            diskReadEach = pdh.Add(@"\PhysicalDisk(*)\Disk Read Bytes/sec");
            diskWriteEach = pdh.Add(@"\PhysicalDisk(*)\Disk Write Bytes/sec");
            netRecv = pdh.Add(@"\Network Interface(*)\Bytes Received/sec");
            netSent = pdh.Add(@"\Network Interface(*)\Bytes Sent/sec");
            gpuEngine = pdh.Add(@"\GPU Engine(*)\Utilization Percentage");
            gpuMem = pdh.Add(@"\GPU Adapter Memory(*)\Dedicated Usage");
            procs = pdh.Add(@"\System\Processes");
            threads = pdh.Add(@"\System\Threads");
            thermal = pdh.Add(@"\Thermal Zone Information(*)\Temperature");
            pdh.Collect();    // rates need two samples; the first real values come with the next round
        }

        static Reading R(string id, string name, string hwId, string hwName, HardwareKind kind, SensorType t, double v)
        {
            var r = new Reading();
            r.Source = "win"; r.Id = "win:" + id; r.Name = name; r.HardwareId = hwId; r.HardwareName = hwName; r.Group = Group;
            r.Kind = kind; r.Type = t; r.Value = (float)v;
            return r;
        }

        public void Collect(List<Reading> into)
        {
            const string CPU = "win/cpu", MEM = "win/memory", DISK = "win/disk", NET = "win/network", GPU = "win/gpu", SYS = "win/system";
            string cpuHw = "Windows · " + CpuName, memHw = "Windows · Memory", diskHw = "Windows · Disks", netHw = "Windows · Network", gpuHw = "Windows · Graphics", sysHw = "Windows · System";

            if (pdh != null && pdh.Ok && pdh.Collect() && primed)
            {
                double total = pdh.Value(cpuTotal);
                if (!double.IsNaN(total)) into.Add(R("cpu/load", "CPU Total", CPU, cpuHw, HardwareKind.Cpu, SensorType.Load, Math.Max(0, Math.Min(100, total))));
                double perf = pdh.Value(cpuPerf);
                if (!double.IsNaN(perf) && baseMhz > 0) into.Add(R("cpu/clock", "Effective clock", CPU, cpuHw, HardwareKind.Cpu, SensorType.Clock, baseMhz * perf / 100.0));

                pdh.Values(cpuCores, arr);
                var cores = new List<KeyValuePair<int, double>>();
                foreach (var kv in arr)
                {
                    if (kv.Key.Contains("_Total")) continue;
                    int g = 0, n;
                    string nm = kv.Key;
                    int comma = nm.IndexOf(',');
                    if (comma >= 0) { int.TryParse(nm.Substring(0, comma), out g); nm = nm.Substring(comma + 1); }
                    if (!int.TryParse(nm, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) continue;
                    cores.Add(new KeyValuePair<int, double>(g * 1000 + n, kv.Value));
                }
                cores.Sort((a, b) => a.Key.CompareTo(b.Key));
                for (int i = 0; i < cores.Count; i++)
                    into.Add(R("cpu/thread/" + i, "Logical processor " + (i + 1), CPU, cpuHw, HardwareKind.Cpu, SensorType.Load, Math.Max(0, Math.Min(100, cores[i].Value))));

                double rd = pdh.Value(diskRead), wr = pdh.Value(diskWrite), idle = pdh.Value(diskIdle);
                if (!double.IsNaN(rd)) into.Add(R("disk/read", "Read speed", DISK, diskHw, HardwareKind.Storage, SensorType.Throughput, rd));
                if (!double.IsNaN(wr)) into.Add(R("disk/write", "Write speed", DISK, diskHw, HardwareKind.Storage, SensorType.Throughput, wr));
                if (!double.IsNaN(idle)) into.Add(R("disk/active", "Active time", DISK, diskHw, HardwareKind.Storage, SensorType.Load, Math.Max(0, Math.Min(100, 100 - idle))));

                // each drive and adapter on its own too, so a chart can show only some of them
                Each(into, diskReadEach, "read", "Read speed", true);
                Each(into, diskWriteEach, "write", "Write speed", true);
                Each(into, netRecv, "down", "Download", false);
                Each(into, netSent, "up", "Upload", false);

                double down = SumNet(netRecv), up = SumNet(netSent);
                if (!double.IsNaN(down)) into.Add(R("net/down", "Download", NET, netHw, HardwareKind.Network, SensorType.Throughput, down));
                if (!double.IsNaN(up)) into.Add(R("net/up", "Upload", NET, netHw, HardwareKind.Network, SensorType.Throughput, up));

                double gload = GpuLoad();
                if (!double.IsNaN(gload)) into.Add(R("gpu/load", "GPU load", GPU, gpuHw, HardwareKind.Gpu, SensorType.Load, Math.Min(100, gload)));
                pdh.Values(gpuMem, arr);
                if (arr.Count > 0)
                {
                    double m = 0;
                    foreach (var kv in arr) m = Math.Max(m, kv.Value);
                    into.Add(R("gpu/memory", "Dedicated memory used", GPU, gpuHw, HardwareKind.Gpu, SensorType.Bytes, m));
                }

                pdh.Values(thermal, arr);
                for (int i = 0; i < arr.Count; i++)
                {
                    double c = arr[i].Value - 273.15;      // the counter is in kelvin
                    if (arr[i].Value > 200 && c < 150)
                        into.Add(R("thermal/" + i, "Thermal zone " + Clean(arr[i].Key), SYS, sysHw, HardwareKind.Windows, SensorType.Temperature, c));
                }

                double p = pdh.Value(procs), t = pdh.Value(threads);
                if (!double.IsNaN(p)) into.Add(R("sys/processes", "Processes", SYS, sysHw, HardwareKind.Windows, SensorType.Count, p));
                if (!double.IsNaN(t)) into.Add(R("sys/threads", "Threads", SYS, sysHw, HardwareKind.Windows, SensorType.Count, t));
            }
            primed = true;

            Native.MEMORYSTATUSEX m2;
            if (Native.Memory(out m2) && m2.ullTotalPhys > 0)
            {
                double used = m2.ullTotalPhys - m2.ullAvailPhys;
                into.Add(R("mem/load", "Memory used", MEM, memHw, HardwareKind.Memory, SensorType.Load, used * 100.0 / m2.ullTotalPhys));
                into.Add(R("mem/used", "In use", MEM, memHw, HardwareKind.Memory, SensorType.Bytes, used));
                into.Add(R("mem/available", "Available", MEM, memHw, HardwareKind.Memory, SensorType.Bytes, m2.ullAvailPhys));
                into.Add(R("mem/total", "Installed", MEM, memHw, HardwareKind.Memory, SensorType.Bytes, m2.ullTotalPhys));
                if (m2.ullTotalPageFile > 0)
                {
                    into.Add(R("mem/commit", "Committed", MEM, memHw, HardwareKind.Memory, SensorType.Bytes, m2.ullTotalPageFile - m2.ullAvailPageFile));
                    into.Add(R("mem/commitlimit", "Commit limit", MEM, memHw, HardwareKind.Memory, SensorType.Bytes, m2.ullTotalPageFile));
                }
            }

            into.Add(R("sys/uptime", "Uptime", SYS, sysHw, HardwareKind.Windows, SensorType.TimeSpan, Native.GetTickCount64() / 1000.0));

            Native.PERFORMANCE_INFORMATION pi;
            if (Native.Performance(out pi))
            {
                double page = (double)pi.PageSize.ToUInt64();
                into.Add(R("sys/handles", "Handles", SYS, sysHw, HardwareKind.Windows, SensorType.Count, pi.HandleCount));
                into.Add(R("mem/cached", "Cached", MEM, memHw, HardwareKind.Memory, SensorType.Bytes, pi.SystemCache.ToUInt64() * page));
                into.Add(R("mem/kernel", "Kernel memory", MEM, memHw, HardwareKind.Memory, SensorType.Bytes, pi.KernelTotal.ToUInt64() * page));
            }

            if (DateTime.UtcNow >= nextPlan) { nextPlan = DateTime.UtcNow.AddSeconds(10); plan = Native.PowerPlan(); }
            if (plan != null) { var pr = R("sys/powerplan", "Power plan", SYS, sysHw, HardwareKind.Windows, SensorType.Other, float.NaN); pr.Text = plan; into.Add(pr); }

            Native.SYSTEM_POWER_STATUS ps;
            if (Native.GetSystemPowerStatus(out ps))
            {
                bool hasBattery = ps.BatteryFlag != 128 && ps.BatteryFlag != 255 && ps.BatteryLifePercent <= 100;
                if (hasBattery)
                {
                    into.Add(R("sys/battery", "Battery", SYS, sysHw, HardwareKind.Battery, SensorType.Level, ps.BatteryLifePercent));
                    if (ps.BatteryLifeTime > 0 && ps.ACLineStatus != 1) into.Add(R("sys/batterytime", "Battery time left", SYS, sysHw, HardwareKind.Battery, SensorType.TimeSpan, ps.BatteryLifeTime));
                    var st = R("sys/power", "Power", SYS, sysHw, HardwareKind.Battery, SensorType.Other, float.NaN);
                    st.Text = ps.ACLineStatus == 1 ? ((ps.BatteryFlag & 8) != 0 ? "Plugged in, charging" : "Plugged in") : "On battery";
                    into.Add(st);
                }
            }

            if (DateTime.UtcNow >= nextDrives)      // drive space changes slowly: every 10 s is plenty
            {
                nextDrives = DateTime.UtcNow.AddSeconds(10);
                drives.Clear();
                try
                {
                    foreach (var d in DriveInfo.GetDrives())
                    {
                        if (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable) continue;
                        try
                        {
                            if (!d.IsReady || d.TotalSize <= 0) continue;
                            string letter = d.Name.TrimEnd('\\', ':');
                            string label = d.VolumeLabel;
                            string hw = "win/drive/" + letter;
                            string hwName = "Windows · Drive " + letter + ":" + (string.IsNullOrEmpty(label) ? "" : " (" + label + ")");
                            double total = d.TotalSize, free = d.TotalFreeSpace;
                            drives.Add(R("drive/" + letter + "/used", "Used space", hw, hwName, HardwareKind.Storage, SensorType.Load, (total - free) * 100.0 / total));
                            drives.Add(R("drive/" + letter + "/free", "Free", hw, hwName, HardwareKind.Storage, SensorType.Bytes, free));
                            drives.Add(R("drive/" + letter + "/total", "Size", hw, hwName, HardwareKind.Storage, SensorType.Bytes, total));
                        }
                        catch { }
                    }
                }
                catch { }
            }
            into.AddRange(drives);
        }

        static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace(@"\_TZ.", "").Trim('\\', '.', ' ');
        }

        static readonly string[] VirtualNics = { "vethernet", "hyper-v", "loopback", "isatap", "teredo", "wan miniport", "kernel debug", "6to4", "pseudo" };

        readonly List<KeyValuePair<string, double>> each = new List<KeyValuePair<string, double>>();

        /// <summary>One reading per physical disk ("0 C: D:" → win:disk/0/read) or real network adapter (win:net/if/name/down).</summary>
        void Each(List<Reading> into, IntPtr counter, string what, string name, bool disk)
        {
            pdh.Values(counter, each);
            foreach (var kv in each)
            {
                string inst = kv.Key;
                if (inst.Contains("_Total")) continue;
                if (disk)
                {
                    int sp = inst.IndexOf(' ');
                    string n = sp > 0 ? inst.Substring(0, sp) : inst, letters = sp > 0 ? inst.Substring(sp + 1).Trim() : "";
                    into.Add(R("disk/" + n + "/" + what, name, "win/disk/" + n, "Windows · Disk " + n + (letters.Length > 0 ? " (" + letters + ")" : ""), HardwareKind.Storage, SensorType.Throughput, kv.Value));
                }
                else
                {
                    string low = inst.ToLowerInvariant(); bool skip = false;
                    foreach (var v in VirtualNics) if (low.Contains(v)) { skip = true; break; }
                    if (skip) continue;
                    var sb = new System.Text.StringBuilder();
                    foreach (char c in inst) sb.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-');
                    into.Add(R("net/if/" + sb + "/" + what, name, "win/net/" + sb, "Windows · " + inst, HardwareKind.Network, SensorType.Throughput, kv.Value));
                }
            }
        }

        double SumNet(IntPtr counter)
        {
            pdh.Values(counter, arr);
            if (arr.Count == 0) return double.NaN;
            double s = 0;
            foreach (var kv in arr)
            {
                string n = kv.Key.ToLowerInvariant();
                bool skip = false;
                foreach (var v in VirtualNics) if (n.Contains(v)) { skip = true; break; }
                if (!skip) s += kv.Value;
            }
            return s;
        }

        readonly Dictionary<string, double> engineSums = new Dictionary<string, double>();

        /// <summary>Like Task Manager: per GPU, add up each engine type over all processes; the GPU's load is its busiest
        /// engine type. Shows the busiest GPU.</summary>
        double GpuLoad()
        {
            pdh.Values(gpuEngine, arr);
            if (arr.Count == 0) return double.NaN;
            engineSums.Clear();
            foreach (var kv in arr)
            {
                string n = kv.Key;
                int l = n.IndexOf("luid_", StringComparison.Ordinal), e = n.IndexOf("_eng_", StringComparison.Ordinal), t = n.IndexOf("engtype_", StringComparison.Ordinal);
                if (l < 0 || e < 0 || t < 0 || e < l) continue;
                string key = n.Substring(l, e - l) + "|" + n.Substring(t + 8);
                double s;
                engineSums.TryGetValue(key, out s);
                engineSums[key] = s + kv.Value;
            }
            double max = 0;
            foreach (var v in engineSums.Values) max = Math.Max(max, v);
            return max;
        }

        public void Dispose() { if (pdh != null) pdh.Dispose(); pdh = null; }
    }
}
