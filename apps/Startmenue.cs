// Apps des Handys als Eintraege unter "Alle Apps": je App eine Verknuepfung mit eigenem Symbol und eigener Windows-Kennung,
// damit sie sich an Start und Taskleiste anheften lassen und das offene Fenster zur Anheftung gehoert.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WinNative;

// ---------------------------------------------------------------- Symbol mit Telefon-Abzeichen als .ico
static class AppIcons
{
    const string Rev = "1";        // bei neuem Aussehen erhoehen: Windows merkt sich Symbole nach Dateiname
    static readonly string Dir = Path.Combine(Tools.Data, "ico");
    static readonly int[] Sizes = { 16, 20, 24, 28, 32, 36, 40, 48, 56, 64, 72, 96, 128 };
    static readonly Brush Blue = Frozen(Color.FromRgb(0x00, 0x67, 0xC0));
    static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    public static string FileOf(AppInfo a) { return Path.Combine(Dir, a.Package + "." + Rev + ".ico"); }

    // Das Abzeichen ist bei kleinen Groessen verhaeltnismaessig groesser und mit einer durchsichtigen Luecke abgesetzt (passt auf hell und dunkel)
    public static BitmapSource Draw(AppInfo a, int n)
    {
        var v = new DrawingVisual(); RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality);
        double d = Math.Round(n * (n <= 24 ? .56 : n <= 48 ? .50 : .44)), gap = Math.Max(1, n * .045), r = d / 2; var mid = new Point(n - r, n - r);
        using (var dc = v.RenderOpen())
        {
            double s = Math.Round(n * .95);
            dc.PushClip(new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, n, n)), new EllipseGeometry(mid, r + gap, r + gap))); dc.DrawImage(Icons.Get(a), new Rect(0, 0, s, s)); dc.Pop();
            dc.DrawEllipse(Blue, null, mid, r, r);
            double h = Math.Max(5, Math.Round(d * .62)), w; if ((int)(d - h) % 2 != 0) h--; w = Math.Max(3, Math.Round(h * .6)); if ((int)(d - w) % 2 != 0) { if (w > 3) w--; else w++; }
            var p = new Rect(mid.X - w / 2, mid.Y - h / 2, w, h); dc.DrawRoundedRectangle(Brushes.White, null, p, w * .2, w * .2);
            if (d >= 16) { double e = Math.Max(1, w * .14); dc.DrawRectangle(Blue, null, new Rect(p.X + e, p.Y + e * 1.4, w - 2 * e, h - e * 3.6)); }       // Bildschirm des Telefons, erst ab lesbarer Groesse
        }
        var b = new RenderTargetBitmap(n, n, 96, 96, PixelFormats.Pbgra32); b.Render(v); b.Freeze(); return b;
    }
    public static string Make(AppInfo a)
    {
        string f = FileOf(a); if (File.Exists(f) && File.GetLastWriteTimeUtc(f) >= Icons.Stamp(a)) return f;
        Directory.CreateDirectory(Dir); var png = new List<byte[]>();
        foreach (int n in Sizes) { var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(Draw(a, n))); using (var m = new MemoryStream()) { e.Save(m); png.Add(m.ToArray()); } }
        using (var m = new MemoryStream())
        {
            var w = new BinaryWriter(m); w.Write((short)0); w.Write((short)1); w.Write((short)Sizes.Length); int at = 6 + 16 * Sizes.Length;
            for (int i = 0; i < Sizes.Length; i++) { w.Write((byte)Sizes[i]); w.Write((byte)Sizes[i]); w.Write((short)0); w.Write((short)1); w.Write((short)32); w.Write(png[i].Length); w.Write(at); at += png[i].Length; }
            foreach (var p in png) w.Write(p); w.Flush(); File.WriteAllBytes(f, m.ToArray());
        }
        return f;
    }
    public static ImageSource ForWindow(AppInfo a)
    {
        using (var s = new MemoryStream(File.ReadAllBytes(Make(a)))) return BitmapDecoder.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];      // WPF sucht sich daraus die passenden Groessen
    }
}

