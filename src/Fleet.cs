// Every other stock airplane. Numbers and sources live in planes.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace LandingCoach
{
    public class Row { public string Name, Trust, Source; public string[] Words; public char Kind; public double Speed, Weight, FullFlapLimit; }

    public static class Fleet
    {
        public static readonly List<Row> Rows = new List<Row>();
        static readonly Dictionary<string, FleetPlane> made = new Dictionary<string, FleetPlane>();

        // Things that fly but don't land like an airplane.
        static readonly string[] Not = { "helicopter", "h125", "h225", "bell407", "bell47", "407gx", "cabri", "r66", "s64", "aircrane", "ch47", "chinook", "scout", "wasp", "balloon", "flydoo", "skyship",
            "volocity", "volocopter", "joby", "jetson", "archermidnight", "midnight", "magni", "m24orion", "powrachute", "skyrascal", "dg1001", "ls8", "stemme", "s12g", "taurus", "cg4" };

        public static void Load(string path)
        {
            Rows.Clear(); made.Clear();
            if (!File.Exists(path)) return;
            foreach (string line in File.ReadAllLines(path))
            {
                string[] p = line.Split('|');
                if (line.StartsWith("#") || p.Length < 8) continue;
                Row r = new Row(); r.Name = p[0]; r.Words = p[1].Split(','); r.Kind = p[2][0];
                r.Speed = double.Parse(p[3], CultureInfo.InvariantCulture); r.Weight = double.Parse(p[4], CultureInfo.InvariantCulture); r.FullFlapLimit = double.Parse(p[5], CultureInfo.InvariantCulture);
                r.Trust = p[6]; r.Source = p[7]; Rows.Add(r);
            }
        }

        static string Squash(string s)
        {
            StringBuilder b = new StringBuilder();
            foreach (char c in (s ?? "").ToLowerInvariant()) if (c >= 'a' && c <= 'z' || c >= '0' && c <= '9') b.Append(c);
            return b.ToString();
        }

        static bool EngineFits(Row r, Flight f)
        {
            if (f.EngineType < 0 || r.Trust == "S") return true;
            if (r.Kind == 'L') return f.EngineType == 0;
            if (r.Kind == 'T') return f.EngineType == 5;
            return f.EngineType == 1 || r.Kind == 'A' && f.EngineType == 5;       // the A400M has propellers
        }

        // The longest matching word wins, so "sprucegoose" beats "goose" and "an225" beats "an2".
        public static Row Find(Flight f)
        {
            Row best = null; int len = 0;
            foreach (string name in new string[] { Squash(f.Title), Squash(f.Model) })
            {
                foreach (Row r in Rows)
                    foreach (string w in r.Words)
                        if (w.Length > len && name.Contains(w) && EngineFits(r, f) && (r.Weight == 0 || f.Gross <= 0 || f.Gross / r.Weight > 0.5 && f.Gross / r.Weight < 3)) { best = r; len = w.Length; }
                if (best != null) return best;
            }
            return null;
        }

        public static bool Water(Flight f) { Row r = Find(f); return r != null && r.Kind == 'W'; }

        public static Plane For(Flight f)
        {
            if (f.EngineType == 2 || f.EngineType == 3 || (f.Category ?? "").ToLowerInvariant().Contains("heli")) return null;    // gliders and helicopters
            string id = f.Title + "|" + f.Model + "|" + f.EngineType + "|" + f.Gross;
            FleetPlane p;
            if (!made.TryGetValue(id, out p))
            {
                string s = Squash(f.Title);
                Row row = Find(f);
                if (row == null) foreach (string n in Not) if (s.Contains(n)) return null;
                if (made.Count > 50) made.Clear();
                made[id] = p = new FleetPlane(row, f);
            }
            return !p.OnWater && p.Usable(f) ? p : null;
        }
    }

    public class FleetPlane : Plane
    {
        readonly Row row; readonly char kind; readonly double over;
        public readonly bool OnWater;

        public FleetPlane(Row r, Flight f)
        {
            row = r;
            kind = r != null ? r.Kind : f.EngineType == 1 ? (f.Gross > 60000 ? 'A' : 'J') : f.EngineType == 5 ? 'T' : 'L';
            Name = r != null ? r.Name : "Unlisted airplane";
            OnWater = kind == 'W';
            // 1.3 x stall runs low in light planes because gauges under-read near the stall, so estimates get more room on the fast side.
            over = r == null || r.Speed == 0 || r.Trust == "P" ? 15 : 10;
            NoseKnown = false;                                      // no published nose angle, so the coach doesn't judge it
            Jet = kind == 'A' || kind == 'J';
            bool big = Jet || kind == 'T' && f.Gross > 12500;       // FAA: airplanes over 12,500 pounds are "large"
            DecideHeight = 500; GoAroundHeight = big ? 500 : Rules.GoAroundHeight; LastChance = big ? 300 : Rules.LastChance;
            GoAroundFast = over; GoAroundSlow = 5; GoAroundOff = Jet ? 1.5 : Rules.GoAroundOff;
            PathTolerance = 37; LineTolerance = 55; SinkTolerance = Jet ? 300 : 200;
            NearMiles = kind == 'A' ? 5 : kind == 'J' ? 4 : 3; Range = kind == 'A' ? 14 : kind == 'J' ? 12 : kind == 'T' ? 10 : 8;
            FlareHeight = kind == 'A' && f.Gross > 300000 ? 30 : 20;
            FarTolerance = 15; SlowRoll = kind == 'A' ? 40 : Jet ? 35 : 25;
            Look = Jet ? "Eyes outside. Look at the far end of the runway." : "Eyes outside. Look ahead down the runway, not at the nose.";
            Smooth = true;
            bool tail = f.TailDragger, folds = f.GearRetracts;
            Touch = Jet ? "Lower the nose gently, reverse power if you have it, then brake." : tail ? "Keep it straight, hold the stick back, brake gently." : "Hold the nose up, stay centered, brake gently.";
            Flare = Jet ? "Raise the nose a little. Throttle to idle." : "Throttle to idle. Raise the nose slowly and hold it off.";
            GoText = Jet ? "Go around. Throttle up, raise the nose, climb." : "Go around. Full throttle, then climb.";
            ClimbText = Jet ? "Good climb. Flaps up one step, then gear up." : folds ? "Good climb. Gear up, then flaps up one step at a time." : "Good climb. Raise the flaps one step at a time.";
        }

        static double StallNow(Flight f)
        {
            if (f.StallSpeed < 15) return 0;
            double w = f.Gross > 0 && f.Weight > 0 ? Math.Max(0.5, Math.Min(1.05, f.Weight / f.Gross)) : 1;
            return f.StallSpeed * Math.Sqrt(w);
        }

        // Published landing speed adjusted for today's weight. 0 when there's none we can trust.
        double Published(Flight f)
        {
            if (row == null || row.Speed == 0) return 0;
            double v = row.Speed;
            if (row.Weight > 0 && f.Weight > 0) v *= Math.Sqrt(Math.Max(0.5, Math.Min(1.4, f.Weight / row.Weight)));
            // Safety check: a landing speed this close to the stall can't be right, whoever printed it.
            return v < StallNow(f) * 1.15 ? 0 : v;
        }

        public bool Usable(Flight f) { return Published(f) > 0 || StallNow(f) > 0; }
        // FAA handbook ch. 9: with no published figure, fly 1.3 times the stall speed.
        double Ref(Flight f) { double v = Published(f); return v > 0 ? v : StallNow(f) * 1.3; }
        public override bool Estimated(Flight f) { return Published(f) == 0 || row.Trust == "P"; }
        public override string From(Flight f) { return Published(f) > 0 ? row.Source : row != null && row.Speed > 0 ? "published figure rejected as too close to the stall, using 1.3 x stall" : "1.3 x the sim's stall speed"; }

        public override double Final(Flight f) { return Ref(f) + (kind == 'A' ? 5 : 0); }                   // Boeing and Airbus both add at least 5
        public override double Under(Flight f) { return Math.Max(3, Math.Min(5, Final(f) * 0.077)); }       // 5 at Cessna 172 speeds, less in slower planes
        public override double Floor(Flight f) { return Final(f) - (kind == 'A' ? 10 : Under(f)); }
        public override double Over(double miles) { return over; }
        public override double FlapLimit(Flight f) { return row != null && row.FullFlapLimit > 0 && f.FlapPercent > 98 ? row.FullFlapLimit : 1000; }

        public override double Target(Flight f, double miles, double height)
        {
            double v = Final(f);
            if (Jet) return height < 1000 || f.FlapPercent > 98 ? v : v + Math.Max(0, Math.Min(v * 0.5, (miles - 3.2) * 8));
            return v + Math.Max(0, Math.Min(v * 0.385, (miles - 1.5) * v * 0.154));                         // same shape as the Cessna 172, scaled to this plane
        }
        public override double Nose(Flight f, double speedOver) { return 0; }
        public override double NoseSteady(double flaps) { return 0; }
        public override string NotReady(Flight f, double height)
        {
            if (height < 1000 && f.GearRetracts && f.GearKnown && !f.GearDown) return "Landing gear is up. Put it down now.";
            if (height < 1000 && Jet && f.FlapNotches > 0 && f.FlapPercent < 40) return "Set landing flaps.";
            return null;
        }
    }
}
