// Aktive Handy-Apps als Vorschlag in der Taskleiste (wie Handoff bei Apple): die zuletzt am Handy benutzten, dort noch offenen Apps
// bekommen von selbst einen Knopf mit ihrem Symbol; ein Klick oeffnet die App am PC.
// Still anheften laesst Windows nicht zu. Darum steht hinter jedem Knopf ein leeres, minimiertes Fenster mit der Kennung der App:
// das echte App-Fenster uebernimmt damit denselben Platz, und der Knopf laesst sich ganz normal anheften.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using System.Windows.Threading;
using WinNative;

// ---------------------------------------------------------------- ein Knopf
sealed class SuggestionTab : NativeWindow
{
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int RegisterWindowMessage(string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
    static readonly int ButtonThere = RegisterWindowMessage("TaskbarButtonCreated"), BarThere = RegisterWindowMessage("TaskbarCreated");
    public readonly AppInfo App; readonly System.Drawing.Icon icon;
    public Action Clicked, Dismissed, Lost;

    public SuggestionTab(AppInfo a)
    {
        App = a; IntPtr bar = FindWindow("Shell_TrayWnd", null); uint dpi = bar == IntPtr.Zero ? 96 : Math.Max(96, GetDpiForWindow(bar)); int n = (int)(24 * dpi / 96);
        icon = new System.Drawing.Icon(AppIcons.Make(a), n, n);
        // gleich minimiert und weit ausserhalb: zu sehen ist nur der Knopf (0x20CA0000: minimiert, Titelleiste, Systemmenue; 0x40000: gehoert in die Taskleiste)
        CreateHandle(new CreateParams { Caption = a.Name, Style = 0x20CA0000, ExStyle = 0x40000, X = -32000, Y = -32000, Width = 200, Height = 200 });
        foreach (int kind in new[] { 0, 1 }) Win.SendMessage(Handle, 0x80, new IntPtr(kind), icon.Handle);
        Entries.Tag(Handle, a); ShowWindow(Handle, 7);      // 7: minimiert zeigen, ohne etwas zu aktivieren
    }
    // Verschwindet ein Werkzeugfenster, laesst Windows seinen Knopf stehen (gemessen): vorher abmelden
    public void Remove()
    {
        if (Handle != IntPtr.Zero)
        {
            try { var bar = (ITaskbarList)new TaskbarList(); bar.HrInit(); bar.DeleteTab(Handle); } catch (Exception ex) { Tools.Log("Taskleiste: " + ex.Message); }
            Win.SetWindowLong(Handle, -20, (Win.GetWindowLong(Handle, -20) | 0x40000) & ~0x80); DestroyHandle();
        }
        icon.Dispose();
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x112 && ((int)m.WParam.ToInt64() & 0xFFF0) == 0xF120) { if (Clicked != null) Clicked(); return; }      // Klick: Windows will das Fenster wiederherstellen
        if (m.Msg == 0x10) { if (Dismissed != null) Dismissed(); return; }      // "Fenster schliessen"
        if (m.Msg == BarThere) { if (Lost != null) Lost(); }      // der Explorer wurde neu gestartet
        base.WndProc(ref m);
        // Der Knopf ist da: als Werkzeugfenster fehlt es in Alt+Tab, den Knopf laesst Windows stehen (gemessen; von Anfang an so gesetzt, erschiene er gar nicht)
        if (m.Msg == ButtonThere) Win.SetWindowLong(Handle, -20, (Win.GetWindowLong(Handle, -20) | 0x80) & ~0x40000);
    }
}

