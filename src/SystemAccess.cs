using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using Microsoft.Win32;

namespace Taktwerk
{
    /// <summary>
    /// Registry values are kept as text everywhere, for example "DWORD:1" or "SZ:High".
    /// That way they can be compared, shown and backed up without loss.
    /// </summary>
    public static class Reg
    {
        public const string Absent = "ABSENT";    // key present, value missing
        public const string NoKey = "NOKEY";      // key missing
        public const string Unknown = "UNKNOWN";  // type we cannot safely write back

        public static string Dword(long v) { return "DWORD:" + unchecked((uint)v).ToString(CultureInfo.InvariantCulture); }
        public static string Sz(string v) { return "SZ:" + v; }
        public static bool IsMissing(string s) { return s == Absent || s == NoKey; }

        public static string Encode(object value, RegistryValueKind kind)
        {
            switch (kind)
            {
                case RegistryValueKind.DWord: return Dword((int)value);
                case RegistryValueKind.QWord: return "QWORD:" + ((long)value).ToString(CultureInfo.InvariantCulture);
                case RegistryValueKind.String: return "SZ:" + (string)value;
                case RegistryValueKind.ExpandString: return "EXPAND:" + (string)value;
                case RegistryValueKind.Binary: return "BINARY:" + BitConverter.ToString((byte[])value).Replace("-", "");
                case RegistryValueKind.MultiString:
                    return "MULTI:" + string.Join("|", ((string[])value).Select(
                        s => Convert.ToBase64String(Encoding.UTF8.GetBytes(s))).ToArray());
                default: return Unknown;
            }
        }

        public static object Decode(string s, out RegistryValueKind kind)
        {
            int i = s.IndexOf(':');
            if (i < 0) throw new FormatException("Not a valid value: " + s);
            string body = s.Substring(i + 1);
            switch (s.Substring(0, i))
            {
                case "DWORD":
                    kind = RegistryValueKind.DWord;
                    return unchecked((int)uint.Parse(body, CultureInfo.InvariantCulture));
                case "QWORD":
                    kind = RegistryValueKind.QWord;
                    return long.Parse(body, CultureInfo.InvariantCulture);
                case "SZ": kind = RegistryValueKind.String; return body;
                case "EXPAND": kind = RegistryValueKind.ExpandString; return body;
                case "BINARY": kind = RegistryValueKind.Binary; return Bytes(body);
                case "MULTI":
                    kind = RegistryValueKind.MultiString;
                    return body.Length == 0 ? new string[0] : body.Split('|').Select(
                        x => Encoding.UTF8.GetString(Convert.FromBase64String(x))).ToArray();
                default: throw new FormatException("Unknown type: " + s);
            }
        }

        public static byte[] Bytes(string hex)
        {
            var b = new byte[hex.Length / 2];
            for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            return b;
        }

        public static string Show(string s)
        {
            if (IsMissing(s)) return "not set";
            if (s == Unknown) return "unknown type";
            int i = s.IndexOf(':');
            string body = s.Substring(i + 1);
            if (s.StartsWith("DWORD:"))
            {
                uint v = uint.Parse(body, CultureInfo.InvariantCulture);
                return v > 65535 ? "0x" + v.ToString("x8") : body;
            }
            if (s.StartsWith("BINARY:")) return "Data (" + body.Length / 2 + " bytes)";
            return body.Length == 0 ? "empty" : body;
        }
    }

    public class ServiceState
    {
        public int Start;        // 2 automatic, 3 manual, 4 disabled
        public bool Delayed;
        public bool Running;
    }

    public interface IRegistry
    {
        string Read(string hive, string path, string name);
        void Write(string hive, string path, string name, string value);
        void Delete(string hive, string path, string name, bool removeEmptyKey);
        string[] ValueNames(string hive, string path);
        string[] SubKeys(string hive, string path);
    }

    public interface IServiceControl
    {
        ServiceState Read(string name);   // null if there is no such service
        void Configure(string name, int start, bool delayed);
        void Stop(string name);
        void Start(string name);
    }

    public interface ICommandRunner
    {
        string Query(string exe, string args);      // reads only
        int Execute(string exe, string args);       // changes something
        void ExecuteVisible(string exe, string args); // own console window
    }

    public interface ISystem
    {
        IRegistry Registry { get; }
        IServiceControl Services { get; }
        ICommandRunner Commands { get; }
        int Build { get; }
        bool IsAdmin { get; }
        bool ReadOnly { get; }
        string[] EthernetIds();                     // active LAN adapters
        string[] OnlineIds();                       // active LAN and Wi-Fi adapters
        int AdapterIndex(string id, bool ipv6);     // 0 if not present
        string[] DnsServers();                      // servers currently in use
        string[] TempFolders();
    }

