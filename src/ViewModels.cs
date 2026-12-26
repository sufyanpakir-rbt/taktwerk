using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Taktwerk
{
    public abstract class Observable : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        protected void Raise([CallerMemberName] string name = null)
        {
            var h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(name));
        }
    }

    public class Command : ICommand
    {
        readonly Action _run;
        readonly Func<bool> _can;
        public Command(Action run, Func<bool> can = null) { _run = run; _can = can; }
        public bool CanExecute(object p) { return _can == null || _can(); }
        public void Execute(object p) { _run(); }
        public event EventHandler CanExecuteChanged
        {
            add { CommandManager.RequerySuggested += value; }
            remove { CommandManager.RequerySuggested -= value; }
        }
    }

    public class Chip { public string Text { get; set; } public string Kind { get; set; } }

    public abstract class Page : Observable
    {
        public string Title { get; protected set; }
        public string Subtitle { get; protected set; }
        public string Icon { get; protected set; }
        /// <summary>Small number next to the name in the sidebar. Empty means none.</summary>
        public virtual string Badge { get { return ""; } }
        public bool HasBadge { get { return Badge.Length > 0; } }
        public virtual void Shown() { }
        public virtual void ModeChanged() { }
    }

    // ------------------------------------------------------------------ one function

    public class TweakVM : Observable
    {
        readonly MainVM _main;
        readonly Tweak _t;
        TweakStatus _status;
        Outcome _outcome;
        bool _busy;

        public TweakVM(MainVM main, Tweak t, TweakStatus status)
        {
            _main = main; _t = t; _status = status;
            Chips = new List<Chip>();
            if (t.Risk == Risk.High) Chips.Add(new Chip { Text = "High risk", Kind = "danger" });
            if (t.Risk == Risk.Medium) Chips.Add(new Chip { Text = "Medium risk", Kind = "warning" });
            if (t.Admin) Chips.Add(new Chip { Text = "Admin rights", Kind = "plain" });
            if (t.Restart == Restart.Reboot) Chips.Add(new Chip { Text = "Restart needed", Kind = "plain" });
            if (t.Restart == Restart.SignOut) Chips.Add(new Chip { Text = "Sign in again", Kind = "plain" });
            if (t.Action != null) Chips.Add(new Chip { Text = "One-time action", Kind = "plain" });
            ApplyCommand = new Command(Apply, () => CanApply);
            RevertCommand = new Command(Revert, () => !_busy && _status.HasBackup);
        }

        public Tweak Tweak { get { return _t; } }
        public string Group { get { return _t.Group; } }
        public string Name { get { return _t.Name; } }
        public string Description { get { return _t.Description; } }
        public string Note { get { return _t.Note; } }
        public bool HasNote { get { return !string.IsNullOrEmpty(_t.Note); } }
        public List<Chip> Chips { get; private set; }
        public ICommand ApplyCommand { get; private set; }
        public ICommand RevertCommand { get; private set; }

        public string StatusKind
        {
            get { return _status.State == State.On ? "on" : _status.State == State.Mixed ? "mixed" : "off"; }
        }

        public string StatusText
        {
            get
            {
                if (_busy) return "One moment …";
                switch (_status.State)
                {
                    case State.On: return _status.HasBackup ? "Active" : "Already set this way";
                    case State.Mixed: return "Partly active";
                    case State.Off: return "Not active";
                    case State.Unavailable: return "Not available here";
                    default: return "";
                }
            }
        }

        public string Reason { get { return _status.State == State.Unavailable ? _status.Reason : null; } }
        public bool HasReason { get { return Reason != null; } }
        public string ApplyText { get { return _main.TestMode ? "Preview" : _t.Action != null ? "Run" : "Apply"; } }
        public string ApplyName { get { return ApplyText + ": " + Name; } }
        public string RevertText { get { return _main.TestMode ? "View revert" : "Revert"; } }
        public string RevertName { get { return RevertText + ": " + Name; } }
        public bool HasBackup { get { return _status.HasBackup; } }

        // Each row has one main button: an active item can be reverted, everything else is applied.
        bool RevertFirst { get { return _status.HasBackup && _status.State == State.On; } }
        public ICommand PrimaryCommand { get { return RevertFirst ? RevertCommand : ApplyCommand; } }
        public string PrimaryText { get { return RevertFirst ? RevertText : ApplyText; } }
        public string PrimaryName { get { return RevertFirst ? RevertName : ApplyName; } }
        public bool ShowPrimary { get { return RevertFirst || _status.State != State.Unavailable && (_status.State != State.On || _main.TestMode); } }
        public bool ShowRevert { get { return _status.HasBackup && !RevertFirst; } }
        public bool IsAccent { get { return IsLive && !RevertFirst; } }
        public bool ShowStatus { get { return _busy || _status.State == State.On || _status.State == State.Mixed; } }
        public bool ShowLine { get; set; }
        public bool IsLive { get { return !_main.TestMode; } }

        bool CanApply
        {
            get
            {
                if (_busy || _status.State == State.Unavailable) return false;
                return _main.TestMode || _status.State != State.On;
            }
        }

        public bool HasOutcome { get { return _outcome != null; } }
        public string OutcomeText { get { return _outcome == null ? null : _outcome.Message; } }
        public bool OutcomeFailed { get { return _outcome != null && !_outcome.Ok; } }
        public List<Change> Changes { get { return _outcome == null ? null : _outcome.Changes; } }

        void Apply()
        {
            bool ask = !_main.TestMode && (_t.Risk != Risk.Low || _t.Action is TempCleaner || _t.Action is RemoveAppAction);
            if (!ask) { Run(true); return; }
            _main.Ask(Name + "?", (_t.Description + " " + _t.Note).Trim(), ApplyText, () => Run(true));
        }

        void Revert() { Run(false); }

        async void Run(bool apply)
        {
            bool test = _main.TestMode;
            _busy = true; _outcome = null; Refresh();
            var engine = _main.Engine;
            // The button then switches to Revert. The pause stops a double click from triggering both.
            var pause = Task.Delay(test ? 0 : 500);
            var r = await Task.Run(() => apply ? engine.Apply(_t, test) : engine.Revert(_t, test));
            _status = await Task.Run(() => engine.Status(_t));
            await pause;
            _outcome = r; _busy = false; Refresh();
            _main.Log(test, Name, r.Message);
            if (!test) _main.Changed();
        }

        public void SetStatus(TweakStatus s) { _status = s; Refresh(); }

        public void ClearOutcome() { _outcome = null; Refresh(); }

        void Refresh()
        {
            Raise(null);
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public class GroupVM : Observable
    {
        List<TweakVM> _items = new List<TweakVM>();
        ToolVM _tool;
        public string Title { get; set; }
        public ToolVM Tool { get { return _tool; } set { _tool = value; Lines(); } }
        public List<TweakVM> Items { get { return _items; } set { _items = value; Lines(); Raise(); } }

        /// <summary>Divider line above every row except the first.</summary>
        void Lines() { for (int i = 0; i < _items.Count; i++) _items[i].ShowLine = i > 0 || _tool != null; }
    }

    // ------------------------------------------------------------------ tools above a group

    public class ToolRow { public string Name { get; set; } public string Value { get; set; } }

    public abstract class ToolVM : Observable
    {
        protected bool Busy;
        protected ToolVM() { Command = new Command(Run, () => !Busy); Rows = new List<ToolRow>(); }
        public string Title { get; protected set; }
        public string Text { get; protected set; }
        public string Button { get; protected set; }
        public string Message { get; protected set; }
        public bool HasMessage { get { return Message != null; } }
        public List<ToolRow> Rows { get; protected set; }
        public ICommand Command { get; private set; }
        protected abstract void Run();
        protected void Refresh() { Raise(null); CommandManager.InvalidateRequerySuggested(); }
    }

    public class DnsCompareVM : ToolVM
    {
        readonly MainVM _main;

        public DnsCompareVM(MainVM main)
        {
            _main = main;
            Title = "Which one is fastest for you?";
            Text = "Asks each server eight times for example.com. A fast DNS server opens web pages sooner, but it does not change your ping in games.";
            Button = "Compare DNS";
        }

        protected override async void Run()
        {
            Busy = true; Message = "Measuring …"; Rows = new List<ToolRow>(); Refresh();
            var system = _main.Engine.View;
            var results = await Task.Run(() =>
            {
                string now = system.DnsServers().FirstOrDefault();
                var list = new List<Tuple<string, double?>>();
                bool known = false;
                foreach (var p in Catalog.DnsProviders)
                {
                    bool active = now != null && (p.V4 + "," + p.V6).Split(',').Contains(now);
                    known |= active;
                    list.Add(Tuple.Create(p.Name + (active ? " (active now)" : ""), DnsProbe.Measure(p.V4.Split(',')[0])));
                }
                if (now != null && !known) list.Add(Tuple.Create("Your current server", DnsProbe.Measure(now)));
                return list;
            });
            Rows = results.OrderBy(r => r.Item2 ?? double.MaxValue)
                .Select(r => new ToolRow { Name = r.Item1, Value = r.Item2 == null ? "no response" : r.Item2.Value.ToString("0.0") + " ms" }).ToList();
            Message = null; Busy = false; Refresh();
        }
    }

    public class AddGameVM : ToolVM
    {
        readonly MainVM _main;
        readonly AreaVM _area;

        public AddGameVM(MainVM main, AreaVM area)
        {
            _main = main; _area = area;
            Title = "Add game";
            Text = "Choose the program file of the game, not the launcher from Steam or Epic.";
            Button = "Choose game …";
        }

        protected override void Run()
        {
            string file = _main.PickFile == null ? null : _main.PickFile();
            if (string.IsNullOrEmpty(file)) return;
            var t = Catalog.Game(file);
            if (t == null) Message = "This file cannot be used. Choose the EXE file of a game.";
            else Message = _area.Add(t) ? null : t.Name + " is already in the list.";
            Refresh();
        }
    }

    // ------------------------------------------------------------------ one area

    public class AreaVM : Page
    {
        readonly MainVM _main;
        readonly Area _area;
        bool _loading = true;
        int _run;

        public AreaVM(MainVM main, Area area, string title, string subtitle, string icon)
        {
            _main = main; _area = area; Title = title; Subtitle = subtitle; Icon = icon;
            Groups = new List<GroupVM>();
        }

        public List<GroupVM> Groups { get; private set; }
        public bool Loading { get { return _loading; } }

        public override async void Shown()
        {
            int run = ++_run;
            var engine = _main.Engine;
            if (Groups.Count == 0)
            {
                var data = await Task.Run(() =>
                {
                    var list = Catalog.All().Where(t => t.Area == _area).ToList();
                    if (_area == Area.Debloat)
                    {
                        list.AddRange(Catalog.StartupItems(engine.View));
                        list.AddRange(Catalog.InstalledApps(engine.View));
                    }
                    if (_area == Area.Extras)
                        list.AddRange(engine.Journal.All.Where(e => e.TweakId.StartsWith("spiel|")).Select(e => Catalog.ById(e.TweakId)).Where(t => t != null));
                    return list.Select(t => Tuple.Create(t, engine.Status(t))).ToList();
                });
                if (run != _run) return;
                Groups = data.Select(d => new TweakVM(_main, d.Item1, d.Item2)).GroupBy(v => v.Group)
                             .Select(g => new GroupVM { Title = g.Key, Items = g.ToList() }).ToList();
                if (_area == Area.Network) GroupFor("DNS servers").Tool = new DnsCompareVM(_main);
                if (_area == Area.Extras) GroupFor(Catalog.GameGroup).Tool = new AddGameVM(_main, this);
                _loading = false;
                Raise(null);
                return;
            }
            foreach (var vm in Groups.SelectMany(g => g.Items).ToList())
            {
                var item = vm;
                var s = await Task.Run(() => engine.Status(item.Tweak));
                if (run != _run) return;
                item.SetStatus(s);
            }
        }

        GroupVM GroupFor(string title)
        {
            var g = Groups.FirstOrDefault(x => x.Title == title);
            if (g == null) Groups.Add(g = new GroupVM { Title = title });
            return g;
        }

        public bool Add(Tweak t)
        {
            var g = GroupFor(t.Group);
            if (g.Items.Any(i => string.Equals(i.Tweak.Id, t.Id, StringComparison.OrdinalIgnoreCase))) return false;
            g.Items = g.Items.Concat(new[] { new TweakVM(_main, t, _main.Engine.Status(t)) }).ToList();
            return true;
        }

        public override void ModeChanged()
        {
            foreach (var vm in Groups.SelectMany(g => g.Items)) vm.ClearOutcome();
        }
    }

    // ------------------------------------------------------------------ Home

    public class HomeVM : Page
    {
        readonly MainVM _main;
        readonly DispatcherTimer _timer;
        readonly List<double> _cpu = new List<double>(), _ram = new List<double>();
        ulong _idle, _total;
        string _ping = "Not measured yet";
        bool _pinging;

        public HomeVM(MainVM main)
        {
            _main = main;
            Title = "Home"; Icon = "\uE80F"; Subtitle = "Your PC at a glance";
            var reg = main.Engine.View.Registry;
            Cpu = Text(reg.Read("HKLM", @"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString"));
            Gpu = string.Join(", ", Gpus(reg).ToArray());
            if (Gpu.Length == 0) Gpu = "not detected";
            var m = Memory();
            Ram = Math.Round(m.TotalPhys / 1073741824.0) + " GB";
            const string nt = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
            Windows = (main.Engine.View.Build >= 22000 ? "Windows 11 " : "Windows 10 ")
                    + Text(reg.Read("HKLM", nt, "DisplayVersion")) + " (Build " + main.Engine.View.Build + ")";
            Restore = new TweakVM(main, Catalog.RestorePoint(), new TweakStatus { State = State.Action }) { ShowLine = true };
            PingCommand = new Command(MeasurePing, () => !_pinging);
            HistoryCommand = new Command(main.ShowHistory);
            Tick();
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _timer.Tick += delegate { Tick(); };
            _timer.Start();
        }

        public string Cpu { get; private set; }
        public string Gpu { get; private set; }
        public string Ram { get; private set; }
        public string Windows { get; private set; }
        public TweakVM Restore { get; private set; }
        public ICommand PingCommand { get; private set; }
        public ICommand HistoryCommand { get; private set; }
        public double[] CpuHistory { get { return _cpu.ToArray(); } }
        public double[] RamHistory { get { return _ram.ToArray(); } }
        public string CpuNow { get { return Last(_cpu); } }
        public string RamNow { get { return Last(_ram); } }
        public string PingText { get { return _ping; } }

        public string ActiveText
        {
            get
            {
                int n = _main.Engine.Journal.All.Count;
                return n == 0 ? "The app has not changed anything yet."
                     : n == 1 ? "1 setting is active and can be reverted."
                     : n + " settings are active and can be reverted.";
            }
        }

        public override void Shown() { Raise("ActiveText"); }
        public override void ModeChanged() { Restore.ClearOutcome(); }

        static string Last(List<double> v) { return v.Count == 0 ? "–" : Math.Round(v[v.Count - 1]) + " %"; }
        static string Text(string s) { return Reg.IsMissing(s) ? "unknown" : Reg.Show(s).Trim(); }

        static IEnumerable<string> Gpus(IRegistry reg)
        {
            const string cls = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
            return reg.SubKeys("HKLM", cls).Where(k => k.Length == 4 && k.All(char.IsDigit))
                      .Select(k => reg.Read("HKLM", cls + "\\" + k, "DriverDesc")).Where(v => v.StartsWith("SZ:"))
                      .Select(v => v.Substring(3)).Where(v => !v.StartsWith("Microsoft")).Distinct();
        }

        void Tick()
        {
            FileTime i, k, u;
            if (GetSystemTimes(out i, out k, out u))
            {
                ulong idle = i.Value, total = k.Value + u.Value;
                if (_total != 0 && total > _total) Push(_cpu, 100.0 * (1.0 - (idle - _idle) / (double)(total - _total)));
                _idle = idle; _total = total;
            }
            Push(_ram, Memory().Load);
            Raise("CpuHistory"); Raise("CpuNow"); Raise("RamHistory"); Raise("RamNow");
        }

        static void Push(List<double> list, double v)
        {
            list.Add(Math.Max(0, Math.Min(100, v)));
            if (list.Count > 60) list.RemoveAt(0);
        }

        async void MeasurePing()
        {
            _pinging = true; _ping = "Measuring …"; Raise("PingText");
            _ping = await Task.Run(() =>
            {
                try
                {
                    var times = new List<long>();
                    using (var p = new Ping())
                        for (int n = 0; n < 5; n++)
                        {
                            var r = p.Send("1.1.1.1", 1000);
                            if (r.Status == IPStatus.Success) times.Add(r.RoundtripTime);
                        }
                    if (times.Count == 0) return "No response";
                    return times.OrderBy(x => x).ElementAt(times.Count / 2) + " ms, jitter " + (times.Max() - times.Min()) + " ms"
                         + (times.Count < 5 ? ", " + (5 - times.Count) + " of 5 lost" : "");
                }
                catch (PingException) { return "No connection"; }
            });
            _pinging = false; Raise("PingText");
            CommandManager.InvalidateRequerySuggested();
        }

        [StructLayout(LayoutKind.Sequential)]
        struct FileTime { public uint Low, High; public ulong Value { get { return ((ulong)High << 32) | Low; } } }

        [StructLayout(LayoutKind.Sequential)]
        struct MemoryStatus
        {
            public uint Length, Load;
            public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirtual, AvailVirtual, AvailExtended;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetSystemTimes(out FileTime idle, out FileTime kernel, out FileTime user);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GlobalMemoryStatusEx(ref MemoryStatus m);

        static MemoryStatus Memory()
        {
            var m = new MemoryStatus { Length = (uint)Marshal.SizeOf(typeof(MemoryStatus)) };
            GlobalMemoryStatusEx(ref m);
            return m;
        }
    }

    // ------------------------------------------------------------------ Journal

    public class EntryVM
    {
        public string Name { get; set; }
        public string Detail { get; set; }
        public string ButtonText { get; set; }
        public string ButtonName { get { return ButtonText + ": " + Name; } }
        public bool ShowLine { get; set; }
        public ICommand RevertCommand { get; set; }
    }

    public class HistoryVM : Page
    {
        readonly MainVM _main;
        bool _busy;

        public HistoryVM(MainVM main)
        {
            _main = main;
            Title = "Journal"; Icon = "\uE81C"; Subtitle = "What the app changed and how to revert it";
            Lines = new ObservableCollection<string>();
            RevertAllCommand = new Command(RevertAll, () => !_busy && !_main.TestMode && Entries.Count > 0);
        }

        public ObservableCollection<string> Lines { get; private set; }
        public bool NoLines { get { return Lines.Count == 0; } }
        public ICommand RevertAllCommand { get; private set; }
        public bool Empty { get { return Entries.Count == 0; } }
        public bool ShowTestHint { get { return _main.TestMode && Entries.Count > 0; } }
        public string Warning { get { return _main.Engine.Journal.Warning; } }
        public bool HasWarning { get { return Warning != null; } }

        public List<EntryVM> Entries
        {
            get
            {
                return _main.Engine.Journal.All.Reverse().Select((e, i) => new EntryVM
                {
                    Name = e.Name,
                    Detail = e.AppliedAt + " · " + (e.Values.Count == 1 ? "1 old value backed up" : e.Values.Count + " old values backed up"),
                    ButtonText = "Revert", ShowLine = i > 0,
                    RevertCommand = new Command(() => Revert(new[] { e }), () => !_busy && !_main.TestMode)
                }).ToList();
            }
        }

        public override string Badge
        {
            get { int n = _main.Engine.Journal.All.Count; return n == 0 ? "" : n.ToString(); }
        }

        public override void Shown() { Raise(null); }
        public override void ModeChanged() { Raise(null); }
        public void Update() { Raise("Badge"); Raise("HasBadge"); }

        public void Add(string line)
        {
            Lines.Insert(0, line);
            Raise("NoLines");
        }

        void RevertAll()
        {
            _main.Ask("Undo everything?", "The app restores all backed-up values.", "Undo everything",
                () => Revert(_main.Engine.Journal.All.Reverse().ToArray()));
        }

        async void Revert(Entry[] entries)
        {
            _busy = true;
            foreach (var e in entries)
            {
                var entry = e;
                var r = await Task.Run(() =>
                {
                    var t = Catalog.ById(entry.TweakId);
                    return t == null ? Outcome.Fail(false, "This function no longer exists in this version.") : _main.Engine.Revert(t, false);
                });
                _main.Log(false, entry.Name, r.Message);
            }
            _busy = false;
            _main.Changed();
            CommandManager.InvalidateRequerySuggested();
        }
    }

    // ------------------------------------------------------------------ Window

    public class MainVM : Observable
    {
        Page _page;
        bool _test = true, _dialog;
        Action _dialogAction;
        readonly HistoryVM _history;

        public MainVM(Engine engine)
        {
            Engine = engine;
            _history = new HistoryVM(this);
            Pages = new List<Page>
            {
                new HomeVM(this),
                new AreaVM(this, Area.Windows, "Windows", "Gaming, appearance, power and maintenance", "\uE770"),
                new AreaVM(this, Area.Network, "Network", "Bandwidth, latency and repair", "\uE839"),
                new AreaVM(this, Area.Debloat, "Cleanup", "Ads, services, startup and apps", "\uE74D"),
                new AreaVM(this, Area.Gpu, "Graphics", "Settings for the graphics card", "\uE7F4"),
                new AreaVM(this, Area.Extras, "Input", "Mouse, keyboard and priority for games", "\uE962"),
                _history
            };
            ToggleModeCommand = new Command(ToggleMode);
            ElevateCommand = new Command(delegate { Program.RestartElevated(); });
            DialogOkCommand = new Command(delegate { var a = _dialogAction; CloseDialog(); if (a != null) a(); });
            DialogCancelCommand = new Command(CloseDialog);
            Page = Pages[0];
        }

        public Engine Engine { get; private set; }
        public Func<string> PickFile { get; set; }
        public List<Page> Pages { get; private set; }
        public Page Page
        {
            get { return _page; }
            set { if (value == null || _page == value) return; _page = value; Raise(); value.Shown(); }
        }

        public bool TestMode { get { return _test; } }
        public string ModeTitle { get { return _test ? "Test mode" : "Live mode"; } }
        public string ModeText { get { return _test ? "Nothing is changed" : "Changes really take effect"; } }
        public string ModeButton { get { return _test ? "Turn on live mode" : "Back to test mode"; } }
        public bool NeedsElevation { get { return !_test && !Engine.View.IsAdmin; } }
        public ICommand ToggleModeCommand { get; private set; }
        public ICommand ElevateCommand { get; private set; }

        public bool DialogOpen { get { return _dialog; } }
        public bool DialogClosed { get { return !_dialog; } }
        public string DialogTitle { get; private set; }
        public string DialogText { get; private set; }
        public string DialogOk { get; private set; }
        public ICommand DialogOkCommand { get; private set; }
        public ICommand DialogCancelCommand { get; private set; }

        public void ShowHistory() { Page = _history; }

        public void Ask(string title, string text, string ok, Action action)
        {
            DialogTitle = title; DialogText = text; DialogOk = ok; _dialogAction = action; _dialog = true;
            RaiseDialog();
        }

        void CloseDialog() { _dialog = false; _dialogAction = null; RaiseDialog(); }

        void RaiseDialog()
        {
            foreach (string n in new[] { "DialogTitle", "DialogText", "DialogOk", "DialogOpen", "DialogClosed" }) Raise(n);
        }

        void ToggleMode()
        {
            if (!_test) { SetMode(true); return; }
            Ask("Turn on live mode?",
                "From then on, the buttons really change your PC. The app backs up every old value first so you can restore it. "
                + "One-time actions such as deleting temporary files cannot be undone.",
                "Turn on live mode", () => SetMode(false));
        }

        void SetMode(bool test)
        {
            _test = test;
            foreach (string n in new[] { "TestMode", "ModeTitle", "ModeText", "ModeButton", "NeedsElevation" }) Raise(n);
            foreach (var p in Pages) p.ModeChanged();
            CommandManager.InvalidateRequerySuggested();
        }

        public void Log(bool test, string name, string message)
        {
            _history.Add(DateTime.Now.ToString("HH:mm") + "  " + (test ? "Test" : "Live") + "  " + name + ": " + message);
        }

        /// <summary>After a real change, re-read all visible states.</summary>
        public void Changed() { Page.Shown(); _history.Update(); }
    }

    /// <summary>History from 0 to 100 percent, newest value on the right.</summary>
    public class Sparkline : FrameworkElement
    {
        public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register("Values", typeof(double[]), typeof(Sparkline),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register("Stroke", typeof(Brush), typeof(Sparkline),
            new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty GridProperty = DependencyProperty.Register("Grid", typeof(Brush), typeof(Sparkline),
            new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

        public double[] Values { get { return (double[])GetValue(ValuesProperty); } set { SetValue(ValuesProperty, value); } }
        public Brush Stroke { get { return (Brush)GetValue(StrokeProperty); } set { SetValue(StrokeProperty, value); } }
        public Brush Grid { get { return (Brush)GetValue(GridProperty); } set { SetValue(GridProperty, value); } }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 2) return;
            var line = new Pen(Grid, 1);
            foreach (double y in new[] { 0.5, Math.Round(h / 2) + 0.5, h - 0.5 }) dc.DrawLine(line, new Point(0, y), new Point(w, y));
            var v = Values;
            if (v == null || v.Length < 2) return;
            double step = w / 59.0;
            Func<int, Point> at = i => new Point(w - (v.Length - 1 - i) * step, 1 + (h - 2) * (1 - v[i] / 100.0));
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(at(0), false, false);
                for (int i = 1; i < v.Length; i++) c.LineTo(at(i), true, true);
            }
            g.Freeze();
            var area = new StreamGeometry();
            using (var c = area.Open())
            {
                c.BeginFigure(new Point(at(0).X, h), true, true);
                for (int i = 0; i < v.Length; i++) c.LineTo(at(i), false, false);
                c.LineTo(new Point(at(v.Length - 1).X, h), false, false);
            }
            area.Freeze();
            var fill = Stroke.Clone();
            fill.Opacity = 0.14;
            dc.DrawGeometry(fill, null, area);
            dc.DrawGeometry(null, new Pen(Stroke, 2) { LineJoin = PenLineJoin.Round }, g);
            dc.DrawEllipse(Stroke, null, at(v.Length - 1), 3.5, 3.5);
        }
    }
}
