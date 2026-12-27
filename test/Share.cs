using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MyAppsSdk;
using VidDown;

/// <summary>The list of all devices, against the real server on this PC: this PC's VidDown and a pretend phone, which speaks through the SDK as VidDown for Android does.</summary>
static partial class T
{
    static string server, control, standIn;
    static CloudOptions Options() { return new CloudOptions { Server = server, MyApps = standIn, MyAppsPipe = "MyApps.stand-in", Log = e => Log.Write(e) }; }
    static string Ask(string what) { using (var w = new WebClient()) return w.DownloadString(control + "/" + what); }
    static X Wait<X>(Task<X> t, int seconds = 60) { Until("an answer", () => t.IsCompleted, seconds); return t.Result; }
    static void Wait(Task t, int seconds = 60) { Until("an answer", () => t.IsCompleted, seconds); t.Wait(); }
    /// <summary>My Apps, where this person says yes.</summary>
    static void As(string who, string machine, Func<Task> signIn)
    {
        using (var p = Process.Start(new ProcessStartInfo(standIn, who + " " + machine + " com.arafeh.downloader " + control) { UseShellExecute = false, CreateNoWindow = true })) try { Wait(signIn()); } finally { p.Kill(); p.WaitForExit(); }
    }
    static byte[] Content(int seed, int megabytes) { var b = new byte[megabytes * 1000003]; new Random(seed).NextBytes(b); return b; }
    static bool Same(string file, byte[] b) { return File.ReadAllBytes(file).SequenceEqual(b); }

    /// <summary>VidDown on a PC. The same name again is the same PC after a restart.</summary>
    sealed class Pc
    {
        public Library Lib; public Downloads D; public Sharing S; public Pretend E = new Pretend();
        public Pc(string name) { D = New(E, name, out Lib); S = new Sharing(D, Lib, Path.Combine(root, name), Options()); S.Start(); }
        public Row Get(string link, byte[] content) { E.Content = content; var n = D.Rows.Count; var s = D.Look(Links.Find(link)); Until("found", () => s.Picks[0].Video != null); D.Start(s); Until("saved", () => D.Rows.Count == n + 1 && D.Rows[0].State == State.Saved); return D.Rows[0]; }
        public void Quit() { Wait(Task.Run(() => S.Dispose())); }
    }
    sealed class Phone
    {
        public Cloud C; public Dictionary<string, string> Items = new Dictionary<string, string>(); string dir;
        public Phone(string name)
        {
            dir = Path.Combine(root, name); var o = Options(); o.Package = "com.arafeh.downloader"; o.Folder = dir; C = new Cloud(o);
            C.Changed += l => { lock (Items) foreach (var c in l) if (c.Deleted) Items.Remove(c.Id); else Items[c.Id] = c.Text; }; C.Start();
        }
        public bool Has(Row r) { lock (Items) return Items.ContainsKey("v:" + r.Id); }
        public string File(string name) { return Path.Combine(dir, name); }
        public string Share(string title, byte[] content, long made, string type = "video/mp4")
        {
            var f = File("up"); System.IO.File.WriteAllBytes(f, content); var id = Cloud.NewFileId(); var got = Wait(C.Upload(id, f, type)); var item = "v:" + Row.NewId();
            var text = "{\"kind\":\"video\",\"title\":" + J.Write(title) + ",\"site\":\"TikTok\",\"seconds\":64,\"audio\":false,\"link\":\"https://www.tiktok.com/@a/video/1\",\"size\":" + content.Length + ",\"type\":\"" + type + "\",\"from\":\"Pixel\",\"phone\":true,\"made\":" + made + ",\"thumb\":\"\",\"file\":\"" + id + "\",\"until\":" + (long)(got.Until - new DateTime(1970, 1, 1)).TotalMilliseconds + "}"; C.Save(item, text); lock (Items) Items[item] = text; return item.Substring(2);
        }
        public IList<CloudFile> Files { get { return Wait(C.GetSpace()).Files; } }
    }

