// Fester Filter: Jede startbare App wird einmal unsichtbar auf einem eigenen Handy-Bildschirm gestartet.
// Geschuetzte Apps (nur schwarzes Bild) und Apps, die sich dort nicht starten lassen, bekommen keinen Eintrag im Startmenue.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

static class Check
{
    public const string Ok = "ok", Secure = "geschuetzt", Refused = "verweigert";
    static readonly string FileName = Path.Combine(Tools.Data, "pruefung.txt");
    static readonly object gate = new object();
    static Dictionary<string, string[]> results;        // Paket -> { Version, Ergebnis }
    static volatile Process current; static volatile bool stopped;
    // beim Beenden: laufende Pruefung sofort abbrechen, damit kein unsichtbarer Bildschirm zurueckbleibt
    public static void Abort() { stopped = true; Process p = current; if (p != null) try { if (!p.HasExited) p.Kill(); } catch { } }

    static Dictionary<string, string[]> All()
    {
        lock (gate)
        {
            if (results != null) return results;
            results = new Dictionary<string, string[]>();
            try { if (File.Exists(FileName)) foreach (string l in File.ReadAllLines(FileName)) { string[] p = l.Split('\t'); if (p.Length == 3) results[p[0]] = new[] { p[1], p[2] }; } }
            catch (Exception ex) { Tools.Log("Pruefung lesen: " + ex.Message); }
            return results;
        }
    }
    public static string ResultOf(AppInfo a) { string[] r; lock (gate) return All().TryGetValue(a.Package, out r) && r[0] == a.Version ? r[1] : null; }
    public static void Mark(AppInfo a, string result)
    {
        lock (gate)
        {
            All()[a.Package] = new[] { a.Version, result };
            try { File.WriteAllLines(FileName, results.Select(p => p.Key + "\t" + p.Value[0] + "\t" + p.Value[1]).ToArray()); } catch (Exception ex) { Tools.Log("Pruefung speichern: " + ex.Message); }
        }
        Tools.Log("Pruefung " + a.Package + ": " + result);
    }

    // Prueft alle noch ungeprueften Apps. Haelt an, sobald pause() true liefert. Liefert true, wenn sich etwas geaendert hat.
    public static bool Run(Device d, List<AppInfo> apps, Func<bool> pause)
    {
        var todo = apps.Where(a => a.Version != "" && ResultOf(a) == null).ToList(); if (todo.Count == 0) return false;
        // Gegenprobe: laesst sich eine sicher harmlose App starten? Sonst (gesperrt, Bildschirm aus, Stoerung) nichts bewerten
        AppInfo control = apps.FirstOrDefault(a => a.Package == "com.google.android.calculator") ?? apps.FirstOrDefault(a => ResultOf(a) == Ok);
        Func<bool> healthy = delegate { return control == null || Probe(d, control.Package) == Ok; };
        Tools.Log("Pruefung: " + todo.Count + " Apps"); bool changed = false;
        if (!healthy()) { Tools.Log("Pruefung ausgesetzt: Gegenprobe fehlgeschlagen"); return false; }
        foreach (AppInfo a in todo)
        {
            if (stopped) break;
            if (pause()) { Tools.Log("Pruefung pausiert"); break; }
            string r = Probe(d, a.Package); if (r == null) continue;
            if (r == Refused && !healthy()) { Tools.Log("Pruefung ausgesetzt: Gegenprobe fehlgeschlagen"); break; }
            if (r == Refused) { var there = d.Versions(); if (there == null || !there.ContainsKey(a.Package)) continue; }      // inzwischen deinstalliert: kein Urteil ueber die App
            Mark(a, r); changed = true;
        }
        return changed;
    }

