// Screen Mirror for Android - Starter (ersetzt das fruehere VBScript)
// Startet ScreenMirrorForAndroid.ps1 ohne sichtbares Konsolenfenster. Das eingebettete Manifest
// (shared\app.manifest) dient dem Skript zugleich als Quelle fuer Common Controls 6 (Aufgabendialog).
//
// Platzhalter: Ist vom letzten Start bekannt, wo und wie gross das Fenster wird (device.json, "win"), zeigt der
// Starter sofort ein Fenster genau dort (Windows-Mica-Hintergrund, Titel = Geraetename). Das Skript schliesst es,
// sobald das scrcpy-Fenster an derselben Stelle steht. Schliesst der Nutzer den Platzhalter, bricht das Skript ab.
// Build: siehe source\build.ps1 (zusammen mit shared\Native.cs)
using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using WinNative;

[assembly: AssemblyTitle("Screen Mirror for Android")]
[assembly: AssemblyProduct("Screen Mirror for Android")]
[assembly: AssemblyVersion("2.0.0.0")]
[assembly: AssemblyFileVersion("2.0.0.0")]

static class Launcher
{
    [STAThread]
    static int Main()
    {
        long t0 = DateTime.UtcNow.Ticks;
        Placeholder.PreviousForeground = Placeholder.GetForegroundWindow();   // z. B. Taskleiste/Explorer
        string dir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
        string script = Path.Combine(dir, "ScreenMirrorForAndroid.ps1");
        string ps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),
                                 @"WindowsPowerShell\v1.0\powershell.exe");

        Placeholder ph = Placeholder.TryCreate(dir);
        string args = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + script + "\" -T0 " + t0;
        if (ph != null) args += " -Placeholder " + ph.Handle.ToInt64();

        var psi = new ProcessStartInfo(ps, args)
        {
            WorkingDirectory = dir,
            UseShellExecute = false,
            CreateNoWindow = true      // kein Konsolenfenster
        };
        Process p = Process.Start(psi);
        if (ph == null) return 0;

        // Kein AllowSetForegroundWindow(ASFW_ANY): das liesse JEDES Programm nach vorne (z. B. das unsichtbare
        // scrcpy-Fenster von Mouse Bridge, das dann die Maus einfaengt). Der Platzhalter gibt den Vordergrund
        // stattdessen selbst gezielt an das eigene scrcpy-Fenster weiter.
        ph.Script = p;
        Application.Run(ph);
        return 0;
    }
}

