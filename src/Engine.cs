using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace VidDown
{
    /// <summary>One piece of work that can be stopped from any thread, also before its program has started.
    /// A Windows job holds the program and all it starts itself (yt-dlp starts ffmpeg and QuickJS): they end together, also when VidDown ends.</summary>
    public sealed class Job
    {
        readonly object gate = new object(); IntPtr handle; public volatile bool Cancelled;

        public void Attach(Process p)
        {
            lock (gate)
            {
                handle = CreateJobObject(IntPtr.Zero, null); var limits = new Limits { Flags = 0x2000 }; // KILL_ON_JOB_CLOSE
                SetInformationJobObject(handle, 9, ref limits, Marshal.SizeOf(limits)); AssignProcessToJobObject(handle, p.Handle);
                if (Cancelled) TerminateJobObject(handle, 1);
            }
        }
        public void Detach() { lock (gate) { if (handle != IntPtr.Zero) CloseHandle(handle); handle = IntPtr.Zero; } }
        public void Cancel() { lock (gate) { Cancelled = true; if (handle != IntPtr.Zero) TerminateJobObject(handle, 1); } }

        [StructLayout(LayoutKind.Sequential)] struct Limits { public long Time1, Time2; public uint Flags; public UIntPtr Min, Max; public uint Active; public UIntPtr Affinity; public uint Priority, Scheduling; public ulong Io1, Io2, Io3, Io4, Io5, Io6; public UIntPtr Memory1, Memory2, Peak1, Peak2; }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr security, string name);
        [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int kind, ref Limits limits, int size);
        [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll")] static extern bool TerminateJobObject(IntPtr job, uint code);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    }

    public sealed class Output { public int Exit; public string Text, Error; }

    public interface IEngine
    {
        /// <summary>Blocks until yt-dlp ends. dir is this run's own folder.</summary>
        Output Run(IEnumerable<string> options, string link, Job job, string dir, Action<string> onLine);
        /// <summary>A small JPEG of the picture at this address, or null.</summary>
        byte[] Picture(string url, Job job, string dir);
    }

    /// <summary>yt-dlp, ffmpeg and QuickJS, which come with the app. A newer yt-dlp fetched later lies in the app's data.</summary>
    public sealed class Engine : IEngine
    {
        readonly string shipped, fetched; readonly object updating = new object();
        public string Releases = "https://github.com/yt-dlp/yt-dlp/releases";
        public Engine(string shipped, string fetched) { this.shipped = shipped; this.fetched = fetched; }

        static string VersionOf(string file) { var m = Regex.Match(Path.GetFileName(file), @"^yt-dlp-([0-9.]+)\.exe\z", RegexOptions.IgnoreCase); return m.Success ? m.Groups[1].Value : null; }
        /// <summary>The newest one there is: an app update can bring a newer one than the last that was fetched, or the other way round.</summary>
        string YtDlp()
        {
            string best = null;
            foreach (var d in new[] { shipped, fetched }) if (Directory.Exists(d)) foreach (var f in Directory.GetFiles(d, "yt-dlp-*.exe")) if (VersionOf(f) != null && (best == null || Newer(VersionOf(f), VersionOf(best)))) best = f;
            if (best == null) throw new FileNotFoundException("yt-dlp is missing"); return best;
        }
        /// <summary>The yt-dlp in use, such as 2026.12.12.</summary>
        public string Version { get { try { return VersionOf(YtDlp()); } catch (IOException) { return null; } } }

        public static bool Newer(string a, string b)
        {
            Func<string, int[]> n = s => s.Split('.').Select(p => { int i; return int.TryParse(p, out i) ? i : 0; }).ToArray(); int[] x = n(a), y = n(b);
            for (var i = 0; i < Math.Max(x.Length, y.Length); i++) { int p = i < x.Length ? x[i] : 0, q = i < y.Length ? y[i] : 0; if (p != q) return p > q; }
            return false;
        }

        /// <summary>Gets yt-dlp's newest release from its own GitHub page and checks it against the published SHA-256. True if it was newer.</summary>
        public bool Update()
        {
            lock (updating)
            {
                string latest; var ask = Open(Releases + "/latest"); ask.AllowAutoRedirect = false;
                using (var r = ask.GetResponse()) latest = Regex.Match(r.Headers["Location"] ?? "", @"/tag/([0-9]+(\.[0-9]+)+)\z").Groups[1].Value;
                if (latest == "") throw new InvalidDataException("No release found");
                if (Version != null && !Newer(latest, Version)) return false;
                Directory.CreateDirectory(fetched); string at = Releases + "/download/" + latest + "/", part = Path.Combine(fetched, "yt-dlp.part"), want;
                using (var m = new MemoryStream()) { Fetch(at + "SHA2-256SUMS", m, 1 << 20); want = Regex.Match(Encoding.ASCII.GetString(m.ToArray()), @"^([0-9a-f]{64})  yt-dlp\.exe\r?$", RegexOptions.Multiline).Groups[1].Value; }
                if (want == "") throw new InvalidDataException("No checksum found");
                try
                {
                    using (var f = File.Create(part)) Fetch(at + "yt-dlp.exe", f, 200 << 20);
                    if (Sum(part) != want) throw new InvalidDataException("The download doesn't match its checksum");
                    var to = Path.Combine(fetched, "yt-dlp-" + latest + ".exe"); if (File.Exists(to)) File.Delete(to); File.Move(part, to);
                    foreach (var old in Directory.GetFiles(fetched, "yt-dlp-*.exe")) if (old != to) try { File.Delete(old); } catch (Exception e) { if (!(e is IOException || e is UnauthorizedAccessException)) throw; } // in use: next time
                    return true;
                }
                finally { File.Delete(part); }
            }
        }

        static string Sum(string file) { using (var f = File.OpenRead(file)) using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(f)).Replace("-", "").ToLowerInvariant(); }
        static HttpWebRequest Open(string url) { var r = (HttpWebRequest)WebRequest.Create(url); r.UserAgent = "Mozilla/5.0"; r.Timeout = 15000; r.ReadWriteTimeout = 30000; return r; }
        static void Fetch(string url, Stream to, long most)
        {
            using (var r = Open(url).GetResponse()) using (var s = r.GetResponseStream())
            {
                var b = new byte[1 << 16]; int n; long all = 0;
                while ((n = s.Read(b, 0, b.Length)) > 0) { if ((all += n) > most) throw new InvalidDataException("Too large"); to.Write(b, 0, n); }
            }
        }

        public Output Run(IEnumerable<string> options, string link, Job job, string dir, Action<string> onLine)
        {
            var all = new List<string> { "--ignore-config", "--no-plugin-dirs", "--encoding", "utf-8", "--color", "never", "--cache-dir", Path.Combine(fetched, "cache"),
                "--js-runtimes", "quickjs:" + Path.Combine(shipped, "qjs.exe"), "--ffmpeg-location", Path.Combine(shipped, "ffmpeg.exe") };
            all.AddRange(options); if (link != null) { all.Add("--"); all.Add(link); } // after "--" it can never be read as an option
            return Start(YtDlp(), all, job, dir, onLine);
        }

        static Output Start(string exe, IEnumerable<string> args, Job job, string dir, Action<string> onLine)
        {
            var i = new ProcessStartInfo(exe, string.Join(" ", args.Select(Quote))) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = dir, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
            i.EnvironmentVariables["TEMP"] = i.EnvironmentVariables["TMP"] = Short(dir); // yt-dlp.exe unpacks itself there, and leaves that behind when it is stopped
            using (var p = Process.Start(i))
            {
                job.Attach(p);
                try
                {
                    p.StandardInput.Close(); var error = ""; var reader = new Thread(() => { try { error = p.StandardError.ReadToEnd(); } catch (IOException) { } }) { IsBackground = true }; reader.Start();
                    var text = new StringBuilder(); string l; while ((l = p.StandardOutput.ReadLine()) != null) { text.Append(l).Append('\n'); if (onLine != null) onLine(l); }
                    reader.Join(); p.WaitForExit(); return new Output { Exit = p.ExitCode, Text = text.ToString(), Error = error };
                }
                finally { job.Detach(); }
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetShortPathName(string path, StringBuilder to, int size);
        /// <summary>The folder's old short name, in plain letters. A part of yt-dlp can't start from a folder with letters of another language, such as an Arabic user name.</summary>
        static string Short(string dir) { if (dir.All(c => c < 128)) return dir; var b = new StringBuilder(300); var n = GetShortPathName(dir, b, b.Capacity); return n > 0 && n < b.Capacity ? b.ToString() : dir; }

        /// <summary>One argument, so that the program reads back exactly this.</summary>
        public static string Quote(string s)
        {
            if (s.Length > 0 && s.IndexOfAny(new[] { ' ', '\t', '\n', '\r', '"', '\v' }) < 0) return s;
            var b = new StringBuilder("\""); var slashes = 0;
            foreach (var c in s) { if (c == '\\') { slashes++; continue; } b.Append('\\', c == '"' ? slashes * 2 + 1 : slashes); slashes = 0; b.Append(c); }
            return b.Append('\\', slashes * 2).Append('"').ToString();
        }

        public byte[] Picture(string url, Job job, string dir)
        {
            Uri u; if (!Uri.TryCreate(url, UriKind.Absolute, out u) || u.Scheme != "https") return null;
            string from = Path.Combine(dir, "picture"), to = Path.Combine(dir, "picture.jpg");
            try
            {
                using (var f = File.Create(from)) Fetch(url, f, 10 << 20); if (job.Cancelled) return null;
                string kind; using (var f = File.OpenRead(from)) { var b = new byte[12]; f.Read(b, 0, 12); kind = b[0] == 0xFF && b[1] == 0xD8 ? "jpeg_pipe" : b[0] == 0x89 && b[1] == 'P' ? "png_pipe" : Encoding.ASCII.GetString(b, 8, 4) == "WEBP" ? "webp_pipe" : null; }
                if (kind == null) return null;
                foreach (var quality in new[] { "4", "9", "20" }) // small enough to go with the list later (30 000 letters of base64)
                {
                    var o = Start(Path.Combine(shipped, "ffmpeg.exe"), new[] { "-v", "error", "-nostdin", "-y", "-protocol_whitelist", "file,pipe", "-f", kind, "-i", from, "-frames:v", "1", "-vf", "scale=320:320:force_original_aspect_ratio=decrease", "-q:v", quality, to }, job, dir, null);
                    if (o.Exit != 0 || !File.Exists(to)) { if (!job.Cancelled) Log.Write("picture: " + o.Error); return null; }
                    if (new FileInfo(to).Length <= 22000) return File.ReadAllBytes(to);
                }
                return null;
            }
            catch (Exception e) { if (!(e is WebException || e is IOException || e is InvalidDataException || e is UnauthorizedAccessException)) throw; Log.Write(e.Message); return null; }
        }
    }

    public static class Log
    {
        public static string File; static readonly object Gate = new object();
        /// <summary>Only to find out what went wrong on this PC, without the links.</summary>
        public static void Write(object what)
        {
            if (File == null) return;
            lock (Gate) try
                {
                    var f = new FileInfo(File); if (f.Exists && f.Length > 500000) f.Delete();
                    System.IO.File.AppendAllText(File, DateTime.Now.ToString("s") + " " + Regex.Replace(what.ToString(), @"https?://\S+", "(link)") + Environment.NewLine);
                }
                catch (Exception e) { if (!(e is IOException || e is UnauthorizedAccessException)) throw; }
        }
    }
}
