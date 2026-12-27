using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace VidDown
{
    /// <summary>The one window. Its layout is in Window.xaml; this fills it in and answers the buttons and keys.</summary>
    public sealed class MainWindow
    {
        public readonly Window Window; readonly Downloads downloads; readonly Library library; readonly Engine engine; readonly Sharing sharing; Session session; bool drawing, updating; string updateNote;
        /// <summary>Opens a file, a folder or a text. The tests put their own in place.</summary>
        public Action<string> OpenFile = f => { using (Process.Start(new ProcessStartInfo(f) { UseShellExecute = true })) { } };
        public Action<string> ShowInFolder = Native.ShowInFolder;

        readonly TextBox address; readonly ListBox rows, picks; readonly Border panel;
        T Get<T>(string name) where T : class { return (T)Window.FindName(name); }
        Button B(string name) { return Get<Button>(name); }
        static void Show(object e, bool yes) { ((UIElement)e).Visibility = yes ? Visibility.Visible : Visibility.Collapsed; }

        public static object LoadXaml(string name) { using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)) return XamlReader.Load(s); }

        public MainWindow(Downloads downloads, Library library, Engine engine, Sharing sharing)
        {
            this.downloads = downloads; this.library = library; this.engine = engine; this.sharing = sharing; Window = (Window)LoadXaml("Window.xaml");
            address = Get<TextBox>("Address"); rows = Get<ListBox>("Rows"); picks = Get<ListBox>("Picks"); panel = Get<Border>("Panel");
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Icon.png")) Get<Image>("Logo").Source = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);

            B("Down").Click += delegate { Window.WindowState = WindowState.Minimized; }; B("Exit").Click += delegate { Window.Close(); };
            B("Max").Click += delegate { Window.WindowState = Window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; };
            Window.StateChanged += delegate { Fit(); }; Window.DpiChanged += delegate { Fit(); }; Window.SourceInitialized += delegate { Colour(); }; Window.PreviewKeyDown += Keys; Window.Activated += delegate { downloads.Refresh(); };

            address.TextChanged += delegate { Typed(); }; address.GotKeyboardFocus += delegate { Edge(); }; address.LostKeyboardFocus += delegate { Edge(); };
            B("Paste").Click += delegate { Paste(); }; B("Clear").Click += delegate { CloseSession(); address.Focus(); }; B("Gear").Click += delegate { Settings(true); }; B("Back").Click += delegate { Settings(false); };
            foreach (var n in new[] { "Stop", "Shut", "Cancel" }) B(n).Click += delegate { CloseSession(); address.Focus(); };
            B("Go").Click += delegate { Download(); }; B("Again").Click += delegate { Again(); };
            B("All").Click += delegate { var on = session.Picks.Any(p => p.CanTick && !p.Ticked); foreach (var p in session.Picks) if (p.CanTick) p.Ticked = on; picks.Items.Refresh(); Draw(); };
            Get<RadioButton>("AsVideo").Checked += delegate { Kind(false); }; Get<RadioButton>("AsAudio").Checked += delegate { Kind(true); };
            picks.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(delegate { Draw(); }));

            rows.ItemsSource = downloads.Rows; rows.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) => { var r = Of(e.OriginalSource); if (r != null) Act(r); }));
            rows.PreviewMouseRightButtonDown += (s, e) => { var r = Of(e.OriginalSource); if (r != null) rows.SelectedItem = r; }; rows.ContextMenu = new ContextMenu(); rows.ContextMenuOpening += Menu;
            downloads.Rows.CollectionChanged += (s, e) => { if (e.Action != NotifyCollectionChangedAction.Move) Nothing(); }; sharing.Changed += Account; Account();
            downloads.Looked += s => { if (s == session) Draw(); };

            B("SignIn").Click += async delegate { await sharing.SignIn(); }; B("Join").Click += async delegate { await sharing.SignIn(); }; B("Account").Click += async delegate { if (!sharing.SignedIn) await sharing.SignIn(); else { B("Account").IsEnabled = false; try { await sharing.SignOut(); } finally { B("Account").IsEnabled = true; } } };
            Get<CheckBox>("Share").IsChecked = sharing.On; Get<CheckBox>("Share").Click += delegate { sharing.On = Get<CheckBox>("Share").IsChecked == true; };
            B("Change").Click += delegate { Change(); }; B("Update").Click += async delegate { await Update(); }; B("Licences").Click += delegate { OpenFile(Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "COMPONENTS.txt")); };
            Get<TextBlock>("AppVersion").Text = "Version " + Assembly.GetExecutingAssembly().GetName().Version.ToString(3); Place();
        }

        // ---- The window

        public void Colour() { var h = new WindowInteropHelper(Window).Handle; if (h != IntPtr.Zero) Native.Frame(h, Theme.Dark, ((SolidColorBrush)Window.FindResource("Edge")).Color); }
        void Fit()
        {
            var big = Window.WindowState == WindowState.Maximized; Get<Grid>("Root").Margin = new Thickness(big ? Native.Over(VisualTreeHelper.GetDpi(Window).PixelsPerInchX) : 0); // a maximized window goes over the edges of the screen
            B("Max").Tag = Geometry.Parse(big ? "M.5 2.5H7.5V9.5H.5zM2.5 2.5V.5H9.5V7.5H7.5" : "M.5 .5H9.5V9.5H.5z"); AutomationProperties.SetName(B("Max"), big ? "Restore" : "Maximize");
        }
        void Place()
        {
            var s = library.Settings; double w = s.Number("width"), h = s.Number("height"), x = s.Number("left"), y = s.Number("top"); if (w < 300 || h < 200) return;
            Window.Width = w; Window.Height = h; var all = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            if (all.Contains(new Point(x + 60, y + 20)) && all.Contains(new Point(x + w - 60, y + 20))) { Window.WindowStartupLocation = WindowStartupLocation.Manual; Window.Left = x; Window.Top = y; } // else that screen is gone
            if (s.Yes("maximized")) Window.WindowState = WindowState.Maximized;
        }
        public void Remember()
        {
            var b = Window.RestoreBounds; if (b.IsEmpty) return; var s = library.Settings;
            s["left"] = b.Left; s["top"] = b.Top; s["width"] = b.Width; s["height"] = b.Height; s["maximized"] = Window.WindowState == WindowState.Maximized; library.SaveSettings();
        }

        void Keys(object sender, KeyEventArgs e)
        {
            var home = Get<Grid>("Home").IsVisible; var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            if (e.Key == Key.Escape) { if (!home) Settings(false); else if (session != null || address.Text != "") { CloseSession(); address.Focus(); } else return; }
            else if (home && ctrl && e.Key == Key.V && (!address.IsKeyboardFocused || address.Text == "")) Paste();
            else if (home && ctrl && e.Key == Key.L) { address.Focus(); address.SelectAll(); }
            else if (home && e.Key == Key.Enter && address.IsKeyboardFocused) { if (session == null) Look(true); else if (B("Go").IsVisible && B("Go").IsEnabled) Download(); }
            else if (rows.IsKeyboardFocusWithin && rows.SelectedItem != null && e.Key == Key.Enter) Act((Row)rows.SelectedItem);
            else if (rows.IsKeyboardFocusWithin && rows.SelectedItem != null && e.Key == Key.Delete) { var r = (Row)rows.SelectedItem; if (r.State == State.Saved) downloads.DeleteHere(r); else downloads.Remove(r); }
            else return;
            e.Handled = true;
        }

        // ---- The field and what is behind the link

        void Edge() { Get<Border>("Field").SetResourceReference(Border.BorderBrushProperty, address.IsKeyboardFocused || session != null ? "Act" : "Bd"); }
        int length;
        void Typed()
        {
            var t = address.Text; var pasted = t.Length > length + 5; length = t.Length; Show(Get<object>("Hint"), t == ""); Show(B("Paste"), t == ""); Show(B("Clear"), t != ""); Show(Get<object>("Wrong"), false);
            if (drawing) return; if (session != null) { downloads.Close(session); session = null; Draw(); }
            if (pasted) Look(true); // typed ones wait for Enter: half a link can be a link too
        }
        void Paste()
        {
            string t = null; try { t = Clipboard.GetText(); } catch (System.Runtime.InteropServices.ExternalException e) { Log.Write(e.Message); }
            t = (t ?? "").Trim(); length = 0; address.Text = ""; address.Focus(); address.Text = t.Length > 100000 ? t.Substring(0, 100000) : t; address.CaretIndex = address.Text.Length; if (session == null) Look(true);
        }
        /// <summary>Looks at what is in the field now.</summary>
        void Look(bool say)
        {
            var links = Links.Find(address.Text); if (links.Count == 0) { Show(Get<object>("Wrong"), say); return; }
            downloads.Close(session); session = downloads.Look(links); updateNote = null; Draw(); Edge();
        }
        void CloseSession() { downloads.Close(session); session = null; drawing = true; address.Text = ""; drawing = false; length = 0; Draw(); Edge(); }
        void Kind(bool audio) { if (!drawing && session != null) { session.Audio = audio; Draw(); } }
        void Download() { if (session == null || session.Chosen.Count == 0) return; downloads.Start(session); var s = session; session = null; CloseSession(); address.Focus(); rows.ScrollIntoView(downloads.Rows[0]); }
        async void Again()
        {
            var p = session.Picks[0].Problem; if (p != Problem.Changed || updateNote != null) { updateNote = null; downloads.Again(session); return; }
            var s = session; var newer = await Update(); if (s != session) return; if (newer == true) downloads.Again(s); else { updateNote = newer == null ? "The update didn't work. Check your connection." : "There is no newer version yet. Try again in a few days."; Draw(); }
        }

        void Draw()
        {
            drawing = true; try { DrawPanel(); } finally { drawing = false; }
        }
        void DrawPanel()
        {
            var s = session; Show(panel, s != null); if (s == null) { picks.ItemsSource = null; Pulse(false); return; }
            var found = s.Picks.Where(p => p.Video != null).ToList(); var looking = found.Count == 0 && s.Picks.Any(p => p.Looking); var refused = found.Count == 0 && !looking;
            Show(Get<object>("Looking"), looking); Pulse(looking); Show(Get<object>("Refused"), refused); panel.MinHeight = refused ? 104 : 220; Show(Get<object>("Ready"), found.Count > 0);
            if (refused)
            {
                var p = s.Picks[0].Problem; Get<TextBlock>("WhyTitle").Text = p.Title; Get<TextBlock>("Why").Text = updateNote ?? p.Text; Show(B("Again"), p.Again);
                B("Again").Content = updating ? "Updating\u2026" : p == Problem.Changed && updateNote == null ? "Update" : "Retry"; B("Again").IsEnabled = !updating; return;
            }
            if (looking) return;
            var one = s.Picks.Count == 1; var v = found[0].Video; var chosen = s.Chosen;
            Get<TextBlock>("Title").Text = one ? v.Title : s.Picks.Count + " videos"; Get<TextBlock>("Sub").Text = one ? v.Sub : string.Join(", ", s.Picks.Select(p => p.Link.Site.ToString()).Distinct());
            Show(Get<object>("Shot"), one); var pic = v.Jpeg == null ? null : new ImageSourceConverter().ConvertFrom(v.Jpeg) as ImageSource; if (pic != null) Get<Border>("Shot").Background = new ImageBrush(pic) { Stretch = Stretch.UniformToFill }; else Get<Border>("Shot").SetResourceReference(Border.BackgroundProperty, "Soft");
            Show(picks, !one); if (!one && !(picks.ItemsSource is List<Pick> && ((List<Pick>)picks.ItemsSource).SequenceEqual(s.Picks))) picks.ItemsSource = s.Picks; if (!one && s.Picks.Any(p => p.Looking || p.Problem != null)) picks.Items.Refresh();
            Show(B("All"), !one); B("All").Content = s.Picks.Any(p => p.CanTick && !p.Ticked) ? "Select all" : "Select none";
            var audio = found.Any(p => p.Video.Audio != null || p.Video.Info == null); Get<RadioButton>("AsAudio").IsEnabled = audio; if (!audio) s.Audio = false; Get<RadioButton>("AsAudio").IsChecked = s.Audio; Get<RadioButton>("AsVideo").IsChecked = !s.Audio;
            Sizes(s, one ? v : null, chosen); B("Go").IsEnabled = chosen.Count > 0;
        }

        /// <summary>One video: the sizes it has. Several: the same names, and each video gets the closest it has.</summary>
        void Sizes(Session s, Video one, List<Pick> chosen)
        {
            var all = new List<KeyValuePair<int, string[]>>(); Func<long?, string> size = b => b == null ? "" : Words.Size(b.Value);
            if (s.Audio) all.Add(new KeyValuePair<int, string[]>(s.Tier, new[] { "Best, M4A", size(Sum(s, chosen, s.Tier)) }));
            else if (one != null && one.Info != null)
            {
                foreach (var c in one.Choices.Where(c => c.Key != Media.Larger).Concat(one.Choices.Where(c => c.Key == Media.Larger))) all.Add(new KeyValuePair<int, string[]>(c.Key, new[] { Media.Name(c.Key, c.Value.Side), size(c.Value.Bytes) }));
            }
            else for (var i = 0; i < 3; i++) all.Add(new KeyValuePair<int, string[]>(i, new[] { Media.Name(i, Media.Most[i]), size(Sum(s, chosen, i)) }));
            if (!s.Audio && all.All(a => a.Key != s.Tier)) s.Tier = 0;
            var grid = Get<UniformGrid>("Sizes"); grid.Columns = Math.Max(3, all.Count);
            var same = grid.Children.Count == all.Count && all.Select((a, i) => a.Key.Equals(((RadioButton)grid.Children[i]).DataContext)).All(x => x);
            if (!same) { grid.Children.Clear(); foreach (var a in all) { var tier = a.Key; var b = new RadioButton { Style = (Style)Window.FindResource("Size"), GroupName = "size", DataContext = a.Key }; b.Checked += delegate { if (!drawing && session != null) { session.Tier = tier; Draw(); } }; grid.Children.Add(b); } }
            for (var i = 0; i < all.Count; i++) { var b = (RadioButton)grid.Children[i]; b.Content = all[i].Value[0]; b.Tag = all[i].Value[1]; b.IsChecked = s.Audio || all[i].Key == s.Tier; AutomationProperties.SetName(b, string.Join(", ", all[i].Value.Where(t => t != ""))); }
        }
        static long? Sum(Session s, List<Pick> chosen, int tier) { long all = 0; if (chosen.Count == 0) return null; foreach (var p in chosen) { var c = p.Video.At(tier, s.Audio); if (c == null || c.Bytes == null) return null; all += c.Bytes.Value; } return all; }

        bool pulsing;
        void Pulse(bool on)
        {
            if (on == pulsing) return; pulsing = on; if (on) AutomationProperties.SetName(panel, "Looking for the video");
            Get<Grid>("Bones").BeginAnimation(UIElement.OpacityProperty, on && SystemParameters.ClientAreaAnimation ? new DoubleAnimation(1, .5, TimeSpan.FromSeconds(.8)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever } : null);
        }

        // ---- The list

        static Row Of(object source) { var e = source as FrameworkElement; return e == null ? null : e.DataContext as Row; }
        void Act(Row r) { if (r.Busy) downloads.Cancel(r); else if (r.State == State.Failed) downloads.Retry(r); else if (r.State == State.Away) sharing.Download(r); else OpenRow(r); }
        void OpenRow(Row r)
        {
            if (!File.Exists(r.File)) { downloads.Refresh(); if (downloads.Rows.Contains(r)) r.Note = "The folder isn't there now"; return; }
            try { OpenFile(r.File); } catch (System.ComponentModel.Win32Exception e) { Log.Write(e.Message); r.Note = "No app can open it"; }
        }
        void Menu(object sender, ContextMenuEventArgs e)
        {
            var r = Of(e.OriginalSource) ?? rows.SelectedItem as Row; if (r == null) { e.Handled = true; return; }
            var m = rows.ContextMenu; m.Items.Clear();
            Action<string, string, Action, bool> item = (text, icon, what, bad) => { var i = new MenuItem { Header = text, Tag = Window.FindResource("i-" + icon) }; if (bad) i.SetResourceReference(Control.ForegroundProperty, "Bad"); i.Click += delegate { what(); }; m.Items.Add(i); };
            if (r.Busy) item("Cancel", "close", () => downloads.Cancel(r), false);
            else if (r.State == State.Failed) { item("Retry", "retry", () => downloads.Retry(r), false); item("Remove", "close", () => downloads.Remove(r), false); }
            else if (r.State == State.Away) { item("Download", "cloud", () => sharing.Download(r), false); item("Stop sharing", "unshare", () => sharing.Stop(r), false); }
            else { item("Open", "play", () => OpenRow(r), false); item("Show in folder", "folder", () => ShowInFolder(r.File), false); if (r.Cloud != null || r.Upload != null) item("Stop sharing", "unshare", () => sharing.Stop(r), false); item("Delete here", "bin", () => downloads.DeleteHere(r), true); }
        }

        // ---- The account

        void Nothing() { var none = downloads.Rows.Count == 0; Show(Get<object>("Empty"), none && sharing.SignedIn); Show(Get<object>("Welcome"), none && !sharing.SignedIn); Show(Get<object>("Invite"), !none && !sharing.SignedIn && sharing.Open); }
        bool known;
        void Account()
        {
            bool on = sharing.SignedIn, asking = sharing.SigningIn; Nothing(); var about = sharing.Problem ?? (asking ? "My Apps is asking you now." : sharing.HasMyApps ? "Your videos, on all your devices." : "Sharing needs My Apps on this PC."); if (on != known) { Get<TextBlock>("SpaceText").Text = "\u2026"; Get<ProgressBar>("SpaceBar").Value = 0; }
            Get<TextBlock>("WelcomeText").Text = about; Get<TextBlock>("SignInText").Text = asking ? "Cancel" : sharing.HasMyApps ? "Sign in with My Apps" : "Get My Apps"; AutomationProperties.SetName(B("SignIn"), Get<TextBlock>("SignInText").Text);
            Get<TextBlock>("Who").Text = on ? sharing.Name : "My Apps"; Get<TextBlock>("Mail").Text = on ? sharing.Email : about; B("Account").Content = on ? "Sign out" : asking ? "Cancel" : sharing.HasMyApps ? "Sign in" : "Get";
            Get<TextBlock>("InviteText").Text = sharing.Problem ?? (asking ? about : "See the videos from your phone"); if (!on) B("Join").Content = B("Account").Content;
            Show(Get<object>("Badge"), on); Get<TextBlock>("Letter").Text = on && sharing.Name != "" ? System.Globalization.StringInfo.GetNextTextElement(sharing.Name).ToUpper() : ""; Show(Get<object>("ShareCard"), on && sharing.Open); Show(Get<object>("SpaceCard"), on && sharing.Open);
            if (on && !known && Get<Grid>("SettingsPage").IsVisible) Space(); known = on;
        }
        async void Space()
        {
            var s = await sharing.Space(); if (!sharing.SignedIn || !sharing.Open) return; const double gb = 1 << 30; if (s == null) { Get<TextBlock>("SpaceText").Text = "Can't connect now"; return; }
            Get<TextBlock>("SpaceText").Text = (s.Used / gb).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " of " + (s.Limit / gb).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " GB"; Get<ProgressBar>("SpaceBar").Value = s.Limit > 0 ? Math.Min(1, (double)s.Used / s.Limit) : 0;
        }

        // ---- Settings

        void Settings(bool open)
        {
            Show(Get<object>("SettingsPage"), open); Show(Get<object>("Home"), !open); if (!open) { B("Gear").Focus(); return; }
            Get<TextBlock>("Where").Text = Short(library.Folder); if (sharing.SignedIn) Space(); if (!updating) SupportText(""); B("Back").Focus();
        }
        static string Short(string folder)
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + "\\"; return folder.StartsWith(home, StringComparison.OrdinalIgnoreCase) ? folder.Substring(home.Length) : folder;
        }
        void SupportText(string before) { var v = engine == null ? "2026.12.12" : engine.Version; Get<TextBlock>("SiteSupport").Text = before + (v == null ? "Not there. Install VidDown again." : "Version " + v); }
        void Change()
        {
            var to = Native.ChooseFolder(new WindowInteropHelper(Window).Handle, library.Folder); if (to == null) return;
            try { var probe = Path.Combine(to, Path.GetRandomFileName()); File.WriteAllText(probe, ""); File.Delete(probe); }
            catch (Exception e) { if (!(e is IOException || e is UnauthorizedAccessException)) throw; Get<TextBlock>("Where").Text = "Can't save there. Choose another folder."; return; }
            library.Folder = to; Get<TextBlock>("Where").Text = Short(to);
        }
        /// <summary>True when there was a newer yt-dlp, null when it didn't work.</summary>
        async Task<bool?> Update()
        {
            if (updating) return null; updating = true; B("Update").IsEnabled = false; Get<TextBlock>("SiteSupport").Text = "Updating\u2026"; if (session != null) Draw(); bool? newer = null;
            try { newer = await Task.Run(() => engine.Update()); } catch (Exception e) { if (!(e is System.Net.WebException || e is IOException || e is InvalidDataException || e is UnauthorizedAccessException)) throw; Log.Write(e); }
            finally { updating = false; B("Update").IsEnabled = true; }
            if (newer == null) Get<TextBlock>("SiteSupport").Text = "The update didn't work. Check your connection."; else SupportText(newer.Value ? "Updated. " : "Up to date. "); return newer;
        }
    }
}