    // ------------------------------------------------------------------ real Windows

    public class RealRegistry : IRegistry
    {
        static RegistryKey Open(string hive)
        {
            return RegistryKey.OpenBaseKey(hive == "HKLM" ? RegistryHive.LocalMachine : RegistryHive.CurrentUser,
                                           RegistryView.Registry64);
        }

        public string Read(string hive, string path, string name)
        {
            using (var b = Open(hive))
            using (var k = b.OpenSubKey(path, false))
            {
                if (k == null) return Reg.NoKey;
                object v = k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                return v == null ? Reg.Absent : Reg.Encode(v, k.GetValueKind(name));
            }
        }

        public void Write(string hive, string path, string name, string value)
        {
            RegistryValueKind kind;
            object data = Reg.Decode(value, out kind);
            using (var b = Open(hive))
            using (var k = b.CreateSubKey(path))
                k.SetValue(name, data, kind);
        }

        public void Delete(string hive, string path, string name, bool removeEmptyKey)
        {
            using (var b = Open(hive))
            {
                bool empty = false;
                using (var k = b.OpenSubKey(path, true))
                {
                    if (k == null) return;
                    k.DeleteValue(name, false);
                    empty = k.ValueCount == 0 && k.SubKeyCount == 0;
                }
                if (removeEmptyKey && empty) b.DeleteSubKey(path, false);
            }
        }

        public string[] ValueNames(string hive, string path)
        {
            using (var b = Open(hive))
            using (var k = b.OpenSubKey(path, false))
                return k == null ? new string[0] : k.GetValueNames();
        }

        public string[] SubKeys(string hive, string path)
        {
            using (var b = Open(hive))
            using (var k = b.OpenSubKey(path, false))
                return k == null ? new string[0] : k.GetSubKeyNames();
        }
    }

    public class RealCommands : ICommandRunner
    {
        /// <summary>Always the full path, so that no other program with the same name starts.</summary>
        public static string FullPath(string exe)
        {
            if (exe == "powershell.exe")
                return Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
            return Path.Combine(Environment.SystemDirectory, exe);
        }

        static Process Launch(string exe, string args)
        {
            return Process.Start(new ProcessStartInfo(FullPath(exe), args)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            });
        }

        public string Query(string exe, string args)
        {
            using (var p = Launch(exe, args))
            {
                p.ErrorDataReceived += delegate { };
                p.BeginErrorReadLine();
                string text = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                return text;
            }
        }

        public int Execute(string exe, string args)
        {
            using (var p = Launch(exe, args))
            {
                p.ErrorDataReceived += delegate { };
                p.BeginErrorReadLine();
                p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                return p.ExitCode;
            }
        }

