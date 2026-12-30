// Reads live values from the sim. Read-only: nothing in here can move a control.
using System;
using System.Runtime.InteropServices;
using System.Text;

namespace LandingCoach
{
    public class SimLink
    {
        const string Dll = "SimConnect.dll";
        [DllImport(Dll, CharSet = CharSet.Ansi)] static extern int SimConnect_Open(out IntPtr h, string name, IntPtr wnd, uint msg, IntPtr ev, uint cfg);
        [DllImport(Dll)] static extern int SimConnect_Close(IntPtr h);
        [DllImport(Dll, CharSet = CharSet.Ansi)] static extern int SimConnect_AddToDataDefinition(IntPtr h, uint def, string name, string units, int type, float eps, uint id);
        [DllImport(Dll)] static extern int SimConnect_RequestDataOnSimObject(IntPtr h, uint req, uint def, uint obj, int period, uint flags, uint origin, uint interval, uint limit);
        [DllImport(Dll)] static extern int SimConnect_GetNextDispatch(IntPtr h, out IntPtr data, out uint size);

        [DllImport(Dll, CharSet = CharSet.Ansi)] static extern int SimConnect_RequestSystemState(IntPtr h, uint req, string state);

        const int Float64 = 4, String256 = 9, SimFrame = 3, EverySecond = 4;
        const int DataOffset = 40;

        // One request per value, so a name the sim doesn't know can't shift the others.
        static readonly string[,] Vars = {
            {"PLANE LATITUDE","degrees"}, {"PLANE LONGITUDE","degrees"}, {"PLANE ALTITUDE","feet"},
            {"AIRSPEED INDICATED","knots"}, {"GROUND VELOCITY","knots"}, {"VERTICAL SPEED","feet per minute"},
            {"PLANE PITCH DEGREES","degrees"}, {"GPS GROUND TRUE TRACK","degrees"}, {"PLANE HEADING DEGREES TRUE","degrees"},
            {"TRAILING EDGE FLAPS LEFT ANGLE","degrees"}, {"STATIC CG TO GROUND","feet"}, {"ENGINE TYPE","enum"},
            {"MAX GROSS WEIGHT","pounds"}, {"SIM ON GROUND","bool"}, {"STALL WARNING","bool"},
            {"TOTAL WEIGHT","pounds"}, {"FLAPS HANDLE INDEX","number"}, {"GEAR HANDLE POSITION","bool"}, {"AUTOPILOT MASTER","bool"},
            {"AUTOTHROTTLE ACTIVE","bool"}, {"AUTOPILOT AIRSPEED HOLD VAR","knots"}, {"GENERAL ENG THROTTLE LEVER POSITION:1","percent"},
            {"TURB ENG N1:1","percent"}, {"DESIGN SPEED VS0","knots"}, {"RADIO HEIGHT","feet"}, {"AMBIENT IN CLOUD","bool"}, {"SPOILERS ARMED","bool"},
            {"FLAPS HANDLE PERCENT","percent"}, {"FLAPS NUM HANDLE POSITIONS","number"}, {"IS GEAR RETRACTABLE","bool"}, {"IS TAIL DRAGGER","bool"} };
        static readonly string[] Names = { "TITLE", "ATC MODEL", "CATEGORY" };

        IntPtr h = IntPtr.Zero;
        readonly double[] val = new double[31];
        readonly bool[] got = new bool[31];
        string[] text = { "", "", "" };
        public string Problem = "";
        public Action<string> Log = delegate { };
        public bool Connected { get { return h != IntPtr.Zero; } }

        public bool Connect()
        {
            try
            {
                if (SimConnect_Open(out h, "Landing Coach", IntPtr.Zero, 0, IntPtr.Zero, 0) != 0) { h = IntPtr.Zero; return false; }
                Problem = ""; Array.Clear(got, 0, got.Length); text = new string[] { "", "", "" };
                int n = Vars.GetLength(0);
                for (int i = 0; i < n; i++)
                {
                    SimConnect_AddToDataDefinition(h, (uint)i, Vars[i, 0], Vars[i, 1], Float64, 0, 0xFFFFFFFF);
                    SimConnect_RequestDataOnSimObject(h, (uint)i, (uint)i, 0, SimFrame, 0, 0, 3, 0);
                }
                for (uint i = 0; i < Names.Length; i++)
                {
                    SimConnect_AddToDataDefinition(h, 100 + i, Names[i], null, String256, 0, 0xFFFFFFFF);
                    SimConnect_RequestDataOnSimObject(h, 100 + i, 100 + i, 0, EverySecond, 0, 0, 0, 0);
                }
                Log("connected to the sim");
                return true;
            }
            catch (DllNotFoundException e) { Problem = "Can't load SimConnect.dll."; Log(e.Message); }
            catch (BadImageFormatException e) { Problem = "SimConnect.dll is the wrong type."; Log(e.Message); }
            h = IntPtr.Zero; return false;
        }

