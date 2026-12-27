// Turns all the gauges together into two simple steps with amounts: throttle and nose, plus a turn when it's needed.
// FAA Airplane Flying Handbook ch. 4: the throttle sets total energy, the nose trades height for speed. So:
//   Low and slow: throttle up. Low and fast: nose up. Low at the right speed: both. Too slow: nose down first, then throttle.
// The amounts come from the same physics. Each step sets a goal for the throttle or nose, and counts down as you get there.
// Then it waits for the airplane to react before asking for more. Tested with a slow-reacting simulated pilot: test/Pilot.cs.
using System;
using System.Globalization;

namespace LandingCoach
{
    public class Steps
    {
        // Measured in the MSFS 2024 172: 1% of throttle is worth about 20 feet a minute of climb or descent.
        public static double PerPercent = 20, SpeedTime = 22, NoseShare = 0.1, Wait = 6, Again = 9, Dead = 0.3, Gain = 3, MaxThrottle = 15, MaxNose = 4, SinkSmooth = 2, Keep = 0.8, RateTime = 5, SpeedSmooth = 2.5, RateUse = 1, Patience = 0, Least = 1.5, Ahead = 5, FadeAt = -0.4, FadeTo = -1.1, FadeHold = 0.5, Big = 2;

        // How quickly the steps react, 1 (slowest) to 5 (fastest). Slower means more averaging, a longer wait before the first step,
        // and more time between steps. A red speed always gets an answer right away.
        public static int Response = 3;
        static readonly double[,] Speeds = {
            // average sink, average speed, wait after a step, before a new one replaces it, dial must be lit this long, step stays at least
            { 3.5, 4.5, 14, 17, 3, 5 }, { 3, 4, 11, 14, 2.5, 4 }, { 3, 4, 8, 12, 2, 3 }, { 2, 2.5, 6, 9, 0, 1.5 }, { 1.2, 1.5, 4, 7, 0, 1.5 } };
        public static void SetResponse(int level)
        {
            Response = Math.Max(1, Math.Min(5, level)); int i = Response - 1;
            SinkSmooth = Speeds[i, 0]; SpeedSmooth = Speeds[i, 1]; Wait = Speeds[i, 2]; Again = Speeds[i, 3]; Patience = Speeds[i, 4]; Least = Speeds[i, 5];
        }


        public int Throttle, Nose, Turn;                // percent, degrees, degrees. Plus is up or right. 0: leave it alone
        public bool Autopilot, NoLine;                  // NoLine: the runway line is only an estimate here
        double thGoal, noGoal, trGoal, rate, off, at, speedWas, sinkNow, pitch; bool thOn, noOn, trOn, primed; double quick, fadeFor; bool wasSlow; double sinkWas, since, trSince, litFor;

        public void Clear() { Throttle = Nose = Turn = 0; primed = thOn = noOn = trOn = false; since = trSince = 99; litFor = 0; }

        // Extra descent, in feet a minute, that brings you back to the path. None while you're comfortably inside the slot.
        public static double Correction(double off, double tol) { double past = Math.Max(0, Math.Abs(off) - tol * Dead); return Math.Sign(off) * Math.Min(300, past * Gain); }

        // Rounds what's left to a friendly number. Close enough counts as done.
        static int Left(double goal, double now, bool up, double step, double done)
        {
            double left = up ? goal - now : now - goal; if (left < done) return 0;
            return (int)(Math.Max(1, Math.Round(left / step)) * step) * (up ? 1 : -1);
        }
        bool thUp, noUp, trUp;