    static bool Seen(Window w, string name) { return ((UIElement)w.FindName(name)).Visibility == Visibility.Visible; }
    /// <summary>The words of a line are all there and end before its button.</summary>
    static void NotCut(ListBox rows, int n)
    {
        rows.ScrollIntoView(rows.Items[n]); Turn(); var line = rows.ItemContainerGenerator.ContainerFromIndex(n); var t = Inside<TextBlock>(line).Single(x => x.Name == "Status"); var b = Inside<Button>(line).Single(x => x.Name == "Do"); var free = new TextBlock { Text = t.Text, FontSize = t.FontSize, FontFamily = t.FontFamily }; free.Measure(new Size(1000, 100));
        Ok("not cut: " + t.Text, t.ActualWidth >= free.DesiredSize.Width - .6 && t.TranslatePoint(new Point(t.ActualWidth, 0), rows).X < b.TranslatePoint(new Point(0, 0), rows).X && b.TranslatePoint(new Point(b.ActualWidth, 0), rows).X <= rows.ActualWidth - 24);
    }

    static void Items()
    {
        var r = new Row { Id = "0123456789abcdef", Title = new string('a', 199) + "\U0001F600", Site = Site.Instagram, Seconds = 31, Audio = true, Url = "https://x", Size = 5000000000, Type = "audio/mp4", From = "PC", Made = 1766000000000, Thumb = new byte[] { 1, 2 }, Cloud = new string('a', 32), Until = 1767000000000 };
        var b = Item.Read("v:" + r.Id, Item.Write(r)); Is("there and back", new string('a', 199) + "|Instagram|31|True|https://x|5000000000|audio/mp4|PC|False|1766000000000|AQI=|" + r.Cloud + "|1767000000000|Away", string.Join("|", b.Title, b.Site, b.Seconds, b.Audio, b.Url, b.Size, b.Type, b.From, b.Phone, b.Made, Convert.ToBase64String(b.Thumb), b.Cloud, b.Until, b.State));
        var ok = Item.Write(r); foreach (var bad in new[] { "", "[]", "null", "{ x", ok.Replace("\"video\"", "\"song\""), ok.Replace("\"" + r.Cloud + "\"", "null"), ok.Replace("Instagram", "Elsewhere"), ok.Replace("Instagram", "7"), ok.Replace(r.Cloud, "../../x"), ok.Replace("1767000000000", "\"soon\"") }) Is("not for this version: " + bad.Substring(0, Math.Min(20, bad.Length)), null, Item.Read("v:" + r.Id, bad)); Is("another id", null, Item.Read("x:" + r.Id, ok)); Is("a picture that isn't one", null, Item.Read("v:" + r.Id, ok.Replace("AQI=", "%")).Thumb);
        const long day = Sharing.Day; Is("days", "7 days left | 5 days left | 1 day left | 1 day left | less than a day left", All(new[] { 7 * day - 1000, 5 * day, (long)(1.4 * day), day, day - 1 }.Select(Words.Left)));
    }

    static void Share(string at, string ctl, string exe, string shots, string design)
    {
        server = at; control = ctl; standIn = exe; SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(ui)); Items(); var real = Words.Now;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; app.Resources.MergedDictionaries.Add((ResourceDictionary)MainWindow.LoadXaml("Styles.xaml")); Theme.Force = true; Theme.Apply(app.Resources);

