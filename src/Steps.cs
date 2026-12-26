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
        public static double PerPercent = 20, SpeedTime = 9, NoseShare = 0.3, Wait = 5, Again = 9, Dead = 0.3, Gain = 3, Trigger = 0.7, Stop = 0.45, MaxThrottle = 20, MaxNose = 4, RateTime = 2, SpeedSmooth = 1.5, RateUse = 0.4;

        public int Throttle, Nose, Turn;                // percent, degrees, degrees. Plus is up or right. 0: leave it alone
        public bool Autopilot;
        double thGoal, noGoal, trGoal, rate, off, at, speedWas, sinkNow, pitch, clock, sideRate; bool thOn, noOn, trOn, primed, acting; double since, trSince;

        public void Clear() { Throttle = Nose = Turn = 0; primed = thOn = noOn = trOn = acting = false; since = trSince = 99; }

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
        // side: feet right of the line. track: degrees right of the runway's direction.
        public void Update(double dt, double knots, double speedOff, double speedAt, double heightAt, double sinkOver, double throttle, double nose, double side, double track, double lineTol, bool tooSlow, bool autopilot)
        {
            if (!primed) { off = speedWas = speedOff; at = speedAt; rate = 0; sinkNow = sinkOver; pitch = nose; primed = true; }
            if (dt <= 0) return;
            // Smoothed, so a gust doesn't move the advice.
            rate += ((speedOff - speedWas) / dt - rate) * Math.Min(1, dt / RateTime); speedWas = speedOff;
            off += (speedOff - off) * Math.Min(1, dt / SpeedSmooth); at += (speedAt - at) * Math.Min(1, dt / SpeedSmooth); speedOff = off; speedAt = at;
            sinkNow += (sinkOver - sinkNow) * Math.Min(1, dt / 0.8); pitch += (nose - pitch) * Math.Min(1, dt / 0.4);
            since += dt; trSince += dt; Autopilot = autopilot;
            double fps = Math.Max(40, knots) * 1.688;

            // ---- Is anything worth correcting? Starts near the edge of a slot, ends well inside it. ----
            double worst = Math.Max(Math.Abs(speedAt), Math.Max(Math.Abs(sinkNow) / 200, heightAt * sinkNow < 0 ? 0 : Math.Abs(heightAt) * (Math.Abs(sinkNow) > 80 ? 1 : 0)));
            acting = tooSlow || worst > (acting ? Stop : Trigger);

            bool pending = Throttle != 0 || Nose != 0;
            bool urgent = tooSlow && since > 1.5;
            if (urgent || (acting && since > (pending ? Again : Wait)))
            {
                // How much speed change you need each second, beyond what's already happening.
                double want = Math.Max(-1.2, Math.Min(1.2, -speedOff / SpeedTime)) - rate * RateUse;
                double climb = sinkNow + fps * want * 1.688 / 32.2 * 60;                        // missing (or extra) climb power, as feet a minute
                double th = climb / PerPercent;
                double no = sinkNow / 60 / fps * 57.3 + Math.Max(-8, Math.Min(12, speedOff)) * NoseShare;
                bool slow = speedAt < -0.6, fast = speedAt > 0.7, below = heightAt < -0.7;
                if (tooSlow) { th = Math.Max(th, 15); no = Math.Min(no, -2); }
                if (slow) { th = Math.Max(0, th); no = Math.Min(0, no); }                       // never slower, never nose up while slow
                if (fast) th = Math.Min(0, th);
                if (below && !tooSlow) no = Math.Max(0, no);                                    // below the path, never push down
                th = Math.Max(-MaxThrottle, Math.Min(MaxThrottle, th)); no = Math.Max(-MaxNose, Math.Min(MaxNose, no));
                thOn = Math.Abs(th) >= 4; noOn = Math.Abs(no) >= 0.8 && !autopilot;
                thGoal = Math.Max(0, Math.Min(100, throttle + th)); thUp = th > 0;
                noGoal = pitch + no; noUp = no > 0;
                if (thOn || noOn) since = 0;
            }
            int wasT = Throttle, wasN = Nose;
            Throttle = thOn ? Left(thGoal, throttle, thUp, 5, 2.5) : 0; if (Throttle == 0) thOn = false;
            Nose = noOn ? Left(noGoal, pitch, noUp, 1, 0.4) : 0; if (Nose == 0) noOn = false;
            if ((wasT != 0 || wasN != 0) && Throttle == 0 && Nose == 0) since = 0;              // both done: now let the airplane react

            // ---- Runway line ----
            double aim = Math.Abs(side) < lineTol * 0.25 ? 0 : Math.Max(-15, Math.Min(15, -side / (fps * 14) * 57.3));
            double turn = aim - track, soon = side + fps * Math.Sin(track / 57.3) * 10;
            if (trSince > (Turn != 0 ? 8 : 3) && Math.Abs(turn) >= 2.5 && Math.Max(Math.Abs(side), Math.Abs(soon)) > lineTol * 0.7 && !autopilot) { trGoal = aim; trUp = turn > 0; trOn = true; trSince = 0; }
            int wasR = Turn; Turn = trOn ? Left(trGoal, track, trUp, 1, 0.8) : 0; if (Turn == 0) trOn = false; if (wasR != 0 && Turn == 0) trSince = 0;
            if (autopilot) { Nose = Turn = 0; noOn = trOn = false; }
        }

        static string By(int n) { return Math.Abs(n).ToString(CultureInfo.InvariantCulture); }
        public string ThrottleText { get { return Throttle > 0 ? "Throttle up " + By(Throttle) + "%" : Throttle < 0 ? "Throttle down " + By(Throttle) + "%" : "Hold throttle"; } }
        public string NoseText { get { return Autopilot ? "Autopilot" : Nose > 0 ? "Nose up " + By(Nose) + "°" : Nose < 0 ? "Nose down " + By(Nose) + "°" : "Hold nose still"; } }
        public string TurnText { get { return Turn > 0 ? "Turn right " + By(Turn) + "°" : Turn < 0 ? "Turn left " + By(Turn) + "°" : "No turn"; } }
    }
}
