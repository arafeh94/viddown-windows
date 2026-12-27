using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using MyAppsSdk;

namespace VidDown
{
    /// <summary>A shared video as it goes through the account: the agreement with VidDown for Android.</summary>
    public static class Item
    {
        public const string Prefix = "v:"; const int Picture = 30000;

        public static string Write(Row r)
        {
            var thumb = r.Thumb == null ? "" : Convert.ToBase64String(r.Thumb); var title = r.Title.Length > 200 ? r.Title.Substring(0, char.IsHighSurrogate(r.Title[199]) ? 199 : 200) : r.Title;
            return J.Write(new Dictionary<string, object> { { "kind", "video" }, { "title", title }, { "site", r.Site.ToString() }, { "seconds", r.Seconds }, { "audio", r.Audio }, { "link", r.Url ?? "" }, { "size", r.Size }, { "type", r.Type ?? "video/mp4" },
                { "from", r.From ?? "" }, { "phone", r.Phone }, { "made", r.Made }, { "thumb", thumb.Length > Picture ? "" : thumb }, { "file", r.Cloud }, { "until", r.Until } });
        }

        /// <summary>Null for what this version doesn't understand, or what isn't there yet. That is left alone.</summary>
        public static Row Read(string id, string text)
        {
            if (!Regex.IsMatch(id, @"\Av:[0-9a-f]{16}\z")) return null; Dictionary<string, object> j; Site site;
            try { j = J.Parse(text) as Dictionary<string, object>; } catch (Exception e) { if (!(e is ArgumentException || e is InvalidOperationException)) throw; return null; }
            string file = j.Text("file"), title = j.Text("title"); double until = j.Number("until"), made = j.Number("made"), size = j.Number("size"), seconds = j.Number("seconds");
            if (j.Text("kind") != "video" || file == null || !Regex.IsMatch(file, @"\A[0-9a-f]{32}\z") || !Enum.TryParse(j.Text("site"), out site) || !Enum.IsDefined(typeof(Site), site) || !(until > 0 && until < 1e15) || !(made > 0 && made < 1e15)) return null;
            byte[] thumb = null; var t = j.Text("thumb"); if (t != null && t.Length <= Picture) try { thumb = Convert.FromBase64String(t); } catch (FormatException) { }
            title = title == null ? "" : Words.Line(title); if (title.Length > 200) title = title.Substring(0, 200);
            return new Row { Id = id.Substring(2), Title = title == "" ? "Video" : title, Site = site, Seconds = seconds > 0 && seconds < 1e7 ? (int)seconds : (int?)null, Audio = j.Yes("audio"), Url = j.Text("link"), Size = size > 0 && size < 1e13 ? (long)size : 0, Type = j.Text("type"),
                From = j.Text("from"), Phone = j.Yes("phone"), Made = (long)made, Thumb = thumb, Cloud = file, Until = (long)until, State = State.Away };
        }
    }

    /// <summary>
    /// The same list on all of the person's devices, through the My Apps SDK (MyAppsCloud.cs). A finished download goes up in the background, one after the other; its line reaches the
    /// others when all of it is there. Runs on the window's thread; only the SDK's own work happens elsewhere.
    /// </summary>
    public sealed class Sharing : IDisposable
    {
        const string Package = "com.arafeh.downloader"; public const long Day = 86400000; const int Days = 7;
        readonly Downloads downloads; readonly Library library; readonly Cloud cloud; readonly Dispatcher ui; readonly string incoming; readonly DispatcherTimer minute;
        CancellationTokenSource signingIn, sending; Row going; bool removing, closed, asking; DateTime next, asked; int fresh; long biggest = long.MaxValue;

        /// <summary>The account, or what is known about it, has changed.</summary>
        public event Action Changed = delegate { };

