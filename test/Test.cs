using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VidDown;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")] // as the app has: it decides about TLS and scaling

/// <summary>A yt-dlp that only pretends.</summary>
sealed class Pretend : IEngine
{
    public readonly List<string> Asked = new List<string>(); public int Now, Most; public volatile bool Hold; public Func<string, string> Error = l => null; public Func<string, byte[]> Pictures = u => null; public double At = .5; public byte[] Content = Encoding.ASCII.GetBytes("video");
    /// <summary>The real one, when a test wants it.</summary>
    public IEngine Real;
    public Output Run(IEnumerable<string> options, string link, Job job, string dir, Action<string> onLine)
    {
        if (Real != null) return Real.Run(options, link, job, dir, onLine);
        var o = options.ToList(); var info = o.IndexOf("--load-info-json"); var url = link ?? File.ReadAllText(o[info + 1]); lock (Asked) Asked.Add(string.Join(" ", o) + " -- " + url);
        var e = Error(url); if (e != null) return new Output { Exit = 1, Text = "", Error = "ERROR: " + e }; if (o.Contains("-J")) return new Output { Exit = 0, Text = T.Info(url), Error = "" };
        lock (Asked) Most = Math.Max(Most, ++Now); try
        {
            File.WriteAllText(Path.Combine(dir, "media.mp4.part"), "half"); if (onLine != null) onLine("@h|" + (long)(At * 1e12) + "|1000000000000"); while (Hold && !job.Cancelled) Thread.Sleep(10); if (job.Cancelled) return new Output { Exit = 1, Text = "", Error = "" };
            File.WriteAllBytes(Path.Combine(dir, "media." + (o.Contains("-x") ? "m4a" : "mp4")), Content); return new Output { Exit = 0, Text = "", Error = "" };
        }
        finally { lock (Asked) Now--; }
    }
    public byte[] Picture(string url, Job job, string dir) { return Real != null ? Real.Picture(url, job, dir) : Pictures(url); }
}

