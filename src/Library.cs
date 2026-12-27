using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace VidDown
{
    public enum State { Waiting, Running, Saved, Failed }

    /// <summary>One line of the list. Only the window's thread changes it, and the window follows by itself.</summary>
    public sealed class Row : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        void Changed([CallerMemberName] string name = null) { var h = PropertyChanged; if (h != null) h(this, new PropertyChangedEventArgs(name)); }

        public string Id, Url, Type; public Site Site; public int? Seconds; public long Size, Made;
        string title, file, note; bool audio; State state; double done; Problem problem; byte[] thumb;
        public string Title { get { return title; } set { title = value; Changed(); Changed("Name"); } }
        public bool Audio { get { return audio; } set { audio = value; Changed(); Changed("Sub"); } }
        /// <summary>Where it is on this PC. Only known here.</summary>
        public string File { get { return file; } set { file = value; Changed(); } }
        public byte[] Thumb { get { return thumb; } set { thumb = value; Changed(); } }
        public State State { get { return state; } set { state = value; note = null; foreach (var n in new[] { "State", "Status", "Action", "Name" }) Changed(n); } }
        public double Done { get { return done; } set { done = value; Changed(); Changed("Percent"); } }
        public Problem Problem { get { return problem; } set { problem = value; Changed(); Changed("Status"); Changed("Name"); } }
        /// <summary>Said in place of the status, when something the person asked for didn't work.</summary>
        public string Note { get { return note; } set { note = value; Changed(); Changed("Status"); Changed("Name"); } }

        public string Sub { get { return Site + (Seconds == null ? "" : ", " + Words.Clock(Seconds.Value)) + (Audio ? ", audio" : ""); } }
        public string Percent { get { return (int)(Done * 100) + "%"; } }
        public string Status { get { return note ?? (State == State.Waiting ? "Waiting" : State == State.Running ? "Downloading" : State == State.Saved ? "On this PC" : problem == null ? "" : problem == Problem.Changed ? "Couldn't download" : problem.Title); } }
        public string Action { get { return State == State.Saved ? "Open" : State == State.Failed ? "Retry" : "Cancel"; } }
        /// <summary>What a screen reader says.</summary>
        public string Name { get { return Title + ", " + Sub + ", " + Status; } }
        public override string ToString() { return Name; }

        // Only needed while it is being downloaded.
        public Video Video; public int Tier; public Job Job;
        public bool Busy { get { return State == State.Waiting || State == State.Running; } }

        public static string NewId() { var b = new byte[8]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b); return BitConverter.ToString(b).Replace("-", "").ToLowerInvariant(); }
    }

    /// <summary>What is kept on this PC: the list of saved videos with their small pictures, and the settings.</summary>
    public sealed class Library
    {
        readonly string root; public readonly Dictionary<string, object> Settings; readonly List<Dictionary<string, object>> elsewhere = new List<Dictionary<string, object>>();
        public Library(string root) { this.root = root; Directory.CreateDirectory(root); Settings = Read("settings.json") as Dictionary<string, object> ?? new Dictionary<string, object>(); }

        public string Folder
        {
            get
            {
                var f = Settings.Text("folder"); if (f != null) return f; var v = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
                return Path.Combine(v == "" ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Videos") : v, "VidDown");
            }
            set { Settings["folder"] = value; SaveSettings(); }
        }
        public void SaveSettings() { Write("settings.json", Settings); }

        /// <summary>The saved videos that are still where they were, the newest first.</summary>
        public List<Row> Load()
        {
            var rows = new List<Row>(); elsewhere.Clear();
            foreach (var j in (Read("list.json") as object[] ?? new object[0]).OfType<Dictionary<string, object>>())
            {
                Site site; string id = j.Text("id"), file = j.Text("path"); if (id == null || file == null || !Regex.IsMatch(id, @"^[0-9a-f]{16}\z") || !Enum.TryParse(j.Text("site"), out site)) continue;
                if (!File.Exists(file)) { if (Directory.Exists(Path.GetDirectoryName(file))) Drop(id); else elsewhere.Add(j); continue; } // deleted, or on a drive that isn't there now
                rows.Add(new Row { Id = id, File = file, Site = site, Title = j.Text("title") ?? "Video", Url = j.Text("link"), Type = j.Text("type"), Audio = j.Yes("audio"), Seconds = j.Number("seconds") > 0 ? (int)j.Number("seconds") : (int?)null, Size = (long)j.Number("size"), Made = (long)j.Number("made"), State = State.Saved, Thumb = Picture(id) });
            }
            return rows.OrderByDescending(r => r.Made).ToList();
        }
        public void Save(IEnumerable<Row> rows)
        {
            Write("list.json", rows.Where(r => r.State == State.Saved && r.File != null).Select(r => new Dictionary<string, object> { { "id", r.Id }, { "path", r.File }, { "site", r.Site.ToString() }, { "title", r.Title }, { "link", r.Url }, { "type", r.Type }, { "audio", r.Audio }, { "seconds", r.Seconds ?? 0 }, { "size", r.Size }, { "made", r.Made } }).Concat(elsewhere).ToArray());
        }

        string Thumbs { get { return Path.Combine(root, "thumbs"); } }
        byte[] Picture(string id) { try { return File.ReadAllBytes(Path.Combine(Thumbs, id + ".jpg")); } catch (Exception e) { if (!Expected(e)) throw; return null; } }
        public void Keep(string id, byte[] jpeg) { if (jpeg != null) try { Directory.CreateDirectory(Thumbs); File.WriteAllBytes(Path.Combine(Thumbs, id + ".jpg"), jpeg); } catch (Exception e) { if (!Expected(e)) throw; Log.Write(e); } }
        public void Drop(string id) { try { File.Delete(Path.Combine(Thumbs, id + ".jpg")); } catch (Exception e) { if (!Expected(e)) throw; } }

        static bool Expected(Exception e) { return e is IOException || e is UnauthorizedAccessException; }
        object Read(string name)
        {
            var f = Path.Combine(root, name); if (!File.Exists(f)) return null;
            try { return J.Parse(File.ReadAllText(f)); }
            catch (Exception e) { if (!(e is ArgumentException || e is InvalidOperationException)) throw; Log.Write(e.Message); File.Copy(f, f + ".damaged", true); return null; }
        }
        /// <summary>In one step, so a PC that is switched off in between keeps the old one.</summary>
        void Write(string name, object what)
        {
            string f = Path.Combine(root, name), part = f + ".part";
            try { File.WriteAllText(part, J.Write(what)); if (File.Exists(f)) File.Replace(part, f, null); else File.Move(part, f); }
            catch (Exception e) { if (!Expected(e)) throw; Log.Write(e); }
        }
    }
}