        /// <summary>Other options are for the tests: another server and a stand-in for My Apps.</summary>
        public Sharing(Downloads downloads, Library library, string data, CloudOptions options)
        {
            this.downloads = downloads; this.library = library; ui = Dispatcher.CurrentDispatcher; Open = !library.Settings.Yes("closed"); if (library.Settings.Number("biggest") > 0) biggest = (long)library.Settings.Number("biggest"); incoming = Path.Combine(data, "incoming");
            options.Package = Package; options.Folder = Path.Combine(data, "sync"); options.Log = Note; cloud = new Cloud(options);
            // Received only counts when this returns, so it waits for the window's thread. When VidDown is closing it throws, and they come again.
            cloud.Changed += list => ui.Invoke(new Action(() => { foreach (var c in list) Receive(c); library.Save(downloads.Rows); }));
            cloud.SendEverything += () => { List<CloudChange> all = null; ui.Invoke(new Action(() => all = downloads.Rows.Where(r => r.Cloud != null && r.Until > Words.Now()).Select(r => new CloudChange { Id = Item.Prefix + r.Id, Text = Item.Write(r), ChangedAt = Time(r.Stamp > 0 ? r.Stamp : r.Made) }).ToList())); cloud.Save(all); };
            cloud.SignedOut += () => Later(() => { Forget(); Changed(); }); cloud.StatusChanged += s => Later(() => { if (s == CloudStatus.UpToDate) { next = default(DateTime); if (biggest == long.MaxValue) Look(); Pump(); } Changed(); });
            downloads.Finished += Share; downloads.Left += r => { if (r.Upload != null) StopUpload(r); };
            minute = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = TimeSpan.FromMinutes(1) }; minute.Tick += delegate { Tick(); };
        }

        public void Start()
        {
            if (!cloud.IsSignedIn) Forget(); // signed out just before VidDown was closed the last time
            var known = new HashSet<string>(downloads.Rows.Where(r => r.State == State.Away).Select(r => r.Cloud));
            if (Directory.Exists(incoming)) foreach (var f in Directory.GetFiles(incoming)) if (!f.EndsWith(".part", StringComparison.Ordinal) || !known.Contains(Path.GetFileName(f).Split('.')[0])) Erase(f);
            cloud.Start(); minute.Start(); Tick(); Look(); Mark();
        }
        public void Dispose() { closed = true; minute.Stop(); if (signingIn != null) signingIn.Cancel(); cloud.Dispose(); }

        void Later(Action a) { ui.BeginInvoke(a); }
        static DateTime Time(long ms) { return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(ms); }
        static void Note(Exception e) { if (e is System.Net.WebException) return; var c = e as CloudException; if (c == null) Log.Write(e); else if (c.Code != "offline" && c.Code != "cancelled") Log.Write("My Apps: " + c.Code + ", " + c.Message); }
        static bool Expected(Exception e) { return e is CloudException || e is OperationCanceledException || e is IOException || e is UnauthorizedAccessException; }

        // ---- The account

        public bool SignedIn { get { return cloud.IsSignedIn; } }
        public bool SigningIn { get { return signingIn != null; } }
        public bool HasMyApps { get { return cloud.HasMyApps; } }
        public string Name { get { return string.IsNullOrWhiteSpace(cloud.Name) ? cloud.Email ?? "" : cloud.Name; } }
        public string Email { get { return cloud.Email ?? ""; } }
        /// <summary>Why the last try to sign in didn't work, or null.</summary>
        public string Problem { get; private set; }

        /// <summary>My Apps asks the person. Without My Apps its page opens. A second press while it asks stops that.</summary>
        public async Task SignIn()
        {
            if (signingIn != null) { signingIn.Cancel(); return; } Problem = null; signingIn = new CancellationTokenSource(); Changed();
            try { if (cloud.HasMyApps) { await cloud.SignIn(signingIn.Token); biggest = long.MaxValue; SetOpen(true); Look(); } else await cloud.OpenMyApps(); }
            catch (OperationCanceledException) { }
            catch (CloudException e) { Note(e); if (e.Code != "cancelled") Problem = e.Message; }
            catch (System.ComponentModel.Win32Exception e) { Log.Write(e); Problem = "My Apps didn't open. Try again."; }
            finally { signingIn = null; Changed(); }
        }
        public Task SignOut() { return cloud.SignOut(); }

