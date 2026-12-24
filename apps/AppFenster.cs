// App-Fenster von Phonecast - nach dem Vorbild "Cast My Apps" der Googlebooks:
// Jede Handy-App bekommt einen Eintrag im Startmenue (Startmenue.cs) -> die App laeuft auf dem Handy und erscheint hier in einem eigenen Fenster.
// Das Bild kommt von scrcpy 5.1 (eigener virtueller Bildschirm). Der Fensterrahmen ist ein eigenes Fenster direkt darunter. Das Handy bleibt gesperrt.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using Windows.UI.Notifications;
using WinNative;

// ---------------------------------------------------------------- Fluent-Design: Farben, Schrift und Material von Windows 11
static class Look
{
    public static readonly bool Dark = Win.AppsUseDarkMode();
    public static readonly Brush Text = C("#FFFFFFFF", "#E4000000"), Soft = C("#C5FFFFFF", "#9E000000"), Hover = C("#0FFFFFFF", "#09000000"), Press = C("#0AFFFFFF", "#06000000"), Clear = C("#00FFFFFF", "#00FFFFFF"),
        Field = C("#0FFFFFFF", "#B3FFFFFF"), FieldOn = C("#B31E1E1E", "#FFFFFFFF"), Stroke = C("#12FFFFFF", "#0F000000"), FieldLine = C("#8BFFFFFF", "#72000000"), Page = C("#FF202020", "#FFF3F3F3"), Thumb = C("#8BFFFFFF", "#72000000"),
        Accent = AccentOf(), OnAccent = C("#FF000000", "#FFFFFFFF");
    public static readonly FontFamily Font = new FontFamily("Segoe UI Variable Text, Segoe UI"), Title = new FontFamily("Segoe UI Variable Display, Segoe UI"), Small = new FontFamily("Segoe UI Variable Small, Segoe UI"), Glyphs = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");

    static Brush C(string dark, string light) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(Dark ? dark : light)); b.Freeze(); return b; }
    // Akzentfarbe des Benutzers: im dunklen Modus die helle, im hellen Modus die dunkle Abstufung
    static Brush AccentOf()
    {
        try
        {
            using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent"))
            { var p = (byte[])k.GetValue("AccentPalette"); int i = Dark ? 4 : 16; var b = new SolidColorBrush(Color.FromRgb(p[i], p[i + 1], p[i + 2])); b.Freeze(); return b; }
        }
        catch { return C("#FF60CDFF", "#FF005FB8"); }
    }
    // Material hinter dem Fenster: 2 = Mica (App-Fenster), 1 = keins; dazu runde Ecken und Schatten von Windows
    [StructLayout(LayoutKind.Sequential)] public struct Margins { public int L, R, T, B; }
    [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref Margins m);
    public static void Backdrop(Window w, int kind, Margins m)
    {
        IntPtr h = new WindowInteropHelper(w).Handle; HwndSource.FromHwnd(h).CompositionTarget.BackgroundColor = Colors.Transparent; w.Background = Brushes.Transparent;
        int dark = Dark ? 1 : 0, round = 2; Win.DwmSetWindowAttribute(h, 20, ref dark, 4); Win.DwmSetWindowAttribute(h, 33, ref round, 4); DwmExtendFrameIntoClientArea(h, ref m); Win.DwmSetWindowAttribute(h, 38, ref kind, 4);
    }
    // Material hinter dem ganzen Fenster: beim Ziehen ist der neue Streifen am Rand durchsichtig, bis WPF ihn gezeichnet hat. Ohne Material dahinter waere er so lange schwarz.
    public static readonly Margins Whole = new Margins { L = -1, T = -1, R = -1, B = -1 };
    public static TextBlock Label(string t, double size, double line, FontFamily font, FontWeight weight, Brush b) { return new TextBlock { Text = t, FontSize = size, LineHeight = line, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, FontFamily = font, FontWeight = weight, Foreground = b }; }
    public static TextBlock Glyph(string g, double size, Brush b) { return new TextBlock { Text = g, FontFamily = Glyphs, FontSize = size, Foreground = b, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center }; }

    // Flacher Knopf mit runder Hervorhebung
    public static Button Flat(object content, string name, Brush back, Brush hover, double radius)
    {
        var bd = new FrameworkElementFactory(typeof(Border), "bd"); bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius)); bd.SetValue(Border.BackgroundProperty, back);
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
        cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center); cp.SetValue(FrameworkElement.MarginProperty, new TemplateBindingExtension(Control.PaddingProperty));
        bd.AppendChild(cp);
        var t = new ControlTemplate(typeof(Button)) { VisualTree = bd };
        foreach (var p in new[] { UIElement.IsMouseOverProperty, UIElement.IsKeyboardFocusedProperty }) { var tr = new Trigger { Property = p, Value = true }; tr.Setters.Add(new Setter(Border.BackgroundProperty, hover, "bd")); t.Triggers.Add(tr); }
        var pr = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true }; pr.Setters.Add(new Setter(UIElement.OpacityProperty, .7, "bd")); t.Triggers.Add(pr);
        var b = new Button { Content = content, Template = t, HorizontalContentAlignment = HorizontalAlignment.Center, Foreground = Text, FontFamily = Font };
        System.Windows.Automation.AutomationProperties.SetName(b, name); return b;
    }
}

// ---------------------------------------------------------------- App-Symbole: echt vom Handy (icons.dex), bis dahin ein Buchstabe
static class Icons
{
    static readonly string Dir = Path.Combine(Tools.Data, "icons");
    static readonly Dictionary<string, ImageSource> cache = new Dictionary<string, ImageSource>();
    static string FileOf(string pkg) { return Path.Combine(Dir, pkg + ".png"); }

    public static ImageSource Get(AppInfo a)
    {
        ImageSource i; if (cache.TryGetValue(a.Package, out i)) return i;
        if (!File.Exists(FileOf(a.Package))) return Letter(a);
        try
        {
            var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.StreamSource = new MemoryStream(File.ReadAllBytes(FileOf(a.Package))); b.EndInit(); b.Freeze();
            return cache[a.Package] = Round(b);
        }
        catch { return Letter(a); }
    }
    // Vollflaechige Symbole rund zuschneiden (wie auf dem Pixel), freigestellte alte Symbole bleiben, wie sie sind
    static BitmapSource Round(BitmapSource b)
    {
        var px = new byte[4]; new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(b.PixelWidth / 10, b.PixelHeight / 10, 1, 1), px, 4, 0); if (px[3] < 200) return b;
        return Draw(delegate (DrawingContext dc) { dc.PushClip(new EllipseGeometry(new Point(72, 72), 72, 72)); dc.DrawImage(b, new Rect(0, 0, 144, 144)); dc.Pop(); });
    }
    static ImageSource Letter(AppInfo a)
    {
        return Draw(delegate (DrawingContext dc)
        {
            dc.DrawEllipse(Look.Accent, null, new Point(72, 72), 72, 72);
            var si = new StringInfo(a.Name); string ch = si.LengthInTextElements > 0 ? si.SubstringByTextElements(0, 1).ToUpper() : "?";
#pragma warning disable 618
            var t = new FormattedText(ch, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(Look.Font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 68, Look.OnAccent);
#pragma warning restore 618
            dc.DrawText(t, new Point(72 - t.Width / 2, 72 - t.Height / 2));
        });
    }
    static BitmapSource Draw(Action<DrawingContext> f)
    {
        var v = new DrawingVisual(); RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality); using (var dc = v.RenderOpen()) f(dc);
        var b = new RenderTargetBitmap(144, 144, 96, 96, PixelFormats.Pbgra32); b.Render(v); b.Freeze(); return b;
    }
    public static DateTime Stamp(AppInfo a) { return File.Exists(FileOf(a.Package)) ? File.GetLastWriteTimeUtc(FileOf(a.Package)) : DateTime.MinValue; }
    // Ohne Farbe fuer den Kamerabalken (cut) wird er ausgespart, der Hintergrund scheint durch
    static void Phone(DrawingContext dc, Rect r, Brush fill, Brush cut)
    {
        var body = new RectangleGeometry(r, r.Width * .2, r.Width * .2); var bar = new RectangleGeometry(new Rect(r.X + r.Width * .2, r.Y + r.Height * .13, r.Width * .6, r.Height * .17), r.Width * .06, r.Width * .06);
        if (cut == null) { dc.DrawGeometry(fill, null, new CombinedGeometry(GeometryCombineMode.Exclude, body, bar)); return; }
        dc.DrawGeometry(fill, null, body); dc.DrawGeometry(cut, null, bar);
    }
    // Telefon im Infobereich: Umriss mit Kamerabalken, ohne Verbindung grau (40 % Deckkraft) und durchgestrichen. Linienstaerke wie bei den Windows-Symbolen
    // (Akku, WLAN, Mikrofon): ein Sechzehntel der Symbolgroesse. In echter Groesse gezeichnet und aussen auf ganze Pixel gelegt, damit es scharf bleibt.
    public static System.Drawing.Icon Tray(bool darkBar, bool on, int size)
    {
        double k = size / 16.0; Func<double, double> px = v => Math.Round(v * k); var color = new SolidColorBrush(darkBar ? Colors.White : Color.FromRgb(0x1A, 0x1A, 0x1A));
        Func<double, double, double, double, double, Geometry> box = (x, y, w, h, c) => new RectangleGeometry(new Rect(x, y, w, h), c, c);
        double l = px(3), b = size - 2 * l, side = px(2);
        Geometry shape = new CombinedGeometry(GeometryCombineMode.Exclude, box(l, 0, b, size, 2 * k), box(l + k, k, b - 2 * k, size - 2 * k, 1.75 * k));
        shape = new CombinedGeometry(GeometryCombineMode.Union, shape, box(l + side, px(3), b - 2 * side, px(2), k / 2));
        Func<double, Geometry> slash = v => new LineGeometry(new Point(1.5 * k, 2.5 * k), new Point(14.5 * k, 15.5 * k)).GetWidenedPathGeometry(new Pen(color, v * k) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
        if (!on) shape = new CombinedGeometry(GeometryCombineMode.Exclude, shape, slash(3));      // freier Rand um den Strich, damit er sich vom Umriss abhebt
        // Achtfach gross zeichnen und selbst mitteln: WPF glaettet so kleine Ecken sonst ungleichmaessig
        const int Z = 8; int n = size * Z; var d = new DrawingVisual(); using (var dc = d.RenderOpen()) { dc.PushTransform(new ScaleTransform(Z, Z)); dc.PushOpacity(on ? 1 : 0.4); dc.DrawGeometry(color, null, shape); dc.Pop(); if (!on) dc.DrawGeometry(color, null, slash(1)); }
        var r = new RenderTargetBitmap(n, n, 96, 96, PixelFormats.Pbgra32); r.Render(d); var big = new byte[n * n * 4]; r.CopyPixels(big, n * 4, 0); var pix = new byte[size * size * 4];
        for (int i = 0; i < size * size; i++)
        {
            int sum = 0; for (int j = 0; j < Z * Z; j++) sum += big[((i / size * Z + j / Z) * n + i % size * Z + j % Z) * 4 + 3];
            pix[i * 4] = color.Color.B; pix[i * 4 + 1] = color.Color.G; pix[i * 4 + 2] = color.Color.R; pix[i * 4 + 3] = (byte)(sum / (Z * Z));
        }
        // Als ICO mit PNG-Inhalt laden: Bitmap.GetHicon rechnet die Deckkraft doppelt ein, halbdurchsichtige Punkte (Ecken) wuerden zu dunkel
        var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pix, size * 4))); var png = new MemoryStream(); enc.Save(png);
        var ico = new MemoryStream(); var o = new BinaryWriter(ico); foreach (short s in new short[] { 0, 1, 1, (short)(size | size << 8), 0, 1, 32 }) o.Write(s);
        o.Write((int)png.Length); o.Write(22); o.Write(png.ToArray()); ico.Position = 0; return new System.Drawing.Icon(ico, size, size);
    }
    // Fehlende Symbole vom Handy holen. Stuerzt der Helfer an einer App ab, geht es ohne diese weiter.
    public static bool Fetch(Device d, List<AppInfo> apps)
    {
        Directory.CreateDirectory(Dir);
        var want = apps.Select(a => a.Package).Where(p => !File.Exists(FileOf(p))).ToList(); if (want.Count == 0) return false;
        const string R = "/data/local/tmp/phonecast-icons"; string s = "-s " + d.Target + " ", tmp = Path.Combine(Tools.Data, "icons-neu"); bool any = false;
        Tools.Adb(s + "push \"" + Path.Combine(Path.GetDirectoryName(Tools.Dir), "icons.dex") + "\" " + R + ".dex", 10000);
        for (int round = 0; round < 8 && want.Count > 0; round++)
        {
            Tools.Adb(s + "shell \"rm -rf " + R + "; mkdir -p " + R + "; CLASSPATH=" + R + ".dex app_process / Icons " + string.Join(" ", want) + " >/dev/null 2>&1\"", 60000);
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            Tools.Adb(s + "pull " + R + " \"" + tmp + "\"", 30000);
            if (Directory.Exists(tmp))
                foreach (string f in Directory.GetFiles(tmp))
                    if (new FileInfo(f).Length > 0 && !File.Exists(FileOf(Path.GetFileName(f)))) { File.Move(f, FileOf(Path.GetFileName(f))); any = true; }
            want = want.Where(p => !File.Exists(FileOf(p))).ToList(); if (want.Count > 0) want.RemoveAt(0);
        }
        Tools.Adb(s + "shell rm -rf " + R + " " + R + ".dex", 5000); if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        return any;
    }
}

