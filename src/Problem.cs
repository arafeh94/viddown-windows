using System;
using System.IO;
using System.Linq;

namespace VidDown
{
    /// <summary>Why a link couldn't be opened or saved, in words for the person.</summary>
    public sealed class Problem
    {
        public readonly string Title, Text; public readonly bool Again;
        Problem(string title, string text, bool again) { Title = title; Text = text; Again = again; }
        public static readonly Problem
            Offline = new Problem("No internet", "Check your connection and try again.", true),
            Gone = new Problem("Can't open this video", "It is private, removed or not shown here.", false),
            SignIn = new Problem("Instagram wants a sign-in", "This post can't be opened without an account, so VidDown can't save it here.", false),
            NoVideo = new Problem("No video here", "This post has no video in it.", false),
            Live = new Problem("Still live", "Try again when the live video has ended.", true),
            Protected = new Problem("Can't save this video", "It is copy-protected.", false),
            Refused = new Problem("The site said no for now", "It is refusing this connection. Try again later.", true),
            Full = new Problem("Not enough space", "Free up some space and try again.", true),
            Folder = new Problem("Can't save in the folder", "Choose another folder in Settings and try again.", true),
            Changed = new Problem("Couldn't open this link", "The site may have changed. An update can fix that.", true);

        static bool Has(string t, params string[] words) { return words.Any(t.Contains); }

        /// <summary>Reads yt-dlp's messages.</summary>
        public static Problem Of(string error, Site site)
        {
            var said = string.Join("\n", error.Split('\n').Where(l => l.StartsWith("ERROR"))); var t = (said == "" ? error : said).ToLowerInvariant();
            if (site == Site.Instagram && Has(t, "empty media response", "login required", "log in", "--cookies", "not granting access", "registered users")) return SignIn;
            if (Has(t, "no space left")) return Full;
            if (Has(t, "failed to resolve", "getaddrinfo failed", "network is unreachable", "connection refused", "timed out", "no route to host", "connection reset", "connection abort")) return Offline;
            if (Has(t, "not a bot", "http error 403", "http error 429", "too many requests")) return Refused;
            if (Has(t, "drm")) return Protected;
            if (Has(t, "there is no video in this post", "no video formats found", "no video could be found")) return NoVideo;
            if (Has(t, "live event will begin", "premieres in", "is not currently live")) return Live;
            if (Has(t, "private", "removed", "unavailable", "not available", "terminated", "members-only", "join this channel", "confirm your age", "does not exist",
                "ip address is blocked from accessing this post", "http error 404", "unsupported url: https://www.tiktok.com")) return Gone;
            return Changed;
        }

        public static Problem Of(Exception e)
        {
            var code = e.HResult & 0xFFFF; if (e is IOException && (code == 112 || code == 39)) return Full; // ERROR_DISK_FULL, ERROR_HANDLE_DISK_FULL
            return e is UnauthorizedAccessException || e is IOException || e is NotSupportedException || e is ArgumentException ? Folder : Changed;
        }

        /// <summary>The video itself is the reason, so asking the site another way changes nothing.</summary>
        public static bool Certain(string error) { return Has(error.ToLowerInvariant(), "private video", "video is private", "removed", "terminated", "no space left", "failed to resolve", "getaddrinfo failed", "network is unreachable"); }
    }
}