        /// <summary>Nothing of one account may get into another: the others' videos go, and those on this PC are only here again.</summary>
        void Forget()
        {
            foreach (var r in downloads.Rows.ToList()) { if (r.Upload != null) { r.Upload = null; r.Sending = null; } r.Refused = false; Unlink(r); }
            biggest = long.MaxValue; library.Settings.Remove("biggest"); library.SaveSettings(); Mark();
            if (sending != null) sending.Cancel(); library.Ended.Clear(); library.Unwanted.Clear(); library.Unlink(); Save();
            if (Directory.Exists(incoming)) foreach (var f in Directory.GetFiles(incoming)) Erase(f);
        }
        void Save() { library.Save(downloads.Rows); library.SaveShared(); }

        /// <summary>False when the server keeps no files for this account. Asked again at the next start or sign-in.</summary>
        public bool Open { get; private set; }
        void SetOpen(bool open) { Open = open; library.Settings["closed"] = !open; library.SaveSettings(); }
        /// <summary>Asks what the server takes now: at the start, after signing in, every quarter of an hour, and after it refused one.</summary>
        async void Look() { if (asking || closed || !cloud.IsSignedIn) return; asking = true; asked = DateTime.UtcNow; try { await Space(); } finally { asking = false; } }
        /// <summary>Says which videos are over the limit for one file. What waits and is over it is never tried.</summary>
        void Mark()
        {
            var on = cloud.IsSignedIn && Open && On;
            foreach (var r in downloads.Rows) { if (on && r.Upload != null && r != going && r.Size > biggest) { library.Unwanted.Add(r.Upload); r.Upload = null; } r.TooBig = on && r.State == State.Saved && r.Cloud == null && r.Upload == null && (r.Refused || r.Size > biggest); }
        }
        void Close() { if (!Open) return; SetOpen(false); foreach (var r in downloads.Rows) if (r.Upload != null) { r.Upload = null; r.Sending = null; } library.Save(downloads.Rows); Mark(); Changed(); }

        /// <summary>"Share to my devices" in Settings.</summary>
        public bool On
        {
            get { return !library.Settings.ContainsKey("share") || library.Settings.Yes("share"); }
            set { library.Settings["share"] = value; library.SaveSettings(); if (!value) foreach (var r in downloads.Rows) if (r.Upload != null) StopUpload(r); Mark(); }
        }
        /// <summary>Null when it isn't known now.</summary>
        public async Task<CloudSpace> Space()
        {
            try
            {
                var s = await cloud.GetSpace(); if (closed || !cloud.IsSignedIn) return s; var most = Math.Min(s.Biggest, s.Limit);
                if (most > biggest) foreach (var r in downloads.Rows) r.Refused = false;
                if (most != biggest) { biggest = most; library.Settings["biggest"] = most; library.SaveSettings(); } if (!Open) { SetOpen(true); Changed(); } Mark(); Save(); return s;
            }
            catch (CloudException e) { Note(e); if (e.Code == "no-files") Close(); return null; }
            catch (OperationCanceledException) { return null; }
        }

        /// <summary>Something is on its way that should end before VidDown does. Without a connection this is over after about a minute, and it goes on the next time.</summary>
        public bool Busy { get { return going != null || removing || (cloud.IsSignedIn && cloud.NotSent > 0 && (cloud.Status == CloudStatus.UpToDate || cloud.Status == CloudStatus.Connecting)); } }

        // ---- From this PC to the others

        void Share(Row r) { if (!cloud.IsSignedIn || !Open || !On) return; if (r.Size > biggest) { Mark(); return; } r.Upload = Cloud.NewFileId(); library.Save(downloads.Rows); Pump(); }