        // Signed out, then signed in, with the window
        var pc = new Pc("pc"); string opened = null; var main = new MainWindow(pc.D, pc.Lib, null, pc.S) { OpenFile = f => opened = f }; var w = main.Window; var quits = 0; Program.Closing(main, pc.D, pc.S, () => quits++); w.Show(); Turn(); var rows = (ListBox)w.FindName("Rows");
        var before = pc.Get("https://youtu.be/before", Content(1, 1)); Ok("signed out: only here", before.Upload == null && before.Status == "On this PC"); var phone = new Phone("phone"); As("ann", "phone", () => phone.C.SignIn());
        Ok("with a video in the list the invitation is above it", Seen(w, "Invite") && !Seen(w, "Welcome") && ((TextBlock)w.FindName("InviteText")).Text == "See the videos from your phone" && NameOf((Button)w.FindName("Join")) == "Sign in"); pc.D.DeleteHere(before); Turn(); Ok("an empty list has only its own", !Seen(w, "Invite") && Seen(w, "Welcome")); Ok("the button is there when it is empty", Button(w, "Sign in with My Apps").IsVisible); before = pc.Get("https://youtu.be/before", Content(1, 1)); Press(w, "Settings"); Press(w, "Back"); As("ann", "pc", () => { Press(w, "Sign in"); Is("while My Apps asks", "My Apps is asking you now. Cancel", ((TextBlock)w.FindName("InviteText")).Text + " " + ((Button)w.FindName("Join")).Content); return Task.Run(() => { while (!pc.S.SignedIn) Thread.Sleep(20); }); }); Ok("gone once signed in", !Seen(w, "Invite")); Press(w, "Settings"); Until("the account", () => Button(w, "Sign out") != null && ((TextBlock)w.FindName("SpaceText")).Text == "0.0 of 10 GB"); Shot(w, shots, "account"); Press(w, "Back");
        Thread.Sleep(500); Turn(); Ok("what was here before stays here", before.Upload == null && phone.Files.Count == 0);

        // From this PC to the phone, with a break in the middle
        byte[] a = Content(2, 90), b = Content(3, 30); var one = pc.Get("https://youtu.be/one", a); var id = one.Upload; Ok("it goes up in the background", id != null); Until("on its way", () => one.Sending > .1); Ok("it says so: " + one.Status, one.Status.StartsWith("Sending to your devices, ")); Shot(w, shots, "sending");
        Ask("down"); Ok("not on the phone yet", !phone.Has(one)); Thread.Sleep(1500); Turn(); Is("still trying", "True ", (one.Sending != null) + " " + one.Cloud); Ask("up"); Until("on the server", () => one.Cloud != null, 60); Is("the same upload went on", id, one.Cloud); Is("the line", "On this PC", one.Status); Until("the phone hears of it", () => phone.Has(one));
        Is("one file on the server", id, phone.Files.Single().Id); var got = Item.Read("v:" + one.Id, phone.Items["v:" + one.Id]); Is("what the phone reads", "Video one|YouTube|" + a.Length + "|video/mp4|False|7 days left", got.Title + "|" + got.Site + "|" + got.Size + "|" + got.Type + "|" + got.Phone + "|" + Words.Left(got.Until - Words.Now())); Wait(phone.C.Download(got.Cloud, phone.File("got.mp4"))); Ok("the same bytes", Same(phone.File("got.mp4"), a));

