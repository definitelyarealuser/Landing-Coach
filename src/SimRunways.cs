// Reads real runways straight from the sim, for the airports around you.
// Needs a newer SimConnect.dll than the one in this folder. It uses one that's already on the PC (the MSFS SDK, or a plugin that ships it).
// Nothing is copied. Without one, the runway list keeps working as before.
// A few airports at a time: asking for hundreds at once has frozen the sim for other apps.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace LandingCoach
{
    public class SimRunway { public string A, B; public double Lat, Lon, Alt, Heading, Length, CutA, CutB; }        // center, feet, true heading of end A, start of the landing part from each end

    // The few calls it needs, so it can be tested without the sim.
    public interface ISimPipe
    {
        bool Open(); void Close();
        void Field(string name);
        int AskList(bool nearbyOnly);
        int Ask(int request, string airport);
        byte[] Next();                                  // null when nothing is waiting
    }

    public class SimRunways
    {
        public const double Miles = 40; const int AtOnce = 3, First = 1000;
        public static readonly string[] Fields = { "OPEN AIRPORT", "LATITUDE", "LONGITUDE", "ALTITUDE", "OPEN RUNWAY", "LATITUDE", "LONGITUDE", "ALTITUDE", "HEADING", "LENGTH", "PRIMARY_NUMBER", "PRIMARY_DESIGNATOR", "SECONDARY_NUMBER", "SECONDARY_DESIGNATOR",
            "OPEN PRIMARY_THRESHOLD", "LENGTH", "ENABLE", "CLOSE PRIMARY_THRESHOLD", "OPEN SECONDARY_THRESHOLD", "LENGTH", "ENABLE", "CLOSE SECONDARY_THRESHOLD", "CLOSE RUNWAY", "CLOSE AIRPORT" };
        class Port { public string Id; public double Lat, Lon; public int Tries; public bool Done; }
        class Job { public Port Port; public double At; public List<SimRunway> Found = new List<SimRunway>(); public Dictionary<int, SimRunway> ById = new Dictionary<int, SimRunway>(); public Dictionary<int, int> Cuts = new Dictionary<int, int>(); public bool Bad; }

        readonly ISimPipe pipe; readonly Action<string> log;
        readonly Dictionary<string, Port> ports = new Dictionary<string, Port>();
        readonly Dictionary<int, Job> jobs = new Dictionary<int, Job>();
        readonly List<int> said = new List<int>(); bool New(int code) { if (said.Contains(code)) return false; said.Add(code); return true; }
        // Finished airports, waiting to be used.
        public readonly Queue<KeyValuePair<string, List<SimRunway>>> Ready = new Queue<KeyValuePair<string, List<SimRunway>>>();
        bool open, off; double tryAt, listAt = -1, pickAt; int next = First; public int Airports { get { return ports.Count; } }
        int read; bool nearby;

        public SimRunways(ISimPipe p, Action<string> l) { pipe = p; log = l; }
        // Read this airport next, however far away it is.
        string want;
        public void Want(string airport) { want = airport; pickAt = 0; }
        public void Close() { if (open) pipe.Close(); open = false; jobs.Clear(); }
        void Stop(string why) { log("runways from the sim: " + why + ". Using the list instead."); Close(); off = true; }

        // Call often. It never waits for anything.
        public void Step(double now, double lat, double lon)
        {
            if (off || pipe == null) return;
            if (!open)
            {
                if (now < tryAt) return; tryAt = now + 10;
                try { if (!pipe.Open()) return; } catch (Exception e) { Stop(e.Message); return; }
                open = true; foreach (string f in Fields) pipe.Field(f);
                pipe.AskList(false); listAt = now;
            }
            byte[] m; for (int i = 0; i < 300 && open && (m = pipe.Next()) != null; i++) try { Read(m, now); } catch (ArgumentException) { Stop("unreadable data"); }
            if (!open) return;
            // The worldwide list didn't come, or only the nearby one works: ask for what's near, and again as you fly.
            if (now > listAt + 20 && (ports.Count < 2 || nearby)) { nearby = true; pipe.AskList(true); listAt = now + (ports.Count < 2 ? 0 : 40); }
            foreach (int k in new List<int>(jobs.Keys)) if (now > jobs[k].At + 15) { jobs[k].Port.Done = jobs[k].Port.Tries >= 2; jobs.Remove(k); }
            if (now < pickAt || jobs.Count >= AtOnce) return;
            pickAt = now + 0.25;
            if (want != null)
            {
                Port w; if (!ports.TryGetValue(want, out w)) { w = new Port(); w.Id = want; w.Lat = w.Lon = 999; ports[want] = w; }
                want = null; if (!w.Done && !Busy(w)) { Request(w, now); return; }
            }
            Port best = null; double bd = Miles; double c = Math.Cos(lat * Math.PI / 180);
            foreach (Port p in ports.Values)
            {
                if (p.Done || Math.Abs(p.Lat - lat) > 1) continue;
                double x = ((p.Lon - lon + 540) % 360 - 180) * 60 * c, y = (p.Lat - lat) * 60, d = Math.Sqrt(x * x + y * y);
                if (d < bd && !Busy(p)) { bd = d; best = p; }
            }
            if (best == null) { pickAt = now + 5; return; }
            Request(best, now);
        }
        void Request(Port p, double now) { p.Tries++; Job j = new Job(); j.Port = p; j.At = now; jobs[next] = j; pipe.Ask(next, p.Id); next++; }
        bool Busy(Port p) { foreach (Job j in jobs.Values) if (j.Port == p) return true; return false; }

        static double D(byte[] b, int i) { return BitConverter.ToDouble(b, i); }
        static double F(byte[] b, int i) { return BitConverter.ToSingle(b, i); }
        static int I(byte[] b, int i) { return BitConverter.ToInt32(b, i); }

        // Do the positions make sense when the airports are this many bytes apart?
        static bool Fits(byte[] m, int n, int each)
        {
            for (int i = 0; i < Math.Min(n, 20); i++)
            {
                int o = 28 + i * each; if (o + each > m.Length || m[o] < 33 || m[o] > 126) return false;
                double la = D(m, o + each - 24), lo = D(m, o + each - 16), al = D(m, o + each - 8);
                if (!(Math.Abs(la) <= 90 && Math.Abs(lo) <= 180 && Math.Abs(al) < 30000)) return false;
            }
            return true;
        }

        void Read(byte[] m, double now)
        {
            int id = I(m, 8);
            if (id == 3) { Close(); tryAt = now + 10; ports.Clear(); return; }
            if (id == 1) { int code = I(m, 12); if (New(code)) log("runways from the sim: error " + code + ", call " + I(m, 16) + ", item " + I(m, 20)); return; }
            if (id == 18)
            {
                int n = I(m, 16); if (n <= 0) return;
                // Name, region (3), then position. The name got longer in newer versions, and the packet usually has room for one more airport than it holds.
                int each = 0, body = m.Length - 28;
                foreach (int size in new int[] { 33, 36, 35, 34, 40 }) if (each == 0 && (body == (n + 1) * size || body == n * size) && Fits(m, n, size)) each = size;
                if (each == 0) { Stop("the airport list has an unknown layout, " + body + " bytes for " + n); return; }
                int had = ports.Count;
                for (int i = 0, o = 28; i < n && o + each <= m.Length; i++, o += each)
                {
                    int z = 0; while (z < each - 27 && m[o + z] > 32 && m[o + z] < 127) z++;
                    Port p = new Port(); p.Id = Encoding.ASCII.GetString(m, o, Math.Min(z, each - 27)); p.Lat = D(m, o + each - 24); p.Lon = D(m, o + each - 16);
                    if (p.Id == "" || !(Math.Abs(p.Lat) <= 90 && Math.Abs(p.Lon) <= 180)) continue;
                    Port was; if (!ports.TryGetValue(p.Id, out was)) ports[p.Id] = p; else if (was.Lat > 900) { was.Lat = p.Lat; was.Lon = p.Lon; }
                }
                if (had == 0 && ports.Count > 0) log("runways from the sim: getting the airport list" + (nearby ? " around you" : ""));
                if (I(m, 20) + 1 >= I(m, 24) && had < ports.Count | had == 0) log("runways from the sim: " + ports.Count + " airports listed");
                return;
            }
            Job j;
            if (id == 28 && m.Length >= 40 && jobs.TryGetValue(I(m, 12), out j))
            {
                int type = I(m, 24), o = 40;
                if (type == 1)
                {
                    if (m.Length < o + 48) { j.Bad = true; if (New(-1)) log("runways from the sim: a runway has " + (m.Length - o) + " bytes, expected 48"); return; }
                    SimRunway r = new SimRunway(); r.Lat = D(m, o); r.Lon = D(m, o + 8); r.Alt = D(m, o + 16) / 0.3048; r.Heading = (F(m, o + 24) + 360) % 360; r.Length = F(m, o + 28) / 0.3048;
                    r.A = Name(I(m, o + 32), I(m, o + 36)); r.B = Name(I(m, o + 40), I(m, o + 44)); j.ById[I(m, 16)] = r;
                    if (r.A == null || r.B == null || !(Math.Abs(r.Lat) <= 90 && Math.Abs(r.Lon) <= 180 && r.Alt > -2000 && r.Alt < 30000 && r.Length >= 300 && r.Length < 30000)) return;
                    j.Found.Add(r);
                }
                else if (type == 23 && m.Length >= o + 8)
                {
                    // First the near end's unusable strip, then the far end's.
                    int parent = I(m, 20), n; SimRunway r; j.Cuts.TryGetValue(parent, out n); j.Cuts[parent] = n + 1;
                    double cut = I(m, o + 4) != 0 ? F(m, o) / 0.3048 : 0;
                    if (j.ById.TryGetValue(parent, out r) && cut > 0 && cut < r.Length / 2) { if (n == 0) r.CutA = cut; else if (n == 1) r.CutB = cut; }
                }
            }
            else if (id == 29 && jobs.TryGetValue(I(m, 12), out j))
            {
                jobs.Remove(I(m, 12)); j.Port.Done = true;
                if (!j.Bad && j.Found.Count > 0) { read++; if (read == 1 || read == 25) log("runways from the sim: " + read + " airports read, last " + j.Port.Id + " with " + j.Found.Count + " runways"); Ready.Enqueue(new KeyValuePair<string, List<SimRunway>>(j.Port.Id, j.Found)); }
            }
        }

        static readonly string[] Points = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
        // Null: a water runway, or something it doesn't know.
        static string Name(int n, int mark)
        {
            if (mark == 4 || mark < 0 || mark > 6) return null;
            string s = n >= 1 && n <= 36 ? n.ToString("00", CultureInfo.InvariantCulture) : n >= 37 && n <= 44 ? Points[n - 37] : null;
            return s == null ? null : s + new string[] { "", "L", "R", "C", "", "A", "B" }[mark];
        }
    }

    // The real connection.
    public class SimPipe : ISimPipe
    {
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibraryEx(string path, IntPtr none, uint flags);
        [DllImport("kernel32", CharSet = CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr lib, string name);
        [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Ansi)] delegate int OpenCall(out IntPtr h, string name, IntPtr wnd, uint msg, IntPtr ev, uint cfg);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CloseCall(IntPtr h);
        [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Ansi)] delegate int FieldCall(IntPtr h, uint def, string field);
        [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Ansi)] delegate int AskCall(IntPtr h, uint def, uint req, string airport, string region);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int ListCall(IntPtr h, int type, uint req);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int NextCall(IntPtr h, out IntPtr data, out uint size);
        OpenCall open; CloseCall close; FieldCall field; AskCall ask; ListCall all, near; NextCall next; IntPtr h;

        static T Get<T>(IntPtr lib, string name) where T : class { IntPtr p = GetProcAddress(lib, name); return p == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer(p, typeof(T)) as T; }

        public static List<string> Places(string dir)
        {
            List<string> l = new List<string>(); l.Add(Path.Combine(dir, "SimConnect.dll"));
            foreach (string v in new string[] { "MSFS2024_SDK", "MSFS_SDK" }) { string s = Environment.GetEnvironmentVariable(v); if (!string.IsNullOrEmpty(s)) l.Add(Path.Combine(s, @"SimConnect SDK\lib\SimConnect.dll")); }
            l.Add(@"C:\MSFS 2024 SDK\SimConnect SDK\lib\SimConnect.dll");
            l.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Elgato\StreamDeck\Plugins\com.extension.pilotsdeck.sdPlugin\SimConnect.dll"));
            return l;
        }

        // The first one that can read runways, or null.
        public static SimPipe Find(string dir, Action<string> log)
        {
            foreach (string path in Places(dir))
            {
                try
                {
                    if (!File.Exists(path) || Encoding.ASCII.GetString(File.ReadAllBytes(path)).IndexOf("SimConnect_AddToFacilityDefinition", StringComparison.Ordinal) < 0) continue;
                    IntPtr lib = LoadLibraryEx(path, IntPtr.Zero, 8); if (lib == IntPtr.Zero) { log("runways from the sim: couldn't load " + path + ", error " + Marshal.GetLastWin32Error()); continue; }
                    SimPipe p = new SimPipe(); p.open = Get<OpenCall>(lib, "SimConnect_Open"); p.close = Get<CloseCall>(lib, "SimConnect_Close"); p.field = Get<FieldCall>(lib, "SimConnect_AddToFacilityDefinition"); p.ask = Get<AskCall>(lib, "SimConnect_RequestFacilityData");
                    p.near = Get<ListCall>(lib, "SimConnect_RequestFacilitiesList_EX1"); p.all = Get<ListCall>(lib, "SimConnect_RequestAllFacilities") ?? Get<ListCall>(lib, "SimConnect_RequestFacilitiesList"); p.next = Get<NextCall>(lib, "SimConnect_GetNextDispatch");
                    if (p.near == null) p.near = p.all;
                    if (p.open == null || p.close == null || p.field == null || p.ask == null || p.all == null || p.next == null) continue;
                    log("runways from the sim: using " + path); return p;
                }
                catch (Exception e) { log("runways from the sim: " + e.Message); }
            }
            log("runways from the sim: no newer SimConnect.dll on this PC. Using the list."); return null;
        }

        public bool Open() { return open(out h, "Landing Coach runways", IntPtr.Zero, 0, IntPtr.Zero, 0) == 0; }
        public void Close() { try { close(h); } catch (Exception) { } }
        public void Field(string name) { field(h, 1, name); }
        public int AskList(bool nearbyOnly) { return (nearbyOnly ? near : all)(h, 0, 1); }
        public int Ask(int request, string airport) { return ask(h, 1, (uint)request, airport, ""); }
        public byte[] Next()
        {
            IntPtr p; uint size; if (next(h, out p, out size) != 0 || p == IntPtr.Zero || size < 12) return null;
            byte[] b = new byte[Math.Max(size, 24)]; Marshal.Copy(p, b, 0, (int)size); return b;
        }
    }
}