        /// <summary>Sends the next one. The id is kept on the disk before anything is sent, so after a break, or the next time VidDown runs, the same upload goes on.</summary>
        async void Pump()
        {
            if (closed || going != null || !cloud.IsSignedIn || DateTime.UtcNow < next) return;
            var r = downloads.Rows.Where(x => x.Upload != null && x.State == State.Saved).OrderBy(x => x.Made).FirstOrDefault(); if (r == null) { RemoveUnwanted(); return; }
            var id = r.Upload; var stop = sending = new CancellationTokenSource(); going = r; Func<bool> still = () => r.Upload == id && !stop.IsCancellationRequested; CloudFile f = null; string code = null; r.Sending = 0;
            try { f = await cloud.Upload(id, r.File, r.Type ?? "video/mp4", Days, (now, all) => Later(() => { if (still() && r.Sending != null) r.Sending = (double)now / all; }), stop.Token); }
            catch (Exception e) { if (!Expected(e)) { Log.Write(e); } else if (!(e is OperationCanceledException)) Note(e); code = e is CloudException ? ((CloudException)e).Code : e is OperationCanceledException ? "stopped" : "disk"; }
            going = null; r.Sending = null; if (closed) return;
            if (still())
            {
                if (f != null) Shared(r, f);
                else if (code == "file-too-big") { r.Upload = null; r.Refused = true; Mark(); Look(); }
                else if (code == "no-files") Close();
                else if (!File.Exists(r.File)) r.Upload = null;
                else if ((code == "gone" || code == "changed" || code == "id-used") && fresh++ < 3) r.Upload = Cloud.NewFileId();
                else next = DateTime.UtcNow.AddMinutes(code == "offline" || code == "stopped" ? 1 : 60);
            }
            library.Save(downloads.Rows); Later(Pump);
        }
        void Shared(Row r, CloudFile f)
        {
            fresh = 0; r.Upload = null; r.Cloud = f.Id; r.Until = (long)(f.Until - Time(0)).TotalMilliseconds; r.Size = f.Size; r.Phone = false; r.From = Environment.MachineName; r.Stamp = Words.Now(); library.Save(downloads.Rows); cloud.Save(Item.Prefix + r.Id, Item.Write(r));
            foreach (var old in downloads.Rows.Where(x => x.Cloud != null && f.Removed.Contains(x.Cloud)).ToList()) { cloud.Delete(Item.Prefix + old.Id); Unlink(old); } // they made room
        }

        void StopUpload(Row r) { var id = r.Upload; r.Upload = null; r.Sending = null; if (going == r && sending != null) sending.Cancel(); Unwant(id); }
        /// <summary>The server's copy goes, now or when there is a connection again.</summary>
        void Unwant(string file) { library.Unwanted.Add(file); library.SaveShared(); library.Save(downloads.Rows); RemoveUnwanted(); }
        async void RemoveUnwanted()
        {
            if (removing || closed || going != null || !cloud.IsSignedIn || library.Unwanted.Count == 0) return; removing = true; // an upload has to end first; Pump comes by here afterwards
            try { while (library.Unwanted.Count > 0) { var id = library.Unwanted[0]; await cloud.DeleteFile(id); if (closed) return; library.Unwanted.Remove(id); library.SaveShared(); } }
            catch (Exception e) { if (!Expected(e)) throw; Note(e); }
            finally { removing = false; }
        }

        /// <summary>Takes it off the server and off the list of the other devices. Files that are saved there or here stay.</summary>
        public void Stop(Row r)
        {
            if (r.Upload != null) StopUpload(r); if (r.Cloud == null) return;
            var file = r.Cloud; cloud.Delete(Item.Prefix + r.Id); Unlink(r); Unwant(file);
        }

        // ---- From the others to this PC

        void Receive(CloudChange c)
        {
            if (!c.Id.StartsWith(Item.Prefix, StringComparison.Ordinal)) return; var id = c.Id.Substring(2); var r = downloads.Rows.FirstOrDefault(x => x.Id == id);
            if (c.Deleted) { library.Ended.Remove(id); if (r != null) Unlink(r); return; }
            var got = Item.Read(c.Id, c.Text); if (got == null || library.IsElsewhere(id)) return; got.Stamp = (long)(c.ChangedAt.ToUniversalTime() - Time(0)).TotalMilliseconds;
            if (r != null) { if (r.Cloud != got.Cloud && r.Stop != null) { r.Stop.Cancel(); if (r.Busy) r.State = State.Away; } r.Cloud = got.Cloud; r.Until = got.Until; r.Phone = got.Phone; r.From = got.From; r.Stamp = got.Stamp; r.Tell(); }
            else
            {
                var at = 0; while (at < downloads.Rows.Count && downloads.Rows[at].Made >= got.Made) at++; downloads.Rows.Insert(at, got); library.Keep(id, got.Thumb); r = got;
            }
            library.Ended.Remove(id); if (r.Until <= Words.Now()) End(r);
        }
        /// <summary>It isn't on the server any more. The line stays only when the video is here.</summary>
        void Unlink(Row r)
        {
            if (r.Cloud == null) return; if (r.Stop != null) r.Stop.Cancel(); r.Cloud = null; r.Until = 0; r.Tell(); if (r.File == null) { downloads.Rows.Remove(r); library.Drop(r.Id); } else Mark();
        }
        void End(Row r) { library.Ended[r.Id] = r.Until; Unlink(r); }

