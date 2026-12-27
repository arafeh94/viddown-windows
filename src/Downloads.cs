using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;

namespace VidDown
{
    /// <summary>One thing to choose in the panel: a link that is being looked at, a video, or why there is none.</summary>
    public sealed class Pick
    {
        public Link Link; public Video Video; public Problem Problem; public Job Job = new Job(); bool ticked = true;
        public bool Ticked { get { return ticked; } set { ticked = value; } }
        public bool Looking { get { return Video == null && Problem == null; } }
        public bool CanTick { get { return Video != null; } }
        public string Title { get { return Video != null ? Video.Title : Link.Url; } }
        public string Sub { get { return Video != null ? Video.Sub : Problem != null ? Problem.Title : "Looking\u2026"; } }
    }

    /// <summary>What was found behind the links in the field.</summary>
    public sealed class Session
    {
        public List<Pick> Picks; public bool Playlist, Audio; public int Tier;
        public List<Pick> Chosen { get { return Picks.Where(p => p.Ticked && p.Video != null).ToList(); } }
        public Choice Choice(Pick p) { return p.Video == null ? null : p.Video.At(Tier, Audio); }
    }

    /// <summary>Looks links up and downloads them, two at a time each. Everything in Rows and in a Session changes through post, on the window's thread.</summary>
    public sealed class Downloads
    {
        readonly IEngine engine; readonly Library library; readonly string work; readonly Action<Action> post;
        readonly BlockingCollection<Action> looks = new BlockingCollection<Action>(), loads = new BlockingCollection<Action>();
        public readonly ObservableCollection<Row> Rows = new ObservableCollection<Row>();
        /// <summary>The session that something new is known about.</summary>
        public event Action<Session> Looked = delegate { };
        /// <summary>A video from a site is saved now.</summary>
        public event Action<Row> Finished = delegate { };
        /// <summary>Its file was deleted here.</summary>
        public event Action<Row> Left = delegate { };
        public bool Busy { get { return Rows.Any(r => r.Busy); } }
        /// <summary>Where a deleted video goes.</summary>
        public Action<string> Delete = f => Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(f, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);

        public Downloads(IEngine engine, Library library, string work, Action<Action> post)
        {
            this.engine = engine; this.library = library; this.work = work; this.post = post;
            if (Directory.Exists(work)) { var old = Directory.GetDirectories(work); looks.Add(() => { foreach (var d in old) Clear(d); }); } // left over from a download that was cut off
            foreach (var r in library.Load()) Rows.Add(r);
            foreach (var q in new[] { looks, loads }) for (var i = 0; i < 2; i++) new Thread(() => { foreach (var a in q.GetConsumingEnumerable()) try { a(); } catch (Exception e) { Log.Write(e); } }) { IsBackground = true }.Start();
        }

