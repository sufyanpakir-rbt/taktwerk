using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace Taktwerk
{
    /// <summary>A single change with a fixed target. The state is always text that can be backed up.</summary>
    public abstract class Operation
    {
        public abstract string Key { get; }
        public abstract string Target { get; }
        public abstract string Read(ISystem s);
        public abstract bool IsApplied(string state);
        public abstract string ShowState(string state);
        public abstract string ShowDesired(string state);
        public abstract void Apply(ISystem s, string before);
        public abstract void Restore(ISystem s, string saved);
        /// <summary>null if the change is possible on this PC, otherwise the reason.</summary>
        public virtual string Unavailable(ISystem s) { return null; }
        public virtual bool CanRestore(string state) { return true; }
    }

    public class RegistryOp : Operation
    {
        protected readonly string Hive, Path, Name;
        readonly string _desired;

        public RegistryOp(string hive, string path, string name, string desired)
        {
            Hive = hive; Path = path; Name = name; _desired = desired;
        }

        public string HivePath { get { return Hive + "\\" + Path; } }
        public override string Key { get { return "reg|" + HivePath + "|" + Name; } }
        public override string Target { get { return HivePath + "\\" + Name; } }
        public override string Read(ISystem s) { return s.Registry.Read(Hive, Path, Name); }
        protected virtual string Desired(string before) { return _desired; }
        public override bool IsApplied(string state) { return state == Desired(state); }
        public override string ShowState(string state) { return Reg.Show(state); }
        public override string ShowDesired(string state) { return Reg.Show(Desired(state)); }
        public override bool CanRestore(string state) { return state != Reg.Unknown; }
        public override void Apply(ISystem s, string before) { s.Registry.Write(Hive, Path, Name, Desired(before)); }

        public override void Restore(ISystem s, string saved)
        {
            if (Reg.IsMissing(saved)) s.Registry.Delete(Hive, Path, Name, saved == Reg.NoKey);
            else s.Registry.Write(Hive, Path, Name, saved);
        }
    }

    /// <summary>Sets one entry in a combined value such as "A=1;B=0;" and leaves the others alone.</summary>
    public class RegistryTokenOp : RegistryOp
    {
        readonly string _token, _value;

        public RegistryTokenOp(string hive, string path, string name, string token, string value)
            : base(hive, path, name, null) { _token = token; _value = value; }

        public override string Key { get { return base.Key + "|" + _token; } }
        public override string Target { get { return base.Target + " (" + _token + ")"; } }

        static List<string[]> Parse(string state)
        {
            string body = state.StartsWith("SZ:") ? state.Substring(3) : "";
            return body.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)
                       .Select(x => x.Split(new[] { '=' }, 2)).ToList();
        }

        static string Join(List<string[]> parts)
        {
            return Reg.Sz(string.Concat(parts.Select(p => string.Join("=", p) + ";").ToArray()));
        }

        string Current(string state)
        {
            var hit = Parse(state).FirstOrDefault(p => p[0] == _token);
            return hit == null || hit.Length < 2 ? null : hit[1];
        }

        static string With(string state, string token, string value)
        {
            var parts = Parse(state);
            int i = parts.FindIndex(p => p[0] == token);
            if (value == null) { if (i >= 0) parts.RemoveAt(i); }
            else if (i >= 0) parts[i] = new[] { token, value };
            else parts.Add(new[] { token, value });
            return Join(parts);
        }

        protected override string Desired(string before) { return With(before, _token, _value); }
        public override bool IsApplied(string state) { return Current(state) == _value; }
        public override string ShowState(string state) { return Current(state) ?? "not set"; }
        public override string ShowDesired(string state) { return _value; }
        public override bool CanRestore(string state) { return Reg.IsMissing(state) || state.StartsWith("SZ:"); }

        /// <summary>Only resets our own entry, so that two functions can share the same value.</summary>
        public override void Restore(ISystem s, string saved)
        {
            string next = With(Read(s), _token, Current(saved));
            // The value counts as empty only if it was already empty before. Otherwise our functions created it.
            if (next == "SZ:" && saved != "SZ:") s.Registry.Delete(Hive, Path, Name, saved != Reg.Absent);
            else s.Registry.Write(Hive, Path, Name, next);
        }
    }

    /// <summary>Turns off a startup entry, exactly as Task Manager does.</summary>
    public class StartupOp : RegistryOp
    {
        public StartupOp(string hive, string approvedPath, string name)
            : base(hive, approvedPath, name, "BINARY:030000000000000000000000") { }

        public override bool IsApplied(string state)
        {
            if (!state.StartsWith("BINARY:") || state.Length < 9) return false;
            return (Reg.Bytes(state.Substring(7, 2))[0] & 1) == 1;
        }

        public override string ShowState(string state) { return IsApplied(state) ? "Disabled" : "Enabled"; }
        public override string ShowDesired(string state) { return "Disabled"; }
    }

    public class ServiceOp : Operation
    {
        readonly string _name, _label;
        public ServiceOp(string name, string label) { _name = name; _label = label; }

        public override string Key { get { return "svc|" + _name; } }
        public override string Target { get { return "Service " + _label + " (" + _name + ")"; } }

        public override string Unavailable(ISystem s)
        {
            var st = s.Services.Read(_name);
            if (st == null) return "The service is not present on this PC.";
            return st.Start < 2 ? "System service, left alone." : null;
        }

        public override string Read(ISystem s)
        {
            var st = s.Services.Read(_name);
            if (st == null) return Reg.NoKey;
            return st.Start + ";" + (st.Delayed ? 1 : 0) + ";" + (st.Running ? 1 : 0);
        }

        public override bool IsApplied(string state) { return state.StartsWith("4;"); }

        public override string ShowState(string state)
        {
            string[] p = state.Split(';');
            if (p.Length < 3) return "not present";
            string mode = p[0] == "2" ? (p[1] == "1" ? "automatic, delayed start" : "automatic")
                        : p[0] == "3" ? "manual" : "disabled";
            return mode + (p[2] == "1" ? ", running" : ", stopped");
        }

        public override string ShowDesired(string state) { return "disabled, stopped"; }

        public override void Apply(ISystem s, string before)
        {
            s.Services.Configure(_name, 4, false);
            // Some services cannot be stopped right away. Then the change takes effect after a restart.
            try { s.Services.Stop(_name); }
            catch (InvalidOperationException) { }
            catch (System.ServiceProcess.TimeoutException) { }
        }

        public override bool CanRestore(string state) { return Regex.IsMatch(state, "^[234];[01];[01]$"); }

        public override void Restore(ISystem s, string saved)
        {
            if (!CanRestore(saved)) throw new FormatException("Saved state is unreadable: " + saved);
            string[] p = saved.Split(';');
            s.Services.Configure(_name, int.Parse(p[0], CultureInfo.InvariantCulture), p[1] == "1");
            if (p[2] != "1") return;
            try { s.Services.Start(_name); }
            catch (InvalidOperationException) { }
            catch (System.ServiceProcess.TimeoutException) { }
        }
    }

    /// <summary>
    /// DNS servers of a network adapter. Read from the registry, written via netsh,
    /// because otherwise Windows does not apply the change right away. Empty means: automatic from the router.
    /// </summary>
    public class DnsOp : Operation
    {
        readonly string _adapter, _servers;
        readonly bool _v6;

        public DnsOp(string adapter, bool ipv6, string servers) { _adapter = adapter.ToLowerInvariant(); _v6 = ipv6; _servers = servers; }

        string Path { get { return @"SYSTEM\CurrentControlSet\Services\" + (_v6 ? "Tcpip6" : "Tcpip") + @"\Parameters\Interfaces\" + _adapter; } }
        public override string Key { get { return "dns|" + (_v6 ? "6" : "4") + "|" + _adapter; } }
        public override string Target { get { return "DNS servers for " + (_v6 ? "IPv6" : "IPv4"); } }

        public override string Unavailable(ISystem s)
        {
            if (s.AdapterIndex(_adapter, _v6) == 0) return "The network adapter is not connected.";
            string profile = s.Registry.Read("HKLM", Path, "ProfileNameServer");
            return profile.StartsWith("SZ:") && profile.Length > 3
                ? "A custom DNS server is already set for this network in the Windows settings." : null;
        }

        public override string Read(ISystem s)
        {
            string v = s.Registry.Read("HKLM", Path, "NameServer");
            if (Reg.IsMissing(v)) return "";
            if (!v.StartsWith("SZ:")) return Reg.Unknown;
            var parts = v.Substring(3).Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            IPAddress a;
            return string.Join(",", parts.Select(p => IPAddress.TryParse(p, out a) ? a.ToString() : p).ToArray());
        }

        public override bool IsApplied(string state) { return state == _servers; }
        public override string ShowState(string state) { return state == "" ? "automatic from router" : state.Replace(",", ", "); }
        public override string ShowDesired(string state) { return ShowState(_servers); }

        public override bool CanRestore(string state)
        {
            IPAddress a;
            return state == "" || state.Split(',').All(p => IPAddress.TryParse(p, out a) && a.ToString() == p
                && a.AddressFamily == (_v6 ? AddressFamily.InterNetworkV6 : AddressFamily.InterNetwork));
        }

        void Set(ISystem s, string servers)
        {
            int index = s.AdapterIndex(_adapter, _v6);
            if (index == 0) throw new InvalidOperationException("The network adapter is not connected right now.");
            string area = "interface " + (_v6 ? "ipv6" : "ipv4") + " ", name = " dnsservers name=" + index + " ";
            if (servers == "") Netsh(s, area + "set" + name + "source=dhcp");
            else
            {
                string[] list = servers.Split(',');
                Netsh(s, area + "set" + name + "source=static address=" + list[0] + " register=primary validate=no");
                for (int i = 1; i < list.Length; i++) Netsh(s, area + "add" + name + "address=" + list[i] + " index=" + (i + 1) + " validate=no");
            }
            if (Read(s) != servers) throw new InvalidOperationException("Windows did not apply the DNS servers.");
        }

        static void Netsh(ISystem s, string args)
        {
            int code = s.Commands.Execute("netsh.exe", args);
            if (code != 0) throw new InvalidOperationException("netsh reports error " + code + ".");
        }

        public override void Apply(ISystem s, string before) { Set(s, _servers); }

        public override void Restore(ISystem s, string saved)
        {
            if (!CanRestore(saved)) throw new FormatException("Saved state is unreadable: " + saved);
            Set(s, saved);
        }
    }

    public static class Power
    {
        public const string High = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
        public const string Ultimate = "e9a42b02-d5df-448d-aa00-03f14749eb61";
        static readonly Regex Guid = new Regex(@"[0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}");
        static readonly Regex Hex = new Regex(@"0x([0-9a-fA-F]{8})");

        public static string FindGuid(string text) { var m = Guid.Match(text); return m.Success ? m.Value.ToLowerInvariant() : null; }
        public static bool IsGuid(string s) { var m = Guid.Match(s); return m.Success && m.Length == s.Length; }
        public static bool Lists(string text, string guid) { return text.ToLowerInvariant().Contains(guid); }

        /// <summary>
        /// The output of powercfg is translated. The last two hex values are the same in every language:
        /// AC (plugged in) and battery.
        /// </summary>
        public static int? AcIndex(string text)
        {
            var m = Hex.Matches(text);
            if (m.Count < 2) return null;
            return int.Parse(m[m.Count - 2].Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        }

        public static string Active(ISystem s) { return FindGuid(s.Commands.Query("powercfg.exe", "/getactivescheme")); }

        public static string[] Plans(ISystem s)
        {
            return Guid.Matches(s.Commands.Query("powercfg.exe", "/list")).Cast<Match>().Select(m => m.Value.ToLowerInvariant()).Distinct().ToArray();
        }

        public static string Name(string scheme)
        {
            switch (scheme)
            {
                case High: return "High performance";
                case Ultimate: return "Ultimate Performance";
                case "381b4222-f694-41f0-9685-ff5bb260df2e": return "Balanced";
                case "a1841308-3541-4fab-bc81-f71556f20b4a": return "Power saver";
                default: return "custom plan";
            }
        }

        public static void Run(ISystem s, string args)
        {
            int code = s.Commands.Execute("powercfg.exe", args);
            if (code != 0) throw new InvalidOperationException("powercfg reports error " + code + ".");
        }
    }

    public class PowerPlanOp : Operation
    {
        public override string Key { get { return "power|plan"; } }
        public override string Target { get { return "Active power plan"; } }

        public override string Unavailable(ISystem s)
        {
            string list = s.Commands.Query("powercfg.exe", "/list");
            return Power.Lists(list, Power.High) || Power.Lists(list, Power.Ultimate)
                ? null : "Your PC does not offer the High performance plan. That is the case on many laptops.";
        }

        public override string Read(ISystem s) { return Power.Active(s) ?? Reg.Unknown; }
        public override bool IsApplied(string state) { return state == Power.High || state == Power.Ultimate; }

        public override string ShowState(string state) { return Power.Name(state); }

        public override string ShowDesired(string state) { return "High performance"; }
        public override bool CanRestore(string state) { return Power.IsGuid(state); }

        public override void Apply(ISystem s, string before)
        {
            bool high = Power.Lists(s.Commands.Query("powercfg.exe", "/list"), Power.High);
            Power.Run(s, "/setactive " + (high ? Power.High : Power.Ultimate));
        }

        public override void Restore(ISystem s, string saved)
        {
            if (!Power.IsGuid(saved)) throw new FormatException("Saved power plan is unreadable.");
            Power.Run(s, "/setactive " + saved);
        }
    }

    /// <summary>One setting in a specific power plan, only for plugged-in use. Battery use stays untouched.</summary>
    public class PowerSettingOp : Operation
    {
        readonly string _scheme, _label, _sub, _setting;
        readonly int _desired;
        readonly string[] _names;

        public PowerSettingOp(string scheme, string label, string sub, string setting, int desired, string[] names)
        {
            _scheme = scheme; _label = label; _sub = sub; _setting = setting; _desired = desired; _names = names;
        }

        public override string Key { get { return "power|" + _scheme + "|" + _setting; } }
        public override string Target { get { return "Power plan " + Power.Name(_scheme) + ", plugged in: " + _label; } }

        public override string Unavailable(ISystem s)
        {
            return Read(s) == Reg.Absent ? "This power setting does not exist on your PC." : null;
        }

        public override string Read(ISystem s)
        {
            int? ac = Power.AcIndex(s.Commands.Query("powercfg.exe", "/qh " + _scheme + " " + _sub + " " + _setting));
            return ac == null ? Reg.Absent : ac.Value.ToString(CultureInfo.InvariantCulture);
        }

        static int Index(string state)
        {
            int i;
            return int.TryParse(state, NumberStyles.None, CultureInfo.InvariantCulture, out i) ? i : -1;
        }

        string NameOf(int i) { return i >= 0 && i < _names.Length ? _names[i] : i.ToString(CultureInfo.InvariantCulture); }
        public override bool IsApplied(string state) { return Index(state) == _desired; }
        public override string ShowState(string state) { return NameOf(Index(state)); }
        public override string ShowDesired(string state) { return NameOf(_desired); }

        public override bool CanRestore(string state) { return Regex.IsMatch(state, "^[0-9]{1,9}$"); }

        void Set(ISystem s, int index)
        {
            Power.Run(s, "/setacvalueindex " + _scheme + " " + _sub + " " + _setting + " " + index);
            if (Power.Active(s) == _scheme) Power.Run(s, "/setactive " + _scheme);   // only then does it take effect right away
        }

        public override void Apply(ISystem s, string before) { Set(s, _desired); }

        public override void Restore(ISystem s, string saved)
        {
            if (!CanRestore(saved)) throw new FormatException("Saved state is unreadable: " + saved);
            Set(s, Index(saved));
        }
    }
}
