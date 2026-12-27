// One-click updates from GitHub. Nothing is replaced until the new version has downloaded,
// matched its fingerprints and built cleanly. The old files are kept in the "previous" folder.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace LandingCoach
{
    public class Updater
    {
        public const int Version = 23;
        public string From = "https://raw.githubusercontent.com/definitelyarealuser/Landing-Coach/main/";
        // Same files, different GitHub servers. Used when the first address is down.
        public string Backup = "https://api.github.com/repos/definitelyarealuser/Landing-Coach/contents/";
        public string Compiler = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Microsoft.NET\Framework64\v4.0.30319\csc.exe");
        readonly string dir;
        public Updater(string folder) { dir = folder; }

        public class Release { public int Number; public Dictionary<string, string> Files = new Dictionary<string, string>(); }

        // Gets a file whose fingerprint matches. If one address has an old copy or is down, the other is tried.
        byte[] Get(string name, string hash)
        {
            WebException down = null; bool old = false;
            for (int tries = 1; tries <= 2; tries++)
            {
                foreach (string root in new string[] { From, Backup })
                {
                    try { byte[] b = Fetch(root, name); if (Hash(b) == hash) return b; old = true; }
                    catch (WebException e) { down = e; }
                }
                if (tries == 1) System.Threading.Thread.Sleep(3000);
            }
            if (old) throw new InvalidDataException("The update is still being published. Try again in a few minutes.");
            throw down;
        }

        static byte[] Fetch(string root, string name)
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;     // TLS 1.2
            using (WebClient w = new WebClient())
            {
                w.Headers.Add("User-Agent", "LandingCoach"); w.Headers.Add("Cache-Control", "no-cache");
                w.Headers.Add("Accept", "application/vnd.github.raw+json, */*");
                return w.DownloadData(root + name.Replace(" ", "%20"));
            }
        }

        // release.txt: the version number, then one "fingerprint path" line per file.
        // Asks both addresses and believes the newest, because either can lag behind or be down.
        public Release Latest()
        {
            Release best = null; Exception trouble = null;
            for (int tries = 1; tries <= 2 && best == null; tries++)
            {
                if (tries == 2) System.Threading.Thread.Sleep(3000);
                foreach (string root in new string[] { Backup, From })
                {
                    try { Release r = Read(Fetch(root, "release.txt")); if (best == null || r.Number > best.Number) best = r; }
                    catch (WebException e) { trouble = e; }
                    catch (FormatException e) { trouble = e; }
                }
            }
            if (best == null) throw trouble;
            return best;
        }

        static Release Read(byte[] data)
        {
            string[] lines = Encoding.UTF8.GetString(data).Replace("\r", "").Split('\n');
            Release r = new Release(); r.Number = int.Parse(lines[0].Trim());
            for (int i = 1; i < lines.Length; i++)
            {
                if (lines[i].Length < 66) continue;
                string hash = lines[i].Substring(0, 64), path = lines[i].Substring(65);
                // Only plain files in the app folder or src. Never a program file or a path that climbs out.
                if (!Regex.IsMatch(path, @"^(src/[A-Za-z0-9]+\.cs|[A-Za-z0-9 ]+\.(txt|bat))$")) throw new InvalidDataException("Unexpected file in the update: " + path);
                r.Files[path] = hash;
            }
            if (r.Files.Count == 0) throw new InvalidDataException("The update list is empty.");
            return r;
        }

        static string Hash(byte[] b)
        {
            using (SHA256 s = SHA256.Create()) return BitConverter.ToString(s.ComputeHash(b)).Replace("-", "").ToLowerInvariant();
        }

        static string Local(string root, string path) { return Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar)); }

        // Downloads and builds into a side folder. Throws, with nothing changed, if anything is off.
        public string Prepare(Release r)
        {
            string side = Path.Combine(dir, "update");
            if (Directory.Exists(side)) Directory.Delete(side, true);
            Directory.CreateDirectory(Path.Combine(side, "src"));
            StringBuilder args = new StringBuilder("/nologo /codepage:65001 /platform:x64 /target:winexe /r:System.Windows.Forms.dll /r:System.Drawing.dll \"/out:" + Path.Combine(side, "LandingCoach.exe") + "\"");
            foreach (KeyValuePair<string, string> f in r.Files)
            {
                string have = Local(dir, f.Key);
                byte[] b = File.Exists(have) ? File.ReadAllBytes(have) : new byte[0];
                if (Hash(b) != f.Value) b = Get(f.Key, f.Value);
                File.WriteAllBytes(Local(side, f.Key), b);
                if (f.Key.EndsWith(".cs")) args.Append(" \"" + Local(side, f.Key) + "\"");
            }
            ProcessStartInfo p = new ProcessStartInfo(Compiler, args.ToString());
            p.UseShellExecute = false; p.CreateNoWindow = true; p.RedirectStandardOutput = true;
            using (Process c = Process.Start(p))
            {
                string said = c.StandardOutput.ReadToEnd(); c.WaitForExit();
                if (c.ExitCode != 0 || !File.Exists(Path.Combine(side, "LandingCoach.exe"))) throw new InvalidDataException("The new version didn't build. " + said);
            }
            return side;
        }

        // Swaps the new files in. If any step fails, everything goes back.
        public void Swap(Release r, string side)
        {
            string old = Path.Combine(dir, "previous");
            if (Directory.Exists(old)) Directory.Delete(old, true);
            Directory.CreateDirectory(Path.Combine(old, "src"));
            List<string> names = new List<string>(r.Files.Keys); names.Add("LandingCoach.exe");
            foreach (string s in Directory.GetFiles(Path.Combine(dir, "src"), "*.cs"))
            {
                string n = "src/" + Path.GetFileName(s); if (!names.Contains(n)) names.Add(n);     // files the new version dropped
            }
            List<string> done = new List<string>();
            try
            {
                foreach (string n in names)
                {
                    done.Add(n);
                    if (File.Exists(Local(dir, n))) File.Move(Local(dir, n), Local(old, n));       // Windows lets a running program be moved
                    if (File.Exists(Local(side, n))) File.Move(Local(side, n), Local(dir, n));
                }
            }
            catch (Exception)
            {
                foreach (string n in done)
                    if (File.Exists(Local(old, n))) { if (File.Exists(Local(dir, n))) File.Delete(Local(dir, n)); File.Move(Local(old, n), Local(dir, n)); }
                throw;
            }
            try { Directory.Delete(side, true); } catch (Exception) { }
        }
    }
}
