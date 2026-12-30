// The coaching rules. No window code and no sim code in here, so the rules can be tested alone.
// Sources:
//   AFH  = FAA Airplane Flying Handbook (FAA-H-8083-3C), chapter 9
//   POH  = Cessna 172S pilot handbook, section 4 (normal procedures) and section 2 (limits)
//   AC   = FAA Advisory Circular 120-71 (stabilized approach)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace LandingCoach
{
    // ---- Numbers you may want to adjust ----
    public static class Rules
    {
        public const double FinalSpeed = 65;        // POH: 60-70 knots with full flaps
        public const double FlapsUpSpeed = 70;      // POH: 65-75 knots with flaps up
        public const double PatternSpeed = 90;      // 4 miles out. AFH ch. 8: 70 to 90 knots in the pattern
        public const double SpeedOver = 10;         // AFH: +10 knots
        public const double SpeedUnder = 5;         // AFH: -5 knots
        public const double PathDegrees = 3.0;      // AFH: about a 3 degree path
        public const double MaxSink = 1000;         // AC: no more than 1,000 feet per minute
        public const double DecideHeight = 500;     // AFH: aim to be steady by 500 feet in clear weather
        public const double GoAroundHeight = 300;   // AFH: in the pattern, go around if not steady below 300 feet
        public const double LastChance = 200;       // below this, "getting better" no longer buys time
        public const double GoAroundFast = 10;      // AFH: +10 knots over target
        public const double GoAroundSlow = 5;       // AFH: -5 knots under target
        public const double GoAroundOff = 3;        // times the allowed height or runway line error
        public const double EyesOutHeight = 100;    // numbers disappear below this
        public const double AimPoint = 1000;        // feet past the start of the runway
        public const double AmberDelay = 2.0;       // seconds off target before a tile turns amber
        public const double GoAroundDelay = 3.0;    // seconds badly off before the go-around call
    }

    public class Flight
    {
        public double Lat, Lon, Alt, Ias, Gs, Vs, PitchUp, Track, Flaps, CgHeight, EngineType, Gross;
        public double Weight, SetSpeed, Throttle, N1, FlapNotch, StallSpeed, RadioHeight, GpsTrack, FlapPercent, FlapNotches;
        public bool OnGround, Stall, Autopilot, Autothrottle, GearDown, GearKnown, GearRetracts, TailDragger, InCloud, SpoilersArmed;
        public string Title = "", Model = "", Category = "";
    }

    public class Tile
    {
        public string Label, Value, Target;
        public int Level;                           // 0 fine, 1 amber, 2 red
        public double Pos;                          // marker position: 0 on target, 1 or -1 at the edge of the slot
        public Tile(string l, string v, string t, int lev, double pos) { Label = l; Value = v; Target = t; Level = lev; Pos = pos; }
    }

    public class View
    {
        public string Left = "Landing coach", Right = "", Cue = "";
        public string Kind = "message";             // message, sliders, eyes, goaround, climb, landed
        public int Level;
        public List<Tile> Tiles = new List<Tile>();
        public string Short;                        // few enough words to read while landing. Null: show the picture only
        public Steps Steps;                         // throttle, nose and turn. Null for planes that don't have them yet
    }

    public class RunwayEnd
    {
        public string Airport, Name;
        public double Lat, Lon, Elev, FarElev, Heading, Length;   // Lat/Lon is where landing may begin
        public double Aim { get { return Math.Min(Rules.AimPoint, Length / 4); } }
        public bool Guess, LineKnown, Landed, FromSim, Gone;                             // Guess: worked out from the airport's center, length and runway number
        public bool RoughLine { get { return Guess && !LineKnown; } }
        public bool RoughHeight { get { return Guess && double.IsNaN(Measured); } }
        public RunwayEnd Other; public double Published;                 // Published: feet of runway before landing may begin
        public double Measured = double.NaN;                      // the sim's real ground height, from a touchdown here
        public double AimElev { get { return double.IsNaN(Measured) ? Elev + (FarElev - Elev) * Aim / Length : Measured; } }
    }

    public class Runways
    {
        readonly Dictionary<long, List<RunwayEnd>> grid = new Dictionary<long, List<RunwayEnd>>();
        public int Count;

        static long Key(int la, int lo) { return (la + 90) * 1000L + ((lo + 540) % 360); }

        public static Runways Load(string path)
        {
            Runways r = new Runways();
            foreach (string line in File.ReadAllLines(path))
            {
                string[] p = line.Split('|');
                if (p.Length == 8) { r.AddGuess(p); continue; }
                if (p.Length < 12) continue;
                double[] n = new double[9];
                for (int i = 0; i < 9; i++) n[i] = double.Parse(p[i + 3], CultureInfo.InvariantCulture);
                r.Add(p[0], p[1], n[0], n[1], n[2], n[3], n[4], n[5], n[6], n[8]);
                r.Add(p[0], p[2], n[2], n[3], n[0], n[1], n[5], n[4], n[7], n[8]);
            }
            return r;
        }

        RunwayEnd Add(string ap, string name, double la, double lo, double la2, double lo2, double el, double el2, double disp, double len)
        {
            double c = Math.Cos(la * Math.PI / 180);
            double dy = (la2 - la), dx = (lo2 - lo) * c;
            double hd = (Math.Atan2(dx, dy) * 180 / Math.PI + 360) % 360;
            if (disp < 0 || disp > len / 2) disp = 0;
            double m = disp / 6076.12 / 60;
            RunwayEnd e = new RunwayEnd();
            e.Airport = ap; e.Name = name; e.Heading = hd; e.Length = Math.Max(500, len - disp);
            e.Lat = la + m * Math.Cos(hd * Math.PI / 180);
            e.Lon = lo + m * Math.Sin(hd * Math.PI / 180) / c;
            e.Elev = el + (el2 - el) * disp / len; e.FarElev = el2;
            long k = Key((int)Math.Floor(e.Lat), (int)Math.Floor(e.Lon));
            List<RunwayEnd> l;
            if (!grid.TryGetValue(k, out l)) { l = new List<RunwayEnd>(); grid[k] = l; }
            l.Add(e); Count++; byName[ap + "|" + name] = e; e.Published = disp; return e;
        }

        // The exact ends of this runway aren't published. Place it on the airport's center, along its number's direction.
        void AddGuess(string[] p)
        {
            double[] n = new double[5]; for (int i = 0; i < 5; i++) n[i] = double.Parse(p[i + 3], CultureInfo.InvariantCulture);
            double la = n[0], lo = n[1], len = n[3], hd = n[4] * Math.PI / 180, c = Math.Cos(la * Math.PI / 180), half = len / 2 / 6076.12 / 60;
            double y = half * Math.Cos(hd), x = half * Math.Sin(hd) / c;
            Add(p[0], p[1], la - y, lo - x, la + y, lo + x, n[2], n[2], 0, len);
            Add(p[0], p[2], la + y, lo + x, la - y, lo - x, n[2], n[2], 0, len);
            RunwayEnd a = byName[p[0] + "|" + p[1]], b = byName[p[0] + "|" + p[2]]; a.Guess = b.Guess = true; a.Other = b; b.Other = a;
        }

        // ---- Real positions for estimated runways ----
        // Your roll after touchdown runs along the real runway, so a line through it shows where the runway is and which way it points.
        // points: latitude, longitude, from touchdown until slow. Returns true if the roll was long and straight enough to trust.
        string linesFile;
        // Finds the line. lat, lon: where feet are measured from. False if the roll was too short or not straight.
        static bool Line(double lat, double lon, List<double[]> points, out double mx, out double my, out double ux, out double uy, out double first, out double last)
        {
            mx = my = ux = uy = first = last = 0;
            double c = Math.Cos(lat * Math.PI / 180); int n = points.Count; if (n < 8) return false;
            double[] xs = new double[n], ys = new double[n];
            for (int i = 0; i < n; i++) { xs[i] = (points[i][1] - lon) * 60 * c * 6076.12; ys[i] = (points[i][0] - lat) * 60 * 6076.12; mx += xs[i] / n; my += ys[i] / n; }
            if (Math.Sqrt(Math.Pow(xs[n - 1] - xs[0], 2) + Math.Pow(ys[n - 1] - ys[0], 2)) < 300) return false;
            double xx = 0, xy = 0, yy = 0; for (int i = 0; i < n; i++) { double x = xs[i] - mx, y = ys[i] - my; xx += x * x; xy += x * y; yy += y * y; }
            double hd = Math.PI / 2 - 0.5 * Math.Atan2(2 * xy, xx - yy); ux = Math.Sin(hd); uy = Math.Cos(hd);
            if (ux * (xs[n - 1] - xs[0]) + uy * (ys[n - 1] - ys[0]) < 0) { ux = -ux; uy = -uy; }
            for (int i = 0; i < n; i++) if (Math.Abs((xs[i] - mx) * uy - (ys[i] - my) * ux) > 25) return false;
            first = (xs[0] - mx) * ux + (ys[0] - my) * uy; last = (xs[n - 1] - mx) * ux + (ys[n - 1] - my) * uy; return true;
        }
        public bool Learn(RunwayEnd e, List<double[]> points)
        {
            double mx, my, ux, uy, first, last, c = Math.Cos(e.Lat * Math.PI / 180);
            if (!e.RoughLine || !Line(e.Lat, e.Lon, points, out mx, out my, out ux, out uy, out first, out last)) return false;
            double deg = (Math.Atan2(ux, uy) * 180 / Math.PI + 360) % 360, turn = ((deg - e.Heading + 540) % 360 + 360) % 360 - 180;
            if (Math.Abs(turn) > 20) return false;
            // Where the start of the runway is along that line. You touched down past it and slowed down before the far end.
            double start = -(mx * ux + my * uy);
            if (last > start + e.Length) start = last - e.Length;
            if (first < start) start = first;
            SetLine(e, e.Lat + (my + start * uy) / 6076.12 / 60, e.Lon + (mx + start * ux) / 6076.12 / 60 / c, deg);
            SaveLines(); return true;
        }

        // ---- Runways that aren't in the list at all ----
        // After you land on one, it's saved. Next time the box aims you at the spot where you touched down.
        string ownFile; int own;
        public bool AddOwn(List<double[]> points, double ground)
        {
            double mx, my, ux, uy, first, last; if (points.Count == 0) return false;
            double la = points[0][0], lo = points[0][1], c = Math.Cos(la * Math.PI / 180);
            if (!Line(la, lo, points, out mx, out my, out ux, out uy, out first, out last)) return false;
            double s = first - Rules.AimPoint, a = la + (my + s * uy) / 6076.12 / 60, b = lo + (mx + s * ux) / 6076.12 / 60 / c, deg = (Math.Atan2(ux, uy) * 180 / Math.PI + 360) % 360;
            if (!PutOwn(a, b, deg, ground)) return false;
            if (ownFile != null) try { File.AppendAllText(ownFile, string.Format(CultureInfo.InvariantCulture, "{0:0.000000}|{1:0.000000}|{2:0.00}|{3:0}\r\n", a, b, deg, ground)); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            return true;
        }
        bool PutOwn(double la, double lo, double deg, double ground)
        {
            double c = Math.Cos(la * Math.PI / 180), h = deg * Math.PI / 180, l = Rules.AimPoint * 4 / 6076.12 / 60;      // the real length isn't known. This one puts the aiming point at your touchdown
            foreach (RunwayEnd e in Near(la, lo)) if (Math.Sqrt(Math.Pow((e.Lat - la) * 60, 2) + Math.Pow((e.Lon - lo) * 60 * c, 2)) < 1 && Math.Abs(((e.Heading - deg + 540) % 360 + 360) % 360 - 180) < 20) return false;      // an update may have added it to the list
            string name = (++own).ToString(CultureInfo.InvariantCulture);
            Add("Saved", name, la, lo, la + l * Math.Cos(h), lo + l * Math.Sin(h) / c, ground, ground, 0, Rules.AimPoint * 4);
            RunwayEnd n = byName["Saved|" + name]; n.Guess = n.LineKnown = true; n.Measured = ground; return true;
        }
        void LoadOwn()
        {
            if (!File.Exists(ownFile)) return;
            foreach (string line in File.ReadAllLines(ownFile))
            {
                string[] p = line.Split('|'); double[] n = new double[4]; bool ok = p.Length == 4;
                for (int i = 0; ok && i < 4; i++) ok = double.TryParse(p[i], NumberStyles.Float, CultureInfo.InvariantCulture, out n[i]);
                if (ok) PutOwn(n[0], n[1], n[2], n[3]);
            }
        }

        static void SetLine(RunwayEnd e, double la, double lo, double deg)
        {
            double h = deg * Math.PI / 180, l = e.Length / 6076.12 / 60; RunwayEnd o = e.Other;
            e.Lat = la; e.Lon = lo; e.Heading = deg; o.Heading = (deg + 180) % 360;
            o.Lat = la + l * Math.Cos(h); o.Lon = lo + l * Math.Sin(h) / Math.Cos(la * Math.PI / 180); e.LineKnown = o.LineKnown = true; e.Landed = true; o.Landed = false;
        }
        void SaveLines()
        {
            if (linesFile == null) return;
            List<string> all = new List<string>(); foreach (KeyValuePair<string, RunwayEnd> k in byName) if (k.Value.Landed) all.Add(k.Key + "|" + k.Value.Lat.ToString("0.000000", CultureInfo.InvariantCulture) + "|" + k.Value.Lon.ToString("0.000000", CultureInfo.InvariantCulture) + "|" + k.Value.Heading.ToString("0.00", CultureInfo.InvariantCulture));
            try { File.WriteAllLines(linesFile, all.ToArray()); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        void LoadLines()
        {
            if (!File.Exists(linesFile)) return;
            foreach (string line in File.ReadAllLines(linesFile))
            {
                string[] p = line.Split('|'); RunwayEnd e; double a, b, d;
                if (p.Length > 4 && byName.TryGetValue(p[0] + "|" + p[1], out e) && e.RoughLine && double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out a) && double.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out b) && double.TryParse(p[4], NumberStyles.Float, CultureInfo.InvariantCulture, out d)) SetLine(e, a, b, d);
            }
        }

        // Every runway end at one airport.
        public List<RunwayEnd> At(string airport)
        {
            List<RunwayEnd> l = new List<RunwayEnd>(); string k = airport + "|";
            foreach (KeyValuePair<string, RunwayEnd> e in byName) if (e.Key.StartsWith(k, StringComparison.Ordinal)) l.Add(e.Value);
            return l;
        }

        // ---- Runways read from the sim ----
        // They replace the listed ones at the same airport, and any estimated or saved runway in the same place.
        string simFile; readonly Dictionary<string, List<SimRunway>> sims = new Dictionary<string, List<SimRunway>>();
        static double Off(double a, double b) { return Math.Abs(((a - b + 540) % 360 + 360) % 360 - 180); }
        static double Feet(double la, double lo, double la2, double lo2) { double x = (lo2 - lo) * Math.Cos(la * Math.PI / 180), y = la2 - la; return Math.Sqrt(x * x + y * y) * 60 * 6076.12; }
        static void Middle(RunwayEnd e, out double la, out double lo) { double h = e.Heading * Math.PI / 180, l = e.Length / 2 / 6076.12 / 60; la = e.Lat + l * Math.Cos(h); lo = e.Lon + l * Math.Sin(h) / Math.Cos(e.Lat * Math.PI / 180); }

        static bool Same(List<SimRunway> a, List<SimRunway> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++) if (a[i].A != b[i].A || Feet(a[i].Lat, a[i].Lon, b[i].Lat, b[i].Lon) > 3 || Math.Abs(a[i].Alt - b[i].Alt) > 1 || Math.Abs(a[i].Length - b[i].Length) > 2 || Off(a[i].Heading, b[i].Heading) > 0.05 || Math.Abs(a[i].CutA - b[i].CutA) > 2 || Math.Abs(a[i].CutB - b[i].CutB) > 2) return false;
            return true;
        }
        // Returns a note for the log if the sim and the published position don't agree, or null.
        public string PutSim(string airport, List<SimRunway> list, bool save)
        {
            if (airport == "KFUL") return null;                                         // the demo's airport. Its published ends are exact
            List<SimRunway> had; if (save && sims.TryGetValue(airport, out had) && Same(had, list)) return null;          // already in use from an earlier flight
            string note = null; List<RunwayEnd> old = new List<RunwayEnd>(), exact = new List<RunwayEnd>();
            foreach (SimRunway r in list)
                foreach (RunwayEnd e in Near(r.Lat, r.Lon))
                {
                    double la, lo; Middle(e, out la, out lo); double far = Feet(la, lo, r.Lat, r.Lon), turn = Math.Min(Off(e.Heading, r.Heading), Off(e.Heading + 180, r.Heading));
                    bool same = e.Airport == airport && far < 30000 || e.Guess && !e.FromSim && far < 6000 && turn < 25 || far < 1500 && turn < 10;
                    if (same && !old.Contains(e)) { old.Add(e); if (!e.Guess) exact.Add(e); }
                }
            foreach (RunwayEnd e in old) { e.Gone = true; List<RunwayEnd> cell; if (grid.TryGetValue(Key((int)Math.Floor(e.Lat), (int)Math.Floor(e.Lon)), out cell) && cell.Remove(e)) Count--; else foreach (List<RunwayEnd> l in grid.Values) if (l.Remove(e)) { Count--; break; } string k = e.Airport + "|" + e.Name; RunwayEnd b; if (byName.TryGetValue(k, out b) && b == e) byName.Remove(k); }
            foreach (SimRunway r in list)
                for (int side = 0; side < 2; side++)
                {
                    double hd = (r.Heading + side * 180) % 360, h = hd * Math.PI / 180, l = r.Length / 2 / 6076.12 / 60, c = Math.Cos(r.Lat * Math.PI / 180), cut = side == 0 ? r.CutA : r.CutB, el = r.Alt, el2 = r.Alt;
                    double la = r.Lat - l * Math.Cos(h), lo = r.Lon - l * Math.Sin(h) / c, la2 = r.Lat + l * Math.Cos(h), lo2 = r.Lon + l * Math.Sin(h) / c; string name = side == 0 ? r.A : r.B;
                    // The closest published end pointing the same way knows its slope and where landing may begin.
                    RunwayEnd near = null, was = null; double nd = 1500, wd = 6000;
                    foreach (RunwayEnd e in exact) { double a, b; Middle(e, out a, out b); double d = Feet(a, b, r.Lat, r.Lon) - (e.Airport == airport && e.Name.TrimStart('0') == name.TrimStart('0') ? 5000 : 0); if (Off(e.Heading, hd) < 20 && d < nd) { nd = d; near = e; } }
                    foreach (RunwayEnd e in old) { double a, b; Middle(e, out a, out b); double d = Feet(a, b, r.Lat, r.Lon); if (!double.IsNaN(e.Measured) && Off(e.Heading, hd) < 25 && d < wd) { wd = d; was = e; } }
                    if (near != null)
                    {
                        double rise = near.FarElev - near.Elev; if (Math.Abs(rise) > 1 && Math.Abs(rise) < r.Length * 0.12) { el = r.Alt - rise / 2; el2 = r.Alt + rise / 2; }
                        double dis = near.Published; if (dis > 0) cut = dis; if (near.Name.TrimStart('0') == name.TrimStart('0')) name = near.Name;
                        if (Off(near.Heading, hd) > 3) note = airport + " " + name + ": the sim says heading " + hd.ToString("0", CultureInfo.InvariantCulture) + ", published " + near.Heading.ToString("0", CultureInfo.InvariantCulture);
                    }
                    RunwayEnd n = Add(airport, name, la, lo, la2, lo2, el, el2, cut, r.Length); n.FromSim = true;
                    if (was != null && Math.Abs(was.Measured - r.Alt) < 200) n.Measured = was.Measured;
                }
            if (save) sims[airport] = list; return note;
        }
        public void SaveSim()
        {
            if (simFile == null) return; CultureInfo i = CultureInfo.InvariantCulture; List<string> all = new List<string>();
            foreach (KeyValuePair<string, List<SimRunway>> a in sims) foreach (SimRunway r in a.Value) all.Add(string.Format(i, "{0}|{1}|{2}|{3:0.000000}|{4:0.000000}|{5:0.0}|{6:0}|{7:0.00}|{8:0}|{9:0}", a.Key, r.A, r.B, r.Lat, r.Lon, r.Alt, r.Length, r.Heading, r.CutA, r.CutB));
            try { File.WriteAllLines(simFile, all.ToArray()); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        // What was read on earlier flights. The sim's fresh answer replaces it.
        void LoadSim()
        {
            if (!File.Exists(simFile)) return;
            foreach (string line in File.ReadAllLines(simFile))
            {
                string[] p = line.Split('|'); double[] n = new double[7]; bool ok = p.Length == 10;
                for (int i = 0; ok && i < 7; i++) ok = double.TryParse(p[i + 3], NumberStyles.Float, CultureInfo.InvariantCulture, out n[i]); if (!ok) continue;
                SimRunway r = new SimRunway(); r.A = p[1]; r.B = p[2]; r.Lat = n[0]; r.Lon = n[1]; r.Alt = n[2]; r.Length = n[3]; r.Heading = n[4]; r.CutA = n[5]; r.CutB = n[6];
                List<SimRunway> l; if (!sims.TryGetValue(p[0], out l)) { l = new List<SimRunway>(); sims[p[0]] = l; } l.Add(r);
            }
            foreach (KeyValuePair<string, List<SimRunway>> a in sims) PutSim(a.Key, a.Value, false);
        }

        // ---- Real runway heights ----
        // Many airports list one height for the whole field, which is wrong by 50 feet or more on a slope or hilltop.
        // The first touchdown on a runway shows its real height, so the next approach there aims at the right spot.
        string heightsFile;
        readonly Dictionary<string, RunwayEnd> byName = new Dictionary<string, RunwayEnd>();
        public void UseHeights(string folder)
        {
            heightsFile = Path.Combine(folder, "runway heights.txt"); linesFile = Path.Combine(folder, "runway positions.txt"); ownFile = Path.Combine(folder, "my runways.txt"); simFile = Path.Combine(folder, "sim runways.txt");
            try
            {
                LoadLines(); LoadOwn(); LoadSim();
                if (File.Exists(heightsFile)) foreach (string line in File.ReadAllLines(heightsFile)) { string[] p = line.Split('|'); RunwayEnd e; double v; if (p.Length > 2 && byName.TryGetValue(p[0] + "|" + p[1], out e) && double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out v)) e.Measured = v; }
                else if (Directory.Exists(Path.Combine(folder, "landings"))) { foreach (string f in Directory.GetFiles(Path.Combine(folder, "landings"), "*.csv")) FromRecording(f); SaveHeights(); }
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        // The first time, look through the landings already recorded.
        void FromRecording(string file)
        {
            string[] l = File.ReadAllLines(file); if (l.Length < 3) return;
            string[] head = l[0].Split(','), names = l[1].Split(','); RunwayEnd e = null;
            foreach (string part in head) { string[] w = part.Trim().Split(' '); if (w.Length == 3 && w[1] == "runway") byName.TryGetValue(w[0] + "|" + w[2], out e); }
            int g = Array.IndexOf(names, "on_ground"), a = Array.IndexOf(names, "altitude"), c = Array.IndexOf(names, "cg_height"), d = Array.IndexOf(names, "miles_to_go"), s = Array.IndexOf(names, "feet_right_of_center");
            if (e == null || g < 0 || a < 0 || c < 0 || d < 0 || s < 0) return;
            for (int i = 2; i < l.Length; i++)
            {
                string[] p = l[i].Split(','); if (p.Length <= Math.Max(a, c) || p[g] != "1") continue;
                Measure(e, double.Parse(p[a], CultureInfo.InvariantCulture) - double.Parse(p[c], CultureInfo.InvariantCulture), double.Parse(p[d], CultureInfo.InvariantCulture), double.Parse(p[s], CultureInfo.InvariantCulture)); return;
            }
        }

        // Only near the aiming point and the center, and only if it's believable. Returns true if it changed something.
        public bool Measure(RunwayEnd e, double ground, double miles, double side)
        {
            double off = ground - e.AimElev;
            if (e.RoughHeight) { if (Math.Abs(off) > 400) return false; e.Measured = Math.Round(ground); return true; }      // an estimated runway: any believable touchdown beats the guess
            if (Math.Abs(miles) > 0.3 || Math.Abs(side) > 100 || Math.Abs(off) < 8 || Math.Abs(off) > 200) return false;
            e.Measured = Math.Round(ground); return true;
        }
        public void SaveHeights()
        {
            if (heightsFile == null) return;
            List<string> all = new List<string>(); foreach (KeyValuePair<string, RunwayEnd> k in byName) if (!double.IsNaN(k.Value.Measured) && k.Value.Airport != "Saved") all.Add(k.Key + "|" + k.Value.Measured.ToString("0", CultureInfo.InvariantCulture));
            try { File.WriteAllLines(heightsFile, all.ToArray()); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        public IEnumerable<RunwayEnd> Near(double lat, double lon)
        {
            int la = (int)Math.Floor(lat), lo = (int)Math.Floor(lon);
            for (int a = -1; a <= 1; a++)
                for (int b = -1; b <= 1; b++)
                {
                    List<RunwayEnd> l;
                    if (grid.TryGetValue(Key(la + a, lo + b), out l))
                        foreach (RunwayEnd e in l) yield return e;
                }
        }
    }

    public class Coach
    {
        Plane plane;
        readonly Runways runways;
        readonly string logDir;
        readonly Tracer trace;
        double pLat = 999, pLon, pAlt, frozen, airborne; bool slept, fixing, helping, ignoring; string setup; double plusSpeed, flapsFast; string heldCue = ""; int heldLevel; double heldAt;
        public RunwayEnd Rw;
        double t, trend, exactSoft = -1, outFor, lastWorst, searchAt, vs, badFor, climbFor, message, speedTarget;
        bool primed, established, goAround, climbing, wasAir, landed;
        readonly double[] on = new double[5], off = new double[5];
        readonly int[] shown = new int[5];
        string messageText = "";
        readonly StringBuilder log = new StringBuilder();
        int rows; double logAt;

        public Coach(Runways r, string dir) { runways = r; logDir = dir; trace = new Tracer(dir == null ? null : Path.Combine(dir, "quirks.txt")); }
        public bool Paused { get { return frozen > 0.7; } }
        public Tracer Trace { get { return trace; } }

        static double Diff(double a, double b) { return ((a - b + 540) % 360 + 360) % 360 - 180; }
        static string N(double v) { return v.ToString("0", CultureInfo.InvariantCulture); }
        static double R(double v, double step) { return Math.Round(v / step) * step; }

        // d = miles left to the touchdown point, side = feet right of the centerline (negative is left)
        static void Place(Flight f, RunwayEnd e, out double d, out double side)
        {
            double h = e.Heading * Math.PI / 180;
            double x = (f.Lon - e.Lon) * 60 * Math.Cos(e.Lat * Math.PI / 180), y = (f.Lat - e.Lat) * 60;
            d = e.Aim / 6076.12 - (x * Math.Sin(h) + y * Math.Cos(h));
            side = (x * Math.Cos(h) - y * Math.Sin(h)) * 6076.12;
        }

        static double Angle(double d, double side) { return Math.Atan2(Math.Abs(side) / 6076.12, Math.Max(d, 0.01)) * 180 / Math.PI; }

        static double Score(Flight f, RunwayEnd e, double range)
        {
            double d, s; Place(f, e, out d, out s);
            double td = Math.Abs(Diff(f.Track, e.Heading)), an = Angle(d, s);
            double h = f.Alt - e.AimElev;
            if (d < 0.3 || d > range || td > (e.RoughLine ? 25 : 35) || an > (e.RoughLine ? 14 : 12) || h < (e.RoughHeight ? -250 : -50) || h > d * 510 + 800) return 1e9;
            return an + td * 0.5 + d * 0.3 + (e.RoughLine ? 3 : 0);                          // a known runway wins over an estimated one next to it
        }

        void Reset()
        {
            SaveLog(landed ? "landed" : "left the approach");
            heldCue = ""; heldLevel = 0; fixing = ignoring = false;
            steps.Clear(); Rw = null; established = goAround = climbing = landed = false; badFor = climbFor = outFor = trend = 0; exactSoft = -1; speedTarget = 0;
            for (int i = 0; i < 5; i++) { on[i] = off[i] = 0; shown[i] = 0; }
        }

        // Amber waits so it doesn't flicker. Red is immediate.
        int Settle(int i, int raw, double dt)
        {
            if (raw > 0) { on[i] += dt; off[i] = 0; } else { off[i] += dt; if (off[i] > 1) on[i] = 0; }
            if (raw == 2) shown[i] = 2;
            else if (raw == 1 && on[i] >= Rules.AmberDelay) shown[i] = 1;
            else if (raw == 1 && shown[i] == 2) shown[i] = 1;
            else if (raw == 0 && off[i] >= 0.3) shown[i] = 0;
            return shown[i];
        }

        // What was furthest outside its limit when the call was made. It doesn't change while the call is up.
        string reason = "";
        string Reason(Flight f, double kt, double sink, double hErr, double side, double hTol, double cTol, string notReady)
        {
            double slow = -kt / Math.Min(plane.GoAroundSlow, plane.Under(f)), fast = kt / plane.GoAroundFast, drop = sink / Rules.MaxSink;
            double height = Rw.RoughHeight ? 0 : Math.Abs(hErr) / hTol / plane.GoAroundOff, line = Rw.RoughLine ? 0 : Math.Abs(side) / cTol / plane.GoAroundOff, most = Math.Max(Math.Max(slow, fast), Math.Max(drop, Math.Max(height, line)));
            if (notReady != null && most < 1.01) return notReady.Contains("gear") ? "Landing gear is up" : "Flaps not set to land";
            if (most == slow || most == fast) return kt < 0 ? "Speed too low" : "Speed too high";
            if (most == drop) return "Dropping too fast";
            if (most == height) return hErr > 0 ? "Too high to land" : "Too low to land";
            return side > 0 ? "Too far right" : "Too far left";
        }

        // The pilot decided to continue. Quiet the go-around call for this approach only. The sliders keep coaching.
        public void IgnoreGoAround()
        {
            ignoring = true; goAround = false; badFor = 0; heldCue = ""; heldLevel = 0;
        }
        // The sim's own runway just replaced the one it's coaching. Early on, start over with the real one. Close in, keep going with what's shown.
        public void Refresh() { if (Rw != null && Rw.Gone && !landed && !goAround && pHeight > 500) { Reset(); searchAt = 0; } }
        double pHeight;
        // Set: coach only this runway. Null: whichever one you line up with.
        Destination goal;
        public Destination Goal
        {
            get { return goal; }
            set { goal = value; if (goal != null && Rw != null && !landed && !goal.Pick(runways.At(goal.Airport)).Contains(Rw)) Reset(); searchAt = 0; }
        }
        // Is this a runway in the list that isn't the chosen one?
        bool KnownHere(Flight f)
        {
            foreach (RunwayEnd e in runways.Near(f.Lat, f.Lon)) { double d, s; Place(f, e, out d, out s); if (Math.Sqrt(d * d + s * s / 6076.12 / 6076.12) < 3) return true; }
            return false;
        }
        public bool Ignoring { get { return ignoring; } }

        // For the log: why it isn't coaching right now.
        public string Why(Flight f)
        {
            string id = f.Title + " / " + f.Model + " / " + f.Category + " | engine " + N(f.EngineType) + ", max weight " + N(f.Gross) + ", weight " + N(f.Weight) + ", flaps " + N(f.Flaps) + ", gear " + (f.GearDown ? "down" : "up")
                + ", autopilot " + (f.Autopilot ? "on" : "off") + ", autothrottle " + (f.Autothrottle ? "on" : "off") + ", set speed " + N(f.SetSpeed) + ", stall speed " + N(f.StallSpeed) + " | ";
            if (Plane.For(f) == null) return id + "plane not recognized";
            if (f.OnGround) return id + "on the ground, " + Plane.For(f).Name + ", landing speed " + N(Plane.For(f).Final(f)) + " (" + Plane.For(f).From(f) + ")";
            RunwayEnd near = null; double bd = 1e9, nd = 0, ns = 0;
            foreach (RunwayEnd e in runways.Near(f.Lat, f.Lon))
            {
                double d, s; Place(f, e, out d, out s);
                double far = Math.Sqrt(d * d + s * s / 6076.12 / 6076.12) + Math.Abs(Diff(f.Track, e.Heading)) / 10;
                if (far < bd) { bd = far; near = e; nd = d; ns = s; }
            }
            if (near == null) return id + "no known runway nearby";
            Plane pl = Plane.For(f);
            id += pl.Name + ", landing speed " + N(pl.Final(f)) + " (" + pl.From(f) + ")";
            return id + ", closest match " + near.Airport + " " + near.Name + (near.RoughLine ? " (estimated position)" : "") + ": " + nd.ToString("0.0", CultureInfo.InvariantCulture) + " miles out, " + N(ns) + " feet to the side, heading off by " + N(Diff(f.Track, near.Heading)) + " (gps track " + N(f.GpsTrack) + ", using " + N(f.Track) + ")"
                + ", height " + N(f.Alt - near.AimElev) + " (path " + N(nd * 318.4) + "), climb " + N(f.Vs) + (Rw != null ? ", coaching" : ", not coaching");
        }

        View Plain(string cue) { View v = new View(); v.Cue = cue; return v; }

        // Low, slow and going down with no known runway for miles: say so, and record it anyway.
        bool unlisted, wrote; double lowFor;
        bool Unlisted(Flight f, bool air, double dt)
        {
            if (!air)
            {
                if (slept) { wrote = false; sinceDown = 0; roll.Clear(); rollAt = 0; rollTrack = 999; ground = f.Alt - f.CgHeight; AddLog(f, 0, 0, 0, 0, 0, 0, "touchdown", true); }
                else if (rows > 0) { sinceDown += dt; Roll(f); AddLog(f, 0, 0, 0, 0, 0, 0, "on the ground", false); }
                if (rows > 0 && (sinceDown > 20 || f.Gs < plane.SlowRoll)) { if (!wrote) { WriteLanding("landed"); if (logDir != null && runways.AddOwn(roll, ground)) { message = 15; messageText = "Runway saved. I can coach you here next time."; } } wrote = true; log.Length = 0; rows = 0; file = ""; unlisted = false; }
                return unlisted;
            }
            if (f.RadioHeight <= 0 || f.RadioHeight > 1500 || vs > 500) { if (rows > 0) { log.Length = 0; rows = 0; file = ""; } unlisted = false; lowFor = 0; return false; }
            AddLog(f, 0, 0, f.RadioHeight, 0, 0, 0, "no runway in the list", false);
            lowFor = f.RadioHeight < 700 && vs < -150 && f.Ias < plane.Final(f) + 30 ? lowFor + dt : Math.Max(0, lowFor - dt);
            if (lowFor > 3 && !unlisted)
            {
                unlisted = true;
                foreach (RunwayEnd e in runways.Near(f.Lat, f.Lon)) { double d, s; Place(f, e, out d, out s); if (Math.Sqrt(d * d + s * s / 6076.12 / 6076.12) < 3) { unlisted = false; lowFor = 0; break; } }
            }
            return unlisted;
        }

        // Notes where the wheels roll, until you slow down or start turning off the runway.
        void Roll(Flight f)
        {
            if (rollAt < 0 || sinceDown < rollAt) return;
            if (sinceDown >= 1 && rollTrack > 900) rollTrack = f.Track;
            if (f.Gs < plane.SlowRoll || rollTrack < 900 && Math.Abs(Diff(f.Track, rollTrack)) > 3) { rollAt = -1; return; }
            rollAt = sinceDown + 0.25; roll.Add(new double[] { f.Lat, f.Lon });
        }

        void Find(Flight f)
        {
            RunwayEnd best = null; double bs = 1e9;
            foreach (RunwayEnd e in goal == null ? runways.Near(f.Lat, f.Lon) : goal.Pick(runways.At(goal.Airport)))
            {
                double s = Score(f, e, plane.Range);
                if (s < bs) { bs = s; best = e; }
            }
            if (best == null || best == Rw) return;
            if (Rw != null && Score(f, Rw, plane.Range) - bs < 3) return;
            Reset(); Rw = best;
        }

        public View Update(Flight f, double dt)
        {
            // Paused, or sitting on the "ready to fly" screen: nothing moves, so nothing counts.
            bool same = f.Lat == pLat && f.Lon == pLon && f.Alt == pAlt;
            frozen = same ? frozen + dt : 0;
            if (frozen > 0.7 && !f.OnGround) return Plain("Paused.");
            // A restarted flight jumps the airplane. Start fresh instead of coaching through it.
            if (pLat < 900)
            {
                double jy = (f.Lat - pLat) * 60, jx = (f.Lon - pLon) * 60 * Math.Cos(f.Lat * Math.PI / 180);
                if (Math.Sqrt(jx * jx + jy * jy) > 0.1 + f.Gs / 3600 * dt * 4 || Math.Abs(f.Alt - pAlt) > 200)
                { Reset(); primed = false; message = 0; airborne = 0; wasAir = !f.OnGround; searchAt = 0; }
            }
            pLat = f.Lat; pLon = f.Lon; pAlt = f.Alt;
            if (same) dt = 0;
            t += dt; f0 = (f.Title ?? "").Replace(",", " ");
            if (!f.OnGround && f.Ias < 30) return Plain("Waiting for the flight to start.");
            if (!primed) { vs = f.Vs; primed = true; }
            vs += (f.Vs - vs) * Math.Min(1, dt / 0.8);
            bool air = !f.OnGround;
            bool touched = wasAir && !air; wasAir = air;
            bool wasFlying = touched && airborne > 20; slept = wasFlying && Rw == null && (goal == null || !KnownHere(f)); airborne = air ? airborne + dt : 0;

            Plane now = Plane.For(f);
            if (now != plane) { if (Rw != null) Reset(); plane = now; }
            if (plane == null) return Plain(Fleet.Water(f) ? "This one lands on water. I only coach runway landings." : "I only coach powered airplanes. This one isn't supported.");
            double decide = plane.Jet && f.InCloud ? 1000 : plane.DecideHeight;       // FAA: steady by 1,000 feet in cloud, 500 in clear air
            if (message > 0) { message -= dt; if (message > 0 && !air) { View m = Plain(messageText); m.Kind = "landed"; return m; } message = 0; }

            double d = 0, side = 0, h = 0;
            if (Rw != null)
            {
                Place(f, Rw, out d, out side); h = f.Alt - f.CgHeight - Rw.AimElev;
                bool rough = Rw.RoughLine, past = d < -Rw.Length / 6076.12 - (rough ? 0.5 : 0.2);
                bool turned = Math.Abs(Diff(f.Track, Rw.Heading)) > 60 && air;
                bool wide = d > 0.5 && Angle(d, side) > (rough ? 40 : 20);
                bool offRunway = air && d < 0.1 && Math.Abs(side) > (rough ? 3000 : 800);
                if (past || turned || wide || offRunway || (climbing && h > 700)) Reset();
            }
            if (air && !goAround && vs < 400 && t >= searchAt && (Rw == null || h > decide))
            {
                searchAt = t + 1; Find(f);
                if (Rw != null) { Place(f, Rw, out d, out side); h = f.Alt - f.CgHeight - Rw.AimElev; }
            }
            if (slept) trace.Single("landed at " + f.Lat.ToString("0.0000", CultureInfo.InvariantCulture) + ", " + f.Lon.ToString("0.0000", CultureInfo.InvariantCulture) + " heading " + N(f.Track) + " without waking up. Runway may be missing from the list");
            if (Rw == null && Unlisted(f, air, dt)) return Plain("This runway isn't in my list, so I can't coach it.");
            if (Rw == null) return Plain(goal != null ? (air ? "Line up with " + goal.Name + " to start coaching." : "Set for " + goal.Name + ". Line up to start coaching.") : air ? "Line up with a runway to start coaching." : "Ready. Coaching starts when you line up to land.");

            if (touched)
            {
                sinceDown = 0; roll.Clear(); rollAt = 0; rollTrack = 999;
                landed = true;
                trace.Touchdown(t, h, side, Math.Abs(vs), Diff(f.Track, Rw.Heading));
                messageText = "Down at " + N(R(Math.Abs(vs), 10)) + " feet/min. " + plane.Touch;
                AddLog(f, d, side, h, 0, 0, 0, "touchdown", true);
                if (logDir != null && runways.Measure(Rw, f.Alt - f.CgHeight, d, side)) runways.SaveHeights();
            }
            if (landed && air && h > 50) landed = false;
            if (landed)
            {
                double before = sinceDown; sinceDown += dt; if (before < 3 && sinceDown >= 3) WriteLanding("landed");
                if (Rw.RoughLine && !air) Roll(f);
                if (f.Gs < plane.SlowRoll) { if (logDir != null) runways.Learn(Rw, roll); SaveLog("landed"); string m = messageText; Reset(); goal = null; message = 15; messageText = m.Split('.')[0] + ". Nice, you're down."; View nd = Plain(messageText); nd.Kind = "landed"; return nd; }
                View lv = Plain(messageText); lv.Kind = "landed"; lv.Left = Name(); if (plane.HasSteps) lv.Short = "Nose up. Stay straight.\nBrake gently."; return lv;
            }

            // ---- Targets ----
            double pathPerMile = Math.Tan(Rules.PathDegrees * Math.PI / 180) * 6076.12;
            double hT = Math.Max(0, d * pathPerMile);
            double low = plane.Final(f);
            double raw = plane.Target(f, d, h);
            if (plane.Smooth) speedTarget = Math.Round(raw);
            else if (speedTarget == 0 || Math.Abs(raw - speedTarget) > 3.5 || raw == low) speedTarget = R(raw, 5);
            double sT = speedTarget;
            double gs = Math.Max(30, f.Gs), onPath = gs * pathPerMile / 60;
            double sink = -vs;
            double need = d > 0.3 ? h / (d / gs * 60) : onPath;
            need = Math.Max(0, Math.Min(Rules.MaxSink, need));

            // ---- How far off ----
            pHeight = h; double hErr = h - hT, hTol = Math.Max(25, plane.PathTolerance * d) + (Rw.RoughHeight ? 50 : 0), sErr = f.Ias - sT;
            double pT = plane.Nose(f, sErr);
            // A runway learned from one landing can point a degree or two off, so it gets a wider band far out.
            double cTol = Rw.Guess ? Math.Max(60, (plane.LineTolerance + 100) * d) : Math.Max(40, plane.LineTolerance * d);
            bool near = d < plane.NearMiles;
            double sBig = Math.Max(raw, sT), sLow = Math.Min(raw, sT);     // the target steps by 5, so give the benefit of the doubt
            if (Math.Abs(hErr) <= hTol) established = true;
            // Joining the path from below while holding height is normal, so it isn't "too low".
            bool joining = !established && hErr < 0 && h > decide;

            // Color follows the slider exactly: marker outside the slot lights it, inside doesn't. No exceptions
            // for "already fixing it". The advice below takes that into account instead.
            int[] lv5 = new int[5];
            double under = plane.Under(f) * (near ? 1 : 2), over = near ? plane.Over(d) : plane.FarTolerance, vTol = plane.SinkTolerance;
            // With steps on, the vertical speed target brings you back to the path in about 20 seconds, so it and the steps agree.
            if (plane.HasSteps || Rw.RoughHeight) need = Math.Max(0, Math.Min(Rules.MaxSink, onPath + Steps.Correction(h - hT, hTol)));
            if (joining) need = 0;
            double[] at = new double[5];
            at[0] = sErr > 0 ? Math.Max(0, f.Ias - sBig) / over : -Math.Max(0, sLow - f.Ias) / under;
            at[1] = hErr / hTol;
            at[2] = (need - sink) / vTol;
            at[3] = plane.NoseKnown ? (f.PitchUp - pT) / plane.NoseTolerance : 0;                       // wide on purpose until tuned from real landings
            at[4] = Rw.RoughLine ? 0 : side / cTol;
            for (int i = 0; i < 5; i++) lv5[i] = Math.Abs(at[i]) > 1 ? 1 : 0;
            if (f.Stall || f.Ias < plane.Floor(f)) { lv5[0] = 2; at[0] = Math.Min(at[0], -1.2); }
            if (sink > Rules.MaxSink && h < 1000) { lv5[2] = 2; at[2] = Math.Min(at[2], -1.6); }
            double limit = plane.FlapLimit(f);
            flapsFast = f.Ias > limit ? limit : 0;
            if (flapsFast > 0) { lv5[0] = 2; at[0] = Math.Max(at[0], 1.2); }
            // Dropping slowly while below the path, or quickly while above it, is the way back.
            helping = !joining && (sink < need ? hErr < 0 : hErr > hTol * 0.3);

            // ---- Last few seconds ----
            // On an estimated height, the plane's own height above the ground decides when to look outside.
            double close = Rw.RoughHeight && f.RadioHeight > 0 ? (h < 300 ? f.RadioHeight - f.CgHeight : Math.Max(h, 101)) : h;
            if (close < 50 && !climbing) goAround = false;        // too late to be reading a box
            if (close < Rules.EyesOutHeight && !goAround)
            {
                AddLog(f, d, side, h, hT, sT, need, "eyes outside", false);
                View e = Plain(close > plane.FlareHeight ? plane.Look : plane.Flare);
                if (f.Stall && close > plane.FlareHeight) { e.Cue = "Slow! Nose down, throttle up."; e.Level = 2; }
                e.Kind = e.Level > 0 ? "message" : "eyes"; e.Left = Name(); if (plane.HasSteps) e.Short = close > plane.FlareHeight ? (f.Ias > plane.Final(f) + 5 ? "Look down the runway" : "Hold throttle.\nLook down the runway.") : "Throttle to zero.\nNose up slowly."; return e;
            }

            // ---- Go around ----
            // How bad it is: 1 or more means go-around territory. While it's shrinking, you still have time.
            // Whole knots, like the box shows: 60 against a target of 65 is still inside "5 under".
            double kt = Math.Round(f.Ias) - sT;
            // An estimated height or runway line never calls a go-around.
            double heightOff = Rw.RoughHeight ? 0 : Math.Abs(hErr) / hTol, lineOff = Rw.RoughLine ? 0 : Math.Abs(side) / cTol;
            double worst = Math.Max(Math.Max((kt - 0.5) / plane.GoAroundFast, -(kt + 0.5) / Math.Min(plane.GoAroundSlow, plane.Under(f))),
                Math.Max(sink / Rules.MaxSink, Math.Max(heightOff, lineOff) / plane.GoAroundOff));
            string notReady = plane.NotReady(f, h);
            if (notReady != null) worst = Math.Max(worst, 1.01);
            double gate = Math.Max(plane.GoAroundHeight, plane.Jet ? decide : 0);
            // The trend uses the exact speed. Whole knots would jump.
            double exact = notReady != null ? worst : Math.Max(Math.Max((f.Ias - sT) / plane.GoAroundFast, (sT - f.Ias) / Math.Min(plane.GoAroundSlow, plane.Under(f))), Math.Max(sink / Rules.MaxSink, Math.Max(heightOff, lineOff) / plane.GoAroundOff));
            if (exactSoft < 0 || Math.Abs(exact - exactSoft) > 1) exactSoft = lastWorst = exact;
            exactSoft += (exact - exactSoft) * Math.Min(1, dt / 0.5);
            double change = dt > 0 ? Math.Max(-1, Math.Min(1, (exactSoft - lastWorst) / dt)) : 0; lastWorst = exactSoft;
            trend += (change - trend) * Math.Min(1, dt / 0.7);
            // Getting better buys time. Lower down it only stops the clock, and only for a small error that's clearly closing.
            bool early = h > (plane.Jet ? gate : plane.LastChance), improving = early ? trend < -0.04 : !plane.Jet && worst < 1.5 && trend < -0.1;
            outFor = h >= gate || close < 50 || worst < 1 ? 0 : outFor + dt;
            if (outFor == 0) badFor = 0;
            else if (improving && (plane.Jet || worst > 1.5 || outFor < 8)) badFor = early ? Math.Max(0, badFor - dt) : badFor;
            else badFor += dt * (worst > 1.5 || f.Stall ? 3 : plane.Jet ? 1 : 0.6);                      // small error: about 5 seconds. Big one: about 1
            if (badFor >= Rules.GoAroundDelay && !ignoring && !goAround) { goAround = true; reason = Reason(f, kt, sink, hErr, side, hTol, cTol, notReady); }
            // Climbing away counts as going around. Climbing back up to the path doesn't.
            climbFor = (vs > 400 && h < 1000 && d < 2 && (goAround || hErr > hTol)) ? climbFor + dt : 0;
            if (climbFor > 3) { goAround = true; climbing = true; }

            View v = new View();
            v.Kind = climbing ? "climb" : goAround ? "goaround" : "sliders";
            v.Left = Name(); v.Right = Math.Max(0, d).ToString("0.0", CultureInfo.InvariantCulture) + " mi";
            int[] now5 = (int[])lv5.Clone();                 // colors follow the marker instantly. The steps and messages use the steadier version
            for (int i = 0; i < 5; i++) lv5[i] = Settle(i, lv5[i], dt);
            if (goAround) for (int i = 0; i < 5; i++) if (i != 3 && lv5[i] == 1 && !climbing) lv5[i] = 2;
            if (climbing) for (int i = 1; i < 5; i++) lv5[i] = 0;

            setup = notReady; plusSpeed = sErr;
            v.Cue = Cue(f, lv5, d, side, sErr, hErr, sink, need, gs, onPath, joining, out v.Level);
            if (goAround || climbing) steps.Clear();
            else if (plane.HasSteps)
            {
                double off = raw == low ? f.Ias - raw : sErr > 0 ? Math.Max(0, f.Ias - sBig) : -Math.Max(0, sLow - f.Ias);
                steps.Update(dt, gs, off, sErr > 0 ? sErr / over : sErr / under, joining ? 0 : at[1], sink - need, f.Throttle, f.PitchUp, Rw.RoughLine ? 0 : side, Rw.RoughLine ? 0 : Diff(f.Track, Rw.Heading), cTol, f.Stall || lv5[0] > 1 && sErr < 0, f.Autopilot, lv5[0] + lv5[1] + lv5[2] > 0, lv5[4] > 0, lv5[2] > 1);
                v.Steps = steps;
            }
            if (plane.HasSteps) v.Steps = steps; steps.NoLine = Rw.RoughLine;
            v.Short = climbing ? (plane.HasSteps ? v.Cue : null) : goAround ? reason : null;
            if (climbing) { v.Right = "Going around"; }
            else
            {
                v.Tiles.Add(new Tile("Nose", Deg(f.PitchUp), plane.NoseKnown ? Deg(pT) : "", now5[3], plane.NoseKnown ? at[3] : f.PitchUp / 4));
                v.Tiles.Add(new Tile("Vert speed", Signed(R(-sink, 10)), Signed(R(-need, 10)), now5[2], at[2]));
                v.Tiles.Add(new Tile("Height", N(R(h, 10)), (Rw.RoughHeight ? "~" : "") + N(R(hT, 10)), now5[1], at[1]));
                v.Tiles.Add(new Tile("Speed", N(f.Ias), (plane.Estimated(f) ? "~" : "") + N(sT), now5[0], at[0]));
                v.Tiles.Add(Rw.RoughLine ? new Tile("Runway line", "", "", 0, 0) : new Tile("Runway line", Side(side), "0", now5[4], at[4]));
            }
            // Give each message time to be read, unless something more urgent comes up.
            if (v.Cue != heldCue)
            {
                if (v.Kind == "sliders" && v.Level <= heldLevel && t - heldAt < (heldLevel == 0 ? 4 : 1.5) && heldCue != "") { v.Cue = heldCue; v.Level = heldLevel; }
                else { heldCue = v.Cue; heldLevel = v.Level; heldAt = t; }
            }
            bool settled = v.Level == 0 && !joining && Math.Abs(sErr) < 6 && Math.Abs(sink - onPath) < 150 && Math.Abs(hErr) < hTol;
            trace.Step(t, dt, f, v, h, settled, plane.Floor(f) + 3);
            AddLog(f, d, side, h, hT, sT, need, (ignoring ? "(go-around ignored) " : "") + v.Cue, false);
            return v;
        }

        string Name() { return Rw == null ? "unlisted airport" : Rw.Airport + " runway " + Rw.Name; }
        static string Side(double s) { double a = R(Math.Abs(s), 10); return a == 0 ? "0" : N(a) + (s < 0 ? " L" : " R"); }
        static string Signed(double v) { return v == 0 ? "0" : (v > 0 ? "+" : "-") + N(Math.Abs(v)); }
        static string Deg(double p) { return Signed(Math.Round(p)) + "°"; }

        const string Columns = "seconds,miles_to_go,height,height_target,speed,speed_target,ground_speed,descent,descent_target,nose_up,feet_right_of_center,flaps,on_ground,lat,lon,altitude,raw_vertical_speed,track,cg_height,stall,weight,flap_notch,gear_down,autopilot,autothrottle,set_speed,throttle,n1,sim_stall_speed,radio_height,in_cloud,spoilers_armed,lights_speed_height_vert_nose_line,throttle_nose_turn,message";

        public void Finish() { Reset(); }

        // One instruction at a time, most urgent first.
        string Cue(Flight f, int[] lv, double d, double side, double sErr, double hErr, double sink, double need, double gs, double onPath, bool joining, out int level)
        {
            level = 2;
            if (climbing) { level = 0; return f.Ias < plane.ClimbSpeed ? "Lower the nose a little and build speed." : plane.ClimbText; }
            bool isLow = lv[1] > 0 && hErr < 0 && !joining, isHigh = lv[1] > 0 && hErr > 0, fast = lv[0] > 0 && sErr > 0, slow = lv[0] > 0 && !fast;
            if (f.Stall || (lv[0] == 2 && slow))
                return goAround ? "Go around. Full throttle, nose low until you speed up." : isHigh ? "Slow! Lower the nose." : plane.Jet && !f.Stall ? "Slow! Throttle up now." : "Slow! Nose down, throttle up.";
            if (goAround) return plane is Cessna172 && f.Flaps > 22 ? "Go around. Full throttle, flaps to 20, then climb." : plane.GoText;      // Cessna handbook, balked landing
            if (flapsFast > 0) return "Too fast for these flaps. Slow down below " + N(flapsFast) + ".";
            if (setup != null) { level = Rw != null && setup.StartsWith("Landing gear") ? 2 : 1; return setup; }
            if (lv[2] == 2) return fast ? "Dropping too fast. Raise the nose gently." : "Dropping too fast. Throttle up, nose up slightly.";
            level = 1;
            // The machine is flying: say what's off and where to look, not which control to move.
            if (f.Autothrottle && (slow || fast) && !isLow && !isHigh) return (slow ? "You're slow" : "You're fast") + ". Check the speed set for the autothrottle.";
            if (f.Autopilot && (isLow || isHigh)) return "You're " + (isLow ? "low" : "high") + ". Take over if the autopilot isn't fixing it.";
            if (f.Autopilot && lv[4] > 0) return "You're " + (side < 0 ? "left" : "right") + " of the runway. Take over if the autopilot isn't fixing it.";
            if (slow && plane.Jet) return "You're slow. Throttle up now, jets take time to respond.";
            if (isLow && plane.Jet && !fast) return (fixing = sink < onPath - (fixing ? 20 : 150)) ? "You're low, but fixing it. Hold this." : "You're low. Throttle up and nose up together.";
            if (slow) return "You're a little slow. Lower the nose slightly.";
            if (isLow && fast) return "You're fast and low. Raise the nose gently.";
            if (isHigh && fast) return "You're high and fast. Throttle down.";
            if (isLow) return (fixing = sink < onPath - (fixing ? 20 : 100)) ? "You're low, but fixing it. Hold this." : "You're low. Throttle up, nose up slightly.";
            if (isHigh) return (fixing = sink > onPath + (fixing ? 20 : 100)) ? "You're high, but fixing it. Hold this." : "You're high. Throttle down, nose down slightly.";
            if (fast) return "You're fast. Throttle down a little and hold your path.";
            if (lv[4] > 0)
            {
                string where = side < 0 ? "left" : "right", turn = side < 0 ? "right" : "left";
                double rate = gs * 101.27 * Math.Sin(Diff(f.Track, Rw.Heading) * Math.PI / 180) * (side < 0 ? 1 : -1);
                bool closing = rate > 0 && Math.Abs(side) / rate < d / gs * 60 * 0.7;
                return closing ? "You're " + where + " of the runway, but closing in. Hold this." : "You're " + where + " of the runway. Turn " + turn + " slightly.";
            }
            if (joining) { level = lv[2] > 0 ? 1 : 0; return lv[2] > 0 ? "Too early to go down. Level off and hold this height." : "Hold this height until you meet the path down."; }
            if (lv[2] > 0 && helping) { level = 0; return "Hold this. You're getting back to the path."; }
            if (lv[2] > 0) return sink > need ? "Dropping a bit fast. Throttle up a little." : "Start down. Throttle down a little.";
            if (lv[3] > 0) return f.PitchUp > plane.Nose(f, plusSpeed) ? "Nose is high. Check your speed." : "Nose is low. Check your speed.";
            level = 0;
            return "On target. Hold this.";
        }

        void AddLog(Flight f, double d, double side, double h, double hT, double sT, double need, string cue, bool force)
        {
            if (logDir == null || (!force && t < logAt)) return;
            logAt = t + 0.25; rows++;
            if (log.Length > 4000000) return;
            log.AppendLine(string.Join(",", new string[] {
                t.ToString("0.00", CultureInfo.InvariantCulture), d.ToString("0.000", CultureInfo.InvariantCulture), N(h), N(hT), N(f.Ias), N(sT), N(f.Gs), N(-vs), N(need),
                f.PitchUp.ToString("0.0", CultureInfo.InvariantCulture), N(side), N(f.Flaps), f.OnGround ? "1" : "0", f.Lat.ToString("0.000000", CultureInfo.InvariantCulture), f.Lon.ToString("0.000000", CultureInfo.InvariantCulture),
                f.Alt.ToString("0.0", CultureInfo.InvariantCulture), f.Vs.ToString("0", CultureInfo.InvariantCulture), f.Track.ToString("0.0", CultureInfo.InvariantCulture), f.CgHeight.ToString("0.0", CultureInfo.InvariantCulture), f.Stall ? "1" : "0",
                N(f.Weight), f.FlapNotch.ToString("0", CultureInfo.InvariantCulture), f.GearDown ? "1" : "0", f.Autopilot ? "1" : "0", f.Autothrottle ? "1" : "0", N(f.SetSpeed),
                f.Throttle.ToString("0.0", CultureInfo.InvariantCulture), f.N1.ToString("0.0", CultureInfo.InvariantCulture), f.StallSpeed.ToString("0.0", CultureInfo.InvariantCulture), N(f.RadioHeight), f.InCloud ? "1" : "0", f.SpoilersArmed ? "1" : "0",
                string.Join(" ", new string[] { shown[0].ToString(), shown[1].ToString(), shown[2].ToString(), shown[3].ToString(), shown[4].ToString() }), plane != null && plane.HasSteps ? steps.Throttle + " " + steps.Nose + " " + steps.Turn : "", "\"" + cue + "\"" }));
        }

        string f0 = "";
        readonly Steps steps = new Steps();
        // Written a few seconds after touchdown, and again, complete, when the approach is over.
        string file = ""; double sinceDown, rollAt, rollTrack = 999, ground; readonly List<double[]> roll = new List<double[]>();
        void WriteLanding(string how)
        {
            if (logDir == null || rows <= 40) return;
            try
            {
                Directory.CreateDirectory(logDir);
                if (file == "")
                {
                    string stem = DateTime.Now.ToString("yyyy-MM-dd_HHmmss") + "_" + (Rw == null ? "unlisted" : Rw.Airport + "_" + Rw.Name).Replace('/', '-'); file = stem + ".csv";
                    for (int i = 2; File.Exists(Path.Combine(logDir, file)); i++) file = stem + "_" + i + ".csv";
                }
                File.WriteAllText(Path.Combine(logDir, file), "# " + (plane == null ? "" : plane.Name + ", ") + f0 + ", " + Name() + ", " + how + "\r\n" + Columns + "\r\n" + log);
            }
            catch (Exception) { }
        }
        void SaveLog(string how)
        {
            if (Rw != null)
            {
                WriteLanding(how);
                trace.Finish((plane == null ? "" : plane.Name + ", ") + Name(), how, file, plane == null || !plane.NoseKnown ? (Func<double, double>)null : plane.NoseSteady);
            }
            log.Length = 0; rows = 0; file = "";
        }
    }
}