        public void ExecuteVisible(string exe, string args)
        {
            Process.Start(new ProcessStartInfo(FullPath("cmd.exe"),
                "/c \"\"" + FullPath(exe) + "\" " + args + " & echo. & pause\"") { UseShellExecute = false });
        }
    }

    public class RealServices : IServiceControl
    {
        const string Root = @"SYSTEM\CurrentControlSet\Services\";
        readonly IRegistry _reg;
        readonly ICommandRunner _cmd;

        public RealServices(IRegistry reg, ICommandRunner cmd) { _reg = reg; _cmd = cmd; }

        public ServiceState Read(string name)
        {
            string start = _reg.Read("HKLM", Root + name, "Start");
            if (!start.StartsWith("DWORD:")) return null;
            var s = new ServiceState();
            s.Start = int.Parse(start.Substring(6), CultureInfo.InvariantCulture);
            s.Delayed = _reg.Read("HKLM", Root + name, "DelayedAutostart") == "DWORD:1";
            try
            {
                using (var c = new ServiceController(name))
                    s.Running = c.Status == ServiceControllerStatus.Running;
            }
            catch (InvalidOperationException) { return null; }
            return s;
        }

        public void Configure(string name, int start, bool delayed)
        {
            string mode = start == 2 ? (delayed ? "delayed-auto" : "auto") : start == 3 ? "demand" : "disabled";
            int code = _cmd.Execute("sc.exe", "config \"" + name + "\" start= " + mode);
            if (code != 0) throw new InvalidOperationException("Service " + name + " cannot be changed (code " + code + ").");
        }

        public void Stop(string name)
        {
            using (var c = new ServiceController(name))
            {
                if (c.Status == ServiceControllerStatus.Stopped || !c.CanStop) return;
                c.Stop();
                c.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15));
            }
        }

        public void Start(string name)
        {
            using (var c = new ServiceController(name))
            {
                if (c.Status == ServiceControllerStatus.Running) return;
                c.Start();
                c.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(15));
            }
        }
    }

    public class RealSystem : ISystem
    {
        readonly RealRegistry _reg = new RealRegistry();
        readonly RealCommands _cmd = new RealCommands();
        readonly RealServices _svc;
        readonly int _build;
        readonly bool _admin;

        public RealSystem()
        {
            _svc = new RealServices(_reg, _cmd);
            string b = _reg.Read("HKLM", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber");
            int.TryParse(b.StartsWith("SZ:") ? b.Substring(3) : "0", out _build);
            using (var id = WindowsIdentity.GetCurrent())
                _admin = new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }

        public IRegistry Registry { get { return _reg; } }
        public IServiceControl Services { get { return _svc; } }
        public ICommandRunner Commands { get { return _cmd; } }
        public int Build { get { return _build; } }
        public bool IsAdmin { get { return _admin; } }
        public bool ReadOnly { get { return false; } }

        static IEnumerable<NetworkInterface> Active()
        {
            string[] virtualHints = { "virtual", "hyper-v", "vpn", "tap-", "tunnel", "bluetooth", "wsl", "loopback", "wireguard" };
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => (n.NetworkInterfaceType == NetworkInterfaceType.Ethernet || n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
                         && n.OperationalStatus == OperationalStatus.Up
                         && !virtualHints.Any(h => n.Description.ToLowerInvariant().Contains(h))
                         && n.GetIPProperties().GatewayAddresses.Count > 0);
        }

        public string[] EthernetIds()
        {
            return Active().Where(n => n.NetworkInterfaceType == NetworkInterfaceType.Ethernet).Select(n => n.Id).ToArray();
        }

        public string[] OnlineIds() { return Active().Select(n => n.Id).ToArray(); }

        public int AdapterIndex(string id, bool ipv6)
        {
            var n = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
            if (n == null || !n.Supports(ipv6 ? NetworkInterfaceComponent.IPv6 : NetworkInterfaceComponent.IPv4)) return 0;
            try { return ipv6 ? n.GetIPProperties().GetIPv6Properties().Index : n.GetIPProperties().GetIPv4Properties().Index; }
            catch (NetworkInformationException) { return 0; }
        }

        public string[] DnsServers()
        {
            return Active().SelectMany(n => n.GetIPProperties().DnsAddresses).Select(a => a.ToString()).Distinct().ToArray();
        }

        public string[] TempFolders()
        {
            var list = new List<string> { Path.GetTempPath() };
            if (_admin) list.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp"));
            return list.ToArray();
        }
    }

    // ------------------------------------------------------------------ test mode

    public class WriteBlockedException : Exception
    {
        public WriteBlockedException(string what) : base("Test mode: write access blocked (" + what + ").") { }
    }

    /// <summary>Passes only read access through. Every write attempt is an error.</summary>
    public class ReadOnlySystem : ISystem, IRegistry, IServiceControl, ICommandRunner
    {
        readonly ISystem _s;
        public ReadOnlySystem(ISystem s) { _s = s; }

        public IRegistry Registry { get { return this; } }
        public IServiceControl Services { get { return this; } }
        public ICommandRunner Commands { get { return this; } }
        public int Build { get { return _s.Build; } }
        public bool IsAdmin { get { return _s.IsAdmin; } }
        public bool ReadOnly { get { return true; } }
        public string[] EthernetIds() { return _s.EthernetIds(); }
        public string[] OnlineIds() { return _s.OnlineIds(); }
        public int AdapterIndex(string id, bool ipv6) { return _s.AdapterIndex(id, ipv6); }
        public string[] DnsServers() { return _s.DnsServers(); }
        public string[] TempFolders() { return _s.TempFolders(); }

        string IRegistry.Read(string h, string p, string n) { return _s.Registry.Read(h, p, n); }
        string[] IRegistry.ValueNames(string h, string p) { return _s.Registry.ValueNames(h, p); }
        string[] IRegistry.SubKeys(string h, string p) { return _s.Registry.SubKeys(h, p); }
        void IRegistry.Write(string h, string p, string n, string v) { throw new WriteBlockedException(p); }
        void IRegistry.Delete(string h, string p, string n, bool r) { throw new WriteBlockedException(p); }

        ServiceState IServiceControl.Read(string n) { return _s.Services.Read(n); }
        void IServiceControl.Configure(string n, int s, bool d) { throw new WriteBlockedException(n); }
        void IServiceControl.Stop(string n) { throw new WriteBlockedException(n); }
        void IServiceControl.Start(string n) { throw new WriteBlockedException(n); }

        string ICommandRunner.Query(string e, string a) { return _s.Commands.Query(e, a); }
        int ICommandRunner.Execute(string e, string a) { throw new WriteBlockedException(e); }
        void ICommandRunner.ExecuteVisible(string e, string a) { throw new WriteBlockedException(e); }
    }
}