        // From the phone to this PC, also with a break, and cancelled once
        var made = Words.Now(); var two = phone.Share("\u0641\u064A\u062F\u064A\u0648 \U0001F600: 1/2", b, made - 3600000); Until("this PC hears of it", () => pc.D.Rows.Any(r => r.Id == two)); var row = pc.D.Rows.Single(r => r.Id == two); Is("the line", "From the phone, 7 days left Download", row.Status + " " + row.Action); Is("in its place", 2, pc.D.Rows.IndexOf(row)); Turn(); Is("with a phone, the others with a PC", "i-pc | i-pc | i-phone", All(Enumerable.Range(0, 3).Select(i => Inside<Control>(rows.ItemContainerGenerator.ContainerFromIndex(i)).Single(c => c.Name == "PlaceIcon").Tag).Select(t => t == Application.Current.FindResource("i-phone") ? "i-phone" : t == Application.Current.FindResource("i-pc") ? "i-pc" : "?")));
        Is("its menu", "Download | Stop sharing", All(Menu(rows, 2).Select(i => i.Header))); Press(w, "Download"); Until("it comes", () => row.State == State.Running && row.Done > .05); pc.D.Cancel(row); Is("cancelled, still in the list", State.Away, row.State); Until("nothing left behind", () => Directory.GetFiles(Path.Combine(root, "pc", "incoming")).Length == 0);
        pc.S.Download(row); Until("it comes again", () => row.Done > .05 && row.State == State.Running); Ask("down"); Thread.Sleep(1000); Turn(); Ask("up"); Until("it is here", () => row.State == State.Saved); Is("its name", "\u0641\u064A\u062F\u064A\u0648 \U0001F600 1 2.mp4", Path.GetFileName(row.File)); Ok("the same bytes", Same(row.File, b)); Is("the line", "On this PC", row.Status); Ok("it is not sent back", row.Upload == null && phone.Files.Count == 2);
        rows.SelectedItem = row; Is("the menu", "Open | Show in folder | Stop sharing | Delete here", All(Menu(rows, 2).Select(i => i.Header))); if (shots != null) { var m = rows.ContextMenu; m.IsOpen = true; Turn(); Thread.Sleep(200); Turn(); var g = new RenderTargetBitmap((int)m.ActualWidth, (int)m.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32); g.Render(m); using (var f = File.Create(Path.Combine(shots, "menu.png"))) { var p = new PngBitmapEncoder(); p.Frames.Add(BitmapFrame.Create(g)); p.Save(f); } m.IsOpen = false; Turn(); }
        var file = row.File; Choose(rows, 2, "Delete here"); Is("deleted here, still on the others", "False True From the phone, 7 days left", File.Exists(file) + " " + phone.Has(row) + " " + row.Status); pc.S.Download(row); Until("and here again", () => row.State == State.Saved);

        // Stop sharing, from both sides
        Choose(rows, pc.D.Rows.IndexOf(one), "Stop sharing"); Until("gone from the phone", () => !phone.Has(one)); Until("and from the server", () => phone.Files.All(f => f.Id != id)); Ok("the file here stays", one.State == State.Saved && one.Cloud == null && Same(one.File, a)); Is("and its menu knows", 3, Menu(rows, pc.D.Rows.IndexOf(one)).Count);
        var third = phone.Share("Third", Content(4, 1), made); Until("a third", () => pc.D.Rows.Any(r => r.Id == third)); foreach (var x in new[] { third, two }) { phone.C.Delete("v:" + x); lock (phone.Items) phone.Items.Remove("v:" + x); } Until("the phone stops: one line goes, the one that is here stays", () => pc.D.Rows.All(r => r.Id != third) && row.Cloud == null && row.State == State.Saved);
        Ask("down"); var off = pc.Get("https://youtu.be/off", Content(5, 1)); Until("trying", () => off.Sending != null); pc.S.Stop(off); Ok("stopped before it was there", off.Upload == null && off.Status == "On this PC"); Ask("up"); Until("nothing of it stays on the server", () => !pc.S.Busy && pc.Lib.Unwanted.Count == 0, 60); Is("files", 0, phone.Files.Count(f => f.Id != Item.Read("v:" + third, Item.Write(new Row { Title = "x", Cloud = f.Id, Until = 1, Made = 1 })).Cloud));

        // VidDown ends in the middle of an upload: the next time it goes on with the same one
        var half = pc.Get("https://youtu.be/half", Content(6, 60)); id = half.Upload; Until("some of it is there", () => half.Sending > .3); w.Closing += delegate { }; pc.Quit(); var state = File.ReadAllText(Path.Combine(root, "pc", "list.json")); Ok("the upload is remembered", state.Contains(id)); var size = pc.D.Rows.Count;
        w.Close(); Until("without anything to wait for the window closes", () => quits == 1); pc = new Pc("pc"); half = pc.D.Rows.Single(r => r.Id == half.Id); Is("the list", size, pc.D.Rows.Count); Until("it goes on", () => half.Sending > 0); Ok("not from the start: " + half.Sending, half.Sending > .25); Until("done", () => half.Cloud != null, 60); Is("the same one", id, half.Cloud); Until("on the phone", () => phone.Has(half)); Is("once on the server", 1, phone.Files.Count(f => f.Size == half.Size));
        pc.Quit(); pc = new Pc("pc"); half = pc.D.Rows.Single(r => r.Id == half.Id); Thread.Sleep(700); Turn(); Ok("a restart sends nothing again", !pc.S.Busy && pc.D.Rows.All(r => r.Upload == null) && phone.Files.Count(f => f.Size == half.Size) == 1);

