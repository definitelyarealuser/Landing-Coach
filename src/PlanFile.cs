// The destination runway in your MSFS flight plan. Only reads the plan file the sim saves.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Xml;

namespace LandingCoach
{
    // Runway is null when the plan names only the airport.
    public class Destination
    {
        public string Airport = "", Runway;
        public string Name { get { return Runway == null ? Airport : Airport + " " + Runway; } }
        public bool Same(Destination d) { return d != null && d.Airport == Airport && d.Runway == Runway; }
        // "07L" and "7L" are the same runway.
        public static string Plain(string n) { return n.TrimStart('0'); }
        static string Digits(string n) { return Plain(n).TrimEnd('L', 'R', 'C'); }
        // The ends that count: the exact runway, else the same number with any letter, else every runway at the airport.
        public List<RunwayEnd> Pick(List<RunwayEnd> all)
        {
            if (Runway == null) return all;
            List<RunwayEnd> l = all.FindAll(delegate(RunwayEnd e) { return Plain(e.Name) == Plain(Runway); });
            if (l.Count == 0) l = all.FindAll(delegate(RunwayEnd e) { return Digits(e.Name) == Digits(Runway); });
            return l.Count == 0 ? all : l;
        }
    }

    public static class PlanFile
    {
        // Where MSFS 2024 keeps the current plan: the Steam folder, then the Microsoft Store one.
        public static string Newest()
        {
            string end = @"MISSIONS\Custom\CustomFlight\CUSTOMFLIGHT.PLN".Replace('\\', Path.DirectorySeparatorChar), best = null; DateTime at = DateTime.MinValue;
            foreach (string s in new string[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft Flight Simulator 2024", end),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", "Microsoft.Limitless_8wekyb3d8bbwe", "LocalState", end) })
                if (File.Exists(s) && File.GetLastWriteTimeUtc(s) > at) { at = File.GetLastWriteTimeUtc(s); best = s; }
            return best;
        }

        // The plan the sim named, or null. It may leave off ".PLN", or name the flight (.FLT) saved beside the plan.
        public static string Find(string said)
        {
            if (string.IsNullOrEmpty(said)) return null; string s = said;
            foreach (string end in new string[] { ".PLN", ".FLT" }) if (s.EndsWith(end, StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 4);
            foreach (string f in new string[] { s + ".PLN", s + ".pln" }) if (s != "" && File.Exists(f)) return f;
            return null;
        }

        // Null if the plan has no destination airport.
        public static Destination Read(string file)
        {
            XmlDocument x = new XmlDocument(); x.XmlResolver = null;
            using (FileStream f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) x.Load(f);
            XmlNode id = x.SelectSingleNode("//DestinationID"); if (id == null || id.InnerText.Trim() == "") return null;
            Destination d = new Destination(); d.Airport = id.InnerText.Trim().ToUpperInvariant();
            // The approach is the runway you'll land on. The arrival is the backup.
            foreach (string part in new string[] { "ApproachDetails", "ArrivalDetails" })
            {
                XmlNode n = x.SelectSingleNode("//" + part + "/RunwayNumberFP"), m = x.SelectSingleNode("//" + part + "/RunwayDesignatorFP"); int k;
                if (n == null || !int.TryParse(n.InnerText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out k) || k < 1 || k > 36) continue;
                string mark = m == null ? "" : m.InnerText.Trim().ToUpperInvariant();
                d.Runway = k.ToString("00", CultureInfo.InvariantCulture) + (mark == "LEFT" ? "L" : mark == "RIGHT" ? "R" : mark == "CENTER" ? "C" : ""); break;
            }
            return d;
        }
    }
}