// Bildschirmtastatur am Handy: War sie offen und klickt man ins PC-Fenster, blendet Android sie aus, ohne es der Handy-App zu sagen.
// Die App haelt sie weiter fuer sichtbar, und erneutes Antippen des Feldes bewirkt nichts. Erst ein Wechsel der Tastatur loest das.
static class PhoneKeys
{
    static int busy; static volatile bool again;
    public static void Back(Device d)      // das Handy selbst wird wieder bedient
    {
        again = true; if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) return;
        ThreadPool.QueueUserWorkItem(delegate { try { while (again) { again = false; Fix(d); } } catch (Exception ex) { Tools.Log("Handy-Tastatur: " + ex.Message); } finally { Interlocked.Exchange(ref busy, 0); } });
    }
    static void Fix(Device d)
    {
        string s = "-s " + d.Target + " shell ";
        for (int i = 0; i < 2; i++) { Thread.Sleep(200); if (!Stuck(Tools.Adb(s + "\"dumpsys input_method | grep -m1 -oE 'mInputShown=(true|false)'; dumpsys window windows | grep -E '^  Window #|mDisplayId=|non-default-visibility types:|mTopFocusedDisplayId='; echo @@E\"", 4000))) return; }
        string[] ime = Tools.Adb(s + "\"settings get secure default_input_method; ime list -s\"", 4000).Split('\n').Select(l => l.Trim()).Where(l => Regex.IsMatch(l, @"^[\w.]+/[\w.$]+$")).ToArray();
        // nie ueber eine Sprach-Eingabe: die schaltet kurz das Mikrofon ein
        string other = ime.Skip(1).Where(l => l != ime[0] && !Regex.IsMatch(l, "(?i)voice|speech|asr|tts")).OrderByDescending(l => l.Contains("Autofill")).FirstOrDefault();
        if (other == null) { Tools.Log("Handy-Tastatur haengt, keine zweite Eingabe zum Umschalten"); return; }
        Tools.Adb(s + "\"ime set '" + other + "'; ime set '" + ime[0] + "' || ime set '" + ime[0] + "'\"", 6000); Tools.Log("Handy-Tastatur wieder eingeblendet");
    }
    // Ein Fenster am Handy verlangt die Tastatur, sie ist aber nicht da
    static bool Stuck(string r)
    {
        if (!r.Contains("@@E") || !r.Contains("mInputShown=false") || !Regex.IsMatch(r, @"mTopFocusedDisplayId=0\b")) return false;
        return Regex.Split(r, @"(?m)^  Window #").Any(w => Regex.IsMatch(w, @"mDisplayId=0\b") && Regex.IsMatch(w, @"types:[^\n]*\bime\b"));
    }
}
// ---------------------------------------------------------------- Fenster einer Handy-App
// Windows-Fenster mit Fluent-Titelleiste (Mica, 32 px, echte Windows-Knoepfe samt Andock-Layouts), darin liegt das randlose scrcpy-Fenster mit dem Bild.
[ComImport, Guid("56FDF342-FD6D-11d0-958A-006097C9A090"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface ITaskbarList { void HrInit(); void AddTab(IntPtr h); void DeleteTab(IntPtr h); }
[ComImport, Guid("56FDF344-FD6D-11d0-958A-006097C9A090")] class TaskbarList { }
sealed class CastWindow : Window
{
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int k);
    public static readonly object StartLock = new object();
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    static Win.RECT lastPlace; static bool havePlace; Win.RECT normal;       // letzte Stelle in echten Pixeln: gilt auch ueber Monitore mit verschiedener Skalierung hinweg

    Device device; readonly Func<string, AppInfo> lookup;
    AppInfo app; string first; Process proc; IntPtr stream, frame; int display = -1, busy; bool live, restricted = true, judged, seen, everFree, told; string why = ""; int chromeW = -1, chromeH, dens = 480, sentW, sentH; double zoomNow = 1; SizeLink link; DateTime sized = DateTime.MinValue; readonly DispatcherTimer resize = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) }; readonly Stopwatch since = new Stopwatch(); TextBlock cardGlyph, cardHead, cardText; public static event Action<string> ProtectedAtStart; volatile bool again; Process events; string[] tasksNow = new string[0]; readonly HashSet<string> ran = new HashSet<string>();
    readonly Image icon = new Image { Width = 16, Height = 16 }, splash = new Image { Width = 96, Height = 96 };
    readonly TextBlock title; readonly Border host, card; readonly Button backBtn; const int Bar = 32;
    readonly DispatcherTimer poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) }, focus = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
    [DllImport("dwmapi.dll")] static extern bool DwmDefWindowProc(IntPtr h, int m, IntPtr w, IntPtr l, out IntPtr r);
    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")] static extern IntPtr DefWindowProc(IntPtr h, int m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr h, IntPtr rgn, bool redraw);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int l, int t, int r, int b, int w, int h);
    [DllImport("user32.dll")] static extern bool IsWindowArranged(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] static extern int GetSystemMetricsForDpi(int i, uint dpi);
    public string Package { get { return app.Package; } } public Device Phone { get { return device; } }

    public CastWindow(AppInfo a, Func<string, AppInfo> find, double shift)
    {
        lookup = find; app = a; first = a.Package;
        WindowStartupLocation = WindowStartupLocation.Manual; MinWidth = 300; MinHeight = 320; FontFamily = Look.Font; Foreground = Look.Text; Background = Brushes.Transparent;
        Rect wa = SystemParameters.WorkArea;
        
        {   // Standardgroesse: wie das Handy (Pixel: 427 x 952 dp), soweit der Bildschirm reicht
            Height = Math.Min(952 + Bar + 8, wa.Height * .9); Width = Math.Min(427, (Height - Bar - 8) * .449) + 16;       // 8 px: unsichtbarer Anfassrand von Windows
            Left = wa.Left + (wa.Width - Width) / 2; Top = wa.Top + (wa.Height - Height) / 2;
        }

        // Titelleiste nach Fluent: Zurueck, App-Symbol 16 px, Name in "Caption" (12/16); Minimieren, Maximieren und Schliessen zeichnet Windows selbst
        backBtn = Look.Flat(Look.Glyph("\uE72B", 12, Look.Text), Lang.T("Zurück", "Back"), Look.Clear, Look.Hover, 4); backBtn.Width = 40; backBtn.Height = 28; backBtn.Margin = new Thickness(2, 0, 10, 0); backBtn.Focusable = false; backBtn.ToolTip = Lang.T("Zurück", "Back"); backBtn.Click += delegate { GoBack(); };
        title = Look.Label("", 12, 16, Look.Small, FontWeights.Normal, Look.Text); title.VerticalAlignment = VerticalAlignment.Center; title.Margin = new Thickness(12, 0, 150, 0); title.TextTrimming = TextTrimming.CharacterEllipsis;
        var bar = new DockPanel { Height = Bar }; bar.Children.Add(backBtn); bar.Children.Add(icon); bar.Children.Add(title);

        // Geschuetzte Inhalte (Banking, Passwoerter ...): Hinweisseite statt eines schwarzen Bildes
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(24) };
        cardGlyph = Look.Glyph("\uEA18", 40, Look.Accent); sp.Children.Add(cardGlyph); sp.Children.Add(cardIcon); RenderOptions.SetBitmapScalingMode(cardIcon, BitmapScalingMode.HighQuality);
        var head = cardHead = Look.Label(Lang.T("Inhalt kann nicht übertragen werden", "Can't show this content"), 20, 28, Look.Title, FontWeights.SemiBold, Look.Text); head.Margin = new Thickness(0, 16, 0, 4);
        var text = cardText = Look.Label(Lang.T("Dieser Inhalt ist geschützt und nur auf dem Handy sichtbar.", "This content is protected and only visible on your phone."), 14, 20, Look.Font, FontWeights.Normal, Look.Soft);
        foreach (var t in new[] { head, text }) { t.TextAlignment = TextAlignment.Center; t.TextWrapping = TextWrapping.Wrap; sp.Children.Add(t); }
        cardAct = Look.Label("", 14, 20, Look.Font, FontWeights.Normal, Look.OnAccent);
        cardBtn = Look.Flat(cardAct, "", Look.Accent, Look.Accent, 4); cardBtn.MinWidth = 120; cardBtn.Padding = new Thickness(12, 0, 12, 0); cardBtn.HorizontalAlignment = HorizontalAlignment.Center; cardBtn.Height = 32; cardBtn.Margin = new Thickness(0, 24, 0, 0);
        cardBtn.Click += delegate { if (!Offline) { GoBack(); return; } quick = 0; Wait("connecting"); if (Retry != null) Retry(); }; sp.Children.Add(cardBtn);
        card = new Border { Child = sp, Background = Look.Page, Visibility = Visibility.Collapsed };

        var inner = new Grid(); splash.VerticalAlignment = VerticalAlignment.Center; splash.HorizontalAlignment = HorizontalAlignment.Center;
        RenderOptions.SetBitmapScalingMode(splash, BitmapScalingMode.HighQuality); RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
        veil = new Image { Stretch = Stretch.Fill, Visibility = Visibility.Collapsed }; soft = new Image { Stretch = Stretch.Fill, Opacity = 0 }; foreach (var i in new[] { veil, soft }) RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.Linear); tint = new Border { Background = Look.Page, Opacity = 0 };
        inner.ClipToBounds = true; inner.Children.Add(veil); inner.Children.Add(soft); inner.Children.Add(tint); inner.Children.Add(splash);
        // Handy schickt noch kein Bild: frei auf dem unscharfen Bild, gestaltet wie die Hinweisseite
        late = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(24), Visibility = Visibility.Collapsed };
        late.Children.Add(lateIcon); RenderOptions.SetBitmapScalingMode(lateIcon, BitmapScalingMode.HighQuality);
        var lateHead = Look.Label(Lang.T("Warte auf dein Handy …", "Waiting for your phone …"), 20, 28, Look.Title, FontWeights.SemiBold, Look.Text); lateHead.Margin = new Thickness(0, 16, 0, 4);
        var lateText = Look.Label(Lang.T("Das Bild erscheint gleich. Bleibt es aus, entsperre dein Handy kurz.", "The picture appears in a moment. If it doesn't, unlock your phone briefly."), 14, 20, Look.Font, FontWeights.Normal, Look.Soft);
        foreach (var t in new[] { lateHead, lateText }) { t.TextAlignment = TextAlignment.Center; t.TextWrapping = TextWrapping.Wrap; late.Children.Add(t); }
        inner.Children.Add(late); inner.Children.Add(card); fade.Tick += delegate { Fade(); };
        host = new Border { Background = Look.Page, Child = inner };
        var all = new DockPanel(); DockPanel.SetDock(bar, Dock.Top); all.Children.Add(bar); all.Children.Add(host); Content = all;

        SourceInitialized += delegate
        {
            frame = new WindowInteropHelper(this).Handle; Look.Backdrop(this, 2, Look.Whole); HwndSource.FromHwnd(frame).AddHook(Frame); Win.SetWindowPos(frame, IntPtr.Zero, 0, 0, 0, 0, 0x37);      // FRAMECHANGED
            Win.RECT own; if (Places().TryGetValue(app.Package, out own)) PutBack(own, 0); else if (havePlace) PutBack(lastPlace, shift);      // jede App wieder an ihrer eigenen Stelle
            Entries.Tag(frame, app);       // eigene Kennung je App: gehoert in der Taskleiste zur angehefteten App
            Dispatcher.BeginInvoke((Action)Fit, DispatcherPriority.Loaded);
        };
        LocationChanged += delegate { Place(); }; host.SizeChanged += delegate { Place(); if (!dragging) Dispatcher.BeginInvoke((Action)Fit, DispatcherPriority.Loaded); };      // auch beim Andocken
        StateChanged += delegate
        {
            int top = WindowState == WindowState.Maximized ? Inset() : 0; all.Margin = new Thickness(0, top * 96.0 / GetDpiForWindow(frame), 0, 0);
            Dispatcher.BeginInvoke((Action)delegate { Place(); Fit(); }, DispatcherPriority.Loaded);
        };
        ContentRendered += delegate { rendered = true; if (device != null && !started) Start(); };
        focus.Tick += delegate { GiveFocus(); Light(); Stay(); }; resize.Tick += delegate { resize.Stop(); Resize(); }; poll.Tick += delegate { Poll(); };
        Closing += delegate { if (normal.R > normal.L) { lastPlace = normal; havePlace = true; Keep(app.Package, normal); } };
        Closed += delegate
        {
            closed = true; poll.Stop(); focus.Stop(); resize.Stop(); fade.Stop(); live = false; Process ev = events; events = null; if (ev != null) try { ev.Kill(); } catch { } Process p = proc; IntPtr s = stream; if (p == null) return;
            if (s != IntPtr.Zero) Win.PostMessage(s, 0x10, IntPtr.Zero, IntPtr.Zero);
            string[] all2 = ran.ToArray(); Device dv = device;
            ThreadPool.QueueUserWorkItem(delegate { Finish(p); Fresh(dv, all2, 18); });
        };
        Show(a);
    }
    // Wieder dort oeffnen, wo zuletzt ein Fenster war, aber immer ganz auf dem Bildschirm
    // Stelle je App, auch ueber einen Neustart hinweg (echte Pixel)
    static Dictionary<string, Win.RECT> places; static readonly string PlaceFile = Path.Combine(Tools.Data, "fenster.txt");
    static Dictionary<string, Win.RECT> Places()
    {
        if (places != null) return places; places = new Dictionary<string, Win.RECT>();
        try
        {
            if (File.Exists(PlaceFile)) foreach (string l in File.ReadAllLines(PlaceFile))
            {
                string[] f = l.Split('\t'); int a, b, c, d;
                if (f.Length == 5 && int.TryParse(f[1], out a) && int.TryParse(f[2], out b) && int.TryParse(f[3], out c) && int.TryParse(f[4], out d) && c > a && d > b) places[f[0]] = new Win.RECT { L = a, T = b, R = c, B = d };
            }
        }
        catch { }
        return places;
    }
    static void Keep(string pkg, Win.RECT r)
    {
        Places()[pkg] = r;
        try { File.WriteAllLines(PlaceFile, places.Select(kv => kv.Key + "\t" + kv.Value.L + "\t" + kv.Value.T + "\t" + kv.Value.R + "\t" + kv.Value.B).ToArray()); } catch { }
    }
    void PutBack(Win.RECT q, double shift)
    {
        Win.RECT mon, w; int s = (int)Math.Round(shift), cw = q.R - q.L, ch = q.B - q.T;
        for (int i = 0; i < 2; i++)      // beim ersten Mal kann die Skalierung wechseln, dann gilt erst die zweite Groesse
        {
            Win.SetWindowPos(frame, IntPtr.Zero, q.L + s, q.T + s, cw, ch, 0x4 | 0x10); Win.MonitorOf(frame, out mon, out w);
            cw = Math.Min(cw, w.R - w.L); ch = Math.Min(ch, w.B - w.T); q.L = Math.Max(w.L, Math.Min(q.L + s, w.R - cw)) - s; q.T = Math.Max(w.T, Math.Min(q.T + s, w.B - ch)) - s;
        }
        Win.SetWindowPos(frame, IntPtr.Zero, q.L + s, q.T + s, cw, ch, 0x4 | 0x10);
    }
    static void Finish(Process p) { try { if (!p.WaitForExit(1500)) p.Kill(); } catch { } }

    // Viele Apps merken sich die Bildschirmdichte beim Prozessstart. Auch die Bildschirmgroesse. Wandert ein Prozess zwischen Handy und PC-Fenster,
    // stimmen danach die Groessen nicht. Darum laeuft eine App auf jedem Bildschirm in einem frischen Prozess.
    // "am kill" beendet nur Prozesse im Hintergrund: was am Handy vorne ist, Musik spielt oder telefoniert, bleibt; Benachrichtigungen kommen weiter.
    public static void Fresh(Device dv, string[] pkgs, int tries)
    {
        var left = pkgs.Where(p => Regex.IsMatch(p, @"^[\w.]+$")).Distinct().ToList(); var pids = new Dictionary<string, string>();
        for (int i = 0; i < tries && left.Count > 0; i++)
        {
            if (i > 0) Thread.Sleep(i < 7 ? 1500 : 5000);      // direkt nach dem Schliessen gilt die App noch kurz als vorne, manche gleichen danach noch ab
            string r = Tools.Adb("-s " + dv.Target + " shell \"" + string.Join("; ", left.Select(p => "echo " + p + ":$(pidof " + p + "); am kill " + p + "; echo " + p + "=$(pidof " + p + ")")) + "\"", 6000);
            foreach (string p in left.ToArray())
            {   // Dienste (z. B. fuer Nachrichten) startet Android sofort neu: entscheidend ist, dass es ein anderer Prozess ist
                Match v = Regex.Match(r, "(?m)^" + Regex.Escape(p) + @":([\d ]*)\s*$"), n = Regex.Match(r, "(?m)^" + Regex.Escape(p) + @"=([\d ]*)\s*$"); if (!v.Success || !n.Success) continue;
                if (!pids.ContainsKey(p)) pids[p] = v.Groups[1].Value.Trim();
                if (pids[p] == "") { left.Remove(p); continue; }      // lief gar nicht
                if (n.Groups[1].Value.Trim() != pids[p]) { left.Remove(p); Tools.Log("App-Prozess beendet: " + p); }
            }
        }
        foreach (string p in left) Tools.Log("App-Prozess laeuft weiter (vorne oder aktiv): " + p);
    }
    public void Stop() { Process p = proc; Close(); if (p != null) Finish(p); }

    void Show(AppInfo a) { app = a; page = ""; formed = false; lock (ran) ran.Add(a.Package); Title = a.Name; title.Text = a.Name; icon.Source = AppIcons.Draw(a, 32); Icon = AppIcons.ForWindow(a); if (frame != IntPtr.Zero) { Entries.Tag(frame, a); Fit(); } splash.Source = cardIcon.Source = lateIcon.Source = Icons.Get(a); }
    int Inset() { uint d = GetDpiForWindow(frame); return GetSystemMetricsForDpi(33, d) + GetSystemMetricsForDpi(92, d); }      // so weit ragt ein maximiertes Fenster ueber den Bildschirm hinaus
    int Px(double v) { return (int)Math.Round(v * GetDpiForWindow(frame) / 96.0); }

    // Nur die obere Windows-Leiste wird durch unsere ersetzt: Anfassraender, Andocken, Schatten und Systemmenue bleiben die echten
    IntPtr Frame(IntPtr h, int m, IntPtr w, IntPtr l, ref bool done)
    {
        IntPtr r;
        if (m == 0x83 && w != IntPtr.Zero)        // WM_NCCALCSIZE
        {
            int top = Marshal.ReadInt32(l, 4); DefWindowProc(h, m, w, l); Marshal.WriteInt32(l, 4, top); done = true; return IntPtr.Zero;
        }
        if ((m == 0x84 || m == 0x2A2) && DwmDefWindowProc(h, m, w, l, out r)) { done = true; return r; }       // Windows-Knoepfe (auch Andock-Layouts beim Zeigen)
        if (m == 0x86 && w == IntPtr.Zero && live && GetForegroundWindow() == stream) { done = true; return DefWindowProc(h, m, new IntPtr(1), l); }      // WM_NCACTIVATE
        if (m == 0x24 && chromeW >= 0 && Sizes() != null)        // WM_GETMINMAXINFO: nie groesser als das Bild, das Android fuer die App zeichnet
        {
            DefWindowProc(h, m, w, l); double[] v = Sizes(); Win.RECT mx;
            Marshal.WriteInt32(l, 24, Px(MinWidth)); Marshal.WriteInt32(l, 28, Px(MinHeight));
            int tw = Marshal.ReadInt32(l, 32) - chromeW, th = Marshal.ReadInt32(l, 36) - chromeH, cw = tw, ch = th;
            if (!Fills(v, tw, th)) { Narrow(v, ref cw, ref ch); if (v[1] > 0) { cw = Math.Min(cw, (int)v[1]); ch = Math.Min(ch, (int)v[2]); } if (v[0] > 0) cw = Math.Min(cw, (int)(ch * v[0])); else ch = Math.Min(ch, (int)(cw / -v[0])); }
            Marshal.WriteInt32(l, 32, Math.Max(cw + chromeW, Px(MinWidth))); Marshal.WriteInt32(l, 36, Math.Max(ch + chromeH, Px(MinHeight)));
            Win.RECT mon, work; Win.MonitorOf(h, out mon, out work);
            if (MaxRect(out mx)) { Marshal.WriteInt32(l, 8, mx.R - mx.L); Marshal.WriteInt32(l, 12, mx.B - mx.T); Marshal.WriteInt32(l, 16, mx.L - mon.L); Marshal.WriteInt32(l, 20, mx.T - mon.T); }
            done = true; return IntPtr.Zero;
        }
        if (m == 0x214 && chromeW >= 0 && Sizes() != null)       // WM_SIZING: beim Ziehen das Seitenverhaeltnis der App einhalten
        {
            double[] v = Sizes(); var rc = (Win.RECT)Marshal.PtrToStructure(l, typeof(Win.RECT)); int e = w.ToInt32(), cw = rc.R - rc.L - chromeW, ch = rc.B - rc.T - chromeH;
            bool free = Fills(v, cw, ch);
            if (!free && v[1] > 0 && (e == 3 || e == 6)) cw = int.MaxValue;      // feste Groesse: Ziehen an oberer/unterer Kante bestimmt die Hoehe, die Breite folgt
            else if (!free && v[1] > 0 && (e == 1 || e == 2)) ch = int.MaxValue;
            if (!free && v[1] > 0) { if (cw == int.MaxValue) cw = (int)(Math.Min(ch, v[2]) * v[0]); if (ch == int.MaxValue) ch = (int)(Math.Min(cw, v[1]) / v[0]); }
            // App, die nur grosse Flaechen quer fuellt: ein breites Fenster bleibt an der kleinsten passenden Hoehe stehen, statt ploetzlich schmal zu werden
            int least = (int)Math.Ceiling(WideDp * Math.Max(Zoom(), dens / 160.0 * cw / limit)) + 1; Win.RECT now; Win.GetWindowRect(h, out now); Win.RECT mon2, room; Win.MonitorOf(h, out mon2, out room);
            if (v[0] == 1 && !Fills(v, cw, ch) && now.R - now.L - chromeW > now.B - now.T - chromeH && e != 1 && e != 2 && least + chromeH <= room.B - room.T && Fills(v, cw, least)) ch = least;
            Limit(v, ref cw, ref ch, v[1] > 0);
            int nw = cw + chromeW, nh = ch + chromeH;
            if (e == 1 || e == 4 || e == 7) rc.L = rc.R - nw; else rc.R = rc.L + nw;
            if (e == 3 || e == 4 || e == 5) rc.T = rc.B - nh; else rc.B = rc.T + nh;
            Marshal.StructureToPtr(rc, l, false); done = true; return new IntPtr(1);
        }
        if (m == 0xA1) { int hit = w.ToInt32(); edge = hit >= 10 && hit <= 17; }      // Maustaste auf einem Rand (nicht auf der Titelleiste)
        if (m == 0x231)       // Ziehen beginnt: das Bild jetzt aufnehmen, solange sich noch nichts bewegt
        {
            dragging = true; sizing = edge; if (edge && live && !restricted && !covered && alpha > .95) { Forget(); Snapshot(); early = sharpNow != null; } edge = false;
        }
        if (m == 0x232) { dragging = sizing = false; Forget(); changed = DateTime.UtcNow; Dispatcher.BeginInvoke((Action)delegate { Fit(); Place(); }, DispatcherPriority.Loaded); }
        if (m == 0x2E0)       // WM_DPICHANGED: Monitor mit anderer Skalierung
        {

            Dispatcher.BeginInvoke((Action)delegate
            {
                if (!IsLoaded) return;
                Place(); Fit();
            }, DispatcherPriority.Loaded);
        }
        if (m == 0x84)        // WM_NCHITTEST
        {
            r = DefWindowProc(h, m, w, l); if (r != new IntPtr(1)) { done = true; return r; }
            Win.RECT q; Win.GetWindowRect(h, out q); int x = (short)(l.ToInt64() & 0xFFFF) - q.L, y = (short)(l.ToInt64() >> 16 & 0xFFFF) - q.T; bool z = IsZoomed(h);
            if (!z && y < Px(5)) { done = true; return new IntPtr(12); }                     // obere Kante ziehen
            if (y < Px(Bar) + (z ? Inset() : 0)) { int edge = Px(8); if (x < edge + Px(44)) return IntPtr.Zero; done = true; return new IntPtr(x < edge + Px(76) ? 3 : 2); }       // Symbol = Systemmenue, Rest = Titelleiste
        }
        return IntPtr.Zero;
    }

    Int32Rect Area()
    {
        Point a = host.PointToScreen(new Point(0, 0)), b = host.PointToScreen(new Point(host.ActualWidth, host.ActualHeight));
        return new Int32Rect((int)Math.Round(a.X), (int)Math.Round(a.Y), Math.Max(1, (int)Math.Round(b.X - a.X)), Math.Max(1, (int)Math.Round(b.Y - a.Y)));
    }
    // Der virtuelle Bildschirm hat immer die Dichte des Handys; nur das Bild wird verkleinert. Viele Apps rechnen Schrift und Symbole mit der Dichte
    // des Handys, das Layout aber mit der des Fensters: bei verschiedenen Werten wird alles zu gross, zu klein oder abgeschnitten.
    static readonly Dictionary<string, int> densities = new Dictionary<string, int>();
    public static int Density(Device dv)
    {
        lock (densities)
        {
            int k; if (densities.TryGetValue(dv.Target, out k)) return k;
            MatchCollection m = Regex.Matches(Tools.Adb("-s " + dv.Target + " shell wm density", 4000), @"density: (\d+)"); if (m.Count == 0) return 480;
            return densities[dv.Target] = int.Parse(m[m.Count - 1].Groups[1].Value);      // eine eigene Einstellung (Anzeigegroesse) steht zuletzt
        }
    }
    void Wanted(out int w, out int h) { Int32Rect a = Area(); Scale(a.Width, a.Height, Zoom(), dens, limit, out w, out h); }
    // Der Video-Encoder im Handy setzt selten kurz aus. scrcpy begrenzt das Bild dann dauerhaft, und zwar ohne das Seitenverhaeltnis zu halten:
    // die Grenze hier uebernehmen, damit das Bild nie gestaucht wird
    volatile int limit = 3840;
    void Limited(int max) { if (max < 640 || max >= limit) return; limit = max; Tools.Log("Handy begrenzt das Bild auf " + max + ": Groesse im richtigen Verhaeltnis neu anfordern"); if (live) Dispatcher.BeginInvoke((Action)delegate { changed = DateTime.UtcNow; resize.Stop(); resize.Start(); }); }
    static void Scale(int aw, int ah, double zoom, int k, int most, out int w, out int h)
    {
        double q = k / 160.0 / zoom; q = Math.Min(q, Math.Min((double)most / Math.Max(aw, ah), 2160.0 / Math.Min(aw, ah)));      // sehr grosse Fenster: Android zeichnet weniger Flaeche, dafuer groesser
        w = Math.Max(2, (int)Math.Round(aw * q) & ~1); h = Math.Max(2, (int)Math.Round(ah * q) & ~1);
    }
    int[] ToPhone(int pw, int ph) { int w, h; Scale(pw, ph, zoomNow, dens, limit, out w, out h); if (w != sentW || h != sentH) { sentW = w; sentH = h; sized = DateTime.UtcNow; } return new[] { w, h }; }
    void Resize()
    {
        if (sizing && covered) { resize.Start(); return; }
        if (!live || link == null || WindowState == WindowState.Minimized) return;
        int w, h; Wanted(out w, out h); if (w == sentW && h == sentH) return; if (link.Send(w, h)) { sentW = w; sentH = h; sized = DateTime.UtcNow; }
    }
    // scrcpy passt sein Fenster nach einem Groessenwechsel selbst an: wieder genau in den Rahmen legen
    void Stay()
    {
        if (!live || restricted || held || sizing && covered || WindowState == WindowState.Minimized) return;
        Win.RECT q; Win.GetWindowRect(stream, out q); Int32Rect a = Area(); if (q.L != a.X || q.T != a.Y || q.R - q.L != a.Width || q.B - q.T != a.Height) Place();
    }
    int shapeW, shapeH, shapeC;
    void Place()
    {
        if (IsLoaded && frame != IntPtr.Zero && WindowState == WindowState.Normal && !IsIconic(frame) && !IsZoomed(frame)) { Win.RECT q; Win.GetWindowRect(frame, out q); if (!IsWindowArranged(frame) && q.L > -30000 && q.T > -30000) normal = q;      /* nie die versteckte Lage eines minimierten Fensters merken */ chromeW = 2 * Inset(); chromeH = Px(Bar) + Inset(); }      // Rahmen um das Bild; nicht aus Area() messen, die haengt beim Skalieren kurz nach
        if (!live || WindowState == WindowState.Minimized || !IsLoaded) return;
        zoomNow = Zoom(); int ww, wh; Wanted(out ww, out wh); if (ww != sentW || wh != sentH) { resize.Stop(); resize.Start(); }
        if (restricted) { veilW = 0; return; }
        Int32Rect r = Area(); if (r.Width != veilW || r.Height != veilH) { if (veilW > 0) Cover(); veilW = r.Width; veilH = r.Height; }
        if (held)
        {   // noch sichtbar: nur mitnehmen und beim Verkleinern zuschneiden. Seine Groesse aendert sich erst, wenn es ausgeblendet ist, sonst laege ein halb schwarzes Bild ueber dem Schleier
            Win.SetWindowPos(stream, IntPtr.Zero, r.X, r.Y, 0, 0, 0x1 | 0x4 | 0x10 | 0x4000); if (r.Width < shapeW || r.Height < shapeH) { SetWindowRgn(stream, CreateRoundRectRgn(0, -2 * Px(8), r.Width + 1, r.Height + 1, 2 * Px(8), 2 * Px(8)), true); shapeC = -1; }
            return;
        }
        if (sizing && covered) return;      // unsichtbar: erst nach dem Loslassen anpassen, sonst bremst es das Ziehen
        Win.SetWindowPos(stream, IntPtr.Zero, r.X, r.Y, r.Width, r.Height, 0x4 | 0x10 | 0x4000);      // NOZORDER | NOACTIVATE | ASYNCWINDOWPOS
        int c = WindowState == WindowState.Maximized || IsWindowArranged(frame) ? 0 : Px(8); if (r.Width == shapeW && r.Height == shapeH && c == shapeC) return; shapeW = r.Width; shapeH = r.Height; shapeC = c;
        SetWindowRgn(stream, c == 0 ? IntPtr.Zero : CreateRoundRectRgn(0, -2 * c, r.Width + 1, r.Height + 1, 2 * c, 2 * c), true);      // unten rund wie das Windows-Fenster
    }
    // Groessenwechsel: Bis das Handy in der neuen Groesse gezeichnet hat, liegt das letzte Bild weich unscharf im Fenster, in der Mitte das App-Symbol.
    // Weichgezeichnet wird nur einmal je Aufnahme: ein BlurEffect rechnete bei jedem Schritt neu, das Fenster folgte der Maus dann nur halb so oft wie ein normales.
    readonly Image veil, soft; readonly Border tint; readonly StackPanel late; readonly Image lateIcon = new Image { Width = 64, Height = 64 }; BitmapSource sharpNow, softNow; bool early, edge;
    readonly DispatcherTimer fade = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
    int veilW, veilH; bool covered, dragging, sizing, held; double alpha = 1; volatile int texW, texH; DateTime changed, texAt; Stopwatch step = new Stopwatch();
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    void Cover()
    {
        changed = DateTime.UtcNow; if (covered) return;
        if (alpha > .95) { if (!early) Snapshot(); veil.Source = sharpNow; soft.Source = softNow; } Forget();      // sonst liegt das vorige Bild noch darunter
        Late(false); covered = held = true; alpha = 0; veil.Visibility = Visibility.Visible;
        int seen2 = 0; EventHandler drawn = null; drawn = delegate { if (++seen2 < 3) return; CompositionTarget.Rendering -= drawn; held = false; if (!live) return; if (covered) SetLayeredWindowAttributes(stream, 0, 0, 2); Place(); }; CompositionTarget.Rendering += drawn;      // erst ausblenden, wenn die Momentaufnahme wirklich gezeichnet ist
        Soften(1, .45, 160); step.Restart(); fade.Start();
    }
    void Forget() { early = false; sharpNow = softNow = null; }
    bool cardStays;
    void Clear() { if (cardStays) { cardStays = false; SetCard(""); card.Visibility = Visibility.Collapsed; } Late(false); veil.Source = soft.Source = null; veil.Visibility = Visibility.Collapsed; Soften(0, 0, 1); }
    void Soften(double blurred, double shade, int ms)
    {
        var t = new Duration(TimeSpan.FromMilliseconds(ms)); var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        soft.BeginAnimation(OpacityProperty, new DoubleAnimation(blurred, t) { EasingFunction = ease }); tint.BeginAnimation(OpacityProperty, new DoubleAnimation(shade, t) { EasingFunction = ease });
        splash.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, t) { EasingFunction = ease });
    }
    void Late(bool on)
    {
        late.Visibility = on ? Visibility.Visible : Visibility.Collapsed; splash.Visibility = on ? Visibility.Hidden : Visibility.Visible; if (!on) return;
        var t = new Duration(TimeSpan.FromMilliseconds(350)); late.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, t)); tint.BeginAnimation(OpacityProperty, new DoubleAnimation(.6, t));
    }
    void Snapshot() { Shoot(stream, true, out sharpNow, out softNow); }
    static void Shoot(IntPtr stream, bool both, out BitmapSource sharpNow, out BitmapSource softNow)
    {
        sharpNow = softNow = null;
        try
        {
            Win.RECT q; Win.GetWindowRect(stream, out q); int w = q.R - q.L, h = q.B - q.T; if (w < 32 || h < 32) return;
            using (var big = new System.Drawing.Bitmap(w, h)) using (var small = new System.Drawing.Bitmap(w / 2, h / 2))
            {
                using (var g = System.Drawing.Graphics.FromImage(big)) { IntPtr dc = g.GetHdc(); PrintWindow(stream, dc, 2); g.ReleaseHdc(dc); }
                using (var g = System.Drawing.Graphics.FromImage(small)) g.DrawImage(big, 0, 0, w / 2, h / 2);
                if (both) sharpNow = Source(small); using (var tiny = Scaled(small, w / 8, h / 8)) { Smooth(tiny); using (var even = Scaled(tiny, w / 3, h / 3)) softNow = Source(even); }
            }
        }
        catch (Exception ex) { Tools.Log("Momentaufnahme: " + ex.Message); }
    }
    static BitmapSource Source(System.Drawing.Bitmap m)
    {
        IntPtr b = m.GetHbitmap(); try { var s = Imaging.CreateBitmapSourceFromHBitmap(b, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); s.Freeze(); return s; } finally { DeleteObject(b); }
    }
    static System.Drawing.Bitmap Scaled(System.Drawing.Bitmap m, int w, int h)
    {
        var o = new System.Drawing.Bitmap(w, h);
        using (var g = System.Drawing.Graphics.FromImage(o)) using (var a = new System.Drawing.Imaging.ImageAttributes())
        {   // am Rand gespiegelt weiterrechnen, sonst wird er dunkel
            a.SetWrapMode(System.Drawing.Drawing2D.WrapMode.TileFlipXY); g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            g.DrawImage(m, new System.Drawing.Rectangle(0, 0, w, h), 0, 0, m.Width, m.Height, System.Drawing.GraphicsUnit.Pixel, a);
        }
        return o;
    }
    // Weichzeichnen: zweimal der Mittelwert ueber 5 Punkte, waagerecht und senkrecht
    static void Smooth(System.Drawing.Bitmap m)
    {
        int w = m.Width, h = m.Height; var d = m.LockBits(new System.Drawing.Rectangle(0, 0, w, h), System.Drawing.Imaging.ImageLockMode.ReadWrite, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        var p = new byte[w * h * 4]; var q = new byte[p.Length]; Marshal.Copy(d.Scan0, p, 0, p.Length);
        for (int pass = 0; pass < 4; pass++)
        {
            bool across = pass % 2 == 0;
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) for (int c = 0; c < 4; c++)
                    {
                        int sum = 0; for (int k = -2; k <= 2; k++) { int xx = across ? Math.Max(0, Math.Min(w - 1, x + k)) : x, yy = across ? y : Math.Max(0, Math.Min(h - 1, y + k)); sum += p[(yy * w + xx) * 4 + c]; }
                        q[(y * w + x) * 4 + c] = (byte)(sum / 5);
                    }
            var t = p; p = q; q = t;
        }
        Marshal.Copy(p, 0, d.Scan0, p.Length); m.UnlockBits(d);
    }
    void Fade()
    {
        if (!live) { fade.Stop(); return; }
        double dt = step.ElapsedMilliseconds; step.Restart(); DateTime now = DateTime.UtcNow; double idle = (now - changed).TotalMilliseconds;
        if (covered)
        {
            bool fits = texW - sentW >= 0 && texW - sentW <= 18 && texH - sentH >= 0 && texH - sentH <= 18 && !resize.IsEnabled;
            if (!fits && !dragging && !resize.IsEnabled && idle > 700 && texAt > sized && (now - texAt).TotalMilliseconds > 500)
            {   // genau eine Seite gekappt, die andere wie verlangt: das Handy begrenzt
                bool okW = Math.Abs(texW - sentW) <= 18, okH = Math.Abs(texH - sentH) <= 18; if (okW != okH && (okW ? texH < sentH : texW < sentW)) Limited(Math.Max(texW, texH) & ~15);
            }
            if (dragging || !(fits && idle > 450 && (now - texAt).TotalMilliseconds > 300) && idle < 4500) return;      // die App braucht nach dem Wechsel noch einen Moment zum Neuzeichnen
            if (!fits && link != null && (link.Empty || link.SizeAt < sized && idle < 10000))
            {   // bei gesperrtem Handy bleibt das Bild nach einem Wechsel oft sekundenlang aus: weiter verdecken, sonst waere das alte Bild auf die neue Groesse verzerrt
                if (late.Visibility != Visibility.Visible) { Late(true); Tools.Log("noch kein Bild in neuer Groesse: bleibt verdeckt"); }
                return;
            }
            covered = false; Tools.Log("neue Groesse da nach " + (int)idle + " ms" + (fits ? "" : " (Wartezeit abgelaufen)"));
        }
        alpha = Math.Min(1, alpha + dt / 200); SetLayeredWindowAttributes(stream, 0, (byte)Math.Round(255 * alpha), 2);
        if (alpha >= 1) { fade.Stop(); Clear(); }
    }
    // Wie gross Android eine App zeichnet, gemessen an den Raendern, die es selbst setzt. Je App: { Seitenverhaeltnis, hoechste Breite, hoechste Hoehe, immer }
    // Seitenverhaeltnis >0: Breite <= Hoehe * Wert, <0: Hoehe <= Breite / -Wert; Breite/Hoehe > 0: feste Groesse (App laesst sich nicht skalieren)
    // 1 = App nur im Hochformat: sie fuellt jede Flaeche, die nicht breiter als hoch ist (-1: nur im Querformat, umgekehrt). In einer falsch liegenden
    // Flaeche W x H zeichnet Android sie nur H * H / W breit; dieses Verhaeltnis haengt also allein vom Fenster ab und taugt nicht als Grenze.
    // Ab 600 dp kurzer Seite setzt Android die Vorgabe bei den meisten Apps ausser Kraft. immer = 1: bei dieser App nicht.
    // immer = 2: setzt sie ausser Kraft, aber die App ist fuer so grosse Flaechen nicht gemacht und malt z. B. selbst schwarze Balken: darunter bleiben.
    const int WideDp = 600;
    static Dictionary<string, double[]> fits; static readonly string FitFile = Path.Combine(Tools.Data, "groesse.txt");
    static double[] FitOf(string p)
    {
        if (fits == null)
        {
            fits = new Dictionary<string, double[]>();
            try
            {
                if (File.Exists(FitFile)) foreach (string l in File.ReadAllLines(FitFile))
                    {
                        string[] x = l.Split('\t'); if (x.Length != 4 && x.Length != 5) continue; var v = new double[4]; bool ok = true;
                        for (int i = 0; i < x.Length - 1; i++) ok &= double.TryParse(x[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]);
                        if (x.Length == 4) { if (v[1] > 0) continue; v[0] = Math.Sign(v[0]); }      // fruehere Fassung: Werte aus einem einzelnen Fenster, feste Groessen neu lernen
                        if (ok && v[0] != 0) fits[x[0]] = v;
                    }
            }
            catch { }
        }
        double[] r; return fits.TryGetValue(p, out r) ? r : null;
    }
    // bw x bh: Flaeche der App, dw x dh: Bildschirm, alles in Pixeln des virtuellen Bildschirms
    void Learn(string p, int bw, int bh, int dw, int dh)
    {
        bool narrow = bw < dw - 6, low = bh < dh - 6; if (!narrow && !low) return;      // duenne Raender beim Verkleinern zaehlen nicht
        double[] old = FitOf(p), v; double z = Zoom(), always = ShortDp(dw, dh) >= WideDp || old != null && old[3] == 1 && Math.Sign(old[0]) == (narrow ? 1 : -1) ? 1 : 0; if (old != null && old[3] == 2 && Math.Sign(old[0]) == (narrow ? 1 : -1)) always = 2;
        if (narrow && low)
        {   // verkleinert uebertragenes Bild: nur das Verhaeltnis stimmt, sonst wuerde die Grenze mit jedem Mal kleiner
            bool whole = !Shrunk(dw, dh); if (!whole && old != null && old[1] > 0) return;
            v = new double[] { (double)bw / bh, whole ? Math.Round(bw / z) : 0, whole ? Math.Round(bh / z) : 0, always };
        }
        else if (narrow ? dw > dh : dh > dw) v = new double[] { narrow ? 1 : -1, 0, 0, always };
        else v = new double[] { narrow ? (double)bw / bh : -(double)bw / bh, 0, 0, always };      // Raender trotz passender Lage: die App behaelt ihr eigenes Verhaeltnis
        if (old != null && old[1] > 0 && v[1] == 0) return;     // feste Groesse bleibt fest
        if (old != null && Math.Sign(old[0]) == Math.Sign(v[0]) && Math.Abs(old[0] - v[0]) < .015 && Math.Abs(old[1] - v[1]) < 4 && Math.Abs(old[2] - v[2]) < 4 && old[3] == v[3]) return;
        Store(p, v);
        if (p == app.Package) Fit();
    }
    static void Store(string p, double[] v)
    {
        fits[p] = v; Tools.Log("Groesse " + p + ": " + v[0].ToString("0.000", CultureInfo.InvariantCulture) + (v[1] > 0 ? ", hoechstens " + v[1] + "x" + v[2] : "") + (v[3] == 0 ? ", nur unter " + WideDp + " dp" : v[3] == 2 ? ", Fenster bleibt unter " + WideDp + " dp" : "")); Save();
    }
    static void Save()
    {
        try { File.WriteAllLines(FitFile, fits.Select(x => x.Key + "\t" + string.Join("\t", x.Value.Select(d => d.ToString("0.####", CultureInfo.InvariantCulture)).ToArray())).ToArray()); } catch { }
    }
    // Verlangt die App Hoch- oder Querformat und Android haelt sich ab 600 dp nicht daran, laeuft sie in einer Form, fuer die sie nicht gemacht ist.
    // Ein Kennzeichen fuer selbst gemalte Balken gibt es nicht, die verlangte Ausrichtung ist der einzige Hinweis. Es zaehlt die erste Seite, die stehen bleibt:
    // eine einzelne Hochformat-Seite in einer sonst freien App soll das Fenster nicht verkleinern.
    string page = ""; DateTime pageAt; int form; bool formed;      // form: 1 hoch, -1 quer, 0 frei
    void Shape(string p, string activity, int asks, bool boxed)
    {
        DateTime now = DateTime.UtcNow; string at = p + "/" + activity; if (at != page) { page = at; pageAt = now; return; }
        if ((now - pageAt).TotalSeconds < 1.5 || (now - sized).TotalSeconds < 1.5) return;
        double[] v = FitOf(p); if (!formed) { formed = true; form = asks; if (asks == 0 && v != null && v[3] == 2) { fits.Remove(p); Tools.Log("Groesse " + p + ": wieder frei"); Save(); return; } }
        if (form == 0 || asks != form || boxed || v != null && (v[3] != 0 || v[1] > 0)) return;
        Int32Rect a = Area(); if (texW <= 0 || ShortDp(a.Width, a.Height) < WideDp) return;
        Store(p, new double[] { form, 0, 0, 2 }); Fit();
    }
    // Unter 600 dp frieren manche Apps in der Groesse ein, die sie gerade haben. Fuellen sie wieder ein grosses Fenster (oder starten neu), gilt das nicht mehr.
    static void Thaw(string p) { double[] v = FitOf(p); if (v != null && v[3] == 0 && (v[1] > 0 || Math.Abs(v[0]) != 1)) Store(p, new double[] { Math.Sign(v[0]), 0, 0, 0 }); }
    // groesste erlaubte Bildflaeche in einem Rahmen von cw x ch (Pixel)
    // feste Groessen sind fuer 100 % gespeichert: auf die Windows-Skalierung dieses Fensters umrechnen
    double Zoom() { uint d = frame == IntPtr.Zero ? 0 : GetDpiForWindow(frame); return d == 0 ? 1 : d / 96.0; }
    double[] Sizes() { double[] v = FitOf(app.Package); if (v == null) return null; double z = Zoom(); return new double[] { v[0], Math.Round(v[1] * z), Math.Round(v[2] * z), v[3] }; }
    // kurze Seite des Handy-Bildschirms (dp), den eine Bildflaeche von cw x ch Pixeln bekommt
    int ShortDp(int cw, int ch) { int w, h; Scale(cw, ch, Zoom(), dens, limit, out w, out h); return Math.Min(w, h) * 160 / dens; }
    bool Shrunk(int cw, int ch) { int w, h; Scale(cw, ch, Zoom(), dens, limit, out w, out h); return Math.Max(w, h) < Math.Max(cw, ch) * dens / 160.0 / Zoom() - 4; }
    bool Fills(double[] v, int cw, int ch) { return v[3] == 0 && ShortDp(cw, ch) >= WideDp; }
    // immer = 2: kurze Seite unter 600 dp halten
    void Narrow(double[] v, ref int cw, ref int ch) { if (v[3] != 2) return; int most = (int)((WideDp - 1) * Zoom()); if (v[0] > 0) cw = Math.Min(cw, most); else ch = Math.Min(ch, most); }
    void Limit(double[] v, ref int cw, ref int ch, bool exact)
    {
        if (Fills(v, cw, ch)) return; Narrow(v, ref cw, ref ch);
        if (v[1] > 0) { cw = Math.Min(cw, (int)v[1]); ch = Math.Min(ch, (int)v[2]); }
        double q = v[0];
        if (q > 0) { if (cw > ch * q) cw = (int)(ch * q); else if (exact && ch > cw / q) ch = (int)(cw / q); }
        else { if (ch > cw / -q) ch = (int)(cw / -q); else if (exact && cw > ch * -q) cw = (int)(ch * -q); }
        int least = Px(MinWidth) - 2 * Inset(); if (q > 0 && q < 1 && cw < least) { cw = least; ch = (int)(cw / q); }      // schmaler wird das Fenster nicht: dann entsprechend hoeher, statt Raender zu zeigen
    }
    // Maximiert: so gross wie moeglich ohne schwarze Raender, mittig im Arbeitsbereich (Fensterkoordinaten samt unsichtbarem Rand)
    bool MaxRect(out Win.RECT res)
    {
        res = new Win.RECT(); double[] v = Sizes(); if (v == null || frame == IntPtr.Zero) return false;
        Win.RECT mon, work; Win.MonitorOf(frame, out mon, out work); int ins = Inset(), bar = Px(Bar), ww = work.R - work.L, wh = work.B - work.T, cw = ww, ch = wh - bar;
        Limit(v, ref cw, ref ch, v[1] > 0);
        res.L = work.L + (ww - cw) / 2 - ins; res.R = res.L + cw + 2 * ins; res.T = work.T + (wh - ch - bar) / 2 - ins; res.B = res.T + ch + bar + 2 * ins;
        return true;
    }
    void Fit()
    {
        double[] v = Sizes(); if (v == null || frame == IntPtr.Zero || !IsLoaded || WindowState == WindowState.Minimized) return;
        Win.RECT wr; Win.GetWindowRect(frame, out wr);
        if (WindowState == WindowState.Maximized) { Win.RECT m; if (MaxRect(out m) && (m.L != wr.L || m.R != wr.R || m.T != wr.T || m.B != wr.B)) Win.SetWindowPos(frame, IntPtr.Zero, m.L, m.T, m.R - m.L, m.B - m.T, 0x4 | 0x10); return; }
        if (dragging) return;      // beim Ziehen gilt WM_SIZING
        if (IsWindowArranged(frame))
        {   // rechts angedockt, aber schmaler als der Platz: an den rechten Rand statt an die Bildschirmmitte
            Win.RECT mon, work; Win.MonitorOf(frame, out mon, out work); int ins = Inset(), to = work.R + ins - Px(1) - (wr.R - wr.L);
            if (wr.L + ins >= (work.L + work.R) / 2 - Px(4) && to - wr.L > Px(4)) { Win.SetWindowPos(frame, IntPtr.Zero, to, wr.T, 0, 0, 0x1 | 0x4 | 0x10); return; }
        }
        int fw = 2 * Inset(), fh = Px(Bar) + Inset(), aw = wr.R - wr.L - fw, ah = wr.B - wr.T - fh, cw = aw, ch = ah; Limit(v, ref cw, ref ch, v[1] > 0);
        if (Math.Abs(cw - aw) <= 2 && Math.Abs(ch - ah) <= 2) return;
        int w = cw + fw, h = ch + fh;
        Win.SetWindowPos(frame, IntPtr.Zero, wr.L + (wr.R - wr.L - w) / 2, wr.T + (wr.B - wr.T - h) / 2, w, h, 0x4 | 0x10); Tools.Log("Fenster angepasst: " + cw + "x" + ch);
    }
    // ---- Verbindung zum Handy. Ohne Handy zeigt das Fenster einen Hinweis und wartet, bis der Hub es wieder verbindet.
    public event Action Retry, Dropped; public bool Checking; public static int Starting;
    readonly Image cardIcon = new Image { Width = 64, Height = 64, Visibility = Visibility.Collapsed }; readonly Button cardBtn; readonly TextBlock cardAct;
    bool rendered, started, wasLive; volatile bool closed; volatile int gen; int quick, misses; string net = "";
    bool Offline { get { return net != ""; } }
    public bool Waiting { get { return !started && !closed; } }
    public bool Auto { get { return quick < 3; } }      // bricht es dreimal gleich nach dem Start ab, erst wieder auf Knopfdruck
    public void Wait(string state)
    {
        if (closed || started) return; if (state == "offline" && wasLive) state = "lost"; if (net == state) return;
        net = state; SetCard(state); card.Visibility = Visibility.Visible; Tools.Log("Hinweis im Fenster: " + state);
    }
    public void Attach(Device d)
    {
        if (closed || started) return; device = d; net = ""; card.Visibility = Visibility.Collapsed; backBtn.IsEnabled = true; backBtn.Opacity = 1;
        display = -1; limit = 3840; link = null; away = false; pending = null; sentW = sentH = texW = texH = veilW = veilH = shapeW = shapeH = misses = 0; judged = seen = everFree = told = false; restricted = true; why = ""; first = app.Package; since.Reset();
        if (rendered) Start();
    }
    // Verbindung weg: das Fenster bleibt, das letzte Bild nicht (es koennte Privates zeigen)
    void Lose()
    {
        if (closed || !started) return; quick = wasLive && since.ElapsedMilliseconds > 10000 ? 0 : quick + 1;
        gen++; started = live = away = false; pending = null; poll.Stop(); focus.Stop(); resize.Stop(); fade.Stop(); covered = held = false; alpha = 1; Forget(); Clear(); title.Opacity = 1; display = -1; stream = IntPtr.Zero;
        Process ev = events, p = proc; events = null; proc = null; foreach (Process q in new[] { ev, p }) if (q != null) try { q.Kill(); } catch { }
        Tools.Log("Verbindung unterbrochen"); Wait(Auto ? "lost" : "failed"); if (Dropped != null) Dropped();
    }

    // Hinweisseite: geschuetzter Inhalt oder Sperre (App-Sperre per Fingerabdruck/Gesicht/PIN oder gesperrtes Handy)
    void SetCard(string w)
    {
        card.Background = w == "away" ? Look.Clear : Look.Page; if (w == "") return; bool lk = w != "secure", gone = w == "away", off = w == "connecting" || w == "offline" || w == "lost" || w == "failed" || w == "nophone";
        cardIcon.Visibility = off || gone ? Visibility.Visible : Visibility.Collapsed; cardGlyph.Visibility = off || gone ? Visibility.Collapsed : Visibility.Visible; backBtn.IsEnabled = !off && !gone; backBtn.Opacity = off || gone ? .4 : 1;
        cardBtn.Visibility = gone ? Visibility.Collapsed : w == "connecting" || w == "nophone" ? Visibility.Hidden : Visibility.Visible;       // Platz freihalten, damit nichts springt
        cardAct.Text = off ? Lang.T("Erneut versuchen", "Try again") : Lang.T("Zurück", "Go back"); System.Windows.Automation.AutomationProperties.SetName(cardBtn, off ? cardAct.Text : Lang.T("Zurück zur App", "Go back to the app"));
        if (off)
        {
            cardHead.Text = w == "connecting" ? Lang.T("Verbinde mit dem Handy …", "Connecting to your phone …") : w == "nophone" ? Lang.T("Kein Handy eingerichtet", "No phone set up") : w == "offline" ? Lang.T("Handy nicht verbunden", "Phone not connected") : Lang.T("Verbindung unterbrochen", "Connection lost");
            cardText.Text = w == "connecting" ? Lang.T(app.Name + " öffnet sich gleich.", app.Name + " opens in a moment.")
                : w == "nophone" ? Lang.T("Verbinde dein Handy zuerst in „Phonecast“.", "Connect your phone in Phonecast first.")
                : w == "failed" ? Lang.T("Die Verbindung zum Handy bricht immer wieder ab.", "The connection to your phone keeps dropping.")
                : w == "lost" ? Lang.T(app.Name + " öffnet sich wieder, sobald dein Handy im selben WLAN erreichbar ist.", app.Name + " opens again as soon as your phone is reachable on the same Wi-Fi.")
                : Lang.T(app.Name + " öffnet sich, sobald dein Handy im selben WLAN erreichbar ist.", app.Name + " opens as soon as your phone is reachable on the same Wi-Fi.");
            return;
        }
        if (gone)
        {
            cardHead.Text = wasLive ? Lang.T("Wird auf dem Handy fortgesetzt", "Continued on your phone") : Lang.T("Wird gerade auf dem Handy verwendet", "In use on your phone");
            cardText.Text = wasLive ? Lang.T(app.Name + " geht hier weiter, sobald du die App am Handy verlässt.", app.Name + " picks up here once you leave it on your phone.")
                : Lang.T(app.Name + " öffnet sich hier, sobald du die App am Handy verlässt.", app.Name + " opens here once you leave it on your phone."); return;
        }
        cardGlyph.Text = lk ? "\uE72E" : "\uEA18";
        cardHead.Text = lk ? Lang.T("Am Handy entsperren", "Unlock on your phone") : Lang.T("Inhalt kann nicht übertragen werden", "Can't show this content");
        cardText.Text = w == "phone" ? Lang.T("Dein Handy ist gesperrt. Entsperre es, dann erscheint die App hier.", "Your phone is locked. Unlock it and the app appears here.")
            : lk ? Lang.T(app.Name + " ist gesperrt. Bestätige auf dem Handy, dass du es bist. Danach erscheint die App hier.", app.Name + " is locked. Confirm it's you on your phone, then the app appears here.")
            : Lang.T("Dieser Inhalt ist geschützt und nur auf dem Handy sichtbar.", "This content is protected and only visible on your phone.");
    }
    // App-Fenster gilt als aktiv, solange Rahmen oder Bild vorne ist
    bool lit;
    void Light() { IntPtr f = GetForegroundWindow(); bool on = f == frame || f == stream && live; if (on == lit) return; lit = on; Win.SendMessage(frame, 0x86, new IntPtr(on ? 1 : 0), IntPtr.Zero); title.Opacity = on ? 1 : .6; }
    // Ist der Rahmen vorne (Klick auf die Titelleiste, Alt+Tab), bekommt das Bild die Tastatur
    void GiveFocus()
    {
        // Windows-Taste: Win+Pfeil dockt nur den Rahmen an, das Bild kann Windows nicht andocken. Nach dem Loslassen bekommt es die Tastatur zurueck
        if (((GetAsyncKeyState(0x5B) | GetAsyncKeyState(0x5C)) & 0x8000) != 0) { if (live && GetForegroundWindow() == stream) Win.SetForegroundWindow(frame); return; }
        if (live && !restricted && WindowState != WindowState.Minimized && (GetAsyncKeyState(1) & 0x8000) == 0 && (GetAsyncKeyState(0x12) & 0x8000) == 0 && GetForegroundWindow() == frame) Win.SetForegroundWindow(stream);
    }

    // ---- Am Handy fortfahren: Oeffnet man die App am Handy, holt Android sie vom PC-Bildschirm dorthin. Das Fenster bleibt dann unscharf stehen
    // und macht weiter, sobald die App am Handy nicht mehr zu sehen ist. Vom PC aus wird sie dem Handy nie weggenommen.
    bool away; string awayTask = ""; DateTime goneAt, broughtAt, shotAt; int brought; volatile BitmapSource lastSoft, pending; DateTime pendingAt; volatile bool shooting;
    // Ist die App auf dem Handy-Bildschirm zu sehen? 1 ja, 0 nein, -1 keine Antwort. task: ihre Aufgabe, falls es sie dort (auch im Hintergrund) gibt
    public static int OnPhone(Device dv, string pkg, string[] ids, out string task, out bool asleep)
    {
        return OnPhone(Tools.Adb("-s " + dv.Target + " shell \"" + PhoneQuery + "; echo @@E\"", 4000), pkg, ids, out task, out asleep);
    }
    const string PhoneQuery = "dumpsys activity activities | sed -n '/^Display #0 /,/^Display #/p' | grep -E '^ +. Task.*visible=|topResumedActivity='; dumpsys power | grep -A1 'powerGroupId: 0'";
    static int OnPhone(string r, string pkg, string[] ids, out string task, out bool asleep)
    {
        task = ""; asleep = false; if (!r.Contains("@@E") || !r.Contains("Task{")) return -1; Match on = Regex.Match(r, @"current wakefulness: (\d)"); asleep = on.Success && on.Groups[1].Value != "1";
        Match top = Regex.Match(r, @"topResumedActivity=ActivityRecord\{\S+ u\d+ " + Regex.Escape(pkg) + @"/\S+ t(\d+)"); string p = Regex.Escape(pkg);
        foreach (Match m in Regex.Matches(r, @"Task\{\S+ #(\d+) ([^\n]*)"))
        {
            string id = m.Groups[1].Value; if (!ids.Contains(id) && !(top.Success && top.Groups[1].Value == id) && !Regex.IsMatch(m.Groups[2].Value, @"\b(A=\d+:" + p + @"|I=" + p + @"/\S*)\s")) continue;
            if (m.Groups[2].Value.Contains(" visibleRequested=true")) { task = id; return 1; }      // "visible" bleibt bei ausgeschaltetem Bildschirm stehen
            if (task == "" || ids.Contains(id) && !ids.Contains(task)) task = id;
        }
        return 0;
    }
    [StructLayout(LayoutKind.Sequential)] struct LastInput { public int Size, Time; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput i);
    // Wurden Maus oder Tastatur am PC seitdem benutzt?
    static bool UsedSince(DateTime t) { var i = new LastInput { Size = 8 }; return GetLastInputInfo(ref i) && DateTime.UtcNow.AddMilliseconds(-(double)unchecked((uint)(Environment.TickCount - i.Time))) > t; }
    void ShowAway()
    {
        fade.Stop(); covered = held = false; alpha = 1; Forget(); Clear(); splash.Visibility = Visibility.Hidden; soft.Source = lastSoft;
        restricted = true; why = "away"; SetCard("away"); card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, new Duration(TimeSpan.FromMilliseconds(350)))); card.Visibility = Visibility.Visible; Soften(1, .6, 350);
    }
    // Android meldet den Wechsel kurz bevor das leere, schwarze Bild ankommt (gemessen: 15-70 ms): Bild anhalten und vom letzten echten weich ueberblenden
    void Early(string task)
    {
        SizeLink l = link; if (!live || away || !seen) { if (l != null) l.Hold(false); return; }
        BitmapSource sharp = null, blurred = null; if (!restricted && !covered && alpha > .95 && WindowState != WindowState.Minimized) Shoot(stream, true, out sharp, out blurred);
        if (blurred != null) lastSoft = blurred; Leave(task, sharp); Later(300);
    }
    void Leave(string task, BitmapSource sharp = null)
    {
        away = true; awayTask = task; goneAt = broughtAt = DateTime.MinValue; brought = 0; pending = null; Tools.Log("am Handy geoeffnet: Fenster wartet"); 
        IntPtr s = stream; SizeLink l = link; SetLayeredWindowAttributes(s, 0, 255, 2); Action hide = delegate { if (live && away && s == stream) Win.ShowWindow(s, 0); if (l != null) l.Hold(false); };
        if (sharp == null) { ShowAway(); Dispatcher.BeginInvoke(hide, DispatcherPriority.ContextIdle); return; }
        restricted = true; why = "away"; fade.Stop(); Clear(); splash.Visibility = Visibility.Hidden; veil.Source = sharp; veil.Visibility = Visibility.Visible;
        int n = 0; EventHandler drawn = null; drawn = delegate
        {   // erst wenn dasselbe Bild darunter wirklich gezeichnet ist, das von scrcpy ausblenden und ueberblenden
            if (++n < 3) return; CompositionTarget.Rendering -= drawn; hide(); if (!live || !away || s != stream) return;
            ShowAway(); veil.Source = sharp; veil.Visibility = Visibility.Visible;
        }; CompositionTarget.Rendering += drawn;
    }
    // Die App ist am Handy nicht mehr zu sehen: dieselbe Aufgabe samt offener Seite herholen; gibt es sie nicht mehr, neu starten
    void Bring()
    {
        int d = display, g = gen; Device dv = device; string pkg = app.Package, id = awayTask; bool fresh = brought > 1; brought++; broughtAt = DateTime.UtcNow; Interlocked.Increment(ref busy);
        ThreadPool.QueueUserWorkItem(delegate
        {
            try
            {
                string task; bool asleep; int there = OnPhone(dv, pkg, new[] { id }, out task, out asleep); if (there != 0 || g != gen || closed) { Dispatcher.BeginInvoke((Action)delegate { if (g == gen) { goneAt = broughtAt = DateTime.MinValue; brought = 0; } }); return; }      // inzwischen wieder am Handy offen
                string r = Tools.Adb("-s " + dv.Target + " shell \"" + (task != "" && !fresh ? "am display move-stack " + task + " " + d : "am start --display " + d + " -a android.intent.action.MAIN -c android.intent.category.LAUNCHER -n $(cmd package resolve-activity --brief -a android.intent.action.MAIN -c android.intent.category.LAUNCHER " + pkg + " | tail -n 1)") + " 2>&1" + (asleep ? "; sleep 0.3; input -d 0 keyevent 223" : "") + "\"", 6000);      // Android weckt beim Verschieben ein schlafendes Handy und verlaesst den Sperrbildschirm: gleich wieder ausschalten
                Tools.Log("am Handy verlassen: weiter am PC" + (task != "" && !fresh ? "" : " (neu gestartet)") + (Regex.IsMatch(r, "Error|Exception") ? ": " + r.Trim() : ""));
            }
            finally { Interlocked.Decrement(ref busy); Later(100); }
        });
    }
    void Later(int ms) { ThreadPool.QueueUserWorkItem(delegate { Thread.Sleep(ms); if (live) Dispatcher.BeginInvoke((Action)Poll); }); }
    // Fuer den Hintergrund alle 2 s ein kleines unscharfes Bild, nur im Speicher. Es gilt erst, wenn eine spaetere Abfrage die App noch hier sieht: sonst koennte es schon den leeren Bildschirm zeigen.
    void Remember(DateTime asked)
    {
        if (pending != null && pendingAt < asked) { lastSoft = pending; pending = null; }
        DateTime now = DateTime.UtcNow; if (shooting || pending != null || (now - shotAt).TotalSeconds < 2 || link == null || link.Newest < shotAt || covered || dragging || alpha < 1 || WindowState == WindowState.Minimized) return;
        shooting = true; shotAt = now; IntPtr s = stream; int g = gen;
        ThreadPool.QueueUserWorkItem(delegate
        {
            BitmapSource no, b; Shoot(s, false, out no, out b); DateTime at = DateTime.UtcNow;
            Dispatcher.BeginInvoke((Action)delegate { shooting = false; if (g == gen && live && !restricted && !covered && b != null) { pending = b; pendingAt = at; } });
        });
    }
    // Das Handy hat bei seinen Apps Vorrang: ist die App dort gerade zu sehen (beim ersten Oeffnen oder nach einem Abriss), dort lassen und warten
    public bool Take;      // ausdruecklich vom Handy holen (Klick auf einen Vorschlag in der Taskleiste); gilt nur fuer den naechsten Start
    void Start()
    {
        started = true; bool take = Take, hint = take; string move = ""; Take = false;
        int g = gen; Device dv = device; string pkg = app.Package; string[] ids = awayTask != "" ? new[] { awayTask } : tasksNow;
        ThreadPool.QueueUserWorkItem(delegate
        {
            bool shown = false, dark = false; int none = 0; DateTime left = DateTime.MinValue;
            while (!closed && g == gen)
            {
                string task; bool asleep; int there = OnPhone(dv, pkg, ids, out task, out asleep);
                if (there < 0) { if (++none >= 2 && !dv.Alive()) { Dispatcher.BeginInvoke((Action)delegate { if (g == gen) Lose(); }); return; } }
                else if (there > 0 && take)
                {   // das Handy zeigt danach den Startbildschirm; gelingt es nicht, wartet das Fenster wie sonst
                    take = false; Tools.Adb("-s " + dv.Target + " shell input -d 0 keyevent 3", 4000); var sw = Stopwatch.StartNew();
                    while (there > 0 && sw.ElapsedMilliseconds < 3000 && !closed && g == gen) { Thread.Sleep(150); there = OnPhone(dv, pkg, ids, out task, out asleep); }
                    Tools.Log(there == 0 ? "vom Handy geholt nach " + sw.ElapsedMilliseconds + " ms" : "liess sich nicht vom Handy holen"); if (there == 0) { move = task; break; } continue;
                }
                else if (there > 0) { none = 0; left = DateTime.MinValue; if (!shown) { shown = true; quick = 0; Tools.Log("am Handy offen: Fenster wartet"); Dispatcher.BeginInvoke((Action)delegate { if (g == gen && !closed) ShowAway(); }); } }
                else { none = 0; dark = asleep && task != ""; if (hint) move = task; if (left == DateTime.MinValue) left = DateTime.UtcNow; if (!shown || (DateTime.UtcNow - left).TotalSeconds >= 2 && (!asleep || UsedSince(left))) break; }
                Thread.Sleep(900);
            }
            Dispatcher.BeginInvoke((Action)delegate { if (g != gen || closed) return; if (shown) { Clear(); why = ""; SetCard(""); card.Visibility = Visibility.Collapsed; backBtn.IsEnabled = true; backBtn.Opacity = 1; } Run(dark, move); });
        });
    }
    // dark: das Handy schlaeft und fuehrt die App noch. Android weckt es beim Start dann auf: wieder ausschalten
    // move: diese Aufgabe samt offener Seite heruebernehmen, statt die App neu aufzurufen
    void Run(bool dark, string move)
    {
        int g = gen; Device dv = device; Interlocked.Increment(ref Starting);
        Int32Rect r = Area(); double s = PresentationSource.FromVisual(this).CompositionTarget.TransformToDevice.M11; var sw = Stopwatch.StartNew(); AppInfo first = app; double[] full = null; Thaw(first.Package); double[] keep = FitOf(first.Package);
        if (keep != null && keep[1] > 0)
        {   // Diese App behaelt die Groesse, in der sie startet: immer in Handygroesse starten, auch wenn das Fenster gerade klein ist
            Win.RECT mon, work; Win.MonitorOf(frame, out mon, out work); double fh = Math.Min(952 * s, work.B - work.T - Px(Bar) - Inset()), fw = Math.Min(427 * s, fh * .449);
            full = new[] { fw, fh }; Store(first.Package, new double[] { fw / fh, Math.Round(fw / s), Math.Round(fh / s), 1 }); Fit(); r = Area();
        }
        string page = Look.Page.ToString().Substring(3);
        var picture = new ManualResetEvent(false);
        ThreadPool.QueueUserWorkItem(delegate
        {
          try
          {
            if (move == "") Fresh(dv, new[] { first.Package }, 1);      // beim Heruebernehmen nicht: mit dem Prozess ginge die offene Seite verloren (gemessen). Sonst: laeuft die App im Hintergrund noch mit der Handy-Dichte: neu starten
            int k = dens = Density(dv), nw, nh; Scale(full != null ? (int)full[0] : r.Width, full != null ? (int)full[1] : r.Height, s, k, limit, out nw, out nh); sentW = nw; sentH = nh; zoomNow = s; var lk = link = new SizeLink(ToPhone);
            string args = string.Format(CultureInfo.InvariantCulture, "-s {0} --new-display={1}x{2}/{3} --flex-display --render-fit=stretched --tunnel-host=127.0.0.1 --tunnel-port={7} --port={8} --no-vd-system-decorations --keep-active --no-audio --keyboard=sdk --display-ime-policy=hide " +
                "--mouse-bind=++b-:++++ --background-color={4}{5} --window-title=\"{6}\" --window-borderless --window-x=-20000 --window-y=0",
                dv.Target, nw, nh, k, page, move == "" ? " --start-app=" + first.Package : "", first.Name.Replace("\"", ""), lk.Port, lk.AdbPort);
            lock (StartLock)        // scrcpy legt seine Serverdatei immer unter demselben Namen ab: nacheinander starten
            {
                var psi = Tools.Psi("scrcpy.exe", args); psi.EnvironmentVariables["SDL_WINDOW_ACTIVATE_WHEN_SHOWN"] = "0";      // nicht selbst nach vorn draengen, die Tastatur gibt GiveFocus weiter
                var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
                DataReceivedEventHandler line = delegate (object o, DataReceivedEventArgs e)
                {
                    if (e.Data == null) return; Tools.Log(e.Data);
                    Match m = Regex.Match(e.Data, @"New display: .*\(id=(\d+)\)"); if (m.Success) { display = int.Parse(m.Groups[1].Value); if (move != "") { int to = display; ThreadPool.QueueUserWorkItem(delegate { Over(dv, first.Package, move, to); }); } }
                    if (e.Data.Contains("Device disconnected")) { Dispatcher.BeginInvoke((Action)delegate { if (g == gen) Lose(); }); return; }
                    if (g != gen) return; Match lm = Regex.Match(e.Data, @"Retrying with -m(\d+)"); if (lm.Success) Limited(int.Parse(lm.Groups[1].Value));
                    if (e.Data.Contains("Texture")) { Match tx = Regex.Match(e.Data, @": (\d+)x(\d+)"); if (tx.Success) { texW = int.Parse(tx.Groups[1].Value); texH = int.Parse(tx.Groups[2].Value); texAt = DateTime.UtcNow; } picture.Set(); if (live) Dispatcher.BeginInvoke((Action)Stay); }
                };
                p.OutputDataReceived += line; p.ErrorDataReceived += line;
                p.Exited += delegate
                {
                    lk.Close(); picture.Set(); int code = -1; try { code = p.ExitCode; } catch { } Tools.Log("scrcpy beendet" + (code == 0 ? "" : " (" + code + ")")); if (closed || g != gen) return;
                    bool gone = code == 2 || code != 0 && !dv.Alive(); Dispatcher.BeginInvoke((Action)delegate { if (g != gen || closed) return; if (gone) { Lose(); return; } live = false; Close(); });
                };
                if (closed || g != gen) return; p.Start(); proc = p; p.BeginOutputReadLine(); p.BeginErrorReadLine();
                IntPtr h = IntPtr.Zero; bool woke = false;
                while (sw.ElapsedMilliseconds < 20000 && !p.HasExited)
                {
                    if (!woke && display > 0 && sw.ElapsedMilliseconds > 1500 && !picture.WaitOne(0))
                    {   // schlaeft der Handy-Bildschirm, kommt kein Bild: wecken statt zu warten
                        woke = true; int dd = display; ThreadPool.QueueUserWorkItem(delegate { Tools.Adb("-s " + device.Target + " shell input -d " + dd + " keyevent 224", 4000); Tools.Log("Bildschirm beim Start geweckt"); });
                    }
                    if (h == IntPtr.Zero)
                    {
                        h = Win.FindWindowOfProcess(p.Id, "SDL_app");
                        if (h != IntPtr.Zero)
                        {   // gehoert ab jetzt zum Rahmen: kein eigener Taskleisten-Eintrag, immer direkt darueber, wird mit ihm minimiert
                            Win.SetWindowLong(h, -20, (Win.GetWindowLong(h, -20) | 0x80) & ~0x40000); SetWindowLongPtr(h, -8, frame);
                        }
                    }
                    else if (picture.WaitOne(0)) break;
                    Thread.Sleep(10);
                }
                if (h == IntPtr.Zero && !p.HasExited) try { p.Kill(); } catch { }
                if (p.HasExited || h == IntPtr.Zero) return;
                Dispatcher.BeginInvoke((Action)delegate
                {
                    if (!IsLoaded || g != gen) { try { p.Kill(); } catch { } return; }
                    stream = h; live = wasLive = true; Win.SetWindowLong(h, -20, Win.GetWindowLong(h, -20) | 0x80000); SetLayeredWindowAttributes(h, 0, 255, 2);      // WS_EX_LAYERED: laesst sich ein- und ausblenden
                    Place();
                    try { var bar = (ITaskbarList)new TaskbarList(); bar.HrInit(); bar.DeleteTab(h); } catch (Exception ex) { Tools.Log("Taskleiste: " + ex.Message); }      // nur der Rahmen bekommt einen Eintrag
                    since.Start(); poll.Start(); focus.Start(); Watch(); Poll(); Tools.Log("Fenster da nach " + sw.ElapsedMilliseconds + " ms, Bildschirm " + display);
                    if (app != first) Launch(app);
                    if (dark) ThreadPool.QueueUserWorkItem(delegate { Tools.Adb("-s " + dv.Target + " shell \"dumpsys power | grep -A1 'powerGroupId: 0' | grep -q 'wakefulness: 1' && input -d 0 keyevent 223\"", 4000); });
                });
            }
          }
          catch (Exception ex) { Tools.Log("Start: " + ex.Message); }
          finally { Interlocked.Decrement(ref Starting); }
        });
    }

    static void Over(Device dv, string pkg, string task, int d)
    {
        string at = "-s " + dv.Target + " shell \"", r = Tools.Adb(at + "am display move-stack " + task + " " + d + " 2>&1\"", 6000); bool bad = Regex.IsMatch(r, "Error|Exception");
        if (bad) Tools.Adb(at + "am start --display " + d + " -a android.intent.action.MAIN -c android.intent.category.LAUNCHER -p " + pkg + " 2>&1\"", 6000);      // die Aufgabe gibt es nicht mehr
        Tools.Log(bad ? "Aufgabe nicht uebernommen, App neu gestartet: " + Regex.Match(r, @"[^\r\n]*(Error|Exception):[^\r\n]*").Value.Trim() : "offene Seite uebernommen");
    }

    // Andere App im selben Fenster (so macht es das Googlebook): startet auf demselben virtuellen Bildschirm
    public void Switch(AppInfo a)
    {
        bool same = a.Package == app.Package; if (!same) Show(a);
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal; Activate();
        if (live && !same) Launch(a);
    }
    static string TaskQuery(int d) { return "dumpsys activity activities | sed -n '/^Display #" + d + " /,/^Display #/p' | grep -E '^Display #|^  . Task|topResumedActivity=|^ +bounds=Rect|areBoundsLetterboxed=|requestedOrientation='"; }
    static string[] TaskIds(string r) { return Regex.Matches(r, @"Task\{\S+ #(\d+) ").Cast<Match>().Select(m => m.Groups[1].Value).ToArray(); }
    void Launch(AppInfo a)
    {
        seen = false; int d = display; Interlocked.Increment(ref busy);
        ThreadPool.QueueUserWorkItem(delegate
        {
            Fresh(device, new[] { a.Package }, 1);
            var sw = Stopwatch.StartNew(); string[] old = TaskIds(Tools.Adb("-s " + device.Target + " shell \"" + TaskQuery(d) + "\"", 4000));
            string r = Tools.Adb("-s " + device.Target + " shell \"am start --display " + d + " -a android.intent.action.MAIN -c android.intent.category.LAUNCHER -p " + a.Package + " 2>&1\"", 6000);
            Tools.Log("Wechsel zu " + a.Package + " nach " + sw.ElapsedMilliseconds + " ms" + (r.Contains("Error") ? ": " + r.Trim() : ""));
            Thread.Sleep(500);      // erst wenn die neue App vorne ist, die vorige schliessen
            if (old.Length > 0 && !r.Contains("Error")) Tools.Adb("-s " + device.Target + " shell \"" + string.Join("; ", old.Select(t => "am stack remove " + t)) + "\"", 5000);
            Interlocked.Decrement(ref busy);
            string[] gone; lock (ran) gone = ran.Where(p => p != a.Package).ToArray(); Fresh(device, gone, 3);      // die vorige App lief mit der PC-Dichte
        });
    }
    void GoBack()
    {
        int d = display; if (d < 1) return;
        bool locked = restricted; string[] t = tasksNow;
        ThreadPool.QueueUserWorkItem(delegate
        {
            Tools.Adb("-s " + device.Target + " shell input -d " + d + " keyevent 4", 4000); Dispatcher.BeginInvoke((Action)Poll); if (!locked || t.Length == 0) return;
            for (int i = 0; i < 15 && restricted && live; i++) Thread.Sleep(100);      // die PIN-Abfrage von Android ignoriert "Zurueck": dann die geschuetzte Seite schliessen
            if (restricted && live) { Tools.Adb("-s " + device.Target + " shell am stack remove " + t[0], 4000); Tools.Log("geschuetzte Seite geschlossen"); Dispatcher.BeginInvoke((Action)Poll); }
        });
    }

    // Android meldet selbst, wenn eine App endet oder wechselt: dann sofort nachsehen statt auf die naechste Abfrage zu warten.
    // Die Meldungen werden nur als Anstoss benutzt, nicht gespeichert.
    void Watch()
    {
        try
        {
            var p = events = new Process { StartInfo = Tools.Psi("adb.exe", "-s " + device.Target + " logcat -b events -v raw -T 1 wm_finish_activity:I wm_destroy_activity:I wm_task_removed:I wm_task_moved:I wm_task_to_front:I wm_set_resumed_activity:I input_focus:I *:S") };
            p.OutputDataReceived += delegate (object o, DataReceivedEventArgs e) { if (e.Data == null || !live) return; Match mv = Regex.Match(e.Data, @"^\[(?:0,(\d+),0|(\d+),\d+,0,\d+,-?\d+)\]\s*$"); string[] own = tasksNow; if (mv.Success && !away && own.Length == 1 && (mv.Groups[1].Value + mv.Groups[2].Value) == own[0] && link != null) { link.Hold(true); string id = own[0]; Dispatcher.BeginInvoke((Action)delegate { Early(id); }, DispatcherPriority.Send); }
                if (Regex.IsMatch(e.Data, @"^\W*(Focus|Requesting|ViewRootImpl)")) { if (e.Data.Contains("Focusing display 0")) PhoneKeys.Back(device); return; } Dispatcher.BeginInvoke((Action)Poll); ThreadPool.QueueUserWorkItem(delegate { Thread.Sleep(450); if (live) Dispatcher.BeginInvoke((Action)Poll); }); };      // Sperr-Abfragen erscheinen kurz nach dem Wechsel p.ErrorDataReceived += delegate { };
            p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
        }
        catch (Exception ex) { Tools.Log("Meldungen: " + ex.Message); }
    }
    // Was zeigt der virtuelle Bildschirm? App gewechselt -> Titel anpassen; geschuetzt -> Hinweis; leer -> am Handy geoeffnet: unscharf warten, beendet: Fenster zu
    void Poll()
    {
        if (!live || display < 1) return;
        if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) { again = true; return; }
        again = false; int d = display, mine = gen; Device dv = device; DateTime asked = DateTime.UtcNow; bool was = away, had = seen; string pkg = app.Package; string[] ids = was ? new[] { awayTask } : tasksNow;
        ThreadPool.QueueUserWorkItem(delegate
        {
            try
            {
                // scheint der Bildschirm leer, prueft das Handy nach 0,12 s noch einmal: manche Apps wechseln beim Start die Seite
                string r = Tools.Adb("-s " + device.Target + " shell \"" + TaskQuery(d) + " | grep -q ' visible=true' || sleep 0.12; " + TaskQuery(d) + "; echo @@W; " +
                    "dumpsys window windows | grep -E '^  Window #|mDisplayId=|^ +fl='; echo @@P; dumpsys power | grep -E 'powerGroupId: [0-9]+|current wakefulness: '; echo @@T; dumpsys trust | grep -m1 -o 'deviceLocked=[01]'; echo @@H; " + PhoneQuery + "; echo @@E\"", 4000);
                if (mine != gen) return;
                if (!r.Contains("@@E"))
                {   // faellt das WLAN lautlos aus, merkt scrcpy es erst spaet: hier zaehlt die ausbleibende Antwort
                    if ((++misses >= 2 || !dv.Reachable()) && live) { if (dv.Alive()) misses = 0; else Dispatcher.BeginInvoke((Action)delegate { if (mine == gen) Lose(); }); }
                    return;
                }
                misses = 0;
                string[] part = r.Split(new[] { "@@W", "@@P", "@@T", "@@H" }, StringSplitOptions.None); if (part.Length < 5) return;
                string[] tasks = TaskIds(part[0]); bool shown = Regex.IsMatch(part[0], @"Task\{[^\n]* visible=true");      // beendete Apps haengen noch kurz unsichtbar in der Liste
                // Ist die App am Handy zu sehen? Auch wenn sie hier bleibt: ueber eine Benachrichtigung oder Verknuepfung geoeffnet, legt Android dort eine zweite Ansicht an
                string task; bool asleep; int phone = OnPhone(part[4], pkg, ids, out task, out asleep); if (phone < 0) return;
                if (!shown && (had || was))
                {   // leer: am Handy geoeffnet oder beendet? Mitten im Wechsel ist die App kurz nirgends zu sehen
                    if (phone == 0 && task != "" && !was) { Thread.Sleep(400); phone = OnPhone(dv, pkg, ids, out task, out asleep); }
                    if (phone < 0 || mine != gen) return;
                }
                Match top = Regex.Match(part[0], @"topResumedActivity=ActivityRecord\{\S+ u\d+ ([\w.]+)/([\w.$]+)");
                // Raender, die Android selbst zeichnet (App nur im Hoch- oder Querformat): daraus das Seitenverhaeltnis
                Match lb = Regex.Match(part[0], @"areBoundsLetterboxed=(\w+)"), bd = Regex.Match(part[0], @"(?m)^\s+bounds=Rect\((-?\d+), (-?\d+) - (-?\d+), (-?\d+)\)"); int bw = 0, bh = 0;
                if (lb.Success && lb.Groups[1].Value == "true" && bd.Success)
                {
                    int L = int.Parse(bd.Groups[1].Value), T = int.Parse(bd.Groups[2].Value), R = int.Parse(bd.Groups[3].Value), B = int.Parse(bd.Groups[4].Value);
                    if (R > L && B > T) { bw = R - L; bh = B - T; }
                }
                Match ask = Regex.Match(part[0], @"requestedOrientation=SCREEN_ORIENTATION_\w*?(PORTRAIT|LANDSCAPE)?\s"); int asks = ask.Groups[1].Value == "PORTRAIT" ? 1 : ask.Groups[1].Value == "LANDSCAPE" ? -1 : 0;
                // Sperre: Abfrage von Android (Fingerabdruck, Gesicht, PIN), eine Sperrseite der App oder das ganze Handy gesperrt
                bool prompt = Regex.IsMatch(part[1], @"Window\{\S+ u\d+ BiometricPrompt\}"), phoneLocked = part[3].Contains("deviceLocked=1");
                bool gate = top.Success && Regex.IsMatch(top.Groups[2].Value, @"(?i)(gatekeeper|applock|lockscreen|unlock|passcode|pincode|biometric)[\w$]*$");
                bool secure = false;
                foreach (Match w in Regex.Matches(part[1], @"Window #\d+ Window\{([^}]*)\}:\s+mDisplayId=(\d+)[^\n]*\n\s+fl=([^\n]*)"))
                    if (w.Groups[2].Value == d.ToString() && !w.Groups[1].Value.Contains("Splash Screen")) { secure = Regex.IsMatch(w.Groups[3].Value, @"\bSECURE\b"); break; }
                foreach (Match g in Regex.Matches(part[2], @"powerGroupId: (\d+)\s+current wakefulness: (\d+)"))
                    if (g.Groups[1].Value != "0" && g.Groups[2].Value != "1") { Tools.Adb("-s " + device.Target + " shell input -d " + d + " keyevent 224", 4000); Tools.Log("Bildschirm geweckt"); Thread.Sleep(600); return; }      // im Schlaf gilt jede App als unsichtbar: erst nach dem Wecken neu beurteilen
                Dispatcher.BeginInvoke((Action)delegate
                {
                    if (!live || mine != gen || was != away) return; if (tasks.Length > 0) tasksNow = tasks;
                    if (away && phone > 0) { awayTask = task; goneAt = broughtAt = DateTime.MinValue; brought = 0; return; }
                    if (!away && shown && seen && phone > 0) { Tools.Log("zweite Ansicht am Handy"); Early(task); return; }
                    if (away && shown && broughtAt == DateTime.MinValue)
                    {   // die eigene Ansicht war die ganze Zeit hier: nur wieder zeigen, nicht mitten im Seitenwechsel am Handy
                        if (goneAt == DateTime.MinValue) { goneAt = DateTime.UtcNow; Later(2050); return; }
                        if ((DateTime.UtcNow - goneAt).TotalSeconds < 2) return;
                    }
                    if (away && !shown)
                    {
                        if (goneAt == DateTime.MinValue) { goneAt = DateTime.UtcNow; Later(2050); return; }
                        if (asleep && !UsedSince(goneAt)) return;      // Handy aus: erst, wenn wieder jemand am PC ist
                        if ((DateTime.UtcNow - goneAt).TotalSeconds < 2 || (DateTime.UtcNow - broughtAt).TotalSeconds < 4) return;
                        if (brought >= 3) { Tools.Log("App laesst sich nicht zurueckholen: Fenster zu"); Close(); return; }
                        Bring(); return;
                    }
                    if (away)
                    {   // wieder hier: erst zeigen, wenn das Handy ein neues Bild geschickt hat
                        double t0 = (DateTime.UtcNow - broughtAt).TotalMilliseconds; if (t0 < 3000 && (t0 < 400 || link == null || link.Real < broughtAt || (DateTime.UtcNow - link.Real).TotalMilliseconds < 100 && t0 < 1000)) { Later(100); return; }
                        away = false; awayTask = ""; cardStays = true; alpha = 0; SetLayeredWindowAttributes(stream, 0, 0, 2); step.Restart(); fade.Start(); backBtn.IsEnabled = true; backBtn.Opacity = 1; Tools.Log("wieder am PC");
                    }
                    if (shown) seen = true;
                    else if (seen && phone > 0) { Leave(task); return; }
                    else if (seen) { Tools.Log("Bildschirm leer (App beendet): Fenster zu"); Close(); return; }
                    AppInfo t = top.Success ? lookup(top.Groups[1].Value) : null; if (t != null && t.Package != app.Package) Show(t);
                    if (shown && !secure) everFree = true;
                    if (secure && !everFree && !told && app.Package == first) { told = true; if (ProtectedAtStart != null) ProtectedAtStart(app.Package); }      // schon die erste Seite ist geschuetzt: kuenftig kein Eintrag
                    if (shown && top.Success && lb.Success && bw == 0 && !restricted) { Int32Rect big = Area(); if (texW > 0 && ShortDp(big.Width, big.Height) >= WideDp && (DateTime.UtcNow - sized).TotalSeconds > 1.5) Thaw(top.Groups[1].Value); }
                    if (bw > 0 && top.Success && !restricted && WindowState != WindowState.Minimized) { Int32Rect ar = Area(); int aw, ah; Wanted(out aw, out ah); if (aw == sentW && ah == sentH && (DateTime.UtcNow - sized).TotalSeconds > 1.5) Learn(top.Groups[1].Value, (int)Math.Round((double)bw * ar.Width / sentW), (int)Math.Round((double)bh * ar.Height / sentH), ar.Width, ar.Height); }
                    if (shown && top.Success && ask.Success && lb.Success && !restricted && !dragging && WindowState != WindowState.Minimized && top.Groups[1].Value == app.Package) Shape(app.Package, top.Groups[2].Value, asks, bw > 0);
                    if (!judged && !shown && since.ElapsedMilliseconds < 4000) return;      // Bild erst zeigen, wenn klar ist, was die App zeigt
                    string w = prompt || gate ? "app" : phoneLocked ? "phone" : secure ? "secure" : ""; bool hide = w != "";
                    if (!hide && !restricted) Remember(asked);
                    if (judged && hide == restricted && w == why) return;
                    judged = true; why = w; restricted = hide; if (hide) cardStays = false; if (!cardStays) { SetCard(w); card.Visibility = hide ? Visibility.Visible : Visibility.Collapsed; }      // nach dem Zurueckholen liegt der Hinweis unter dem Bild, bis es ganz eingeblendet ist
                    Tools.Log(w == "app" ? "App gesperrt: verdeckt" : w == "phone" ? "Handy gesperrt: verdeckt" : hide ? "geschuetzter Inhalt" : "Inhalt frei");
                    Win.ShowWindow(stream, hide ? 0 : 8); Place();
                });
            }
            catch (Exception ex) { Tools.Log("Abfrage: " + ex.Message); }
            finally { Interlocked.Decrement(ref busy); if (again && live) Dispatcher.BeginInvoke((Action)Poll); }
        });
    }
}