        // The window is closed during an upload
        main = new MainWindow(pc.D, pc.Lib, null, pc.S); w = main.Window; quits = 0; Program.Closing(main, pc.D, pc.S, () => quits++); w.Show(); Turn(); rows = (ListBox)w.FindName("Rows"); var last = pc.Get("https://youtu.be/last", Content(7, 60)); Until("on its way", () => last.Sending > .05); w.Close(); Turn(); Ok("the window goes, VidDown stays", !w.IsVisible && quits == 0 && last.Cloud == null);
        Until("it ends by itself", () => quits == 1, 60); Ok("after all of it was sent", last.Cloud != null); Until("the phone has it", () => phone.Has(last)); quits = 0; w.Show(); Turn(); Ok("opened again", w.IsVisible);

        // Making room, and too big
        Ask("files-small?megabytes=100"); var room = pc.Get("https://youtu.be/room", Content(8, 20)); Until("sent", () => room.Cloud != null); Until("the oldest made room", () => half.Cloud == null && half.State == State.Saved && !phone.Has(half)); Ask("files-small?megabytes=10"); var big = pc.Get("https://youtu.be/big", Content(9, 11)); Until("too big is said", () => big.Status == "On this PC, too big to share"); Ok("and not tried again", big.Upload == null); var more = pc.Get("https://youtu.be/more", Content(20, 12)); Ok("the next one isn't tried at all", more.Upload == null && !pc.S.Busy && more.Status == big.Status); Turn(); foreach (var width in new[] { 640, 900 }) { w.Width = width; Turn(); NotCut(rows, pc.D.Rows.IndexOf(more)); } w.Width = 640; Shot(w, shots, "narrow"); w.Width = 900;
        pc.S.On = false; Is("not said when sharing is off", "On this PC", more.Status); pc.S.On = true; Is("said again", big.Status, more.Status); pc.Quit(); pc = new Pc("pc"); Ok("known at the next start before anything is asked", pc.D.Rows.Count(r => r.TooBig) >= 2); main = new MainWindow(pc.D, pc.Lib, null, pc.S); w.Close(); w = main.Window; Program.Closing(main, pc.D, pc.S, () => quits++); w.Show(); Turn(); rows = (ListBox)w.FindName("Rows"); last = pc.D.Rows.Single(r => r.Id == last.Id);
        Ask("files-small?megabytes=10240"); Wait(pc.S.Space()); Ok("a new limit is taken over, and nothing goes up by itself", pc.D.Rows.All(r => !r.TooBig && r.Upload == null)); Ask("files-small?megabytes=5"); var refused = pc.Get("https://youtu.be/refused", Content(21, 6)); Until("the limit changed on the server: refused, then the same text", () => refused.Status == "On this PC, too big to share" && refused.Upload == null); Thread.Sleep(500); Turn(); Ok("once", !pc.S.Busy && refused.TooBig); Ask("files-small?megabytes=10240"); Wait(pc.S.Space());
        pc.S.On = false; var alone = pc.Get("https://youtu.be/alone", Content(10, 1)); Ok("switched off", alone.Upload == null); pc.S.On = true;

