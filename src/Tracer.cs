// Watches the coach, not the pilot. It looks for signs that the coach itself is wrong:
// messages that flicker or contradict each other, bad data, height that doesn't fit the runway.
// It only writes notes. It never changes a rule, so sloppy flying can't teach it bad habits.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace LandingCoach
{
    public class Tracer
    {
        readonly string file;
        readonly Dictionary<string, int> counts = new Dictionary<string, int>();
        readonly Dictionary<string, string> first = new Dictionary<string, string>();
        readonly double[] noseSum = new double[9], noseN = new double[9];        // one bucket per 5 degrees of flaps
        readonly double[] lit = new double[5];
        readonly Queue<double[]> climb = new Queue<double[]>();
        string cue = "", cueBefore = ""; double cueAt, beforeEnded = -99, total, steady, goAroundAt = -1;
        public double Quirks;

        public Tracer(string path) { file = path; Clear(); }

        void Clear()
        {
            counts.Clear(); first.Clear(); climb.Clear(); Array.Clear(noseSum, 0, 9); Array.Clear(noseN, 0, 9);
            Array.Clear(lit, 0, 5); cue = cueBefore = ""; beforeEnded = -99; total = steady = 0; goAroundAt = -1;
        }

        static string F(double v) { return v.ToString("0.0", CultureInfo.InvariantCulture); }

        public void Note(string kind, double t, string detail)
        {
            int n; counts.TryGetValue(kind, out n); counts[kind] = n + 1; Quirks++;
            if (n == 0) first[kind] = F(t) + "s: " + detail;
        }

        static bool Opposite(string a, string b)
        {
            return a.Contains("You're low") && b.Contains("You're high") || a.Contains("You're high") && b.Contains("You're low")
                || a.Contains("Turn left") && b.Contains("Turn right") || a.Contains("Turn right") && b.Contains("Turn left")
                || a.Contains("Start down") && b.StartsWith("Dropping") || a.StartsWith("Dropping") && b.Contains("Start down");
        }

        public void Step(double t, double dt, Flight f, View v, double h, bool steadyNow, double safe)
        {
            total += dt;
            if (v.Cue != cue)
            {
                if (cue != "" && t - cueAt < 1.5) Note("message flashed by", t, "\"" + cue + "\" lasted " + F(t - cueAt) + "s");
                if (v.Cue == cueBefore && t - beforeEnded < 4) Note("message came back", t, "\"" + v.Cue + "\"");
                if (cue != "" && Opposite(cue, v.Cue)) Note("opposite advice", t, "\"" + cue + "\" then \"" + v.Cue + "\"");
                cueBefore = cue; beforeEnded = t; cue = v.Cue; cueAt = t;
            }
            if (v.Level == 2 && cue.StartsWith("Slow") && !f.Stall && f.Ias >= safe) Note("slow warning with safe speed", t, F(f.Ias) + " knots");
            for (int i = 0; i < v.Tiles.Count && i < 5; i++) if (v.Tiles[i].Level > 0) lit[i] += dt;
            if (v.Kind == "goaround" && goAroundAt < 0) goAroundAt = h;

            // Does the reported vertical speed agree with how the height really changes?
            climb.Enqueue(new double[] { t, f.Alt, f.Vs });
            while (climb.Count > 0 && t - climb.Peek()[0] > 4) climb.Dequeue();
            if (climb.Count > 10 && t - climb.Peek()[0] > 3)
            {
                double mean = 0; foreach (double[] c in climb) mean += c[2]; mean /= climb.Count;
                double real = (f.Alt - climb.Peek()[1]) / (t - climb.Peek()[0]) * 60;
                if (Math.Abs(real - mean) > 400) { Note("vertical speed doesn't match height", t, "says " + F(mean) + ", really " + F(real)); climb.Clear(); }
            }

            // In a steady, on-target descent, the nose angle belongs to the airplane, not the pilot.
            steady = steadyNow ? steady + dt : 0;
            if (steady > 2) { int k = Math.Max(0, Math.Min(8, (int)Math.Round(f.Flaps / 5))); noseSum[k] += f.PitchUp * dt; noseN[k] += dt; }
        }

        public void Touchdown(double t, double h, double side, double rate, double headingOff)
        {
            if (Math.Abs(h) > 12) Note("height wrong at touchdown", t, F(h) + " feet on the box when the wheels touched");
            if (Math.Abs(side) > 120) Note("position off the runway at touchdown", t, F(side) + " feet from center");
            if (goAroundAt > 0 && rate < 400 && Math.Abs(side) < 25) Note("go-around call, then a normal landing", t, "called at " + F(goAroundAt) + " feet. Check whether the call was right");
        }

        public void Finish(string runway, string how, string recording, Func<double, double> noseTarget)
        {
            if (total > 10)
            {
                string[] names = { "nose", "speed", "height", "vertical speed", "runway line" };
                // One slider lit while the rest are happy points at a bad target. Several lit is just the flying.
                for (int i = 0; i < 5; i++)
                {
                    double others = 0; for (int j = 0; j < 5; j++) if (j != i) others = Math.Max(others, lit[j]);
                    if (lit[i] > total * 0.7 && others < total * 0.2) Note("one slider lit almost all the time", 0, names[i] + ", " + F(lit[i] / total * 100) + "%");
                }
                for (int k = 0; k < 9; k++)
                    if (noseTarget != null && noseN[k] > 10 && Math.Abs(noseSum[k] / noseN[k] - noseTarget(k * 5)) > 2)
                        Note("nose target looks wrong", 0, "flaps " + k * 5 + ": target " + F(noseTarget(k * 5)) + ", airplane really sits at " + F(noseSum[k] / noseN[k]));
                if (file != null)
                {
                    StringBuilder b = new StringBuilder();
                    b.AppendLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + runway + ", " + how + ", " + F(total) + "s  " + recording);
                    if (counts.Count == 0) b.AppendLine("  no quirks found");
                    foreach (KeyValuePair<string, int> c in counts) b.AppendLine("  " + c.Key + " x" + c.Value + "  first at " + first[c.Key]);
                    for (int k = 0; k < 9; k++) if (noseN[k] > 3) b.AppendLine("  steady nose angle, flaps " + k * 5 + ": " + F(noseSum[k] / noseN[k]) + " over " + F(noseN[k]) + "s");
                    try { Directory.CreateDirectory(Path.GetDirectoryName(file)); File.AppendAllText(file, b.ToString()); } catch (Exception) { }
                }
            }
            Clear();
        }

        // Things noticed outside an approach, such as a landing the coach slept through.
        public void Single(string line)
        {
            if (file == null) return;
            try { Directory.CreateDirectory(Path.GetDirectoryName(file)); File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + line + "\r\n"); } catch (Exception) { }
        }
    }
}
