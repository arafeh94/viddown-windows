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
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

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
            var downloads = new Downloads(engine, library, Path.Combine(data, "work"), a => app.Dispatcher.BeginInvoke(a)); var main = new MainWindow(downloads, library, engine); var w = main.Window; var ending = false;

            // Closed while something is downloading: the window goes, the downloads are finished first. Opening VidDown again shows it.
            w.Closing += (s, e) => { main.Remember(); if (!ending && downloads.Busy) { e.Cancel = true; w.Hide(); } }; w.Closed += delegate { app.Shutdown(); };
            downloads.Idle += delegate { if (!w.IsVisible) app.Shutdown(); }; app.SessionEnding += delegate { ending = true; };

            UserPreferenceChangedEventHandler colours = (s, e) => { if (e.Category == UserPreferenceCategory.General) app.Dispatcher.BeginInvoke(new Action(() => { Theme.Apply(app.Resources); main.Colour(); })); };
            SystemEvents.UserPreferenceChanged += colours;
            var wait = ThreadPool.RegisterWaitForSingleObject(show, delegate { app.Dispatcher.BeginInvoke(new Action(() => { w.Show(); if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal; w.Activate(); })); }, null, -1, false);
            try { w.Show(); app.Run(); } finally { SystemEvents.UserPreferenceChanged -= colours; wait.Unregister(null); }
        }
    }
}