        // speedOff: knots over target. speedAt, heightAt, sinkAt: 1 is the edge of the slot. sinkOver: feet a minute more than needed.
        // dialsLit: height, vertical speed or speed is amber or red. lineLit: so is the runway line. Gray dials mean gray steps, always.
        // side: feet right of the line. track: degrees right of the runway's direction.
        public void Update(double dt, double knots, double speedOff, double speedAt, double heightAt, double sinkOver, double throttle, double nose, double side, double track, double lineTol, bool tooSlow, bool autopilot, bool dialsLit, bool lineLit, bool dropping = false)
        {
            if (!primed) { off = speedWas = speedOff; at = speedAt; rate = 0; sinkNow = sinkWas = sinkOver; pitch = nose; quick = fadeFor = 0; primed = true; }
            if (dt <= 0) return;
            // Losing speed fast enough to be too slow in a few seconds? Then say so before the dial does.
            quick += ((speedOff - speedWas) / dt - quick) * Math.Min(1, dt / 1.5);
            fadeFor = speedAt < FadeAt && speedAt + quick * Ahead / 5 < FadeTo ? fadeFor + dt : 0; bool fading = fadeFor > FadeHold;
            // Smoothed, so a gust doesn't move the advice.
            rate += ((speedOff - speedWas) / dt - rate) * Math.Min(1, dt / RateTime); speedWas = speedOff;
            off += (speedOff - off) * Math.Min(1, dt / SpeedSmooth); at += (speedAt - at) * Math.Min(1, dt / SpeedSmooth); speedOff = off; speedAt = at;
            sinkNow += (sinkOver - sinkNow) * Math.Min(1, dt / SinkSmooth); pitch += (nose - pitch) * Math.Min(1, dt / 0.4);
            since += dt; trSince += dt; Autopilot = autopilot;
            double fps = Math.Max(40, knots) * 1.688;

            // ---- What would fix it right now? ----
            // How much speed change you need each second, beyond what's already happening.
            double want = Math.Max(-1.2, Math.Min(1.2, -speedOff / SpeedTime)) - rate * RateUse;
            double climb = sinkNow + fps * want * 1.688 / 32.2 * 60;                            // missing (or extra) climb power, as feet a minute
            double th = climb / PerPercent;
            double no = sinkNow / 60 / fps * 57.3 + Math.Max(-8, Math.Min(12, speedOff)) * NoseShare;
            bool slow = speedAt < -0.6, fast = speedAt > 0.7, below = heightAt < -0.7;
            if (tooSlow) { th = Math.Max(th, 10); no = Math.Min(no, -2); }
            else if (fading) { slow = true; if (sinkNow < -60 && !below) { th = 0; no = Math.Min(no, -1); } else th = Math.Max(th, 10); }   // high or level: the nose is the cause. Otherwise it needs throttle
            if (slow) { th = Math.Max(0, th); no = Math.Min(0, no); }                           // never slower, never nose up while slow
            if (fast) th = Math.Min(0, th);
            if (speedOff < 0 && rate < -0.2) th = Math.Max(0, th);                              // already below the target and slowing: never less throttle
            if (below && !tooSlow) no = Math.Max(0, no);                                        // below the path, never push down
            th = Math.Max(-MaxThrottle, Math.Min(MaxThrottle, th)); no = autopilot ? 0 : Math.Max(-MaxNose, Math.Min(MaxNose, no));

            bool rising = tooSlow && !wasSlow; wasSlow = tooSlow;
            bool lit = dialsLit || tooSlow || fading;
            // Far off and not on its way back: don't wait the full time.
            bool far = Math.Abs(heightAt) > 1 && heightAt * sinkNow < 0 && Math.Abs(sinkNow) > 200 * Big;
            // Red and not getting better: never "good". Ask again right away. Red but recovering: give it a moment.
            bool better = tooSlow ? quick > 0.3 : sinkNow < sinkWas - 10; sinkWas += (sinkNow - sinkWas) * Math.Min(1, dt / 1);
            litFor = lit ? litFor + dt : 0;
            if (!lit) { if (since > Least || !(thOn || noOn)) thOn = noOn = false; }
            else if ((litFor >= Patience || tooSlow || fading || dropping) && (rising && !thOn || since > (thOn || noOn ? Again : (tooSlow || dropping) && !better ? 0.2 : tooSlow || fading || dropping ? 1.5 : far ? Wait * 0.4 : Wait)))
            {
                thOn = Math.Abs(th) >= 4; noOn = Math.Abs(no) >= 0.8;
                thGoal = Math.Max(0, Math.Min(100, throttle + th)); thUp = th > 0;
                noGoal = pitch + no; noUp = no > 0;
                if (thOn || noOn) since = 0;
            }
            else if (since > Least || tooSlow)
            {
                // The situation moved on: drop a step that isn't needed any more, shrink one that's now too big. Never grow one mid-step.
                if (thOn) { double left = thGoal - throttle; if (th * left <= 0 || Math.Abs(th) < 2) thOn = false; else if (Math.Abs(th) < Math.Abs(left) * Keep) thGoal = throttle + th; }
                if (noOn) { double left = noGoal - pitch; if (no * left <= 0 || Math.Abs(no) < 0.4) noOn = false; else if (Math.Abs(no) < Math.Abs(left) * Keep) noGoal = pitch + no; }
            }
            int wasT = Throttle, wasN = Nose;
            Throttle = thOn ? Left(thGoal, throttle, thUp, 5, 2.5) : 0; if (Throttle == 0) thOn = false;
            Nose = noOn ? Left(noGoal, pitch, noUp, 1, 0.4) : 0; if (Nose == 0) noOn = false;
            if ((wasT != 0 || wasN != 0) && Throttle == 0 && Nose == 0) since = 0;              // both done: now let the airplane react

            // ---- Runway line ----
            double aim = Math.Abs(side) < lineTol * 0.25 ? 0 : Math.Max(-15, Math.Min(15, -side / (fps * 14) * 57.3));
            double turn = aim - track, soon = side + fps * Math.Sin(track / 57.3) * 10;
            bool cross = Math.Abs(track) >= 4 && side * track >= 0 && Math.Abs(soon) > lineTol;   // about to cross the line: straighten out
            if (!lineLit && !cross) trOn = false;
            if (trSince > (Turn != 0 ? Again : Wait * 0.6) && Math.Abs(turn) >= 2.5 && (lineLit || cross) && !autopilot) { trGoal = aim; trUp = turn > 0; trOn = true; trSince = 0; }
            int wasR = Turn; Turn = trOn ? Left(trGoal, track, trUp, 1, 0.8) : 0; if (Turn == 0) trOn = false; if (wasR != 0 && Turn == 0) trSince = 0;
            if (autopilot) { Nose = Turn = 0; noOn = trOn = false; }
        }

        static string By(int n) { return Math.Abs(n).ToString(CultureInfo.InvariantCulture); }
        public string ThrottleText { get { return Throttle > 0 ? "Throttle up " + By(Throttle) + "%" : Throttle < 0 ? "Throttle down " + By(Throttle) + "%" : "Throttle good"; } }
        public string NoseText { get { return Autopilot ? "Autopilot" : Nose > 0 ? "Nose up " + By(Nose) + "°" : Nose < 0 ? "Nose down " + By(Nose) + "°" : "Nose good"; } }
        public string TurnText { get { return NoLine ? "Line up by eye" : Turn > 0 ? "Turn right " + By(Turn) + "°" : Turn < 0 ? "Turn left " + By(Turn) + "°" : "No turn"; } }
    }
}
