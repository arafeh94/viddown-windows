using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using MyAppsSdk;
using VidDown;

/// <summary>VidDown on a desktop nobody sees, told what to do over http://127.0.0.1: for trying it together with the phone's. The sites are pretended, unless a link comes with real=1; the list, the files and the window are real.</summary>
static partial class T
{
    static string Hash(string file) { using (var h = SHA256.Create()) using (var f = File.OpenRead(file)) return BitConverter.ToString(h.ComputeHash(f)).Replace("-", "").ToLowerInvariant(); }

    static void Drive(string at, string ctl, string exe, int port, string engine)
    {
        server = at; control = ctl; standIn = exe; SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(ui)); var real = Words.Now; var end = false;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; app.Resources.MergedDictionaries.Add((ResourceDictionary)MainWindow.LoadXaml("Styles.xaml")); Theme.Force = true; Theme.Apply(app.Resources);
        Pc pc = null; Window w = null; var quit = false; Action open = () => { quit = false; pc = new Pc("drive"); var p = pc; var main = new MainWindow(pc.D, pc.Lib, null, pc.S); w = main.Window; Program.Closing(main, p.D, p.S, () => quit = true); w.Show(); Turn(); };
        Func<string> list = () => J.Write(new System.Collections.Generic.Dictionary<string, object> { { "signedIn", pc.S.SignedIn }, { "busy", pc.S.Busy || pc.D.Busy }, { "window", w.IsVisible }, { "quit", quit }, { "rows", pc.D.Rows.Select(r => new System.Collections.Generic.Dictionary<string, object> { { "id", r.Id }, { "title", r.Title }, { "sub", r.Sub }, { "status", r.Status }, { "action", r.Action }, { "made", r.Made }, { "size", r.Size }, { "path", r.File }, { "cloud", r.Cloud }, { "until", r.Until }, { "upload", r.Upload }, { "picture", r.Thumb == null ? 0 : r.Thumb.Length }, { "sha256", r.File != null && r.State == State.Saved ? Hash(r.File) : null } }).ToArray() } });
        Func<HttpListenerRequest, string> act = q =>
        {
            var a = new System.Collections.Specialized.NameValueCollection(); foreach (var x in q.RawUrl.Split('?').Skip(1).SelectMany(x => x.Split('&'))) { var kv = x.Split(new[] { '=' }, 2); a[kv[0]] = kv.Length < 2 ? "" : Uri.UnescapeDataString(kv[1].Replace('+', ' ')); } /* QueryString reads it as if it were not UTF-8 */ Func<Row> row = () => pc.D.Rows.Single(r => r.Id == a["id"]);
            switch (q.Url.AbsolutePath)
            {
                case "/": break;
                case "/sign-in": As(a["who"] ?? "ann", a["machine"] ?? "pc", () => pc.S.SignIn()); if (pc.S.Problem != null) throw new Exception(pc.S.Problem); break;
                case "/sign-out": Wait(pc.S.SignOut()); break;
                case "/get": // a finished download from a site: mb megabytes of anything, or the bytes of file; picture is a JPEG
                    var title = a["title"] ?? "From the PC"; var jpeg = a["picture"]; pc.E.Pictures = u => jpeg == null ? null : File.ReadAllBytes(jpeg); var before = Info; Info = u => "{\"title\":" + J.Write(title) + ",\"duration\":64,\"thumbnail\":\"https://p/x\",\"formats\":[" + Sound + "," + F("h1080", 1080, "avc1", "none", 17) + "]}";
                    pc.E.Content = a["file"] != null ? File.ReadAllBytes(a["file"]) : Content(Environment.TickCount, int.Parse(a["mb"] ?? "5")); pc.E.Real = a["real"] == "1" ? new Engine(engine, Path.Combine(root, "engine")) : null; try { var n = pc.D.Rows.Count; var s = pc.D.Look(Links.Find(a["link"] ?? "https://youtu.be/pc" + Row.NewId().Substring(0, 9))); Until("found", () => !s.Picks[0].Looking, 120); if (s.Picks[0].Problem != null) throw new Exception(s.Picks[0].Problem.Title); s.Tier = int.Parse(a["tier"] ?? "0"); s.Audio = a["audio"] != null; pc.D.Start(s); Until("saved", () => pc.D.Rows.Count > n && !pc.D.Busy, 300); } finally { Info = before; }
                    break;
                case "/download": pc.S.Download(row()); break;
                case "/cancel": pc.D.Cancel(row()); break;
                case "/stop-sharing": pc.S.Stop(row()); break;
                case "/delete-here": pc.D.DeleteHere(row()); break;
                case "/share": pc.S.On = a["on"] != "0"; break;
                case "/clock": var days = double.Parse(a["days"], System.Globalization.CultureInfo.InvariantCulture); Words.Now = () => real() + (long)(days * Sharing.Day); pc.S.Tick(); break;
                case "/close": w.Close(); break;
                case "/show": w.Show(); break;
                case "/restart": pc.Quit(); w.Close(); open(); break; // as if VidDown was stopped just now
                case "/shot": Shot(w, a["to"], a["name"] ?? "window"); break;
                case "/quit": end = true; break;
                default: throw new Exception("What?");
            }
            Turn(); return list();
        };
        open(); var l = new HttpListener(); l.Prefixes.Add("http://127.0.0.1:" + port + "/"); l.Start();
        new Thread(() =>
        {
            try
            {
                while (true)
                {
                    var c = l.GetContext(); string said; try { said = (string)ui.Invoke(new Func<string>(() => act(c.Request))); } catch (Exception e) { if (e is HttpListenerException) throw; c.Response.StatusCode = 500; said = e.ToString(); }
                    var b = Encoding.UTF8.GetBytes(said + "\n"); c.Response.ContentType = "application/json; charset=utf-8"; c.Response.OutputStream.Write(b, 0, b.Length); c.Response.Close();
                }
            }
            catch (HttpListenerException) { } catch (ObjectDisposedException) { }
        }) { IsBackground = true }.Start();
        while (!end) { Turn(); Thread.Sleep(20); } Thread.Sleep(300); l.Close(); pc.Quit(); w.Close();
    }
}
