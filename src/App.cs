using System;
using System.IO;
using System.Reflection;
using System.Runtime.Versioning;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")] // without it WPF has no per-monitor scaling
[assembly: AssemblyTitle("VidDown")]
[assembly: AssemblyProduct("VidDown")]
[assembly: AssemblyDescription("Save videos from their links")]
[assembly: AssemblyVersion("1.1.3.0")]
[assembly: AssemblyFileVersion("1.1.3.0")]

namespace VidDown
{
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            // "--data folder" keeps everything there: a second VidDown for the tests, which knows nothing of the usual one.
            var apart = args.Length == 2 && args[0] == "--data"; var data = apart ? args[1] : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VidDown"); var name = @"Local\VidDown." + (apart ? "Test." + Path.GetFileName(data) + "." : ""); bool first;
            using (new Mutex(true, name + "Singleton", out first)) using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, name + "Show"))
            {
                if (!first) { Native.AllowSetForegroundWindow(-1); show.Set(); return 0; } // already open: that one comes to the front
                try { Run(show, data); return 0; }
                catch (Exception e) { Log.Write(e); MessageBox.Show(e.Message, "VidDown can't start", MessageBoxButton.OK, MessageBoxImage.Error); return 1; }
            }
        }

        static void Run(EventWaitHandle show, string data)
        {
            Directory.CreateDirectory(data); Log.File = Path.Combine(data, "log.txt");
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; app.DispatcherUnhandledException += (s, e) => { Log.Write(e.Exception); e.Handled = true; };
            app.Resources.MergedDictionaries.Add((ResourceDictionary)MainWindow.LoadXaml("Styles.xaml")); Theme.Apply(app.Resources);
            var here = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location); var library = new Library(data); var engine = new Engine(Path.Combine(here, "engine"), Path.Combine(data, "engine"));
            var downloads = new Downloads(engine, library, Path.Combine(data, "work"), a => app.Dispatcher.BeginInvoke(a)); var sharing = new Sharing(downloads, library, data, new MyAppsSdk.CloudOptions()); var main = new MainWindow(downloads, library, engine, sharing); var w = main.Window;

            var ending = Closing(main, downloads, sharing, app.Shutdown); app.SessionEnding += delegate { ending(); };

            UserPreferenceChangedEventHandler colours = (s, e) => { if (e.Category == UserPreferenceCategory.General) app.Dispatcher.BeginInvoke(new Action(() => { Theme.Apply(app.Resources); main.Colour(); })); };
            SystemEvents.UserPreferenceChanged += colours;
            var wait = ThreadPool.RegisterWaitForSingleObject(show, delegate { app.Dispatcher.BeginInvoke(new Action(() => { w.Show(); if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal; w.Activate(); })); }, null, -1, false);
            try { w.Show(); sharing.Start(); app.Run(); } finally { SystemEvents.UserPreferenceChanged -= colours; wait.Unregister(null); sharing.Dispose(); }
        }

        /// <summary>
        /// Closed while something is downloading or going up: the window goes, that is finished first, and then quit is called. Opening VidDown again shows the window.
        /// Gives what to call when Windows itself is ending.
        /// </summary>
        public static Action Closing(MainWindow main, Downloads downloads, Sharing sharing, Action quit)
        {
            var w = main.Window; var now = false; var look = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            look.Tick += delegate { if (w.IsVisible) look.Stop(); else if (!downloads.Busy && !sharing.Busy) { look.Stop(); quit(); } };
            w.Closing += (s, e) => { main.Remember(); if (!now && (downloads.Busy || sharing.Busy)) { e.Cancel = true; w.Hide(); look.Start(); } }; w.Closed += delegate { look.Stop(); quit(); };
            return () => now = true;
        }
    }
}