        // The end
        var away = phone.Share("Away", Content(11, 1), made); var kept = phone.Share("Kept", Content(12, 1), made); Until("two more", () => pc.D.Rows.Count(r => r.State == State.Away) == 2); var keptRow = pc.D.Rows.Single(r => r.Id == kept); var awayRow = pc.D.Rows.Single(r => r.Id == away); pc.S.Download(keptRow); Until("one is here", () => keptRow.State == State.Saved); Shot(w, shots, "both");
        Words.Now = () => real() + (long)(6.2 * Sharing.Day); pc.S.Tick(); Is("the last day", "From the phone, less than a day left", awayRow.Status); Words.Now = () => real() + 7 * Sharing.Day + 60000; pc.S.Tick(); Ok("over: only what is here stays", !pc.D.Rows.Contains(awayRow) && pc.D.Rows.Contains(keptRow) && keptRow.Cloud == null && last.Cloud == null && last.State == State.Saved);
        Thread.Sleep(700); Turn(); Ok("a clock that is ahead takes nothing from the others", phone.Items.ContainsKey("v:" + away) && phone.Has(last)); pc.Quit(); pc = new Pc("pc"); Ok("also after a restart", pc.D.Rows.All(r => r.Id != away)); Words.Now = () => real() + 8 * Sharing.Day + 60000; pc.S.Tick(); Until("a day later it goes everywhere", () => phone.Items.Count == 0); Words.Now = real;
        var ended = phone.Share("Ended", Content(13, 1), made); Until("one more", () => pc.D.Rows.Any(r => r.Id == ended)); Ask("files-end?who=ann"); pc.S.Download(pc.D.Rows.Single(r => r.Id == ended)); Until("the server knows better", () => pc.D.Rows.All(r => r.Id != ended) && phone.Items.Count == 0);

        // The server keeps no files for this account
        Ask("files-people?list=bob@example.com"); var shut = pc.Get("https://youtu.be/shut", Content(17, 1)); Until("sharing closes by itself", () => !pc.S.Open && shut.Upload == null && shut.Sending == null); Is("the video is untouched", "On this PC", shut.Status); Ok("nothing new is tried", pc.Get("https://youtu.be/shut2", Content(18, 1)).Upload == null);
        pc.Quit(); pc = new Pc("pc"); var set = new MainWindow(pc.D, pc.Lib, null, pc.S).Window; set.Show(); Turn(); Until("asked at the start", () => !pc.S.Open); Press(set, "Settings"); Ok("Settings has the account, but no sharing", Button(set, "Sign out") != null && !((UIElement)set.FindName("ShareCard")).IsVisible && !((UIElement)set.FindName("SpaceCard")).IsVisible); Shot(set, shots, "closed"); Wait(pc.S.SignOut()); Turn(); Ok("no invitation to an account without files", !Seen(set, "Invite") && !pc.S.SignedIn); As("ann", "pc", () => pc.S.SignIn()); Until("still closed", () => !pc.S.Open); set.Close();
        Ask("files-people"); pc.Quit(); pc = new Pc("pc"); Thread.Sleep(500); Turn(); Ok("open again", pc.S.Open && pc.D.Rows.All(r => r.Upload == null)); var reopened = pc.Get("https://youtu.be/open", Content(19, 1)); Until("and shared again", () => reopened.Cloud != null);