// Platzhalterfenster in Groesse und Lage des kommenden scrcpy-Fensters
sealed class Placeholder : Form
{
    [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref MARGINS m);
    [DllImport("uxtheme.dll")] static extern int BufferedPaintInit();
    [DllImport("uxtheme.dll")] static extern IntPtr BeginBufferedPaint(IntPtr hdc, ref Win.RECT rc, int format, ref BP_PAINTPARAMS p, out IntPtr memDc);
    [DllImport("uxtheme.dll")] static extern int EndBufferedPaint(IntPtr pb, bool update);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern IntPtr OpenThemeData(IntPtr h, string cls);
    [DllImport("uxtheme.dll")] static extern int CloseThemeData(IntPtr t);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int DrawThemeTextEx(IntPtr t, IntPtr hdc, int part, int state, string text, int len, int flags, ref Win.RECT rc, ref DTTOPTS o);
    [DllImport("user32.dll")] static extern bool DrawIconEx(IntPtr hdc, int x, int y, IntPtr icon, int cx, int cy, int step, IntPtr brush, int flags);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr o);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);

    [StructLayout(LayoutKind.Sequential)] struct MARGINS { public int L, R, T, B; }
    [StructLayout(LayoutKind.Sequential)] struct BP_PAINTPARAMS { public int cbSize, dwFlags; public IntPtr prcExclude, pBlendFunction; }
    [StructLayout(LayoutKind.Sequential)] struct DTTOPTS
    {
        public int dwSize, dwFlags, crText, crBorder, crShadow, iTextShadowType; public Point ptShadowOffset;
        public int iBorderSize, iFontPropId, iColorPropId, iStateId; public bool fApplyOverlay; public int iGlowSize;
        public IntPtr pfnDrawTextCallback, lParam;
    }

    public Process Script;
    readonly Win.RECT client;            // Client-Bereich in Bildschirmpixeln (wie --window-x/-y/-width/-height)
    readonly string model, iconPath;
    readonly bool dark;
    bool mica;
    string status;
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    readonly Stopwatch shown = Stopwatch.StartNew();

    Placeholder(Win.RECT client, string model, string iconPath)
    {
        this.client = client; this.model = model; this.iconPath = iconPath;
        dark = Win.AppsUseDarkMode();
        Text = model;
        FormBorderStyle = FormBorderStyle.Sizable; MaximizeBox = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = dark ? Color.FromArgb(32, 32, 32) : Color.FromArgb(243, 243, 243);
        try { Icon = new Icon(iconPath); } catch { }
        status = Lang.T("Verbinde mit " + model + " …", "Connecting to " + model + " …");
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.Opaque, true);
        timer.Interval = 250;
        timer.Tick += delegate
        {
            if (Script != null && Script.HasExited) { Close(); return; }            // Skript beendet (z. B. Fehlerdialog)
            if (shown.ElapsedMilliseconds > 4000 && !status.Contains("\n"))
            {
                status = Lang.T(model + " wird gesucht …\nDas kann einige Sekunden dauern.",
                                "Looking for " + model + " …\nThis can take a few seconds.");
                Invalidate();
            }
        };
    }

    // Nur mit gemerkter Lage, die zum aktuellen Hauptbildschirm passt, und wenn die App nicht schon laeuft
    public static Placeholder TryCreate(string dir)
    {
        try
        {
            Mutex m;
            if (Mutex.TryOpenExisting(@"Local\ScreenMirrorForAndroid", out m)) { m.Dispose(); return null; }
            string cfg = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"ScreenMirrorForAndroid\device.json");
            if (!File.Exists(cfg)) return null;
            string json = File.ReadAllText(cfg);
            Match w = Regex.Match(json, "\"win\"\\s*:\\s*\"([-0-9,]+)\"");
            Match n = Regex.Match(json, "\"model\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            if (!w.Success) return null;
            int[] v = Array.ConvertAll(w.Groups[1].Value.Split(','), s => int.Parse(s, CultureInfo.InvariantCulture));
            if (v.Length != 9) return null;
            // x,y,w,h des Bildes + Arbeitsbereich und DPI, fuer die es berechnet wurde
            Win.SetThreadDpiAwarenessContext((IntPtr)(-4));
            uint dpi; Win.RECT wa = Win.PrimaryWorkArea(out dpi);
            if (wa.L != v[4] || wa.T != v[5] || wa.R != v[6] || wa.B != v[7] || dpi != (uint)v[8]) return null;
            string model = n.Success ? Regex.Unescape(n.Groups[1].Value) : "";
            if (model.Length == 0) model = "Screen Mirror for Android";
            var r = new Win.RECT { L = v[0], T = v[1], R = v[0] + v[2], B = v[1] + v[3] };
            var f = new Placeholder(r, model, Path.Combine(dir, "icon.ico"));
            f.CreateControl();                         // Fenster anlegen (Handle fuer das Skript)
            f.Place(dpi);
            f.Show();
            f.Update();
            return f;
        }
        catch { return null; }
    }

    void Place(uint dpi)
    {
        int style = Win.GetWindowLong(Handle, -16), ex = Win.GetWindowLong(Handle, -20);
        Win.RECT r = client;
        Win.AdjustWindowRectExForDpi(ref r, style, false, ex, dpi);
        Win.SetWindowPos(Handle, IntPtr.Zero, r.L, r.T, r.R - r.L, r.B - r.T, 0x0004 | 0x0010);   // NOZORDER | NOACTIVATE
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        SetCurrentProcessAppId();
        Win.SetDarkTitleBar(Handle, dark);
        int backdrop = 2;                                                 // DWMSBT_MAINWINDOW = Mica
        mica = Win.DwmSetWindowAttribute(Handle, 38, ref backdrop, 4) == 0 && Environment.OSVersion.Version.Build >= 22621;
        if (mica) { var m = new MARGINS { L = -1, R = -1, T = -1, B = -1 }; DwmExtendFrameIntoClientArea(Handle, ref m); }
        BufferedPaintInit();
        timer.Start();
    }

    static void SetCurrentProcessAppId()
    {
        try { SetCurrentProcessExplicitAppUserModelID("ScreenMirrorForAndroid"); } catch { }
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SetCurrentProcessExplicitAppUserModelID(string id);

    protected override void OnPaint(PaintEventArgs e)
    {
        IntPtr hdc = e.Graphics.GetHdc();
        try { PaintContent(hdc); } finally { e.Graphics.ReleaseHdc(hdc); }
    }

    void PaintContent(IntPtr hdc)
    {
        Win.RECT rc = new Win.RECT { L = 0, T = 0, R = ClientSize.Width, B = ClientSize.Height };
        var pp = new BP_PAINTPARAMS { cbSize = Marshal.SizeOf(typeof(BP_PAINTPARAMS)), dwFlags = 1 };   // BPPF_ERASE
        IntPtr mem;
        IntPtr pb = BeginBufferedPaint(hdc, ref rc, 2, ref pp, out mem);                              // BPBF_TOPDOWNDIB
        if (pb == IntPtr.Zero) return;
        try
        {
            if (!mica) using (var g = Graphics.FromHdc(mem)) g.Clear(BackColor);   // ohne Mica: einfarbig
            float s = GetDpiForWindow(Handle) / 96f;
            int iconSize = (int)(64 * s);
            int textH = (int)(60 * s), gap = (int)(16 * s);
            int top = (rc.B - iconSize - gap - textH) / 2;
            try { using (var ic = new Icon(iconPath, iconSize, iconSize)) DrawIconEx(mem, (rc.R - iconSize) / 2, top, ic.Handle, iconSize, iconSize, 0, IntPtr.Zero, 3); } catch { }

            using (var font = new Font("Segoe UI", 14f * s, FontStyle.Regular, GraphicsUnit.Pixel))   // 10,5 pt bei 100 %
            {
                IntPtr hf = font.ToHfont(), old = SelectObject(mem, hf);
                Win.RECT tr = new Win.RECT { L = (int)(12 * s), T = top + iconSize + gap, R = rc.R - (int)(12 * s), B = top + iconSize + gap + textH };
                Color c = dark ? Color.FromArgb(255, 255, 255) : Color.FromArgb(26, 26, 26);
                IntPtr theme = OpenThemeData(Handle, "WINDOW");
                var o = new DTTOPTS { dwSize = Marshal.SizeOf(typeof(DTTOPTS)), dwFlags = 0x2000 | 0x1, crText = ColorTranslator.ToWin32(c) };   // COMPOSITED | TEXTCOLOR
                DrawThemeTextEx(theme, mem, 0, 0, status, -1, 0x1 | 0x10, ref tr, ref o);                                              // DT_CENTER | DT_WORDBREAK
                if (theme != IntPtr.Zero) CloseThemeData(theme);
                SelectObject(mem, old); DeleteObject(hf);
            }
        }
        finally { EndBufferedPaint(pb, true); }
    }
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);

    protected override void OnResize(EventArgs e) { base.OnResize(e); Invalidate(); }

    protected override void OnFormClosed(FormClosedEventArgs e) { timer.Stop(); base.OnFormClosed(e); }

    // ---- Vordergrund gezielt weitergeben ----
    // Schliesst sich das aktive Fenster, aktiviert Windows das naechste in der Z-Reihenfolge - das kann das
    // unsichtbare, immer obenliegende scrcpy-Fenster von Mouse Bridge sein, das dann die Maus einfaengt. Darum gibt
    // der Platzhalter den Vordergrund vor dem Schliessen selbst ab: an das eigene scrcpy-Fenster (Nachricht vom
    // Skript) oder sonst an das Fenster, das vor dem Klick vorne war.
    public const int WM_HANDOFF = 0x8001;                  // WM_APP + 1, wParam = scrcpy-Fenster
    public static IntPtr PreviousForeground;
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
    bool handedOff;

    void HandOff(IntPtr target)
    {
        if (handedOff) return;
        handedOff = true;
        if (GetForegroundWindow() != Handle) return;       // nicht vorne: Schliessen aktiviert nichts
        if (target == IntPtr.Zero || !Win.IsWindow(target) || !IsWindowVisible(target))
            target = PreviousForeground != IntPtr.Zero && Win.IsWindow(PreviousForeground) && IsWindowVisible(PreviousForeground)
                     ? PreviousForeground : GetShellWindow();
        SetForegroundWindow(target);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HANDOFF) { HandOff(m.WParam); Close(); return; }
        base.WndProc(ref m);
    }

    protected override void OnFormClosing(FormClosingEventArgs e) { HandOff(IntPtr.Zero); base.OnFormClosing(e); }
}