// ---------------------------------------------------------------- Meldungen: Benachrichtigungen von Windows (Nicht stoeren, Benachrichtigungscenter und Einstellungen gelten damit auch hier)
sealed class Toast
{
    const string Id = "Phonecast.Apps", Key = @"Software\Classes\AppUserModelId\" + Id;
    readonly Dispatcher ui = Dispatcher.CurrentDispatcher; ToastNotifier notifier; ToastNotification last;
    // Windows zeigt Meldungen nur von Programmen mit angemeldeter Kennung; Name und Symbol stehen dann ueber der Meldung
    ToastNotifier Notifier()
    {
        if (notifier != null) return notifier;
        string pic = Path.Combine(Tools.Data, "meldung.png");
        using (var ico = new System.Drawing.Icon(System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location), 32, 32)) using (var b = ico.ToBitmap()) b.Save(pic, System.Drawing.Imaging.ImageFormat.Png);
        using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Key)) { k.SetValue("DisplayName", "Phonecast"); k.SetValue("IconUri", pic); }
        return notifier = ToastNotificationManager.CreateToastNotifier(Id);
    }
    // button/action: Knopf in der Meldung; minutes: so lange bleibt sie im Benachrichtigungscenter
    public void Tell(string title, string text, string button, Action action, int minutes)
    {
        Tools.Log("Meldung: " + title);
        try
        {
            var x = new Windows.Data.Xml.Dom.XmlDocument();
            x.LoadXml("<toast><visual><binding template='ToastGeneric'><text>" + Esc(title) + "</text><text>" + Esc(text) + "</text></binding></visual>" +
                (action == null ? "" : "<actions><action content='" + Esc(button) + "' arguments='act'/></actions>") + "<audio silent='true'/></toast>");
            var n = new ToastNotification(x) { Tag = "status", ExpirationTime = DateTimeOffset.Now.AddMinutes(minutes) };      // gleiche Kennzeichnung: die neue Meldung ersetzt die alte
            n.Activated += delegate (ToastNotification o, object e) { var a = e as ToastActivatedEventArgs; if (action != null && a != null && a.Arguments == "act") { Tools.Log("Meldung: Knopf gedrueckt"); ui.BeginInvoke(action); } };
            n.Failed += delegate (ToastNotification o, ToastFailedEventArgs e) { Tools.Log("Meldung nicht gezeigt: " + e.ErrorCode.Message); };
            var by = Notifier(); by.Show(n); last = n;
            try { if (by.Setting != NotificationSetting.Enabled) Tools.Log("Meldungen sind in Windows aus: " + by.Setting); } catch { }      // vor der allerersten Meldung kennt Windows die Kennung hier noch nicht
        }
        catch (Exception ex) { Tools.Log("Meldung nicht gezeigt: " + ex.Message); }
    }
    public void Quiet() { if (last == null) return; try { notifier.Hide(last); } catch { } last = null; }
    static string Esc(string t) { return System.Security.SecurityElement.Escape(t ?? ""); }
    // beim Entfernen des Programms
    public static void Forget()
    {
        try { ToastNotificationManager.History.Clear(Id); } catch { }
        try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(Key, false); } catch { }
    }
}