        public void Close()
        {
            if (h != IntPtr.Zero) { try { SimConnect_Close(h); } catch (Exception) { } }
            h = IntPtr.Zero;
        }

        // Asks the sim which flight plan file is loaded. The answer lands in PlanPath: null until it comes, empty if there's none.
        public string PlanPath;
        public void AskPlan() { PlanPath = null; if (h != IntPtr.Zero) SimConnect_RequestSystemState(h, 200, "FlightPlan"); }

        // Returns true when fresh values arrived.
        public bool Poll(Flight f)
        {
            bool fresh = false; IntPtr p; uint size;
            for (int guard = 0; guard < 2000 && h != IntPtr.Zero && SimConnect_GetNextDispatch(h, out p, out size) == 0; guard++)
            {
                int id = Marshal.ReadInt32(p, 8);
                if (id == 3) { Log("sim closed"); Close(); return false; }
                if (id == 1) Log("sim reported error " + Marshal.ReadInt32(p, 12) + ", request " + Marshal.ReadInt32(p, 16) + ", item " + Marshal.ReadInt32(p, 20));
                if (id == 15 && size > 24 && Marshal.ReadInt32(p, 12) == 200)
                {
                    byte[] b = new byte[Math.Min(260, (int)size - 24)]; Marshal.Copy(new IntPtr(p.ToInt64() + 24), b, 0, b.Length);
                    int z = Array.IndexOf(b, (byte)0); PlanPath = Encoding.Default.GetString(b, 0, z < 0 ? b.Length : z);
                }
                if (id != 8) continue;
                int req = Marshal.ReadInt32(p, 12);
                if (req >= 100 && req < 100 + Names.Length)
                {
                    byte[] b = new byte[256]; Marshal.Copy(new IntPtr(p.ToInt64() + DataOffset), b, 0, (int)Math.Min(256, size - DataOffset));
                    int z = Array.IndexOf(b, (byte)0); string s = Encoding.UTF8.GetString(b, 0, z < 0 ? b.Length : z);
                    if (s != text[req - 100]) { text[req - 100] = s; if (req == 100) Log("aircraft: " + s); }
                }
                else if (req >= 0 && req < val.Length)
                {
                    val[req] = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(p, DataOffset)); got[req] = true;
                    if (req == 0) fresh = true;
                }
            }
            for (int i = 0; i < 7; i++) if (!got[i]) return false;
            f.Lat = val[0]; f.Lon = val[1]; f.Alt = val[2]; f.Ias = val[3]; f.Gs = val[4]; f.Vs = val[5];
            f.PitchUp = -val[6];                        // the sim counts nose down as positive
            // Some planes run their own navigation computer and may not fill in the GPS track. If it's far from where the nose points, use the nose.
            double apart = Math.Abs(((val[7] - val[8] + 540) % 360 + 360) % 360 - 180);
            f.Track = got[7] && val[4] > 20 && (!got[8] || apart < 30) ? val[7] : val[8];
            f.GpsTrack = val[7];
            f.Flaps = val[9]; f.CgHeight = val[10]; f.EngineType = got[11] ? val[11] : -1; f.Gross = val[12];
            f.OnGround = val[13] > 0.5; f.Stall = val[14] > 0.5 && val[13] < 0.5; f.Title = text[0]; f.Model = text[1]; f.Category = text[2];
            f.Weight = val[15]; f.FlapNotch = val[16]; f.GearDown = val[17] > 0.5; f.GearKnown = got[17]; f.Autopilot = val[18] > 0.5; f.Autothrottle = val[19] > 0.5;
            f.SetSpeed = val[20]; f.Throttle = val[21]; f.N1 = val[22]; f.StallSpeed = val[23]; f.RadioHeight = val[24]; f.InCloud = val[25] > 0.5; f.SpoilersArmed = val[26] > 0.5;
            f.FlapPercent = val[27]; f.FlapNotches = val[28]; f.GearRetracts = val[29] > 0.5; f.TailDragger = val[30] > 0.5;
            return fresh;
        }
    }
}