// ---------------------------------------------------------------- Verknuepfungen
static class Entries
{
    static readonly string Exe = Assembly.GetExecutingAssembly().Location, List = Path.Combine(Tools.Data, "startmenue.txt");
    static readonly string Programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs), Common = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms);
    // nur die fest eingerichtete Version traegt sich ein, nicht ein Probelauf aus einem anderen Ordner
    static readonly string ProgramsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");
    static readonly bool Installed = new[] { Path.Combine(ProgramsDir, "Phonecast", "apps") }
        .Any(d => string.Equals(Path.GetDirectoryName(Exe), d, StringComparison.OrdinalIgnoreCase));
    static int run;

    public static bool Has(AppInfo a) { return Read().Values.Any(v => v.StartsWith(a.Package + "\t", StringComparison.Ordinal)); }
    public static string IdOf(AppInfo a) { string s = "Phonecast.App." + a.Package; return s.Length > 128 ? s.Substring(0, 128) : s; }
    public static string ArgOf(AppInfo a) { return "/app:" + a.Package; }
    public static void Tag(IntPtr window, AppInfo a) { try { AppModel.SetWindow(window, IdOf(a), "\"" + Exe + "\" " + ArgOf(a), a.Name, AppIcons.Make(a) + ",0"); } catch (Exception ex) { Tools.Log("Kennung: " + ex.Message); } }

    static Dictionary<string, string> Read()        // Dateiname -> Inhalt der Zeile
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try { if (File.Exists(List)) foreach (string l in File.ReadAllLines(List)) { int i = l.IndexOf('\t'); if (i > 0) d[l.Substring(0, i)] = l.Substring(i + 1); } } catch (Exception ex) { Tools.Log("Startmenue-Liste: " + ex.Message); }
        return d;
    }
    static void Write(Dictionary<string, string> d) { File.WriteAllLines(List, d.Select(p => p.Key + "\t" + p.Value).ToArray()); }
    // Geloescht und ueberschrieben wird nur, was nachweislich auf dieses Programm zeigt
    static bool Ours(string lnk)
    {
        try { string s = Encoding.GetEncoding(28591).GetString(File.ReadAllBytes(lnk)).Replace("\0", ""); return new[] { "PhonecastApps.exe", "\\ScreenMirrorForAndroid\\phonecast\\Phonecast.exe", "HandyApps.exe" }.Any(e => s.IndexOf(e, StringComparison.OrdinalIgnoreCase) >= 0); } catch { return false; }      /* auch Eintraege frueherer Fassungen */
    }
    // An die Taskleiste angeheftet? Dann hat die App dort schon ihren festen Platz.
    static readonly string Pins = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
    public static bool Pinned(AppInfo a)
    {
        try
        {   // in der Verknuepfung steht der Aufruf mit seiner Laenge davor, die Kennung mit einer Null dahinter: so passt com.whatsapp nicht auf com.whatsapp.w4b
            string arg = ArgOf(a), id = IdOf(a) + "\0"; Func<byte[], string> raw = b => Encoding.GetEncoding(28591).GetString(b);
            string call = raw(BitConverter.GetBytes((ushort)arg.Length)) + raw(Encoding.Unicode.GetBytes(arg)), mark = raw(Encoding.Unicode.GetBytes(id));
            return Directory.Exists(Pins) && Directory.GetFiles(Pins, "*.lnk").Any(f => { string s = raw(File.ReadAllBytes(f)); return s.Contains(call) || s.Contains(mark); });
        }
        catch (Exception ex) { Tools.Log("Angeheftet: " + ex.Message); return false; }
    }
    static void Delete(string file) { string p = Path.Combine(Programs, file); if (File.Exists(p) && Ours(p)) File.Delete(p); }

    static string NameFor(AppInfo a, Dictionary<string, string> taken)
    {
        string n = Regex.Replace(a.Name, "[\\\\/:*?\"<>|\\x00-\\x1f]", " ").Trim().TrimEnd('.'); if (n == "") n = a.Package; if (n.Length > 80) n = n.Substring(0, 80).Trim();
        string tail = a.Package.Substring(a.Package.LastIndexOf('.') + 1);
        foreach (string c in new[] { n, n + Lang.T(" (Handy)", " (phone)"), n + " (" + tail + ")", n + " (" + a.Package + ")" })
        {
            string f = c + ".lnk", p = Path.Combine(Programs, f); if (taken.ContainsKey(f) || File.Exists(Path.Combine(Common, f)) || File.Exists(p) && !Ours(p)) continue; return f;
        }
        return null;
    }

    // Abgleich mit den Apps auf dem Handy; eine App je Leerlauf, damit nichts ruckelt
    public static void Sync(List<AppInfo> apps, Dispatcher ui)
    {
        if (!Installed) return; int mine = ++run;
        var old = Read(); var now = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); var q = new Queue<AppInfo>(apps); int made = 0;
        Action step = null; step = delegate
        {
            if (mine != run) return;
            if (q.Count == 0)
            {
                int gone = 0; foreach (string f in old.Keys.Where(k => !now.ContainsKey(k)).ToArray()) { try { Delete(f); gone++; } catch (Exception ex) { Tools.Log("Startmenue: " + ex.Message); } }
                Write(now); Tools.Log("Startmenue: " + now.Count + " Eintraege, " + made + " neu, " + gone + " entfernt"); Categories(apps, false);
                var later = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) }; later.Tick += delegate { later.Stop(); if (mine == run) Categories(apps, false); }; later.Start();      // Windows legt neue Eintraege verzoegert an
                return;
            }
            AppInfo a = q.Dequeue();
            try
            {
                string f = NameFor(a, now);
                if (f != null)
                {
                    string ico = AppIcons.Make(a), line = a.Package + "\t" + ico + "\t" + Exe, p = Path.Combine(Programs, f), was;
                    if (!File.Exists(p) || !old.TryGetValue(f, out was) || was != line) { AppModel.CreateShortcut(p, Exe, ArgOf(a), Path.GetDirectoryName(Exe), ico, Lang.T("App auf dem Handy", "App on your phone"), IdOf(a)); made++; }
                    now[f] = line; if (made % 10 == 1) { var all = new Dictionary<string, string>(old, StringComparer.OrdinalIgnoreCase); foreach (var e in now) all[e.Key] = e.Value; Write(all); }      // bei einem Abbruch bleibt bekannt, was uns gehoert
                }
            }
            catch (Exception ex) { Tools.Log("Startmenue " + a.Package + ": " + ex.Message); }
            ui.BeginInvoke(step, DispatcherPriority.ContextIdle);
        };
        ui.BeginInvoke(step, DispatcherPriority.ContextIdle);
    }
    // Kategorie in "Alle Apps" (Kategorie-Ansicht). Eigene Namen erlaubt Windows nicht, also die passende vorhandene Kategorie.
    // Nummern aus diesem PC abgelesen: 8 Soziales, 9 Dienstprogramme & Tools (geprueft), 13 Produktivitaet, 17 Musik, 7 Kreativitaet, 25 Information, 3 Spiele, 16 Unterhaltung, 1 Barrierefreiheit
    static readonly Dictionary<string, int> Fixed = new Dictionary<string, int>
    {
        { "com.android.settings", 9 }, { "com.google.android.deskclock", 9 }, { "com.google.android.calculator", 9 }, { "com.google.android.apps.nbu.files", 9 }, { "com.google.android.apps.recorder", 9 },
        { "com.google.android.apps.authenticator2", 9 }, { "com.google.android.apps.credentialmanager", 9 }, { "com.google.android.apps.adm", 9 },
        { "com.google.android.dialer", 8 }, { "com.google.android.apps.messaging", 8 }, { "com.google.android.contacts", 8 }, { "com.google.android.apps.weather", 25 }
    };
    // Als Vorschlag in der Taskleiste nicht sinnvoll (im Startmenue bleiben sie): System- und Hilfs-Apps, Musik (der Ton bleibt am Handy),
    // alles, was Kamera, Mikrofon oder NFC des Handys braucht, Begleiter von Geraeten, Geld. Weitere, eigene: ein Paket je Zeile in nicht-vorschlagen.txt
    static readonly HashSet<string> Unfit = new HashSet<string>
    {
        "com.aspiro.tidal", "com.soundcloud.android", "com.sonos.acr2", "com.google.android.apps.youtube.music",
        "com.google.android.GoogleCamera", "com.google.android.dialer", "com.google.android.apps.walletnfcrel", "com.google.android.apps.pixel.nowplaying",
        "com.google.android.apps.wearables.maestro.companion", "com.google.android.apps.wear.companion", "com.microsoft.appmanager", "org.kde.kdeconnect_tp", "moe.shizuku.privileged.api",
        "com.google.android.apps.tips", "com.google.android.apps.safetyhub", "com.google.android.apps.subscriptions.red", "com.google.android.apps.pixel.agent", "com.paypal.android.p2pmobile"
    };
    static readonly string Own = Path.Combine(Tools.Data, "nicht-vorschlagen.txt"); static HashSet<string> own; static DateTime ownAt;
    public static bool Suggest(AppInfo a)
    {
        int c; if (a.Category == 1 && a.Package != "com.spotify.music" || Unfit.Contains(a.Package) || Fixed.TryGetValue(a.Package, out c) && c == 9 || a.Package.StartsWith("com.android.", StringComparison.Ordinal) && a.Package != "com.android.chrome") return false;
        try { DateTime at = File.GetLastWriteTimeUtc(Own); if (own == null || at != ownAt) { own = new HashSet<string>(File.Exists(Own) ? File.ReadAllLines(Own).Select(l => l.Trim()) : new string[0]); ownAt = at; } } catch (Exception ex) { Tools.Log("nicht-vorschlagen: " + ex.Message); }
        return own == null || !own.Contains(a.Package);
    }
    static int CategoryOf(AppInfo a)
    {
        int c; if (Fixed.TryGetValue(a.Package, out c)) return c;
        switch (a.Category) { case 0: return 3; case 1: return 17; case 2: return 16; case 3: return 7; case 4: return 8; case 5: return 25; case 6: return 9; case 7: return 13; case 8: return 1; default: return 0; }
    }
    static void Categories(List<AppInfo> apps, bool force)
    {
        int changed = 0;
        try
        {
            using (var root = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Start\TileProperties"))
            {
                foreach (string n in root.GetSubKeyNames().Where(n => n.StartsWith("W~HandyApps.", StringComparison.OrdinalIgnoreCase)).ToArray()) root.DeleteSubKeyTree(n, false);      // Kennung frueherer Testfassungen
                foreach (AppInfo a in apps)
                    using (var k = root.CreateSubKey("W~" + IdOf(a)))
                    {
                        int want = CategoryOf(a); object v = k.GetValue("Category");
                        if (!(v is int) || (int)v != want) { k.SetValue("Category", want, Microsoft.Win32.RegistryValueKind.DWord); changed++; }
                    }
            }
        }
        catch (Exception ex) { Tools.Log("Kategorien: " + ex.Message); }
        if (changed == 0 && !force) return;
        Tools.Log("Kategorien: " + changed + " geaendert, Startmenue wird neu geladen");
        foreach (var p in System.Diagnostics.Process.GetProcessesByName("StartMenuExperienceHost")) try { p.Kill(); } catch { }      // Windows startet es sofort neu
    }
    public static void RemoveAll()
    {
        run++; var old = Read(); foreach (string f in old.Keys) try { Delete(f); } catch (Exception ex) { Tools.Log("Startmenue: " + ex.Message); }
        try { File.Delete(List); } catch { } if (old.Count > 0) Tools.Log("Startmenue: alle Eintraege entfernt");
    }
}

