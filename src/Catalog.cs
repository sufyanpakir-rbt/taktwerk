using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Taktwerk
{
    /// <summary>All functions of the app. Each description says what happens and what to expect.</summary>
    public static class Catalog
    {
        const string Explorer = @"Software\Microsoft\Windows\CurrentVersion\Explorer";
        const string Content = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
        const string Mmcss = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
        const string Interfaces = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";
        const string Interfaces6 = @"SYSTEM\CurrentControlSet\Services\Tcpip6\Parameters\Interfaces";
        const string Ifeo = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options";
        const string DirectX = @"Software\Microsoft\DirectX\UserGpuPreferences";
        const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved";

        static Operation User(string path, string name, string value) { return new RegistryOp("HKCU", path, name, value); }
        static Operation Machine(string path, string name, string value) { return new RegistryOp("HKLM", path, name, value); }
        static string D(long v) { return Reg.Dword(v); }

        static Func<ISystem, List<Operation>> Fixed(params Operation[] ops)
        {
            return delegate { return ops.ToList(); };
        }

        /// <summary>Set it in every plan, otherwise the setting would be lost when the power plan changes.</summary>
        static Func<ISystem, List<Operation>> InAllPlans(Func<string, Operation> make)
        {
            return s => Power.Plans(s).Select(make).ToList();
        }

        /// <summary>The Windows UCPD driver blocks some settings for programs. We do not work around it.</summary>
        static string ProtectedSetting(ISystem s)
        {
            string start = s.Registry.Read("HKLM", @"SYSTEM\CurrentControlSet\Services\UCPD", "Start");
            return Reg.IsMissing(start) || start == D(4) ? null
                : "Windows blocks this for programs. You can turn it off yourself: Settings > Personalization > Taskbar > Widgets.";
        }

        static string NeedsCable(ISystem s)
        {
            return s.EthernetIds().Length > 0 ? null : "No active LAN cable found.";
        }

        public static Tweak RestorePoint()
        {
            return new Tweak
            {
                Id = "wiederherstellungspunkt", Area = Area.Windows, Group = "Security", Admin = true,
                Name = "Create restore point",
                Description = "Saves the system state using the Windows feature. Useful before the first change.",
                Note = "Windows creates at most one restore point every 24 hours. System Protection must be turned on.",
                Action = new CommandAction("Restore point", "powershell.exe",
                    "-NoProfile -NonInteractive -Command \"$ErrorActionPreference='Stop'; Checkpoint-Computer -Description 'Taktwerk' -RestorePointType MODIFY_SETTINGS\"",
                    false, "Windows accepted the request.")
            };
        }

        public static List<Tweak> All()
        {
            var t = new List<Tweak>();

            // ---------------------------------------------------------- Windows
            t.Add(new Tweak
            {
                Id = "spielmodus", Area = Area.Windows, Group = "Gaming",
                Name = "Turn on Game Mode",
                Description = "Windows gives the running game priority and delays background work.",
                Note = "Already turned on on most PCs.",
                Operations = Fixed(User(@"Software\Microsoft\GameBar", "AutoGameModeEnabled", D(1)))
            });
            t.Add(new Tweak
            {
                Id = "gamedvr", Area = Area.Windows, Group = "Gaming",
                Name = "Turn off background recording",
                Description = "Stops the constant recording by the Xbox Game Bar. Saves performance when it was active.",
                Note = "Clips with the Game Bar no longer work afterwards.",
                Operations = Fixed(
                    User(@"System\GameConfigStore", "GameDVR_Enabled", D(0)),
                    User(@"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", D(0)))
            });
            t.Add(new Tweak
            {
                Id = "effekte", Area = Area.Windows, Group = "Appearance", Restart = Restart.SignOut,
                Name = "Reduce animations and transparency",
                Description = "Windows and the taskbar react without animation. The desktop feels faster.",
                Note = "Makes little or no difference to FPS in the game itself.",
                Operations = Fixed(
                    User(@"Control Panel\Desktop\WindowMetrics", "MinAnimate", Reg.Sz("0")),
                    User(Explorer + @"\Advanced", "TaskbarAnimations", D(0)),
                    User(Explorer + @"\VisualEffects", "VisualFXSetting", D(3)),
                    User(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", D(0)))
            });
            t.Add(new Tweak
            {
                Id = "menue", Area = Area.Windows, Group = "Appearance", Restart = Restart.SignOut,
                Name = "Open menus instantly",
                Description = "Shortens the wait before submenus open, from 400 to 50 milliseconds.",
                Operations = Fixed(User(@"Control Panel\Desktop", "MenuShowDelay", Reg.Sz("50")))
            });
            t.Add(new Tweak
            {
                Id = "widgets", Area = Area.Windows, Group = "Appearance", Admin = true, MinBuild = 22000, Restart = Restart.SignOut,
                Name = "Turn off widgets",
                Description = "Removes the widgets bar and its background processes.",
                Blocker = ProtectedSetting,
                Note = "Afterwards, Settings shows a notice that a policy is in place.",
                Operations = Fixed(Machine(@"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", D(0)))
            });
            t.Add(new Tweak
            {
                Id = "alttab", Area = Area.Windows, Group = "Explorer", MinBuild = 19042,
                Name = "Alt+Tab without browser tabs",
                Description = "Alt+Tab shows only windows. You get back into the game faster.",
                Operations = Fixed(User(Explorer + @"\Advanced", "MultiTaskingAltTabFilter", D(3)))
            });
            t.Add(new Tweak
            {
                Id = "endungen", Area = Area.Windows, Group = "Explorer", Restart = Restart.SignOut,
                Name = "Show file name extensions",
                Description = "You can see at once whether a file is a picture or a disguised program.",
                Operations = Fixed(User(Explorer + @"\Advanced", "HideFileExt", D(0)))
            });
            t.Add(new Tweak
            {
                Id = "dieserpc", Area = Area.Windows, Group = "Explorer",
                Name = "Open Explorer to This PC",
                Description = "New Explorer windows show your drives directly instead of the Home view.",
                Operations = Fixed(User(Explorer + @"\Advanced", "LaunchTo", D(1)))
            });
            t.Add(new Tweak
            {
                Id = "energieplan", Area = Area.Windows, Group = "Power",
                Name = "Use High performance power plan",
                Description = "The processor slows down less often. Can reduce short stutters.",
                Note = "More power use and heat. Only sensible when plugged in.",
                Operations = Fixed(new PowerPlanOp())
            });
            t.Add(new Tweak
            {
                Id = "usb", Area = Area.Windows, Group = "Power",
                Name = "Turn off USB selective suspend",
                Description = "Stops Windows from briefly suspending the mouse, headset or controller.",
                Note = "Applies only when plugged in, in every power plan.",
                Operations = InAllPlans(p => new PowerSettingOp(p, "USB selective suspend setting", "2a737441-1930-4402-8d77-b2bebba308a3",
                    "48e6b7a6-50f5-4782-a5d4-53bb8f07e226", 0, new[] { "Disabled", "Enabled" }))
            });
            t.Add(new Tweak
            {
                Id = "pcie", Area = Area.Windows, Group = "Power",
                Name = "Turn off PCI Express power saving",
                Description = "Keeps the connection to the graphics card and SSD awake permanently.",
                Note = "Applies only when plugged in, in every power plan. Slightly higher power use at idle.",
                Operations = InAllPlans(p => new PowerSettingOp(p, "PCI Express", "501a4d13-42af-4429-9fd1-a8218c268e20",
                    "ee12f906-d277-404b-b6da-e5fa1a576df5", 0, new[] { "Off", "Moderate power savings", "Maximum power savings" }))
            });
            t.Add(new Tweak
            {
                Id = "drosselung", Area = Area.Windows, Group = "Power", Admin = true, Restart = Restart.Reboot,
                Name = "Turn off power throttling",
                Description = "Windows no longer throttles background programs to save power.",
                Note = "Mainly helps on laptops when Discord or OBS run next to the game. Battery life is shorter.",
                Operations = Fixed(Machine(@"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", D(1)))
            });
            t.Add(new Tweak
            {
                Id = "schnellstart", Area = Area.Windows, Group = "Power", Admin = true, Restart = Restart.Reboot,
                Name = "Turn off fast startup",
                Description = "Shutting down really ends the Windows session. Fixes errors that build up over days.",
                Note = "The PC starts a few seconds slower.",
                Operations = Fixed(Machine(@"SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", D(0)))
            });
            t.Add(new Tweak
            {
                Id = "temp", Area = Area.Windows, Group = "Maintenance",
                Name = "Delete temporary files",
                Description = "Deletes temporary files that are older than two days.",
                Note = "Cannot be undone. Files in use are left in place.",
                Action = new TempCleaner()
            });
            t.Add(new Tweak
            {
                Id = "trim", Area = Area.Windows, Group = "Maintenance", Admin = true,
                Name = "Optimize drive C:",
                Description = "Windows picks the right method itself: TRIM for SSDs, defragmentation for hard drives.",
                Action = new CommandAction("Drive C:", "defrag.exe", "C: /O", true, "Runs in its own window.")
            });
            t.Add(new Tweak
            {
                Id = "sfc", Area = Area.Windows, Group = "Maintenance", Admin = true,
                Name = "Check system files",
                Description = "Looks for damaged Windows files and repairs them. Takes a few minutes.",
                Action = new CommandAction("System files", "sfc.exe", "/scannow", true, "Runs in its own window.")
            });

            // ---------------------------------------------------------- Network
            t.Add(new Tweak
            {
                Id = "verteilung", Area = Area.Network, Group = "Bandwidth", Admin = true,
                Name = "Do not send updates to other PCs",
                Description = "Your PC no longer shares Windows updates over the internet. This keeps your upload free.",
                Operations = Fixed(Machine(@"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode", D(0)))
            });
            t.Add(new Tweak
            {
                Id = "netzdrossel", Area = Area.Network, Group = "Latency", Admin = true, Restart = Restart.Reboot,
                Name = "Remove network throttling for media",
                Description = "Windows limits network packets while audio or video plays. This limit is removed.",
                Note = "The difference is usually small.",
                Operations = Fixed(Machine(Mmcss, "NetworkThrottlingIndex", D(0xffffffff)))
            });
            t.Add(new Tweak
            {
                Id = "nagle", Area = Area.Network, Group = "Latency", Admin = true, Restart = Restart.Reboot, Risk = Risk.Medium,
                Name = "Send small packets immediately",
                Description = "Turns off the batching of small TCP packets (Nagle's algorithm).",
                Note = "Only helps games that use TCP. Fortnite and Valorant use UDP, where nothing changes.",
                Blocker = NeedsCable,
                Operations = delegate(ISystem s) { return Nagle(s.EthernetIds()); },
                RevertOperations = delegate(ISystem s) { return Nagle(s.Registry.SubKeys("HKLM", Interfaces)); }
            });
            foreach (var p in DnsProviders) t.Add(Dns(p));
            t.Add(new Tweak
            {
                Id = "dnsleeren", Area = Area.Network, Group = "Repair",
                Name = "Flush DNS cache",
                Description = "Helps when some sites or servers cannot be reached.",
                Action = new CommandAction("DNS cache", "ipconfig.exe", "/flushdns", false, "The cache is empty.")
            });
            t.Add(new Tweak
            {
                Id = "netzreset", Area = Area.Network, Group = "Repair", Admin = true, Risk = Risk.High, Restart = Restart.Reboot,
                Name = "Reset network",
                Description = "Resets the Windows network interface to its factory state. Only for stubborn problems.",
                Note = "Cannot be undone. VPN programs often need to be set up again afterwards.",
                Action = new CommandAction("Winsock catalog", "netsh.exe", "winsock reset", false, "Reset. Please restart the PC.")
            });

            // ---------------------------------------------------------- Cleanup
            t.Add(new Tweak
            {
                Id = "werbung", Area = Area.Debloat, Group = "Quiet",
                Name = "Turn off suggestions and ads",
                Description = "No app suggestions in the Start menu, no automatically installed apps, no tips.",
                Operations = Fixed(new[] { "SilentInstalledAppsEnabled", "SystemPaneSuggestionsEnabled", "SoftLandingEnabled",
                    "SubscribedContent-338388Enabled", "SubscribedContent-338389Enabled", "SubscribedContent-353694Enabled",
                    "SubscribedContent-353696Enabled" }.Select(n => User(Content, n, D(0))).ToArray())
            });
            t.Add(new Tweak
            {
                Id = "websuche", Area = Area.Debloat, Group = "Quiet", Admin = true, Restart = Restart.SignOut,
                Name = "Turn off web search in the Start menu",
                Description = "Search shows only programs and files from this PC.",
                Operations = Fixed(User(@"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", D(1)))
            });
            t.Add(new Tweak
            {
                Id = "browser", Area = Area.Debloat, Group = "Quiet", Admin = true,
                Name = "Stop browsers running in the background",
                Description = "Chrome and Edge no longer keep running when you close them.",
                Note = "The browsers then show that they are managed.",
                Operations = Fixed(
                    Machine(@"SOFTWARE\Policies\Google\Chrome", "BackgroundModeEnabled", D(0)),
                    Machine(@"SOFTWARE\Policies\Microsoft\Edge", "BackgroundModeEnabled", D(0)),
                    Machine(@"SOFTWARE\Policies\Microsoft\Edge", "StartupBoostEnabled", D(0)))
            });
            t.Add(new Tweak
            {
                Id = "diagnose", Area = Area.Debloat, Group = "Quiet", Admin = true,
                Name = "Limit diagnostic data to the minimum",
                Description = "Sets data collection to the lowest level and stops the service behind it.",
                Operations = Fixed(
                    Machine(@"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", D(1)),
                    new ServiceOp("DiagTrack", "Connected User Experiences and Telemetry"))
            });
            t.Add(new Tweak
            {
                Id = "dienste", Area = Area.Debloat, Group = "Services", Admin = true,
                Name = "Turn off rarely used services",
                Description = "Fax, offline maps, media sharing and demo mode.",
                Operations = Fixed(new ServiceOp("Fax", "Fax"), new ServiceOp("MapsBroker", "Offline Maps"),
                    new ServiceOp("WMPNetworkSvc", "Windows Media Player Network Sharing Service"), new ServiceOp("RetailDemo", "Retail Demo Service"))
            });
            t.Add(new Tweak
            {
                Id = "drucker", Area = Area.Debloat, Group = "Services", Admin = true, Risk = Risk.Medium,
                Name = "Turn off print spooler",
                Description = "Only if you never print.",
                Note = "Printing to PDF files then stops working as well.",
                Operations = Fixed(new ServiceOp("Spooler", "Print Spooler"))
            });
            t.Add(new Tweak
            {
                Id = "remote", Area = Area.Debloat, Group = "Services", Admin = true,
                Name = "Turn off remote access",
                Description = "Ends Remote Desktop and remote access to the registry. Also makes the PC more secure.",
                Operations = Fixed(new ServiceOp("RemoteRegistry", "Remote Registry"),
                    new ServiceOp("UmRdpService", "Remote Desktop Services UserMode Port Redirector"), new ServiceOp("TermService", "Remote Desktop Services"),
                    new ServiceOp("SessionEnv", "Remote Desktop Configuration"))
            });
            t.Add(new Tweak
            {
                Id = "bluetooth", Area = Area.Debloat, Group = "Services", Admin = true, Risk = Risk.Medium,
                Name = "Turn off Bluetooth",
                Description = "Only if you do not use any Bluetooth device.",
                Note = "Wireless controllers, headphones and mice connected via Bluetooth stop working immediately.",
                Operations = Fixed(new ServiceOp("BTAGService", "Bluetooth Audio Gateway Service"), new ServiceOp("BthAvctpSvc", "Bluetooth AVCTP Service"),
                    new ServiceOp("bthserv", "Bluetooth Support Service"))
            });
            t.Add(new Tweak
            {
                Id = "wlan", Area = Area.Debloat, Group = "Services", Admin = true, Risk = Risk.High,
                Name = "Turn off Wi-Fi",
                Description = "Stops the Wi-Fi service. Only for PCs that are always on a cable.",
                Note = "Without a cable you are offline afterwards. The app only allows this while a LAN cable is active.",
                Blocker = NeedsCable,
                Operations = Fixed(new ServiceOp("WlanSvc", "WLAN AutoConfig"))
            });

            // ---------------------------------------------------------- Graphics
            t.Add(new Tweak
            {
                Id = "gpuplanung", Area = Area.Gpu, Group = "All graphics cards", Admin = true, MinBuild = 19041, Restart = Restart.Reboot, Risk = Risk.Medium,
                Name = "Hardware-accelerated GPU scheduling",
                Description = "The graphics card manages its memory itself. Can reduce latency.",
                Note = "Needs a suitable graphics card and a current driver. If you get stutter, undo it.",
                Operations = Fixed(Machine(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", D(2)))
            });
            t.Add(new Tweak
            {
                Id = "fenstermodus", Area = Area.Gpu, Group = "All graphics cards", MinBuild = 22000,
                Name = "Optimize windowed games",
                Description = "Lowers latency in older games (DirectX 10 and 11) that run in a window or borderless.",
                Operations = Fixed(new RegistryTokenOp("HKCU", DirectX, "DirectXUserGlobalSettings", "SwapEffectUpgradeEnable", "1"))
            });
            t.Add(new Tweak
            {
                Id = "vrr", Area = Area.Gpu, Group = "All graphics cards",
                Name = "Variable refresh rate",
                Description = "Uses G-Sync or FreeSync even in games that do not offer it themselves.",
                Note = "Only has an effect with a compatible monitor.",
                Operations = Fixed(new RegistryTokenOp("HKCU", DirectX, "DirectXUserGlobalSettings", "VRROptimizeEnable", "1"))
            });

            // ---------------------------------------------------------- Input
            t.Add(new Tweak
            {
                Id = "maus", Area = Area.Extras, Group = "Mouse and keyboard", Restart = Restart.SignOut,
                Name = "Turn off mouse acceleration (Enhance pointer precision)",
                Description = "Same hand movement, same distance. Aiming becomes more predictable.",
                Note = "Many shooters bypass the Windows setting anyway.",
                Operations = Fixed(
                    User(@"Control Panel\Mouse", "MouseSpeed", Reg.Sz("0")),
                    User(@"Control Panel\Mouse", "MouseThreshold1", Reg.Sz("0")),
                    User(@"Control Panel\Mouse", "MouseThreshold2", Reg.Sz("0")))
            });
            t.Add(new Tweak
            {
                Id = "tastatur", Area = Area.Extras, Group = "Mouse and keyboard", Restart = Restart.SignOut,
                Name = "Faster key repeat",
                Description = "Shortest delay and highest speed when a key is held down.",
                Operations = Fixed(
                    User(@"Control Panel\Keyboard", "KeyboardDelay", Reg.Sz("0")),
                    User(@"Control Panel\Keyboard", "KeyboardSpeed", Reg.Sz("31")))
            });
            t.Add(new Tweak
            {
                Id = "einrastfunktion", Area = Area.Extras, Group = "Mouse and keyboard", Restart = Restart.SignOut,
                Name = "Stop Sticky Keys from triggering",
                Description = "Pressing Shift five times no longer pulls you out of the game.",
                Operations = Fixed(User(@"Control Panel\Accessibility\StickyKeys", "Flags", Reg.Sz("506")))
            });
            t.Add(new Tweak
            {
                Id = "spielprio", Area = Area.Extras, Group = "Priority", Admin = true, Restart = Restart.Reboot, Risk = Risk.Medium,
                Name = "Raise priority for games",
                Description = "Raises the priority of the Windows Games category for processor and graphics.",
                Note = "Only has an effect on games that register for it. Often no difference can be measured.",
                Operations = Fixed(
                    Machine(Mmcss + @"\Tasks\Games", "GPU Priority", D(8)),
                    Machine(Mmcss + @"\Tasks\Games", "Priority", D(6)),
                    Machine(Mmcss + @"\Tasks\Games", "Scheduling Category", Reg.Sz("High")),
                    Machine(Mmcss + @"\Tasks\Games", "SFIO Priority", Reg.Sz("High")))
            });
            return t;
        }

        // -------------------------------------------------------------- DNS

        public class DnsProvider { public string Id, Name, Text, V4, V6; }

        public static readonly DnsProvider[] DnsProviders =
        {
            new DnsProvider { Id = "cloudflare", Name = "Cloudflare", Text = "Large provider focused on speed.",
                V4 = "1.1.1.1,1.0.0.1", V6 = "2606:4700:4700::1111,2606:4700:4700::1001" },
            new DnsProvider { Id = "google", Name = "Google", Text = "Available worldwide. Google can see which sites you visit.",
                V4 = "8.8.8.8,8.8.4.4", V6 = "2001:4860:4860::8888,2001:4860:4860::8844" },
            new DnsProvider { Id = "quad9", Name = "Quad9", Text = "Non-profit provider. Blocks known malicious sites.",
                V4 = "9.9.9.9,149.112.112.112", V6 = "2620:fe::fe,2620:fe::9" }
        };

        static Tweak Dns(DnsProvider p)
        {
            return new Tweak
            {
                Id = "dns-" + p.Id, Choice = "dns", Area = Area.Network, Group = "DNS servers", Admin = true, Risk = Risk.Medium,
                Name = "DNS via " + p.Name, Description = p.Text,
                Note = "Applies to all networks on this adapter. Addresses on your home network such as fritz.box and sign-in pages in hotels may then not work.",
                Blocker = s => s.OnlineIds().Length > 0 ? null : "No active network connection found.",
                Operations = s => DnsOps(s.OnlineIds(), s.OnlineIds(), p),
                RevertOperations = s => DnsOps(s.Registry.SubKeys("HKLM", Interfaces), s.Registry.SubKeys("HKLM", Interfaces6), p)
            };
        }

        static List<Operation> DnsOps(IEnumerable<string> v4, IEnumerable<string> v6, DnsProvider p)
        {
            return Guids(v4).Select(i => (Operation)new DnsOp(i, false, p.V4)).Concat(Guids(v6).Select(i => new DnsOp(i, true, p.V6))).ToList();
        }

        // -------------------------------------------------------------- individual games

        public const string GameGroup = "Priority for individual games";

        /// <summary>Accepts a path or file name. Returns null if it cannot be a game.</summary>
        public static Tweak Game(string file)
        {
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";
            if (file.StartsWith(windows, StringComparison.OrdinalIgnoreCase)) return null;
            string exe = file.Substring(file.LastIndexOf('\\') + 1);
            if (!Regex.IsMatch(exe, "^[^/:*?\"<>|]{1,120}\\.exe$", RegexOptions.IgnoreCase)) return null;
            return new Tweak
            {
                Id = "spiel|" + exe, Area = Area.Extras, Group = GameGroup, Admin = true, Risk = Risk.Medium,
                Name = exe, Description = "Windows always starts this program with high priority.",
                Note = "Takes effect from the next game start. No blocks by anti-cheat software are known, but the publishers have made no promise either.",
                Operations = Fixed(Machine(Ifeo + "\\" + exe + @"\PerfOptions", "CpuPriorityClass", D(3)))
            };
        }

        static IEnumerable<string> Guids(IEnumerable<string> ids)
        {
            return ids.Where(i => Regex.IsMatch(i, @"^\{[0-9a-fA-F-]{36}\}$")).Select(i => i.ToLowerInvariant());
        }

        static List<Operation> Nagle(IEnumerable<string> ids)
        {
            var ops = new List<Operation>();
            foreach (string id in Guids(ids))
            {
                ops.Add(Machine(Interfaces + "\\" + id, "TcpAckFrequency", D(1)));
                ops.Add(Machine(Interfaces + "\\" + id, "TCPNoDelay", D(1)));
            }
            return ops;
        }

        // -------------------------------------------------------------- Lists from the PC

        class RunSource { public string Tag, Hive, Path, Approved; }

        static readonly RunSource[] RunSources =
        {
            new RunSource { Tag = "ich", Hive = "HKCU", Path = @"Software\Microsoft\Windows\CurrentVersion\Run", Approved = Approved + @"\Run" },
            new RunSource { Tag = "alle", Hive = "HKLM", Path = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", Approved = Approved + @"\Run" },
            new RunSource { Tag = "alle32", Hive = "HKLM", Path = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", Approved = Approved + @"\Run32" }
        };

        static Tweak Startup(RunSource src, string name, string command)
        {
            return new Tweak
            {
                Id = "autostart|" + src.Tag + "|" + name, Area = Area.Debloat, Group = "Startup", Admin = src.Hive == "HKLM",
                Name = name, Description = command,
                Operations = Fixed(new StartupOp(src.Hive, src.Approved, name))
            };
        }

        public static List<Tweak> StartupItems(ISystem s)
        {
            var list = new List<Tweak>();
            foreach (var src in RunSources)
                foreach (string name in s.Registry.ValueNames(src.Hive, src.Path).Where(n => n.Length > 0).OrderBy(n => n))
                    list.Add(Startup(src, name, Reg.Show(s.Registry.Read(src.Hive, src.Path, name))));
            return list;
        }

        static readonly string[][] Apps =
        {
            new[] { "Microsoft.BingNews", "News", "Microsoft News with ads." },
            new[] { "Microsoft.BingWeather", "Weather", "Weather app from Microsoft." },
            new[] { "Microsoft.MicrosoftSolitaireCollection", "Solitaire", "Card games with ads." },
            new[] { "Clipchamp.Clipchamp", "Clipchamp", "Simple video editor." },
            new[] { "Microsoft.WindowsFeedbackHub", "Feedback Hub", "Feedback to Microsoft." },
            new[] { "Microsoft.MicrosoftOfficeHub", "Microsoft 365", "Office start page. Word and Excel themselves stay installed." },
            new[] { "Microsoft.PowerAutomateDesktop", "Power Automate", "Automate workflows." },
            new[] { "Microsoft.Todos", "Microsoft To Do", "Task lists." },
            new[] { "Microsoft.WindowsMaps", "Maps", "Maps app from Microsoft." },
            new[] { "Microsoft.YourPhone", "Phone Link", "Connects your phone to the PC." },
            new[] { "Microsoft.People", "People", "Address book." }
        };

        public static List<Tweak> InstalledApps(ISystem s)
        {
            var installed = RemoveAppAction.Installed(s);
            return Apps.Where(a => installed.Contains(a[0])).Select(a => new Tweak
            {
                Id = "app|" + a[0], Area = Area.Debloat, Group = "Preinstalled apps", Name = a[1], Description = a[2],
                Note = "Can be reinstalled from the Microsoft Store.",
                Action = new RemoveAppAction(a[0], a[1])
            }).ToList();
        }

        /// <summary>Finds a function for a journal entry. Targets always come from the code, never from the file.</summary>
        public static Tweak ById(string id)
        {
            var hit = All().FirstOrDefault(t => t.Id == id || t.Choice == id);
            if (hit != null) return hit;
            if (id.StartsWith("spiel|")) return Game(id.Substring(6));
            string[] p = id.Split(new[] { '|' }, 3);
            if (p.Length != 3 || p[0] != "autostart") return null;
            var src = RunSources.FirstOrDefault(r => r.Tag == p[1]);
            return src == null ? null : Startup(src, p[2], "Startup entry");
        }
    }
}
