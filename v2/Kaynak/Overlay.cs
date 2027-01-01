using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.Windows.Automation;

namespace CrimsonEye {
  // Masaüstüne kaçan örümcekler: tüm ekranı kaplayan, tıklamaları geçiren, şeffaf bir katman.
  // Hiçbir dosyaya ya da uygulamaya dokunmaz. Pencere kapanınca katman da kaybolur.
  sealed class SpiderOverlay : Form {
    [StructLayout(LayoutKind.Sequential)] struct PT { public int x, y; public PT(int a,int b){x=a;y=b;} }
    [StructLayout(LayoutKind.Sequential)] struct SZ { public int cx, cy; public SZ(int a,int b){cx=a;cy=b;} }
    [StructLayout(LayoutKind.Sequential, Pack=1)] struct BLEND { public byte op, flags, alpha, fmt; }
    [StructLayout(LayoutKind.Sequential)] struct BIH {
      public int size, width, height; public short planes, bits; public int compression, imageSize, xppm, yppm, used, important;
    }
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref PT pos, ref SZ size, IntPtr src, ref PT srcPos, int key, ref BLEND b, int flags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BIH bih, uint usage, out IntPtr bits, IntPtr sec, uint off);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder sb, int n);

    class Leg { public int Side, I; public double Fx, Fy, Ox, Oy, Nx, Ny, U = 1; }
    class DeskIcon { public string Key; public Rectangle R; public bool Taken; public double Eaten; public Bitmap Shot, Patch; public List<PointF> Bites = new List<PointF>(); public List<float> BiteR = new List<float>(); }
    class Spider {
      public double X, Y, H, V, S, Timer, Cool, Burst, BurstT, Seed, Fang, Clock, BlinkT, Tx, Ty, Dx, Dy;
      public string State; public bool Big; public Leg[] Legs; public DeskIcon Food; public double Vx, Vy, Spin, Gx, Gy; public Hole Chew;
    }
    class Hole { public double X, Y, R, Grow, Age; public double[] Edge; public Bitmap Shot; }
    class Crack { public List<PointF[]> Lines = new List<PointF[]>(); public double Age, Grow; public float S; }
    class Bit { public double X, Y, Vx, Vy, Age, Rot, Spin; public Bitmap Img; public Color C; }

    static readonly double[] REST = {.55,1.12,1.92,2.6}, REACH = {6.6,5.6,5.0,6.2}, ROOT = {.5,.2,-.08,-.35};
    readonly Random rnd = new Random();
    readonly List<Spider> spiders = new List<Spider>();
    readonly List<Crack> cracks = new List<Crack>();
    readonly List<Bit> bits = new List<Bit>();
    readonly List<DeskIcon> icons = new List<DeskIcon>();
    readonly List<Hole> holes = new List<Hole>();
    Spider held; double heldVx, heldVy, lastMT; Point lastM;
    readonly object iconLock = new object();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    readonly Stopwatch clock = Stopwatch.StartNew();
    Rectangle vs; IntPtr dib, memDC, oldObj, bitsPtr; Bitmap canvas; Graphics g;
    double last, t, iconScanAt = -100, grabUntil = -1, grabX, grabY;
    Spider grabber; bool drewEmpty = true, scanning;
    public Color Accent = Color.FromArgb(255,57,46);
    public bool Grab = true;
    public int Count { get { return spiders.Count; } }

    public SpiderOverlay() {
      FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
      TopMost = true; vs = SystemInformation.VirtualScreen; Bounds = vs;
      timer.Interval = 16; timer.Tick += delegate { Tick(); };
    }
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams {
      get { var cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x80 | 0x8000000 | 0x8; return cp; } // boyalı piksellere tıklanabilir: örümceği tutabilirsin
    }
    void EnsureSurface() {
      if (canvas != null) return;
      var bih = new BIH(); bih.size = Marshal.SizeOf(typeof(BIH)); bih.width = vs.Width; bih.height = -vs.Height; bih.planes = 1; bih.bits = 32;
      IntPtr screen = GetDC(IntPtr.Zero);
      dib = CreateDIBSection(screen, ref bih, 0, out bitsPtr, IntPtr.Zero, 0);
      memDC = CreateCompatibleDC(screen); oldObj = SelectObject(memDC, dib);
      ReleaseDC(IntPtr.Zero, screen);
      canvas = new Bitmap(vs.Width, vs.Height, vs.Width * 4, PixelFormat.Format32bppPArgb, bitsPtr);
      g = Graphics.FromImage(canvas); g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighSpeed;
    }
    protected override void OnFormClosed(FormClosedEventArgs e) {
      timer.Stop();
      if (g != null) g.Dispose(); if (canvas != null) canvas.Dispose();
      if (memDC != IntPtr.Zero) { SelectObject(memDC, oldObj); DeleteDC(memDC); }
      if (dib != IntPtr.Zero) DeleteObject(dib);
      base.OnFormClosed(e);
    }

    // ---------------------------------------------------------------- dış dünya
    public void Clear() { spiders.Clear(); cracks.Clear(); bits.Clear(); holes.Clear(); held = null; grabUntil = -1;
      lock (iconLock) { foreach (var ic in icons) { ic.Eaten = 0; ic.Taken = false; ic.Bites.Clear(); ic.BiteR.Clear(); } } }
    public void Tear(Point p, double dx, double dy, double size) {
      Start();
      var c = new Crack(); c.S = (float)size;
      double outward = Math.Atan2(dy, dx);
      for (int k = 0; k < 7; k++) GrowCrack(c, p.X, p.Y, outward + (rnd.NextDouble() - .5) * 2.4, size * (2 + 4 * rnd.NextDouble()), 2);
      for (int k = 0; k < 4; k++) GrowCrack(c, p.X, p.Y, outward + Math.PI / 2 * (k % 2 == 0 ? 1 : -1) + (rnd.NextDouble() - .5) * .3, size * (2.5 + 3 * rnd.NextDouble()), 1);
      cracks.Add(c);
    }
    void GrowCrack(Crack c, double x, double y, double a, double len, int depth) {
      var pts = new List<PointF>(); pts.Add(new PointF((float)x, (float)y)); double L = 0;
      while (L < len) {
        a += (rnd.NextDouble() - .5) * .9; double st = c.S * (.12 + .18 * rnd.NextDouble());
        x += Math.Cos(a) * st; y += Math.Sin(a) * st; L += st; pts.Add(new PointF((float)x, (float)y));
        if (depth > 0 && rnd.NextDouble() < .16) GrowCrack(c, x, y, a + (rnd.NextDouble() < .5 ? -1 : 1) * (.5 + rnd.NextDouble() * .8), len * .45, depth - 1);
      }
      c.Lines.Add(pts.ToArray());
    }
    public void Arrive(Point p, double dx, double dy, double size, bool big) {
      Start();
      if (spiders.Count >= 8) return;
      var s = new Spider(); s.X = p.X; s.Y = p.Y; s.H = Math.Atan2(dy, dx); s.S = size * 1.15; s.Big = big;
      s.Dx = dx; s.Dy = dy; s.State = "escape"; s.Timer = 1.4; s.Cool = 2 + rnd.NextDouble() * 3; s.Seed = rnd.NextDouble() * 1000; s.BlinkT = 3;
      s.Tx = s.X + dx * 600; s.Ty = s.Y + dy * 600;
      s.Legs = new Leg[8]; int n = 0;
      for (int side = -1; side <= 1; side += 2) for (int i = 0; i < 4; i++) { var l = new Leg(); l.Side = side; l.I = i; var q = Ideal(s, side, i, 0); l.Fx = l.Ox = l.Nx = q.X; l.Fy = l.Oy = l.Ny = q.Y; s.Legs[n++] = l; }
      spiders.Add(s);
    }
    void Start() {
      EnsureSurface();
      if (!Visible) { Show(); }
      if (!timer.Enabled) { last = clock.Elapsed.TotalSeconds; timer.Start(); }
    }

    // ---------------------------------------------------------------- fareyle tut ve savur
    protected override void OnMouseDown(MouseEventArgs e) {
      if (e.Button != MouseButtons.Left) return;
      var p = new Point(e.X + vs.X, e.Y + vs.Y); Spider best = null; double bd = 1e9;
      foreach (var s in spiders) {
        var a = Pt(s, 1.1, 0); var b = Pt(s, -2.2, 0);
        double d = SegDist(p.X, p.Y, a.X, a.Y, b.X, b.Y);
        if (d < s.S * 1.25 && d < bd) { bd = d; best = s; }
      }
      if (best == null) return;
      held = best; best.State = "held"; best.Gx = best.X - p.X; best.Gy = best.Y - p.Y;
      if (grabber == best) { grabber = null; grabUntil = -1; }
      if (best.Food != null) { best.Food.Taken = false; best.Food = null; }
      lastM = p; lastMT = t; heldVx = heldVy = 0; Capture = true;
    }
    protected override void OnMouseMove(MouseEventArgs e) {
      if (held == null) return;
      var p = new Point(e.X + vs.X, e.Y + vs.Y); double dt = Math.Max(.004, t - lastMT);
      heldVx = heldVx * .5 + (p.X - lastM.X) / dt * .5; heldVy = heldVy * .5 + (p.Y - lastM.Y) / dt * .5;
      lastM = p; lastMT = t;
    }
    protected override void OnMouseUp(MouseEventArgs e) {
      if (held == null) return;
      held.State = "flung"; held.Vx = heldVx; held.Vy = heldVy;
      double sp = Math.Sqrt(heldVx * heldVx + heldVy * heldVy);
      held.Spin = (rnd.NextDouble() < .5 ? -1 : 1) * Math.Min(25, sp / 120);
      held = null; Capture = false;
    }
    static double SegDist(double px, double py, double ax, double ay, double bx, double by) {
      double dx = bx - ax, dy = by - ay, l = dx * dx + dy * dy, u = l > 0 ? Math.Max(0, Math.Min(1, ((px - ax) * dx + (py - ay) * dy) / l)) : 0;
      return Dist(px, py, ax + dx * u, ay + dy * u);
    }

    // ---------------------------------------------------------------- masaüstü ikonları (UI Automation ile yerlerini okur)
    void ScanIcons() {
      if (scanning) return; scanning = true;
      ThreadPool.QueueUserWorkItem(delegate {
        var found = new List<KeyValuePair<string, Rectangle>>();
        try {
          AutomationElement list = null;
          foreach (string cls in new[] { "Progman", "WorkerW" }) {
            var tops = AutomationElement.RootElement.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ClassNameProperty, cls));
            foreach (AutomationElement top in tops) {
              list = top.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ClassNameProperty, "SysListView32"));
              if (list != null) break;
            }
            if (list != null) break;
          }
          if (list != null) {
            var items = list.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem));
            foreach (AutomationElement it in items) {
              var r = it.Current.BoundingRectangle;
              if (r.IsEmpty || r.Width < 8 || r.Height < 8) continue;
              found.Add(new KeyValuePair<string, Rectangle>(it.Current.Name, new Rectangle((int)r.X, (int)r.Y, (int)r.Width, (int)r.Height)));
            }
          }
        } catch (Exception) { }
        try { BeginInvoke(new Action(delegate { MergeIcons(found); scanning = false; })); } catch (Exception) { scanning = false; }
      });
    }
    void MergeIcons(List<KeyValuePair<string, Rectangle>> found) {
      lock (iconLock) {
        foreach (var kv in found) {
          string key = kv.Key + "@" + kv.Value.X + "," + kv.Value.Y;
          if (icons.Exists(i => i.Key == key)) continue;
          var ic = new DeskIcon(); ic.Key = key; ic.R = kv.Value; icons.Add(ic);
        }
      }
    }
    static IntPtr SelfH;
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); SelfH = Handle; }
    static bool DesktopVisible(Point p) {
      IntPtr h = WindowFromPoint(p); if (h == SelfH) return true;
      var sb = new System.Text.StringBuilder(64); GetClassName(h, sb, 64);
      string c = sb.ToString();
      return c == "SysListView32" || c == "SHELLDLL_DefView" || c == "WorkerW" || c == "Progman";
    }
    bool Snap(DeskIcon ic) {
      try {
        int m = 4; var big = new Rectangle(ic.R.X - m, ic.R.Y - m, ic.R.Width + 2 * m, ic.R.Height + 2 * m);
        var shot = new Bitmap(big.Width, big.Height, PixelFormat.Format32bppArgb);
        using (var sg = Graphics.FromImage(shot)) sg.CopyFromScreen(big.Location, Point.Empty, big.Size);
        ic.Shot = shot; ic.Patch = Inpaint(shot, m); return true;
      } catch (Exception) { return false; }
    }
    // İkonun yerini kenarındaki duvar kağıdı renklerinden yeniden örer: ikon yok olmuş gibi görünür.
    static Bitmap Inpaint(Bitmap src, int m) {
      int W = src.Width, H = src.Height; var dst = (Bitmap)src.Clone();
      var rect = new Rectangle(0, 0, W, H);
      var d = dst.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
      int stride = d.Stride; var px = new byte[stride * H]; Marshal.Copy(d.Scan0, px, 0, px.Length);
      int x0 = m - 1, x1 = W - m, y0 = m - 1, y1 = H - m; var r = new Random(7);
      Func<int, int, int, double> P = (x, y, c) => px[y * stride + x * 4 + c];
      for (int y = y0 + 1; y < y1; y++) for (int x = x0 + 1; x < x1; x++) {
        double u = (x - x0) / (double)(x1 - x0), v = (y - y0) / (double)(y1 - y0);
        for (int c = 0; c < 3; c++) {
          double L = P(x0, y, c), R = P(x1, y, c), T = P(x, y0, c), B = P(x, y1, c);
          double val = (1 - u) * L + u * R + (1 - v) * T + v * B - ((1 - u) * (1 - v) * P(x0, y0, c) + u * (1 - v) * P(x1, y0, c) + (1 - u) * v * P(x0, y1, c) + u * v * P(x1, y1, c));
          px[y * stride + x * 4 + c] = (byte)Math.Max(0, Math.Min(255, val + (r.NextDouble() - .5) * 6));
        }
        px[y * stride + x * 4 + 3] = 255;
      }
      Marshal.Copy(px, 0, d.Scan0, px.Length); dst.UnlockBits(d); return dst;
    }

    // ---------------------------------------------------------------- simülasyon
    PointF Ideal(Spider s, int side, int i, double lead) {
      double a = s.H + side * REST[i], L = REACH[i] * s.S * (1 + .05 * Math.Sin(s.Seed + i * 3));
      if (s.State == "lunge" && i == 0) { a = s.H + side * .28; L *= 1.15; }
      if (s.State == "held" || s.State == "flung") { a = s.H + side * (REST[i] + Math.Sin(s.Clock * (20 + i * 3) + i + side) * .6); L *= .8 + .3 * Math.Sin(s.Clock * 17 + i); }
      if (s.State == "stunned") { a = s.H + side * (REST[i] * .8); L *= .45 + .08 * Math.Sin(s.Clock * 30 + i); }
      if ((s.State == "eat" || s.State == "grab" || s.State == "chewing") && i < 2) { double w = Math.Sin(s.Clock * 24 + i * 2 + side) * .35; a = s.H + side * (.35 + w * .5); L *= .9; }
      return new PointF((float)(s.X + Math.Cos(a) * L + Math.Cos(s.H) * s.V * lead), (float)(s.Y + Math.Sin(a) * L + Math.Sin(s.H) * s.V * lead));
    }
    PointF Root(Spider s, int side, int i) {
      double c = Math.Cos(s.H), n = Math.Sin(s.H), f = ROOT[i] * s.S, p = side * s.S * .32;
      return new PointF((float)(s.X + c * f - n * p), (float)(s.Y + n * f + c * p));
    }
    void Think(Spider s, double dt, Point cur) {
      s.Timer -= dt; s.Cool -= dt; s.Clock += dt;
      double dC = Dist(s.X, s.Y, cur.X, cur.Y);
      if (s.State == "held" || s.State == "flung" || s.State == "stunned") { Physics(s, dt, cur); return; }
      switch (s.State) {
        case "escape":
          if (s.Timer <= 0) { s.State = "roam"; s.Timer = 0; }
          break;
        case "roam":
          if (s.Timer <= 0 || Dist(s.X, s.Y, s.Tx, s.Ty) < s.S * 2) {
            s.Tx = vs.X + vs.Width * (.05 + .9 * rnd.NextDouble()); s.Ty = vs.Y + vs.Height * (.05 + .9 * rnd.NextDouble()); s.Timer = 3 + rnd.NextDouble() * 5;
          }
          if (s.Cool <= 0) {
            double roll = rnd.NextDouble();
            if (roll < .6 && PickFood(s)) { s.State = "food"; s.Timer = 14; }
            else if (roll < .65 && holes.Count < 12) {
              s.State = "chew"; s.Timer = 10;
              s.Tx = vs.X + vs.Width * (.1 + .8 * rnd.NextDouble()); s.Ty = vs.Y + vs.Height * (.1 + .8 * rnd.NextDouble());
            }
            else { s.State = "hunt"; s.Timer = 5 + rnd.NextDouble() * 5; }
          }
          break;
        case "hunt":
          s.Tx = cur.X; s.Ty = cur.Y;
          if (dC < s.S * 2.6) { s.State = "lunge"; s.Timer = .35; s.Fang = 1; }
          else if (s.Timer <= 0) { s.State = "roam"; s.Cool = 3 + rnd.NextDouble() * 5; }
          break;
        case "lunge":
          s.Tx = cur.X; s.Ty = cur.Y;
          if (dC < s.S * 1.3 && Grab && grabUntil < t && held == null) { s.State = "grab"; s.Timer = .9; grabber = s; grabUntil = t + .9; grabX = cur.X; grabY = cur.Y; }
          else if (s.Timer <= 0) Flee(s, cur);
          break;
        case "grab":
          if (s.Timer <= 0) { grabber = null; Flee(s, cur); }
          break;
        case "flee":
          if (s.Timer <= 0) { s.State = "roam"; s.Cool = 4 + rnd.NextDouble() * 6; s.Timer = 0; }
          break;
        case "food":
          if (s.Food == null) { s.State = "roam"; break; }
          s.Tx = s.Food.R.X + s.Food.R.Width / 2.0; s.Ty = s.Food.R.Y + s.Food.R.Height / 2.0;
          if (Dist(s.X, s.Y, s.Tx, s.Ty) < s.S * .9) { s.State = "eat"; s.Timer = 3.5 + rnd.NextDouble() * 2; }
          else if (s.Timer <= 0) { s.Food.Taken = false; s.Food = null; s.State = "roam"; }
          break;
        case "chew":
          if (Dist(s.X, s.Y, s.Tx, s.Ty) < s.S * 1.2 || s.Timer <= 0) { s.State = "chewing"; s.Timer = 3.2 + rnd.NextDouble() * 1.5; StartHole(s); }
          break;
        case "chewing":
          s.V = 0; s.H += Math.Sin(s.Clock * 8) * dt * .6;
          if (s.Chew != null) { s.Chew.Grow = Math.Min(1, s.Chew.Grow + dt / 3); if (rnd.NextDouble() < dt * 9) Debris(s.Chew, s); }
          if (s.Timer <= 0) { s.Chew = null; s.State = "roam"; s.Cool = 3 + rnd.NextDouble() * 4; s.Timer = 0; }
          break;
        case "eat":
          s.V = 0; s.H += Math.Sin(s.Clock * 9) * dt * .8;
          var ic = s.Food;
          if (ic != null) {
            ic.Eaten = Math.Min(1, ic.Eaten + dt / 3.2);
            if (rnd.NextDouble() < dt * 7) Bite(ic, s);
          }
          if (s.Timer <= 0 || ic == null) {
            if (ic != null) { ic.Eaten = 1; ic.Taken = false; }
            s.Food = null; s.State = "roam"; s.Cool = 3 + rnd.NextDouble() * 4; s.Timer = 0;
          }
          break;
      }
      // fırla-dur yürüyüşü
      s.BurstT -= dt;
      if (s.BurstT <= 0) { bool mv = s.Burst > 0; s.Burst = mv ? 0 : .75 + rnd.NextDouble() * .6; s.BurstT = mv ? (.18 + rnd.NextDouble()) * (s.State == "hunt" ? .35 : 1) : (.15 + rnd.NextDouble() * .9); }
      double want = s.Burst * (s.Big ? .9 : 1.35);
      if (s.State == "hunt" || s.State == "food") want *= 1.45;
      if (s.State == "escape") want = 2.4;
      if (s.State == "lunge") want = 5;
      if (s.State == "flee") want = 3;
      if (s.State == "chew") want *= 1.3;
      if (s.State == "eat" || s.State == "grab" || s.State == "chewing") want = 0;
      double b = s.S * 5.2;
      s.V += (want * b - s.V) * Math.Min(1, dt * (want * b > s.V ? 18 : 10));
      if (s.State != "eat" && s.State != "chewing") {
        double d = Math.Atan2(s.Ty - s.Y, s.Tx - s.X) - s.H; d = Math.Atan2(Math.Sin(d), Math.Cos(d));
        s.H += d * Math.Min(1, dt * (s.State == "lunge" ? 18 : 5)) + (rnd.NextDouble() - .5) * dt * 2 * s.Burst;
      }
      if (s.State == "grab") {
        // imleci yakaladı: sarsar ve kendine doğru sürükler
        double back = s.H + Math.PI; s.X += Math.Cos(back) * s.S * .9 * dt; s.Y += Math.Sin(back) * s.S * .9 * dt;
        double fx = s.X + Math.Cos(s.H) * s.S * 1.5, fy = s.Y + Math.Sin(s.H) * s.S * 1.5;
        try { Cursor.Position = new Point((int)(fx + (rnd.NextDouble() - .5) * s.S * .5), (int)(fy + (rnd.NextDouble() - .5) * s.S * .5)); } catch (Exception) { }
      }
      s.X += Math.Cos(s.H) * s.V * dt; s.Y += Math.Sin(s.H) * s.V * dt;
      s.X = Math.Max(vs.Left - s.S * 3, Math.Min(vs.Right + s.S * 3, s.X)); s.Y = Math.Max(vs.Top - s.S * 3, Math.Min(vs.Bottom + s.S * 3, s.Y));
      double dur = Math.Max(.05, .12 - .02 * s.V / b);
      foreach (var l in s.Legs) {
        if (l.U < 1) { l.U = Math.Min(1, l.U + dt / dur); double e = l.U * l.U * (3 - 2 * l.U); l.Fx = l.Ox + (l.Nx - l.Ox) * e; l.Fy = l.Oy + (l.Ny - l.Oy) * e; continue; }
        var p = Ideal(s, l.Side, l.I, 0);
        double lim = s.S * (.8 + .3 * (l.I % 2)) * (s.State == "eat" || s.State == "grab" || s.State == "lunge" || s.State == "chewing" ? .3 : 1);
        if (Dist(p.X, p.Y, l.Fx, l.Fy) > lim) {
          bool busy = false;
          foreach (var m in s.Legs) if (m != l && m.U < 1 && ((m.Side == l.Side && Math.Abs(m.I - l.I) == 1) || (m.Side != l.Side && m.I == l.I))) busy = true;
          if (!busy || s.State == "eat" || s.State == "grab" || s.State == "chewing") { var q = Ideal(s, l.Side, l.I, .16); l.Ox = l.Fx; l.Oy = l.Fy; l.Nx = q.X + (rnd.NextDouble() - .5) * s.S * .3; l.Ny = q.Y + (rnd.NextDouble() - .5) * s.S * .3; l.U = 0; }
        }
      }
      if (s.V < s.S * .6 && rnd.NextDouble() < dt * 4) {
        var l = s.Legs[rnd.Next(8)];
        if (l.U >= 1) { var q = Ideal(s, l.Side, l.I, 0); l.Ox = l.Fx; l.Oy = l.Fy; l.Nx = q.X + (rnd.NextDouble() - .5) * s.S * .6; l.Ny = q.Y + (rnd.NextDouble() - .5) * s.S * .6; l.U = 0; }
      }
      s.Fang = Math.Max(0, s.Fang - dt * 1.5);
      if (s.State == "eat" || s.State == "grab" || s.State == "chewing") s.Fang = .6 + .4 * Math.Sin(s.Clock * 30);
      s.BlinkT -= dt; if (s.BlinkT < -.1) s.BlinkT = 2 + rnd.NextDouble() * 5;
    }
    void Physics(Spider s, double dt, Point cur) {
      s.Clock += dt;
      if (s.State == "held") {
        double tx = cur.X + s.Gx, ty = cur.Y + s.Gy, k = Math.Min(1, dt * 25);
        s.X += (tx - s.X) * k; s.Y += (ty - s.Y) * k; s.Gx *= Math.Exp(-dt * 2); s.Gy *= Math.Exp(-dt * 2);
        s.H += Math.Sin(s.Clock * 11) * dt * 2.5; s.Fang = 1; s.V = 0;
      } else if (s.State == "flung") {
        s.X += s.Vx * dt; s.Y += s.Vy * dt; s.H += s.Spin * dt;
        double f = Math.Exp(-dt * 1.6); s.Vx *= f; s.Vy *= f; s.Spin *= Math.Exp(-dt * 1.2);
        double sp = Math.Sqrt(s.Vx * s.Vx + s.Vy * s.Vy), m = s.S * 1.5;
        bool hit = false;
        if (s.X < vs.Left + m) { s.X = vs.Left + m; s.Vx = Math.Abs(s.Vx) * .45; hit = true; }
        if (s.X > vs.Right - m) { s.X = vs.Right - m; s.Vx = -Math.Abs(s.Vx) * .45; hit = true; }
        if (s.Y < vs.Top + m) { s.Y = vs.Top + m; s.Vy = Math.Abs(s.Vy) * .45; hit = true; }
        if (s.Y > vs.Bottom - m) { s.Y = vs.Bottom - m; s.Vy = -Math.Abs(s.Vy) * .45; hit = true; }
        if (hit && sp > 700) {
          // ekranın kenarına çarptı: cam çatlar
          var c = new Crack(); c.S = (float)s.S;
          for (int k = 0; k < 6; k++) GrowCrack(c, s.X, s.Y, rnd.NextDouble() * Math.PI * 2, s.S * (1.5 + 2.5 * rnd.NextDouble()), 1);
          cracks.Add(c); s.Spin += (rnd.NextDouble() - .5) * 20;
        }
        if (sp < s.S * 1.5) { s.State = "stunned"; s.Timer = 1.4 + rnd.NextDouble(); }
      } else {
        s.Timer -= dt; s.V = 0; s.H += Math.Sin(s.Clock * 25) * dt * .4;
        if (s.Timer <= 0) { Flee(s, cur); s.Cool = 3 + rnd.NextDouble() * 3; }
      }
      foreach (var l in s.Legs) {
        if (l.U < 1) { l.U = Math.Min(1, l.U + dt / .06); double e = l.U * l.U * (3 - 2 * l.U); l.Fx = l.Ox + (l.Nx - l.Ox) * e; l.Fy = l.Oy + (l.Ny - l.Oy) * e; continue; }
        var q = Ideal(s, l.Side, l.I, 0); l.Ox = l.Fx; l.Oy = l.Fy; l.Nx = q.X; l.Ny = q.Y; l.U = 0;
      }
    }
    void StartHole(Spider s) {
      var c = Pt(s, 1.4, 0); var h = new Hole(); h.X = c.X; h.Y = c.Y; h.R = s.S * (1 + .4 * rnd.NextDouble());
      h.Edge = new double[30]; for (int k = 0; k < 30; k++) h.Edge[k] = .65 + .45 * rnd.NextDouble();
      try {
        int sz = (int)(h.R * 2.4); var r = new Rectangle((int)(h.X - sz / 2), (int)(h.Y - sz / 2), sz, sz);
        var shot = new Bitmap(sz, sz, PixelFormat.Format32bppArgb);
        using (var sg = Graphics.FromImage(shot)) sg.CopyFromScreen(r.Location, Point.Empty, r.Size);
        h.Shot = shot;
      } catch (Exception) { }
      holes.Add(h); s.Chew = h;
      var cr = new Crack(); cr.S = (float)(s.S * .6);
      for (int k = 0; k < 5; k++) GrowCrack(cr, h.X, h.Y, rnd.NextDouble() * Math.PI * 2, h.R * (1.4 + 1.5 * rnd.NextDouble()), 1);
      cracks.Add(cr);
    }
    void Debris(Hole h, Spider s) {
      if (h.Shot == null || bits.Count > 160) return;
      int sz = Math.Max(5, (int)(h.R * (.18 + .2 * rnd.NextDouble())));
      double a = rnd.NextDouble() * Math.PI * 2, rr = h.R * h.Grow * .8;
      int cx = h.Shot.Width / 2 + (int)(Math.Cos(a) * rr), cy = h.Shot.Height / 2 + (int)(Math.Sin(a) * rr);
      cx = Math.Max(0, Math.Min(h.Shot.Width - sz, cx - sz / 2)); cy = Math.Max(0, Math.Min(h.Shot.Height - sz, cy - sz / 2));
      var bt = new Bit(); bt.Img = h.Shot.Clone(new Rectangle(cx, cy, sz, sz), PixelFormat.Format32bppArgb);
      bt.X = h.X - h.Shot.Width / 2 + cx; bt.Y = h.Y - h.Shot.Height / 2 + cy;
      double ang = Math.Atan2(bt.Y - s.Y, bt.X - s.X) + (rnd.NextDouble() - .5) * 1.6, sp = 150 + rnd.NextDouble() * 300;
      bt.Vx = Math.Cos(ang) * sp; bt.Vy = Math.Sin(ang) * sp - 200; bt.Spin = (rnd.NextDouble() - .5) * 14; bits.Add(bt);
    }
    void DrawHole(Hole h) {
      double fade = Math.Max(0, Math.Min(1, 1 - (h.Age - 150) / 10)); if (fade <= 0) return;
      int n = h.Edge.Length; var pts = new PointF[n]; double r = h.R * (.2 + .8 * h.Grow);
      for (int k = 0; k < n; k++) { double a = k / (double)n * Math.PI * 2; pts[k] = new PointF((float)(h.X + Math.Cos(a) * r * h.Edge[k]), (float)(h.Y + Math.Sin(a) * r * h.Edge[k] * .85)); }
      int A = (int)(255 * fade);
      using (var br = new SolidBrush(Color.FromArgb(A, 0, 0, 0))) g.FillPolygon(br, pts);
      // deliğin içi: derinlik ve kızıl parıltı
      using (var path = new GraphicsPath()) {
        path.AddPolygon(pts);
        using (var pg = new PathGradientBrush(path)) {
          pg.CenterColor = Color.FromArgb(A, 0, 0, 0); pg.SurroundColors = new[] { Color.FromArgb(A * 3 / 4, Accent.R / 3, 0, 0) };
          pg.FocusScales = new PointF(.75f, .75f); g.FillPath(pg, path);
        }
      }
      using (var torn = new Pen(Color.FromArgb(A, 20, 8, 8), (float)Math.Max(2, h.R * .07))) g.DrawPolygon(torn, pts);
      using (var rim = new Pen(Color.FromArgb(A * 2 / 3, Accent), 1.5f)) g.DrawPolygon(rim, pts);
      using (var web = new Pen(Color.FromArgb(A / 4, 200, 190, 190), 1f))
        for (int k = 0; k < n; k += 5) g.DrawLine(web, pts[k], pts[(k + n / 2 + 2) % n]);
    }
    void Flee(Spider s, Point cur) {
      s.State = "flee"; s.Timer = .8 + rnd.NextDouble();
      double a = Math.Atan2(s.Y - cur.Y, s.X - cur.X) + (rnd.NextDouble() - .5) * 1.4;
      s.Tx = s.X + Math.Cos(a) * 500; s.Ty = s.Y + Math.Sin(a) * 500;
    }
    bool PickFood(Spider s) {
      lock (iconLock) {
        DeskIcon best = null; double bd = 1e9;
        foreach (var ic in icons) {
          if (ic.Taken || ic.Eaten >= 1) continue;
          var c = new Point(ic.R.X + ic.R.Width / 2, ic.R.Y + ic.R.Height / 2);
          if (!DesktopVisible(c)) continue;
          double d = Dist(s.X, s.Y, c.X, c.Y) * (.6 + rnd.NextDouble());
          if (d < bd) { bd = d; best = ic; }
        }
        if (best == null) return false;
        if (best.Shot == null && !Snap(best)) return false;
        best.Taken = true; s.Food = best; return true;
      }
    }
    void Bite(DeskIcon ic, Spider s) {
      // ısırık: ikondan bir parça kopar ve fırlar
      float r = (float)(Math.Min(ic.R.Width, ic.R.Height) * (.18 + .14 * rnd.NextDouble()));
      double prog = ic.Eaten, a = rnd.NextDouble() * Math.PI * 2;
      float bx = (float)(ic.R.Width / 2.0 + Math.Cos(a) * ic.R.Width * .5 * (1 - prog)), by = (float)(ic.R.Height / 2.0 + Math.Sin(a) * ic.R.Height * .5 * (1 - prog));
      ic.Bites.Add(new PointF(bx, by)); ic.BiteR.Add(r * (float)(1 + prog));
      if (ic.Shot != null && bits.Count < 160) {
        for (int k = 0; k < 3; k++) {
          int sz = Math.Max(4, (int)(r * .7)), sx = Math.Max(0, Math.Min(ic.Shot.Width - sz, (int)bx + rnd.Next(-sz, sz))), sy = Math.Max(0, Math.Min(ic.Shot.Height - sz, (int)by + rnd.Next(-sz, sz)));
          var piece = ic.Shot.Clone(new Rectangle(sx, sy, sz, sz), PixelFormat.Format32bppArgb);
          var bt = new Bit(); bt.Img = piece; bt.X = ic.R.X + sx; bt.Y = ic.R.Y + sy;
          double ang = Math.Atan2(bt.Y - s.Y, bt.X - s.X) + (rnd.NextDouble() - .5) * 1.5, sp = 120 + rnd.NextDouble() * 260;
          bt.Vx = Math.Cos(ang) * sp; bt.Vy = Math.Sin(ang) * sp - 150; bt.Spin = (rnd.NextDouble() - .5) * 12; bits.Add(bt);
        }
      }
    }
    static double Dist(double a, double b, double c, double d) { double x = a - c, y = b - d; return Math.Sqrt(x * x + y * y); }

    // ---------------------------------------------------------------- çizim
    void Tick() {
      double now = clock.Elapsed.TotalSeconds, dt = Math.Min(.05, now - last); last = now; t += dt;
      if (now - iconScanAt > 8) { iconScanAt = now; ScanIcons(); }
      Point cur = Cursor.Position;
      foreach (var s in spiders.ToArray()) Think(s, dt, cur);
      for (int i = 0; i < spiders.Count; i++) for (int j = i + 1; j < spiders.Count; j++) {
        var a = spiders[i]; var b = spiders[j]; double d = Dist(a.X, a.Y, b.X, b.Y), m = (a.S + b.S) * 2;
        if (d < m && d > 0) { double f = (m - d) / d * .5 * Math.Min(1, dt * 6); a.X += (a.X - b.X) * f; a.Y += (a.Y - b.Y) * f; b.X -= (a.X - b.X) * f; b.Y -= (a.Y - b.Y) * f; }
      }
      foreach (var c in cracks) { c.Age += dt; c.Grow = Math.Min(1, c.Grow + dt * .7); }
      cracks.RemoveAll(c => c.Age > 26);
      foreach (var h in holes) h.Age += dt;
      foreach (var h in holes.FindAll(x => x.Age > 160)) if (h.Shot != null) h.Shot.Dispose();
      holes.RemoveAll(x => x.Age > 160);
      foreach (var bt in bits) { bt.Age += dt; bt.Vy += 900 * dt; bt.X += bt.Vx * dt; bt.Y += bt.Vy * dt; bt.Rot += bt.Spin * dt; }
      foreach (var bt in bits.FindAll(x => x.Age > 1.4)) if (bt.Img != null) bt.Img.Dispose();
      bits.RemoveAll(x => x.Age > 1.4);
      bool any = spiders.Count > 0 || cracks.Count > 0 || bits.Count > 0 || holes.Count > 0;
      bool eaten; lock (iconLock) eaten = icons.Exists(i => i.Eaten > 0);
      if (!any && !eaten) { if (!drewEmpty) { g.Clear(Color.Transparent); Present(); drewEmpty = true; } return; }
      drewEmpty = false;
      g.Clear(Color.Transparent);
      g.TranslateTransform(-vs.X, -vs.Y);
      lock (iconLock) foreach (var ic in icons) if (ic.Eaten > 0) DrawEaten(ic);
      foreach (var h in holes) DrawHole(h);
      foreach (var c in cracks) DrawCrack(c);
      foreach (var bt in bits) {
        var st = g.Save(); g.TranslateTransform((float)bt.X, (float)bt.Y); g.RotateTransform((float)(bt.Rot * 57.3));
        var ia = new ImageAttributes(); var cm = new ColorMatrix(); cm.Matrix33 = (float)Math.Max(0, 1 - bt.Age / 1.4); ia.SetColorMatrix(cm);
        g.DrawImage(bt.Img, new Rectangle(-bt.Img.Width / 2, -bt.Img.Height / 2, bt.Img.Width, bt.Img.Height), 0, 0, bt.Img.Width, bt.Img.Height, GraphicsUnit.Pixel, ia);
        ia.Dispose(); g.Restore(st);
      }
      spiders.Sort((a, b) => a.S.CompareTo(b.S));
      foreach (var s in spiders) DrawSpider(s);
      g.ResetTransform();
      Present();
    }
    void Present() {
      IntPtr screen = GetDC(IntPtr.Zero);
      var pos = new PT(vs.X, vs.Y); var size = new SZ(vs.Width, vs.Height); var src = new PT(0, 0);
      var bl = new BLEND(); bl.op = 0; bl.alpha = 255; bl.fmt = 1;
      UpdateLayeredWindow(Handle, screen, ref pos, ref size, memDC, ref src, 0, ref bl, 2);
      ReleaseDC(IntPtr.Zero, screen);
    }
    void DrawEaten(DeskIcon ic) {
      if (ic.Patch == null) return;
      int m = (ic.Shot.Width - ic.R.Width) / 2;
      var dest = new Rectangle(ic.R.X - m, ic.R.Y - m, ic.Patch.Width, ic.Patch.Height);
      if (ic.Eaten >= 1 && ic.Bites.Count > 0 && ic.Eaten >= .999) {
        g.DrawImage(ic.Patch, dest);
        using (var p = new Pen(Color.FromArgb(70, 20, 5, 8), 1.2f)) {
          // geride kalan ağ iplikleri
          for (int k = 0; k < 6; k++) { double a = k * 1.05 + ic.R.X; g.DrawLine(p, ic.R.X + ic.R.Width / 2, ic.R.Y + ic.R.Height / 2, (float)(ic.R.X + ic.R.Width / 2 + Math.Cos(a) * ic.R.Width * .7), (float)(ic.R.Y + ic.R.Height / 2 + Math.Sin(a) * ic.R.Height * .6)); }
        }
        return;
      }
      using (var path = new GraphicsPath()) {
        for (int k = 0; k < ic.Bites.Count; k++) { float r = ic.BiteR[k]; path.AddEllipse(ic.R.X + ic.Bites[k].X - r, ic.R.Y + ic.Bites[k].Y - r, r * 2, r * 2); }
        var st = g.Save(); g.SetClip(path); g.DrawImage(ic.Patch, dest); g.Restore(st);
        using (var pen = new Pen(Color.FromArgb(200, 10, 2, 3), 2.2f)) g.DrawPath(pen, path);
        using (var pen = new Pen(Color.FromArgb(160, Accent), 1f)) g.DrawPath(pen, path);
      }
    }
    void DrawCrack(Crack c) {
      int a = (int)(255 * Math.Max(0, Math.Min(1, 1 - (c.Age - 20) / 6)));
      if (a <= 0) return;
      using (var black = new Pen(Color.FromArgb(a * 9 / 10, 0, 0, 0), Math.Max(2f, c.S * .09f)))
      using (var red = new Pen(Color.FromArgb(a * 9 / 10, Accent), Math.Max(1f, c.S * .03f)))
      using (var hi = new Pen(Color.FromArgb(a / 2, 255, 228, 200), 1f)) {
        foreach (var pts in c.Lines) {
          int n = Math.Max(2, (int)Math.Round(pts.Length * Math.Min(1, c.Grow * 1.4)));
          if (n > pts.Length) n = pts.Length; if (n < 2) continue;
          var seg = new PointF[n]; Array.Copy(pts, seg, n);
          g.DrawLines(black, seg); g.DrawLines(red, seg); g.DrawLines(hi, seg);
        }
      }
    }
    PointF Pt(Spider s, double a, double p) { double c = Math.Cos(s.H), n = Math.Sin(s.H); return new PointF((float)(s.X + c * a * s.S - n * p * s.S), (float)(s.Y + n * a * s.S + c * p * s.S)); }
    PointF Knee(PointF R, PointF F, double len, Spider s) {
      double dx = F.X - R.X, dy = F.Y - R.Y, d = Math.Sqrt(dx * dx + dy * dy); if (d < .001) d = .001;
      double dd = Math.Min(d, len * 2 * .995), mx = R.X + dx * .5, my = R.Y + dy * .5, h = Math.Sqrt(Math.Max(0, len * len - dd * dd / 4)), px = -dy / d, py = dx / d;
      var k1 = new PointF((float)(mx + px * h), (float)(my + py * h)); var k2 = new PointF((float)(mx - px * h), (float)(my - py * h));
      return Dist(k1.X, k1.Y, s.X, s.Y) > Dist(k2.X, k2.Y, s.X, s.Y) ? k1 : k2;
    }
    void Limb(PointF a, PointF b, double w0, double w1, double S, int seed) {
      double dx = b.X - a.X, dy = b.Y - a.Y, L = Math.Sqrt(dx * dx + dy * dy); if (L < .01) return;
      double px = -dy / L, py = dx / L, ux = dx / L, uy = dy / L;
      var poly = new[] { new PointF((float)(a.X + px * w0), (float)(a.Y + py * w0)), new PointF((float)(b.X + px * w1), (float)(b.Y + py * w1)), new PointF((float)(b.X - px * w1), (float)(b.Y - py * w1)), new PointF((float)(a.X - px * w0), (float)(a.Y - py * w0)) };
      using (var br = new SolidBrush(Color.FromArgb(255, 58, 5, 8))) g.FillPolygon(br, poly);
      int N = w0 > S * .03 ? 3 : 0;
      using (var hair = new Pen(Color.FromArgb(255, 42, 15, 19), (float)Math.Max(1, S * .016))) {
        for (int k = 1; k < N; k++) {
          double u = k / (double)N, w = w0 + (w1 - w0) * u; int side = k % 2 == 1 ? 1 : -1;
          double hx = a.X + dx * u + px * w * side, hy = a.Y + dy * u + py * w * side, len = S * .07 * (1 - .45 * u);
          g.DrawLine(hair, (float)hx, (float)hy, (float)(hx + (px * side * .8 + ux * .6) * len), (float)(hy + (py * side * .8 + uy * .6) * len));
        }
      }
      using (var glo = new Pen(Color.FromArgb(70, Accent), (float)Math.Max(3, S * .09))) g.DrawLine(glo, a, b);
      using (var rim = new Pen(Color.FromArgb(255, Accent), (float)Math.Max(1, S * .02))) g.DrawLine(rim, a, b);
    }
    void Blob(float cx, float cy, double rx, double ry, Spider s, int seed) {
      var st = g.Save(); g.TranslateTransform(cx, cy); g.RotateTransform((float)(s.H * 57.2958));
      using (var path = new GraphicsPath()) {
        path.AddEllipse((float)-rx, (float)-ry, (float)(rx * 2), (float)(ry * 2));
        using (var pg = new PathGradientBrush(path)) {
          pg.CenterPoint = new PointF((float)(-rx * .25), (float)(-ry * .25)); pg.CenterColor = Color.FromArgb(255, 255, 59, 36);
          pg.SurroundColors = new[] { Color.FromArgb(255, 4, 1, 2) }; g.FillPath(pg, path);
        }
      }
      int N = (int)(14 + rx / s.S * 6);
      using (var hair = new Pen(Color.FromArgb(255, 34, 9, 13), (float)Math.Max(1, s.S * .018))) {
        for (int k = 0; k < N; k++) {
          double a = k / (double)N * Math.PI * 2 + .03 * Math.Sin(t * 9 + k), x = Math.Cos(a) * rx, y = Math.Sin(a) * ry, l = Math.Sqrt(x * x + y * y);
          double len = s.S * (.03 + .03 * ((k * 31 + seed) % 7) / 7.0);
          g.DrawLine(hair, (float)x, (float)y, (float)(x + x / l * len), (float)(y + y / l * len));
        }
      }
      using (var rim = new Pen(Color.FromArgb(128, Accent), (float)Math.Max(1, s.S * .025))) g.DrawArc(rim, (float)-rx * .97f, (float)-ry * .97f, (float)(rx * 1.94), (float)(ry * 1.94), 189, 126);
      g.Restore(st);
    }
    void Glow(PointF c, float r, Color col, int alpha) {
      using (var path = new GraphicsPath()) {
        path.AddEllipse(c.X - r, c.Y - r, r * 2, r * 2);
        using (var pg = new PathGradientBrush(path)) { pg.CenterColor = Color.FromArgb(alpha, col); pg.SurroundColors = new[] { Color.FromArgb(0, col) }; g.FillPath(pg, path); }
      }
    }
    void DrawSpider(Spider s) {
      double S = s.S; var st = g.Save();
      if (s.State == "eat" || s.State == "grab" || s.State == "lunge") g.TranslateTransform((float)((rnd.NextDouble() - .5) * S * .1), (float)((rnd.NextDouble() - .5) * S * .1));
      // yumuşak gölge: masaüstünde gerçekten orada duruyormuş gibi
      Glow(new PointF((float)(s.X - Math.Cos(s.H) * S * .6 + S * .25), (float)(s.Y - Math.Sin(s.H) * S * .6 + S * .35)), (float)(S * 1.5), Color.Black, 90);
      foreach (var l in s.Legs) {
        var R = Root(s, l.Side, l.I); var F = new PointF((float)l.Fx, (float)l.Fy); var K = Knee(R, F, REACH[l.I] * S * .62, s);
        double bx = K.X + (F.X - K.X) * .74, by = K.Y + (F.Y - K.Y) * .74, ox = bx - s.X, oy = by - s.Y, ol = Math.Max(.01, Math.Sqrt(ox * ox + oy * oy));
        var B = new PointF((float)(bx + ox / ol * S * .12), (float)(by + oy / ol * S * .12));
        Limb(R, K, S * .055, S * .042, S, l.I + l.Side * 4 + 7);
        Limb(K, B, S * .036, S * .022, S, l.I * 3 + l.Side + 2);
        Limb(B, F, S * .018, S * .006, S, l.I * 5 + l.Side + 4);
        using (var br = new SolidBrush(Color.FromArgb(255, 13, 4, 6))) { g.FillEllipse(br, (float)(K.X - S * .065), (float)(K.Y - S * .065), (float)(S * .13), (float)(S * .13)); g.FillEllipse(br, (float)(B.X - S * .04), (float)(B.Y - S * .04), (float)(S * .08), (float)(S * .08)); }
      }
      var A = Pt(s, -1.2, 0); var C = Pt(s, .25, 0);
      Blob(A.X, A.Y, S * 1.15, S * .62, s, (int)s.Seed);
      int glowA = (int)(170 + 85 * Math.Sin(t * 5 + s.Seed));
      var hg = new[] { Pt(s, -1.65, -.22), Pt(s, -1.28, -.035), Pt(s, -.91, -.22), Pt(s, -.91, .22), Pt(s, -1.28, .035), Pt(s, -1.65, .22) };
      using (var br = new SolidBrush(Color.FromArgb(glowA, Accent))) g.FillPolygon(br, hg);
      Glow(A, (float)(S * 1.1), Accent, glowA / 4);
      Blob(C.X, C.Y, S * .62, S * .55, s, (int)s.Seed + 3);
      using (var gl = new SolidBrush(Color.FromArgb(18, 255, 255, 255))) {
        var st2 = g.Save(); var G1 = Pt(s, -.95, -.35); g.TranslateTransform(G1.X, G1.Y); g.RotateTransform((float)(s.H * 57.2958)); g.FillEllipse(gl, (float)(-S * .55), (float)(-S * .22), (float)(S * 1.1), (float)(S * .44)); g.Restore(st2);
      }
      for (int side = -1; side <= 1; side += 2) { double tw = .08 * Math.Sin(t * 17 + side + s.Seed); Limb(Pt(s, .9, side * .3), Pt(s, 1.5 + tw, side * (.5 + tw)), S * .05, S * .03, S, side + 11); }
      double open = .12 + .22 * s.Fang + .04 * Math.Sin(t * 21 + s.Seed);
      for (int side = -1; side <= 1; side += 2) {
        var b0 = Pt(s, 1.0, side * .16); var b1 = Pt(s, 1.28, side * (.16 + open)); var tip = Pt(s, 1.52, side * (.04 + open * .5)); var b2 = Pt(s, 1.12, side * .02);
        using (var br = new SolidBrush(Color.FromArgb(255, 7, 2, 3))) g.FillPolygon(br, new[] { b0, b1, tip, b2 });
        using (var pen = new Pen(Color.FromArgb(220, 255, 217, 192), (float)Math.Max(1, S * .03))) g.DrawLine(pen, Pt(s, 1.36, side * (.1 + open * .7)), tip);
      }
      bool shut = s.BlinkT < 0;
      for (int side = -1; side <= 1; side += 2) {
        var q = Pt(s, .8, side * .15); float L = (float)(S * (.2 + .05 * s.Fang)), Wd = shut ? (float)(S * .01) : (float)(S * (.055 + .02 * s.Fang));
        var st2 = g.Save(); g.TranslateTransform(q.X, q.Y); g.RotateTransform((float)((s.H + side * .5) * 57.2958));
        Glow(PointF.Empty, L * 1.6f, Accent, shut ? 30 : 200);
        using (var gp = new GraphicsPath()) {
          gp.AddBezier(-L, 0, -L * .3f, -Wd * 2, L * .3f, -Wd * 2, L, 0); gp.AddBezier(L, 0, L * .3f, Wd * 2, -L * .3f, Wd * 2, -L, 0);
          using (var br = new SolidBrush(Color.FromArgb(255, 255, 26, 10))) g.FillPath(br, gp);
        }
        using (var br = new SolidBrush(Color.FromArgb(255, 255, 230, 208))) g.FillEllipse(br, L * .15f - L * .28f, -Wd * .55f, L * .56f, Wd * 1.1f);
        using (var br = new SolidBrush(Color.Black)) g.FillRectangle(br, L * .1f, -Wd * .9f, L * .08f, Wd * 1.8f);
        g.Restore(st2);
      }
      double[,] eyes = { { .66, .3, .05 }, { .66, -.3, .05 }, { .56, .18, .04 }, { .56, -.18, .04 } };
      for (int k = 0; k < 4; k++) {
        var q = Pt(s, eyes[k, 0], eyes[k, 1]); float rr = (float)(S * eyes[k, 2]);
        Glow(q, rr * 2.2f, Accent, shut ? 30 : 160);
        using (var br = new SolidBrush(Color.FromArgb(255, 255, 42, 26))) g.FillEllipse(br, q.X - rr, q.Y - rr, rr * 2, rr * 2);
      }
      g.Restore(st);
    }
  }
}
