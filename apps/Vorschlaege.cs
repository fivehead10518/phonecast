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
    const int Max = 3, Idle = 180000;      // hoechstens so viele, offene App-Fenster mitgezaehlt; so lange (ms) nach der letzten Benutzung des Handys
    sealed class Used { public string Package; public long At; }
    static readonly string Setting = Path.Combine(Tools.Data, "vorschlaege.txt");
    readonly Dispatcher ui = Dispatcher.CurrentDispatcher; readonly AutoResetEvent kick = new AutoResetEvent(false);
    readonly List<SuggestionTab> tabs = new List<SuggestionTab>(); readonly Dictionary<string, long> dismissed = new Dictionary<string, long>(); readonly Dictionary<string, DateTime> closed = new Dictionary<string, DateTime>();
    readonly DispatcherTimer gone = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
    List<Used> recent = new List<Used>(); volatile Device device; volatile bool on, ended; volatile Process events; int asked;
    public Func<string, AppInfo> Find; public Func<string, bool> Casting; public Func<int> Windows; public Func<bool> Paused; public Action<string> Open; public Action Moved; public Func<List<string>> Candidates;
    // Webseite je App, so wie sie am Handy zuletzt offen war (Seite.java); nur im Arbeitsspeicher, nie im Protokoll
    readonly Dictionary<string, string> pages = new Dictionary<string, string>(); volatile Process pager; volatile string asking = "";
    // Am PC im Browser besser aufgehoben, nie ein App-Fenster: die Seite, die am Handy offen ist, sonst die Startseite des Dienstes.
    // Leer: ohne genaue Adresse kein Vorschlag (eine Startseite hilft da nicht weiter)
    static readonly Dictionary<string, string> Web = new Dictionary<string, string>
    {
        { "com.android.chrome", "" }, { "com.google.android.youtube", "" }, { "com.google.android.googlequicksearchbox", "" }, { "com.spotify.music", "" },
        { "com.google.android.apps.bard", "https://gemini.google.com/app" }, { "com.google.android.apps.labs.language.tailwind", "https://notebooklm.google.com/" }, { "com.anthropic.claude", "https://claude.ai/" },
        { "com.google.android.apps.docs", "https://drive.google.com/" }, { "com.google.android.apps.docs.editors.docs", "https://docs.google.com/document/" }, { "com.google.android.apps.docs.editors.sheets", "https://docs.google.com/spreadsheets/" }, { "com.google.android.apps.docs.editors.slides", "https://docs.google.com/presentation/" },
        { "com.google.android.gm", "https://mail.google.com/" }, { "com.google.android.calendar", "https://calendar.google.com/" }, { "com.google.android.keep", "https://keep.google.com/" }, { "com.google.android.apps.photos", "https://photos.google.com/" },
        { "com.google.android.apps.translate", "https://translate.google.com/" },
        { "com.strava", "https://www.strava.com/dashboard" }, { "de.komoot.android", "https://www.komoot.com/" }, { "icu.intervals.app", "https://intervals.icu/" }, { "com.chess", "https://www.chess.com/home" }
    };
    // Gibt es am PC als eigenes Programm: ist es installiert (Name im Startmenue), oeffnet der Vorschlag dieses statt Browser oder App-Fenster
    static readonly Dictionary<string, string> Programs = new Dictionary<string, string> { { "com.anthropic.claude", "Claude" }, { "com.spotify.music", "Spotify" }, { "com.whatsapp", "WhatsApp" } };
    volatile Dictionary<string, string> installed = new Dictionary<string, string>(); DateTime lookedAt;      // Paket -> Kennung des Windows-Programms
    // Davon schon mit einem Fenster in der Taskleiste: dann waere der Vorschlag doppelt. Nur im Infobereich laufende Programme zaehlen nicht als offen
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
    static HashSet<string> OpenPrograms(Dictionary<string, string> installed)
    {
        var pids = new HashSet<int>(); var found = new HashSet<string>(); if (installed.Count == 0) return found;
        EnumWindows(delegate (IntPtr h, IntPtr l)
        {
            int hidden, pid; if (!IsWindowVisible(h) || GetWindow(h, 4) != IntPtr.Zero || (GetWindowLong(h, -20) & 0x80) != 0 || DwmGetWindowAttribute(h, 14, out hidden, 4) == 0 && hidden != 0) return true;
            GetWindowThreadProcessId(h, out pid); pids.Add(pid); return true;
        }, IntPtr.Zero);
        foreach (int pid in pids)
        {
            string id = "", name = ""; IntPtr p = OpenProcess(0x1000, false, pid);
            if (p != IntPtr.Zero) try { int n = 300; var b = new System.Text.StringBuilder(n); if (GetApplicationUserModelId(p, ref n, b) == 0) id = b.ToString(); } finally { CloseHandle(p); }
            if (id == "") try { using (Process q = Process.GetProcessById(pid)) name = q.ProcessName; } catch (ArgumentException) { } catch (InvalidOperationException) { }      // klassisch installiert: am Namen
            foreach (var i in installed) if (id == i.Value || id == "" && !i.Value.Contains("!") && string.Equals(name, Programs[i.Key], StringComparison.OrdinalIgnoreCase)) found.Add(i.Key);
        }
        return found;
    }
    void LookForOpen()
    {
        if (!on || !recent.Any(u => installed.ContainsKey(u.Package))) return; HashSet<string> now = OpenPrograms(installed); if (now.SetEquals(open)) return;
        if (tabs.Any(t => now.Contains(t.App.Package))) KeepEmpty(); open = now; Apply();
    }
    void LookForPrograms()
    {
        if ((DateTime.UtcNow - lookedAt).TotalMinutes < 10) return; lookedAt = DateTime.UtcNow; var found = new Dictionary<string, string>();
        try
        {
            Type t = Type.GetTypeFromProgID("Shell.Application"); object shell = Activator.CreateInstance(t), folder = t.InvokeMember("NameSpace", BindingFlags.InvokeMethod, null, shell, new object[] { "shell:AppsFolder" });
            foreach (object i in (System.Collections.IEnumerable)folder.GetType().InvokeMember("Items", BindingFlags.InvokeMethod, null, folder, null))
            {
                string name = (string)i.GetType().InvokeMember("Name", BindingFlags.GetProperty, null, i, null), id = (string)i.GetType().InvokeMember("Path", BindingFlags.GetProperty, null, i, null);
                if (!id.StartsWith("Phonecast", StringComparison.OrdinalIgnoreCase) && !id.StartsWith("http", StringComparison.OrdinalIgnoreCase)) foreach (var p in Programs) if (p.Value == name) found[p.Key] = id;      // nicht die eigenen Eintraege der Handy-Apps
            }
            if (found.Count != installed.Count) Tools.Log("Windows-Programme: " + string.Join(", ", found.Values)); installed = found;
        }
        catch (Exception ex) { Tools.Log("Windows-Programme: " + ex.Message); }
    }
    // Adresse fuer den Browser; null: App-Fenster, "": gar kein Vorschlag
    string PageOf(string pkg) { string p; return pages.TryGetValue(pkg, out p) || Web.TryGetValue(pkg, out p) ? p : null; }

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
    // Fenster am PC geschlossen: Android fuehrt die App noch kurz, das ist keine Benutzung am Handy
    public void Closed(string package) { closed[package] = DateTime.UtcNow; Later(5500, Look); Apply(); }
    public void Later(int ms, Action a) { var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; t.Tick += delegate { t.Stop(); if (!ended) a(); }; t.Start(); }

    // Knoepfe an die Liste angleichen; was bleibt, behaelt seinen Platz
    public void Apply()
    {
        if (ended) return; var want = new List<AppInfo>(); int room = Max - Windows();
        if (on) foreach (Used u in recent)
        {
            long not; DateTime shut; AppInfo a;
            if (want.Count >= room) break; if (Casting(u.Package) || open.Contains(u.Package) || dismissed.TryGetValue(u.Package, out not) && not == u.At) continue;
            if (closed.TryGetValue(u.Package, out shut) && (DateTime.UtcNow - shut).TotalSeconds < 5) continue;
            if ((a = Find(u.Package)) == null || PageOf(u.Package) == "" && !installed.ContainsKey(u.Package) || Entries.Pinned(a)) continue; want.Add(a);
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
        t.Clicked = delegate { ui.BeginInvoke((Action)delegate { if (!tabs.Contains(t)) return; KeepEmpty(); string page = PageOf(a.Package), program; if (installed.TryGetValue(a.Package, out program)) Browse(a.Package, page ?? "", program); else if (page == null) Open(a.Package); else if (page != "") Browse(a.Package, page, null); }); };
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
                if (l != null) ui.BeginInvoke((Action)delegate { if (d != device) return; recent = l; if (l.Any(u => installed.ContainsKey(u.Package))) open = OpenPrograms(installed); foreach (Used u in l) { DateTime when; if (handed.TryGetValue(u.Package, out when) && (DateTime.UtcNow - when).TotalSeconds < 8) dismissed[u.Package] = u.At; } Apply(); });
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
            Match m = e.Data == null ? Match.Empty : Regex.Match(e.Data, @"^@([\w.]+) (\S+)$"); if (!m.Success) return; string pkg = m.Groups[1].Value, page = Useful(pkg, m.Groups[2].Value);
            ui.BeginInvoke((Action)delegate { if (d != device) return; bool had = pages.ContainsKey(pkg); if (page == null) pages.Remove(pkg); else pages[pkg] = page; if (had != (page != null)) Tools.Log("Webadresse " + (had ? "weg: " : "da: ") + pkg); Apply(); });
        };
        p.ErrorDataReceived += delegate { }; p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine(); pager = p; if (ended || !on || d != device) StopEvents();
    }
    // Nur echte Webseiten; bei YouTube nur Videos, bei anderen Apps nicht bloss die Startseite des Anbieters
    static string Useful(string pkg, string page)
    {
        Uri u; if (!Uri.TryCreate(page, UriKind.Absolute, out u) || u.Scheme != "https" && u.Scheme != "http" || u.Host == "") return null;
        if (pkg == "com.google.android.youtube") return Regex.IsMatch(u.AbsolutePath, "^/(watch|shorts/|live/)") ? u.AbsoluteUri : null;
        return pkg != "com.android.chrome" && u.AbsolutePath.Trim('/') == "" ? null : u.AbsoluteUri;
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
    static void Launch(string pkg, string page, string program)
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
        if (pkg == "com.spotify.music" && song.Success) Process.Start(new ProcessStartInfo("spotify:" + song.Groups[1].Value + ":" + song.Groups[2].Value) { UseShellExecute = true });
    }
    // Seite im Browser des PCs oeffnen, oder das Windows-Programm (Spotify gleich beim gezeigten Titel, falls bekannt); am Handy haelt das Video an, und die App macht dem Startbildschirm Platz
    readonly Dictionary<string, DateTime> handed = new Dictionary<string, DateTime>();
    void Browse(string pkg, string page, string program)
    {
        Device d = device; Tools.Log((program == null ? "Vorschlag im Browser: " : "Vorschlag als Windows-Programm: ") + pkg); handed[pkg] = DateTime.UtcNow; Used used = recent.FirstOrDefault(x => x.Package == pkg); if (used != null) dismissed[pkg] = used.At; Apply();
        ThreadPool.QueueUserWorkItem(delegate
        {
            try
            {
                string url = page; if (program != null) Launch(pkg, page, program);      // sofort: das Recht, ein Fenster nach vorne zu holen, gilt nur kurz nach dem Klick
                if (d != null)
                {
                    bool tube = pkg == "com.google.android.youtube"; string at = "-s " + d.Target + " shell \"";
                    string r = Tools.Adb(at + (tube ? "cat /proc/uptime; dumpsys media_session | grep -A25 'package=" + pkg + "' | grep -m1 'state=PlaybackState'; " : "") + "T=$(dumpsys activity activities | grep -m1 topResumedActivity= | grep -oE ' t[0-9]+' | tr -dc 0-9); dumpsys activity recents | grep -A14 ' #'$T' type=' | grep -m1 -oE 'cmp=[A-Za-z0-9_.]+/'\"", 3000);
                    Match m = Regex.Match(r, @"^(\d+)\.\d+ [\s\S]*?PlaybackState \{state=(\w+)[^\n]*?position=(\d+),[^\n]*?speed=([\d.]+), updated=(\d+)"); bool plays = m.Success && m.Groups[2].Value.StartsWith("PLAYING");
                    if (m.Success && page.Contains("/watch?"))
                    {
                        double s = double.Parse(m.Groups[3].Value) / 1000; if (plays) s += Math.Max(0, double.Parse(m.Groups[1].Value) - double.Parse(m.Groups[5].Value) / 1000) * double.Parse(m.Groups[4].Value, System.Globalization.CultureInfo.InvariantCulture);
                        if (s >= 3) url = Regex.Replace(page, @"&t=[^&]*", "") + "&t=" + (int)s + "s";
                    }
                    string end = (plays ? "cmd media_session dispatch pause; " : "") + (r.Contains("cmp=" + pkg + "/") ? "input -d 0 keyevent 3" : ""); if (end != "") Tools.Adb(at + end + "\"", 4000);
                }
                if (program == null) Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception ex) { Tools.Log("Browser: " + ex.GetType().Name); }
            ui.BeginInvoke((Action)delegate { Later(1500, Look); });
        });
    }
    void Follow(Device d)
    {
        var p = new Process { StartInfo = Tools.Psi("adb.exe", "-s " + d.Target + " logcat -b events -v raw -T 1 wm_task_to_front:I wm_task_removed:I wm_set_resumed_activity:I *:S") };
        p.OutputDataReceived += delegate (object o, DataReceivedEventArgs e) { if (e.Data == null) return; kick.Set(); if (Moved != null) Moved(); }; p.ErrorDataReceived += delegate { };
        p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine(); events = p; if (ended || !on || d != device) StopEvents();
    }
    // Die Liste "Zuletzt verwendet" des Handys. hasTask: noch offen, nicht nur gemerkt. Ohne vollstaendige Antwort null.
    // idle: ms seit der letzten Beruehrung oder Taste am Handy selbst (Gruppe 0; die Fenster am PC haben eigene Gruppen). Danach ist die Liste leer.
    List<Used> Ask(Device d, out int idle)
    {
        idle = 0;
        string r = Tools.Adb("-s " + d.Target + " shell \"dumpsys activity recents | grep -E 'hasTask=|baseIntent=|isExcluded='; dumpsys power | grep -E 'mWakefulness=[A-Z]|groupId: |lastUserActivityTime=|excludingAttention'; echo @@E\"", 5000); if (!r.Contains("@@E")) return null;
        var l = new List<Used>(); Match touch = Regex.Match(r, @"(?m)^\s*groupId: 0\s+lastUserActivityTime=(\d+) \((\d+) ms ago\)"), real = Regex.Match(r, @"\(excludingAttention\)=(\d+)"); long ms, at, seen;
        if (touch.Success)
        {
            // Displayaufmerksamkeit: kurz bevor der Bildschirm ausginge, zaehlt Android auch blosses Hinsehen als Benutzung. Hier gilt nur die letzte echte Eingabe
            if (long.TryParse(touch.Groups[2].Value, out ms) && long.TryParse(touch.Groups[1].Value, out at) && long.TryParse(real.Groups[1].Value, out seen) && seen > 0) ms = Math.Max(ms, at + ms - seen);
            idle = ms > 0 && ms < Idle ? (int)ms : ms == 0 ? 0 : Idle;
        }
        else if (!r.Contains("mWakefulness=Awake")) idle = Idle;      // aeltere Android-Fassungen: solange der Bildschirm an ist
        if (idle >= Idle) return l;
        foreach (Match m in Regex.Matches(r, @"userId=0 hasTask=true lastActiveTime=(\d+)[^\n]*\n[^\n]*baseIntent=[^\n]*?\bcmp=([\w.]+)/[^\n]*\n[^\n]*isExcluded=false activityType=standard\b"))
            l.Add(new Used { At = long.Parse(m.Groups[1].Value), Package = m.Groups[2].Value });
        if (++asked % 50 == 0) Tools.Log("Vorschlaege: " + asked + " Abfragen");
        return l.OrderByDescending(u => u.At).GroupBy(u => u.Package).Select(g => g.First()).ToList();
    }
}