// ---------------------------------------------------------------- Verbindung zum Handy, App-Liste, Pruefung und offene Fenster (ohne eigenes Fenster)
sealed class Hub
{
    readonly Dispatcher ui = Dispatcher.CurrentDispatcher; readonly List<CastWindow> casts = new List<CastWindow>();
    List<AppInfo> apps = new List<AppInfo>(); Device device; bool connecting, again, listing, loud; volatile bool checking; Process audio; volatile int open;
    readonly DispatcherTimer beat = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) }; DateTime tried, looked = DateTime.UtcNow, listed, hide, near, polled; volatile bool locked; bool hiding;
    public bool Sound; public Toast Note; public readonly Suggestions Hints = new Suggestions(); public Action Changed; public bool Connected { get { return device != null; } }
    Dictionary<string, string> packages; string packagesOf; bool polling; long moved;      // Pakete des Handys beim letzten Nachsehen, um Aenderungen zu erkennen; moved: letzter App-Wechsel am Handy
    static string CacheFile { get { return Path.Combine(Tools.Data, "apps.txt"); } }

    public Hub()
    {
        try
        {
            if (File.Exists(CacheFile)) apps = File.ReadAllLines(CacheFile).Select(l => l.Split('\t')).Where(p => p.Length >= 3)
                .Select(p => new AppInfo { System = p[0] == "1", Name = p[1], Package = p[2], Category = p.Length > 3 ? int.Parse(p[3]) : -1, Version = p.Length > 4 ? p[4] : "", Roles = p.Length > 5 ? p[5] : "" }).ToList();
        }
        catch { }
        CastWindow.ProtectedAtStart += delegate (string p) { ui.BeginInvoke((Action)delegate { AppInfo a = apps.FirstOrDefault(x => x.Package == p); if (a != null && a.Version != "") { Check.Mark(a, Check.Secure); SyncStart(); } }); };
        Hints.Find = p => apps.FirstOrDefault(a => a.Package == p && Hints.Wanted(a) && (Check.ResultOf(a) == Check.Ok || Hints.Elsewhere(p))); Hints.Known = p => apps.FirstOrDefault(a => a.Package == p); Hints.Guarded = p => apps.Any(a => a.Package == p && Check.ResultOf(a) == Check.Secure); Hints.Shows = p => apps.Any(a => a.Package == p && Check.ResultOf(a) == Check.Ok); Hints.Casting = p => casts.Any(w => w.Package == p); Hints.Windows = () => casts.Count; Hints.Candidates = () => apps.Where(a => Hints.Wanted(a) && Check.ResultOf(a) == Check.Ok).Select(a => a.Package).ToList(); Hints.Paused = () => locked || checking; Hints.Open = p => OpenPackage(p, true); Hints.Moved = delegate { Interlocked.Exchange(ref moved, DateTime.UtcNow.Ticks); }; Hints.Start();
        beat.Tick += delegate { Beat(); }; beat.Start(); Connect(false);
        foreach (ThreadStart t in new ThreadStart[] { Device.Track, Watch }) new Thread(t) { IsBackground = true }.Start();
        // PC wacht auf oder das Netz wechselt: gleich nachsehen
        Action soon = delegate { ui.BeginInvoke((Action)delegate { tried = looked = DateTime.MinValue; Device.Hurry(); Beat(); }); };
        System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged += delegate { soon(); };
        Microsoft.Win32.SystemEvents.PowerModeChanged += delegate (object o, Microsoft.Win32.PowerModeChangedEventArgs e) { if (e.Mode == Microsoft.Win32.PowerModes.Resume) soon(); };
        // PC gesperrt: das Symbol sieht niemand, also Handy und PC schonen
        Microsoft.Win32.SystemEvents.SessionSwitch += delegate (object o, Microsoft.Win32.SessionSwitchEventArgs e) { if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionLock) locked = true; else if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionUnlock) { locked = false; Interlocked.Exchange(ref moved, DateTime.UtcNow.Ticks); Hints.Look(); } };
    }
    // Ohne offenes Fenster jede Sekunde nachsehen, ob das Handy noch da ist, damit das Symbol im Infobereich stimmt. Offene Fenster merken es selbst.
    // Kommt das Handy ins WLAN zurueck, eine halbe Minute lang jede Sekunde suchen: Debugging schaltet es erst kurz danach wieder ein.
    void Watch()
    {
        bool away = true;
        while (true)
        {
            Device.News.WaitOne(700); Device d = device; if (d != null) away = true; if (connecting || locked) continue;
            if (d == null)
            {
                bool there = Device.Near(); if (there && away) ui.BeginInvoke((Action)delegate { if (device != null) return; Tools.Log("Handy wieder im WLAN"); near = DateTime.UtcNow.AddSeconds(30); Device.Hurry(); Beat(); });
                away = !there; continue;
            }
            if (open > 0) continue;
            string why = d.Gone(); if (why == null) continue;
            ui.Invoke((Action)delegate
            {
                if (device != d || connecting || casts.Count > 0) return;
                Tools.Log("Verbindung weg: " + why); device = null; Device.Hurry(); UpdateAudio(); Tell();
            });
        }
    }
    // Wartet ein Fenster auf das Handy, wird alle 5 s gesucht, sonst einmal pro Minute; kurz nach einem Abriss haeufiger
    void Beat()
    {
        if (connecting) return; DateTime now = DateTime.UtcNow;
        if (device == null) { bool waits = casts.Any(w => w.Waiting && w.Auto); if ((now - tried).TotalSeconds > (Device.Hurried ? (waits || now < near ? 1 : 10) : waits ? 5 : 60)) Connect(false); return; }
        if (now >= hide) HideNote();
        long at = Interlocked.Read(ref moved); if ((now - polled).TotalSeconds > 60 || at > 0 && (now.Ticks - at) / TimeSpan.TicksPerSecond >= 4) Poll();
        foreach (CastWindow w in casts.Where(c => c.Waiting && c.Auto && !c.Checking).ToArray()) w.Attach(device);
        if (casts.Count == 0 && (now - looked).TotalSeconds > 60) CheckDevice();
    }
    // Hinweis "Debugging ueber WLAN verbunden" am Handy ausblenden: kurz nach dem Verbinden und dann jede Minute, falls Android ihn wieder zeigt
    void HideNote()
    {
        if (hiding) return; hiding = true; hide = DateTime.UtcNow.AddMinutes(1); Device d = device;
        ThreadPool.QueueUserWorkItem(delegate
        {
            try { string s = d.HideDebugNote(); if (s != "") Tools.Log("Debugging-Hinweis: " + s); } catch (Exception ex) { Tools.Log("Debugging-Hinweis: " + ex.Message); }
            ui.BeginInvoke((Action)delegate { hiding = false; });
        });
    }
    public string State { get { return device != null ? device.Model + Lang.T(" verbunden", " connected") : connecting && loud ? Lang.T("Verbinde mit dem Handy …", "Connecting to your phone …") : Lang.T("Handy nicht verbunden", "Phone not connected"); } }
    void Tell() { Hints.Phone(device); if (Changed != null) Changed(); }

    // Koppeln mit dem Dialog des Hauptprogramms. Es merkt sich das neue Geraet; danach gleich damit verbinden
    Process pairing; [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid); [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    public void Pair()
    {
        try
        {
            if (pairing != null && !pairing.HasExited) { pairing.Refresh(); if (pairing.MainWindowHandle != IntPtr.Zero) SetForegroundWindow(pairing.MainWindowHandle); return; }
            string dir = Path.GetDirectoryName(Path.GetDirectoryName(Tools.Dir)), ps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe");
            var p = new Process { EnableRaisingEvents = true, StartInfo = new ProcessStartInfo(ps, "-NoProfile -NonInteractive -STA -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + Path.Combine(dir, "Phonecast.ps1") + "\" -Pair") { WorkingDirectory = dir, UseShellExecute = false, CreateNoWindow = true } };
            p.Exited += delegate { int code = p.ExitCode; Tools.Log("Koppeln beendet: " + code); if (code == 0) ui.BeginInvoke((Action)delegate { Connect(true); }); };
            p.Start(); pairing = p; AllowSetForegroundWindow(p.Id);
        }
        catch (Exception ex) { Tools.Log("Koppeln: " + ex.Message); }
    }

    // now: auf Knopfdruck oder nach einem Abriss. Laeuft schon eine Suche, folgt sofort noch eine, falls sie nichts findet.
    public void Connect(bool tell, bool now = false)
    {
        if (tell) loud = true; if (tell || now) { Device.Hurry(); again = connecting; } if (connecting) { Tell(); return; } connecting = true; tried = DateTime.UtcNow; Tell();
        ThreadPool.QueueUserWorkItem(delegate
        {
            Device d = null;
            try { d = Device.Find(); } catch (Exception ex) { Tools.Log("Verbinden: " + ex.Message); }      // ohne StartLock: ein haengender Start an der alten Verbindung darf die Suche nicht aufhalten
            bool known = d != null || Device.Known(), list = false;
            ui.Invoke((Action)delegate
            {
                connecting = false; if (d == null && again) { Connect(false, true); return; }
                again = false; device = d; looked = DateTime.UtcNow; tell |= loud; loud = false;
                if (d == null)
                {
                    Tell(); foreach (CastWindow w in casts.ToArray()) if (w.Waiting && w.Auto) w.Wait(known ? "offline" : "nophone");
                    if (tell && casts.Count == 0) Note.Tell(Lang.T("Handy nicht erreichbar", "Can't reach your phone"), Lang.T("Ist es im selben WLAN (oder dein PC im Hotspot des Handys) und „Debugging über WLAN“ eingeschaltet?", "Is it on the same Wi-Fi (or this PC on the phone's hotspot) with Wireless debugging turned on?"), Lang.T("Erneut versuchen", "Try again"), delegate { Connect(true); }, 5);
                    return;
                }
                Tools.Log("Verbunden: " + d.Target); if (casts.Count == 0) d.Prepare(); hide = DateTime.UtcNow.AddSeconds(2);      // Android zeigt den Debugging-Hinweis erst kurz nach dem Verbinden
                foreach (CastWindow w in casts.ToArray()) if (w.Waiting && w.Auto) w.Attach(d);
                list = !listing && (tell || (DateTime.UtcNow - listed).TotalMinutes > 10); listing |= list; UpdateAudio(); Tell();
                if (tell && casts.Count == 0) Note.Tell(d.Model + Lang.T(" verbunden", " connected"), Lang.T("Die Apps deines Handys findest du im Startmenü.", "You'll find your phone's apps in the Start menu."), null, null, 5);
                if (!list) StartCheck();
            });
            if (!list) return;
            Reload(d);
        });
    }

    // Wurde am Handy eine App deinstalliert, installiert oder aktualisiert? Jede Minute, dazu 4 s nach einem App-Wechsel am Handy:
    // Deinstallieren laeuft immer ueber einen Dialog, und Android braucht danach noch einen Moment.
    void Poll()
    {
        if (polling || listing || connecting || locked || device == null) return; polling = true; polled = DateTime.UtcNow; Interlocked.Exchange(ref moved, 0);
        Device d = device; Dictionary<string, string> old = packagesOf == d.Serial ? packages : null; var mine = apps.Select(a => a.Package).ToList();
        ThreadPool.QueueUserWorkItem(delegate
        {
            Dictionary<string, string> now = null;
            try
            {
                now = d.Versions();
                if (now != null && mine.Any(p => !now.ContainsKey(p))) { Thread.Sleep(1500); now = d.Versions(); }      // waehrend einer Aktualisierung kann eine App kurz fehlen: erst die zweite Antwort gilt
            }
            catch (Exception ex) { Tools.Log("Pakete: " + ex.Message); }
            ui.BeginInvoke((Action)delegate
            {
                polling = false; if (now == null || device != d || listing || connecting) return;
                if (old == null) { listing = true; ThreadPool.QueueUserWorkItem(delegate { Reload(d); }); return; }
                var gone = new HashSet<string>(apps.Where(a => !now.ContainsKey(a.Package)).Select(a => a.Package));
                if (gone.Count > 0)
                {
                    Tools.Log("Am Handy entfernt: " + string.Join(", ", gone)); apps = apps.Where(a => !gone.Contains(a.Package)).ToList(); Save(apps);
                    foreach (string p in gone) old.Remove(p); CloseMissing(); SyncStart(); Hints.Apply();
                }
                // neu, oder eine bekannte App in anderer Version: die ganze Liste holen und die App pruefen. Aktualisierte Systemteile ohne Symbol zaehlen nicht.
                var fresh = now.Where(p => { string was; return !old.TryGetValue(p.Key, out was) || was != p.Value && apps.Any(a => a.Package == p.Key); }).Select(p => p.Key).ToList();
                if (fresh.Count == 0) { packages = now; return; }
                Tools.Log("Am Handy neu oder aktualisiert: " + string.Join(", ", fresh)); listing = true; ThreadPool.QueueUserWorkItem(delegate { Reload(d); });
            });
        });
    }
    void CloseMissing() { foreach (CastWindow w in casts.ToArray()) if (!apps.Any(a => a.Package == w.Package)) { w.Close(); Missing(); } }
    static void Save(List<AppInfo> l)
    {
        try { File.WriteAllLines(CacheFile, l.Select(a => (a.System ? "1" : "0") + "\t" + a.Name + "\t" + a.Package + "\t" + a.Category + "\t" + a.Version + "\t" + a.Roles).ToArray()); } catch (Exception ex) { Tools.Log("Liste speichern: " + ex.Message); }
    }

    // Ganze App-Liste holen, im Hintergrund; vorher listing setzen
    void Reload(Device d)
    {
        for (int i = 0; i < 150 && Thread.VolatileRead(ref CastWindow.Starting) > 0; i++) Thread.Sleep(100);      // wartende Fenster haben Vorrang vor der App-Liste
        try
        {
            Dictionary<string, string> versions = d.Versions();      // zuerst: was sich waehrend der Abfrage aendert, faellt beim naechsten Nachsehen auf
            List<AppInfo> l; lock (CastWindow.StartLock) l = d.ListApps();
            // fester Filter, Teil 1: nur was das Handy selbst in seinem App-Menue fuehrt
            Dictionary<string, int> launchable = d.Launchable(); Dictionary<string, string> roles = d.Roles(); if (roles == null) roles = apps.ToDictionary(a => a.Package, a => a.Roles);
            if (l.Count > 0 && launchable.Count > 0 && versions != null)
            {
                l.AddRange(apps.Where(a => versions.ContainsKey(a.Package) && launchable.ContainsKey(a.Package) && !l.Any(b => b.Package == a.Package)).Select(a => new AppInfo { System = a.System, Name = a.Name, Package = a.Package }).ToList());      // fehlt nur in der Liste, nicht am Handy
                l = l.Where(a => launchable.ContainsKey(a.Package)).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
                foreach (AppInfo a in l) { a.Category = launchable[a.Package]; string v; a.Version = versions.TryGetValue(a.Package, out v) ? v : ""; a.Roles = roles.TryGetValue(a.Package, out v) ? v : ""; }
                Save(l);
                ui.BeginInvoke((Action)delegate
                {
                    apps = l; listed = polled = DateTime.UtcNow; packages = versions; packagesOf = d.Serial; CloseMissing();
                });
                Icons.Fetch(d, l);
            }
        }
        catch (Exception ex) { Tools.Log("Liste: " + ex.Message); }
        ui.BeginInvoke((Action)delegate { listing = false; Tell(); Tools.Log("bereit"); SyncStart(); StartCheck(); Hints.Look(); });
    }

    // Startmenue: nur gepruefte, brauchbare Apps. Noch ungepruefte behalten einen schon vorhandenen Eintrag bis zum Ergebnis.
    public void SyncStart()
    {
        if (device == null && apps.Count == 0) return;
        Entries.Sync(apps.Where(a => { string r = Check.ResultOf(a); return r == Check.Ok || r == null && Entries.Has(a); }).ToList(), ui);
    }
    void StartCheck()
    {
        if (checking || listing || device == null || open > 0) return; checking = true; Device d = device; var list = apps.ToList(); int round = 0;
        ThreadPool.QueueUserWorkItem(delegate
        {
            bool any = false;
            try { any = Check.Run(d, list, delegate { if (++round % 10 == 0) ui.BeginInvoke((Action)SyncStart); return open > 0; }); }      // zwischendurch eintragen, was schon fertig ist
            catch (Exception ex) { Tools.Log("Pruefung: " + ex.Message); }
            ui.BeginInvoke((Action)delegate { checking = false; if (any) SyncStart(); Hints.Look(); });
        });
    }

    // Start ueber Startmenue oder Taskleiste: jede App bekommt ihr eigenes Fenster, wie ein Windows-Programm.
    // Das Fenster kommt sofort; ist das Handy nicht da, steht darin, was los ist.
    void Missing() { Note.Tell(Lang.T("App nicht gefunden", "App not found"), Lang.T("Diese App gibt es auf dem Handy nicht mehr.", "This app is no longer on your phone."), null, null, 5); }
    // take: die App auch dann holen, wenn sie gerade auf dem Handy-Bildschirm ist (nur Vorschlaege in der Taskleiste)
    public void OpenPackage(string package, bool take = false)
    {
        Tools.Log((take ? "Start ueber Vorschlag: " : "Start ueber Windows: ") + package); AppInfo a = apps.FirstOrDefault(x => x.Package == package); Note.Quiet(); if (a == null) { Missing(); return; }
        CastWindow w = casts.FirstOrDefault(c => c.Package == a.Package); if (w != null) { w.Switch(a); if (w.Waiting && device == null) Connect(false); return; }
        w = new CastWindow(a, p => apps.FirstOrDefault(x => x.Package == p), casts.Count > 0 ? 32 : 0) { Take = take }; casts.Add(w); open = casts.Count;
        w.Closed += delegate { casts.Remove(w); Hints.Closed(w.Package); open = casts.Count; UpdateAudio(); Tools.Log("Fenster geschlossen"); if (casts.Count == 0) CheckDevice(); };
        w.Retry += delegate { if (device != null) Reach(w); else Connect(false, true); };
        w.Dropped += delegate { if (device != null && w.Phone != device) { Beat(); return; } device = null; Device.Hurry(); UpdateAudio(); Tell(); if (w.Auto) Connect(false); };      // schon neu verbunden: nur dieses Fenster nachziehen
        if (device == null) w.Wait("connecting"); w.Show(); w.Activate(); Hints.Later(700, Hints.Apply);      // erst wenn das Fenster seinen Knopf hat: es uebernimmt den Platz des Vorschlags
        if (device == null) Connect(false); else { Reach(w); UpdateAudio(); }
    }
    // Antwortet das Handy wirklich noch? Dann verbinden, sonst neu suchen
    void Reach(CastWindow w)
    {
        Device d = device; w.Checking = true;
        ThreadPool.QueueUserWorkItem(delegate
        {
            bool there = d.Alive();
            ui.BeginInvoke((Action)delegate
            {
                w.Checking = false; if (there && device == d) { w.Attach(d); return; }
                if (device == d) { device = null; UpdateAudio(); Tell(); } if (device != null) { w.Attach(device); return; }
                w.Wait("connecting"); Connect(false, true);
            });
        });
    }
    void CheckDevice()
    {
        if (device == null || casts.Count > 0) return; Device d = device; looked = DateTime.UtcNow;
        ThreadPool.QueueUserWorkItem(delegate
        {
            bool there = d.Alive();
            ui.BeginInvoke((Action)delegate { if (device != d) return; if (!there) { device = null; Device.Hurry(); Tell(); Connect(false); } else { d.Prepare(); StartCheck(); } });      // Pruefung fortsetzen, wenn keine App mehr offen ist
        });
    }

    // Ton des Handys am PC (eigener scrcpy-Prozess ohne Fenster), nur solange eine App offen ist
    public void UpdateAudio()
    {
        if (!Sound || casts.Count == 0 || device == null) { Process o = audio; audio = null; if (o != null) try { o.Kill(); } catch { } return; }
        if (audio != null) return; var p = audio = new Process { StartInfo = Tools.Psi("scrcpy.exe", "-s " + device.Target + " --no-video --no-control --no-window") };
        ThreadPool.QueueUserWorkItem(delegate
        {
            Thread.Sleep(300);      // der Start des App-Fensters hat Vorrang
            lock (CastWindow.StartLock)
            {
                if (audio != p) return;
                try
                {
                    DataReceivedEventHandler l = delegate (object s, DataReceivedEventArgs e) { if (e.Data != null) Tools.Log("Ton: " + e.Data); };
                    p.OutputDataReceived += l; p.ErrorDataReceived += l; p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine(); Thread.Sleep(1200);
                }
                catch (Exception ex) { Tools.Log("Ton: " + ex.Message); }
            }
        });
    }
    public void Quit() { Hints.Quit(); Check.Abort(); Sound = false; UpdateAudio(); foreach (CastWindow w in casts.ToArray()) w.Stop(); Application.Current.Shutdown(); }
}

