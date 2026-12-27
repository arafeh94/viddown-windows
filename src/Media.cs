using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace VidDown
{
    using Json = Dictionary<string, object>;

    /// <summary>Reads JSON without expecting anything to be there or to be what it should.</summary>
    public static class J
    {
        static JavaScriptSerializer Serializer() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 200 }; }
        public static object Parse(string s) { return Serializer().DeserializeObject(s); }
        public static string Write(object o) { return Serializer().Serialize(o); }
        static object Get(Json j, string k) { object v; return j != null && j.TryGetValue(k, out v) ? v : null; }
        public static string Text(this Json j, string k) { var v = Get(j, k) as string; return string.IsNullOrWhiteSpace(v) ? null : v; }
        public static double Number(this Json j, string k, double otherwise = 0) { var v = Get(j, k); return v is int || v is long || v is decimal || v is double ? Convert.ToDouble(v, CultureInfo.InvariantCulture) : otherwise; }
        public static bool Yes(this Json j, string k) { return true.Equals(Get(j, k)); }
        public static List<Json> List(this Json j, string k) { var a = Get(j, k) as object[]; return a == null ? null : a.OfType<Json>().ToList(); }
        public static Json Part(this Json j, string k) { return Get(j, k) as Json; }
    }

    /// <summary>One size to choose. Formats are yt-dlp's names for its parts.</summary>
    public sealed class Choice
    {
        public int? Side; public string Formats; public List<Json> Parts; public long? Bytes;
    }

    /// <summary>What yt-dlp says about one video. Info is null for a video in a playlist, which is only looked at when it is downloaded.</summary>
    public sealed class Video
    {
        public Link Link; public string Title, Thumb, Info; public int? Seconds, Index; public List<Choice> Tiers = new List<Choice>(); public Choice Audio, Larger;
        /// <summary>A small picture, once it has been fetched.</summary>
        public byte[] Jpeg;
        /// <summary>By tier, without the sizes that are the same because the video has no better one.</summary>
        public List<KeyValuePair<int, Choice>> Choices
        {
            get { var all = new List<KeyValuePair<int, Choice>>(); if (Larger != null) all.Add(new KeyValuePair<int, Choice>(Media.Larger, Larger)); for (var i = 0; i < Tiers.Count; i++) if (all.All(x => x.Value.Formats != Tiers[i].Formats)) all.Add(new KeyValuePair<int, Choice>(i, Tiers[i])); return all; }
        }
        public Choice At(int tier, bool audio) { return audio ? Audio : tier == Media.Larger ? Larger ?? Tiers.FirstOrDefault() : tier < Tiers.Count ? Tiers[tier] : null; }
        public string Sub { get { return Link.Site + (Seconds == null ? "" : ", " + Words.Clock(Seconds.Value)); } }
    }

    public static class Media
    {
        /// <summary>More than 1080p can be a gigabyte or more, so it is an extra choice and never chosen for the person.</summary>
        public const int Larger = -1;
        public static readonly string[] Names = { "Best", "Medium", "Small" }; public static readonly int[] Most = { 1080, 720, 480 };
        public static string Name(int tier, int? side) { return (tier != Larger ? Names[tier] : side >= 2160 ? "4K" : "Large") + (side == null ? "" : ", " + side + "p"); }

        public sealed class Found { public List<Video> Videos = new List<Video>(); public bool Playlist; }

        public static Found Read(string json, Link link)
        {
            var j = J.Parse(json) as Json; var found = new Found(); if (j == null) return found;
            var all = j.List("entries");
            if (all == null) { var v = One(j, link, null, null, json); if (v != null) found.Videos.Add(v); return found; }
            if (all.Any(e => e.Text("_type") == "url"))
            {
                found.Playlist = true; var keys = new HashSet<string>();
                foreach (var e in all)
                {
                    var to = Links.Read(e.Text("url")); var title = e.Text("title");
                    if (to != null && title != null && title != "[Private video]" && title != "[Deleted video]" && keys.Add(to.Key)) found.Videos.Add(new Video { Link = to, Title = Words.Line(title), Seconds = Seconds(e), Thumb = Thumb(e) });
                }
                return found;
            }
            for (var i = 0; i < all.Count; i++) { var v = One(all[i], link, (int)all[i].Number("playlist_index", i + 1), all.Count > 1 ? i + 1 : (int?)null, null); if (v != null) found.Videos.Add(v); }
            return found;
        }

        static Video One(Json j, Link link, int? index, int? number, string raw)
        {
            var list = j.List("formats"); if (list == null) return null;
            var formats = list.Where(f => f.Text("url") != null && f.Text("format_id") != null && f.Text("ext") != "mhtml" && !f.Yes("has_drm")).ToList();
            // On TikTok the separate sound is the song, not what is heard.
            var sound = link.Site == Site.TikTok ? null : formats.Where(f => f.Text("vcodec") == "none" && (f.Text("acodec") ?? "none") != "none")
                .OrderByDescending(f => f.Number("language_preference")).ThenByDescending(f => (f.Text("acodec") ?? "").StartsWith("mp4a")).ThenByDescending(f => f.Number("audio_channels", 2) <= 2)
                .ThenByDescending(f => !f.Text("format_id").Contains("drc")).ThenByDescending(f => f.Number("tbr")).FirstOrDefault();
            var seen = formats.Where(f => f.Text("vcodec") != "none").ToList();
            var moving = seen.Where(f => !f.Text("format_id").EndsWith("-sr")).ToList(); if (moving.Count == 0) moving = seen; // "-sr" was made larger afterwards
            if (moving.Count == 0) return null;
            var sized = moving.Where(f => Side(f) != null).ToList(); if (sized.Count == 0) sized = moving.Skip(moving.Count - 1).ToList();
            var sides = sized.Select(Side).Where(s => s != null).Distinct().OrderBy(s => s).ToList(); var seconds = Seconds(j);
            Func<int?, Choice> choice = side =>
            {
                var best = sized.Where(f => Side(f) == side).OrderByDescending(f => f.Number("preference")).ThenByDescending(f => (f.Text("dynamic_range") ?? "SDR") == "SDR").ThenByDescending(f => Codec(f.Text("vcodec") ?? ""))
                    .ThenByDescending(f => f.Text("protocol") == "https").ThenByDescending(f => f.Number("tbr")).First();
                return Make(side, best.Text("acodec") == "none" && sound != null ? new List<Json> { best, sound } : new List<Json> { best }, seconds);
            };
            var tiers = Most.Select(most => choice(sides.LastOrDefault(s => s <= most) ?? sides.FirstOrDefault())).ToList();
            var larger = sides.LastOrDefault() > 1080 ? choice(sides.Last()) : null; if (larger != null && larger.Formats == tiers[0].Formats) larger = null;
            Choice audio = null;
            if (sound != null) audio = Make(null, new List<Json> { sound }, seconds);
            else { var small = moving.Where(f => f.Text("acodec") != "none").OrderBy(f => Bytes(f, seconds) ?? long.MaxValue).FirstOrDefault(); if (small != null) audio = new Choice { Formats = small.Text("format_id"), Parts = new List<Json>() }; }
            var said = (j.Text("description") ?? "").Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l != ""); var title = j.Text("title"); var unnamed = title == null || title.StartsWith("TikTok video #");
            if (said != null && (unnamed || title.StartsWith("Video by "))) title = said;
            else if (unnamed) title = j.Text("uploader") == null ? link.Site.ToString() : link.Site + " by " + j.Text("uploader");
            return new Video { Link = link, Title = Words.Line(number == null ? title : number + ". " + title), Seconds = seconds, Thumb = Thumb(j), Info = raw ?? J.Write(j), Index = index, Tiers = tiers, Audio = audio, Larger = larger };
        }

        static Choice Make(int? side, List<Json> parts, int? seconds)
        {
            var sizes = parts.Select(p => Bytes(p, seconds)).ToList();
            return new Choice { Side = side, Parts = parts, Formats = string.Join("+", parts.Select(p => p.Text("format_id"))), Bytes = sizes.Contains(null) ? null : sizes.Sum() };
        }

        public static long? Bytes(Json f, int? seconds)
        {
            foreach (var k in new[] { "filesize", "filesize_approx" }) if (f.Number(k) > 0) return (long)f.Number(k);
            return seconds != null && f.Number("tbr") > 0 ? (long)(f.Number("tbr") * seconds.Value * 125) : (long?)null;
        }

        // Windows plays H.264 without anything extra; the others only save space.
        static int Codec(string c) { return c.StartsWith("avc") || c.StartsWith("h264") ? 3 : c.StartsWith("h265") || c.StartsWith("hev") || c.StartsWith("hvc") ? 2 : c.StartsWith("vp") ? 1 : 0; }
        static int? Side(Json f) { int w = (int)f.Number("width"), h = (int)f.Number("height"); return w > 0 && h > 0 ? Math.Min(w, h) : h > 0 ? h : (int?)null; }
        static int? Seconds(Json j) { var s = (int)j.Number("duration"); return s > 0 ? s : (int?)null; }
        static string Thumb(Json j) { var all = j.List("thumbnails"); return j.Text("thumbnail") ?? (all == null || all.Count == 0 ? null : all.Last().Text("url")); }
    }

    /// <summary>Adds up the progress of picture and sound, which yt-dlp downloads one after the other.</summary>
    public sealed class Meter
    {
        readonly long expected; readonly Dictionary<string, double> got = new Dictionary<string, double>(), totals = new Dictionary<string, double>();
        public Meter(long? expected) { this.expected = expected ?? 0; }
        public double? Read(string line)
        {
            if (!line.StartsWith("@")) return null; var p = line.Substring(1).Split('|'); double now, total;
            if (p.Length != 3 || !double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out now)) return null;
            got[p[0]] = now; if (double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out total)) totals[p[0]] = total;
            var whole = Math.Max(expected, totals.Values.Sum()); return whole <= 0 ? 0 : Math.Min(got.Values.Sum() / whole, .99);
        }
    }

    public static class Words
    {
        static readonly CultureInfo C = CultureInfo.InvariantCulture;
        public static string Clock(int s) { return s >= 3600 ? string.Format(C, "{0}:{1:00}:{2:00}", s / 3600, s / 60 % 60, s % 60) : string.Format(C, "{0}:{1:00}", s / 60, s % 60); }
        public static string Size(long b) { return b >= 1000000000 ? (b / 1e9).ToString("0.0", C) + " GB" : b >= 1000000 ? Math.Floor(b / 1e6 + .5).ToString(C) + " MB" : Math.Max(b / 1e6, .1).ToString("0.0", C) + " MB"; }

        /// <summary>Milliseconds since 1970, UTC. The tests can go into the future.</summary>
        public static Func<long> Now = () => (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds;
        /// <summary>To the nearest day, so a new one says 7.</summary>
        public static string Left(long ms) { var days = (int)Math.Round(ms / 86400000.0, MidpointRounding.AwayFromZero); return ms < 86400000 ? "less than a day left" : days == 1 ? "1 day left" : days + " days left"; }

        /// <summary>One line, without characters that are not seen or that turn the reading direction around.</summary>
        public static string Line(string s)
        {
            var b = new StringBuilder(); foreach (var c in s) { var k = char.GetUnicodeCategory(c); if (c == '\u200c' || c == '\u200d' || (k != UnicodeCategory.Format && k != UnicodeCategory.Control)) b.Append(c); else if (char.IsWhiteSpace(c)) b.Append(' '); }
            return Regex.Replace(b.ToString(), @"\s+", " ").Trim();
        }

        /// <summary>A title as a file name that Windows takes.</summary>
        public static string FileName(string title)
        {
            var t = Regex.Replace(Line(Regex.Replace(title, "[\\\\/:*?\"<>|]", " ")), @"\s+", " ").Trim(' ', '.'); if (t.Length > 80) t = t.Substring(0, 80);
            if (t.Length > 0 && char.IsHighSurrogate(t[t.Length - 1])) t = t.Substring(0, t.Length - 1); t = t.Trim(' ', '.');
            if (Regex.IsMatch(t, @"^(con|prn|aux|nul|conin\$|conout\$|com[0-9\u00b9\u00b2\u00b3]|lpt[0-9\u00b9\u00b2\u00b3])\s*(\.|\z)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) t = "_" + t; // names Windows keeps for devices
            return t == "" ? "Video" : t;
        }

        /// <summary>Moves a finished file into the folder, under the first name that is free there.</summary>
        public static string MoveInto(string file, string folder, string title)
        {
            Directory.CreateDirectory(folder); var name = FileName(title); var end = Path.GetExtension(file);
            for (var i = 1; ; i++)
            {
                var to = Path.Combine(folder, name + (i == 1 ? "" : " (" + i + ")") + end); if (File.Exists(to) || Directory.Exists(to)) continue;
                try { File.Move(file, to); return to; }
                catch (IOException) { if (!File.Exists(to) || !File.Exists(file)) throw; } // something else took the name just now
            }
        }
    }
}
