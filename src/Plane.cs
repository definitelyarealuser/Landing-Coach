// What the coach knows about each airplane. Every number says where it comes from.
// Order of trust: the maker's own manual, then the FAA, then measurements in the sim. Never the pilot's flying.
using System;

namespace LandingCoach
{
    public abstract class Plane
    {
        public string Name;
        public double DecideHeight, GoAroundHeight, LastChance, GoAroundFast, GoAroundSlow, GoAroundOff;
        public double PathTolerance, LineTolerance, SinkTolerance, NoseTolerance = 7;
        public double NearMiles, Range = 8, FlareHeight, FarTolerance, SlowRoll, ClimbSpeed;
        public bool Jet;
        public string Look, Touch, Flare, GoText, ClimbText;
        public bool NoseKnown = true, Smooth, HasSteps;

        // Final landing speed target, and the lowest speed before it turns red.
        public abstract double Final(Flight f);
        public abstract double Floor(Flight f);
        // Speed target for where you are on the approach (before rounding).
        public abstract double Target(Flight f, double miles, double height);
        public abstract double Over(double miles);                      // knots over target that are still fine
        public virtual double Under(Flight f) { return Rules.SpeedUnder; }  // knots under target that are still fine
        public virtual bool Estimated(Flight f) { return false; }
        public virtual string From(Flight f) { return "full profile"; }
        public abstract double FlapLimit(Flight f);                 // fastest allowed with these flaps
        public abstract double Nose(Flight f, double speedOver);
        public abstract string NotReady(Flight f, double height);      // null when set up for landing
        public abstract double NoseSteady(double flaps);

        public static Plane For(Flight f)
        {
            string s = (f.Title ?? "").ToLowerInvariant();
            if (s.Contains("172") || s.Contains("skyhawk")) return Cessna;
            // The name is enough when it says MAX 8. Weight and engine only settle a vaguer name.
            if (s.Contains("737") && s.Contains("max") && !s.Contains("max 7") && !s.Contains("max 9") && !s.Contains("max 10") || s.Contains("737-8 ") || s.EndsWith("737-8")) return Max8;
            if (s.Contains("737") && f.EngineType == 1 && f.Gross > 150000 && f.Gross < 200000) return Max8;
            return Fleet.For(f);
        }
        static readonly Plane Cessna = new Cessna172(), Max8 = new Boeing737();
    }

    public class Cessna172 : Plane
    {
        public Cessna172()
        {
            Name = "Cessna 172"; HasSteps = true;
            Touch = "Hold the nose up, stay centered, brake gently."; Flare = "Throttle all the way down. Raise the nose slowly and hold it off.";
            GoText = "Go around. Full throttle, then climb."; ClimbText = "Good climb. Raise the flaps one step at a time.";
            Look = "Eyes outside. Look ahead down the runway, not at the nose.";      // AFH ch. 9: 10 to 15 degrees down, not too close, not too far
            DecideHeight = Rules.DecideHeight; GoAroundHeight = Rules.GoAroundHeight; LastChance = Rules.LastChance;
            GoAroundFast = Rules.GoAroundFast; GoAroundSlow = Rules.GoAroundSlow; GoAroundOff = Rules.GoAroundOff;
            PathTolerance = 37; LineTolerance = 55; SinkTolerance = 200;
            FlareHeight = 20;           // AFH ch. 9: start at 10 to 20 feet
            NearMiles = 3; FarTolerance = 15; SlowRoll = 25;
            ClimbSpeed = 60;            // Cessna 172S handbook, balked landing: 60 knots
        }
        public override double Final(Flight f) { return f.Flaps < 5 ? Rules.FlapsUpSpeed : Rules.FinalSpeed; }
        public override double Floor(Flight f) { return Final(f) - Rules.SpeedUnder; }
        public override double Target(Flight f, double miles, double height)
        {
            double top = f.Flaps > 10.5 ? 80 : Rules.PatternSpeed;                          // stay clear of the 85 knot flap limit
            return Math.Max(Final(f), Math.Min(top, 65 + (miles - 1.5) * 10));
        }
        // Handbook final approach is 60 to 70 knots with flaps, 65 to 75 without: 5 either side by the last mile and a half.
        public override double Over(double miles) { return Math.Max(5, Math.Min(10, 5 + (miles - 1.5) / 1.5 * 5)); }
        // Handbook limits: 110 knots to flaps 10, 85 beyond that.
        public override double FlapLimit(Flight f) { double flaps = f.Flaps; return flaps > 10.5 ? 85 : flaps > 0.5 ? 110 : 163; }
        public override double Nose(Flight f, double speedOver) { return NoseSteady(f.Flaps); }
        // Measured in steady descents in the MSFS 2024 172: +1.4 with flaps 10, -0.3 with flaps 20. The ends are estimates.
        public override double NoseSteady(double flaps) { return Math.Max(-1.5, 3 - flaps * 0.15); }
        public override string NotReady(Flight f, double height) { return null; }
    }