        /// <summary>Every minute: the days that are left, what is over, and what couldn't be sent before.</summary>
        public void Tick()
        {
            var now = Words.Now(); foreach (var r in downloads.Rows.Where(x => x.Cloud != null).ToList()) if (r.Until <= now && !r.Busy) End(r); else r.Tell();
            // Another device's clock may be right and this one ahead, so the line of all devices goes only a day later.
            if (cloud.IsSignedIn) foreach (var o in library.Ended.Where(e => e.Value + Day < now).ToList()) { cloud.Delete(Item.Prefix + o.Key); library.Ended.Remove(o.Key); }
            Save(); if (DateTime.UtcNow - asked > TimeSpan.FromMinutes(15)) Look(); Pump();
        }

        static string Extension(string type)
        {
            switch (type) { case "audio/mp4": return ".m4a"; case "audio/mpeg": return ".mp3"; case "video/webm": return ".webm"; case "video/x-matroska": return ".mkv"; case "video/quicktime": return ".mov"; default: return ".mp4"; }
        }
        static void Erase(string file) { try { File.Delete(file); } catch (Exception e) { if (!(e is IOException || e is UnauthorizedAccessException)) throw; } }

        public async void Download(Row r)
        {
            if (r.State != State.Away) return; var stop = r.Stop = new CancellationTokenSource(); string id = r.Cloud, file = Path.Combine(incoming, id + Extension(r.Type)), folder = library.Folder, saved = null, code = null; Func<bool> still = () => r.Stop == stop && !stop.IsCancellationRequested;
            r.Done = 0; r.State = State.Waiting;
            for (var again = true; again;)
            {
                again = false;
                try
                {
                    Directory.CreateDirectory(incoming); await cloud.Download(id, file, (now, all) => Later(() => { if (!still()) return; if (r.State == State.Waiting) r.State = State.Running; r.Done = (double)now / all; }), stop.Token);
                    saved = await Task.Run(() => Words.MoveInto(file, folder, r.Title));
                }
                catch (Exception e) { if (!Expected(e)) Log.Write(e); else if (!(e is OperationCanceledException)) Note(e); code = e is CloudException ? ((CloudException)e).Code : e is OperationCanceledException ? "stopped" : "disk"; }
                if (code == "going" && still()) { code = null; again = true; await Task.Delay(200); } // the one that was cancelled just now is still ending
            }
            if (closed) return;
            if (!still()) { if (saved != null) Erase(saved); if (r.Stop == stop || r.Stop == null) foreach (var f in Directory.GetFiles(incoming, id + "*")) Erase(f); return; }
            r.Stop = null;
            if (saved != null) { r.File = saved; r.Size = new FileInfo(saved).Length; r.State = State.Saved; library.Keep(r.Id, r.Thumb); }
            else
            {
                r.State = State.Away; // what has arrived stays for the next try
                if (code == "gone") { cloud.Delete(Item.Prefix + r.Id); Unlink(r); }
                else r.Note = code == "offline" || code == "files-off" || code == "stopped" ? "Can't connect. Try again" : code == "day-full" ? "Enough for today. Try tomorrow" : code == "disk" ? "Can't save it in the folder" : code == "no-files" ? "Can't be downloaded now" : "It didn't work. Try later";
            }
            library.Save(downloads.Rows);
        }
    }
}