    // Startet die App auf einem eigenen, unsichtbaren Bildschirm (Aufnahme in eine Wegwerfdatei statt eines Fensters)
    static string Probe(Device d, string package)
    {
        string tmp = Path.Combine(Tools.Data, "pruefung.mkv"), s = "-s " + d.Target + " ";
        int k = CastWindow.Density(d); var sw = Stopwatch.StartNew(); int display = -1; Process p = null; var shown = new ManualResetEvent(false);
        string there; bool asleep; if (CastWindow.OnPhone(d, package, new string[0], out there, out asleep) != 0) return null;      // gerade am Handy in Gebrauch: nicht wegnehmen, spaeter pruefen
        try
        {
            lock (CastWindow.StartLock)        // scrcpy legt seine Serverdatei immer unter demselben Namen ab: nacheinander starten
            {
                try { File.Delete(tmp); } catch { }
                p = new Process { StartInfo = Tools.Psi("scrcpy.exe", s + "--new-display=" + (432 * k / 160) + "x" + (960 * k / 160) + "/" + k + " --max-size=960 --no-vd-system-decorations --no-audio --no-window --record=\"" + tmp + "\" --start-app=" + package) };
                DataReceivedEventHandler line = delegate (object o, DataReceivedEventArgs e) { if (e.Data == null) return; Match m = Regex.Match(e.Data, @"New display: .*\(id=(\d+)\)"); if (m.Success) { display = int.Parse(m.Groups[1].Value); shown.Set(); } };
                if (stopped) return null;
                p.OutputDataReceived += line; p.ErrorDataReceived += line; p.Start(); current = p; p.BeginOutputReadLine(); p.BeginErrorReadLine();
                while (!shown.WaitOne(100)) if (p.HasExited || sw.ElapsedMilliseconds > 10000) return null;
            }
            long seenAt = -1; bool secure = false;
            while (sw.ElapsedMilliseconds < 9000 && !p.HasExited)
            {
                Thread.Sleep(400);
                string r = Tools.Adb(s + "shell \"dumpsys activity activities | sed -n '/^Display #" + display + " /,/^Display #/p' | grep -E '^  . Task'; echo @@W; dumpsys window windows | grep -E '^  Window #|mDisplayId=|^ +fl='; echo @@E\"", 4000);
                if (!r.Contains("@@E")) continue;
                string[] part = r.Split(new[] { "@@W" }, StringSplitOptions.None);
                foreach (Match w in Regex.Matches(part[1], @"Window #\d+ Window\{([^}]*)\}:\s+mDisplayId=(\d+)[^\n]*\n\s+fl=([^\n]*)"))
                    if (w.Groups[2].Value == display.ToString() && !w.Groups[1].Value.Contains("Splash Screen")) { secure = Regex.IsMatch(w.Groups[3].Value, @"\bSECURE\b"); break; }
                if (seenAt < 0 && part[0].Contains("visible=true")) seenAt = sw.ElapsedMilliseconds;
                if (seenAt >= 0 && sw.ElapsedMilliseconds > seenAt + 1500) return secure ? Secure : Ok;      // Startbild abwarten, dann zaehlt das erste echte Fenster
            }
            return p.HasExited ? null : seenAt >= 0 ? (secure ? Secure : Ok) : Refused;
        }
        catch (Exception ex) { Tools.Log("Pruefung " + package + ": " + ex.Message); return null; }
        finally
        {
            if (display > 0)
            {
                string ids = string.Join("; ", Regex.Matches(Tools.Adb(s + "shell \"dumpsys activity activities | sed -n '/^Display #" + display + " /,/^Display #/p'\"", 4000), @"Task\{\S+ #(\d+)").Cast<Match>().Select(m => "am stack remove " + m.Groups[1].Value).ToArray());
                if (ids != "") Tools.Adb(s + "shell \"" + ids + "\"", 5000);
            }
            current = null; if (p != null) try { if (!p.HasExited) p.Kill(); p.WaitForExit(2000); } catch { }
            if (display > 0) CastWindow.Fresh(d, new[] { package }, 4);      // lief mit der PC-Dichte: nicht so am Handy weiterverwenden
            try { File.Delete(tmp); } catch { }
        }
    }
}
