using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Taktwerk.Tests
{
    /// <summary>Drives the real window off screen. Live mode only runs against FakeSystem.</summary>
    static class UiProgram
    {
        class Errors : TraceListener
        {
            public readonly List<string> Lines = new List<string>();
            public override void Write(string m) { }
            public override void WriteLine(string m) { Lines.Add(m); }
        }

        static int _ok, _bad;
        static string _shots;

        static void Check(bool cond, string what)
        {
            if (cond) { _ok++; return; }
            _bad++;
            Console.WriteLine("FAILED  " + what);
        }

        static bool Wait(Func<bool> done, int ms)
        {
            var w = Stopwatch.StartNew();
            while (!done())
            {
                if (w.ElapsedMilliseconds > ms) return false;
                Pump(15);
            }
            Pump(40);
            return true;
        }

        static void Pump(int ms)
        {
            var frame = new DispatcherFrame();
            var t = new DispatcherTimer(TimeSpan.FromMilliseconds(ms), DispatcherPriority.Background, delegate { frame.Continue = false; }, Dispatcher.CurrentDispatcher);
            Dispatcher.PushFrame(frame);
            t.Stop();
        }

        static IEnumerable<DependencyObject> Tree(DependencyObject o)
        {
            yield return o;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
                foreach (var c in Tree(VisualTreeHelper.GetChild(o, i))) yield return c;
        }

        static string NameOf(Button b)
        {
            string n = AutomationProperties.GetName(b);
            return string.IsNullOrEmpty(n) ? b.Content as string ?? "" : n;
        }

        static List<Button> Buttons(Window w, string prefix)
        {
            return Tree(w).OfType<Button>().Where(b => b.IsVisible && NameOf(b).StartsWith(prefix)).ToList();
        }

        static void Invoke(Button b) { ((IInvokeProvider)new ButtonAutomationPeer(b).GetPattern(PatternInterface.Invoke)).Invoke(); }

        static void Click(Window w, string prefix)
        {
            var b = Buttons(w, prefix).FirstOrDefault();
            if (b == null) throw new InvalidOperationException("Button missing: " + prefix);
            Invoke(b);
            Pump(60);
        }

        static bool Shows(Window w, string text) { return Tree(w).OfType<TextBlock>().Any(t => t.IsVisible && t.Text.Contains(text)); }

        static void Snap(Window w, string name)
        {
            w.UpdateLayout();
            var bmp = new RenderTargetBitmap((int)w.ActualWidth, (int)w.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(w);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using (var f = File.Create(Path.Combine(_shots, name + ".png"))) png.Save(f);
        }

        static Window Open(ISystem s, string folder, out MainVM vm)
        {
            vm = new MainVM(new Engine(s, new Journal(folder)));
            var w = Taktwerk.Program.CreateWindow(vm);
            w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.Left = -8000; w.Top = 0; w.ShowActivated = false; w.ShowInTaskbar = false;
            w.Show();
            Pump(200);
            return w;
        }

        static void Go(MainVM vm, string title)
        {
            vm.Page = vm.Pages.Single(p => p.Title == title);
            var area = vm.Page as AreaVM;
            if (area != null) Check(Wait(() => !area.Loading, 20000), title + ": loads");
            Pump(150);
        }

        static List<TweakVM> Items(MainVM vm) { return ((AreaVM)vm.Page).Groups.SelectMany(g => g.Items).ToList(); }

        static void RealSystemInTestMode(string folder)
        {
            MainVM vm;
            var watch = Stopwatch.StartNew();
            var w = Open(new RealSystem(), folder, out vm);
            Console.WriteLine("Real PC, test mode. Window open after " + watch.ElapsedMilliseconds + " ms");
            Pump(2500);
            Snap(w, "real-start");
            int clicked = 0;
            foreach (string page in new[] { "Windows", "Network", "Cleanup", "Graphics", "Input" })
            {
                watch.Restart();
                Go(vm, page);
                long load = watch.ElapsedMilliseconds;
                Snap(w, "real-" + page);
                Check(Buttons(w, "Apply").Count + Buttons(w, "Run").Count == 0, page + ": no live button in test mode");
                watch.Restart();
                var usable = Buttons(w, "Preview").Where(b => b.IsEnabled).ToList();
                foreach (var b in usable) Invoke(b);
                clicked += usable.Count;
                Check(Wait(() => Items(vm).Count(i => i.HasOutcome) == usable.Count, 40000), page + ": every preview returns a result");
                foreach (var i in Items(vm).Where(i => i.OutcomeFailed)) Check(false, i.Name + ": " + i.OutcomeText);
                Console.WriteLine("  {0,-10} load {1} ms, {2} previews {3} ms", page, load, usable.Count, watch.ElapsedMilliseconds);
                if (page != "Cleanup") Snap(w, "real-" + page + "-preview");
            }
            Go(vm, "Network");
            Click(w, "Compare DNS");
            var tool = ((AreaVM)vm.Page).Groups.Single(g => g.Tool != null).Tool;
            Check(Wait(() => tool.Rows.Count > 0, 20000), "DNS comparison returns a result");
            foreach (var r in tool.Rows) Console.WriteLine("  DNS " + r.Name + ": " + r.Value);
            ((ScrollViewer)w.FindName("Scroll")).ScrollToVerticalOffset(560); Pump(100);
            Snap(w, "real-dns");
            Go(vm, "Journal");
            var h = (HistoryVM)vm.Page;
            Check(h.Lines.Count == clicked && h.Lines.All(l => l.Contains("  Test  ")), "Journal shows " + clicked + " tests");
            Check(vm.Engine.Journal.All.Count == 0 && !File.Exists(Path.Combine(folder, "journal.json")), "no backup file is created in test mode");
            var cpu = Process.GetCurrentProcess().TotalProcessorTime;
            Pump(3000);
            double load1 = (Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalMilliseconds / 30.0;
            Console.WriteLine("  Idle: " + load1.ToString("0.0") + " % of one CPU core");
            Check(load1 < 15, "app is quiet when idle");
            w.Close();
        }

        static void LiveModeOnFakeSystem(string folder)
        {
            var f = FakeSystem.Create(1);
            f.Set("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Run", "Example program", "SZ:C:\\Example\\example.exe");
            foreach (string id in new[] { "48e6b7a6-50f5-4782-a5d4-53bb8f07e226", "ee12f906-d277-404b-b6da-e5fa1a576df5" }) f.Ac[Power.High + id] = 1;
            string before = f.Dump();
            MainVM vm;
            var w = Open(f, folder, out vm);

            Click(w, "Turn on live mode");
            Check(vm.DialogOpen && Shows(w, "Turn on live mode?"), "live mode asks first");
            Check(!Buttons(w, "Measure ping")[0].IsEnabled, "background is locked while the question is open");
            Snap(w, "live-question");
            Click(w, "Cancel");
            Check(vm.TestMode && !vm.DialogOpen, "cancel stays in test mode");
            Click(w, "Turn on live mode");
            Invoke(Buttons(w, "Turn on live mode").Last());
            Pump(80);
            Check(!vm.TestMode && Shows(w, "Changes really take effect"), "live mode is on");

            Go(vm, "Windows");
            Click(w, "Apply: Turn on Game Mode");
            Check(Wait(() => vm.Engine.Journal.All.Count == 1, 3000), "apply backs up the old value");
            Wait(() => Items(vm)[0].HasOutcome, 3000); Pump(60);
            Check(f.Read("HKCU", @"Software\Microsoft\GameBar", "AutoGameModeEnabled") == "DWORD:1", "apply writes the value");
            Check(Items(vm)[0].StatusText == "Active" && Buttons(w, "Revert: Turn on Game Mode").Count == 1, "card shows Active and Revert");
            Check(Buttons(w, "Apply: Turn on Game Mode").Count == 0, "active item has only one button");
            Check(vm.Pages.Last().Badge == "1", "sidebar shows the number of active changes");
            Snap(w, "live-applied");
            // Double click: the second click must not revert straight away.
            var twice = Buttons(w, "Apply: Open menus")[0];
            Invoke(twice); Pump(120);
            Check(!twice.IsEnabled, "button is briefly locked");
            Check(Wait(() => Items(vm).Single(i => i.Name.StartsWith("Open menus")).StatusText == "Active", 3000), "menus are active");
            Click(w, "Revert: Open menus");
            Check(Wait(() => Items(vm).Single(i => i.Name.StartsWith("Open menus")).StatusText == "Not active", 3000), "the same button reverts");

            f.FailAtWrite = f.Writes + 1;
            string mid = f.Dump();
            Click(w, "Apply: Turn off background recording");
            Check(Wait(() => Items(vm)[1].HasOutcome, 3000) && Items(vm)[1].OutcomeFailed && f.Dump() == mid, "error is shown and rolled back");
            f.FailAtWrite = -1;

            Go(vm, "Cleanup");
            var scroll = (ScrollViewer)w.FindName("Scroll");
            scroll.ScrollToVerticalOffset(700); Pump(60);
            int writes = f.Writes;
            Click(w, "Apply: Turn off print spooler");
            Check(vm.DialogOpen && f.Writes == writes, "medium risk asks first");
            Click(w, "Cancel");
            Check(f.Writes == writes, "cancel changes nothing");
            Click(w, "Apply: Turn off print spooler");
            Invoke(Buttons(w, "Apply").Last());
            Check(Wait(() => vm.Engine.Journal.Find("drucker") != null && f.Read("Spooler").Start == 4, 3000), "after confirmation the print spooler is off");
            Click(w, "Apply: Example program");
            Check(Wait(() => vm.Engine.Journal.All.Count == 3, 3000), "startup entry turned off");
            Pump(150);

            Go(vm, "Journal");
            Check(scroll.VerticalOffset == 0, "new page starts at the top");
            Snap(w, "live-journal");
            Click(w, "Revert: Turn off print spooler");
            Check(Wait(() => vm.Engine.Journal.Find("drucker") == null, 3000), "revert individually");

            Go(vm, "Network");
            foreach (string name in new[] { "Cloudflare", "Quad9" })
            {
                Click(w, "Apply: DNS via " + name);
                Invoke(Buttons(w, "Apply").Last());
                Check(Wait(() => Items(vm).Single(i => i.Name == "DNS via " + name).StatusText == "Active", 3000), name + " becomes active");
            }
            Check(Wait(() => Items(vm).Single(i => i.Name == "DNS via Cloudflare").StatusText == "Not active", 3000), "the old DNS choice shows Not active");
            Check(Buttons(w, "Revert: DNS").Count == 1, "only the active DNS choice has Revert");

            Go(vm, "Input");
            vm.PickFile = () => @"C:\Windows\notepad.exe";
            Click(w, "Choose game");
            Check(Shows(w, "This file cannot be used"), "Windows programs are rejected");
            vm.PickFile = () => @"D:\Games\Example.exe";
            Click(w, "Choose game");
            Click(w, "Choose game");
            Check(Items(vm).Count(i => i.Name == "Example.exe") == 1 && Shows(w, "is already in the list"), "a game appears only once in the list");
            Click(w, "Apply: Example.exe");
            Invoke(Buttons(w, "Apply").Last());
            Check(Wait(() => Items(vm).Single(i => i.Name == "Example.exe").StatusText == "Active", 3000), "priority for a game set");
            scroll.ScrollToBottom(); Pump(80);
            Snap(w, "live-game");

            // Click everything at once while the UI reads the journal.
            Go(vm, "Windows");
            foreach (var b in Buttons(w, "Apply").Where(b => b.IsEnabled).ToList()) Invoke(b);
            Check(Wait(() => Items(vm).Where(i => i.Tweak.Action == null).All(i => i.StatusKind == "on"), 8000), "many clicks at once all go through");
            foreach (var i in Items(vm).Where(i => i.Tweak.Action == null && i.StatusKind != "on")) Console.WriteLine("  open: " + i.Name + ": " + i.StatusText + ", " + (i.Reason ?? i.OutcomeText));
            Go(vm, "Journal");
            Click(w, "Undo everything");
            Check(vm.DialogOpen, "Undo everything asks first");
            Invoke(Buttons(w, "Undo everything").Last());
            Check(Wait(() => vm.Engine.Journal.All.Count == 0, 8000), "journal is empty");
            Pump(200);
            Check(f.Dump() == before, "system is exactly as before");
            w.Close();
        }

        static void WithoutAdmin(string folder)
        {
            var f = FakeSystem.Create(1); f.Admin = false; f.Ethernet = new string[0];
            MainVM vm;
            var w = Open(f, folder, out vm);
            Click(w, "Turn on live mode");
            Invoke(Buttons(w, "Turn on live mode").Last());
            Pump(80);
            Check(Buttons(w, "Restart as administrator").Count == 1, "notice about missing admin rights");
            Go(vm, "Network");
            Check(Buttons(w, "Apply: Send small packets").Count == 0 && Shows(w, "No active LAN cable found."), "locked without LAN cable, with reason");
            Click(w, "Apply: Do not send updates");
            Check(Wait(() => Items(vm)[0].HasOutcome, 3000) && Items(vm)[0].OutcomeFailed && f.Writes == 0, "nothing is changed without admin rights");
            Snap(w, "live-no-admin");
            w.Width = w.MinWidth; w.Height = w.MinHeight; Pump(150);
            Snap(w, "live-small-window");
            w.Close();
        }

        [STAThread]
        static int Main()
        {
            Console.OutputEncoding = Encoding.UTF8;
            _shots = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "bilder");
            Directory.CreateDirectory(_shots);
            string root = Path.Combine(Path.GetTempPath(), "taktwerk-ui-" + Guid.NewGuid().ToString("N"));
            PresentationTraceSources.Refresh();
            var errors = new Errors();
            PresentationTraceSources.DataBindingSource.Listeners.Add(errors);
            PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Warning;
            try
            {
                foreach (var test in new Action<string>[] { RealSystemInTestMode, LiveModeOnFakeSystem, WithoutAdmin })
                {
                    try { test(Path.Combine(root, test.Method.Name)); }
                    catch (Exception ex) { _bad++; Console.WriteLine("CRASH " + test.Method.Name + ": " + ex); }
                }
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
            Check(errors.Lines.Count == 0, errors.Lines.Count + " binding errors, first: " + errors.Lines.FirstOrDefault());
            Console.WriteLine(_ok + " UI checks passed, " + _bad + " failed.");
            return _bad == 0 ? 0 : 1;
        }
    }
}
