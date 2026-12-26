// The Preferences window. Drawn to match the box. Works with the mouse, or Tab, arrow keys and Space.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace LandingCoach
{
    public class Prefs : Form
    {
        public class Item { public string Name, Note, Low, High; public int Min, Max; public Func<bool> On; public Action<bool> Turn; public Func<int> At; public Action<int> Move; }
        public static Item Toggle(string name, string note, Func<bool> on, Action<bool> turn) { Item i = new Item(); i.Name = name; i.Note = note; i.On = on; i.Turn = turn; return i; }
        public static Item Slide(string name, string low, string high, int min, int max, Func<int> at, Action<int> move) { Item i = new Item(); i.Name = name; i.Low = low; i.High = high; i.Min = min; i.Max = max; i.At = at; i.Move = move; return i; }

        const int W = 340, Head = 44, Pad = 12, Gap = 8, Foot = 56;
        readonly List<Item> items = new List<Item>(); readonly float s;
        public Action Reset;
        int focus = -1, dragging = -1; bool moving; Point grab;

        public Prefs(float scale)
        {
            s = Math.Max(1, Math.Min(2, scale));
            FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual; ShowInTaskbar = false; TopMost = true; DoubleBuffered = true; KeyPreview = true;
            Text = "Landing Coach preferences"; BackColor = Color.FromArgb(0x19, 0x19, 0x19);
        }
        public void Add(Item i) { items.Add(i); }

        static int Tall(Item i) { return i.At == null ? 62 : 84; }
        int Top_(int n) { int y = Head; for (int i = 0; i < n; i++) y += Tall(items[i]) + Gap; return y; }
        int High { get { return Top_(items.Count) + Foot; } }

        // Next to the box, on whichever side has room.
        public void Arrange(Rectangle box, Rectangle screen)
        {
            Size = new Size((int)(W * s), (int)(High * s));
            int x = box.Left - Width - 10; if (x < screen.Left) x = box.Right + 10; if (x + Width > screen.Right) x = screen.Right - Width;
            Location = new Point(Math.Max(screen.Left, x), Math.Max(screen.Top, Math.Min(box.Top, screen.Bottom - Height)));
        }

        static Color Hex(string h) { return ColorTranslator.FromHtml("#" + h); }
        static void Block(Graphics g, Color c, float x, float y, float w, float h, float r)
        {
            using (GraphicsPath p = new GraphicsPath()) using (SolidBrush b = new SolidBrush(c))
            { float d = r * 2; p.AddArc(x, y, d, d, 180, 90); p.AddArc(x + w - d, y, d, d, 270, 90); p.AddArc(x + w - d, y + h - d, d, d, 0, 90); p.AddArc(x, y + h - d, d, d, 90, 90); p.CloseFigure(); g.FillPath(b, p); }
        }
        static void Words(Graphics g, string t, float px, bool bold, Color c, float x, float y, float w, float h, StringAlignment al)
        {
            using (Font f = new Font("Segoe UI", px, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel)) using (SolidBrush b = new SolidBrush(c)) using (StringFormat sf = new StringFormat(StringFormatFlags.NoWrap))
            { sf.Alignment = al; sf.LineAlignment = StringAlignment.Center; g.DrawString(t, f, b, new RectangleF(x, y, w, h), sf); }
        }

        const float L = 34, R = W - 34;       // ends of a slider
        static float Spot(Item i) { return L + (R - L) * (Math.Max(i.Min, Math.Min(i.Max, i.At())) - i.Min) / (i.Max - i.Min); }

        public void Draw(Graphics g)
        {
            g.ScaleTransform(s, s); g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            Color ink = Hex("EFEFEF"), dim = Hex("B3B3B3");
            Words(g, "Preferences", 15, true, ink, Pad + 2, 6, 200, 32, StringAlignment.Near);
            using (Pen p = new Pen(ink, 2)) { g.DrawLine(p, W - 28, 16, W - 16, 28); g.DrawLine(p, W - 16, 16, W - 28, 28); }
            for (int n = 0; n < items.Count; n++)
            {
                Item i = items[n]; float y = Top_(n);
                Block(g, Hex("2C2C2C"), Pad, y, W - 2 * Pad, Tall(i), 8);
                if (n == focus) using (Pen p = new Pen(Hex("85B7EB"), 2)) g.DrawRectangle(p, Pad + 1, y + 1, W - 2 * Pad - 2, Tall(i) - 2);
                if (i.At == null)
                {
                    bool on = i.On();
                    Words(g, i.Name, 14, true, ink, Pad + 10, y + 9, 230, 22, StringAlignment.Near); Words(g, i.Note, 12, false, dim, Pad + 10, y + 32, 250, 20, StringAlignment.Near);
                    Block(g, on ? Color.White : Hex("5E5E5E"), W - 66, y + 19, 42, 24, 12); Block(g, on ? Hex("191919") : dim, on ? W - 45 : W - 63, y + 22, 18, 18, 9);
                    continue;
                }
                Words(g, i.Name, 14, true, ink, Pad + 10, y + 6, 280, 22, StringAlignment.Near);
                float my = y + 42;
                using (Pen p = new Pen(Hex("878787"), 2)) { g.DrawLine(p, L, my, R, my); if (i.Max - i.Min < 10) for (int k = 0; k <= i.Max - i.Min; k++) { float x = L + (R - L) * k / (i.Max - i.Min); g.DrawLine(p, x, my - 5, x, my + 5); } }
                float at = Spot(i); Block(g, Color.White, at - 9, my - 9, 18, 18, 9);
                Words(g, i.Low, 12, false, dim, Pad + 10, y + 58, 120, 18, StringAlignment.Near); Words(g, i.High, 12, false, dim, W - Pad - 130, y + 58, 120, 18, StringAlignment.Far);
            }
            float fy = High - Foot + 2; bool rf = focus == items.Count, cf = focus == items.Count + 1;
            Block(g, Hex("2C2C2C"), Pad, fy, 154, 40, 8); Words(g, "Reset to normal", 14, false, ink, Pad, fy, 154, 40, StringAlignment.Center);
            Block(g, Color.White, Pad + 162, fy, 154, 40, 8); Words(g, "Done", 14, true, Hex("191919"), Pad + 162, fy, 154, 40, StringAlignment.Center);
            if (rf || cf) using (Pen p = new Pen(Hex("85B7EB"), 2)) g.DrawRectangle(p, (rf ? Pad : Pad + 162) + 1, fy + 1, 152, 38);
        }
        protected override void OnPaint(PaintEventArgs e) { Draw(e.Graphics); }

        void Flip(Item i) { i.Turn(!i.On()); Invalidate(); }
        void SlideTo(Item i, float x) { int v = i.Min + (int)Math.Round((Math.Max(L, Math.Min(R, x)) - L) / (R - L) * (i.Max - i.Min)); if (v != i.At()) { i.Move(v); Invalidate(); } }
        void DoReset() { if (Reset != null) Reset(); Invalidate(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            float x = e.X / s, y = e.Y / s; focus = -1;
            if (y < Head) { if (x > W - 40) { Close(); return; } moving = true; grab = e.Location; return; }
            if (y >= High - Foot) { if (x < Pad + 158) DoReset(); else Close(); return; }
            for (int n = 0; n < items.Count; n++)
                if (y >= Top_(n) && y < Top_(n) + Tall(items[n])) { if (items[n].At == null) Flip(items[n]); else { dragging = n; SlideTo(items[n], x); } }
            Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (moving) Location = new Point(Left + e.X - grab.X, Top + e.Y - grab.Y);
            else if (dragging >= 0) SlideTo(items[dragging], e.X / s);
        }
        protected override void OnMouseUp(MouseEventArgs e) { moving = false; dragging = -1; }

        protected override bool ProcessCmdKey(ref Message m, Keys k)
        {
            int all = items.Count + 2; Item i = focus >= 0 && focus < items.Count ? items[focus] : null;
            if (k == Keys.Escape) { Close(); return true; }
            if (k == Keys.Tab || k == Keys.Down) focus = (focus + 1) % all;
            else if (k == (Keys.Tab | Keys.Shift) || k == Keys.Up) focus = focus <= 0 ? all - 1 : focus - 1;
            else if (k == Keys.Space || k == Keys.Enter) { if (focus == items.Count) DoReset(); else if (focus == items.Count + 1) { Close(); return true; } else if (i != null && i.At == null) Flip(i); }
            else if ((k == Keys.Left || k == Keys.Right) && i != null && i.At != null) i.Move(Math.Max(i.Min, Math.Min(i.Max, i.At() + (k == Keys.Right ? 1 : -1))));
            else return base.ProcessCmdKey(ref m, k);
            Invalidate(); return true;
        }
    }
}