// ---------------------------------------------------------------- welche Apps, und wann nachsehen
sealed class Suggestions
{
    const int Max = 3, Idle = 180000, Quiet = 120000;      // hoechstens so viele, offene App-Fenster mitgezaehlt; so lange (ms) nach der letzten Benutzung des Handys; Pause nach dem Oeffnen oder Schliessen am PC
    sealed class Used { public string Package; public long At; }
    static readonly string Setting = Path.Combine(Tools.Data, "vorschlaege.txt");
    readonly Dispatcher ui = Dispatcher.CurrentDispatcher; readonly AutoResetEvent kick = new AutoResetEvent(false);
    readonly List<SuggestionTab> tabs = new List<SuggestionTab>(); readonly Dictionary<string, long> dismissed = new Dictionary<string, long>();
    readonly DispatcherTimer gone = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
    List<Used> recent = new List<Used>(); volatile Device device; volatile bool on, ended; volatile Process events; int asked;
    public Func<string, AppInfo> Find; public Func<string, bool> Casting; public Func<int> Windows; public Func<bool> Paused; public Action<string> Open; public Action Moved; public Func<List<string>> Candidates;
    // Webseite je App, so wie sie am Handy zuletzt offen war (Seite.java); nur im Arbeitsspeicher, nie im Protokoll
    readonly Dictionary<string, string> pages = new Dictionary<string, string>(); volatile Process pager; volatile string asking = "";
    // Womit eine App am PC oeffnet, legt der Benutzer fest (Menue im Infobereich); gespeichert in oeffnen-mit.txt und webseiten.txt. Ohne Zuordnung: App-Fenster.
    // Browser und Suche: ohne genaue Adresse kein Vorschlag, eine Startseite hilft da nicht weiter. Videos: es geht um das Video, nicht um die App; oeffnen sie eine Webseite, dann nur die genaue.
    // Welche Apps das sind, sagt Android (Rollen und Kategorie)
    bool Browser(string pkg) { AppInfo a = Known(pkg); return a != null && (a.Is("browser") || a.Is("search")); }
    bool Film(string pkg) { AppInfo a = Known(pkg); return a != null && a.Category == 2; }
    bool Clip(string pkg) { return pages.ContainsKey(pkg) && Film(pkg); }
    sealed class WebApp { public string Id, File, Args; }      // Kennung in Windows und Aufruf, beides aus der Verknuepfung im Startmenue
    volatile Dictionary<string, WebApp> webApps = new Dictionary<string, WebApp>();      // Paket -> zugeordnete Web-App, soweit am PC installiert
    volatile Dictionary<string, string> installed = new Dictionary<string, string>(); DateTime lookedAt; readonly object scan = new object();      // Paket -> Kennung der zugeordneten Windows-App, soweit installiert
    volatile Dictionary<string, PcApp> pcApps = new Dictionary<string, PcApp>();      // alles, was Windows an Apps fuehrt
    static volatile Dictionary<string, string> exes = new Dictionary<string, string>();      // Kennung -> Prozessname klassisch installierter Programme
    // Davon schon mit einem Fenster in der Taskleiste: dann waere der Vorschlag doppelt. Nur im Infobereich laufende Programme zaehlen nicht als offen.
    // Ein Video wird trotzdem vorgeschlagen: dort geht es nicht um die App
    HashSet<string> open = new HashSet<string>(); readonly DispatcherTimer watch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
    delegate bool EachWindow(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EachWindow f, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, int which);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int size);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetApplicationUserModelId(IntPtr process, ref int length, System.Text.StringBuilder id);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int max);
    static HashSet<string> OpenPrograms(Dictionary<string, string> installed, Dictionary<string, WebApp> webApps)
    {
        var pids = new HashSet<int>(); var found = new HashSet<string>(); if (installed.Count + webApps.Count == 0) return found;
        EnumWindows(delegate (IntPtr h, IntPtr l)
        {
            int hidden, pid; if (!IsWindowVisible(h) || GetWindow(h, 4) != IntPtr.Zero || (GetWindowLong(h, -20) & 0x80) != 0 || DwmGetWindowAttribute(h, 14, out hidden, 4) == 0 && hidden != 0) return true;
            GetWindowThreadProcessId(h, out pid); pids.Add(pid);
            // Web-Apps laufen alle im Prozess von Chrome, nur ihr Fenster traegt die eigene Kennung.
            var cls = new System.Text.StringBuilder(64); if (webApps.Count == 0 && !installed.Values.Any(i => i.Contains("_crx_")) || GetClassName(h, cls, 64) == 0 || !cls.ToString().StartsWith("Chrome_WidgetWin", StringComparison.Ordinal)) return true;
            string own = AppModel.GetWindow(h); if (own != "") { foreach (var w in webApps) if (w.Value.Id == own) found.Add(w.Key); foreach (var i in installed) if (i.Value == own) found.Add(i.Key); }
            return true;
        }, IntPtr.Zero);
        foreach (int pid in pids)
        {
            string id = "", name = ""; IntPtr p = OpenProcess(0x1000, false, pid);
            if (p != IntPtr.Zero) try { int n = 300; var b = new System.Text.StringBuilder(n); if (GetApplicationUserModelId(p, ref n, b) == 0) id = b.ToString(); } finally { CloseHandle(p); }
            if (id == "") try { using (Process q = Process.GetProcessById(pid)) name = q.ProcessName; } catch (ArgumentException) { } catch (InvalidOperationException) { }      // klassisch installiert: am Namen
            string exe; foreach (var i in installed) if (id == i.Value || id == "" && name != "" && exes.TryGetValue(i.Value, out exe) && string.Equals(name, exe, StringComparison.OrdinalIgnoreCase)) found.Add(i.Key);
        }
        return found;
    }
    void LookForOpen()
    {
        if (!on || open.Count == 0 && !recent.Any(u => OnPc(u.Package))) return; HashSet<string> now = OpenPrograms(installed, webApps); if (now.SetEquals(open)) return;
        Seen(now); Apply();
    }
    void Seen(HashSet<string> now)
    {
        if (tabs.Any(t => now.Contains(t.App.Package) && !Clip(t.App.Package))) KeepEmpty();
        string[] shut = open.Where(p => !now.Contains(p)).ToArray(); open = now; foreach (string p in shut) Rest(p, false);
    }

    // Am PC geoeffnet oder geschlossen: zwei Minuten lang nicht vorschlagen, und nichts Aelteres rueckt nach. Danach erst wieder, wenn sie am Handy im Vordergrund ist; dass sie dort noch irgendwo offen ist, reicht nicht.
    // Vorher schon, wenn sie am Handy neu geoeffnet wird (auch dieselbe Datei) oder dort eine andere Seite offen ist
    sealed class Pause { public DateTime From; public string Page, Where; public bool Window; }
    readonly Dictionary<string, Pause> resting = new Dictionary<string, Pause>(); readonly Dictionary<string, string> where = new Dictionary<string, string>();      // where: zuletzt gezeigter Bildschirm je App
    static string Same(string page) { return Regex.Replace(page, @"[?&]t=[^&#]*|#.*$", ""); }
    void Rest(string pkg, bool window)
    {
        KeepEmpty(); string page, at; Pause old; resting.TryGetValue(pkg, out old); pages.TryGetValue(pkg, out page); where.TryGetValue(pkg, out at);
        resting[pkg] = new Pause { From = DateTime.UtcNow, Page = old != null ? old.Page : Same(page ?? ""), Where = at, Window = window }; Later(Quiet + 500, Look);
    }
    bool Resting(string pkg)
    {
        Pause p; if (!resting.TryGetValue(pkg, out p)) return false; if ((DateTime.UtcNow - p.From).TotalMilliseconds < Quiet || Clip(pkg) && open.Contains(pkg) || front != pkg) return true;      // das Video ist am PC noch offen, oder am Handy ist etwas anderes vorne
        Wake(pkg); return false;
    }
    void Wake(string pkg) { resting.Remove(pkg); dismissed.Remove(pkg); }
    // back: am Handy wieder nach vorne geholt; fresh: dieser Bildschirm wurde neu gestartet. Bloss entsperren ist keins von beiden
    void Reopened(string pkg, string screen, bool back, bool fresh)
    {
        Pause p; where[pkg] = screen; if (!resting.TryGetValue(pkg, out p) || !back && !(fresh && screen == p.Where)) return;
        if (p.Window && (DateTime.UtcNow - p.From).TotalSeconds < 5) return;      // App-Fenster geschlossen: Android raeumt die App noch auf, das ist keine Benutzung am Handy
        Wake(pkg); Tools.Log("Am Handy neu geoeffnet: " + pkg); Look();
    }
    void Turned(string pkg, string page)
    {
        Pause p; if (page == null || !resting.TryGetValue(pkg, out p) || p.Page == Same(page)) return;
        if (p.Page == "" && (DateTime.UtcNow - p.From).TotalSeconds < 10) p.Page = Same(page);      // die Adresse kommt etwas nach dem Klick
        else { Wake(pkg); Tools.Log("Andere Seite am Handy: " + pkg); }
    }
    // Zeilen aus dem Ereignisprotokoll: "[0,Aufgabe,Bildschirm]" (nach vorne geholt, 0: Handy), dann "[0,Paket/Klasse,Grund]"
    DateTime ahead;
    bool Shown(string line, out string pkg, out string screen, out bool back, out bool fresh)
    {
        pkg = screen = ""; back = fresh = false; Match m = Regex.Match(line, @"^\[\d+,\d+,(\d+)\]\s*$"); if (m.Success) { ahead = m.Groups[1].Value == "0" ? DateTime.UtcNow : DateTime.MinValue; return false; }
        m = Regex.Match(line, @"^\[\d+,([\w.]+)/([^,\]]+),([^\]]*)\]"); if (!m.Success) return false;
        pkg = m.Groups[1].Value; screen = m.Groups[2].Value; fresh = m.Groups[3].Value.StartsWith("realStartActivity", StringComparison.Ordinal); back = (DateTime.UtcNow - ahead).TotalSeconds < 1.5; ahead = DateTime.MinValue; return true;
    }
    void LookForPrograms()
    {
        lock (scan)
        {
            OwnSites(); Choices(); var ownApps = this.ownApps; var targets = this.targets; if ((DateTime.UtcNow - lookedAt).TotalMinutes < 10) return; lookedAt = DateTime.UtcNow;
            var found = new Dictionary<string, string>(); var web = new Dictionary<string, WebApp>(); var all = new Dictionary<string, PcApp>(); var names = new Dictionary<string, string>();
            try
            {
                Type t = Type.GetTypeFromProgID("Shell.Application"); object shell = Activator.CreateInstance(t), folder = t.InvokeMember("NameSpace", BindingFlags.InvokeMethod, null, shell, new object[] { "shell:AppsFolder" });
                foreach (object i in (System.Collections.IEnumerable)folder.GetType().InvokeMember("Items", BindingFlags.InvokeMethod, null, folder, null))
                {
                    string name = (string)i.GetType().InvokeMember("Name", BindingFlags.GetProperty, null, i, null), id = (string)i.GetType().InvokeMember("Path", BindingFlags.GetProperty, null, i, null);
                    if (Regex.IsMatch(id, @"^(Phonecast|https?:)|\.(txt|html?|chm|url|pdf|rtf)$", RegexOptions.IgnoreCase)) continue;      // nicht die eigenen Eintraege der Handy-Apps, keine Anleitungen
                    var a = new PcApp { Id = id, Name = name, Web = id.Contains("_crx_") }; all[id] = a; foreach (var p in targets) if (p.Value == id) found[p.Key] = id;
                    if (!a.Web)
                    {
                        if (found.ContainsValue(id) && !id.Contains("!")) { string exe = Property(i, "System.Link.TargetParsingPath"); if (exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && Property(i, "System.Link.Arguments") == "") names[id] = Path.GetFileNameWithoutExtension(exe); }
                        continue;
                    }
                    string args = Property(i, "System.Link.Arguments"), file = Property(i, "System.Link.TargetParsingPath"); Match app = Regex.Match(args, @"--app-id=([a-p]{32})(?=\s|$)");
                    if (app.Success && file != "") { a.WebId = app.Groups[1].Value; foreach (var w in ownApps) if (w.Value[0] == a.WebId) web[w.Key] = new WebApp { Id = id, File = file, Args = args.Trim() }; }
                }
                exes = names; pcApps = all; if (found.Count != installed.Count) Tools.Log("Windows-Programme: " + string.Join(", ", found.Values)); installed = found;
                if (web.Count != webApps.Count) Tools.Log("Web-Apps: " + string.Join(", ", web.Keys)); webApps = web;
            }
            catch (Exception ex) { Tools.Log("Windows-Programme: " + ex.Message); }
        }
    }
    static string Property(object item, string name) { return item.GetType().InvokeMember("ExtendedProperty", BindingFlags.InvokeMethod, null, item, new object[] { name }) as string ?? ""; }
    bool OnPc(string pkg) { return installed.ContainsKey(pkg) || webApps.ContainsKey(pkg); }
    // Womit ein Vorschlag oeffnet, die erste vorhandene Stufe gilt: Windows-Programm, Web-App, Webseite, App-Fenster
    enum Way { None, Program, WebApp, Site, Phone }
    Way RouteOf(string pkg, out string page)
    {
        Way c; if (Choices().TryGetValue(pkg, out c))
        {   // selbst gewaehlt; gibt es das gerade nicht (Web-App entfernt), gilt die Reihenfolge
            string p = PageOf(pkg), auto; page = p ?? ""; if (c == Way.Phone && Shows(pkg)) { page = ""; return c; } if (c == Way.Program && installed.ContainsKey(pkg)) return c;
            if (c == Way.Site && p != null) return p == "" || Film(pkg) && !pages.ContainsKey(pkg) ? Way.None : c; if (c == Way.WebApp && webApps.ContainsKey(pkg)) { Way w = Usual(pkg, false, out auto); page = auto; return w; }
        }
        return Usual(pkg, true, out page);
    }
    Way Usual(string pkg, bool programs, out string page)
    {
        string p = PageOf(pkg); page = p ?? ""; if (programs && installed.ContainsKey(pkg)) return Way.Program; if (p == "" || Film(pkg) && !pages.ContainsKey(pkg) && (p != null || webApps.ContainsKey(pkg))) return Way.None;
        if (webApps.ContainsKey(pkg))
        {   // ohne genaue Seite mit der eigenen Startseite; eine Seite ausserhalb ihrer Adressen zeigt die Web-App nicht
            if (!pages.ContainsKey(pkg)) { page = ""; return Way.WebApp; } string[] own; if (ownApps.TryGetValue(pkg, out own) && page.StartsWith(own[1], StringComparison.OrdinalIgnoreCase)) return Way.WebApp;
        }
        return p == null ? Way.Phone : Way.Site;
    }

    // Zuordnungen des Benutzers (Menue im Infobereich), je Zeile "Paket Wahl [an|aus] [Kennung der Windows-App]" in oeffnen-mit.txt; "automatisch" oder keine Zeile: die Reihenfolge gilt. an/aus: Vorschlagen ja oder nein, sonst gilt die Voreinstellung (Entries.Helper).
    // Die Kennung bleibt auch stehen, wenn gerade etwas anderes gewaehlt ist. Von Hand geaenderte Dateien gelten sofort
    static readonly string ChoiceFile = Path.Combine(Tools.Data, "oeffnen-mit.txt"); static readonly string[] Words = { "", "programm", "pwa", "website", "handy" };      // in der Reihenfolge von Way
    volatile Dictionary<string, Way> choices; volatile Dictionary<string, string> targets = new Dictionary<string, string>(); volatile Dictionary<string, bool> switches = new Dictionary<string, bool>(); DateTime choicesAt; volatile string[] history = new string[0]; volatile string front = "";      // front: App, die am Handy gerade vorne ist, leer bei Startbildschirm oder Bildschirm aus; history: zuletzt am Handy benutzte Apps, auch wenn es laenger still liegt
    public Func<string, AppInfo> Known = p => null; public Func<string, bool> Shows = p => true, Guarded = p => false;      // Guarded: die App verbietet Bildaufnahmen (erkannt in Pruefung.cs). Shows: das App-Fenster zeigt ein Bild (nicht geschuetzt)
    Dictionary<string, Way> Choices()
    {
        Import(); DateTime at = File.GetLastWriteTimeUtc(ChoiceFile); if (choices != null && at == choicesAt) return choices; var l = new Dictionary<string, Way>(); var t = new Dictionary<string, string>(); var w = new Dictionary<string, bool>();
        try
        {
            if (File.Exists(ChoiceFile)) foreach (string line in File.ReadAllLines(ChoiceFile))
            {
                Match m = Regex.Match(line, @"^\s*([\w.]+)\s+(automatisch|programm|pwa|website|handy|nie)(?:\s+(an|aus))?(?:\s+(\S.*?))?\s*$"); if (!m.Success) continue; string pkg = m.Groups[1].Value, word = m.Groups[2].Value;
                int i = Array.IndexOf(Words, word); if (i > 0) l[pkg] = (Way)i; if (word == "nie") w[pkg] = false; else if (m.Groups[3].Success) w[pkg] = m.Groups[3].Value == "an"; if (m.Groups[4].Success) t[pkg] = m.Groups[4].Value;
            }
            targets = t; switches = w; choicesAt = at; lookedAt = DateTime.MinValue;
        }
        catch (Exception ex) { Tools.Log("oeffnen-mit: " + ex.Message); if (choices != null) return choices; }
        return choices = l;
    }
    // Ausschlussliste frueherer Fassungen (nicht-vorschlagen.txt) einmal uebernehmen
    static readonly string OldFile = Path.Combine(Tools.Data, "nicht-vorschlagen.txt");
    static void Import()
    {
        try
        {
            if (!File.Exists(OldFile)) return; var lines = (File.Exists(ChoiceFile) ? File.ReadAllLines(ChoiceFile) : new string[0]).ToList();
            foreach (string p in File.ReadAllLines(OldFile).Select(x => x.Trim())) if (Regex.IsMatch(p, @"^[\w.]+$") && !lines.Any(x => x.StartsWith(p + " ", StringComparison.Ordinal))) lines.Add(p + " automatisch aus");
            File.WriteAllLines(ChoiceFile, lines.ToArray()); File.Delete(OldFile);
        }
        catch (Exception ex) { Tools.Log("nicht-vorschlagen: " + ex.Message); }
    }
    // Soll die App ueberhaupt vorgeschlagen werden? Der Schalter des Benutzers, sonst die Voreinstellung
    public bool Wanted(AppInfo a) { bool on; Choices(); return switches.TryGetValue(a.Package, out on) ? on : !Entries.Helper(a); }
    void Switch(string pkg, bool on) { Choices(); var w = new Dictionary<string, bool>(switches); w[pkg] = on; switches = w; Tools.Log("Vorschlagen: " + pkg + (on ? " an" : " aus")); Store(); }
    void Choose(string pkg, Way? way) { Choose(pkg, way, null); }
    void Choose(string pkg, Way? way, string target)
    {
        var l = new Dictionary<string, Way>(Choices()); var t = new Dictionary<string, string>(targets); if (way == null) l.Remove(pkg); else l[pkg] = way.Value; if (target != null) t[pkg] = target;
        choices = l; targets = t; Tools.Log("Oeffnen mit: " + pkg + " " + (way == null ? "automatisch" : Words[(int)way.Value])); Store();
    }
    void Store()
    {
        var l = choices; var t = targets; var s = switches;
        try
        {
            string id; Way w; bool on; File.WriteAllLines(ChoiceFile, l.Keys.Union(t.Keys).Union(s.Keys).OrderBy(p => p, StringComparer.Ordinal).Select(p => p + " " + (l.TryGetValue(p, out w) ? Words[(int)w] : "automatisch") + (s.TryGetValue(p, out on) ? on ? " an" : " aus" : "") + (t.TryGetValue(p, out id) ? " " + id : "")).ToArray());
            choicesAt = File.GetLastWriteTimeUtc(ChoiceFile);
        }
        catch (Exception ex) { Tools.Log("oeffnen-mit: " + ex.Message); }
        Apply(); Look();
    }
    // Im Auswahlfenster gewaehlt: eine Windows-App (oder Web-App) ...
    void Assign(string pkg, PcApp a)
    {
        string[] own; if (a.WebId != null && ownApps.TryGetValue(pkg, out own) && own[0] == a.WebId && webApps.ContainsKey(pkg)) { Enable(pkg); Choose(pkg, Way.WebApp); return; }      // schon mit Adresse hinterlegt: oeffnet auch die genaue Seite
        var now = new Dictionary<string, string>(installed); now[pkg] = a.Id; installed = now; Enable(pkg); lookedAt = DateTime.MinValue; Choose(pkg, Way.Program, a.Id);
        ThreadPool.QueueUserWorkItem(delegate { LookForPrograms(); });
    }
    // ... oder eine Webseite. Uebrige Zeilen der Datei bleiben, wie sie sind
    void Assign(string pkg, string url)
    {
        try
        {
            var lines = (File.Exists(SiteFile) ? File.ReadAllLines(SiteFile) : new string[0]).Where(x => !Regex.IsMatch(x, @"^\s*" + Regex.Escape(pkg) + @"\s")).ToList(); lines.Add(pkg + " " + url);
            File.WriteAllLines(SiteFile, lines.ToArray());
        }
        catch (Exception ex) { Tools.Log("webseiten: " + ex.Message); return; }
        sitesAt = DateTime.MinValue; OwnSites(); Enable(pkg); if (webApps.ContainsKey(pkg)) webApps = webApps.Where(p => p.Key != pkg).ToDictionary(p => p.Key, p => p.Value); Choose(pkg, Way.Site);
    }
    void Enable(string pkg) { AppInfo a = Known(pkg); if (a != null && !Wanted(a)) Switch(pkg, true); }      // wer etwas zuordnet, will den Vorschlag auch sehen
    void Pick(string pkg, string name)
    {
        string now; WebApp web; if (webApps.TryGetValue(pkg, out web)) now = web.Id; else installed.TryGetValue(pkg, out now);
        var w = new Picker(name, pcApps.Values.ToList(), now) { Picked = a => Assign(pkg, a), Site = u => Assign(pkg, u) }; w.Show(); w.Activate();
        ThreadPool.QueueUserWorkItem(delegate { lookedAt = DateTime.MinValue; LookForPrograms(); ui.BeginInvoke((Action)delegate { w.Fill(pcApps.Values.ToList()); }); });      // gerade erst installiert? Dann steht es gleich mit in der Liste
    }
    string NameOf(string pkg, Way w)
    {
        string id = null, site; WebApp web; PcApp a; if (w == Way.Program) installed.TryGetValue(pkg, out id); else if (w == Way.WebApp && webApps.TryGetValue(pkg, out web)) id = web.Id;
        if (id != null && pcApps.TryGetValue(id, out a)) return a.Name.Replace("&", "&&") + (a.Web ? " (Web-App)" : " (Windows-App)");
        if (w == Way.Site) return OwnSites().TryGetValue(pkg, out site) ? "Website: " + Regex.Replace(new Uri(site).Host, @"^www\.", "") : "Website";
        return w == Way.Program ? "Windows-App" : w == Way.WebApp ? "Web-App" : Lang.T("Handy-App im Fenster", "Phone app in a window");
    }
    List<Way> Ways(string pkg)
    {
        var l = new List<Way>(); if (installed.ContainsKey(pkg)) l.Add(Way.Program); if (webApps.ContainsKey(pkg)) l.Add(Way.WebApp); if (PageOf(pkg) != null) l.Add(Way.Site); if (Shows(pkg)) l.Add(Way.Phone); return l;
    }
    // Untermenue vor jedem Oeffnen neu fuellen, nach Namen: die zehn zuletzt benutzten Apps und alle mit eigener Einstellung. Ausgeschaltete stehen in einem eigenen Unterpunkt
    public void Fill(MenuItem menu)
    {
        menu.MenuItems.Clear(); menu.Enabled = on; Choices(); var off = new MenuItem(Lang.T("Nicht vorgeschlagen", "Not suggested")); var mine = history.Where(p => Known(p) != null).Take(10).Concat(choices.Keys).Concat(targets.Keys).Concat(switches.Keys).Concat(OwnSites().Keys).Distinct();
        foreach (AppInfo a in mine.Select(p => Known(p)).Where(a => a != null).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)) (Wanted(a) && Ways(a.Package).Count > 0 ? menu : off).MenuItems.Add(Item(a));
        if (off.MenuItems.Count > 0) { if (menu.MenuItems.Count > 0) menu.MenuItems.Add("-"); menu.MenuItems.Add(off); }
        if (menu.MenuItems.Count == 0) menu.MenuItems.Add(new MenuItem(Lang.T("Noch keine App am Handy benutzt", "No app used on the phone yet")) { Enabled = false });
    }
    // Oben der Schalter, darunter nur, was es fuer die App gibt; alles andere ueber das Auswahlfenster
    MenuItem Item(AppInfo a)
    {
        string pkg = a.Package, page; Way picked; List<Way> ways = Ways(pkg); bool own = Choices().TryGetValue(pkg, out picked) && ways.Contains(picked), wanted = Wanted(a); Way usual = Usual(pkg, true, out page);
        var sub = new MenuItem(a.Name.Replace("&", "&&"));
        if (ways.Count == 0) sub.MenuItems.Add(new MenuItem(Guarded(pkg) ? Lang.T("Geschützt: zeigt am PC kein Bild", "Protected: cannot be shown on the PC") : Lang.T("Wird noch geprüft", "Not checked yet")) { Enabled = false });
        else
        {
            sub.MenuItems.Add(new MenuItem(Lang.T("Vorschlagen", "Suggest"), delegate { Switch(pkg, !wanted); }) { Checked = wanted }); sub.MenuItems.Add("-");
            Action<string, Way?, bool> add = delegate (string text, Way? w, bool set) { sub.MenuItems.Add(new MenuItem(text, delegate { Choose(pkg, w); }) { RadioCheck = true, Checked = set, Enabled = wanted }); };
            add(Lang.T("Automatisch", "Automatic") + (usual == Way.None || usual == Way.Phone && !Shows(pkg) ? "" : ": " + NameOf(pkg, usual)), null, !own); foreach (Way w in ways) add(NameOf(pkg, w), w, own && picked == w);
        }
        sub.MenuItems.Add("-"); sub.MenuItems.Add(new MenuItem(Lang.T("Andere App oder Website…", "Other app or website…"), delegate { Pick(pkg, a.Name); })); return sub;
    }
    // Am PC schon offen: kein Vorschlag, ausser er soll ausdruecklich etwas anderes oeffnen
    bool OpenHere(string pkg) { Way w; return open.Contains(pkg) && !Clip(pkg) && !(Choices().TryGetValue(pkg, out w) && (w == Way.Phone || w == Way.Site)); }
    // Adresse fuer den Browser; null: App-Fenster, "": gar kein Vorschlag
    string PageOf(string pkg) { string p; return pages.TryGetValue(pkg, out p) ? p : Browser(pkg) ? "" : OwnSites().TryGetValue(pkg, out p) ? p : null; }
    // Eigene Webseiten, je Zeile "Paket Adresse" in webseiten.txt: auch fuer Apps, die am PC kein Bild zeigen duerfen (Banken). Dahinter wahlweise die Kennung der Web-App aus Chrome; sie zeigt dann alle Seiten im Ordner dieser Adresse
    static readonly string SiteFile = Path.Combine(Tools.Data, "webseiten.txt"); Dictionary<string, string> sites = new Dictionary<string, string>(); volatile Dictionary<string, string[]> ownApps = new Dictionary<string, string[]>(); DateTime sitesAt;
    Dictionary<string, string> OwnSites()
    {
        try
        {
            DateTime at = File.GetLastWriteTimeUtc(SiteFile); if (at == sitesAt) return sites; var l = new Dictionary<string, string>(); var apps = new Dictionary<string, string[]>();
            if (File.Exists(SiteFile)) foreach (string line in File.ReadAllLines(SiteFile)) { Match m = Regex.Match(line, @"^\s*([\w.]+)\s+(https://\S+)(?:\s+([a-p]{32}))?\s*$"); Uri u; if (!m.Success || !Uri.TryCreate(m.Groups[2].Value, UriKind.Absolute, out u)) continue; l[m.Groups[1].Value] = u.AbsoluteUri; if (m.Groups[3].Success) apps[m.Groups[1].Value] = new[] { m.Groups[3].Value, Regex.Replace(u.GetLeftPart(UriPartial.Path), "[^/]*$", "") }; }
            ownApps = apps; sites = l; sitesAt = at; lookedAt = DateTime.MinValue;
        }
        catch (Exception ex) { Tools.Log("webseiten: " + ex.Message); }
        return sites;
    }
    // Oeffnet der Vorschlag etwas anderes als das App-Fenster? Dann darf die App auch geschuetzt sein
    public bool Elsewhere(string pkg) { string page; Way w = RouteOf(pkg, out page); return w != Way.Phone && w != Way.None; }

    public Suggestions()
    {
        on = true; try { if (File.Exists(Setting)) on = File.ReadAllText(Setting).Trim() != "0"; } catch { }
        watch.Tick += delegate { LookForOpen(); }; watch.Start();
        gone.Tick += delegate { gone.Stop(); recent.Clear(); pages.Clear(); Apply(); };      // ein kurzer Aussetzer im WLAN laesst die Knoepfe stehen
    }
    public void Start() { new Thread(Loop) { IsBackground = true }.Start(); }
    public bool On
    {
        get { return on; }
        set { on = value; try { File.WriteAllText(Setting, on ? "1" : "0"); } catch (Exception ex) { Tools.Log("Vorschlaege: " + ex.Message); } if (!on) StopEvents(); Apply(); Look(); }
    }
    public void Phone(Device d)
    {
        if (d == device) return; device = d; StopEvents();
        if (d == null) { gone.Stop(); gone.Start(); } else { gone.Stop(); Look(); }
    }
    public void Look() { kick.Set(); }
    public void Quit() { ended = true; watch.Stop(); StopEvents(); foreach (SuggestionTab t in tabs) t.Remove(); tabs.Clear(); }
    public void Closed(string package) { Rest(package, true); Apply(); }      // App-Fenster am PC geschlossen
    public void Later(int ms, Action a) { var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; t.Tick += delegate { t.Stop(); if (!ended) a(); }; t.Start(); }

    // Knoepfe an die Liste angleichen; was bleibt, behaelt seinen Platz
    public void Apply()
    {
        if (ended) return; var want = new List<AppInfo>(); int room = Max - Windows();
        if (on) foreach (Used u in recent)
        {
            long not; AppInfo a; string page;
            if (want.Count >= room) break; if (Casting(u.Package) || OpenHere(u.Package) || Resting(u.Package) || dismissed.TryGetValue(u.Package, out not) && not == u.At) continue;
            if ((a = Find(u.Package)) == null || RouteOf(u.Package, out page) == Way.None || Entries.Pinned(a)) continue; want.Add(a);
        }
        foreach (SuggestionTab t in tabs.Where(t => !want.Any(a => a.Package == t.App.Package)).ToArray()) Drop(t);
        foreach (AppInfo a in Enumerable.Reverse(want)) if (!tabs.Any(t => t.App.Package == a.Package)) try { Add(a); } catch (Exception ex) { Tools.Log("Vorschlag " + a.Package + ": " + ex.Message); }
    }
    void Drop(SuggestionTab t) { tabs.Remove(t); t.Remove(); Tools.Log("Vorschlag weg: " + t.App.Package); }
    // Nach einem Klick rueckt nichts Aelteres nach: was gerade nicht zu sehen ist, kommt erst nach neuer Benutzung am Handy wieder
    void KeepEmpty() { foreach (Used u in recent) if (!tabs.Any(t => t.App.Package == u.Package)) dismissed[u.Package] = u.At; }
    void Add(AppInfo a)
    {
        var t = new SuggestionTab(a); tabs.Add(t); Tools.Log("Vorschlag: " + a.Package);
        // nie mitten in der Nachricht das Fenster zerstoeren, zu dem sie gehoert: alles Weitere danach
        t.Clicked = delegate { ui.BeginInvoke((Action)delegate { if (!tabs.Contains(t)) return; KeepEmpty(); string page; Way way = RouteOf(a.Package, out page); if (way == Way.Phone) Open(a.Package); else if (way != Way.None) Browse(a.Package, page, way); }); };
        t.Dismissed = delegate { ui.BeginInvoke((Action)delegate { Used u = recent.FirstOrDefault(x => x.Package == a.Package); KeepEmpty(); if (u != null) dismissed[a.Package] = u.At; Apply(); }); };
        t.Lost = delegate { ui.BeginInvoke((Action)delegate { if (!tabs.Contains(t)) return; Drop(t); Later(1500, Apply); }); };
    }

    // Nachgesehen wird nur, wenn das Handy einen App-Wechsel meldet, hoechstens einmal pro Sekunde; zur Sicherheit zusaetzlich jede Minute
    void Loop()
    {
        int wait = 60000;
        while (!ended)
        {
            try
            {
                kick.WaitOne(wait); wait = 60000; Device d = device; if (ended || !on || d == null) continue;
                Process p = events; if (p == null || p.HasExited) Follow(d);
                string list = ""; ui.Invoke((Action)delegate { list = string.Join(",", Candidates().OrderBy(x => x, StringComparer.Ordinal)); }); p = pager;
                if (list != "" && (p == null || p.HasExited || list != asking)) Pages(d, list);
                if (Paused()) continue; LookForPrograms(); Thread.Sleep(400); kick.Reset();      // ein Wechsel meldet sich mehrfach
                int idle; List<Used> l = Ask(d, out idle); if (l != null && idle < Idle) wait = Math.Min(wait, Idle - idle + 500);      // nach 3 Minuten Ruhe gleich ausblenden
                if (l != null) ui.BeginInvoke((Action)delegate { if (d != device) return; recent = l; if (l.Any(u => OnPc(u.Package))) Seen(OpenPrograms(installed, webApps)); Apply(); });
                Thread.Sleep(600);
            }
            catch (Exception ex) { Tools.Log("Vorschlaege: " + ex.Message); Thread.Sleep(5000); }
        }
    }
    void StopEvents() { foreach (Process p in new[] { events, pager }) if (p != null) try { p.Kill(); } catch { } events = pager = null; }
    // Hilfsprogramm am Handy, das die Webadresse der vorderen App nennt. Es endet von selbst, sobald adb hier endet.
    void Pages(Device d, string list)
    {
        Process old = pager; pager = null; if (old != null) try { old.Kill(); } catch { } asking = list; string dex = "/data/local/tmp/phonecast-seite.dex";
        Tools.Adb("-s " + d.Target + " push \"" + Path.Combine(Path.GetDirectoryName(Tools.Dir), "seite.dex") + "\" " + dex, 8000);
        var i = Tools.Psi("adb.exe", "-s " + d.Target + " shell \"CLASSPATH=" + dex + " exec app_process / Seite " + list + "\""); i.RedirectStandardInput = true;
        var p = new Process { StartInfo = i };
        p.OutputDataReceived += delegate (object o, DataReceivedEventArgs e)
        {
            Match m = e.Data == null ? Match.Empty : Regex.Match(e.Data, @"^@([\w.]+) (\S+)$"); if (!m.Success) return; string pkg = m.Groups[1].Value, page = Useful(Browser(pkg), m.Groups[2].Value);
            ui.BeginInvoke((Action)delegate { if (d != device) return; bool had = pages.ContainsKey(pkg); if (page == null) pages.Remove(pkg); else pages[pkg] = page; Turned(pkg, page); if (had != (page != null)) Tools.Log("Webadresse " + (had ? "weg: " : "da: ") + pkg); Apply(); });
        };
        p.ErrorDataReceived += delegate { }; p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine(); pager = p; if (ended || !on || d != device) StopEvents();
    }
    // Nur echte Webseiten; bei YouTube nur Videos, ausser im Browser nicht bloss die Startseite des Anbieters
    static string Useful(bool browser, string page)
    {
        Uri u; if (!Uri.TryCreate(page, UriKind.Absolute, out u) || u.Scheme != "https" && u.Scheme != "http" || u.Host == "") return null; if (browser) return u.AbsoluteUri;
        if (Regex.IsMatch(u.Host, @"(^|\.)youtube\.com$")) return Regex.IsMatch(u.AbsolutePath, "^/(watch|shorts/|live/)") ? u.AbsoluteUri : null;
        return u.AbsolutePath.Trim('/') == "" ? null : u.AbsoluteUri;
    }
    [ComImport, Guid("2e941141-7f97-4756-ba1d-9decde894a3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IActivator { [PreserveSig] int ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string id, [MarshalAs(UnmanagedType.LPWStr)] string args, int options, out int pid); }
    [ComImport, Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")] class ActivatorClass { }
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, int flags, IntPtr extra);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    static void Launch(string page, string program)
    {
        Match song = Regex.Match(page, @"^https://open\.spotify\.com/(?:intl-\w+/)?(track|album|playlist|artist|episode|show)/(\w+)"); int pid = 0;
        if (program.Contains("!")) try { if (((IActivator)new ActivatorClass()).ActivateApplication(program, null, 0, out pid) != 0) pid = 0; } catch (Exception ex) { Tools.Log("Windows-Programm: " + ex.Message); }
        if (pid == 0) Process.Start("explorer.exe", "\"shell:AppsFolder\\" + program + "\"");      // klassisch installierte Programme
        else
        {
            AllowSetForegroundWindow(pid); string name = null; try { using (Process p = Process.GetProcessById(pid)) name = p.ProcessName; } catch (ArgumentException) { }
            for (int i = 0; i < 20 && name != null; i++)      // laeuft es schon, holt es sein Fenster nicht immer selbst nach vorne
            {
                Thread.Sleep(150); IntPtr w = IntPtr.Zero; int front, owner = 0; foreach (Process p in Process.GetProcessesByName(name)) using (p) if (w == IntPtr.Zero && (w = p.MainWindowHandle) != IntPtr.Zero) owner = p.Id;      // WhatsApp reicht an seinen ersten Prozess weiter
                if (w == IntPtr.Zero) continue; GetWindowThreadProcessId(GetForegroundWindow(), out front); if (front == owner) break;
                if (i >= 3) { if (IsIconic(w)) ShowWindow(w, 9); keybd_event(0xE8, 0, 0, IntPtr.Zero); keybd_event(0xE8, 0, 2, IntPtr.Zero); if (!SetForegroundWindow(w)) Tools.Log("Windows-Programm bleibt im Hintergrund"); break; }      // eine unbelegte Taste gibt Phonecast das Recht dazu
            }
        }
        if (song.Success && program.IndexOf("spotify", StringComparison.OrdinalIgnoreCase) >= 0) Process.Start(new ProcessStartInfo("spotify:" + song.Groups[1].Value + ":" + song.Groups[2].Value) { UseShellExecute = true });
    }
    // Seite im Browser des PCs oder in der Web-App oeffnen, oder das Windows-Programm (Spotify gleich beim gezeigten Titel, falls bekannt); am Handy bleibt die App offen wie bei Handoff, nur ein Video haelt an.
    void Browse(string pkg, string page, Way way)
    {
        string program = null; WebApp app = null; if (way == Way.Program) installed.TryGetValue(pkg, out program); else if (way == Way.WebApp) webApps.TryGetValue(pkg, out app);
        Device d = device; bool film = Film(pkg); Tools.Log((program != null ? "Vorschlag als Windows-Programm: " : app != null ? "Vorschlag als Web-App: " : "Vorschlag im Browser: ") + pkg); resting.Remove(pkg); Rest(pkg, false); Apply();
        ThreadPool.QueueUserWorkItem(delegate
        {
            try
            {
                string url = page; if (program != null) Launch(page, program);      // sofort: das Recht, ein Fenster nach vorne zu holen, gilt nur kurz nach dem Klick
                if (d != null && film)
                {
                    string at = "-s " + d.Target + " shell \"";
                    string r = Tools.Adb(at + "cat /proc/uptime; dumpsys media_session | grep -A25 'package=" + pkg + "' | grep -m1 'state=PlaybackState'\"", 3000);
                    Match m = Regex.Match(r, @"^(\d+)\.\d+ [\s\S]*?PlaybackState \{state=(\w+)[^\n]*?position=(\d+),[^\n]*?speed=([\d.]+), updated=(\d+)"); bool plays = m.Success && m.Groups[2].Value.StartsWith("PLAYING");
                    if (m.Success && page.Contains("youtube.com/watch?"))
                    {
                        double s = double.Parse(m.Groups[3].Value) / 1000; if (plays) s += Math.Max(0, double.Parse(m.Groups[1].Value) - double.Parse(m.Groups[5].Value) / 1000) * double.Parse(m.Groups[4].Value, System.Globalization.CultureInfo.InvariantCulture);
                        if (s >= 3) url = Regex.Replace(page, @"&t=[^&]*", "") + "&t=" + (int)s + "s";
                    }
                    if (plays) Tools.Adb(at + "cmd media_session dispatch pause\"", 4000);
                }
                if (app != null) Process.Start(new ProcessStartInfo(app.File, app.Args + (url == "" ? "" : " \"--app-launch-url-for-shortcuts-menu-item=" + url.Replace("\"", "%22").Replace("\\", "%5C") + "\"")) { UseShellExecute = false });
                else if (program == null) Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception ex) { Tools.Log("Browser: " + ex.GetType().Name); }
            ui.BeginInvoke((Action)delegate { Later(1500, Look); });
        });
    }
    void Follow(Device d)
    {
        var p = new Process { StartInfo = Tools.Psi("adb.exe", "-s " + d.Target + " logcat -b events -v raw -T 1 wm_task_to_front:I wm_task_removed:I wm_set_resumed_activity:I *:S") };
        p.OutputDataReceived += delegate (object o, DataReceivedEventArgs e) { if (e.Data == null) return; kick.Set(); if (Moved != null) Moved(); string pkg, screen; bool back, fresh; if (Shown(e.Data, out pkg, out screen, out back, out fresh)) ui.BeginInvoke((Action)delegate { Reopened(pkg, screen, back, fresh); }); }; p.ErrorDataReceived += delegate { };
        p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine(); events = p; if (ended || !on || d != device) StopEvents();
    }
    // App auf dem Handy-Bildschirm selbst (Display 0), gefunden ueber die Nummer der Aufgabe: Gemini etwa laeuft in der Google-App
    static string Front(string r)
    {
        if (!r.Contains("mWakefulness=Awake")) return ""; Match now = Regex.Match(r, @"(?m)^Display #0 [^\n]*\n(?:(?!Display #)[^\n]*\n)*?\s*m?ResumedActivity: ActivityRecord\{[^}\n]* t(\d+)\b"); if (!now.Success) return "";
        Match m = Regex.Match(r, @"\bid=" + now.Groups[1].Value + @" userId=0 [^\n]*\n[^\n]*baseIntent=[^\n]*?\bcmp=([\w.]+)/"); return m.Success ? m.Groups[1].Value : "";
    }
    // Die Liste "Zuletzt verwendet" des Handys. hasTask: noch offen, nicht nur gemerkt. Ohne vollstaendige Antwort null.
    // idle: ms seit der letzten Beruehrung oder Taste am Handy selbst (Gruppe 0; die Fenster am PC haben eigene Gruppen). Danach ist die Liste leer.
    List<Used> Ask(Device d, out int idle)
    {
        idle = 0;
        string r = Tools.Adb("-s " + d.Target + " shell \"dumpsys activity recents | grep -E 'hasTask=|baseIntent=|isExcluded='; dumpsys activity activities | grep -E '^Display #|ResumedActivity: '; dumpsys power | grep -E 'mWakefulness=[A-Z]|groupId: |lastUserActivityTime=|excludingAttention'; echo @@E\"", 5000); if (!r.Contains("@@E")) return null;
        var l = new List<Used>(); Match touch = Regex.Match(r, @"(?m)^\s*groupId: 0\s+lastUserActivityTime=(\d+) \((\d+) ms ago\)"), real = Regex.Match(r, @"\(excludingAttention\)=(\d+)"); long ms, at, seen;
        if (touch.Success)
        {
            // Displayaufmerksamkeit: kurz bevor der Bildschirm ausginge, zaehlt Android auch blosses Hinsehen als Benutzung. Hier gilt nur die letzte echte Eingabe
            if (long.TryParse(touch.Groups[2].Value, out ms) && long.TryParse(touch.Groups[1].Value, out at) && long.TryParse(real.Groups[1].Value, out seen) && seen > 0) ms = Math.Max(ms, at + ms - seen);
            idle = ms > 0 && ms < Idle ? (int)ms : ms == 0 ? 0 : Idle;
        }
        else if (!r.Contains("mWakefulness=Awake")) idle = Idle;      // aeltere Android-Fassungen: solange der Bildschirm an ist
        foreach (Match m in Regex.Matches(r, @"userId=0 hasTask=true lastActiveTime=(\d+)[^\n]*\n[^\n]*baseIntent=[^\n]*?\bcmp=([\w.]+)/[^\n]*\n[^\n]*isExcluded=false activityType=standard\b"))
            l.Add(new Used { At = long.Parse(m.Groups[1].Value), Package = m.Groups[2].Value });
        if (++asked % 50 == 0) Tools.Log("Vorschlaege: " + asked + " Abfragen");
        l = l.OrderByDescending(u => u.At).GroupBy(u => u.Package).Select(g => g.First()).ToList(); history = l.Select(u => u.Package).ToArray(); front = Front(r); return idle >= Idle ? new List<Used>() : l;
    }
}