        // Signing out, and another person
        var mine = pc.Get("https://youtu.be/mine", Content(14, 1)); Until("shared", () => mine.Cloud != null); var theirs = phone.Share("Theirs", Content(15, 1), made); Until("both", () => pc.D.Rows.Any(r => r.Id == theirs)); var here = pc.D.Rows.Count(r => r.State == State.Saved); Wait(pc.S.SignOut()); Until("signed out", () => pc.D.Rows.All(r => r.Id != theirs)); Is("everything here stays", here, pc.D.Rows.Count); Ok("and is only here", pc.D.Rows.All(r => r.Cloud == null && r.Upload == null)); Ok("the phone still has it", phone.Has(mine));
        var bob = new Phone("bob"); As("bob", "phone", () => bob.C.SignIn()); As("bob", "pc", () => pc.S.SignIn()); Until("ready", () => pc.S.SignedIn && !pc.S.Busy); Thread.Sleep(700); Turn(); Ok("nothing of one gets to the other", bob.Items.Count == 0 && bob.Files.Count == 0 && pc.D.Rows.Count == here); Ask("sign-out-all?who=bob"); Until("signed out from afar", () => !pc.S.SignedIn && pc.D.Rows.Count == here, 60);
        var after = pc.Get("https://youtu.be/after", Content(16, 1)); Ok("it works as before", after.State == State.Saved && after.Upload == null); pc.Quit(); phone.C.Dispose(); bob.C.Dispose(); w.Close(); Turn();
        if (shots != null) { Lines(shots); Pictures(shots, design); }
    }

    /// <summary>The two lines of 1.1.1, in both colours.</summary>
    static void Lines(string shots)
    {
        Ask("files-small?megabytes=50"); var pc = new Pc("lines"); var w = new MainWindow(pc.D, pc.Lib, null, pc.S).Window; w.Show(); Info = u => "{\"title\":\"" + (u.EndsWith("a") ? "Fixing a dripping tap" : "Ten minute flatbread") + "\",\"duration\":592,\"formats\":[" + F("h1080", 1080, "avc1", "mp4a", 17) + "]}"; pc.Get("https://youtu.be/a", Content(1, 1)); pc.Get("https://youtu.be/b", Content(2, 60));
        Action<string> both = n => { foreach (var dark in new[] { true, false }) { Theme.Force = dark; Theme.Apply(Application.Current.Resources); Shot(w, shots, n + (dark ? "-dark" : "-light")); } }; both("signed-out"); As("ann", "lines", () => pc.S.SignIn()); Until("said", () => pc.D.Rows[0].Status == "On this PC, too big to share"); both("too-big"); w.Width = 640; both("too-big-narrow"); pc.Quit(); w.Close();
    }

    /// <summary>The first picture of the design, with the same videos.</summary>
    static void Pictures(string shots, string design)
    {
        var pictures = design == null ? null : BitmapFrame.Create(new Uri(design), BitmapCreateOptions.None, BitmapCacheOption.OnLoad); var names = new[] { "How to fold a paper crane,TikTok,64,5", "Ten minute flatbread,YouTube,592,0", "Harbour at sunrise,Instagram,31,0", "Fixing a dripping tap,YouTube,378,2", "Rain on a tin roof,YouTube,2530,0", "First snow in the garden,TikTok,22,1", "A walk through the old town,Instagram,58,0" };
        var lib = new Library(Path.Combine(root, "pic")); lib.Folder = Path.Combine(root, "pic", "Videos"); Directory.CreateDirectory(lib.Folder); var d = new Downloads(new Pretend(), lib, Path.Combine(root, "pic", "work"), x => ui.BeginInvoke(x)); var s = new Sharing(d, lib, Path.Combine(root, "pic"), Options()); var w = new MainWindow(d, lib, null, s).Window; w.Show(); Shot(w, shots, "W4");
        for (var i = 0; i < names.Length; i++) { var n = names[i].Split(','); var days = int.Parse(n[3]); d.Rows.Add(new Row { Id = Row.NewId(), Title = n[0], Site = (Site)Enum.Parse(typeof(Site), n[1]), Seconds = int.Parse(n[2]), Audio = i == 4, Phone = true, Cloud = days > 0 ? "x" : null, Until = Words.Now() + days * Sharing.Day + 1000, State = days > 0 ? State.Away : State.Saved, Thumb = pictures == null || i > 5 ? null : Crop(pictures, 36, 122 + 80 * i, 92, 52) }); }
        Shot(w, shots, "W1"); Theme.Force = false; Theme.Apply(Application.Current.Resources); Shot(w, shots, "W6"); s.Dispose(); w.Close();
    }
}
