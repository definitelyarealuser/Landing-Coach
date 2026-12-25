// The coaching rules. No window code and no sim code in here, so the rules can be tested alone.
// Sources:
//   AFH  = FAA Airplane Flying Handbook (FAA-H-8083-3C), chapter 9
//   POH  = Cessna 172S pilot handbook figures. Check these against your own copy.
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
        public const double PatternSpeed = 90;      // 4 miles out
        public const double SpeedOver = 10;         // AFH: +10 knots
        public const double SpeedUnder = 5;         // AFH: -5 knots
        public const double PathDegrees = 3.0;      // AFH: about a 3 degree path
        public const double MaxSink = 1000;         // AC: no more than 1,000 feet per minute
        public const double DecideHeight = 500;     // AFH: aim to be steady by 500 feet in clear weather
        public const double GoAroundHeight = 300;   // AFH: in the pattern, go around if not steady below 300 feet
        public const double LastChance = 200;       // below this, "getting better" no longer buys time
        public const double GoAroundFast = 15;      // knots over target
        public const double GoAroundSlow = 10;      // knots under target
        public const double GoAroundOff = 3;        // times the allowed height or runway line error
        public const double EyesOutHeight = 100;    // numbers disappear below this
        public const double AimPoint = 1000;        // feet past the start of the runway
        public const double AmberDelay = 2.0;       // seconds off target before a tile turns amber
        public const double GoAroundDelay = 3.0;    // seconds badly off before the go-around call
    }

    public class Flight
    {
        public double Lat, Lon, Alt, Ias, Gs, Vs, PitchUp, Track, Flaps, CgHeight, EngineType, Gross;
        public bool OnGround, Stall;
        public string Title = "";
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
    }

    public class RunwayEnd
    {
        public string Airport, Name;
        public double Lat, Lon, Elev, FarElev, Heading, Length;   // Lat/Lon is where landing may begin
        public double Aim { get { return Math.Min(Rules.AimPoint, Length / 4); } }
        public double AimElev { get { return Elev + (FarElev - Elev) * Aim / Length; } }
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
                if (p.Length < 12) continue;
                double[] n = new double[9];
                for (int i = 0; i < 9; i++) n[i] = double.Parse(p[i + 3], CultureInfo.InvariantCulture);
                r.Add(p[0], p[1], n[0], n[1], n[2], n[3], n[4], n[5], n[6], n[8]);
                r.Add(p[0], p[2], n[2], n[3], n[0], n[1], n[5], n[4], n[7], n[8]);
            }
            return r;
        }

        void Add(string ap, string name, double la, double lo, double la2, double lo2, double el, double el2, double disp, double len)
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
            l.Add(e); Count++;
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
        readonly Runways runways;
        readonly string logDir;
        readonly Tracer trace;
        double pLat = 999, pLon, pAlt, frozen, airborne; bool slept, fixing; string heldCue = ""; int heldLevel; double heldAt;
        public RunwayEnd Rw;
        double t, trend, lastWorst, searchAt, vs, badFor, climbFor, message, speedTarget;
        bool primed, established, goAround, climbing, wasAir, landed;
        readonly double[] on = new double[5], off = new double[5];
        readonly int[] shown = new int[5];
        string messageText = "";
        readonly StringBuilder log = new StringBuilder();
        int rows; double logAt;

        public Coach(Runways r, string dir) { runways = r; logDir = dir; trace = new Tracer(dir == null ? null : Path.Combine(dir, "quirks.txt")); }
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

        static double Score(Flight f, RunwayEnd e)
        {
            double d, s; Place(f, e, out d, out s);
            double td = Math.Abs(Diff(f.Track, e.Heading)), an = Angle(d, s);
            double h = f.Alt - e.AimElev;
            if (d < 0.3 || d > 8 || td > 35 || an > 12 || h < -50 || h > d * 510 + 800) return 1e9;
            return an + td * 0.5 + d * 0.3;
        }

        static bool IsCessna(Flight f)
        {
            string s = (f.Title ?? "").ToLowerInvariant();
            if (s.Contains("172") || s.Contains("skyhawk")) return true;
            return f.EngineType == 0 && f.Gross > 2200 && f.Gross < 2700;
        }

        void Reset()
        {
            SaveLog(landed ? "landed" : "left the approach");
            heldCue = ""; heldLevel = 0; fixing = false;
            Rw = null; established = goAround = climbing = landed = false; badFor = climbFor = 0; speedTarget = 0;
            for (int i = 0; i < 5; i++) { on[i] = off[i] = 0; shown[i] = 0; }
        }

        // Amber waits so it doesn't flicker. Red is immediate.
        int Settle(int i, int raw, double dt)
        {
            if (raw > 0) { on[i] += dt; off[i] = 0; } else { off[i] += dt; if (off[i] > 1) on[i] = 0; }
            if (raw == 2) shown[i] = 2;
            else if (raw == 1 && on[i] >= Rules.AmberDelay) shown[i] = 1;
            else if (raw == 1 && shown[i] == 2) shown[i] = 1;
            else if (raw == 0 && off[i] >= 1.5) shown[i] = 0;
            return shown[i];
        }

        View Plain(string cue) { View v = new View(); v.Cue = cue; return v; }

        void Find(Flight f)
        {
            RunwayEnd best = null; double bs = 1e9;
            foreach (RunwayEnd e in runways.Near(f.Lat, f.Lon))
            {
                double s = Score(f, e);
                if (s < bs) { bs = s; best = e; }
            }
            if (best == null || best == Rw) return;
            if (Rw != null && Score(f, Rw) - bs < 3) return;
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
            t += dt;
            if (!f.OnGround && f.Ias < 30) return Plain("Waiting for the flight to start.");
            if (!primed) { vs = f.Vs; primed = true; }
            vs += (f.Vs - vs) * Math.Min(1, dt / 0.8);
            bool air = !f.OnGround;
            bool touched = wasAir && !air; wasAir = air;
            slept = touched && Rw == null && airborne > 20; airborne = air ? airborne + dt : 0;

            if (!IsCessna(f)) { if (Rw != null) Reset(); return Plain("This version only coaches the Cessna 172."); }
            if (message > 0) { message -= dt; if (message > 0 && !air) { View m = Plain(messageText); m.Kind = "landed"; return m; } message = 0; }

            double d = 0, side = 0, h = 0;
            if (Rw != null)
            {
                Place(f, Rw, out d, out side); h = f.Alt - f.CgHeight - Rw.AimElev;
                bool past = d < -Rw.Length / 6076.12 - 0.2;
                bool turned = Math.Abs(Diff(f.Track, Rw.Heading)) > 60 && air;
                bool wide = d > 0.5 && Angle(d, side) > 20;
                bool offRunway = air && d < 0.1 && Math.Abs(side) > 800;
                if (past || turned || wide || offRunway || (climbing && h > 700)) Reset();
            }
            if (air && !goAround && vs < 400 && t >= searchAt && (Rw == null || h > Rules.DecideHeight))
            {
                searchAt = t + 1; Find(f);
                if (Rw != null) { Place(f, Rw, out d, out side); h = f.Alt - f.CgHeight - Rw.AimElev; }
            }
            if (slept) trace.Single("landed at " + f.Lat.ToString("0.0000", CultureInfo.InvariantCulture) + ", " + f.Lon.ToString("0.0000", CultureInfo.InvariantCulture) + " heading " + N(f.Track) + " without waking up. Runway may be missing from the list");
            if (Rw == null) return Plain(air ? "Line up with a runway to start coaching." : "Ready. Coaching starts when you line up to land.");

            if (touched)
            {
                landed = true;
                trace.Touchdown(t, h, side, Math.Abs(vs), Diff(f.Track, Rw.Heading));
                messageText = "Down at " + N(R(Math.Abs(vs), 10)) + " feet/min. Hold the nose up, stay centered, brake gently.";
                AddLog(f, d, side, h, 0, 0, 0, "touchdown", true);
            }
            if (landed && air && h > 50) landed = false;
            if (landed)
            {
                if (f.Gs < 25) { SaveLog("landed"); string m = messageText; Reset(); message = 15; messageText = m.Split('.')[0] + ". Nice, you're down."; View nd = Plain(messageText); nd.Kind = "landed"; return nd; }
                View lv = Plain(messageText); lv.Kind = "landed"; lv.Left = Name(); return lv;
            }

            // ---- Targets ----
            double pathPerMile = Math.Tan(Rules.PathDegrees * Math.PI / 180) * 6076.12;
            double hT = Math.Max(0, d * pathPerMile);
            double low = f.Flaps < 5 ? Rules.FlapsUpSpeed : Rules.FinalSpeed;
            double raw = Math.Max(low, Math.Min(Rules.PatternSpeed, 65 + (d - 1.5) * 10));
            if (speedTarget == 0 || Math.Abs(raw - speedTarget) > 3.5 || raw == low) speedTarget = R(raw, 5);
            double sT = speedTarget;
            double gs = Math.Max(30, f.Gs), onPath = gs * pathPerMile / 60;
            double sink = -vs;
            double need = d > 0.3 ? h / (d / gs * 60) : onPath;
            need = Math.Max(0, Math.Min(Rules.MaxSink, need));
            double pT = PitchTarget(f.Flaps);

            // ---- How far off ----
            double hErr = h - hT, hTol = Math.Max(25, 37 * d), sErr = f.Ias - sT;
            double cTol = Math.Max(40, 55 * d);
            bool near = d < 3;
            double k0 = shown[0] > 0 ? 0.8 : 1, k1 = shown[1] > 0 ? 0.8 : 1, k2 = shown[2] > 0 ? 0.8 : 1, k4 = shown[4] > 0 ? 0.8 : 1;   // once lit, must be clearly fixed to go out
            double sBig = Math.Max(raw, sT), sLow = Math.Min(raw, sT);     // the target steps by 5, so give the benefit of the doubt
            if (Math.Abs(hErr) <= hTol) established = true;
            // Joining the path from below while holding height is normal, so it isn't "too low".
            bool joining = !established && hErr < 0 && h > Rules.DecideHeight;

            int[] lv5 = new int[5];
            double under = near ? Rules.SpeedUnder : 10, over = near ? Rules.SpeedOver : 15, vTol = 250;
            if (f.Stall || f.Ias < low - Rules.SpeedUnder) lv5[0] = 2; else if (f.Ias < sLow - under * k0 || f.Ias > sBig + over * k0) lv5[0] = 1;
            if (!joining && Math.Abs(hErr) > hTol * k1) lv5[1] = 1;
            if (joining) { need = 0; vTol = 200; if (sink > 200) lv5[2] = 1; }
            else { if (lv5[1] > 0) vTol = 120; double tooFast = sink - need;
                // Dropping slowly while below the path, or quickly while above it, is the fix. Don't nag about it.
                bool helping = tooFast < 0 ? hErr < 0 : hErr > hTol * 0.3;
                if (Math.Abs(tooFast) > vTol * k2 && !helping) lv5[2] = 1; }
            if (sink > Rules.MaxSink && h < 1000) lv5[2] = 2;
            if (Math.Abs(f.PitchUp - pT) > 7) lv5[3] = 1;      // wide on purpose until tuned from real landings
            if (Math.Abs(side) > cTol * k4) lv5[4] = 1;

            // ---- Last few seconds ----
            if (h < 50 && !climbing) goAround = false;        // too late to be reading a box
            if (h < Rules.EyesOutHeight && !goAround)
            {
                AddLog(f, d, side, h, hT, sT, need, "eyes outside", false);
                View e = Plain(h > 20 ? "Eyes outside. Look at the far end of the runway." : "Power to idle. Raise the nose slowly and hold it off.");
                if (f.Stall && h > 20) { e.Cue = "Slow! Lower the nose and add power."; e.Level = 2; }
                e.Kind = e.Level > 0 ? "message" : "eyes"; e.Left = Name(); return e;
            }

            // ---- Go around ----
            // How bad it is: 1 or more means go-around territory. While it's shrinking, you still have time.
            double worst = Math.Max(Math.Max(sErr / Rules.GoAroundFast, -sErr / Rules.GoAroundSlow),
                Math.Max(sink / Rules.MaxSink, Math.Max(Math.Abs(hErr) / hTol, Math.Abs(side) / cTol) / Rules.GoAroundOff));
            double change = dt > 0 ? Math.Max(-1, Math.Min(1, (worst - lastWorst) / dt)) : 0; lastWorst = worst;
            trend += (change - trend) * Math.Min(1, dt / 0.7);
            bool improving = trend < -0.04 && h > Rules.LastChance;
            if (h >= Rules.GoAroundHeight || h < 50 || worst < 1) badFor = 0;
            else badFor = improving ? Math.Max(0, badFor - dt) : badFor + dt * (worst > 1.5 ? 3 : 1);    // really bad gets called sooner
            if (badFor >= Rules.GoAroundDelay) goAround = true;
            // Climbing away counts as going around. Climbing back up to the path doesn't.
            climbFor = (vs > 400 && h < 1000 && d < 2 && (goAround || hErr > hTol)) ? climbFor + dt : 0;
            if (climbFor > 3) { goAround = true; climbing = true; }

            View v = new View();
            v.Kind = climbing ? "climb" : goAround ? "goaround" : "sliders";
            v.Left = Name(); v.Right = Math.Max(0, d).ToString("0.0", CultureInfo.InvariantCulture) + " mi";
            for (int i = 0; i < 5; i++) lv5[i] = Settle(i, lv5[i], dt);
            if (goAround) for (int i = 0; i < 5; i++) if (i != 3 && lv5[i] == 1 && !climbing) lv5[i] = 2;
            if (climbing) for (int i = 1; i < 5; i++) lv5[i] = 0;

            v.Cue = Cue(f, lv5, d, side, sErr, hErr, sink, need, gs, onPath, joining, out v.Level);
            if (climbing) { v.Right = "Going around"; }
            else
            {
                double drop = (need - sink) / vTol;
                if (lv5[2] == 2) drop = Math.Min(drop, -1.6);       // over the limit always shows below the slot
                v.Tiles.Add(new Tile("Nose", Deg(f.PitchUp), Deg(pT), lv5[3], (f.PitchUp - pT) / 7));
                v.Tiles.Add(new Tile("Speed", N(f.Ias), N(sT), lv5[0], sErr / (sErr > 0 ? over : under)));
                v.Tiles.Add(new Tile("Height", N(R(h, 10)), N(R(hT, 10)), lv5[1], hErr / hTol));
                v.Tiles.Add(new Tile("Vert speed", Signed(R(-sink, 10)), Signed(R(-need, 10)), lv5[2], drop));
                v.Tiles.Add(new Tile("Runway line", Side(side), "0", lv5[4], side / cTol));
            }
            // Give each message time to be read, unless something more urgent comes up.
            if (v.Cue != heldCue)
            {
                if (v.Kind == "sliders" && v.Level <= heldLevel && t - heldAt < 1.5 && heldCue != "") { v.Cue = heldCue; v.Level = heldLevel; }
                else { heldCue = v.Cue; heldLevel = v.Level; heldAt = t; }
            }
            bool settled = v.Level == 0 && !joining && Math.Abs(sErr) < 6 && Math.Abs(sink - onPath) < 150 && Math.Abs(hErr) < hTol;
            trace.Step(t, dt, f, v, h, settled);
            AddLog(f, d, side, h, hT, sT, need, v.Cue, false);
            return v;
        }

        string Name() { return Rw.Airport + " runway " + Rw.Name; }
        static string Side(double s) { double a = R(Math.Abs(s), 10); return a == 0 ? "0" : N(a) + (s < 0 ? " L" : " R"); }
        static string Signed(double v) { return v == 0 ? "0" : (v > 0 ? "+" : "-") + N(Math.Abs(v)); }
        static string Deg(double p) { return Signed(Math.Round(p)) + "°"; }

        // Starting estimates. The saved landing files are for tuning these.
        static double PitchTarget(double flaps)
        {
            // Measured in steady descents in the MSFS 2024 172: +1.4 with flaps 10, -0.3 with flaps 20. The ends are estimates.
            return Math.Max(-1.5, 3 - flaps * 0.15);
        }

        const string Columns = "seconds,miles_to_go,height,height_target,speed,speed_target,ground_speed,descent,descent_target,nose_up,feet_right_of_center,flaps,on_ground,lat,lon,altitude,raw_vertical_speed,track,cg_height,stall,lights_speed_height_vert_nose_line,message";

        public void Finish() { Reset(); }

        // One instruction at a time, most urgent first.
        string Cue(Flight f, int[] lv, double d, double side, double sErr, double hErr, double sink, double need, double gs, double onPath, bool joining, out int level)
        {
            level = 2;
            if (climbing) { level = 0; return f.Ias < 60 ? "Lower the nose a little and build speed." : "Good climb. Raise the flaps one step at a time."; }
            bool isLow = lv[1] > 0 && hErr < 0, isHigh = lv[1] > 0 && hErr > 0, fast = lv[0] > 0 && sErr > 0, slow = lv[0] > 0 && !fast;
            if (f.Stall || (lv[0] == 2 && slow))
                return goAround ? "Go around. Full power, nose low until you speed up." : isHigh ? "Slow! Lower the nose." : "Slow! Lower the nose and add power.";
            if (goAround) return "Go around. Full power, then climb.";
            if (lv[2] == 2) return fast ? "Dropping too fast. Raise the nose gently." : "Dropping too fast. Add power and raise the nose slightly.";
            level = 1;
            if (slow) return "You're a little slow. Lower the nose slightly.";
            if (isLow && fast) return "You're fast and low. Raise the nose gently.";
            if (isHigh && fast) return "You're high and fast. Reduce power.";
            if (isLow) return (fixing = sink < onPath - (fixing ? 20 : 100)) ? "You're low, but fixing it. Hold this." : "You're low. Add power and raise the nose slightly.";
            if (isHigh) return (fixing = sink > onPath + (fixing ? 20 : 100)) ? "You're high, but fixing it. Hold this." : "You're high. Reduce power and lower the nose slightly.";
            if (fast) return "You're fast. Reduce power a little and hold your path.";
            if (lv[4] > 0)
            {
                string where = side < 0 ? "left" : "right", turn = side < 0 ? "right" : "left";
                double rate = gs * 101.27 * Math.Sin(Diff(f.Track, Rw.Heading) * Math.PI / 180) * (side < 0 ? 1 : -1);
                bool closing = rate > 0 && Math.Abs(side) / rate < d / gs * 60 * 0.7;
                return closing ? "You're " + where + " of the runway, but closing in. Hold this." : "You're " + where + " of the runway. Turn " + turn + " slightly.";
            }
            if (joining) { level = lv[2] > 0 ? 1 : 0; return lv[2] > 0 ? "Too early to go down. Level off and hold this height." : "Hold this height until you meet the path down."; }
            if (lv[2] > 0) return sink > need ? "Dropping a bit fast. Add a little power." : "Start down. Reduce power a little.";
            if (lv[3] > 0) return f.PitchUp > PitchTarget(f.Flaps) ? "Nose is high. Check your speed." : "Nose is low. Check your speed.";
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
                string.Join(" ", new string[] { shown[0].ToString(), shown[1].ToString(), shown[2].ToString(), shown[3].ToString(), shown[4].ToString() }), "\"" + cue + "\"" }));
        }

        void SaveLog(string how)
        {
            if (Rw != null)
            {
                string name = "";
                if (logDir != null && rows > 40)
                {
                    name = DateTime.Now.ToString("yyyy-MM-dd_HHmmss") + "_" + (Rw.Airport + "_" + Rw.Name).Replace('/', '-') + ".csv";
                    try
                    {
                        Directory.CreateDirectory(logDir);
                        string stem = name.Substring(0, name.Length - 4);
                        for (int i = 2; File.Exists(Path.Combine(logDir, name)); i++) name = stem + "_" + i + ".csv";
                        File.WriteAllText(Path.Combine(logDir, name), "# " + Name() + ", " + how + "\r\n" + Columns + "\r\n" + log);
                    }
                    catch (Exception) { }
                }
                trace.Finish(Name(), how, name, PitchTarget);
            }
            log.Length = 0; rows = 0;
        }
    }
}