        // Every piece of work has a folder of its own, which goes when it ends, however it ends.
        string NewDir() { var d = Path.Combine(work, Guid.NewGuid().ToString("N").Substring(0, 12)); Directory.CreateDirectory(d); return d; }
        static void Clear(string dir)
        {
            for (var i = 0; ; i++)
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); return; }
                catch (Exception e) { if (!(e is IOException || e is UnauthorizedAccessException)) throw; if (i == 30) { Log.Write(e); return; } Thread.Sleep(100); } // Windows lets go of a stopped program's files a moment later
        }

        public Session Look(IEnumerable<Link> links)
        {
            var s = new Session { Picks = links.Select(l => new Pick { Link = l }).ToList() }; foreach (var p in s.Picks) Look(s, p); return s;
        }
        public void Close(Session s) { if (s != null) foreach (var p in s.Picks) p.Job.Cancel(); }
        public void Again(Session s) { foreach (var p in s.Picks.Where(p => p.Problem != null)) { p.Problem = null; p.Job = new Job(); Look(s, p); } Looked(s); }

        void Look(Session s, Pick p)
        {
            var job = p.Job; Action<Action> say = a => post(() => { if (!job.Cancelled) { a(); Looked(s); } });
            looks.Add(() =>
            {
                if (job.Cancelled) return; string dir = null;
                try
                {
                    dir = NewDir(); var o = Ask(p.Link, dir, new[] { "-J", "--flat-playlist", "--no-playlist", "--playlist-items", ":500" }, job, null); if (job.Cancelled) return;
                    var found = o.Exit == 0 ? Media.Read(o.Text, p.Link) : null;
                    if (found == null || found.Videos.Count == 0) { var why = found != null ? Problem.NoVideo : Problem.Of(o.Error, p.Link.Site); say(() => p.Problem = why); return; }
                    foreach (var v in found.Videos) foreach (var c in v.Tiers.Concat(new[] { v.Larger, v.Audio }).Where(c => c != null && c.Bytes == null).GroupBy(c => c.Formats)) { var b = Measure(c.First().Parts, v.Seconds); foreach (var x in c) x.Bytes = b; }
                    say(() =>
                    {
                        s.Playlist |= found.Playlist; var keys = new HashSet<string>();
                        // A post and one of its own videos, or two playlists, can hold the same one.
                        s.Picks = s.Picks.SelectMany(q => q == p ? found.Videos.Select(v => new Pick { Link = v.Link, Video = v, Ticked = !found.Playlist, Job = job }) : new[] { q }).Where(q => q.Video != null && q.Video.Index != null || keys.Add(q.Link.Key)).ToList();
                    });
                    foreach (var v in found.Videos.Where(v => v.Thumb != null && !found.Playlist)) { var jpeg = engine.Picture(v.Thumb, job, dir); var to = v; if (jpeg != null) say(() => to.Jpeg = jpeg); }
                }
                catch (Exception e) { Log.Write(e); say(() => { if (p.Looking) p.Problem = Problem.Of(e); }); }
                finally { if (dir != null) Clear(dir); }
            });
        }

        /// <summary>Puts what was chosen into the list and downloads it.</summary>
        public void Start(Session s)
        {
            var at = 0; var now = Words.Now(); foreach (var p in s.Chosen) // each a moment older than the one above it: the order stays
            {
                var r = new Row { Id = Row.NewId(), Url = p.Link.Url, Site = p.Link.Site, Title = p.Video.Title, Seconds = p.Video.Seconds, Audio = s.Audio, Video = p.Video, Tier = s.Tier, Thumb = p.Video.Jpeg, Made = now - at };
                Rows.Insert(at++, r); Queue(r);
            }
        }

        public void Retry(Row r) { if (r.State == State.Failed) Queue(r); }
        /// <summary>Stops it and takes it off the list. One that another device shares stays there.</summary>
        public void Cancel(Row r) { if (!r.Busy) return; if (r.Cloud != null) { r.Stop.Cancel(); r.State = State.Away; } else { r.Job.Cancel(); Rows.Remove(r); } }
        /// <summary>Takes a failed one off the list.</summary>
        public void Remove(Row r) { if (r.State == State.Failed) Rows.Remove(r); }
        public void DeleteHere(Row r)
        {
            if (r.State != State.Saved) return;
            try { if (File.Exists(r.File)) Delete(r.File); }
            catch (Exception e) { if (!(e is IOException || e is UnauthorizedAccessException || e is OperationCanceledException)) throw; Log.Write(e); r.Note = "It is open somewhere"; return; }
            Gone(r); Save();
        }
        /// <summary>What is shared can be downloaded again, so its line stays.</summary>
        void Gone(Row r) { Left(r); r.File = null; if (r.Cloud != null) r.State = State.Away; else { Rows.Remove(r); library.Drop(r.Id); } }
        /// <summary>Takes away what was deleted in the folder.</summary>
        public void Refresh() { var gone = Rows.Where(r => r.State == State.Saved && !File.Exists(r.File) && Directory.Exists(Path.GetDirectoryName(r.File))).ToList(); foreach (var r in gone) Gone(r); if (gone.Count > 0) Save(); }
        void Save() { library.Save(Rows); }

        void Queue(Row r)
        {
            var job = r.Job = new Job(); r.Problem = null; r.Done = 0; r.State = State.Waiting; var v = r.Video; var audio = r.Audio; var tier = r.Tier; var choice = v.At(tier, audio); var folder = library.Folder;
            Action<Action> say = a => post(() => { if (!job.Cancelled) a(); });
            Action<Problem> fail = why => say(() => { r.Problem = why; r.State = State.Failed; });
            loads.Add(() =>
            {
                if (job.Cancelled) return; string dir = null; say(() => r.State = State.Running);
                try
                {
                    dir = NewDir(); var jpeg = v.Jpeg ?? (v.Thumb == null ? null : engine.Picture(v.Thumb, job, dir)); if (jpeg != null) say(() => { v.Jpeg = jpeg; r.Thumb = jpeg; });
                    var want = new List<string> { "--newline", "--no-playlist", "--no-mtime", "-o", Path.Combine(dir.Replace("%", "%%"), "media.%(ext)s"),
                        "--progress-template", "download:@%(info.format_id)s|%(progress.downloaded_bytes)s|%(progress.total_bytes,progress.total_bytes_estimate)s" };
                    want.AddRange(audio ? new[] { "-x", "--audio-format", "m4a" } : new[] { "--merge-output-format", "mp4", "--remux-video", "mp4" });
                    var meter = new Meter(choice == null ? null : choice.Bytes); var shown = DateTime.MinValue;
                    Action<string> line = l => { var d = meter.Read(l); if (d == null || (DateTime.UtcNow - shown).TotalMilliseconds < 200) return; shown = DateTime.UtcNow; say(() => r.Done = d.Value); };
                    Output o = null;
                    if (v.Info != null && choice != null) // what was already looked up, so nothing is asked twice
                    {
                        var info = Path.Combine(dir, "info.json"); File.WriteAllText(info, v.Info);
                        o = engine.Run(want.Concat(new[] { "-f", choice.Formats, "--load-info-json", info }), null, job, dir, line); if (o.Exit != 0 && !job.Cancelled) Log.Write("saved info: " + o.Error);
                    }
                    if ((o == null || o.Exit != 0) && !job.Cancelled && !(o != null && Problem.Certain(o.Error)))
                    {
                        var formats = audio ? new[] { "-f", "ba[acodec^=mp4a]/ba/b" } : new[] { "-f", "bv*+ba/b", "-S", (tier == Media.Larger ? "res" : "res:" + Media.Most[tier]) + ",vcodec:h264,acodec:aac" };
                        o = Ask(v.Link, dir, want.Concat(formats).Concat(v.Index == null ? new string[0] : new[] { "--playlist-items", v.Index.ToString() }), job, line);
                    }
                    if (job.Cancelled) return;
                    var file = new DirectoryInfo(dir).GetFiles("media.*").Where(f => new[] { ".mp4", ".m4a", ".mkv", ".webm", ".mov", ".mp3" }.Contains(f.Extension.ToLowerInvariant())).OrderByDescending(f => f.Length).FirstOrDefault();
                    if (o.Exit != 0 || file == null) { fail(Problem.Of(o.Error, v.Link.Site)); return; }
                    var size = file.Length; var saved = Words.MoveInto(file.FullName, folder, v.Title); library.Keep(r.Id, jpeg);
                    post(() =>
                    {
                        if (job.Cancelled) { try { File.Delete(saved); } catch (IOException e) { Log.Write(e); } library.Drop(r.Id); return; } // cancelled at the last moment
                        r.File = saved; r.Size = size; r.Type = Type(saved); r.Done = 1; r.State = State.Saved; r.Video = null; Save(); Finished(r);
                    });
                }
                catch (Exception e) { Log.Write(e); fail(Problem.Of(e)); }
                finally { if (dir != null) Clear(dir); }
            });
        }
        static string Type(string file)
        {
            switch (Path.GetExtension(file).ToLowerInvariant()) { case ".m4a": return "audio/mp4"; case ".mp3": return "audio/mpeg"; case ".webm": return "video/webm"; case ".mkv": return "video/x-matroska"; case ".mov": return "video/quicktime"; default: return "video/mp4"; }
        }

        /// <summary>One question to the site. YouTube is first asked the way that needs no long calculation.</summary>
        Output Ask(Link link, string dir, IEnumerable<string> options, Job job, Action<string> line)
        {
            var all = options.ToList();
            if (link.Site == Site.YouTube && link.Url.IndexOf("/playlist", StringComparison.Ordinal) < 0)
            {
                var o = engine.Run(new[] { "--extractor-args", "youtube:player_client=visionos" }.Concat(all), link.Url, job, dir, line); if (o.Exit == 0 || job.Cancelled || Problem.Certain(o.Error)) return o;
                Log.Write("quick way: " + o.Error);
            }
            var last = engine.Run(all, link.Url, job, dir, line); if (last.Exit != 0 && !job.Cancelled) Log.Write("yt-dlp: " + last.Error); return last;
        }

        static long? Measure(List<Dictionary<string, object>> parts, int? seconds)
        {
            if (parts.Count == 0) return null; long all = 0;
            foreach (var f in parts) { var b = Media.Bytes(f, seconds) ?? Length(f); if (b == null) return null; all += b.Value; }
            return all;
        }
        static long? Length(Dictionary<string, object> f)
        {
            Uri u; if (f.Text("protocol") != "https" || !Uri.TryCreate(f.Text("url"), UriKind.Absolute, out u) || u.Scheme != "https") return null;
            try
            {
                var r = (HttpWebRequest)WebRequest.Create(u); r.Method = "HEAD"; r.Timeout = 5000; var h = f.Part("http_headers");
                if (h != null) { r.UserAgent = h.Text("User-Agent"); r.Referer = h.Text("Referer"); }
                using (var a = (HttpWebResponse)r.GetResponse()) return a.StatusCode == HttpStatusCode.OK && a.ContentLength > 0 ? a.ContentLength : (long?)null;
            }
            catch (Exception e) { if (!(e is WebException || e is ArgumentException || e is InvalidOperationException)) throw; return null; }
        }
    }
}
