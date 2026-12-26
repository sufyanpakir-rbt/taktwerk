using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace Taktwerk.Tests
{
    /// <summary>Windows in memory. Counts every write access.</summary>
    class FakeSystem : ISystem, IRegistry, IServiceControl, ICommandRunner
    {
        public Dictionary<string, Dictionary<string, string>> Keys = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, ServiceState> Svc = new Dictionary<string, ServiceState>();
        public string Plan = "381b4222-f694-41f0-9685-ff5bb260df2e";
        public bool HasHigh = true;
        public Dictionary<string, int> Ac = new Dictionary<string, int>();
        public int Writes, FailAtWrite = -1;
        public string[] Ethernet = { "{11111111-2222-3333-4444-555555555555}" };
        public int BuildNo = 26300;
        public bool Admin = true;
        public List<string> Executed = new List<string>();

        public IRegistry Registry { get { return this; } }
        public IServiceControl Services { get { return this; } }
        public ICommandRunner Commands { get { return this; } }
        public int Build { get { return BuildNo; } }
        public bool IsAdmin { get { return Admin; } }
        public bool ReadOnly { get { return false; } }
        public string[] EthernetIds() { return Ethernet; }
        public string[] TempFolders() { return new string[0]; }
        public string[] Online = { "{11111111-2222-3333-4444-555555555555}" };
        public string[] OnlineIds() { return Online; }
        public int AdapterIndex(string id, bool v6) { return Online.Concat(Ethernet).Any(x => string.Equals(x, id, StringComparison.OrdinalIgnoreCase)) ? 7 : 0; }
        public string[] DnsServers() { return new string[0]; }
        const string Card = @"\Parameters\Interfaces\{11111111-2222-3333-4444-555555555555}";

        void Netsh(string a)
        {
            var m = System.Text.RegularExpressions.Regex.Match(a, @"^interface (ipv4|ipv6) (set|add) dnsservers name=7 (?:source=(dhcp|static))?(?: ?address=(\S+))?");
            if (!m.Success) throw new NotSupportedException(a);
            string path = @"SYSTEM\CurrentControlSet\Services\" + (m.Groups[1].Value == "ipv6" ? "Tcpip6" : "Tcpip") + Card;
            string old = Read("HKLM", path, "NameServer");
            Set("HKLM", path, "NameServer", m.Groups[2].Value == "add" ? old + "," + m.Groups[4].Value : "SZ:" + m.Groups[4].Value);
        }

        void Touch() { Writes++; if (Writes == FailAtWrite) throw new InvalidOperationException("Deliberate failure"); }

        public string Read(string h, string p, string n)
        {
            Dictionary<string, string> k; string v;
            if (!Keys.TryGetValue(h + "\\" + p, out k)) return Reg.NoKey;
            return k.TryGetValue(n, out v) ? v : Reg.Absent;
        }
        public void Set(string h, string p, string n, string v)
        {
            if (!Keys.ContainsKey(h + "\\" + p)) Keys[h + "\\" + p] = new Dictionary<string, string>();
            if (n != null) Keys[h + "\\" + p][n] = v;
        }
        /// <summary>Key that Windows protects: creating it works, writing or deleting values does not.</summary>
        public string Protected;
        /// <summary>Key where Windows silently discards writes.</summary>
        public string Ignored;

        public void Write(string h, string p, string n, string v)
        {
            Touch();
            if (Protected != null && p.Contains(Protected)) { Set(h, p, null, null); throw new UnauthorizedAccessException("Zugriff verweigert"); }
            if (Ignored != null && p.Contains(Ignored)) return;
            Set(h, p, n, v);
        }
        public void Delete(string h, string p, string n, bool r)
        {
            Touch();
            if (Protected != null && p.Contains(Protected)) throw new UnauthorizedAccessException("Zugriff verweigert");
            Dictionary<string, string> k;
            if (!Keys.TryGetValue(h + "\\" + p, out k)) return;
            k.Remove(n);
            if (r && k.Count == 0) Keys.Remove(h + "\\" + p);
        }
        public string[] ValueNames(string h, string p) { return Keys.ContainsKey(h + "\\" + p) ? Keys[h + "\\" + p].Keys.ToArray() : new string[0]; }
        public string[] SubKeys(string h, string p)
        {
            string pre = h + "\\" + p + "\\";
            return Keys.Keys.Where(k => k.StartsWith(pre, StringComparison.OrdinalIgnoreCase)).Select(k => k.Substring(pre.Length).Split('\\')[0]).Distinct().ToArray();
        }

        public ServiceState Read(string n)
        {
            ServiceState s;
            return Svc.TryGetValue(n, out s) ? new ServiceState { Start = s.Start, Delayed = s.Delayed, Running = s.Running } : null;
        }
        public void Configure(string n, int s, bool d) { Touch(); Svc[n].Start = s; Svc[n].Delayed = d; }
        public void Stop(string n) { Touch(); Svc[n].Running = false; }
        public void Start(string n) { Touch(); Svc[n].Running = true; }

        public string Query(string e, string a)
        {
            if (a == "/getactivescheme") return "GUID of the power scheme: " + Plan + "  (Test) *";
            if (a == "/list") return "381b4222-f694-41f0-9685-ff5bb260df2e" + (HasHigh ? "\r\n8C5E7FDA-e8bf-4a96-9a85-a6e23a8c635c" : "");
            string[] p = a.Split(' ');
            int v;
            if (p[0] == "/qh") return Ac.TryGetValue(p[1] + p[3], out v)
                ? "Index of the possible setting: 001\r\nAC: 0x" + v.ToString("x8") + "\r\nDC: 0x00000001\r\n" : "Error";
            throw new NotSupportedException(a);
        }
        public int Execute(string e, string a)
        {
            Touch(); Executed.Add(e + " " + a);
            if (e == "netsh.exe" && a.Contains("dnsservers")) Netsh(a);
            string[] p = a.Split(' ');
            if (p[0] == "/setactive") Plan = p[1];
            if (p[0] == "/setacvalueindex") Ac[p[1] + p[3]] = int.Parse(p[4]);
            return 0;
        }
        public void ExecuteVisible(string e, string a) { Touch(); Executed.Add(e + " " + a); }

        public string Dump()
        {
            var b = new StringBuilder();
            foreach (var k in Keys.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
            {
                b.AppendLine(k.Key.ToLowerInvariant());
                foreach (var v in k.Value.OrderBy(x => x.Key)) b.AppendLine("  " + v.Key + "=" + v.Value);
            }
            foreach (var s in Svc.OrderBy(x => x.Key)) b.AppendLine(s.Key + " " + s.Value.Start + s.Value.Delayed + s.Value.Running);
            foreach (var a in Ac.OrderBy(x => x.Key)) b.AppendLine(a.Key + "=" + a.Value);
            return b.Append(Plan).ToString();
        }

        /// <summary>variant 0: empty system, 1: typical values, 2: unusual values</summary>
        public static FakeSystem Create(int variant)
        {
            var f = new FakeSystem();
            foreach (string n in new[] { "DiagTrack", "Fax", "MapsBroker", "WMPNetworkSvc", "Spooler", "RemoteRegistry", "TermService", "UmRdpService", "SessionEnv", "bthserv", "BTAGService", "BthAvctpSvc", "WlanSvc" })
                f.Svc[n] = new ServiceState { Start = variant == 2 ? 3 : 2, Delayed = variant == 1, Running = variant != 2 };
            foreach (string id in new[] { "48e6b7a6-50f5-4782-a5d4-53bb8f07e226", "ee12f906-d277-404b-b6da-e5fa1a576df5" })
            {
                f.Ac[f.Plan + id] = variant == 2 ? 2 : 1;
                f.Ac[Power.High + id] = 1;
            }
            f.Set("HKLM", @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\{11111111-2222-3333-4444-555555555555}", null, null);
            f.Set("HKLM", @"SYSTEM\CurrentControlSet\Services\Tcpip" + Card, "NameServer", variant == 2 ? "SZ:192.168.1.5" : "SZ:");
            f.Set("HKLM", @"SYSTEM\CurrentControlSet\Services\Tcpip6" + Card, "NameServer", variant == 2 ? "SZ:fd00::5,fd00::6" : "SZ:");
            // Several functions use this key. It exists on every Windows.
            f.Set("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", null, null);
            if (variant == 0) return f;
            foreach (var op in Catalog.All().Where(t => t.Operations != null).SelectMany(t => t.Operations(f)).OfType<RegistryOp>())
            {
                int cut = op.HivePath.IndexOf('\\');
                string name = op.Key.Split('|')[2];
                f.Set(op.HivePath.Substring(0, cut), op.HivePath.Substring(cut + 1), name,
                      op is RegistryTokenOp ? (variant == 1 ? "SZ:Other=7;" : "SZ:VRROptimizeEnable=0;Other=7;SwapEffectUpgradeEnable=0;")
                                            : variant == 1 ? "DWORD:77" : "SZ:own value; with | character");
            }
            return f;
        }
    }

    static class Program
    {
        static int _ok, _bad;
        static string _root;

        static void Check(bool cond, string what)
        {
            if (cond) { _ok++; return; }
            _bad++;
            Console.WriteLine("FAILED  " + what);
        }

        static string Folder() { string d = Path.Combine(_root, Guid.NewGuid().ToString("N")); Directory.CreateDirectory(d); return d; }
        static Engine New(FakeSystem f, string folder = null) { return new Engine(f, new Journal(folder ?? Folder())); }
        static Tweak T(string id) { return Catalog.ById(id); }

        static void CatalogRules()
        {
            var all = Catalog.All();
            Check(all.Select(t => t.Id).Distinct().Count() == all.Count, "ids are unique");
            foreach (var t in all)
            {
                Check(!string.IsNullOrEmpty(t.Name) && !string.IsNullOrEmpty(t.Description), t.Id + ": name and description");
                Check((t.Action == null) != (t.Operations == null), t.Id + ": either action or setting");
                Check(t.Risk == Risk.Low || !string.IsNullOrEmpty(t.Note), t.Id + ": risk is explained");
            }
            string[] forbidden = { "enablelua", "featuresettingsoverride", "wuauserv", "windefend", "windows defender", "mitigation", "windowsupdate\\au", "bfe", "mpssvc" };
            foreach (var t in all.Where(x => x.Operations != null))
                foreach (var op in t.Operations(FakeSystem.Create(0)))
                {
                    Check(!forbidden.Any(b => op.Key.ToLowerInvariant().Contains(b)), t.Id + ": no protective function as target");
                    bool machine = op.Key.StartsWith("reg|HKLM") || op.Key.StartsWith("svc|") || op.Key.StartsWith("dns|") || op.Key.Contains(@"HKCU\Software\Policies");
                    Check(!machine || t.Admin, t.Id + ": admin rights are declared");
                }
        }

        static void TestModeNeverWrites()
        {
            for (int v = 0; v < 3; v++)
                foreach (var t in Catalog.All())
                {
                    var f = FakeSystem.Create(v);
                    string before = f.Dump();
                    var e = New(f);
                    var r = e.Apply(t, true);
                    Check(f.Writes == 0 && f.Dump() == before, t.Id + "/" + v + ": test mode does not write");
                    Check(e.Journal.All.Count == 0, t.Id + "/" + v + ": test mode leaves the journal empty");
                    Check(r.Ok && r.Test, t.Id + "/" + v + ": preview succeeds: " + r.Message);
                }
            var ro = new ReadOnlySystem(FakeSystem.Create(1));
            foreach (var a in new Action[] { () => ro.Registry.Write("HKCU", "x", "y", "DWORD:1"), () => ro.Registry.Delete("HKCU", "x", "y", true),
                () => ro.Services.Configure("Fax", 4, false), () => ro.Services.Stop("Fax"), () => ro.Services.Start("Fax"),
                () => ro.Commands.Execute("sc.exe", ""), () => ro.Commands.ExecuteVisible("sfc.exe", ""), () => new TempCleaner().Run(ro) })
            {
                bool blocked = false;
                try { a(); } catch (WriteBlockedException) { blocked = true; }
                Check(blocked, "read-only system blocks every write path");
            }
        }

        static void ApplyAndRevertIsExact()
        {
            for (int v = 0; v < 3; v++)
                foreach (var t in Catalog.All().Where(x => x.Operations != null))
                {
                    var f = FakeSystem.Create(v);
                    string before = f.Dump(), folder = Folder(), id = t.Id + "/" + v;
                    var e = New(f, folder);
                    var a = e.Apply(t, false);
                    Check(a.Ok, id + ": apply: " + a.Message);
                    Check(e.Status(t).State == State.On, id + ": active afterwards");
                    Check(e.Status(t).HasBackup, id + ": old values backed up");
                    e.Apply(t, false);
                    // Simulate restarting the app
                    var e2 = New(f, folder);
                    string mid = f.Dump(); int w = f.Writes;
                    e2.Revert(t, true);
                    Check(f.Writes == w && f.Dump() == mid, id + ": revert preview does not write");
                    var r = e2.Revert(t, false);
                    Check(r.Ok, id + ": revert: " + r.Message);
                    Check(f.Dump() == before, id + ": state exactly as before");
                    Check(e2.Journal.All.Count == 0, id + ": journal empty afterwards");
                }
        }

        static void AllTogether()
        {
            for (int v = 0; v < 6; v++)
            {
                var f = FakeSystem.Create(v % 3);
                string before = f.Dump();
                var e = New(f);
                var all = Catalog.All().Where(x => x.Operations != null).GroupBy(x => x.BackupId).Select(g => g.First()).ToList();
                if (v >= 3) all.Reverse();
                foreach (var t in all) e.Apply(t, false);
                foreach (var t in all) Check(e.Status(t).State == State.On, "all/" + v + ": no function reverts another: " + t.Id);
                foreach (var entry in e.Journal.All) Check(e.Revert(T(entry.TweakId), false).Ok, "all/" + v + ": " + entry.TweakId);
                Check(f.Dump() == before, "all/" + v + ": all applied and reverted in the same order is exact");
            }
        }

        static void FailureRollsBack()
        {
            foreach (string id in new[] { "effekte", "werbung", "remote", "diagnose", "spielprio" })
                for (int at = 1; at <= 4; at++)
                {
                    var f = FakeSystem.Create(1);
                    string before = f.Dump();
                    var e = New(f);
                    f.FailAtWrite = at;
                    var r = e.Apply(T(id), false);
                    // An error while stopping a service is allowed, then the change applies after the restart
                    if (r.Ok) { Check(e.Status(T(id)).State == State.On, id + "@" + at + ": active despite stop error"); continue; }
                    Check(f.Dump() == before, id + "@" + at + ": error reverts everything");
                    Check(e.Journal.All.Count == 0, id + "@" + at + ": no leftover in the journal");
                }
        }

        static void Guards()
        {
            var f = FakeSystem.Create(1); f.Admin = false;
            Check(!New(f).Apply(T("widgets"), false).Ok && f.Writes == 0, "no system change without admin rights");
            Check(New(f).Apply(T("widgets"), true).Ok, "preview works without admin rights");
            f = FakeSystem.Create(1); f.BuildNo = 19045;
            Check(!New(f).Apply(T("widgets"), false).Ok && f.Writes == 0, "Windows 10 does not get a Windows 11 function");
            f = FakeSystem.Create(1); f.Ethernet = new string[0];
            Check(!New(f).Apply(T("wlan"), false).Ok && f.Writes == 0, "Wi-Fi stays on if no cable is plugged in");
            Check(!New(f).Apply(T("nagle"), false).Ok && f.Writes == 0, "Nagle only with a cable");
            f = FakeSystem.Create(1); f.HasHigh = false;
            Check(New(f).Status(T("energieplan")).State == State.Unavailable, "missing power plan is detected");
            f = FakeSystem.Create(1); f.Svc.Remove("Spooler");
            Check(New(f).Status(T("drucker")).State == State.Unavailable, "missing service is detected");
            f = FakeSystem.Create(1); f.Set("HKCU", @"Software\Microsoft\GameBar", "AutoGameModeEnabled", Reg.Unknown);
            Check(!New(f).Apply(T("spielmodus"), false).Ok && f.Writes == 0, "unknown value type is not overwritten");
            f = FakeSystem.Create(1); f.Set("HKCU", @"Software\Microsoft\GameBar", "AutoGameModeEnabled", "DWORD:1");
            var e = New(f);
            Check(e.Apply(T("spielmodus"), false).Ok && f.Writes == 0 && e.Journal.All.Count == 0, "already set: do nothing");
            Check(!New(f).Revert(T("spielmodus"), false).Ok, "no revert without a backup");
        }

        static void NagleSurvivesUnplug()
        {
            var f = FakeSystem.Create(0);
            string before = f.Dump();
            var e = New(f);
            Check(e.Apply(T("nagle"), false).Ok, "apply Nagle");
            f.Ethernet = new string[0];
            Check(e.Revert(T("nagle"), false).Ok && f.Dump() == before, "Nagle can also be reverted without a cable");
        }

        static void PowerSettingKeepsItsPlan()
        {
            var f = FakeSystem.Create(1);
            foreach (string id in new[] { "48e6b7a6-50f5-4782-a5d4-53bb8f07e226", "ee12f906-d277-404b-b6da-e5fa1a576df5" }) f.Ac[Power.High + id] = 1;
            string before = f.Dump();
            var e = New(f);
            e.Apply(T("usb"), false);
            e.Apply(T("energieplan"), false);
            e.Revert(T("usb"), false);
            Check(f.Plan == Power.High, "reverting the USB setting does not switch the plan");
            e.Revert(T("energieplan"), false);
            Check(f.Dump() == before, "USB and power plan together exactly back");
        }

        static void StartupAndApps()
        {
            var f = FakeSystem.Create(0);
            f.Set("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Run", "My|Program", "SZ:C:\\x.exe");
            f.Set("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", "Other", "BINARY:020000000000000000000000");
            string before = f.Dump(), folder = Folder();
            var item = Catalog.StartupItems(f).Single();
            var e = New(f, folder);
            Check(e.Status(item).State == State.Off, "startup entry is enabled");
            Check(e.Apply(item, false).Ok && e.Status(item).State == State.On, "turn off startup entry");
            Check(f.Read("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Run", "My|Program") == "SZ:C:\\x.exe", "entry itself is kept");
            var again = Catalog.ById(New(f, folder).Journal.All[0].TweakId);
            Check(again != null && New(f, folder).Revert(again, false).Ok && f.Dump() == before, "startup exactly back after app restart");
            Check(Catalog.ById("autostart|bad|x") == null && Catalog.ById("reg|HKLM|x") == null, "foreign ids are not accepted");

            f.Set("HKCU", @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages\Microsoft.BingNews_4.1_x64__8wekyb3d8bbwe", null, null);
            var apps = Catalog.InstalledApps(f);
            Check(apps.Count == 1 && apps[0].Name == "News", "only installed apps appear");
            New(f).Apply(apps[0], true);
            Check(f.Executed.Count == 0, "app preview removes nothing");
        }

        static void DnsChoice()
        {
            for (int v = 0; v < 3; v++)
            {
                var f = FakeSystem.Create(v);
                string before = f.Dump(), folder = Folder();
                var e = New(f, folder);
                Check(e.Apply(T("dns-cloudflare"), false).Ok && e.Apply(T("dns-quad9"), false).Ok, "switch DNS");
                Check(e.Status(T("dns-quad9")).State == State.On && e.Status(T("dns-quad9")).HasBackup, "new choice is active");
                Check(e.Status(T("dns-cloudflare")).State == State.Off && !e.Status(T("dns-cloudflare")).HasBackup, "old choice is off");
                Check(e.Journal.All.Count == 1 && e.Journal.All[0].Name == "DNS via Quad9", "one shared backup");
                string mid = f.Dump();
                for (int at = 1; at <= 4; at++)
                {
                    f.FailAtWrite = f.Writes + at;
                    Check(!e.Apply(T("dns-google"), false).Ok && f.Dump() == mid && e.Journal.All[0].Name == "DNS via Quad9", "an error during the switch leaves the old choice in place, step " + at);
                }
                f.FailAtWrite = -1;
                var e2 = New(f, folder);
                Check(e2.Revert(Catalog.ById(e2.Journal.All[0].TweakId), false).Ok && f.Dump() == before, "DNS exactly back after app restart, start " + v);
            }
            var g = FakeSystem.Create(1); g.Online = new string[0]; g.Ethernet = new string[0];
            Check(!New(g).Apply(T("dns-google"), false).Ok && g.Writes == 0, "no DNS change without a connection");
            var op = new DnsOp("{11111111-2222-3333-4444-555555555555}", false, "1.1.1.1");
            foreach (string bad in new[] { "1.1.1.1 & calc", "1.1.1.1,", "::1", "x", "1" }) Check(!op.CanRestore(bad), "invalid address is rejected: " + bad);
            Check(op.CanRestore("") && op.CanRestore("192.168.1.5,10.0.0.1"), "valid addresses");
        }

        static void ProtectedByWindows()
        {
            var f = FakeSystem.Create(0); f.Protected = @"Microsoft\Dsh";
            string folder = Folder();
            var e = New(f, folder);
            var r = e.Apply(T("widgets"), false);
            Check(!r.Ok && e.Journal.All.Count == 0, "protected value: no wrong entry in the journal: " + r.Message);

            // Leftover from version 0.3: entry is in the journal although nothing was changed.
            File.WriteAllText(Path.Combine(folder, "journal.json"), "[{\"TweakId\":\"widgets\",\"Name\":\"Turn off widgets\",\"AppliedAt\":\"\",\"Values\":[{\"Key\":"
                + new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(T("widgets").Operations(f)[0].Key) + ",\"State\":\"" + Reg.NoKey + "\"}]}]");
            e = New(f, folder);
            Check(e.Journal.All.Count == 1 && e.Revert(T("widgets"), false).Ok && e.Journal.All.Count == 0, "old leftover can be reverted");

            f = FakeSystem.Create(0); f.Ignored = @"Microsoft\Dsh";
            e = New(f);
            Check(!e.Apply(T("widgets"), false).Ok && e.Journal.All.Count == 0, "silently discarded value is reported as an error");

            f = FakeSystem.Create(0); f.Set("HKLM", @"SYSTEM\CurrentControlSet\Services\UCPD", "Start", "DWORD:1");
            Check(New(f).Status(T("widgets")).State == State.Unavailable, "with the protection driver the function is blocked");
            f.Set("HKLM", @"SYSTEM\CurrentControlSet\Services\UCPD", "Start", "DWORD:4");
            Check(New(f).Status(T("widgets")).State == State.Off, "without the protection driver it is available");
        }

        static void Games()
        {
            foreach (string bad in new[] { @"C:\Windows\System32\lsass.exe", @"D:\game.txt", "", "a|b.exe", ".exe", @"D:\x\" }) Check(Catalog.Game(bad) == null, "not a game: " + bad);
            var f = FakeSystem.Create(1);
            string before = f.Dump(), folder = Folder();
            var t = Catalog.Game(@"D:\Games\My Game.exe");
            Check(New(f, folder).Apply(t, true).Ok && f.Writes == 0, "game: preview does not write");
            Check(New(f, folder).Apply(t, false).Ok, "game: apply");
            Check(f.Read("HKLM", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\My Game.exe\PerfOptions", "CpuPriorityClass") == "DWORD:3", "game: value is correct");
            var e = New(f, folder);
            Check(e.Revert(Catalog.ById(e.Journal.All[0].TweakId), false).Ok && f.Dump() == before, "game: exactly back");
        }

        static void DnsTiming()
        {
            using (var server = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0)))
            {
                int port = ((System.Net.IPEndPoint)server.Client.LocalEndPoint).Port;
                server.Client.ReceiveTimeout = 2000;
                var answer = System.Threading.Tasks.Task.Run(() =>
                {
                    for (int i = 0; i < 8; i++)
                    {
                        var from = new System.Net.IPEndPoint(System.Net.IPAddress.Any, 0);
                        byte[] q = server.Receive(ref from);
                        System.Threading.Thread.Sleep(10);
                        byte[] wrong = (byte[])q.Clone(); wrong[0] ^= 1; wrong[2] |= 0x80;
                        server.Send(wrong, wrong.Length, from);   // a foreign answer must be ignored
                        q[2] |= 0x80;
                        server.Send(q, q.Length, from);
                    }
                });
                double? ms = DnsProbe.Measure("127.0.0.1", port);
                Check(ms != null && ms >= 9 && ms < 60, "DNS timing returns the real time: " + ms);
                answer.Wait();
                Check(DnsProbe.Measure("127.0.0.1", port, 8, 100) == null, "no measurement without a response");
            }
        }

        static void JournalFile()
        {
            string d = Folder();
            File.WriteAllText(Path.Combine(d, "journal.json"), "{broken");
            var j = new Journal(d);
            Check(j.Warning != null && j.All.Count == 0 && Directory.GetFiles(d, "journal.defekt-*").Length == 1, "damaged journal is set aside and reported");
            d = Folder();
            File.WriteAllText(Path.Combine(d, "journal.json"), "[{\"TweakId\":\"drucker\",\"Name\":\"x\",\"Values\":[{\"Key\":\"svc|Spooler\",\"State\":\"2;0;1 & calc\"},{\"Key\":\"svc|WinDefend\",\"State\":\"4;0;0\"}]}]");
            var f = FakeSystem.Create(1);
            var r = New(f, d).Revert(T("drucker"), false);
            Check(!r.Ok && f.Writes == 0, "tampered values and foreign targets are rejected");
        }

        static void JournalIsLocked()
        {
            string d = Folder(), file = Path.Combine(d, "journal.json");
            var f = FakeSystem.Create(1);
            var e = New(f, d);
            e.Apply(T("menue"), false);
            int w = f.Writes;
            using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                var r = e.Apply(T("maus"), false);
                Check(!r.Ok && f.Writes == w && e.Journal.Find("maus") == null, "without a backup nothing is changed: " + r.Message);
            }
            FileStream hold = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None);
            var release = System.Threading.Tasks.Task.Run(() => { System.Threading.Thread.Sleep(150); hold.Dispose(); });
            Check(e.Apply(T("maus"), false).Ok, "briefly locked journal is bridged");
            release.Wait();
            Check(new Journal(d).All.Count == 2, "both backups are in the file");
        }

        static void ParseRealPowercfg()
        {
            const string de = "GUID des Energieschemas: 381b4222-f694-41f0-9685-ff5bb260df2e  (Ausbalanciert)\r\n Index der möglichen Einstellung: 002\r\n Index der aktuellen Wechselstromeinstellung: 0x00000002\r\n Index der aktuellen Gleichstromeinstellung: 0x00000001\r\n";
            const string en = "Minimum Possible Setting: 0x00000000\r\nMaximum Possible Setting: 0x00000064\r\nCurrent AC Power Setting Index: 0x00000005\r\nCurrent DC Power Setting Index: 0x00000003\r\n";
            Check(Power.AcIndex(de) == 2, "powercfg German");
            Check(Power.AcIndex(en) == 5, "powercfg English");
            Check(Power.AcIndex("nothing") == null, "powercfg without value");
        }

        static void Temp()
        {
            string root = Folder(), outside = Folder();
            string old = Path.Combine(root, "old.tmp"), fresh = Path.Combine(root, "new.tmp"), mixed = Path.Combine(root, "extracted.tmp"), victim = Path.Combine(outside, "important.txt");
            foreach (string p in new[] { old, fresh, mixed, victim }) File.WriteAllText(p, "x");
            var past = DateTime.Now.AddDays(-30);
            foreach (string p in new[] { old, victim }) { File.SetCreationTime(p, past); File.SetLastWriteTime(p, past); }
            File.SetLastWriteTime(mixed, past);
            using (var p = Process.Start(new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + Path.Combine(root, "link") + "\" \"" + outside + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }))
                p.WaitForExit();
            Check(Directory.Exists(Path.Combine(root, "link")), "test junction created");
            var found = TempCleaner.Scan(root, DateTime.Now.AddDays(-2)).Files.Select(x => x.Name).ToArray();
            Check(found.Length == 1 && found[0] == "old.tmp", "only old files, no junctions: " + string.Join(",", found));
            Check(TempCleaner.Scan(Path.Combine(root, "link"), DateTime.Now).Files.Count == 0, "junction as start folder is rejected");
            Directory.Delete(Path.Combine(root, "link"));
        }

        /// <summary>Real registry access, but only in a dedicated test key of the user.</summary>
        static void RealRegistryRoundTrip()
        {
            const string path = @"Software\TaktwerkTest\Unterschluessel";
            var reg = new RealRegistry();
            try
            {
                Check(reg.Read("HKCU", path, "a") == Reg.NoKey, "real: key missing at start");
                foreach (string v in new[] { "DWORD:0", "DWORD:4294967295", "QWORD:9999999999", "SZ:äöü; x=1", "SZ:", "EXPAND:%TEMP%\\x", "BINARY:0300FF", "MULTI:" + Convert.ToBase64String(Encoding.UTF8.GetBytes("ä|b")) })
                {
                    reg.Write("HKCU", path, "a", v);
                    Check(reg.Read("HKCU", path, "a") == v, "real: " + v);
                }
                reg.Write("HKCU", path, "b", "DWORD:1");
                reg.Delete("HKCU", path, "a", true);
                Check(reg.Read("HKCU", path, "a") == Reg.Absent, "real: key with content stays");
                reg.Delete("HKCU", path, "b", true);
                Check(reg.Read("HKCU", path, "b") == Reg.NoKey, "real: empty key disappears");
            }
            finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\TaktwerkTest", false); }
        }

        /// <summary>Reads the real system through the read-only variant. Changes nothing.</summary>
        static void RealSystemPreview()
        {
            var e = new Engine(new RealSystem(), new Journal(Folder()));
            Console.WriteLine("\nPreview on this PC (Build " + e.View.Build + ", Admin: " + e.View.IsAdmin + ")");
            foreach (var t in Catalog.All())
            {
                var s = e.Status(t);
                Outcome r = t.Id == "temp" ? null : e.Apply(t, true);
                Check(r == null || r.Ok || s.State == State.Unavailable, "real/" + t.Id + ": " + (r == null ? "" : r.Message));
                Console.WriteLine("  {0,-16} {1,-12} {2}", t.Id, s.State, s.Reason ?? (r == null ? "" : r.Message));
            }
            Console.WriteLine("  Autostart: " + Catalog.StartupItems(e.View).Count + " entries, Apps: " + Catalog.InstalledApps(e.View).Count);
            Check(e.Journal.All.Count == 0, "real: journal stays empty");
        }

        static int Main()
        {
            Console.OutputEncoding = Encoding.UTF8;
            _root = Path.Combine(Path.GetTempPath(), "taktwerk-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            try
            {
                foreach (var test in new Action[] { CatalogRules, TestModeNeverWrites, ApplyAndRevertIsExact, AllTogether, FailureRollsBack, Guards,
                    NagleSurvivesUnplug, PowerSettingKeepsItsPlan, StartupAndApps, DnsChoice, ProtectedByWindows, Games, DnsTiming, JournalFile, JournalIsLocked, ParseRealPowercfg, Temp, RealRegistryRoundTrip, RealSystemPreview })
                {
                    var watch = Stopwatch.StartNew();
                    try { test(); }
                    catch (Exception ex) { _bad++; Console.WriteLine("CRASH " + test.Method.Name + ": " + ex); }
                    if (watch.ElapsedMilliseconds > 500) Console.WriteLine("Duration " + test.Method.Name + ": " + watch.ElapsedMilliseconds + " ms");
                }
            }
            finally { Directory.Delete(_root, true); }
            Console.WriteLine("\n" + _ok + " checks passed, " + _bad + " failed.");
            return _bad == 0 ? 0 : 1;
        }
    }
}