static class Program
{
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] static extern int GetSystemMetricsForDpi(int i, uint dpi);
    // Groesse der Symbole im Infobereich bei der Skalierung der Taskleiste (49 = SM_CXSMICON)
    static int TraySize() { IntPtr h = FindWindow("Shell_TrayWnd", null); uint dpi = h == IntPtr.Zero ? 0 : GetDpiForWindow(h); return Math.Max(16, GetSystemMetricsForDpi(49, dpi == 0 ? 96 : dpi)); }
    static bool TaskbarDark()
    {
        using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")) { object v = k == null ? null : k.GetValue("SystemUsesLightTheme"); return v is int && (int)v == 0; }
    }
    // Menues hell oder dunkel wie die Windows-eigenen Menues im Infobereich (Einstellung "Windows-Modus").
    // Win32-Menues folgen dem dunklen Modus nur, wenn das Programm es erlaubt (uxtheme, ab Windows 10 1903).
    [DllImport("uxtheme.dll", EntryPoint = "#135")] static extern int SetPreferredAppMode(int mode);
    [DllImport("uxtheme.dll", EntryPoint = "#136")] static extern void FlushMenuThemes();
    static void ApplyMenuTheme()
    {
        try
        {
            int build; object b = Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber", "0");
            if (!int.TryParse(b as string, out build) || build < 18362) return;
            SetPreferredAppMode(TaskbarDark() ? 2 : 0); FlushMenuThemes();        // 2 = dunkel, 0 = Standard (hell)
        }
        catch { }
    }
    [STAThread]
    static int Main(string[] args)
    {
        AppContext.SetSwitch("Switch.System.Windows.DoNotScaleForDpiChanges", false);      // Fenster beim Wechsel auf einen Monitor mit anderer Skalierung neu berechnen (ohne Zielversion im Programm sonst aus)
        try { string la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData); string was = Path.Combine(la, "SmfaHandyApps"); if (Directory.Exists(was) && !Directory.Exists(Tools.Data)) Directory.Move(was, Tools.Data); } catch { }      // fruehere Datenordner (Testfassungen) uebernehmen
        Directory.CreateDirectory(Tools.Data); bool first, stop = args.Contains("/quit"); string package = Handover.Package(args); var mutex = new Mutex(true, @"Local\PhonecastApps", out first);
        var toggle = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\PhonecastAppsToggle"); var quit = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\PhonecastAppsQuit");
        if (!first)
        {   // laeuft schon: App weiterreichen oder kurz den Verbindungsstatus zeigen
            foreach (Process p in Process.GetProcessesByName("PhonecastApps")) AllowSetForegroundWindow(p.Id);
            if (package != null) return Handover.Send(package) ? 0 : 1;
            (stop ? quit : toggle).Set(); return 0;
        }
        if (stop) return 0;
        if (args.Contains("/clean")) { Entries.RemoveAll(); Toast.Forget(); return 0; }       // beim Entfernen des Programms
        try { string log = Path.Combine(Tools.Data, "log.txt"); if (File.Exists(log) && new FileInfo(log).Length > 200000) File.Delete(log); } catch { }
        // Bildprozesse dieser App, die ein frueherer Lauf hinterlassen hat (z. B. beim Aktualisieren), beenden: jetzt ist noch kein Fenster offen
        string own = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "scrcpy");
        foreach (Process p in Process.GetProcessesByName("scrcpy")) try { if (p.MainModule.FileName.StartsWith(own, StringComparison.OrdinalIgnoreCase)) { p.Kill(); Tools.Log("verwaister Bildprozess beendet"); } } catch { }
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += delegate (object o, DispatcherUnhandledExceptionEventArgs e) { Tools.Log("FEHLER " + e.Exception); e.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += delegate (object o, UnhandledExceptionEventArgs e) { Tools.Log("ABSTURZ " + e.ExceptionObject); };
        var hub = new Hub(); var toast = new Toast(); hub.Note = toast;
        // Bedienung ueber ein Symbol im Infobereich. Echtes Windows-Menue (Win32, ueber ContextMenu) statt eines nachgezeichneten:
        // Schrift, Groesse, Abstaende, runde Ecken und Hervorhebung kommen von Windows selbst.
        var status = new System.Windows.Forms.MenuItem(hub.State) { Enabled = false };
        var sound = new System.Windows.Forms.MenuItem(Lang.T("Ton des Handys am PC", "Phone sound on this PC")); sound.Click += delegate { sound.Checked = !sound.Checked; hub.Sound = sound.Checked; hub.UpdateAudio(); };
        var hints = new System.Windows.Forms.MenuItem(Lang.T("Apps auf dem PC vorschlagen", "Suggest apps on this PC")) { Checked = hub.Hints.On }; hints.Click += delegate { hub.Hints.On = hints.Checked = !hints.Checked; };
        var with = new System.Windows.Forms.MenuItem(Lang.T("Vorschläge öffnen mit", "Open suggestions with"));
        var pair = new System.Windows.Forms.MenuItem(Lang.T("Neues Gerät koppeln…", "Pair new device…"), delegate { hub.Pair(); });
        var bye = new System.Windows.Forms.MenuItem(Lang.T("Beenden", "Quit"), delegate { hub.Quit(); });
        var menu = new System.Windows.Forms.ContextMenu(new[] { status, pair, new System.Windows.Forms.MenuItem("-"), hints, with, sound, new System.Windows.Forms.MenuItem("-"), bye }); menu.Popup += delegate { with.Visible = hub.Hints.On; hub.Hints.Fill(with); }; with.Visible = hub.Hints.On; hub.Hints.Fill(with);
        ApplyMenuTheme();
        // Telefon im Infobereich: ohne Verbindung grau und durchgestrichen; weiss oder schwarz passend zur Taskleiste (auch wenn sie im Betrieb zwischen hell und dunkel wechselt); jeder Klick oeffnet das Menue
        var drawn = new Dictionary<string, System.Drawing.Icon>();
        Func<System.Drawing.Icon> icon = delegate
        {
            bool dark = TaskbarDark(), on = hub.Connected; int size = TraySize(); string key = size + "/" + dark + "/" + on; System.Drawing.Icon i;
            if (!drawn.TryGetValue(key, out i)) drawn[key] = i = Icons.Tray(dark, on, size); return i;
        };
        var tray = new System.Windows.Forms.NotifyIcon { Icon = icon(), Text = "Phonecast", Visible = true, ContextMenu = menu };
        var showMenu = typeof(System.Windows.Forms.NotifyIcon).GetMethod("ShowContextMenu", BindingFlags.Instance | BindingFlags.NonPublic);
        tray.MouseClick += delegate (object o, System.Windows.Forms.MouseEventArgs e) { if (e.Button == System.Windows.Forms.MouseButtons.Left && showMenu != null) showMenu.Invoke(tray, null); };
        Action showState = delegate { toast.Tell(hub.State, hub.Connected ? Lang.T("Die Apps deines Handys findest du im Startmenü.", "You'll find your phone's apps in the Start menu.") : Lang.T("Ist es im selben WLAN (oder dein PC im Hotspot des Handys) und „Debugging über WLAN“ eingeschaltet?", "Is it on the same Wi-Fi (or this PC on the phone's hotspot) with Wireless debugging turned on?"), hub.Connected ? null : Lang.T("Neu verbinden", "Reconnect"), hub.Connected ? null : (Action)delegate { hub.Connect(true); }, 5); };
        hub.Changed = delegate { status.Text = hub.State; tray.Icon = icon(); string t = "Phonecast: " + hub.State; tray.Text = t.Length > 63 ? t.Substring(0, 63) : t; };
        hub.Changed();
        Microsoft.Win32.UserPreferenceChangedEventHandler theme = delegate { app.Dispatcher.BeginInvoke((Action)delegate { tray.Icon = icon(); ApplyMenuTheme(); }); };
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += theme;
        // andere Skalierung oder anderer Hauptbildschirm: Symbol in der neuen Groesse zeichnen, sobald die Taskleiste umgestellt ist
        EventHandler display = delegate { ThreadPool.QueueUserWorkItem(delegate { Thread.Sleep(2000); app.Dispatcher.BeginInvoke((Action)delegate { tray.Icon = icon(); }); }); };
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += display;
        new Thread(delegate () { while (true) { int i = WaitHandle.WaitAny(new WaitHandle[] { toggle, quit }); app.Dispatcher.BeginInvoke((Action)delegate { if (i == 0) showState(); else hub.Quit(); }); } }) { IsBackground = true }.Start();
        Handover.Listen(delegate (string p) { app.Dispatcher.BeginInvoke((Action)delegate { hub.OpenPackage(p); }); }); if (package != null) app.Dispatcher.BeginInvoke((Action)delegate { hub.OpenPackage(package); });
        app.Exit += delegate { Microsoft.Win32.SystemEvents.UserPreferenceChanged -= theme; Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= display; Check.Abort(); tray.Visible = false; tray.Dispose(); };
        app.Run(); GC.KeepAlive(mutex); return 0;
    }
}