// ---------------------------------------------------------------- Klick auf einen Eintrag an das laufende Programm weitergeben
static class Handover
{
    static readonly string Name = "PhonecastApps-" + System.Diagnostics.Process.GetCurrentProcess().SessionId + "-" + Environment.UserName;
    public static string Package(string[] args)
    {
        string a = args.FirstOrDefault(x => x.StartsWith("/app:", StringComparison.Ordinal)); if (a == null) return null;
        a = a.Substring(5); return Regex.IsMatch(a, @"^[A-Za-z]\w*(\.\w+)+$") ? a : null;
    }
    public static bool Send(string package)
    {
        try { using (var c = new NamedPipeClientStream(".", Name, PipeDirection.Out)) { c.Connect(5000); using (var w = new StreamWriter(c)) w.WriteLine("/app:" + package); } return true; }
        catch (Exception ex) { Tools.Log("Weitergabe: " + ex.Message); return false; }
    }
    public static void Listen(Action<string> open)
    {
        new Thread(delegate ()
        {
            while (true)
                try
                {
                    using (var s = new NamedPipeServerStream(Name, PipeDirection.In, 1))
                    {
                        s.WaitForConnection(); string l; using (var r = new StreamReader(s)) l = r.ReadLine();
                        string p = l == null ? null : Package(new[] { l }); if (p != null) open(p);
                    }
                }
                catch (Exception ex) { Tools.Log("Weitergabe: " + ex.Message); Thread.Sleep(500); }
        }) { IsBackground = true }.Start();
    }
}
