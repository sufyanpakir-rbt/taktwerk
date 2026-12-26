using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Threading;

[assembly: AssemblyTitle("Taktwerk")]
[assembly: AssemblyProduct("Taktwerk")]
[assembly: AssemblyDescription("Adjust Windows for games, with preview and undo")]
[assembly: AssemblyVersion("0.4.0.0")]

namespace Taktwerk
{
    public static class Program
    {
        const string Restarted = "--neustart";
        static Mutex _single;
        static EventWaitHandle _show;

        [STAThread]
        public static int Main(string[] args)
        {
            try { if (!IsFirst(args.Contains(Restarted))) return 0; }
            catch (UnauthorizedAccessException)
            {
                MessageBox.Show("Taktwerk is already running under another user.", "Taktwerk");
                return 1;
            }

            var app = new Application();
            app.DispatcherUnhandledException += (s, e) =>
            {
                MessageBox.Show("Unexpected error: " + e.Exception.Message + "\n\nValues that were already backed up stay in the journal.", "Taktwerk");
                e.Handled = true;
            };

            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Taktwerk");
            var engine = new Engine(new RealSystem(), new Journal(folder));
            var window = CreateWindow(new MainVM(engine));
            ThreadPool.RegisterWaitForSingleObject(_show, delegate
            {
                window.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
                    window.Activate();
                }));
            }, null, -1, false);
            return app.Run(window);
        }

        /// <summary>If the app is already running, a second start only brings its window to the front.</summary>
        static bool IsFirst(bool restarted)
        {
            // Grant rights explicitly, otherwise a normal start cannot reach an app that runs with admin rights.
            var me = WindowsIdentity.GetCurrent().User;
            var mutexRights = new MutexSecurity();
            mutexRights.AddAccessRule(new MutexAccessRule(me, MutexRights.FullControl, AccessControlType.Allow));
            var showRights = new EventWaitHandleSecurity();
            showRights.AddAccessRule(new EventWaitHandleAccessRule(me, EventWaitHandleRights.FullControl, AccessControlType.Allow));
            bool created;
            _single = new Mutex(false, "Local\\Taktwerk", out created, mutexRights);
            _show = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\Taktwerk.Zeigen", out created, showRights);
            // On a restart with admin rights, the old app may still be closing.
            try { if (_single.WaitOne(restarted ? 5000 : 0)) return true; }
            catch (AbandonedMutexException) { return true; }
            AllowSetForegroundWindow(-1);
            _show.Set();
            return false;
        }

        [DllImport("user32.dll")]
        static extern bool AllowSetForegroundWindow(int process);

        public static Window CreateWindow(MainVM vm)
        {
            Window window;
            using (var xaml = Assembly.GetExecutingAssembly().GetManifestResourceStream("MainWindow.xaml"))
                window = (Window)XamlReader.Load(xaml);
            window.DataContext = vm;
            vm.PickFile = () =>
            {
                var d = new Microsoft.Win32.OpenFileDialog { Title = "Choose game", Filter = "Programs (*.exe)|*.exe" };
                return d.ShowDialog(window) == true ? d.FileName : null;
            };
            window.SourceInitialized += delegate
            {
                int dark = 1;   // dark title bar; older Windows versions ignore this
                var handle = new WindowInteropHelper(window).Handle;
                DwmSetWindowAttribute(handle, 20, ref dark, 4);
                int color = 0x1A1715;   // title bar in the window color #15171A, byte order blue green red
                DwmSetWindowAttribute(handle, 35, ref color, 4);
            };
            var scroll = (ScrollViewer)window.FindName("Scroll");
            var cancel = (Button)window.FindName("DialogCancel");
            IInputElement before = null;
            vm.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName == "Page") scroll.ScrollToTop();
                if (e.PropertyName == "DialogTitle" && vm.DialogOpen) before = Keyboard.FocusedElement ?? before;
                if (e.PropertyName != "DialogClosed") return;
                // Keyboard focus moves into the dialog and back to the button that opened it.
                var target = vm.DialogOpen ? cancel : before;
                window.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate { if (target != null) target.Focus(); }));
            };
            return window;
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        public static void RestartElevated()
        {
            try
            {
                Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, Restarted) { UseShellExecute = true, Verb = "runas" });
            }
            catch (Win32Exception) { return; }   // Windows prompt was declined
            Application.Current.Shutdown();
        }
    }
}
