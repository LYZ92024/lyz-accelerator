using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace JifengAccel
{
    internal static class Program
    {
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr FindWindow(string lpClassName, string lpWindowName);
        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        private static Mutex one;

        [STAThread]
        private static void Main(string[] args)
        {
            if (args != null && args.Length > 0 && args[0] == "--selftest")
            {
                SelfTest.Run();
                return;
            }
            if (args != null && args.Length > 0 && args[0] == "--testdns")
            {
                SelfTest.DnsCycle();
                return;
            }
            if (args != null && args.Length > 0 && args[0] == "--testaccel")
            {
                SelfTest.AccelCycle();
                return;
            }
            if (args != null && args.Length > 0 && args[0] == "--testgithub")
            {
                SelfTest.GithubCycle();
                return;
            }

            bool created = false;
            one = new Mutex(true, "Local\\JifengAccel_SingleInstance_v1", out created);
            if (!created)
            {
                IntPtr h = FindWindow(null, "请大佬加强我的加速器");
                if (h != IntPtr.Zero)
                {
                    ShowWindow(h, 9);
                    SetForegroundWindow(h);
                }
                return;
            }
            GC.KeepAlive(one);

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }

    internal class NicInfo
    {
        public string Id;
        public string Name;
        public string Desc;
        public bool Dhcp;
        public string[] Dns = new string[0];
    }

    internal class Target
    {
        public string Name;
        public string Host;
        public int Port;
        public Target(string n, string h, int p) { Name = n; Host = h; Port = p; }
    }

    internal static class Net
    {
        public static string Run(string file, string args, int timeoutMs)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(file, args);
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.CreateNoWindow = true;
                Process p = Process.Start(psi);
                StringBuilder sb = new StringBuilder();
                p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) sb.AppendLine(e.Data); };
                p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) sb.AppendLine(e.Data); };
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(); } catch { }
                    return sb.ToString();
                }
                p.WaitForExit();
                return sb.ToString();
            }
            catch (Exception ex)
            {
                return "ERR:" + ex.Message;
            }
        }

        public static bool IsAdmin()
        {
            try
            {
                WindowsIdentity id = WindowsIdentity.GetCurrent();
                WindowsPrincipal pr = new WindowsPrincipal(id);
                return pr.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        public static int PingMs(string host, int timeout)
        {
            try
            {
                using (Ping p = new Ping())
                {
                    PingReply r = p.Send(host, timeout);
                    if (r != null && r.Status == IPStatus.Success) return (int)r.RoundtripTime;
                }
            }
            catch { }
            return -1;
        }

        private static readonly Dictionary<string, IPAddress> GoodIp = new Dictionary<string, IPAddress>();

        public static int TcpMs(string host, int port, int timeout)
        {
            Stopwatch total = Stopwatch.StartNew();

            IPAddress cached;
            if (GoodIp.TryGetValue(host, out cached))
            {
                int cv = TcpMsIp(cached, port, 1200);
                if (cv >= 0) return cv;
                GoodIp.Remove(host);
            }

            for (int round = 0; round < 2; round++)
            {
                IPAddress[] addrs = null;
                try { addrs = Dns.GetHostAddresses(host); }
                catch { }
                if (addrs != null)
                {
                    int tried = 0;
                    foreach (IPAddress ip in addrs)
                    {
                        if (ip.AddressFamily != AddressFamily.InterNetwork) continue;
                        if (total.ElapsedMilliseconds >= timeout) return -1;
                        int remain = (int)(timeout - total.ElapsedMilliseconds);
                        if (remain > 1400) remain = 1400;
                        int v = TcpMsIp(ip, port, remain);
                        if (v >= 0)
                        {
                            GoodIp[host] = ip;
                            return v;
                        }
                        tried++;
                        if (tried >= 4) break;
                    }
                }
                if (total.ElapsedMilliseconds >= timeout) break;
                Thread.Sleep(120);
            }
            return -1;
        }

        public static int TcpMsIp(IPAddress ip, int port, int timeout)
        {
            try
            {
                Stopwatch sw = Stopwatch.StartNew();
                using (TcpClient c = new TcpClient())
                {
                    IAsyncResult ar = c.BeginConnect(ip, port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(timeout, false)) return -1;
                    c.EndConnect(ar);
                    sw.Stop();
                    return (int)sw.ElapsedMilliseconds;
                }
            }
            catch { return -1; }
        }

        public static int Measure(Target t)
        {
            int tcp = TcpMs(t.Host, t.Port, 2500);
            if (tcp < 0 || tcp > 400)
            {
                int again = TcpMs(t.Host, t.Port, 2000);
                if (again >= 0 && (tcp < 0 || again < tcp)) tcp = again;
            }
            if (tcp >= 0) return tcp;
            return PingMs(t.Host, 1200);
        }

        private static byte[] BuildQuery(string domain, ushort id)
        {
            List<byte> buf = new List<byte>();
            buf.Add((byte)(id >> 8)); buf.Add((byte)(id & 0xFF));
            buf.Add(0x01); buf.Add(0x00);
            buf.Add(0x00); buf.Add(0x01);
            buf.Add(0x00); buf.Add(0x00);
            buf.Add(0x00); buf.Add(0x00);
            buf.Add(0x00); buf.Add(0x00);
            string[] parts = domain.Split('.');
            foreach (string part in parts)
            {
                byte[] raw = Encoding.ASCII.GetBytes(part);
                buf.Add((byte)raw.Length);
                buf.AddRange(raw);
            }
            buf.Add(0x00);
            buf.Add(0x00); buf.Add(0x01);
            buf.Add(0x00); buf.Add(0x01);
            return buf.ToArray();
        }

        public static int DnsMs(string server, string domain, int timeout)
        {
            int best = -1;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                int v = DnsMsOnce(server, domain, timeout, (ushort)(0x4A31 + attempt * 7));
                if (v >= 0 && (best < 0 || v < best)) best = v;
                if (best >= 0 && best < 30) break;
            }
            return best;
        }

        private static int DnsMsOnce(string server, string domain, int timeout, ushort id)
        {
            try
            {
                byte[] q = BuildQuery(domain, id);
                using (UdpClient u = new UdpClient())
                {
                    u.Client.ReceiveTimeout = timeout;
                    IPEndPoint ep = new IPEndPoint(IPAddress.Parse(server), 53);
                    Stopwatch sw = Stopwatch.StartNew();
                    u.Send(q, q.Length, ep);
                    IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                    byte[] resp = u.Receive(ref remote);
                    sw.Stop();
                    if (resp == null || resp.Length < 12) return -1;
                    int rcode = resp[3] & 0x0F;
                    if (rcode != 0) return -1;
                    return (int)sw.ElapsedMilliseconds;
                }
            }
            catch { return -1; }
        }

        public static List<NicInfo> ActiveNics()
        {
            List<NicInfo> list = new List<NicInfo>();
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    try
                    {
                        IPInterfaceProperties ip = ni.GetIPProperties();
                        bool hasGw = false;
                        foreach (GatewayIPAddressInformation g in ip.GatewayAddresses)
                        {
                            if (g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)) hasGw = true;
                        }
                        if (!hasGw) continue;
                        NicInfo info = new NicInfo();
                        info.Id = ni.Id;
                        info.Name = ni.Name;
                        info.Desc = ni.Description;
                        bool dhcp = true;
                        try
                        {
                            IPv4InterfaceProperties v4 = ip.GetIPv4Properties();
                            if (v4 != null) dhcp = v4.IsDhcpEnabled;
                        }
                        catch { }
                        info.Dhcp = dhcp;
                        List<string> dns = new List<string>();
                        foreach (IPAddress a in ip.DnsAddresses)
                        {
                            if (a.AddressFamily == AddressFamily.InterNetwork) dns.Add(a.ToString());
                        }
                        info.Dns = dns.ToArray();
                        list.Add(info);
                    }
                    catch { }
                }
            }
            catch { }
            return list;
        }

        public static string SetDns(string nicName, string[] servers)
        {
            StringBuilder log = new StringBuilder();
            log.Append(Run("netsh", "interface ipv4 set dnsservers name=\"" + nicName + "\" static " + servers[0] + " primary validate=no", 20000));
            for (int i = 1; i < servers.Length; i++)
            {
                log.Append(Run("netsh", "interface ipv4 add dnsservers name=\"" + nicName + "\" " + servers[i] + " index=" + (i + 1).ToString() + " validate=no", 20000));
            }
            return log.ToString();
        }

        public static string SetDnsDhcp(string nicName)
        {
            return Run("netsh", "interface ipv4 set dnsservers name=\"" + nicName + "\" dhcp", 20000);
        }

        public static string SetDnsStatic(string nicName, string[] servers)
        {
            if (servers == null || servers.Length == 0) return SetDnsDhcp(nicName);
            return SetDns(nicName, servers);
        }

        public static void FlushCaches()
        {
            Run("ipconfig", "/flushdns", 10000);
            Run("netsh", "interface ip delete arpcache", 10000);
        }

        public static void TcpGlobal(bool on)
        {
            if (on)
            {
                Run("netsh", "int tcp set global autotuninglevel=normal", 10000);
                Run("netsh", "int tcp set global rss=enabled", 10000);
                Run("netsh", "int tcp set heuristics disabled", 10000);
            }
            else
            {
                Run("netsh", "int tcp set global autotuninglevel=normal", 10000);
                Run("netsh", "int tcp set heuristics default", 10000);
            }
        }

        public static bool TcpTweaks(List<NicInfo> nics, bool on)
        {
            bool ok = false;
            foreach (NicInfo n in nics)
            {
                try
                {
                    string path = "SYSTEM\\CurrentControlSet\\Services\\Tcpip\\Parameters\\Interfaces\\" + n.Id;
                    using (RegistryKey k = Registry.LocalMachine.OpenSubKey(path, true))
                    {
                        if (k == null) continue;
                        if (on)
                        {
                            k.SetValue("TcpAckFrequency", 1, RegistryValueKind.DWord);
                            k.SetValue("TCPNoDelay", 1, RegistryValueKind.DWord);
                            k.SetValue("TcpDelAckTicks", 0, RegistryValueKind.DWord);
                        }
                        else
                        {
                            TryDel(k, "TcpAckFrequency");
                            TryDel(k, "TCPNoDelay");
                            TryDel(k, "TcpDelAckTicks");
                        }
                        ok = true;
                    }
                }
                catch { }
            }
            return ok;
        }

        private static void TryDel(RegistryKey k, string name)
        {
            try { if (k.GetValue(name) != null) k.DeleteValue(name, false); }
            catch { }
        }

        public static List<string> GameProcs()
        {
            List<string> found = new List<string>();
            string[] names = new string[] { "steam", "steamwebhelper", "RobloxPlayerBeta", "RobloxStudioBeta", "RobloxPlayerLauncher", "RobloxPlayerInstaller" };
            foreach (string n in names)
            {
                try
                {
                    Process[] ps = Process.GetProcessesByName(n);
                    foreach (Process p in ps) found.Add(p.ProcessName + "(" + p.Id.ToString() + ")");
                }
                catch { }
            }
            return found;
        }

        public static int BoostProcs(bool on)
        {
            int count = 0;
            string[] names = new string[] { "steam", "steamwebhelper", "RobloxPlayerBeta", "RobloxPlayerLauncher" };
            foreach (string n in names)
            {
                try
                {
                    Process[] ps = Process.GetProcessesByName(n);
                    foreach (Process p in ps)
                    {
                        try
                        {
                            p.PriorityClass = on ? ProcessPriorityClass.High : ProcessPriorityClass.Normal;
                            count++;
                        }
                        catch { }
                    }
                }
                catch { }
            }
            return count;
        }

        // ===== GitHub 域名优选 =====

        public static readonly string[] GhHosts = new string[] {
            "github.com", "api.github.com", "codeload.github.com",
            "raw.githubusercontent.com", "gist.githubusercontent.com",
            "objects.githubusercontent.com", "github.githubassets.com",
            "avatars.githubusercontent.com", "user-images.githubusercontent.com",
            "camo.githubusercontent.com"
        };

        private static readonly Dictionary<string, string[]> GhFallback = new Dictionary<string, string[]>();

        static Net()
        {
            GhFallback["github.com"] = new string[] { "20.205.243.166", "20.205.243.168", "140.82.112.3", "140.82.113.3", "140.82.114.3" };
            GhFallback["api.github.com"] = new string[] { "20.205.243.168", "20.205.243.166", "140.82.112.6", "140.82.113.6" };
            GhFallback["codeload.github.com"] = new string[] { "20.205.243.165", "20.205.243.166", "140.82.112.9", "140.82.113.9" };
            GhFallback["raw.githubusercontent.com"] = new string[] { "185.199.108.133", "185.199.109.133", "185.199.110.133", "185.199.111.133" };
            GhFallback["gist.githubusercontent.com"] = new string[] { "185.199.108.133", "185.199.109.133", "185.199.110.133", "185.199.111.133" };
            GhFallback["objects.githubusercontent.com"] = new string[] { "185.199.108.133", "185.199.109.133", "185.199.110.133", "185.199.111.133" };
            GhFallback["github.githubassets.com"] = new string[] { "185.199.108.154", "185.199.109.154", "185.199.110.154", "185.199.111.154" };
            GhFallback["avatars.githubusercontent.com"] = new string[] { "185.199.108.133", "185.199.109.133", "185.199.110.133", "185.199.111.133" };
            GhFallback["user-images.githubusercontent.com"] = new string[] { "185.199.108.133", "185.199.109.133", "185.199.110.133", "185.199.111.133" };
            GhFallback["camo.githubusercontent.com"] = new string[] { "185.199.108.133", "185.199.109.133", "185.199.110.133", "185.199.111.133" };
        }

        private static string HttpGetText(string url, int timeoutMs)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.UserAgent = "JifengAccel/1.1";
                req.Accept = "application/dns-json,application/json,*/*";
                req.KeepAlive = false;
                using (WebResponse resp = req.GetResponse())
                using (Stream s = resp.GetResponseStream())
                using (StreamReader sr = new StreamReader(s, Encoding.UTF8))
                {
                    return sr.ReadToEnd();
                }
            }
            catch { return null; }
        }

        private static List<string> ParseDohIps(string json)
        {
            List<string> ips = new List<string>();
            if (string.IsNullOrEmpty(json)) return ips;
            try
            {
                MatchCollection mc = Regex.Matches(json, "\"data\"\\s*:\\s*\"([0-9]{1,3}(?:\\.[0-9]{1,3}){3})\"");
                foreach (Match m in mc)
                {
                    string ip = m.Groups[1].Value;
                    if (!ips.Contains(ip)) ips.Add(ip);
                }
            }
            catch { }
            return ips;
        }

        public static List<string> GhCandidates(string host)
        {
            List<string> ips = new List<string>();
            string q = Uri.EscapeDataString(host);
            ips.AddRange(ParseDohIps(HttpGetText("https://223.5.5.5/resolve?name=" + q + "&type=A", 3500)));
            if (ips.Count == 0) ips.AddRange(ParseDohIps(HttpGetText("https://doh.pub/dns-query?name=" + q + "&type=A", 3500)));
            string[] fb;
            if (GhFallback.TryGetValue(host, out fb))
            {
                foreach (string f in fb) if (!ips.Contains(f)) ips.Add(f);
            }
            if (ips.Count == 0)
            {
                try { foreach (IPAddress a in Dns.GetHostAddresses(host)) if (a.AddressFamily == AddressFamily.InterNetwork) ips.Add(a.ToString()); }
                catch { }
            }
            return ips;
        }

        public static string BestIp(string host, List<string> cands, out int bestMs)
        {
            bestMs = -1;
            string best = null;
            int limit = cands.Count > 6 ? 6 : cands.Count;
            for (int i = 0; i < limit; i++)
            {
                int v = -1;
                for (int t = 0; t < 2; t++)
                {
                    int one = TcpMsIp(IPAddress.Parse(cands[i]), 443, 1200);
                    if (one >= 0 && (v < 0 || one < v)) v = one;
                }
                if (v < 0) continue;
                if (bestMs < 0 || v < bestMs) { bestMs = v; best = cands[i]; }
            }
            return best;
        }

        public static string HostsPath()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "drivers", "etc", "hosts");
        }

        private const string GhBegin = "# >>> JifengAccel GitHub 优化 >>>";
        private const string GhEnd = "# <<< JifengAccel GitHub 优化 <<<";

        public static bool WriteHostsBlock(Dictionary<string, string> map, out string err)
        {
            err = null;
            try
            {
                string path = HostsPath();
                List<string> lines = new List<string>(File.ReadAllLines(path));
                List<string> keep = new List<string>();
                bool inBlock = false;
                foreach (string line in lines)
                {
                    if (line.Trim() == GhBegin) { inBlock = true; continue; }
                    if (line.Trim() == GhEnd) { inBlock = false; continue; }
                    if (!inBlock) keep.Add(line);
                }
                if (!File.Exists(BackupPath() + ".hosts"))
                {
                    try { File.Copy(path, BackupPath() + ".hosts", true); } catch { }
                }
                List<string> outp = new List<string>(keep);
                while (outp.Count > 0 && outp[outp.Count - 1].Trim().Length == 0) outp.RemoveAt(outp.Count - 1);
                outp.Add("");
                outp.Add(GhBegin);
                foreach (KeyValuePair<string, string> kv in map)
                {
                    outp.Add(kv.Value + " " + kv.Key);
                }
                outp.Add(GhEnd);
                File.WriteAllLines(path, outp.ToArray(), new UTF8Encoding(false));
                return true;
            }
            catch (Exception ex)
            {
                err = ex.Message;
                return false;
            }
        }

        public static bool RemoveHostsBlock()
        {
            try
            {
                string path = HostsPath();
                if (!File.Exists(path)) return true;
                List<string> lines = new List<string>(File.ReadAllLines(path));
                List<string> keep = new List<string>();
                bool inBlock = false, found = false;
                foreach (string line in lines)
                {
                    if (line.Trim() == GhBegin) { inBlock = true; found = true; continue; }
                    if (line.Trim() == GhEnd) { inBlock = false; continue; }
                    if (!inBlock) keep.Add(line);
                }
                if (!found) return true;
                File.WriteAllLines(path, keep.ToArray(), new UTF8Encoding(false));
                return true;
            }
            catch { return false; }
        }

        public static string BackupPath()
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "JifengAccel");
            try { Directory.CreateDirectory(dir); } catch { }
            return Path.Combine(dir, "backup.txt");
        }

        public static void SaveBackup(List<NicInfo> nics)
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                foreach (NicInfo n in nics)
                {
                    sb.AppendLine(n.Name + "|" + (n.Dhcp ? "1" : "0") + "|" + string.Join(",", n.Dns));
                }
                File.WriteAllText(BackupPath(), sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        public static bool RestoreBackup()
        {
            try
            {
                string p = BackupPath();
                if (!File.Exists(p)) return false;
                string[] lines = File.ReadAllLines(p, Encoding.UTF8);
                foreach (string line in lines)
                {
                    if (line == null || line.Trim().Length == 0) continue;
                    string[] f = line.Split('|');
                    if (f.Length < 3) continue;
                    string name = f[0];
                    bool dhcp = f[1] == "1";
                    if (dhcp) SetDnsDhcp(name);
                    else
                    {
                        string[] dns = f[2].Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                        if (dns.Length > 0) SetDnsStatic(name, dns);
                    }
                }
                return true;
            }
            catch { return false; }
        }
    }

    internal static class SelfTest
    {
        public static void GithubCycle()
        {
            StringBuilder sb = new StringBuilder();
            try
            {
                sb.AppendLine("== github hosts test ==");
                foreach (string h in Net.GhHosts)
                {
                    string before = "-";
                    try
                    {
                        List<string> l = new List<string>();
                        foreach (IPAddress a in Dns.GetHostAddresses(h)) if (a.AddressFamily == AddressFamily.InterNetwork) l.Add(a.ToString());
                        before = string.Join(",", l.ToArray());
                    }
                    catch { }
                    sb.AppendLine("before " + h + " -> " + before);
                }
                Dictionary<string, string> map = new Dictionary<string, string>();
                sb.AppendLine("-- pick --");
                foreach (string h in Net.GhHosts)
                {
                    List<string> cands = Net.GhCandidates(h);
                    sb.AppendLine("  cand " + h + " = " + string.Join(",", cands.ToArray()));
                    if (cands.Count == 0) continue;
                    int ms;
                    string ip = Net.BestIp(h, cands, out ms);
                    sb.AppendLine("  best " + h + " = " + ip + " (" + ms + "ms)");
                    if (ip != null) map[h] = ip;
                }
                string err;
                sb.AppendLine("write=" + Net.WriteHostsBlock(map, out err) + " err=" + err);
                Net.FlushCaches();
                sb.AppendLine("done, entries=" + map.Count);
                sb.AppendLine("OK");
            }
            catch (Exception ex) { sb.AppendLine("FAIL " + ex); }
            File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ghtest.log"), sb.ToString(), Encoding.UTF8);
        }

        public static void AccelCycle()
        {
            StringBuilder sb = new StringBuilder();
            List<NicInfo> nics = Net.ActiveNics();
            try
            {
                sb.AppendLine("== accel cycle test ==");
                foreach (NicInfo n in nics) sb.AppendLine("before: " + n.Name + " dhcp=" + n.Dhcp + " dns=" + string.Join(",", n.Dns));
                Net.SaveBackup(nics);
                sb.AppendLine("backup: " + Net.BackupPath());
                Net.FlushCaches();
                sb.AppendLine("flush: ok");
                foreach (NicInfo n in nics) Net.SetDns(n.Name, new string[] { "223.5.5.5", "119.29.29.29" });
                Thread.Sleep(1200);
                foreach (NicInfo n in Net.ActiveNics()) sb.AppendLine("dns applied: " + n.Name + " " + string.Join(",", n.Dns));
                Net.TcpGlobal(true);
                sb.AppendLine("tcp global: ok");
                sb.AppendLine("tweaks on: " + Net.TcpTweaks(nics, true));
                foreach (NicInfo n in nics)
                {
                    using (RegistryKey k = Registry.LocalMachine.OpenSubKey("SYSTEM\\CurrentControlSet\\Services\\Tcpip\\Parameters\\Interfaces\\" + n.Id, false))
                    {
                        sb.AppendLine("  reg TcpAckFrequency=" + (k == null ? "nokey" : (k.GetValue("TcpAckFrequency") == null ? "null" : k.GetValue("TcpAckFrequency").ToString())));
                    }
                }
                sb.AppendLine("boost on/off: " + Net.BoostProcs(true) + "/" + Net.BoostProcs(false));
                sb.AppendLine("restore: " + Net.RestoreBackup());
                Thread.Sleep(1200);
                foreach (NicInfo n in Net.ActiveNics()) sb.AppendLine("after restore: " + n.Name + " " + string.Join(",", n.Dns));
                sb.AppendLine("tweaks off: " + Net.TcpTweaks(nics, false));
                foreach (NicInfo n in nics)
                {
                    using (RegistryKey k = Registry.LocalMachine.OpenSubKey("SYSTEM\\CurrentControlSet\\Services\\Tcpip\\Parameters\\Interfaces\\" + n.Id, false))
                    {
                        bool has = k != null && k.GetValue("TcpAckFrequency") != null;
                        sb.AppendLine("  reg after off: TcpAckFrequency present=" + has);
                    }
                }
                sb.AppendLine("OK");
            }
            catch (Exception ex) { sb.AppendLine("FAIL: " + ex); }
            finally
            {
                try { Net.TcpTweaks(nics, false); Net.RestoreBackup(); } catch { }
            }
            File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "acceltest.log"), sb.ToString(), Encoding.UTF8);
        }

        public static void DnsCycle()
        {
            StringBuilder sb = new StringBuilder();
            try
            {
                sb.AppendLine("== dns cycle test ==");
                List<NicInfo> nics = Net.ActiveNics();
                foreach (NicInfo n in nics) sb.AppendLine("before: " + n.Name + " dhcp=" + n.Dhcp + " dns=" + string.Join(",", n.Dns));
                Net.SaveBackup(nics);
                sb.AppendLine("backup -> " + Net.BackupPath());
                foreach (NicInfo n in nics) sb.AppendLine("set: " + Net.SetDns(n.Name, new string[] { "223.5.5.5", "119.29.29.29" }));
                System.Threading.Thread.Sleep(1500);
                foreach (NicInfo n in Net.ActiveNics()) sb.AppendLine("after set: " + n.Name + " dns=" + string.Join(",", n.Dns));
                sb.AppendLine("restore: " + Net.RestoreBackup());
                System.Threading.Thread.Sleep(1500);
                foreach (NicInfo n in Net.ActiveNics()) sb.AppendLine("after restore: " + n.Name + " dns=" + string.Join(",", n.Dns));
                sb.AppendLine("OK");
            }
            catch (Exception ex) { sb.AppendLine("FAIL: " + ex); }
            File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dnstest.log"), sb.ToString(), Encoding.UTF8);
        }

        public static void Run()
        {
            StringBuilder sb = new StringBuilder();
            try
            {
                sb.AppendLine("== Jifeng self test ==");
                sb.AppendLine("time: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                sb.AppendLine("admin: " + Net.IsAdmin());
                List<NicInfo> nics = Net.ActiveNics();
                sb.AppendLine("nics: " + nics.Count);
                foreach (NicInfo n in nics)
                {
                    sb.AppendLine("  " + n.Name + " | dhcp=" + n.Dhcp + " | dns=" + string.Join(",", n.Dns) + " | id=" + n.Id);
                }
                sb.AppendLine("dns probes:");
                string[] servers = new string[] { "223.5.5.5", "119.29.29.29", "180.76.76.76", "114.114.114.114", "8.8.8.8", "1.1.1.1" };
                foreach (string s in servers)
                {
                    sb.AppendLine("  " + s + " -> " + Net.DnsMs(s, "store.steampowered.com", 900) + " ms");
                }
                sb.AppendLine("targets:");
                Target[] ts = new Target[] {
                    new Target("Steam 商店", "store.steampowered.com", 443),
                    new Target("Steam 社区", "steamcommunity.com", 443),
                    new Target("Steam 客户端", "api.steampowered.com", 443),
                    new Target("Roblox 国际服", "www.roblox.com", 443)
                };
                foreach (Target t in ts)
                {
                    sb.AppendLine("  " + t.Name + " measure=" + Net.Measure(t) + " ping=" + Net.PingMs(t.Host, 1500));
                    try
                    {
                        foreach (IPAddress a in Dns.GetHostAddresses(t.Host))
                        {
                            if (a.AddressFamily != AddressFamily.InterNetwork) continue;
                            sb.AppendLine("      ip " + a + " -> " + Net.TcpMsIp(a, t.Port, 2500));
                        }
                    }
                    catch (Exception ex2) { sb.AppendLine("      dnserr " + ex2.Message); }
                }
                sb.AppendLine("procs: " + string.Join(",", Net.GameProcs().ToArray()));
                sb.AppendLine("netsh autotuning: " + Net.Run("netsh", "int tcp show global", 8000).Replace("\r", " ").Replace("\n", " "));
                sb.AppendLine("OK");
            }
            catch (Exception ex)
            {
                sb.AppendLine("FAIL: " + ex.ToString());
            }
            try
            {
                string p = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "selftest.log");
                File.WriteAllText(p, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }
    }

    internal class MainForm : Form
    {
        // ---------- palette ----------
        static readonly Color CBg = Color.FromArgb(16, 18, 24);
        static readonly Color CPanel = Color.FromArgb(22, 25, 33);
        static readonly Color CCard = Color.FromArgb(29, 33, 43);
        static readonly Color CCard2 = Color.FromArgb(35, 40, 52);
        static readonly Color CAccent = Color.FromArgb(34, 211, 238);
        static readonly Color CAccent2 = Color.FromArgb(59, 130, 246);
        static readonly Color CText = Color.FromArgb(232, 238, 246);
        static readonly Color CSub = Color.FromArgb(130, 141, 160);
        static readonly Color CGood = Color.FromArgb(52, 211, 153);
        static readonly Color CBad = Color.FromArgb(248, 113, 113);

        // ---------- state ----------
        Target[] targets = new Target[] {
            new Target("Steam 商店", "store.steampowered.com", 443),
            new Target("Steam 社区", "steamcommunity.com", 443),
            new Target("GitHub 代码库", "github.com", 443),
            new Target("GitHub 直连", "raw.githubusercontent.com", 443),
            new Target("Roblox 国际服", "www.roblox.com", 443)
        };
        int sel = 0;
        List<int> history = new List<int>();
        List<string> logs = new List<string>();
        int[] lastPing = new int[] { -1, -1, -1, -1, -1 };
        int directPing = -1;
        int boostedPing = -1;
        int[] directAll = new int[] { -1, -1, -1, -1, -1 };

        bool busy = false;
        bool running = false;
        DateTime startAt = DateTime.MinValue;
        string dnsUsed = "";
        int dnsMs = -1;
        int boostedProcs = 0;
        bool tcpTuned = false;
        bool githubOn = false;
        string ghInfo = "";

        Rectangle rTitleDrag, rMin, rClose, rBig, rRestore, rRescan, rAbout, rGithub;
        int hoverItem = -1;
        bool hoverBig = false;
        bool hoverLaunch = false;
        Rectangle rLaunch;
        int launchKind = 0;
        float pulse = 0f;
        float uiScale = 1f;

        const int UiW = 1000;
        const int UiH = 700;

        System.Windows.Forms.Timer uiTimer;
        System.Windows.Forms.Timer monTimer;
        bool monBusy = false;
        int[] monitorResults = new int[4];

        static readonly string[] DnsList = new string[] { "223.5.5.5", "119.29.29.29", "180.76.76.76", "114.114.114.114", "1.2.4.8", "8.8.8.8", "1.1.1.1" };
        static readonly string[] DnsName = new string[] { "阿里", "腾讯", "百度", "114", "CNNIC", "Google", "Cloudflare" };

        public MainForm()
        {
            Text = "请大佬加强我的加速器";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(1000, 700);
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = CBg;
            Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            Cursor = Cursors.Default;

            uiTimer = new System.Windows.Forms.Timer();
            uiTimer.Interval = 60;
            uiTimer.Tick += delegate { pulse += 0.06f; if (pulse > 6.28f) pulse = 0f; Invalidate(); };
            uiTimer.Start();

            monTimer = new System.Windows.Forms.Timer();
            monTimer.Interval = 1000;
            monTimer.Tick += delegate { MonitorTick(); };
            monTimer.Start();

            Log("程序就绪 · " + (Net.IsAdmin() ? "管理员权限已获取" : "未获管理员权限，部分优化将失效"));
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            Rectangle wa = Screen.FromControl(this).WorkingArea;
            float sx = (wa.Width - 24) / (float)UiW;
            float sy = (wa.Height - 24) / (float)UiH;
            float s = Math.Min(sx, sy);
            if (s > 1f) s = 1f;
            if (s < 0.6f) s = 0.6f;
            uiScale = s;
            ClientSize = new Size((int)(UiW * s), (int)(UiH * s));
            Left = wa.X + (wa.Width - Width) / 2;
            Top = wa.Y + (wa.Height - Height) / 2;
            Invalidate();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            RefreshStats(false);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= 0x00020000;
                return cp;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            using (SolidBrush b = new SolidBrush(CBg)) g.FillRectangle(b, ClientRectangle);
            g.ScaleTransform(uiScale, uiScale);

            // background glows
            DrawGlow(g, new PointF(700f, 120f), 420f, Color.FromArgb(22, 34, 211, 238));
            DrawGlow(g, new PointF(300f, 600f), 380f, Color.FromArgb(16, 59, 130, 246));

            DrawLeft(g);
            DrawTitleBar(g);
            DrawStats(g);
            DrawPowerButton(g);
            DrawLaunchButtons(g);
            DrawChecklist(g);
            DrawChart(g);
            DrawLogs(g);
            DrawFooter(g);
        }

        private void DrawGlow(Graphics g, PointF c, float r, Color col)
        {
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddEllipse(c.X - r, c.Y - r, r * 2f, r * 2f);
                using (PathGradientBrush br = new PathGradientBrush(p))
                {
                    br.CenterColor = col;
                    br.SurroundColors = new Color[] { Color.FromArgb(0, col) };
                    g.FillPath(br, p);
                }
            }
        }

        private void DrawTitleBar(Graphics g)
        {
            rTitleDrag = new Rectangle(0, 0, 1000, 54);
            using (LinearGradientBrush lb = new LinearGradientBrush(new Rectangle(0, 0, 1000, 54), Color.FromArgb(26, 30, 40), Color.FromArgb(18, 21, 28), 0f))
                g.FillRectangle(lb, rTitleDrag);
            using (Pen p = new Pen(Color.FromArgb(38, 44, 58))) g.DrawLine(p, 0, 53, 1000, 53);

            // logo mark
            Rectangle lg = new Rectangle(22, 15, 24, 24);
            using (GraphicsPath gp = RoundRect(lg, 7))
            using (LinearGradientBrush lb = new LinearGradientBrush(lg, CAccent, CAccent2, 45f))
                g.FillPath(lb, gp);
            using (Pen pen = new Pen(Color.FromArgb(250, 255, 255, 255), 1.6f)) g.DrawLines(pen, new PointF[] { new PointF(36f, 19f), new PointF(29f, 28f), new PointF(35f, 28f), new PointF(32f, 35f), new PointF(40f, 25f), new PointF(34f, 25f) });

            float titleRight;
            using (Font f = new Font("Microsoft YaHei UI", 11f, FontStyle.Bold))
            {
                g.DrawString("请大佬加强我的加速器", f, new SolidBrush(CText), 54, 18);
                titleRight = 54 + g.MeasureString("请大佬加强我的加速器", f).Width;
            }
            using (Font f = new Font("Microsoft YaHei UI", 8f))
                g.DrawString("Steam · Roblox · GitHub  专线优化   |   免登录 · 永久免费 · 开源", f, new SolidBrush(CSub), titleRight + 14, 21);

            // window buttons
            rMin = new Rectangle(918, 0, 40, 54);
            rClose = new Rectangle(958, 0, 42, 54);
            DrawWinBtn(g, rMin, false);
            DrawWinBtn(g, rClose, true);
        }

        private void DrawWinBtn(Graphics g, Rectangle r, bool isClose)
        {
            using (Pen p = new Pen(isClose ? Color.FromArgb(190, 200, 214) : Color.FromArgb(150, 160, 178), 1.4f))
            {
                if (isClose)
                {
                    g.DrawLine(p, r.X + 17, 22, r.X + 26, 31);
                    g.DrawLine(p, r.X + 26, 22, r.X + 17, 31);
                }
                else g.DrawLine(p, r.X + 15, 28, r.X + 27, 28);
            }
        }

        private void DrawLeft(Graphics g)
        {
            Rectangle panel = new Rectangle(0, 54, 252, 646);
            using (SolidBrush b = new SolidBrush(CPanel)) g.FillRectangle(b, panel);
            using (Pen p = new Pen(Color.FromArgb(36, 41, 54))) g.DrawLine(p, 252, 54, 252, 700);

            using (Font f = new Font("Microsoft YaHei UI", 8.5f))
                g.DrawString("监测线路（点击切换）", f, new SolidBrush(CSub), 24, 80);

            for (int i = 0; i < targets.Length; i++)
            {
                Rectangle r = ItemRect(i);
                bool selected = i == sel;
                if (selected)
                {
                    using (GraphicsPath gp = RoundRect(r, 10))
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(38, 34, 211, 238))) g.FillPath(b, gp);
                    using (SolidBrush b = new SolidBrush(CAccent)) g.FillRectangle(b, r.X, r.Y + 14, 3, r.Height - 28);
                }
                else if (hoverItem == i)
                {
                    using (GraphicsPath gp = RoundRect(r, 10))
                    using (SolidBrush b = new SolidBrush(CCard)) g.FillPath(b, gp);
                }

                Color dot = selected ? CAccent : Color.FromArgb(90, 100, 118);
                using (SolidBrush b = new SolidBrush(dot)) g.FillEllipse(b, r.X + 18, r.Y + 26, 7, 7);

                using (Font f = new Font("Microsoft YaHei UI", 10.5f, selected ? FontStyle.Bold : FontStyle.Regular))
                    g.DrawString(targets[i].Name, f, new SolidBrush(selected ? CText : Color.FromArgb(200, 208, 220)), r.X + 34, r.Y + 15);

                string sub = targets[i].Host;
                using (Font f = new Font("Microsoft YaHei UI", 7.5f))
                    g.DrawString(sub, f, new SolidBrush(CSub), r.X + 34, r.Y + 37);

                int ms = lastPing[i];
                string txt = ms <= 0 ? "--" : ms.ToString() + "ms";
                Color mc = ms <= 0 ? CSub : (ms < 90 ? CGood : (ms < 200 ? Color.FromArgb(251, 191, 36) : CBad));
                using (Font f = new Font("Consolas", 9.5f, FontStyle.Bold))
                {
                    SizeF sz = g.MeasureString(txt, f);
                    g.DrawString(txt, f, new SolidBrush(mc), r.Right - 16 - sz.Width, r.Y + 22);
                }
            }

            // tips card
            Rectangle tip = new Rectangle(20, 418, 212, 116);
            using (GraphicsPath gp = RoundRect(tip, 12))
            using (SolidBrush b = new SolidBrush(Color.FromArgb(26, 30, 40))) g.FillPath(b, gp);
            using (Font f = new Font("Microsoft YaHei UI", 8f, FontStyle.Bold))
                g.DrawString("使用提示", f, new SolidBrush(CSub), tip.X + 14, tip.Y + 12);
            string[] tips = new string[] {
                "1  左侧选线路，下方对应一键启动",
                "2  点“一键加速”自动优化网络",
                "3  右侧曲线查看延迟变化",
                "4  “恢复默认网络”可还原"
            };
            using (Font f = new Font("Microsoft YaHei UI", 7.5f))
            {
                for (int i = 0; i < tips.Length; i++)
                    g.DrawString(tips[i], f, new SolidBrush(Color.FromArgb(150, 160, 178)), tip.X + 12, tip.Y + 36 + i * 21);
            }

            // bottom status card
            Rectangle st = new Rectangle(20, 558, 212, 92);
            using (GraphicsPath gp = RoundRect(st, 12))
            using (SolidBrush b = new SolidBrush(CCard)) g.FillPath(b, gp);
            using (Font f = new Font("Microsoft YaHei UI", 8f))
                g.DrawString("加速状态", f, new SolidBrush(CSub), st.X + 14, st.Y + 12);

            string big;
            Color bigc;
            if (busy) { big = "正在优化…"; bigc = Color.FromArgb(251, 191, 36); }
            else if (running) { big = "加速中"; bigc = CGood; }
            else { big = "未加速"; bigc = CSub; }
            using (Font f = new Font("Microsoft YaHei UI", 14f, FontStyle.Bold))
                g.DrawString(big, f, new SolidBrush(bigc), st.X + 13, st.Y + 32);

            if (running)
            {
                TimeSpan ts = DateTime.Now - startAt;
                using (Font f = new Font("Consolas", 11f, FontStyle.Bold))
                    g.DrawString(ts.ToString(@"hh\:mm\:ss"), f, new SolidBrush(CText), st.X + 14, st.Y + 62);
                using (Font f = new Font("Microsoft YaHei UI", 8f))
                    g.DrawString("已运行", f, new SolidBrush(CSub), st.X + 106, st.Y + 64);
            }
            else
            {
                using (Font f = new Font("Microsoft YaHei UI", 8f))
                    g.DrawString("点击右侧按钮开始", f, new SolidBrush(CSub), st.X + 14, st.Y + 66);
            }
        }

        private Rectangle ItemRect(int i)
        {
            return new Rectangle(16, 98 + i * 62, 220, 58);
        }

        private void DrawStats(Graphics g)
        {
            Rectangle[] cards = new Rectangle[] {
                new Rectangle(276, 72, 226, 72),
                new Rectangle(514, 72, 226, 72),
                new Rectangle(752, 72, 226, 72)
            };
            string[] titles = new string[] { "直连延迟（优化前）", "优化后延迟", "DNS 优选结果" };
            string[] values = new string[3];
            Color[] vc = new Color[3];

            values[0] = directPing <= 0 ? "-- ms" : directPing.ToString() + " ms";
            vc[0] = directPing <= 0 ? CSub : (directPing < 90 ? CGood : (directPing < 200 ? Color.FromArgb(251, 191, 36) : CBad));
            values[1] = boostedPing <= 0 ? "-- ms" : boostedPing.ToString() + " ms";
            vc[1] = boostedPing <= 0 ? CSub : (boostedPing < 90 ? CGood : (boostedPing < 200 ? Color.FromArgb(251, 191, 36) : CBad));
            values[2] = dnsUsed.Length == 0 ? "未优选" : dnsUsed + (dnsMs >= 0 ? "  " + dnsMs + "ms" : "");
            vc[2] = dnsUsed.Length == 0 ? CSub : CAccent;

            for (int i = 0; i < 3; i++)
            {
                using (GraphicsPath gp = RoundRect(cards[i], 12))
                using (SolidBrush b = new SolidBrush(CCard)) g.FillPath(b, gp);
                using (Pen p = new Pen(Color.FromArgb(40, 46, 60))) g.DrawPath(p, RoundRect(cards[i], 12));
                using (Font f = new Font("Microsoft YaHei UI", 8f))
                    g.DrawString(titles[i], f, new SolidBrush(CSub), cards[i].X + 16, cards[i].Y + 14);
                float vsize = i == 2 ? 12.5f : 15f;
                using (Font f = new Font(i == 2 ? "Microsoft YaHei UI" : "Consolas", vsize, FontStyle.Bold, GraphicsUnit.Point))
                    g.DrawString(values[i], f, new SolidBrush(vc[i]), cards[i].X + 15, cards[i].Y + 34);
            }

            // improvement badge
            if (directPing > 0 && boostedPing > 0)
            {
                int diff = directPing - boostedPing;
                string txt = diff > 0 ? "↓ 延迟降低 " + diff + " ms" : "延迟变化 " + diff + " ms";
                Color c = diff > 0 ? CGood : CSub;
                Rectangle r = new Rectangle(752, 150, 226, 24);
                using (GraphicsPath gp = RoundRect(r, 12))
                using (SolidBrush b = new SolidBrush(Color.FromArgb(28, c))) g.FillPath(b, gp);
                using (Font f = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold))
                {
                    SizeF sz = g.MeasureString(txt, f);
                    g.DrawString(txt, f, new SolidBrush(c), r.X + (r.Width - sz.Width) / 2f, r.Y + 5);
                }
            }
        }

        private void DrawPowerButton(Graphics g)
        {
            int cx = 410, cy = 258, rr = 74;
            rBig = new Rectangle(cx - rr, cy - rr, rr * 2, rr * 2);

            // pulse rings
            if (running && !busy)
            {
                for (int i = 0; i < 3; i++)
                {
                    float ph = (pulse + i * 2.09f) % 6.28f;
                    float k = (float)(Math.Sin(ph) * 0.5 + 0.5);
                    int rad = rr + 10 + (int)(k * 26);
                    int alpha = (int)(70 * (1f - k));
                    using (Pen p = new Pen(Color.FromArgb(alpha, CGood), 1.6f))
                        g.DrawEllipse(p, cx - rad, cy - rad, rad * 2, rad * 2);
                }
            }

            Color c1, c2;
            if (busy) { c1 = Color.FromArgb(251, 191, 36); c2 = Color.FromArgb(234, 88, 12); }
            else if (running) { c1 = Color.FromArgb(52, 211, 153); c2 = Color.FromArgb(16, 185, 129); }
            else { c1 = CAccent; c2 = CAccent2; }

            // outer soft ring
            using (Pen p = new Pen(Color.FromArgb(hoverBig ? 90 : 55, c1), hoverBig ? 3f : 2f))
                g.DrawEllipse(p, rBig.X - 9, rBig.Y - 9, rBig.Width + 18, rBig.Height + 18);

            Rectangle inner = new Rectangle(rBig.X + 6, rBig.Y + 6, rBig.Width - 12, rBig.Height - 12);
            using (GraphicsPath gp = new GraphicsPath())
            {
                gp.AddEllipse(inner);
                using (PathGradientBrush pb = new PathGradientBrush(gp))
                {
                    pb.CenterPoint = new PointF(inner.X + inner.Width * 0.4f, inner.Y + inner.Height * 0.34f);
                    pb.CenterColor = Color.FromArgb(235, c1);
                    pb.SurroundColors = new Color[] { Color.FromArgb(235, c2) };
                    g.FillPath(pb, gp);
                }
            }
            using (Pen p = new Pen(Color.FromArgb(70, 255, 255, 255), 1.2f))
                g.DrawEllipse(p, inner);

            // icon / label
            Color back = (running || busy) ? Color.FromArgb(10, 18, 24) : Color.FromArgb(6, 16, 22);

            // bolt glyph
            float bx = cx + 1f, by = cy - 30f;
            PointF[] bolt = new PointF[] {
                new PointF(bx + 11f, by - 16f),
                new PointF(bx - 11f, by + 8f),
                new PointF(bx - 1f, by + 8f),
                new PointF(bx - 7f, by + 30f),
                new PointF(bx + 12f, by + 2f),
                new PointF(bx + 1f, by + 2f)
            };
            using (GraphicsPath bp = new GraphicsPath())
            {
                bp.AddPolygon(bolt);
                using (SolidBrush b = new SolidBrush(back)) g.FillPath(b, bp);
            }

            string label = busy ? "优化中" : (running ? "停止加速" : "一键加速");
            using (Font f = new Font("Microsoft YaHei UI", running || busy ? 14f : 15.5f, FontStyle.Bold))
            {
                SizeF sz = g.MeasureString(label, f);
                g.DrawString(label, f, new SolidBrush(back), cx - sz.Width / 2f, cy + 14f);
            }
        }

        private void DrawLaunchButtons(Graphics g)
        {
            string label;
            Color tint;
            if (sel <= 1) { launchKind = 0; label = "启动 Steam"; tint = Color.FromArgb(56, 189, 248); }
            else if (sel == 4) { launchKind = 1; label = "启动 Roblox"; tint = Color.FromArgb(139, 124, 246); }
            else { launchKind = 2; label = "启动 GitHub 网页"; tint = Color.FromArgb(74, 222, 128); }

            float tw;
            using (Font mf = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold)) tw = g.MeasureString(label, mf).Width;
            int w = (int)tw + 58;
            rLaunch = new Rectangle((int)(397 - w / 2f), 358, w, 36);
            DrawLaunchBtn(g, rLaunch, label, tint);

            using (Font f = new Font("Microsoft YaHei UI", 8f))
                g.DrawString("按左侧所选线路显示 · 切换线路即切换启动项", f, new SolidBrush(CSub), rLaunch.Right + 14, 369);
        }

        private void DrawLaunchBtn(Graphics g, Rectangle r, string text, Color tint)
        {
            using (GraphicsPath gp = RoundRect(r, 18))
            using (SolidBrush b = new SolidBrush(Color.FromArgb(hoverLaunch ? 46 : 32, tint))) g.FillPath(b, gp);
            using (Pen p = new Pen(Color.FromArgb(110, tint), 1.2f)) g.DrawPath(p, RoundRect(r, 18));

            using (Font f = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold))
            {
                SizeF sz = g.MeasureString(text, f);
                float tx = r.X + (r.Width - sz.Width) / 2f + 11f;

                // play triangle
                using (GraphicsPath tp = new GraphicsPath())
                {
                    tp.AddPolygon(new PointF[] {
                        new PointF(tx - 26f, r.Y + 11f),
                        new PointF(tx - 14f, r.Y + 18f),
                        new PointF(tx - 26f, r.Y + 25f)
                    });
                    using (SolidBrush b = new SolidBrush(tint)) g.FillPath(b, tp);
                }
                g.DrawString(text, f, new SolidBrush(Color.FromArgb(226, 234, 246)), tx, r.Y + 7);
            }
        }

        private void DrawChecklist(Graphics g)
        {
            int x = 610, y = 191;
            using (Font f = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold))
                g.DrawString("优化项目 · 全局生效", f, new SolidBrush(CText), x, y - 26);

            string[] names = new string[] { "DNS 优选", "TCP 链路调优", "游戏进程提权", "实时延迟监测", "GitHub 域名优选" };
            string[] vals = new string[5];
            bool[] on = new bool[5];

            on[0] = running && dnsUsed.Length > 0;
            vals[0] = on[0] ? (dnsUsed + (dnsMs >= 0 ? " · " + dnsMs + "ms" : "")) : "待启用";
            on[1] = tcpTuned;
            vals[1] = on[1] ? "Nagle 关闭 · RSS 开启" : "待启用";
            on[2] = boostedProcs > 0;
            vals[2] = on[2] ? (boostedProcs.ToString() + " 个进程 → 高优先级") : "待启用";
            on[3] = true;
            vals[3] = running ? "监测中" : "待机";
            on[4] = githubOn;
            vals[4] = on[4] ? ghInfo : "待启用";

            for (int i = 0; i < 5; i++)
            {
                int ry = y + i * 32;
                Color dotc = on[i] ? CGood : Color.FromArgb(80, 88, 104);
                using (SolidBrush b = new SolidBrush(Color.FromArgb(40, dotc))) g.FillEllipse(b, x, ry + 2, 14, 14);
                using (SolidBrush b = new SolidBrush(on[i] ? dotc : Color.FromArgb(60, 68, 82))) g.FillEllipse(b, x + 4, ry + 6, 6, 6);

                using (Font f = new Font("Microsoft YaHei UI", 9.5f))
                    g.DrawString(names[i], f, new SolidBrush(Color.FromArgb(214, 221, 232)), x + 24, ry);
                using (Font f = new Font("Microsoft YaHei UI", 8f))
                    g.DrawString(vals[i], f, new SolidBrush(on[i] ? Color.FromArgb(150, 200, 190) : CSub), x + 24, ry + 17);
            }
        }

        private void DrawChart(Graphics g)
        {
            Rectangle r = new Rectangle(276, 404, 702, 116);
            using (GraphicsPath gp = RoundRect(r, 12))
            using (SolidBrush b = new SolidBrush(CCard)) g.FillPath(b, gp);
            using (Pen p = new Pen(Color.FromArgb(40, 46, 60))) g.DrawPath(p, RoundRect(r, 12));

            using (Font f = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold))
                g.DrawString("实时延迟曲线", f, new SolidBrush(CText), r.X + 16, r.Y + 12);
            string cur = lastPing[sel] <= 0 ? "超时" : lastPing[sel].ToString() + " ms";
            using (Font f = new Font("Consolas", 9.5f, FontStyle.Bold))
            {
                SizeF sz = g.MeasureString(cur, f);
                g.DrawString(cur, f, new SolidBrush(CAccent), r.Right - 16 - sz.Width, r.Y + 11);
            }
            using (Font f = new Font("Microsoft YaHei UI", 8f))
                g.DrawString(targets[sel].Name + " · " + targets[sel].Host, f, new SolidBrush(CSub), r.X + 118, r.Y + 13);

            Rectangle plot = new Rectangle(r.X + 16, r.Y + 38, r.Width - 32, r.Height - 56);
            int max = 120;
            foreach (int v in history) if (v > max) max = v;
            max = (int)((max + 19) / 20) * 20;

            using (Pen p = new Pen(Color.FromArgb(30, 255, 255, 255), 1f))
            {
                for (int i = 0; i <= 3; i++)
                {
                    int yy = plot.Y + plot.Height * i / 3;
                    g.DrawLine(p, plot.X, yy, plot.Right, yy);
                }
            }
            using (Font f = new Font("Consolas", 7.5f))
            {
                for (int i = 0; i <= 3; i++)
                {
                    int yy = plot.Y + plot.Height * i / 3;
                    g.DrawString((max - max * i / 3).ToString(), f, new SolidBrush(Color.FromArgb(80, CSub)), r.X + 2, yy - 6);
                }
            }

            if (history.Count >= 2)
            {
                PointF[] pts = new PointF[history.Count];
                float dx = (float)plot.Width / 119f;
                for (int i = 0; i < history.Count; i++)
                {
                    float v = history[i] < 0 ? max : history[i];
                    float yv = plot.Bottom - (v / (float)max) * plot.Height;
                    pts[i] = new PointF(plot.X + dx * i, yv);
                }
                using (GraphicsPath fill = new GraphicsPath())
                {
                    fill.AddLines(pts);
                    fill.AddLine(pts[pts.Length - 1].X, plot.Bottom, pts[0].X, plot.Bottom);
                    fill.CloseFigure();
                    using (LinearGradientBrush lb = new LinearGradientBrush(plot, Color.FromArgb(90, CAccent), Color.FromArgb(0, CAccent), 90f))
                        g.FillPath(lb, fill);
                }
                using (Pen p = new Pen(CAccent, 1.8f)) g.DrawLines(p, pts);
                PointF last = pts[pts.Length - 1];
                using (SolidBrush b = new SolidBrush(CAccent)) g.FillEllipse(b, last.X - 3.5f, last.Y - 3.5f, 7f, 7f);
            }
            else
            {
                using (Font f = new Font("Microsoft YaHei UI", 8.5f))
                {
                    string t = "正在采集延迟数据…";
                    SizeF sz = g.MeasureString(t, f);
                    g.DrawString(t, f, new SolidBrush(CSub), plot.X + (plot.Width - sz.Width) / 2f, plot.Y + plot.Height / 2f - 8);
                }
            }
        }

        private void DrawLogs(Graphics g)
        {
            Rectangle r = new Rectangle(276, 530, 702, 74);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(20, 23, 30))) g.FillRectangle(b, r);
            using (Pen p = new Pen(Color.FromArgb(33, 38, 50))) g.DrawRectangle(p, r);
            GraphicsState state = g.Save();
            g.SetClip(new Rectangle(r.X + 4, r.Y + 4, r.Width - 8, r.Height - 8));
            using (Font f = new Font("Consolas", 8.5f))
            {
                int start = Math.Max(0, logs.Count - 4);
                int y = r.Y + 10;
                for (int i = start; i < logs.Count; i++)
                {
                    string line = Fit(g, logs[i], f, r.Width - 26);
                    g.DrawString(line, f, new SolidBrush(i == logs.Count - 1 ? Color.FromArgb(190, 200, 214) : Color.FromArgb(110, 120, 138)), r.X + 12, y);
                    y += 16;
                }
            }
            g.Restore(state);
        }

        private string Fit(Graphics g, string s, Font f, float maxW)
        {
            if (g.MeasureString(s, f).Width <= maxW) return s;
            int n = s.Length;
            while (n > 4 && g.MeasureString(s.Substring(0, n) + "…", f).Width > maxW) n--;
            return s.Substring(0, n) + "…";
        }

        private void DrawFooter(Graphics g)
        {
            rGithub = new Rectangle(276, 616, 124, 34);
            rRestore = new Rectangle(408, 616, 118, 34);
            rRescan = new Rectangle(534, 616, 96, 34);
            rAbout = new Rectangle(638, 616, 70, 34);
            if (githubOn) DrawAccentBtn(g, rGithub, "停止 GitHub", CGood);
            else DrawAccentBtn(g, rGithub, "加速 GitHub", Color.FromArgb(139, 124, 246));
            DrawGhostBtn(g, rRestore, "恢复默认网络");
            DrawGhostBtn(g, rRescan, "重新检测");
            DrawGhostBtn(g, rAbout, "说明");

            using (Font f = new Font("Microsoft YaHei UI", 8f))
                g.DrawString("整机全局优化 · 本地链路优化（不含中转节点）· 无账号无广告 · 不收集任何数据", f, new SolidBrush(Color.FromArgb(96, 106, 124)), 276, 662);
        }

        private void DrawAccentBtn(Graphics g, Rectangle r, string text, Color tint)
        {
            using (GraphicsPath gp = RoundRect(r, 18))
            using (SolidBrush b = new SolidBrush(Color.FromArgb(46, tint))) g.FillPath(b, gp);
            using (Pen p = new Pen(Color.FromArgb(130, tint), 1.2f)) g.DrawPath(p, RoundRect(r, 18));
            using (Font f = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold))
            {
                SizeF sz = g.MeasureString(text, f);
                g.DrawString(text, f, new SolidBrush(Color.FromArgb(232, 240, 250)), r.X + (r.Width - sz.Width) / 2f, r.Y + (r.Height - sz.Height) / 2f);
            }
        }

        private void ToggleGithub()
        {
            if (busy) return;
            busy = true;
            Invalidate();
            if (githubOn)
            {
                Log("正在移除 hosts 里的 GitHub 优化段…");
                ThreadPool.QueueUserWorkItem(delegate
                {
                    bool ok = Net.RemoveHostsBlock();
                    Net.FlushCaches();
                    try
                    {
                        BeginInvoke((MethodInvoker)delegate
                        {
                            busy = false;
                            githubOn = false;
                            ghInfo = "";
                            Log(ok ? "已移除 GitHub 优化，hosts 恢复原样" : "移除失败，请手动检查 hosts 文件");
                            Invalidate();
                        });
                    }
                    catch { }
                });
                return;
            }

            Log("开始 GitHub 域名优选（DoH 解析 + 逐个 IP 测速）…");
            ThreadPool.QueueUserWorkItem(delegate { DoGithub(); });
        }

        private void DoGithub()
        {
            try
            {
                Dictionary<string, string> map = new Dictionary<string, string>();
                StringBuilder detail = new StringBuilder();
                int fastest = -1;
                foreach (string host in Net.GhHosts)
                {
                    List<string> cands = Net.GhCandidates(host);
                    if (cands.Count == 0) continue;
                    int ms;
                    string ip = Net.BestIp(host, cands, out ms);
                    if (ip == null) continue;
                    if (map.ContainsKey(host)) continue;
                    map.Add(host, ip);
                    if (fastest < 0 || ms < fastest) fastest = ms;
                }

                if (map.Count == 0)
                {
                    UiLog("GitHub 域名解析全部失败，请检查网络后重试");
                    try { BeginInvoke((MethodInvoker)delegate { busy = false; Invalidate(); }); } catch { }
                    return;
                }

                string err;
                bool ok = Net.WriteHostsBlock(map, out err);
                Net.FlushCaches();
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        busy = false;
                        if (ok)
                        {
                            githubOn = true;
                            ghInfo = map.Count.ToString() + " 个域名已写入 hosts · 最快 " + fastest + "ms";
                            Log("GitHub 加速完成：" + map.Count + " 个域名 → 最快 " + fastest + "ms，hosts 已更新");
                        }
                        else
                        {
                            Log("写入 hosts 失败：" + err + "（需要管理员权限）");
                        }
                        Invalidate();
                    });
                }
                catch { }
            }
            catch (Exception ex)
            {
                UiLog("GitHub 加速失败：" + ex.Message);
                try { BeginInvoke((MethodInvoker)delegate { busy = false; Invalidate(); }); } catch { }
            }
        }

        private void DrawGhostBtn(Graphics g, Rectangle r, string text)
        {
            using (GraphicsPath gp = RoundRect(r, 18))
            using (SolidBrush b = new SolidBrush(CCard)) g.FillPath(b, gp);
            using (Pen p = new Pen(Color.FromArgb(48, 55, 70))) g.DrawPath(p, RoundRect(r, 18));
            using (Font f = new Font("Microsoft YaHei UI", 8.5f))
            {
                SizeF sz = g.MeasureString(text, f);
                g.DrawString(text, f, new SolidBrush(Color.FromArgb(200, 210, 224)), r.X + (r.Width - sz.Width) / 2f, r.Y + (r.Height - sz.Height) / 2f);
            }
        }

        private static GraphicsPath RoundRect(Rectangle r, int rad)
        {
            GraphicsPath p = new GraphicsPath();
            int d = rad * 2;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // ---------- interaction ----------
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Point pt = ToUi(e.Location);
            int oldHover = hoverItem;
            bool oldBig = hoverBig;
            bool oldLaunch = hoverLaunch;
            hoverItem = -1;
            for (int i = 0; i < targets.Length; i++) if (ItemRect(i).Contains(pt)) hoverItem = i;
            hoverBig = rBig.Contains(pt);
            hoverLaunch = rLaunch.Contains(pt);
            Cursor = (hoverBig || hoverLaunch || hoverItem >= 0 || rGithub.Contains(pt) || rRestore.Contains(pt) || rRescan.Contains(pt) || rAbout.Contains(pt) || rMin.Contains(pt) || rClose.Contains(pt)) ? Cursors.Hand : Cursors.Default;
            if (oldHover != hoverItem || oldBig != hoverBig || oldLaunch != hoverLaunch) Invalidate();
        }

        private Point ToUi(Point p)
        {
            if (uiScale <= 0f) return p;
            return new Point((int)Math.Round(p.X / uiScale), (int)Math.Round(p.Y / uiScale));
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Point pt = ToUi(e.Location);
            if (rClose.Contains(pt)) { Close(); return; }
            if (rMin.Contains(pt)) { WindowState = FormWindowState.Minimized; return; }

            if (rBig.Contains(pt) && !busy)
            {
                if (!running) StartAccel();
                else StopAccel();
                return;
            }
            if (rLaunch.Contains(pt))
            {
                if (launchKind == 0) LaunchSteam();
                else if (launchKind == 1) LaunchRoblox();
                else LaunchGithubWeb();
                return;
            }
            if (rGithub.Contains(pt)) { ToggleGithub(); return; }
            if (rRestore.Contains(pt)) { RestoreAll(); return; }
            if (rRescan.Contains(pt)) { RefreshStats(true); return; }
            if (rAbout.Contains(pt)) { ShowAbout(); return; }

            for (int i = 0; i < targets.Length; i++)
            {
                if (ItemRect(i).Contains(pt))
                {
                    sel = i;
                    history.Clear();
                    Log("切换监测线路 → " + targets[i].Name + " (" + targets[i].Host + ")");
                    BeginInvoke((MethodInvoker)delegate { MeasureSelectedQuick(); });
                    Invalidate();
                    return;
                }
            }

            if (pt.Y < 54) DragWindow();
        }

        private static string FindSteamExe()
        {
            List<string> cands = new List<string>();
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey("Software\\Valve\\Steam", false))
                {
                    if (k != null && k.GetValue("SteamPath") != null) cands.Add(Path.Combine(k.GetValue("SteamPath").ToString(), "steam.exe"));
                }
            }
            catch { }
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey("SOFTWARE\\WOW6432Node\\Valve\\Steam", false))
                {
                    if (k != null && k.GetValue("InstallPath") != null) cands.Add(Path.Combine(k.GetValue("InstallPath").ToString(), "steam.exe"));
                }
            }
            catch { }
            cands.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam", "steam.exe"));
            cands.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Steam", "steam.exe"));
            cands.Add("C:\\Steam\\steam.exe");
            cands.Add("D:\\Steam\\steam.exe");
            cands.Add("E:\\Steam\\steam.exe");
            foreach (string c in cands)
            {
                try { if (c != null && File.Exists(c)) return c; }
                catch { }
            }
            return null;
        }

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr h, int cmd);

        private static bool FocusProc(string name)
        {
            try
            {
                Process[] ps = Process.GetProcessesByName(name);
                foreach (Process p in ps)
                {
                    if (p.MainWindowHandle != IntPtr.Zero)
                    {
                        ShowWindow(p.MainWindowHandle, 9);
                        SetForegroundWindow(p.MainWindowHandle);
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private void LaunchGithubWeb()
        {
            try
            {
                Process.Start(new ProcessStartInfo("https://github.com") { UseShellExecute = true });
                Log(githubOn ? "已用默认浏览器打开 GitHub（GitHub 优选已生效）" : "已打开 GitHub 网页（先点「加速 GitHub」浏览更快）");
            }
            catch (Exception ex) { Log("打开 GitHub 网页失败：" + ex.Message); }
        }

        private void LaunchSteam()
        {
            try
            {
                if (FocusProc("steam")) { Log("Steam 已在运行，已切到前台"); return; }
                string exe = FindSteamExe();
                if (exe != null)
                {
                    Process.Start(exe);
                    Log("已启动 Steam：" + exe);
                    return;
                }
                Process.Start("steam://open/main");
                Log("已通过 steam:// 协议唤起 Steam");
            }
            catch (Exception ex)
            {
                Log("启动 Steam 失败：" + ex.Message + "（可手动打开 Steam）");
            }
        }

        private static string FindRobloxExe()
        {
            // 1) 已在运行的客户端所在目录
            try
            {
                foreach (Process p in Process.GetProcessesByName("RobloxPlayerBeta"))
                {
                    try
                    {
                        string dir = Path.GetDirectoryName(p.MainModule.FileName);
                        if (Directory.Exists(dir))
                        {
                            string l = Path.Combine(dir, "RobloxPlayerLauncher.exe");
                            if (File.Exists(l)) return l;
                            string exe = Path.Combine(dir, "RobloxPlayerBeta.exe");
                            if (File.Exists(exe)) return exe;
                        }
                    }
                    catch { }
                }
            }
            catch { }

            // 2) 常见安装目录下取最新版本
            List<string> roots = new List<string>();
            roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "Versions"));
            roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Roblox", "Versions"));
            roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Roblox", "Versions"));

            string best = null;
            DateTime newest = DateTime.MinValue;
            foreach (string root in roots)
            {
                try
                {
                    if (!Directory.Exists(root)) continue;
                    foreach (string dir in Directory.GetDirectories(root))
                    {
                        foreach (string name in new string[] { "RobloxPlayerLauncher.exe", "RobloxPlayerBeta.exe" })
                        {
                            string f = Path.Combine(dir, name);
                            if (!File.Exists(f)) continue;
                            DateTime t = File.GetLastWriteTime(f);
                            if (t > newest) { newest = t; best = f; }
                        }
                    }
                }
                catch { }
            }
            return best;
        }

        private void LaunchRoblox()
        {
            try
            {
                if (FocusProc("RobloxPlayerBeta")) { Log("Roblox 已在运行，已切到前台"); return; }

                string exe = FindRobloxExe();
                if (exe != null)
                {
                    Process.Start(exe);
                    Log("已启动 Roblox：" + exe);
                    return;
                }
                try
                {
                    Process.Start("roblox://");
                    Log("已通过 roblox:// 协议唤起 Roblox");
                    return;
                }
                catch { }
                Process.Start("https://www.roblox.com/download");
                Log("未找到 Roblox 客户端，已打开官网下载页");
            }
            catch (Exception ex)
            {
                Log("启动 Roblox 失败：" + ex.Message);
            }
        }

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();
        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

        private void DragWindow()
        {
            try { ReleaseCapture(); SendMessage(Handle, 0xA1, 0x2, 0); } catch { }
        }

        private void ShowAbout()
        {
            MessageBox.Show(this,
                "请大佬加强我的加速器  v1.0（免登录 · 永久免费 · 开源）\r\n\r\n" +
                "它做的是“本地链路优化”，具体包括：\r\n" +
                "1. 优选最快的公共 DNS 并写入网卡（可一键恢复）\r\n" +
                "2. 关闭 Nagle 合包、开启 RSS，降低小包发送延迟\r\n" +
                "3. 清理 DNS / ARP 缓存，重新解析游戏域名\r\n" +
                "4. 给 Steam / Roblox 进程提升优先级\r\n" +
                "5. 实时监测 Steam、Roblox、GitHub 线路延迟\r\n" +
                "6. GitHub 域名优选：DoH 解析官方真实 IP，逐个测速后写 hosts（raw、codeload、assets 都能快很多）\r\n\r\n" +
                "说明：雷神一类商业加速器真正的加速靠的是它们自营的中转节点与专线，" +
                "这部分必须有服务器和带宽成本，任何单机软件都无法凭空提供。" +
                "所以本工具只能优化你本机到运营商这一段，不会伪造加速效果。\r\n\r\n" +
                "· 加速是对整机生效的（DNS / TCP / 进程优先级），左侧列表只是切换测速目标。\r\n" +
                "· 关闭窗口即退出程序，并自动撤销进程优先级与 TCP 调优。\r\n" +
                "· 想完全还原网络：点“恢复默认网络”。",
                "关于 请大佬加强我的加速器", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void Log(string s)
        {
            string line = DateTime.Now.ToString("HH:mm:ss") + "  " + s;
            logs.Add(line);
            if (logs.Count > 200) logs.RemoveAt(0);
            Invalidate(new Rectangle(276, 520, 702, 100));
        }

        private void RefreshStats(bool log)
        {
            if (busy) return;
            if (log) Log("开始检测 Steam / Roblox 线路延迟…");
            ThreadPool.QueueUserWorkItem(delegate
            {
                int[] res = new int[targets.Length];
                for (int i = 0; i < targets.Length; i++) res[i] = Net.Measure(targets[i]);
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        lastPing = res;
                        directAll = res;
                        directPing = res[sel];
                        if (!running) boostedPing = -1;
                        if (log) Log("延迟检测完成：" + Fmt(res));
                        history.Add(res[sel]);
                        if (history.Count > 120) history.RemoveAt(0);
                        Invalidate();
                    });
                }
                catch { }
            });
        }

        private void MeasureSelectedQuick()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                int ms = Net.Measure(targets[sel]);
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        lastPing[sel] = ms;
                        if (history.Count < 120) history.Add(ms);
                        Invalidate();
                    });
                }
                catch { }
            });
        }

        private string Fmt(int[] res)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < res.Length; i++)
            {
                sb.Append(targets[i].Name + " " + (res[i] < 0 ? "超时" : res[i] + "ms"));
                if (i < res.Length - 1) sb.Append(" / ");
            }
            return sb.ToString();
        }

        private void MonitorTick()
        {
            if (monBusy || busy) return;
            monBusy = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                int ms = Net.Measure(targets[sel]);
                bool isRunning = running;
                int procs = Net.GameProcs().Count;
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        monBusy = false;
                        lastPing[sel] = ms;
                        if (isRunning && boostedPing <= 0) boostedPing = ms;
                        if (!isRunning && directPing <= 0) directPing = ms;
                        history.Add(ms);
                        if (history.Count > 120) history.RemoveAt(0);
                        if (boostedProcs != procs && isRunning) boostedProcs = procs;
                        Invalidate();
                    });
                }
                catch { monBusy = false; }
            });
        }

        // ---------- 加速 ----------
        private void StartAccel()
        {
            busy = true;
            Log("开始加速：" + targets[sel].Name);
            Invalidate();
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { DoStart(); }
                catch (Exception ex) { UiLog("加速失败：" + ex.Message); }
                finally
                {
                    try { BeginInvoke((MethodInvoker)delegate { busy = false; Invalidate(); }); } catch { }
                }
            });
        }

        private void UiLog(string s)
        {
            try { BeginInvoke((MethodInvoker)delegate { Log(s); }); } catch { }
        }

        private void DoStart()
        {
            List<NicInfo> nics = Net.ActiveNics();
            if (nics.Count == 0) { UiLog("未找到已联网的网卡，请检查网络"); return; }
            Net.SaveBackup(nics);
            UiLog("已备份原网络设置（" + nics.Count + " 块网卡），可随时恢复");

            // 1 缓存清理
            Net.FlushCaches();
            UiLog("已清理 DNS 缓存与 ARP 缓存");

            // 2 DNS 测速
            int best = -1; int bestMs = int.MaxValue; int secondBest = -1; int secondMs = int.MaxValue;
            StringBuilder probe = new StringBuilder();
            for (int i = 0; i < DnsList.Length; i++)
            {
                int a = Net.DnsMs(DnsList[i], "store.steampowered.com", 900);
                int b = Net.DnsMs(DnsList[i], "www.roblox.com", 900);
                int v;
                if (a < 0 && b < 0) v = -1;
                else if (a < 0) v = b;
                else if (b < 0) v = a;
                else v = (a + b) / 2;
                if (v >= 0) probe.Append(DnsName[i] + " " + v + "ms  ");
                if (v >= 0 && v < bestMs) { secondBest = best; secondMs = bestMs; best = i; bestMs = v; }
                else if (v >= 0 && v < secondMs) { secondBest = i; secondMs = v; }
            }
            UiLog("DNS 测速：" + probe.ToString().Trim());

            if (best >= 0)
            {
                string[] servers = secondBest >= 0 ? new string[] { DnsList[best], DnsList[secondBest] } : new string[] { DnsList[best] };
                foreach (NicInfo n in nics) Net.SetDns(n.Name, servers);
                dnsUsed = DnsList[best] + " · " + DnsName[best];
                dnsMs = bestMs;
                UiLog("DNS 已切换为 " + string.Join(" + ", servers) + "（" + bestMs + "ms）");
                Net.FlushCaches();
            }
            else UiLog("DNS 测速全部超时，保留当前 DNS");

            // 3 TCP 调优
            Net.TcpGlobal(true);
            tcpTuned = Net.TcpTweaks(nics, true);
            UiLog(tcpTuned ? "TCP 调优完成：关闭 Nagle 合包 / 开启 RSS / 关闭启发式" : "TCP 注册表调优失败（需要管理员权限）");

            // 4 进程提权
            boostedProcs = Net.BoostProcs(true);
            if (boostedProcs > 0) UiLog("已提升 " + boostedProcs + " 个 Steam/Roblox 进程优先级");
            else UiLog("暂无 Steam / Roblox 进程运行，启动游戏后再点一次可提权");

            // 5 复测
            Thread.Sleep(400);
            int[] after = new int[targets.Length];
            for (int i = 0; i < targets.Length; i++) after[i] = Net.Measure(targets[i]);
            int bv = after[sel];

            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    lastPing = after;
                    boostedPing = bv;
                    running = true;
                    busy = false;
                    startAt = DateTime.Now;
                    history.Clear();
                    Log("加速完成：" + Fmt(after));
                    Invalidate();
                });
            }
            catch { }
        }

        private void StopAccel()
        {
            busy = true;
            Invalidate();
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    Net.FlushCaches();
                    UiLog("已停止加速 · 缓存已清理");
                }
                catch { }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        running = false;
                        busy = false;
                        boostedProcs = 0;
                        Log("加速已停止（网络设置保留，点“恢复默认网络”可还原 DNS）");
                        Invalidate();
                    });
                }
                catch { }
            });
        }

        private void RestoreAll()
        {
            busy = true;
            Invalidate();
            ThreadPool.QueueUserWorkItem(delegate
            {
                bool ok = Net.RestoreBackup();
                bool ghRemoved = Net.RemoveHostsBlock();
                List<NicInfo> nics = Net.ActiveNics();
                Net.TcpTweaks(nics, false);
                Net.TcpGlobal(false);
                Net.BoostProcs(false);
                Net.FlushCaches();
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        busy = false;
                        running = false;
                        tcpTuned = false;
                        boostedProcs = 0;
                        dnsUsed = "";
                        dnsMs = -1;
                        boostedPing = -1;
                        githubOn = false;
                        ghInfo = "";
                        history.Clear();
                        if (ok) Log("已恢复默认网络：DNS 回到自动/原值，TCP 调优撤销，hosts 里的 GitHub 段已移除");
                        else Log("已撤销 TCP 调优、进程优先级与 GitHub hosts（原 DNS 备份未找到）");
                        Invalidate();
                    });
                }
                catch { }
            });
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            try
            {
                if (running)
                {
                    Net.TcpTweaks(Net.ActiveNics(), false);
                    Net.BoostProcs(false);
                }
            }
            catch { }
            base.OnFormClosing(e);
        }
    }
}
