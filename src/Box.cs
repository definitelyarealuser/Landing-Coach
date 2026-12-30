// The box on screen, the demo flight and the program start.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LandingCoach
{
    // A made-up approach to Fullerton (KFUL) runway 24, flown with mistakes on purpose.
    public class Demo
    {
        readonly RunwayEnd rw; readonly bool ends;
        double d = 4.2; public double Clock; double lastH = -1;
        public Demo(RunwayEnd r, bool goodEnding) { rw = r; ends = goodEnding; }

        static double Mix(double x, double[] xs, double[] ys)
        {
            if (x >= xs[0]) return ys[0];
            for (int i = 1; i < xs.Length; i++) if (x >= xs[i]) { double k = (xs[i - 1] - x) / (xs[i - 1] - xs[i]); return ys[i - 1] + (ys[i] - ys[i - 1]) * k; }
            return ys[ys.Length - 1];
        }

        public Flight Step(double dt)
        {
            Clock += dt;
            double[] m = { 4.2, 3.7, 3.4, 3.0, 2.7, 2.2, 1.7, 1.2, 0.8, 0.2 };
            double hOff = Mix(d, m, new double[] { 20, 20, 20, 0, -60, -190, 0, 0, ends ? 0 : 30, ends ? 0 : 50 });
            double sOff = Mix(d, m, new double[] { 0, 2, 22, 22, 0, 0, 1, 0, ends ? 1 : 17, ends ? 0 : 18 });
            double side = Mix(d, m, new double[] { 0, 0, 0, -20, -60, -210, -170, 0, 0, 0 });
            double ias = Math.Max(65, Math.Min(90, 65 + (d - 1.5) * 10)) + sOff;
            if (d < 0.05) ias = Math.Max(48, 65 + (d - 0.05) * 170);
            double h = d * 318.4 + hOff;
            if (d < 0.08) h = Math.Max(0, 25.5 * Math.Pow(Math.Max(0, (d + 0.08) / 0.16), 1.6));
            bool ground = h <= 0;
            if (ground) ias = Math.Max(0, 48 - (-0.08 - d) * 260);
            d -= Math.Max(2, ias) / 3600 * dt;
            Flight f = new Flight();
            f.Title = "Demo Cessna 172"; f.CgHeight = 4;
            double hd = rw.Heading * Math.PI / 180, along = rw.Aim / 6076.12 - d, sd = side / 6076.12;
            f.Lat = rw.Lat + (along * Math.Cos(hd) - sd * Math.Sin(hd)) / 60;
            f.Lon = rw.Lon + (along * Math.Sin(hd) + sd * Math.Cos(hd)) / 60 / Math.Cos(rw.Lat * Math.PI / 180);
            f.Alt = rw.AimElev + h + 4; f.Ias = ias; f.Gs = ias;
            f.Vs = lastH < 0 ? -ias * 5.3 : Math.Max(-1500, (h - lastH) / dt * 60); lastH = h;
            f.Track = rw.Heading; f.Flaps = d < 2.9 ? 30 : 10; f.OnGround = ground;
            f.PitchUp = (f.Flaps > 20 ? -3 : 0) - sOff * 0.2 + (d < 0.08 ? 8 : 0);
            return f;
        }
        public bool Done { get { return ends ? Clock > 330 : d < 0.38; } }
    }

    public class Box : Form
    {
        const float W = 310, TallH = 392, ShortH = 108, PlanH = 40, CueH = 68, StepH = 112;
        bool steps = true;                          // preference: show the action suggestions
        bool words;                                 // preference: show the instruction line
        readonly double[] pos = new double[5];
        readonly SimLink sim = new SimLink();
        Coach coach; readonly Runways runways; readonly string dir;
        readonly Flight flight = new Flight();
        readonly Timer timer = new Timer();
        readonly Stopwatch watch = Stopwatch.StartNew();
        View view = new View();
        Demo demo; int demoPart;
        readonly Updater updater; Updater.Release found; ToolStripMenuItem updateItem;
        volatile string news; volatile int newsCount; volatile string ready; volatile bool busy; bool closing; volatile int misses; int shownCount; double newsUntil, checkedAt, nextCheck = 3;
        string noted = ""; double noteAt;
        double last, lastFresh, nextTry, demoPause;
        float scale = 1; bool tall; Point grab; int mode; float grabScale;

        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, uint flags);
        [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
        double topAt; int screenState = -1;

        // A full screen sim can climb over other windows. Put the box back on top every half second,
        // without moving it or taking the keyboard from the sim.
        void StayOnTop(double now)
        {
            if (now < topAt || (ContextMenuStrip != null && ContextMenuStrip.Visible) || !IsHandleCreated) return;
            topAt = now + 0.5;
            try
            {
                SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x0200 | 0x0400);
                if (prefs != null && !prefs.IsDisposed) SetWindowPos(prefs.Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x0400);
                int s; if (SHQueryUserNotificationState(out s) == 0 && (s == 3) != (screenState == 3))
                {
                    if (s == 3) WriteLog("a game took over the whole screen. Windows won't draw the box over it in this mode");
                    else if (screenState == 3) WriteLog("the game gave the screen back");
                    screenState = s;
                }
            }
            catch (EntryPointNotFoundException) { topAt = double.MaxValue; }
            catch (DllNotFoundException) { topAt = double.MaxValue; }
        }

        public Box(string folder, bool startDemo)
        {
            dir = folder;
            FormBorderStyle = FormBorderStyle.None; TopMost = true; ShowInTaskbar = true; DoubleBuffered = true;
            StartPosition = FormStartPosition.Manual; Text = "Landing Coach"; BackColor = Hex("191919");
            Fleet.Load(Path.Combine(dir, "planes.txt"));
            runways = Runways.Load(Path.Combine(dir, "runways.txt"));
            runways.UseHeights(dir);
            coach = NewCoach();
            sim.Log = WriteLog;
            using (Graphics g = CreateGraphics()) scale = g.DpiX / 96f;
            Rectangle a = Screen.PrimaryScreen.WorkingArea; Location = new Point(a.Right - (int)(W * scale) - 30, a.Top + 60);
            Steps.SetResponse(3); LoadSettings(); Fit();
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("Open my landings folder", null, delegate { string p = Path.Combine(dir, "landings"); Directory.CreateDirectory(p); Process.Start(p); });
            menu.Items.Insert(0, new ToolStripMenuItem("Preferences...", null, delegate { ShowPreferences(); }));
            planItem = new ToolStripMenuItem(PlanLabel, null, delegate { PlanClick(); }); menu.Items.Insert(0, planItem);
            updater = new Updater(dir);
            updateItem = new ToolStripMenuItem("Check for updates (this is version " + Updater.Version + ")"); updateItem.Click += delegate { UpdateClick(); };
            menu.Items.Add(updateItem);
            menu.Items.Add("Close Landing Coach", null, delegate { Close(); });
            ContextMenuStrip = menu;
            if (startDemo) StartDemo();
            timer.Interval = 50; timer.Tick += delegate { Tick(); if (!closing) { Glide(); StayOnTop(watch.Elapsed.TotalSeconds); if (prefs != null && !prefs.IsDisposed) prefs.Invalidate(); } }; timer.Start();
        }

        // ---- Preferences: every change shows on the box right away and is saved ----
        Prefs prefs;
        void ShowPreferences()
        {
            if (prefs != null && !prefs.IsDisposed) { prefs.BringToFront(); return; }
            prefs = new Prefs(scale);
            Prefs.Item size = Prefs.Slide("Box size", "Smaller", "Bigger", 0, 20, delegate { return (int)Math.Round((Math.Min(2.7f, scale) - 0.7f) * 10); }, delegate(int v) { scale = 0.7f + v * 0.1f; Changed(); });
            prefs.Add(Prefs.Toggle("Action suggestions", "The throttle, nose and turn boxes", delegate { return steps; }, delegate(bool on) { steps = on; Changed(); }));
            prefs.Add(Prefs.Slide("How often suggestions change", "Less often", "More often", 1, 5, delegate { return Steps.Response; }, delegate(int v) { Steps.SetResponse(v); Changed(); }));
            prefs.Add(Prefs.Toggle("Written instructions", "A line of text when suggestions are off", delegate { return words; }, delegate(bool on) { words = on; Changed(); }));
            prefs.Add(size);
            prefs.Add(Prefs.Buttons("Demos", null, new Func<string>[] { delegate { return Playing(0) ? "Stop" : "Landing"; }, delegate { return Playing(1) ? "Stop" : "Go-around"; } }, new Action[] { delegate { PlayDemo(0); }, delegate { PlayDemo(1); } }));
            updateNote = "";
            prefs.Add(Prefs.Buttons("Check for updates", delegate { return "Version " + Updater.Version + (updateNote == "" ? "" : ". " + updateNote); },
                new Func<string>[] { delegate { return found == null ? (busy ? "Checking" : "Check") : busy ? "Updating" : "Update"; } }, new Action[] { delegate { UpdateClick(); } }));
            prefs.Reset = delegate { steps = true; words = false; Steps.SetResponse(3); using (Graphics g = CreateGraphics()) scale = g.DpiX / 96f; Changed(); };
            prefs.Arrange(new Rectangle(Location, Size), Screen.FromControl(this).WorkingArea);
            prefs.Show(this);
        }
        void Changed() { Fit(); Invalidate(); SaveSettings(); }

        // Clicking the box never takes the keyboard away from the sim.
        protected override CreateParams CreateParams { get { CreateParams p = base.CreateParams; p.ExStyle |= 0x08000000; return p; } }
        protected override bool ShowWithoutActivation { get { return true; } }

        Coach NewCoach() { return new Coach(runways, Path.Combine(dir, "landings")); }

        public static RunwayEnd DemoRunway(Runways r)
        {
            foreach (RunwayEnd e in r.Near(33.872, -117.98)) if (e.Airport == "KFUL" && e.Name == "24") return e;
            throw new InvalidDataException("runways.txt is damaged");
        }

        // demoLoop: the "Play Demo" file plays both over and over. From Preferences, each plays once and then the box goes back to the sim.
        bool demoLoop;
        void StartDemo() { demoLoop = true; demoPart = 0; NextDemo(); }
        void PlayDemo(int which) { bool same = Playing(which); StopDemo(); if (same) return; coach.Finish(); demoLoop = false; demoPart = which; NextDemo(); }
        bool Playing(int which) { return demo != null && (demoPart - 1) % 2 == which; }
        void StopDemo() { if (demo == null) return; demo = null; coach = NewCoach(); coach.Goal = kept; }
        Destination kept;                                   // your chosen runway, put back after a demo
        void NextDemo() { if (demo == null) kept = coach.Goal; coach = new Coach(runways, null); demo = new Demo(DemoRunway(runways), demoPart % 2 == 0); demoPart++; demoPause = 0; }

        // ---- Updates ----
        // Really flying one: not paused, not on the setup screen, and the sim is still sending.
        bool OnApproach { get { return demo == null && coach.Rw != null && !coach.Paused && sim.Connected && watch.Elapsed.TotalSeconds - lastFresh < 3; } }
        bool Offer { get { return found != null && !busy && !OnApproach && !tall; } }

        // A short notice. It shows in every state, on an approach too.
        void Say(string s, string brief) { updateNote = brief; news = s; newsCount++; }
        volatile string updateNote = "";                 // the same news, short enough for Preferences

        void Look(bool asked)
        {
            if (busy) return; busy = true;
            if (asked) Say("Checking for updates.", "");
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    Updater.Release r = updater.Latest(); misses = 0;
                    if (r.Number > Updater.Version) { found = r; if (asked) Say("Version " + r.Number + " is ready.", "Version " + r.Number + " is ready."); } else if (asked) Say("You're on the latest version: " + Updater.Version + ".", "That's the latest.");
                }
                catch (Exception e) { misses++; WriteLog("update check: " + e.Message); if (asked) Say("Couldn't check for updates.", "Couldn't check."); }
                busy = false;
            });
        }

        void UpdateClick()
        {
            if (busy) return;
            if (OnApproach) { if (found == null) Look(true); else Say("Version " + found.Number + " is ready. Land first.", "Land first."); return; }
            if (found == null) { Look(true); return; }
            Updater.Release r = found; busy = true; Say("Updating to version " + r.Number + ".", "");
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try { ready = updater.Prepare(r); }
                catch (Exception e) { WriteLog("update: " + e.Message); bool early = e.Message.StartsWith("The update is still"); Say(early ? "Not ready yet. Try again in 5 minutes." : "Update failed. Nothing was changed.", early ? "Try in 5 minutes." : "Update failed."); busy = false; }
            });
        }

        void FinishUpdate()
        {
            string side = ready;
            if (OnApproach) return;                      // wait until you've landed
            ready = null;
            try { updater.Swap(found, side); }
            catch (Exception e) { WriteLog("update: " + e.Message); Say("Update failed. Nothing was changed.", "Update failed."); busy = false; return; }
            WriteLog("updated to version " + found.Number);
            ProcessStartInfo p = new ProcessStartInfo(Path.Combine(dir, "LandingCoach.exe")); p.WorkingDirectory = dir; p.UseShellExecute = false;
            closing = true; sim.Close(); if (real != null) real.Close(); runways.SaveSim(); Process.Start(p); Close();
        }

        void Tick()
        {
            if (closing) return;
            if (ready != null) { FinishUpdate(); if (closing) return; }
            double now = watch.Elapsed.TotalSeconds, dt = Math.Min(0.5, now - last); last = now;
            if (now > nextCheck && !busy)
            {
                // Every six hours, or sooner after a failed try: 1, 2, 4, 8 minutes and so on.
                nextCheck = now + 60; checkedAt = now; Look(false);
            }
            else if (!busy && checkedAt > 0 && now > checkedAt + 1)
            {
                nextCheck = checkedAt + (misses == 0 ? 6 * 3600 : Math.Min(3600, 60 * Math.Pow(2, Math.Min(misses, 7) - 1))); checkedAt = 0;
            }
            updateItem.Text = found != null ? "Update to version " + found.Number : "Check for updates (this is version " + Updater.Version + ")";
            if (newsCount != shownCount) { shownCount = newsCount; newsUntil = now + 6; }
            if (demo != null)
            {
                if (demoPause > 0) { demoPause -= dt; if (demoPause <= 0) { if (demoLoop) NextDemo(); else StopDemo(); } return; }
                // The approach plays at double speed.
                View v = view;
                for (int i = 0; i < 2; i++) v = coach.Update(demo.Step(dt), dt);
                if (!v.Left.StartsWith("Demo")) v.Left = "Demo: " + v.Left;
                Show(v);
                if (demo.Done) demoPause = 6;
                return;
            }
            if (!sim.Connected)
            {
                if (now >= nextTry) { nextTry = now + 3; sim.Connect(); lastFresh = now; }
                if (!sim.Connected) { View w = new View(); w.Cue = sim.Problem != "" ? sim.Problem : "Waiting for the sim to start."; Show(w); return; }
            }
            // On a new plane, when coaching starts or stops, and every two minutes in between.
            string state = flight.Title + (coach.Rw == null) + coach.Paused;
            if (flight.Title != "" && lastFresh > now - 1 && (state != noted && now > noteAt + 3 || now > noteAt + 120)) { noted = state; noteAt = now; WriteLog(coach.Why(flight)); }
            RealRunways(now); PlanTick(now);
            if (sim.Poll(flight)) { double step = Math.Min(0.5, now - lastFresh); lastFresh = now; Show(coach.Update(flight, step)); }
            else if (now - lastFresh > 3) { View w = new View(); w.Cue = "Sim is paused or loading."; Show(w); }
        }

        // The sim's own runways, for the airports around you.
        SimRunways real; bool realTried; double saveAt;
        void RealRunways(double now)
        {
            if (!realTried) { realTried = true; SimPipe p = SimPipe.Find(dir, WriteLog); if (p != null) real = new SimRunways(p, WriteLog); }
            if (real == null || flight.Title == "" || Math.Abs(flight.Lat) < 0.2 && Math.Abs(flight.Lon) < 0.2) return;       // the menu sits at 0, 0
            real.Step(now, flight.Lat, flight.Lon);
            for (int i = 0; i < 2 && real.Ready.Count > 0; i++)
            {
                KeyValuePair<string, List<SimRunway>> a = real.Ready.Dequeue(); string note = runways.PutSim(a.Key, a.Value, true); if (note != null) WriteLog(note);
                if (saveAt == 0) saveAt = now + 20;
            }
            coach.Refresh();
            if (saveAt > 0 && now > saveAt && coach.Rw == null) { saveAt = 0; runways.SaveSim(); }
        }

        // ---- The runway from your flight plan ----
        ToolStripMenuItem planItem; double planBy, stampAt; string planFile; DateTime planStamp;
        string PlanLabel { get { return coach.Goal == null ? "Use flight plan runway" : "Coach any runway"; } }
        // The button sits under the idle message while a flight is running.
        bool PlanRow { get { return demo == null && !tall && view.Kind == "message" && view.Level == 0 && flight.Title != "" && sim.Connected; } }

        void PlanClick()
        {
            if (demo != null) return;
            if (coach.Goal != null) { coach.Goal = null; Say("OK. I'll coach any runway you line up with.", ""); return; }
            if (!sim.Connected) { Say("Start the sim and load a flight first.", ""); return; }
            sim.AskPlan(); planBy = watch.Elapsed.TotalSeconds + 1.5;
        }

        void PlanTick(double now)
        {
            if (planItem.Text != PlanLabel) planItem.Text = PlanLabel;
            if (planBy > 0 && (sim.PlanPath != null || now > planBy))
            {
                planBy = 0; string f = sim.PlanPath;
                f = PlanFile.Find(f) ?? PlanFile.Newest();
                WriteLog("flight plan: the sim says \"" + sim.PlanPath + "\", reading " + (f ?? "nothing"));
                if (f == null) Say("No flight plan found. Load one in the sim first.", ""); else UsePlan(f, true);
            }
            // A new flight or a changed plan rewrites the file. Follow it, so an old destination never sticks around.
            if (coach.Goal != null && planFile != null && now > stampAt)
            {
                stampAt = now + 5;
                try { if (File.GetLastWriteTimeUtc(planFile) != planStamp) UsePlan(planFile, false); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        void UsePlan(string f, bool asked)
        {
            Destination d;
            try { DateTime at = File.GetLastWriteTimeUtc(f); d = PlanFile.Read(f); planFile = f; planStamp = at; stampAt = 0; }
            catch (Exception e) { WriteLog("flight plan: " + e.Message); if (asked) Say("Couldn't read the flight plan. Try again.", ""); return; }
            if (d != null && d.Same(coach.Goal)) return;
            coach.Goal = d; WriteLog("flight plan: destination " + (d == null ? "none" : d.Name));
            if (d == null) { Say(asked ? "Your flight plan has no destination airport." : "New plan has no destination. Coaching any runway.", ""); return; }
            if (real != null) real.Want(d.Airport);
            Say(d.Runway != null ? "Set to " + d.Name + " from your flight plan." : "Set to " + d.Airport + ", any runway. Your plan doesn't name one.", "");
        }

        public void Show(View v)
        {
            if (news != null && watch.Elapsed.TotalSeconds < newsUntil)
            {
                // Big when the box is idle. In the header when it's coaching, so it never covers the sliders.
                if (v.Kind == "message" && v.Level == 0) { v.Left = "Landing coach"; v.Cue = news; } else { v.Left = news; v.Right = ""; }
            }
            view = v; tall = v.Kind == "sliders" || v.Kind == "goaround";
            if (fitted != High) Fit();
            bool lit = v.Level > 0; foreach (Tile t in v.Tiles) if (t.Level > 0) lit = true;
            double o = lit ? 1.0 : 0.82;        // see-through when nothing needs you
            if (Math.Abs(Opacity - o) > 0.01) Opacity = o;
            Invalidate();
        }

        float High { get { return tall ? TallH + (Panel ? StepH : words ? CueH : 0) : ShortH + (PlanRow ? PlanH : 0); } }
        bool Panel { get { return steps && tall && view.Steps != null; } }
        float fitted;
        void Fit() { fitted = High; ClientSize = new Size((int)Math.Round(W * scale), (int)Math.Round(High * scale)); if (IsHandleCreated && mode == 0) KeepOnScreen(); }
        // The box grows when the steps appear. Slide it up if that would push it off the bottom.
        void KeepOnScreen() { Rectangle a = Screen.FromControl(this).Bounds; if (Bottom > a.Bottom && Height <= a.Height) Top = a.Bottom - Height; }

        // Slides the markers smoothly to their new spots.
        void Glide()
        {
            bool moved = false;
            for (int i = 0; i < view.Tiles.Count; i++)
            {
                double to = Math.Max(-4, Math.Min(4, view.Tiles[i].Pos)), gap = to - pos[i];
                if (Math.Abs(gap) > 0.01) { pos[i] += gap * 0.3; moved = true; }
            }
            if (moved) Invalidate();
        }

        // ---- Drawing ----
        static Color Hex(string s) { return ColorTranslator.FromHtml("#" + s); }
        static readonly Color[] Fill = { Hex("2C2C2C"), Hex("EF9F27"), Hex("A32D2D") };
        static readonly Color[] Ink = { Hex("EFEFEF"), Hex("412402"), Hex("FFFFFF") };
        static readonly Color[] BlockFill = { Color.Empty, Hex("412402"), Hex("FFFFFF") };
        static readonly Color[] BlockInk = { Color.Empty, Hex("FAEEDA"), Hex("791F1F") };

        static void Block(Graphics g, Color c, float x, float y, float w, float h, float r)
        {
            using (GraphicsPath p = new GraphicsPath())
            using (SolidBrush b = new SolidBrush(c))
            {
                float q = r * 2;
                p.AddArc(x, y, q, q, 180, 90); p.AddArc(x + w - q, y, q, q, 270, 90);
                p.AddArc(x + w - q, y + h - q, q, q, 0, 90); p.AddArc(x, y + h - q, q, q, 90, 90);
                p.CloseFigure(); g.FillPath(b, p);
            }
        }

        static void Words(Graphics g, string s, float px, bool bold, Color c, float x, float y, float w, float h, StringAlignment al, bool wrap)
        {
            using (Font f = new Font("Segoe UI", px, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
            using (SolidBrush b = new SolidBrush(c))
            using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic))
            {
                sf.Alignment = al; sf.LineAlignment = StringAlignment.Center;
                if (!wrap) sf.FormatFlags |= StringFormatFlags.NoWrap;
                g.DrawString(s, f, b, new RectangleF(x, y, w, h), sf);
            }
        }

        static Pen Round(Color c, float w) { Pen p = new Pen(c, w); p.StartCap = p.EndCap = LineCap.Round; p.LineJoin = LineJoin.Round; return p; }

        // Go around: power up and climb.
        static void Arrow(Graphics g, Color c, float x, float y, float r)
        {
            using (Pen p = Round(c, r * 0.28f))
            {
                g.DrawLine(p, x, y + r, x, y - r * 0.9f);
                g.DrawLines(p, new PointF[] { new PointF(x - r * 0.75f, y - r * 0.2f), new PointF(x, y - r), new PointF(x + r * 0.75f, y - r * 0.2f) });
            }
        }

        // One step: white means do it, gray means leave it alone.
        static void Step(Graphics g, int way, string text, float x, float y)
        {
            Color ink = way != 0 ? Hex("191919") : Hex("B3B3B3"); float cx = x + 70, cy = y + 24;
            Block(g, way != 0 ? Color.White : Fill[0], x, y, 140, 70, 8);
            using (Pen p = Round(ink, 5))
            {
                way = Math.Sign(way);
                if (way == 0) g.DrawLine(p, cx - 10, cy, cx + 10, cy);
                else { g.DrawLine(p, cx, cy - 13, cx, cy + 13); g.DrawLines(p, new PointF[] { new PointF(cx - 10, cy - way * 3), new PointF(cx, cy - way * 13), new PointF(cx + 10, cy - way * 3) }); }
            }
            Words(g, text, 14, way != 0, ink, x, y + 44, 140, 22, StringAlignment.Center, false);
        }

        // Eyes outside.
        static void Eye(Graphics g, float x, float y)
        {
            using (GraphicsPath p = new GraphicsPath())
            using (Pen n = Round(Ink[0], 4))
            using (SolidBrush b = new SolidBrush(Ink[0]))
            {
                p.AddBezier(x - 32, y, x - 14, y - 25, x + 14, y - 25, x + 32, y); p.AddBezier(x + 32, y, x + 14, y + 25, x - 14, y + 25, x - 32, y);
                p.CloseFigure(); g.DrawPath(n, p); g.FillEllipse(b, x - 9, y - 9, 18, 18);
            }
        }

        static readonly Color[] ScaleLine = { Hex("878787"), Hex("854F0B"), Hex("F09595") };
        static readonly Color[] Band = { Hex("B3B3B3"), Hex("412402"), Hex("FFFFFF") };
        static readonly Color[] SlotEdge = { Hex("878787"), Hex("412402"), Hex("FFFFFF") };

        static void Framed(Graphics g, Color edge, Color fill, float x, float y, float w, float h, float r)
        {
            Block(g, edge, x, y, w, h, r); Block(g, fill, x + 2, y + 2, w - 4, h - 4, r - 2);
        }

        // The target number wears the same outline as the slot it belongs to.
        static void Chip(Graphics g, Tile t, float x, float y, float w)
        {
            int L = t.Level;
            if (L == 0) Framed(g, SlotEdge[0], Fill[0], x, y, w, 26, 6); else Block(g, BlockFill[L], x, y, w, 26, 6);
            Words(g, t.Target, L > 0 ? 19 : 15, L > 0, L > 0 ? BlockInk[L] : Ink[0], x, y, w, 26, StringAlignment.Center, false);
        }

        // The marker is a number tag on a fixed scale, like the vertical speed pointer on a glass cockpit. Its tip points at where you are.
        // Thick band: the target zone, with a notch at the target itself. A slider changes color when the tip leaves the band.
        static void NumberTag(Graphics g, int L, string value, PointF[] shape, float x, float y, float w, float h)
        {
            using (SolidBrush br = new SolidBrush(L == 1 ? Ink[1] : Color.White)) g.FillPolygon(br, shape);
            Words(g, value, 14, true, Fill[L], x - 4, y, w + 8, h, StringAlignment.Center, false);
        }

        void Slider(Graphics g, Tile t, int i, float top)
        {
            float s = (float)pos[i]; bool aim = t.Target != "";
            // Amber exactly while the drawn marker is outside the band, nothing else. Red still means act now.
            int L = t.Level > 1 ? 2 : aim && Math.Abs(s) > 1 ? 1 : 0;
            using (Pen scaleLine = new Pen(ScaleLine[L], 2)) using (Pen notch = new Pen(Ink[L], 2)) using (SolidBrush band = new SolidBrush(Band[L]))
            {
                if (i < 4)
                {
                    float x = 12 + i * 73, w = 67, mid = top + 121, lx = x + 11;
                    Block(g, Fill[L], x, top, w, 256, 8);
                    Words(g, t.Label, 12, false, Ink[L], x, top + 5, w, 17, StringAlignment.Center, false);
                    g.DrawLine(scaleLine, lx, mid - 92, lx, mid + 92); g.DrawLine(scaleLine, x + 4, mid - 91, lx + 1, mid - 91); g.DrawLine(scaleLine, x + 4, mid + 91, lx + 1, mid + 91);
                    if (aim) { g.FillRectangle(band, lx - 3, mid - 21, 6, 42); g.DrawLine(notch, x + 2, mid, lx - 3, mid); }
                    float y = mid - s * 21, l = x + 24, r = x + w - 1;
                    NumberTag(g, L, t.Value, new PointF[] { new PointF(x + 16, y), new PointF(l, y - 12), new PointF(r, y - 12), new PointF(r, y + 12), new PointF(l, y + 12) }, l, y - 12, r - l, 24);
                    if (aim) Chip(g, t, x + 6, top + 224, w - 12);
                    return;
                }
                float ty = top + 262, ly = ty + 46, c = 155;
                Block(g, Fill[L], 12, ty, 286, 84, 8);
                Words(g, t.Label, 12, false, Ink[L], 22, ty + 6, 90, 26, StringAlignment.Near, false);
                if (!aim) { Words(g, "Learned after you land here", 14, false, Ink[0], 22, ty + 36, 266, 26, StringAlignment.Center, false); return; }
                Chip(g, t, 235, ty + 6, 55);
                g.DrawLine(scaleLine, c - 126, ly, c + 126, ly); g.DrawLine(scaleLine, c - 125, ly - 7, c - 125, ly + 1); g.DrawLine(scaleLine, c + 125, ly - 7, c + 125, ly + 1);
                g.FillRectangle(band, c - 30, ly - 3, 60, 6); g.DrawLine(notch, c, ly - 10, c, ly - 3);
                float tx = c + Math.Max(-112, Math.Min(112, s * 30));
                NumberTag(g, L, t.Value, new PointF[] { new PointF(tx, ly + 5), new PointF(tx + 7, ly + 11), new PointF(tx + 28, ly + 11), new PointF(tx + 28, ly + 33), new PointF(tx - 28, ly + 33), new PointF(tx - 28, ly + 11), new PointF(tx - 7, ly + 11) }, tx - 28, ly + 11, 56, 22);
            }
        }

        protected override void OnPaint(PaintEventArgs e) { Draw(e.Graphics); }

        void Draw(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.ScaleTransform(scale, scale);
            float hgt = High; View v = view;
            g.Clear(v.Level == 2 ? Hex("E24B4A") : Hex("444444"));
            using (SolidBrush b = new SolidBrush(Hex("191919"))) g.FillRectangle(b, 4, 4, W - 8, hgt - 8);
            Words(g, v.Left, 13, false, Hex("D1D1D1"), 14, 9, v.Right == "" && !Offer ? 282 : 200, 20, StringAlignment.Near, false);
            if (Offer) { Block(g, Hex("185FA5"), 226, 8, 70, 21, 6); Words(g, "Update", 13, true, Color.White, 226, 8, 70, 21, StringAlignment.Center, false); }
            else Words(g, v.Right, 13, false, Hex("D1D1D1"), 160, 9, 136, 20, StringAlignment.Far, false);
            float top = 32;
            if (Panel && v.Kind == "sliders")
            {
                Step(g, v.Steps.Throttle, v.Steps.ThrottleText, 12, top); Step(g, v.Steps.Nose, v.Steps.NoseText, 158, top);
                bool go = v.Steps.Turn != 0;
                Block(g, go ? Color.White : Fill[0], 12, top + 76, 286, 30, 8);
                Words(g, v.Steps.TurnText, 15, go, go ? Hex("191919") : Hex("B3B3B3"), 12, top + 76, 286, 30, StringAlignment.Center, false);
                top += StepH;
            }
            else if (v.Kind == "message" || (words && tall && !Panel) || (words && v.Kind != "sliders" && !tall))
            {
                Block(g, Fill[v.Level], 12, top, 286, 62, 8);
                Words(g, v.Cue, 16, true, Ink[v.Level], 23, top + 2, 266, 58, StringAlignment.Near, true);
                top += CueH;
            }
            if (v.Kind == "goaround") { Block(g, Fill[2], 12, top, 286, hgt - top - 12, 8); bool say = v.Short != null;             // the reason shows even with suggestions off
                Words(g, "Go around", 32, true, Color.White, 24, top + 12, 262, 44, StringAlignment.Center, false);
                // The arrow fills the space between the title and whatever is below it.
                float from = top + 66, to = hgt - (say ? 170 : 88), r = Math.Min(90, (to - from) / 2.28f); Arrow(g, Color.White, 155, (from + to) / 2, r);
                if (say) Words(g, v.Short, 24, true, Color.White, 24, hgt - 160, 262, 76, StringAlignment.Center, true);
                Framed(g, Color.White, Fill[2], 24, hgt - 72, 262, 48, 8); Words(g, "Ignore", 18, true, Color.White, 24, hgt - 72, 262, 48, StringAlignment.Center, false); }
            else if (!words && v.Kind != "sliders" && v.Kind != "message")
            {
                Block(g, Fill[0], 12, 32, 286, 62, 8);
                if (steps && v.Short != null) Words(g, v.Short, 19, true, Ink[0], 20, 32, 270, 62, StringAlignment.Center, true);
                else if (v.Kind == "climb") Arrow(g, Ink[0], 155, 63, 22);
                else if (v.Kind == "eyes") Eye(g, 155, 63);
                else if (v.Kind == "landed") using (Pen p = Round(Ink[0], 6)) g.DrawLines(p, new PointF[] { new PointF(139, 64), new PointF(150, 75), new PointF(172, 51) });
            }
            if (PlanRow) { Framed(g, Hex("878787"), Fill[0], 12, ShortH - 8, 286, 34, 8); Words(g, PlanLabel, 15, true, Ink[0], 12, ShortH - 8, 286, 34, StringAlignment.Center, false); }
            if (v.Kind == "sliders") for (int i = 0; i < v.Tiles.Count; i++) Slider(g, v.Tiles[i], i, top);
            using (Pen p = new Pen(Hex("878787"), 1.5f)) { g.DrawLine(p, W - 6, hgt - 14, W - 14, hgt - 6); g.DrawLine(p, W - 6, hgt - 10, W - 10, hgt - 6); }
        }

        // ---- Drag to move, drag the bottom-right corner to resize ----
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (view.Kind == "goaround" && e.X > 24 * scale && e.X < 286 * scale && e.Y > (High - 72) * scale && e.Y < (High - 24) * scale) { coach.IgnoreGoAround(); return; }
            if (Offer && e.X > 222 * scale && e.Y < 32 * scale) { UpdateClick(); return; }
            if (PlanRow && e.X > 12 * scale && e.X < 298 * scale && e.Y > (ShortH - 8) * scale && e.Y < (ShortH + 26) * scale) { PlanClick(); return; }
            int c = (int)(24 * scale); mode = e.X > ClientSize.Width - c && e.Y > ClientSize.Height - c ? 2 : 1;
            grab = mode == 2 ? MousePosition : e.Location; grabScale = scale;
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (mode == 1) Location = new Point(Left + e.X - grab.X, Top + e.Y - grab.Y);
            if (mode == 2) { scale = Math.Max(0.7f, Math.Min(4f, grabScale + (MousePosition.X - grab.X) / W)); Fit(); Invalidate(); }
        }
        protected override void OnMouseUp(MouseEventArgs e) { mode = 0; SaveSettings(); }

        string SettingsFile { get { return Path.Combine(dir, "settings.txt"); } }
        void SaveSettings() { try { File.WriteAllText(SettingsFile, string.Format(CultureInfo.InvariantCulture, "{0} {1} {2:0.000} {3} {4} {5}", Left, Top, scale, words ? 1 : 0, steps ? 1 : 0, Steps.Response)); } catch (Exception) { } }
        void LoadSettings()
        {
            try
            {
                string[] p = File.ReadAllText(SettingsFile).Split(' ');
                Point q = new Point(int.Parse(p[0], CultureInfo.InvariantCulture), int.Parse(p[1], CultureInfo.InvariantCulture));
                foreach (Screen s in Screen.AllScreens) if (s.WorkingArea.Contains(new Point(q.X + 40, q.Y + 20))) Location = q;
                scale = Math.Max(0.7f, Math.Min(4f, float.Parse(p[2], CultureInfo.InvariantCulture)));
                words = p.Length > 3 && p[3].Trim() == "1";
                steps = p.Length < 5 || p[4].Trim() != "0";
                Steps.SetResponse(p.Length > 5 ? int.Parse(p[5], CultureInfo.InvariantCulture) : 3);
            }
            catch (Exception) { }
        }
        void WriteLog(string s) { try { File.AppendAllText(Path.Combine(dir, "log.txt"), DateTime.Now.ToString("s") + "  " + s + "\r\n"); } catch (Exception) { } }
        protected override void OnFormClosed(FormClosedEventArgs e) { SaveSettings(); coach.Finish(); sim.Close(); if (real != null && !closing) { real.Close(); runways.SaveSim(); } base.OnFormClosed(e); }

        // For checking the drawing without a screen.
        public static void Picture(string dir, View v, string file)
        {
            using (Box b = new Box(dir, false))
            {
                b.timer.Stop(); b.scale = 2; b.words = false; for (int i = 0; i < v.Tiles.Count; i++) b.pos[i] = Math.Max(-4, Math.Min(4, v.Tiles[i].Pos)); b.view = v; b.tall = v.Kind == "sliders" || v.Kind == "goaround";
                using (Bitmap m = new Bitmap((int)(W * 2), (int)(b.High * 2)))
                using (Graphics g = Graphics.FromImage(m)) { b.Draw(g); m.Save(file); }
            }
        }

        [STAThread]
        public static void Main(string[] args)
        {
            try { SetProcessDPIAware(); } catch (Exception) { }
            Application.EnableVisualStyles();
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            try { Application.Run(new Box(dir, Array.IndexOf(args, "--demo") >= 0)); }
            catch (Exception e) { File.AppendAllText(Path.Combine(dir, "log.txt"), e + "\r\n"); MessageBox.Show(e.Message, "Landing Coach"); }
        }
    }
}
