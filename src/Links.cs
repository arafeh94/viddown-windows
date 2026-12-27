// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace VidDown
{
    public enum Site { YouTube, TikTok, Instagram }

    public sealed class Link
    {
        public readonly string Url, Key; public readonly Site Site;
        public Link(string url, Site site, string key) { Url = url; Site = site; Key = key; }
    }

    /// <summary>Finds links to one video, or to a list of them. VidDown for Android has the same rules and the same test cases.</summary>
    public static class Links
    {
        public const int Most = 50;
        const RegexOptions Any = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        static readonly Regex Address = new Regex(@"https?://([^/?#\s]+)([a-z0-9\-._~:/?#\[\]@!$&'()*+,;=%]*)", Any);
        static readonly Regex YouTube = new Regex(@"^/(?:shorts|live)/([A-Za-z0-9_-]+)/?\z"), One = new Regex(@"^/([A-Za-z0-9_-]+)/?\z"),
            TikTok = new Regex(@"^/@[A-Za-z0-9_.-]+/video/([0-9]+)/?\z"), TikTokShort = new Regex(@"^/t/([A-Za-z0-9_-]+)/?\z"),
            Instagram = new Regex(@"^(?:/[A-Za-z0-9_.]+)?/(?:reels?|p|tv)/([A-Za-z0-9_-]+)/?\z"), InstagramShare = new Regex(@"^/share/((?:(?:reels?|p|tv)/)?[A-Za-z0-9_-]+)/?\z");

        /// <summary>The links in a text, each video once.</summary>
        public static List<Link> Find(string text)
        {
            var found = new List<Link>(); var keys = new HashSet<string>(); if (text == null) return found;
            foreach (Match m in Address.Matches(text.Length > 100000 ? text.Substring(0, 100000) : text))
            {
                var l = Read(m.Value.TrimEnd('.', ',', ';', ':', '!', '?', '\'', ')', ']', '*'));
                if (l != null && keys.Add(l.Key)) found.Add(l);
                if (found.Count == Most) break;
            }
            return found;
        }

        public static Link Read(string link)
        {
            var m = Address.Match(link ?? ""); if (!m.Success || m.Length != link.Length) return null;
            string host = m.Groups[1].Value.ToLowerInvariant(), rest = Before(m.Groups[2].Value, '#'), path = Before(rest, '?'); if (host.StartsWith("www.", StringComparison.Ordinal)) host = host.Substring(4);
            Func<Regex, string> id = r => { var x = r.Match(path); return x.Success ? x.Groups[1].Value : null; };
            Func<string, string> query = name => { var i = rest.IndexOf('?'); var v = i < 0 ? null : rest.Substring(i + 1).Split('&').FirstOrDefault(p => p.StartsWith(name + "=", StringComparison.Ordinal)); return v == null || v.Length == name.Length + 1 ? null : v.Substring(name.Length + 1); };
            Func<Site, string, Link> made = (site, key) => key == null ? null : new Link(link, site, site + " " + key);
            Func<string, string, string> say = (what, key) => key == null ? null : what + " " + key;
            switch (host)
            {
                case "youtu.be": return made(Site.YouTube, id(One));
                case "youtube.com": case "m.youtube.com": case "music.youtube.com":
                    var p = path.TrimEnd('/'); return made(Site.YouTube, p == "/watch" ? query("v") : p == "/playlist" ? say("list", query("list")) : id(YouTube));
                case "vm.tiktok.com": case "vt.tiktok.com": return made(Site.TikTok, say("short", id(One)));
                case "tiktok.com": return made(Site.TikTok, id(TikTok) ?? say("short", id(TikTokShort)));
                case "instagram.com":
                    if (!path.StartsWith("/share/", StringComparison.Ordinal)) return made(Site.Instagram, id(Instagram));
                    var s = id(InstagramShare); return made(Site.Instagram, s == null || new[] { "reel", "reels", "p", "tv" }.Contains(s) ? null : "share " + s.Substring(s.IndexOf('/') + 1));
                default: return null;
            }
        }
        static string Before(string s, char c) { var i = s.IndexOf(c); return i < 0 ? s : s.Substring(0, i); }
    }
}