static partial class T
{
    static int passed; static string root; static Dispatcher ui;
    static void Is(string what, object want, object got) { if (!Equals(want, got)) throw new Exception(what + ": expected <" + want + ">, got <" + got + ">"); passed++; }
    static void Ok(string what, bool yes) { Is(what, true, yes); }
    static string All<X>(IEnumerable<X> l) { return string.Join(" | ", l); }
    /// <summary>Lets the window's thread work until it is so.</summary>
    static void Until(string what, Func<bool> f, int seconds = 10)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds); while (!f()) { if (DateTime.UtcNow > end) throw new Exception("Waited for: " + what + (Application.Current == null ? "" : ". There is: " + All(Inside<FrameworkElement>(Application.Current.Windows[0]).Where(x => x.IsVisible && (x is TextBlock || x is ButtonBase)).Select(x => x is TextBlock ? ((TextBlock)x).Text : "[" + NameOf(x) + "]")))); Turn(); Thread.Sleep(10); } passed++;
    }
    static void Turn() { var f = new DispatcherFrame(); ui.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => f.Continue = false)); Dispatcher.PushFrame(f); }

    [STAThread]
    static int Main(string[] a)
    {
        root = a[1]; ui = Dispatcher.CurrentDispatcher; var log = a[2]; Log.File = Path.Combine(root, "log.txt");
        try { switch (a[0]) { case "unit": Rules(); Sizes(); Names(); Updates(); Queue(); break; case "ui": Ui(a.Length > 3 ? a[3] : null, a.Length > 4 ? a[4] : null); break; case "start": Start(a[3]); break; case "drive": Drive(a[3], a[4], a[5], int.Parse(a[6]), a[7]); break; case "share": Share(a[3], a[4], a[5], a.Length > 6 ? a[6] : null, a.Length > 7 ? a[7] : null); break; case "real": Real(a[3], a.Skip(4).ToArray(), log); break; } File.AppendAllText(log, a[0] + ": " + passed + " checks passed\n"); return 0; }
        catch (Exception e) { File.AppendAllText(log, a[0] + " FAILED: " + e + "\n"); return 1; }
    }

    // ---- The same cases as VidDown for Android
    static string Find(string s) { return All(Links.Find(s).Select(l => l.Url)); }
    static int Count(params string[] l) { return Links.Find(string.Join(" ", l.Select(x => "https://" + x))).Count; }
    static void Rules()
    {
        foreach (var l in new[] { "youtu.be/dQw4w9WgXcQ", "youtu.be/dQw4w9WgXcQ?si=abc&t=5", "youtube.com/watch?v=dQw4w9WgXcQ", "www.youtube.com/watch?app=desktop&v=dQw4w9WgXcQ", "m.youtube.com/watch?v=a-b_c", "music.youtube.com/watch?v=abc&list=x",
            "youtube.com/shorts/abc", "youtube.com/live/abc?feature=share", "www.youtube.com/playlist?list=PL12", "vm.tiktok.com/ZMh4kQ2/", "vt.tiktok.com/ZSab", "tiktok.com/t/ZTab/", "www.tiktok.com/@some.one_1/video/7123456789?_t=1&_r=1",
            "instagram.com/reel/C1_a-b/", "www.instagram.com/reels/C1/", "instagram.com/p/C1/?igsh=xyz", "instagram.com/tv/C1", "instagram.com/some.one/reel/C1/", "instagram.com/some.one/p/C1/", "instagram.com/share/abc", "instagram.com/share/reel/abc/", "YouTube.com/watch?v=abc" })
            foreach (var s in new[] { "https://", "http://", "HTTPS://" }) Is("a video link", s + l, Find(s + l));
        foreach (var l in new[] { "https://youtube.com.evil.example/watch?v=abc", "https://notyoutube.com/watch?v=abc", "https://youtube.com@evil.example/watch?v=abc", "https://evil.example/?u=https://youtube.com/watch?v=abc", "https://evil.example/youtu.be/abc", "https://youtube.com:pw@evil.example/shorts/a",
            "https://xinstagram.com/p/C1", "https://tiktok.com.evil.example/t/a", "https://a.vm.tiktok.com/abc", "https://m.tiktok.com/@a/video/12", "ftp://youtu.be/abc", "javascript://youtu.be/abc", "youtu.be/abc",
            "https://youtube.com", "https://www.youtube.com/", "https://youtube.com/@someone", "https://youtube.com/watch", "https://youtube.com/watch?v=", "https://youtube.com/watch?list=x", "https://youtube.com/results?search_query=a", "https://youtu.be/", "https://youtube.com/shorts/",
            "https://tiktok.com/@name", "https://www.tiktok.com/", "https://vm.tiktok.com/", "https://tiktok.com/@name/live", "https://instagram.com/", "https://instagram.com/name/", "https://instagram.com/name/reels/", "https://instagram.com/reels/", "https://instagram.com/p/", "https://instagram.com/share/reel/", "https://instagram.com/stories/name/123/",
            "just words", "--exec=reboot", "" }) Is("no video link: " + l, "", Find(l));
        Is("inside words", "https://youtu.be/abc | https://vm.tiktok.com/ZM1/ | https://instagram.com/p/C1", Find("Look (https://youtu.be/abc), then https://vm.tiktok.com/ZM1/!\nhttps://example.com/a and https://instagram.com/p/C1."));
        Is("inside Arabic", "https://youtu.be/abc", Find("\u0634\u0627\u0647\u062F https://youtu.be/abc\u060C \u0627\u0644\u0622\u0646")); Is("in quotes", "https://youtu.be/abc", Find("<https://youtu.be/abc> \"https://youtu.be/abc\""));
        Is("at most 50", 50, Links.Find(string.Join("\n", Enumerable.Range(1, 60).Select(i => "https://youtu.be/" + i))).Count);
        Is("once", 1, Count("youtu.be/abc?si=1", "youtu.be/abc?si=2&utm_source=x", "www.youtube.com/watch?v=abc&feature=shared", "youtube.com/shorts/abc", "m.youtube.com/watch?v=abc")); Is("once", 1, Count("www.tiktok.com/@a/video/12?_t=1&_r=1", "tiktok.com/@a/video/12"));
        Is("once", 1, Count("instagram.com/reel/C1/?igsh=1", "www.instagram.com/some.one/reel/C1", "instagram.com/p/C1/")); Is("once", 1, Count("vm.tiktok.com/ZM1/", "vm.tiktok.com/ZM1?utm_medium=x")); Is("two", 2, Count("youtu.be/abc", "youtu.be/ABC")); Is("two", 2, Count("youtube.com/watch?v=abc", "youtube.com/playlist?list=abc"));
    }

    static string F(string id, int side, string v, string a, int mb) { return "{\"format_id\":\"" + id + "\",\"url\":\"https://x/" + id + "\",\"ext\":\"mp4\",\"width\":" + side * 16 / 9 + ",\"height\":" + side + ",\"vcodec\":\"" + v + "\",\"acodec\":\"" + a + "\",\"filesize\":" + mb * 1000000L + ",\"tbr\":" + mb + ",\"protocol\":\"https\"}"; }
    const string Sound = "{\"format_id\":\"140\",\"url\":\"https://x/a\",\"ext\":\"m4a\",\"vcodec\":\"none\",\"acodec\":\"mp4a.40.2\",\"filesize\":1000000,\"tbr\":128}";
    public static Func<string, string> Info = url => "{\"title\":\"Video " + url.Substring(url.LastIndexOf('/') + 1) + "\",\"duration\":64.4,\"thumbnail\":\"" + url + "\",\"formats\":[" + Sound + "," + F("h1080", 1080, "avc1", "none", 17) + "," + F("h720", 720, "avc1", "none", 9) + "]}";
    static void Sizes()
    {
        Link yt = Links.Read("https://youtu.be/abc"), ig = Links.Read("https://instagram.com/p/C1");
        var v = Media.Read("{\"title\":\"A\",\"duration\":64.4,\"formats\":[" + Sound + "," + F("v1080", 1080, "vp9", "none", 9) + "," + F("h1080", 1080, "avc1", "none", 17) + "," + F("h640", 640, "avc1", "none", 8) + "," + F("h360", 360, "avc1", "none", 3) + "]}", yt).Videos.Single();
        Is("three sizes, the closest below, H.264 first", "h1080+140 | h640+140 | h360+140", All(v.Choices.Select(c => c.Value.Formats))); Is("their sizes", "18000000 | 9000000 | 4000000", All(v.Choices.Select(c => c.Value.Bytes))); Is("sound", "140", v.Audio.Formats); Is("sub", "YouTube, 1:04", v.Sub);
        v = Media.Read("{\"title\":\"A\",\"formats\":[" + Sound + "," + F("k4", 2160, "vp9", "none", 1500) + "," + F("h1080", 1080, "avc1", "none", 17) + "," + F("h480", 480, "avc1", "none", 4) + "]}", yt).Videos.Single();
        Is("more than 1080p is extra", "-1 k4+140 | 0 h1080+140 | 1 h480+140", All(v.Choices.Select(c => c.Key + " " + c.Value.Formats))); Is("its name", "4K, 2160p", Media.Name(Media.Larger, 2160));
        v = Media.Read("{\"title\":\"A\",\"formats\":[" + F("b", 240, "avc1", "mp4a", 2) + "]}", yt).Videos.Single(); Is("one small size", "1 3 b", v.Choices.Count + " " + v.Tiers.Count + " " + v.Tiers[2].Formats);
        var slide = "{\"title\":\"Video by x\",\"description\":\"Hello\\nmore\",\"playlist_index\":%d,\"formats\":[" + F("b", 640, "avc1", "none", 2) + "]}";
        var post = Media.Read("{\"_type\":\"playlist\",\"entries\":[" + slide.Replace("%d", "1") + ",null," + slide.Replace("%d", "3") + "]}", ig); Is("slides", "1 | 3", All(post.Videos.Select(x => x.Index))); Is("a slide's name", "1. Hello", post.Videos[0].Title); Ok("no playlist", !post.Playlist);
        var list = Media.Read("{\"_type\":\"playlist\",\"entries\":[{\"_type\":\"url\",\"url\":\"https://www.youtube.com/watch?v=a\",\"title\":\"One\",\"duration\":592},{\"_type\":\"url\",\"url\":\"https://evil.example/\",\"title\":\"Two\"}]}", yt); Ok("a playlist", list.Playlist && list.Videos.Single().Title == "One" && list.Videos[0].Info == null);
        Func<string, Site, Problem> p = (s, site) => Problem.Of("WARNING: private\nERROR: " + s, site);
        Is("offline", Problem.Offline, p("Unable to download API page: Failed to resolve 'www.youtube.com' (caused by ...)", Site.YouTube)); Is("gone", Problem.Gone, p("[youtube] x: Private video. Sign in if you've been granted access to this video", Site.YouTube)); Is("gone", Problem.Gone, p("Your IP address is blocked from accessing this post", Site.TikTok));
        Is("refused", Problem.Refused, p("Sign in to confirm you\u2019re not a bot. Use --cookies", Site.YouTube)); Is("sign-in", Problem.SignIn, p("Instagram sent an empty media response. Use --cookies", Site.Instagram)); Is("changed", Problem.Changed, p("Unable to extract player version", Site.YouTube));
        var m = new Meter(100); Is("progress", .4, m.Read("@v|40|80")); m.Read("@v|80|80"); Is("progress", .9, m.Read("@a|10|20")); Is("no progress", null, m.Read("[Merger]"));
        Is("sizes", "18 MB | 0.6 MB | 1.5 GB", All(new[] { 18200000L, 600000L, 1470000000L }.Select(Words.Size))); Is("clock", "1:02:03", Words.Clock(3723)); Ok("versions", Engine.Newer("2026.12.12", "2026.11.04.232659") && !Engine.Newer("2026.12.12", "2026.12.12"));
    }

    static void Names()
    {
        foreach (var n in new[] { " a/\n:b. >a b", "???>Video", "CON>_CON", "con.txt>_con.txt", "Lpt1 >_Lpt1", "Console>Console", "..\\..\\x>x", "a\u202Egpj.exe>agpj.exe", "\u0645\u0631\u062D\u0628\u0627 100%>\u0645\u0631\u062D\u0628\u0627 100%" }) { var i = n.LastIndexOf('>'); Is("file name", n.Substring(i + 1), Words.FileName(n.Substring(0, i))); }
        var emoji = new string('a', 79) + "\U0001F600"; Is("not cut inside a character", new string('a', 79), Words.FileName(emoji));
        var d = Path.Combine(root, "names"); Func<string> put = () => { var f = Path.Combine(root, "x.mp4"); File.WriteAllText(f, "1"); return Path.GetFileName(Words.MoveInto(f, d, "a: b")); }; Is("free names", "a b.mp4 | a b (2).mp4 | a b (3).mp4", All(new[] { put(), put(), put() }));
        foreach (var s in new[] { "a", "", "a b", "a\\", "a b\\", "a\"b", "\\\"", "C:\\x y\\%(ext)s", "\u0645 \"x\" \\\\" }) Is("an argument arrives as it is", s, Echo(s));
    }
    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern IntPtr CommandLineToArgvW(string line, out int n);
    static string Echo(string s) { int n; var p = CommandLineToArgvW("x.exe " + Engine.Quote(s), out n); Is("one argument", 2, n); return System.Runtime.InteropServices.Marshal.PtrToStringUni(System.Runtime.InteropServices.Marshal.ReadIntPtr(p, IntPtr.Size)); }

    /// <summary>A pretend release page.</summary>
    static void Updates()
    {
        var shipped = Path.Combine(root, "shipped"); var fetched = Path.Combine(root, "fetched"); Directory.CreateDirectory(shipped); File.WriteAllText(Path.Combine(shipped, "yt-dlp-2026.12.12.exe"), "old");
        var port = 20000 + new Random().Next(20000); var at = "http://localhost:" + port + "/r"; var body = Encoding.ASCII.GetBytes("new yt-dlp"); string sum; using (var h = SHA256.Create()) sum = BitConverter.ToString(h.ComputeHash(body)).Replace("-", "").ToLower(); var said = new string('0', 64); var latest = "2026.12.12";
        using (var l = new HttpListener())
        {
            l.Prefixes.Add(at + "/"); l.Start(); new Thread(() => { try { while (true) { var c = l.GetContext(); var u = c.Request.Url.AbsolutePath; byte[] b = u.EndsWith("SHA2-256SUMS") ? Encoding.ASCII.GetBytes(new string('1', 64) + "  yt-dlp\n" + said + "  yt-dlp.exe\n") : body; if (u.EndsWith("/latest")) { c.Response.StatusCode = 302; c.Response.Headers["Location"] = at + "/tag/" + latest; } else c.Response.OutputStream.Write(b, 0, b.Length); c.Response.Close(); } } catch (HttpListenerException) { } catch (ObjectDisposedException) { } }) { IsBackground = true }.Start();
            var e = new Engine(shipped, fetched) { Releases = at }; Is("the shipped one", "2026.12.12", e.Version); Is("up to date", false, e.Update()); latest = "2027.01.02";
            var refused = false; try { e.Update(); } catch (InvalidDataException) { refused = true; } Ok("a wrong checksum is refused", refused && e.Version == "2026.12.12" && Directory.GetFiles(fetched).Length == 0);
            said = sum; Is("a newer one", true, e.Update()); Is("is used", "2027.01.02", e.Version); File.WriteAllText(Path.Combine(shipped, "yt-dlp-2027.02.01.exe"), "app update"); Is("an app update can bring a newer one", "2027.02.01", e.Version);
        }
    }

    static Downloads New(Pretend e, string name, out Library lib) { lib = new Library(Path.Combine(root, name)); lib.Folder = Path.Combine(root, name, "Videos"); return new Downloads(e, lib, Path.Combine(root, name, "work"), x => ui.BeginInvoke(x)) { Delete = File.Delete }; }
    static bool Clean(string name) { var d = Path.Combine(root, name, "work"); return !Directory.Exists(d) || Directory.GetFileSystemEntries(d).Length == 0; }
    static void Queue()
    {
        var e = new Pretend { Hold = true }; Library lib; Directory.CreateDirectory(Path.Combine(root, "queue", "work", "old")); var d = New(e, "queue", out lib); var s = d.Look(Links.Find("https://youtu.be/a https://youtu.be/b https://youtu.be/c https://vm.tiktok.com/d")); d.Looked += x => { };
        Until("all looked up", () => s.Picks.All(p => p.Video != null)); d.Start(s); Is("in the order of the links", "Video a | Video b | Video c | Video d", All(d.Rows.Select(r => r.Title)));
        Until("two run", () => d.Rows.Count(r => r.State == State.Running && r.Done == .5) == 2); Thread.Sleep(100); Turn(); Is("the others wait", 2, d.Rows.Count(r => r.State == State.Waiting));
        var gone = d.Rows.First(r => r.State == State.Running); d.Cancel(gone); d.Cancel(d.Rows.Last()); Is("off the list", 2, d.Rows.Count); e.Hold = false; Until("the rest is saved", () => d.Rows.All(r => r.State == State.Saved) && !d.Busy); Is("never more than two", 2, e.Most);
        Is("only those files", 2, Directory.GetFiles(lib.Folder).Length); Until("nothing left behind", () => Clean("queue")); Ok("nothing asked twice", e.Asked.Count(x => x.Contains("-J")) == 4 && e.Asked.Where(x => !x.Contains("-J")).All(x => x.Contains("--load-info-json")));

        e.Error = u => "HTTP Error 403: Forbidden"; s = d.Look(Links.Find("https://youtu.be/x")); Until("refused", () => s.Picks[0].Problem == Problem.Refused); e.Error = u => null; d.Again(s); Until("looked up again", () => s.Picks[0].Video != null);
        e.Error = u => "HTTP Error 429"; s.Audio = true; d.Start(s); Until("failed", () => d.Rows[0].State == State.Failed); Is("why", "The site said no for now", d.Rows[0].Status); Ok("the link was asked too, after --", e.Asked.Last().EndsWith("-- https://youtu.be/x")); e.Error = u => null; d.Retry(d.Rows[0]); Until("the retry works", () => d.Rows[0].State == State.Saved); Ok("sound", d.Rows[0].File.EndsWith(".m4a") && d.Rows[0].Type == "audio/mp4");
        File.WriteAllText(Path.Combine(root, "queue", "file"), ""); var good = lib.Folder; lib.Folder = Path.Combine(root, "queue", "file", "x"); s = d.Look(Links.Find("https://youtu.be/y")); Until("found", () => s.Picks[0].Video != null); d.Start(s); Until("a folder that can't be used is said", () => d.Rows[0].Problem == Problem.Folder); d.Remove(d.Rows[0]); lib.Folder = good;

        Is("the list is still there next time", All(d.Rows.Select(r => r.Name + r.File)), All(new Library(Path.Combine(root, "queue")).Load().Select(r => r.Name + r.File)));
        using (File.OpenRead(d.Rows[0].File)) { d.DeleteHere(d.Rows[0]); Is("an open file stays", "It is open somewhere", d.Rows[0].Status); } var f = d.Rows[0].File; d.DeleteHere(d.Rows[0]); Ok("deleted", !File.Exists(f) && d.Rows.Count == 2); File.Delete(d.Rows[0].File); d.Refresh(); Is("deleted in the folder", 1, d.Rows.Count);
        File.WriteAllText(Path.Combine(root, "queue", "list.json"), "{ damaged"); Is("a damaged list is no crash", 0, new Library(Path.Combine(root, "queue")).Load().Count); Ok("and is kept", File.Exists(Path.Combine(root, "queue", "list.json.damaged")));
    }

    // ---- The window, on a desktop of its own
    static IEnumerable<X> Inside<X>(DependencyObject o) where X : class { for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var c = VisualTreeHelper.GetChild(o, i); if (c is X) yield return c as X; foreach (var x in Inside<X>(c)) yield return x; } }
    static string NameOf(FrameworkElement e) { var p = UIElementAutomationPeer.CreatePeerForElement(e); return p == null ? "" : p.GetName(); }
    static ButtonBase Button(Window w, string name) { Turn(); var b = Inside<ButtonBase>(w).FirstOrDefault(x => x.IsVisible && NameOf(x) == name); if (b == null) throw new Exception("No button " + name + " in: " + All(Inside<ButtonBase>(w).Where(x => x.IsVisible).Select(x => NameOf(x)))); return b; }
    static void Press(Window w, string name)
    {
        var p = UIElementAutomationPeer.CreatePeerForElement(Button(w, name)); var i = p.GetPattern(PatternInterface.Invoke) as IInvokeProvider; if (i != null) i.Invoke(); else { var s = p.GetPattern(PatternInterface.SelectionItem) as ISelectionItemProvider; if (s != null) s.Select(); else ((IToggleProvider)p.GetPattern(PatternInterface.Toggle)).Toggle(); } Turn();
    }
    static void Key(Window w, Key k) { var on = Keyboard.FocusedElement as UIElement ?? w; var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w), 0, k) { RoutedEvent = Keyboard.PreviewKeyDownEvent }; on.RaiseEvent(e); if (!e.Handled) { e.RoutedEvent = Keyboard.KeyDownEvent; on.RaiseEvent(e); } Turn(); }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr a, IntPtr b);
    /// <summary>What a right click on a line does. WPF only makes this event itself, from the real mouse.</summary>
    static List<MenuItem> Menu(ListBox rows, int n)
    {
        Turn(); rows.ScrollIntoView(rows.Items[n]); Turn(); var on = Inside<Border>(rows.ItemContainerGenerator.ContainerFromIndex(n)).First(); var e = (ContextMenuEventArgs)Activator.CreateInstance(typeof(ContextMenuEventArgs), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, null, new object[] { on, true }, null); e.RoutedEvent = ContextMenuService.ContextMenuOpeningEvent; on.RaiseEvent(e); return rows.ContextMenu.Items.Cast<MenuItem>().ToList();
    }
    static void Choose(ListBox rows, int n, string what) { Menu(rows, n).Single(i => (string)i.Header == what).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Turn(); }
    static void Shot(Window w, string dir, string name, double scale = 1)
    {
        if (dir == null) return; Turn(); Thread.Sleep(150); Turn(); var g = (FrameworkElement)w.Content; var b = new RenderTargetBitmap((int)(g.ActualWidth * scale), (int)(g.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32); b.Render(g); var p = new PngBitmapEncoder(); p.Frames.Add(BitmapFrame.Create(b)); using (var f = File.Create(Path.Combine(dir, name + ".png"))) p.Save(f);
    }
    static byte[] Crop(BitmapSource from, int x, int y, int w, int h) { var p = new PngBitmapEncoder(); p.Frames.Add(BitmapFrame.Create(new CroppedBitmap(from, new Int32Rect(x, y, w, h)))); using (var m = new MemoryStream()) { p.Save(m); return m.ToArray(); } }

    static void Ui(string shots, string design)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; app.Resources.MergedDictionaries.Add((ResourceDictionary)MainWindow.LoadXaml("Styles.xaml")); Theme.Force = true; Theme.Apply(app.Resources);
        var e = new Pretend { Hold = true, At = .64 }; Library lib; var pictures = design == null ? null : BitmapFrame.Create(new Uri(design), BitmapCreateOptions.None, BitmapCacheOption.OnLoad); if (pictures != null) pictures.Freeze();
        var names = new[] { "How to fold a paper crane,TikTok,64", "Ten minute flatbread,YouTube,592", "Harbour at sunrise,Instagram,31", "Fixing a dripping tap,YouTube,378", "Rain on a tin roof,YouTube,2530", "First snow in the garden,TikTok,22", "A walk through the old town,Instagram,58" };
        { // some that were saved before
            lib = new Library(Path.Combine(root, "ui")); lib.Folder = Path.Combine(root, "ui", "Videos"); Directory.CreateDirectory(lib.Folder); var old = new List<Row>();
            for (var i = 0; i < names.Length; i++) { var n = names[i].Split(','); var r = new Row { Id = Row.NewId(), Title = n[0], Site = (Site)Enum.Parse(typeof(Site), n[1]), Seconds = int.Parse(n[2]), Made = 100 - i, Audio = i == 4, File = Path.Combine(lib.Folder, n[0] + ".mp4"), State = State.Saved }; File.WriteAllText(r.File, ""); old.Add(r); if (pictures != null && i < 6) lib.Keep(r.Id, Crop(pictures, 36, 122 + 80 * i, 92, 52)); }
            lib.Save(old);
        }
        var d = New(e, "ui", out lib); lib.Settings["width"] = 900; lib.Settings["height"] = 640; lib.Settings["left"] = 3; lib.Settings["top"] = 4; string opened = null, shown = null; var main = new MainWindow(d, lib, new Engine(Path.Combine(root, "shipped"), Path.Combine(root, "fetched")), new Sharing(d, lib, Path.Combine(root, "ui"), new MyAppsSdk.CloudOptions { Server = "http://127.0.0.1:9", MyApps = Path.Combine(root, "test.exe") })) { OpenFile = f => opened = f, ShowInFolder = f => shown = f }; var w = main.Window; w.Show(); Turn();
        Is("the place is remembered", "3 4 900 640", Math.Round(w.Left) + " " + Math.Round(w.Top) + " " + w.Width + " " + w.Height); var rows = (ListBox)w.FindName("Rows"); var box = (TextBox)w.FindName("Address"); Is("the list", 7, rows.Items.Count); Shot(w, shots, "1-list");
        Is("no hints", 0, Inside<FrameworkElement>(w).Count(x => x.ToolTip != null)); Is("every button has a name", 0, Inside<ButtonBase>(w).Count(x => x.IsVisible && !(x is RepeatButton) && NameOf(x) == ""));
        Is("what a screen reader says", "How to fold a paper crane, TikTok, 1:04, On this PC", new ListBoxItemAutomationPeer(rows.Items[0], (SelectorAutomationPeer)UIElementAutomationPeer.CreatePeerForElement(rows)).GetName());

        var fire = "{\"title\":\"Building a small campfire\",\"duration\":756,\"thumbnail\":\"https://p/fire\",\"formats\":[" + Sound + "," + F("4", 2160, "vp9", "none", 1470) + "," + F("1", 1080, "avc1", "none", 185) + "," + F("2", 720, "avc1", "none", 93) + "," + F("3", 480, "avc1", "none", 40) + "]}"; var usual = Info; var three = fire.Replace(F("4", 2160, "vp9", "none", 1470) + ",", "");
        e.Pictures = u => pictures != null && u == "https://p/fire" ? Crop(pictures, 1024, 124, 144, 81) : null; Info = u => three; Clipboard.SetText("https://www.youtube.com/watch?v=c4mPf1re"); Press(w, "Paste"); Until("found 1", () => Inside<RadioButton>(w).Any(b => b.IsVisible && NameOf(b) == "Best, 1080p, 186 MB")); Thread.Sleep(200); Turn(); Shot(w, shots, "2-choice"); Key(w, System.Windows.Input.Key.Escape); Is("Escape closes it", "", box.Text);
        Info = u => fire; box.Text = "https://www.youtube.com/watch?v=c4mPf1re"; Until("4K is a choice", () => Inside<RadioButton>(w).Any(b => b.IsVisible && NameOf(b) == "4K, 2160p, 1.5 GB")); Ok("Best is chosen", ((RadioButton)Button(w, "Best, 1080p, 186 MB")).IsChecked == true); Shot(w, shots, "4k"); Press(w, "Audio"); Ok("sound has one size", ((RadioButton)Button(w, "Best, M4A, 1 MB")).IsChecked == true); Press(w, "Video"); Press(w, "Medium, 720p, 94 MB"); Press(w, "Download");
        Is("in the list", "Building a small campfire", d.Rows[0].Title); Is("the field is empty again", "", box.Text); Until("it runs", () => d.Rows[0].Done == .64); Ok("the chosen size", e.Asked.Last().Contains("-f 2+140"));
        Info = usual; box.Text = "https://vm.tiktok.com/rope https://youtu.be/two"; Until("two found", () => Inside<CheckBox>(w).Count(b => b.IsVisible && b.IsEnabled) == 2); Shot(w, shots, "several"); Press(w, "Video two"); Press(w, "Download"); Is("only the ticked one", 9, d.Rows.Count);
        e.Hold = false; Until("saved", () => d.Rows[0].State == State.Saved && d.Rows[1].State == State.Saved); rows.SelectedIndex = 0; ((ListBoxItem)rows.ItemContainerGenerator.ContainerFromIndex(0)).Focus(); Key(w, System.Windows.Input.Key.Enter); Is("Enter opens it", d.Rows[0].File, opened); var gone = d.Rows[0]; Key(w, System.Windows.Input.Key.Delete); Ok("Delete deletes it here", !d.Rows.Contains(gone) && !File.Exists(gone.File));

        box.Text = "https://example.com/video"; Turn(); Ok("no video link", ((TextBlock)w.FindName("Wrong")).IsVisible); e.Error = u => "Instagram sent an empty media response. Use --cookies"; box.Text = ""; box.Text = "https://instagram.com/p/C1"; Until("the sign-in is said plainly", () => Inside<TextBlock>(w).Any(t => t.IsVisible && t.Text == "Instagram wants a sign-in")); Shot(w, shots, "sign-in"); ((Button)w.FindName("Shut")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Turn(); e.Error = u => null;

        // The menu of a line, and names that are not Latin
        Info = u => "{\"title\":\"" + (u.EndsWith("ar") ? "\u0637\u0631\u064A\u0642\u0629 \u0627\u0644\u062E\u0628\u0632: 100%" : "Cats \uD83D\uDE3A\uD83C\uDFFD?") + "\",\"duration\":45,\"formats\":[" + F("1", 1080, "avc1", "mp4a", 9) + "]}"; box.Text = "https://youtu.be/ar https://youtu.be/em"; Until("found both", () => Inside<CheckBox>(w).Count(b => b.IsVisible && b.IsEnabled) == 2); Press(w, "Download"); Until("saved both", () => d.Rows[0].State == State.Saved && d.Rows[1].State == State.Saved);
        Is("an Arabic file name", "\u0637\u0631\u064A\u0642\u0629 \u0627\u0644\u062E\u0628\u0632 100%.mp4", Path.GetFileName(d.Rows[0].File)); Is("one with emoji", "Cats \uD83D\uDE3A\uD83C\uDFFD.mp4", Path.GetFileName(d.Rows[1].File)); Shot(w, shots, "names"); Is("they are found again", 2, new Library(Path.Combine(root, "ui")).Load().Count(r => r.Id == d.Rows[0].Id || r.Id == d.Rows[1].Id));
        Is("its menu", "Open | Show in folder | Delete here", All(Menu(rows, 0).Select(i => i.Header))); Choose(rows, 0, "Open"); Is("Open", d.Rows[0].File, opened); Choose(rows, 1, "Show in folder"); Is("Show in folder", d.Rows[1].File, shown); foreach (var n in new[] { 1, 0 }) { var f = d.Rows[n].File; Choose(rows, n, "Delete here"); Ok("Delete here", !File.Exists(f)); } Info = usual;

        // Maximized, and a screen at 150 %
        Press(w, "Maximize"); var body = (FrameworkElement)w.FindName("Root"); var dpi = VisualTreeHelper.GetDpi(w).DpiScaleX; Point p1 = body.PointToScreen(new Point(0, 0)), p2 = body.PointToScreen(new Point(body.ActualWidth, body.ActualHeight)); Rect seen = new Rect(p1.X / dpi, p1.Y / dpi, (p2.X - p1.X) / dpi, (p2.Y - p1.Y) / dpi), screen = SystemParameters.WorkArea;
        Ok("maximized it fills the screen and nothing is cut off: " + seen + " of " + screen, Math.Abs(seen.Left - screen.Left) + Math.Abs(seen.Top - screen.Top) + Math.Abs(seen.Right - screen.Right) + Math.Abs(seen.Bottom - screen.Bottom) < 3); Shot(w, shots, "maximized"); Press(w, "Restore"); Is("and back", "900 640", w.Width + " " + w.Height);
        var hwnd = new System.Windows.Interop.WindowInteropHelper(w).Handle; var to = System.Runtime.InteropServices.Marshal.AllocHGlobal(16); System.Runtime.InteropServices.Marshal.Copy(new[] { 0, 0, 1350, 960 }, 0, to, 4); SendMessage(hwnd, 0x2E0, new IntPtr(144 << 16 | 144), to); Turn();
        Is("150 %", 1.5, VisualTreeHelper.GetDpi(w).DpiScaleX); Is("the same layout, larger", "900 640", Math.Round(w.ActualWidth) + " " + Math.Round(w.ActualHeight)); Shot(w, shots, "150", 1.5); System.Runtime.InteropServices.Marshal.Copy(new[] { 0, 0, (int)(900 * dpi), (int)(640 * dpi) }, 0, to, 4); SendMessage(hwnd, 0x2E0, new IntPtr((int)(96 * dpi) << 16 | (int)(96 * dpi)), to); Turn();

        // The third picture: running, failed, running
        e.Hold = true; Info = u => u.EndsWith("rope") ? "{\"title\":\"Tying a bowline knot\",\"duration\":45,\"thumbnail\":\"https://p/rope\",\"formats\":[" + F("1", 1080, "avc1", "mp4a", 9) + "]}" : three; foreach (var r in d.Rows.Where(r => r.Title.StartsWith("Building")).ToList()) d.DeleteHere(r);
        e.Pictures = u => pictures == null ? null : u == "https://p/fire" ? Crop(pictures, 1024, 124, 144, 81) : Crop(pictures, 1996, 202, 92, 52); box.Text = "https://instagram.com/p/rope"; Until("found 2", () => ((Button)w.FindName("Go")).IsVisible); Thread.Sleep(100); Turn(); e.Error = u => "HTTP Error 403"; Press(w, "Download"); Until("failed", () => d.Rows[0].State == State.Failed); e.Error = u => null;
        box.Text = "https://youtu.be/fire"; Until("found 3", () => ((Button)w.FindName("Go")).IsVisible); Thread.Sleep(100); Turn(); Press(w, "Download"); Until("runs", () => d.Rows[0].Done == .64); Shot(w, shots, "3-running"); Until("Cancel is there", () => Button(w, "Cancel") != null); Press(w, "Cancel"); Ok("cancelled", d.Rows[0].State == State.Failed);

        Press(w, "Settings"); Shot(w, shots, "settings"); Ok("settings", Button(w, "Change folder").IsVisible && Button(w, "Update site support").IsVisible); Press(w, "Back"); Theme.Force = false; Theme.Apply(app.Resources); Shot(w, shots, "light"); Key(w, System.Windows.Input.Key.Escape);
        foreach (var r in d.Rows.ToList()) if (r.State == State.Failed) d.Remove(r); else d.DeleteHere(r); Turn(); Ok("empty", ((UIElement)w.FindName("Welcome")).IsVisible && Button(w, "Sign in with My Apps") != null); Theme.Force = true; Theme.Apply(app.Resources); Shot(w, shots, "4-empty"); main.Remember(); w.Close();
    }

    delegate bool Each(IntPtr h, IntPtr x);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool EnumWindows(Each f, IntPtr x);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder t, int n);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int m, IntPtr a, IntPtr b);
    static string Seen(int id) { var all = ""; EnumWindows((h, x) => { int pid; GetWindowThreadProcessId(h, out pid); var t = new StringBuilder(100); GetWindowText(h, t, 100); if (pid == id) all += "[" + t + " " + IsWindowVisible(h) + "]"; return true; }, IntPtr.Zero); return all; }
    static IntPtr WindowOf(int id) { var found = IntPtr.Zero; EnumWindows((h, x) => { int pid; GetWindowThreadProcessId(h, out pid); var t = new StringBuilder(100); if (pid == id && IsWindowVisible(h) && GetWindowText(h, t, 100) > 0 && t.ToString() == "VidDown") found = h; return true; }, IntPtr.Zero); return found; }

    /// <summary>The finished program itself: opens once, comes back for a second start, and remembers its place.</summary>
    static void Start(string exe)
    {
        var data = Path.Combine(root, "app-" + Path.GetFileName(root)); Func<Process> open = () => Process.Start(new ProcessStartInfo(exe, "--data " + Engine.Quote(data)) { UseShellExecute = false });
        using (var p = open()) try
            {
                var h = IntPtr.Zero; Until("the window", () => { if (p.HasExited) throw new Exception("It ended: " + p.ExitCode); h = WindowOf(p.Id); return h != IntPtr.Zero; }, 20); using (var second = open()) { Ok("a second start ends by itself", second.WaitForExit(10000)); Is("without a problem", 0, second.ExitCode); } Ok("the first goes on", !p.HasExited);
                PostMessage(h, 0x10, IntPtr.Zero, IntPtr.Zero); Ok("closing ends it", p.WaitForExit(10000)); Is("without a problem", 0, p.ExitCode); Ok("the place is kept", File.ReadAllText(Path.Combine(data, "settings.json")).Contains("width")); Ok("nothing in the log", !File.Exists(Path.Combine(data, "log.txt")));
            }
            catch (Exception e) { throw new Exception("Windows: " + Seen(p.Id) + ", files: " + (Directory.Exists(data) ? All(Directory.GetFiles(data).Select(f => File.ReadAllText(f))) : "none"), e); }
            finally { if (!p.HasExited) p.Kill(); }
    }

    /// <summary>The real programs and the real sites. The files go again with the folder.</summary>
    static void Real(string engine, string[] links, string log)
    {
        var place = Path.Combine(root, "real 100% \u0645\u0631\u062D\u0628\u0627"); var lib = new Library(place); lib.Folder = Path.Combine(place, "Videos"); Directory.CreateDirectory(lib.Folder); var d = new Downloads(new Engine(engine, Path.Combine(place, "engine")), lib, Path.Combine(place, "work"), x => ui.BeginInvoke(x)) { Delete = File.Delete };
        Action<string> say = t => File.AppendAllText(log, t + "\n"); Func<bool> clean = () => Directory.GetFileSystemEntries(Path.Combine(place, "work")).Length == 0;
        foreach (var l in links) foreach (var audio in l.Contains("youtu") ? new[] { false, true } : new[] { false })
        {
            var t = Stopwatch.StartNew(); var s = d.Look(Links.Find(l)); Until("an answer", () => !s.Picks.Any(p => p.Looking), 120); if (s.Picks[0].Problem != null) { say(l + ": " + s.Picks[0].Problem.Title); continue; }
            var looked = t.Elapsed.TotalSeconds; var v = s.Picks[0].Video; s.Audio = audio; d.Start(s); Until("downloaded", () => !d.Busy, 300); var r = d.Rows[0]; say(string.Format("{0}: found in {1:0.0} s ({2}), {3} after {4:0.0} s, {5}, {6}, picture {7}", l, looked, All(v.Choices.Select(c => Media.Name(c.Key, c.Value.Side) + (c.Value.Bytes == null ? "" : " " + Words.Size(c.Value.Bytes.Value)))), r.State, t.Elapsed.TotalSeconds, r.Status, r.File == null ? "no file" : Path.GetFileName(r.File) + " " + r.Size, r.Thumb == null ? "none" : r.Thumb.Length + " bytes"));
            if (r.State == State.Saved) { var i = new ProcessStartInfo(Path.Combine(engine, "ffmpeg.exe"), "-hide_banner -i \"" + r.File + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, StandardErrorEncoding = Encoding.UTF8 }; using (var p = Process.Start(i)) say(string.Join("\n", p.StandardError.ReadToEnd().Split('\n').Where(x => x.Contains("Stream #")).Select(x => "   " + x.Trim()))); }
        }
        var early = Path.Combine(place, "early"); Directory.CreateDirectory(early); File.WriteAllText(Path.Combine(early, "yt-dlp-2020.01.01.exe"), ""); var up = new Engine(early, Path.Combine(place, "later")); Is("the real release page has a newer one", true, up.Update()); say("updated to yt-dlp " + up.Version);
        // Cancel in the middle, with the real programs running
        var c0 = d.Look(Links.Find("https://www.youtube.com/watch?v=aqz-KE-bpKQ")); Until("found", () => !c0.Picks.Any(p => p.Looking), 120); if (c0.Picks[0].Video != null) { c0.Tier = Media.Larger; d.Start(c0); Until("it runs", () => d.Rows[0].Done > .001 || !d.Busy, 120); say("cancelled at " + d.Rows[0].Percent + " " + d.Rows[0].Status); var files = Directory.GetFiles(lib.Folder).Length; d.Cancel(d.Rows[0]); Until("nothing left behind after Cancel", clean, 10); Is("no new file", files, Directory.GetFiles(lib.Folder).Length); }
        Until("the work folder is empty", clean, 10); Is("no program left running", 0, Process.GetProcesses().Count(p => { try { return p.ProcessName.StartsWith("yt-dlp-") && p.MainModule.FileName.StartsWith(engine, StringComparison.OrdinalIgnoreCase); } catch { return false; } }));
    }
}