    public class Boeing737 : Plane
    {
        const double MaxLanding = 152800;   // pounds. FAA Flight Standardization Board report and Boeing airport planning manual, 737-8
        const double Ref40AtMax = 145;      // knots at that weight, full flaps. FAA Aircraft Characteristics Database; EUROCONTROL lists the same
        const double Ref30Extra = 5;        // flaps 30 is "a few knots" faster than 40. Estimate until checked against the plane's flight computer
        const double Additive = 5;          // Boeing 737 training manual: fly at least 5 knots above the reference speed

        public Boeing737()
        {
            Name = "737 MAX"; Jet = Smooth = true;
            Touch = "Lower the nose gently, reverse power, then brake."; Flare = "Raise the nose 2 or 3 degrees. Throttle to idle.";
            GoText = "Go around. Throttle up, nose up 15 degrees."; ClimbText = "Good climb. Flaps 15, then gear up.";
            Look = "Eyes outside. Look at the far end of the runway.";      // Boeing 737 training manual
            DecideHeight = 500;             // FAA AFH ch. 16: judged at 500 feet, go around if not steady
            GoAroundHeight = 500; LastChance = 500;
            GoAroundFast = 10;              // FAA AFH ch. 16: 0 to 10 knots over target by 500 feet
            GoAroundSlow = 5;               // that is the reference speed itself; AFH: don't let it drop below
            GoAroundOff = 1.5;
            PathTolerance = 37;             // 0.35 degrees, one dot on the glide slope needle
            LineTolerance = 55;             // about half a dot on the runway line needle
            SinkTolerance = 300;
            FlareHeight = 20;               // Boeing 737 training manual: main wheels about 20 feet up
            NearMiles = 5; Range = 14; FarTolerance = 15; SlowRoll = 40; ClimbSpeed = 130;
        }

        // Landing speed grows with the square root of weight, because lift has to match it.
        public static double Ref(double pounds, bool full)
        {
            double w = pounds > 80000 && pounds < 200000 ? pounds : 135000;
            return Ref40AtMax * Math.Sqrt(w / MaxLanding) + (full ? 0 : Ref30Extra);
        }
        public override double Over(double miles) { return 10; }
        public override double FlapLimit(Flight f) { double flaps = f.Flaps; return flaps > 35 ? 162 : flaps > 27 ? 175 : 250; }
        static bool Full(Flight f) { return f.Flaps > 35; }

        public override double Final(Flight f) { return Ref(f.Weight, Full(f)) + Additive; }
        public override double Floor(Flight f) { return Ref(f.Weight, Full(f)) - 5; }       // Boeing: never touch down below this

        // Boeing's flap speeds: each flap setting has its own speed, measured up from the flaps 40 reference speed.
        public override double Target(Flight f, double miles, double height)
        {
            if (height < 1000 || f.Flaps > 27) return Final(f);                             // AFH: landing flaps set by 1,000 feet
            double r = Ref(f.Weight, true);
            return f.Flaps < 0.5 ? r + 70 : f.Flaps < 3 ? r + 50 : f.Flaps < 12 ? r + 30 : f.Flaps < 20 ? r + 20 : r + 10;
        }

        // Boeing, 737-800 at flaps 30 and 5 over reference: about 2.4 degrees up, 1 degree less for each 5 knots faster.
        // The other flap settings are estimates until measured in the sim.
        public override double Nose(Flight f, double speedOver) { return NoseSteady(f.Flaps) - Math.Max(-10, Math.Min(20, speedOver)) / 5; }
        public override double NoseSteady(double flaps) { return flaps > 35 ? 1.2 : flaps > 27 ? 2.4 : flaps > 12 ? 4 : 5; }

        public override string NotReady(Flight f, double height)
        {
            if (height >= 1500) return null;
            if (f.GearKnown && !f.GearDown) return "Landing gear is up. Put it down now.";
            if (f.Flaps < 27) return "Set landing flaps, 30 or 40.";
            return null;
        }
    }
}
