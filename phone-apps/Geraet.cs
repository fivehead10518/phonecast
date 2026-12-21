// adb, scrcpy und Geraetesuche fuer die Handy-Apps von Screen Mirror for Android
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WinNative;

[assembly: AssemblyTitle("Screen Mirror for Android - Phone Apps")]
[assembly: AssemblyVersion("2.0.0.0")]
[assembly: AssemblyFileVersion("2.0.0.0")]
[assembly: AssemblyProduct("Screen Mirror for Android")]

sealed class AppInfo { public string Name, Package, Version = ""; public bool System; public int Category = -1; }

// ---------------------------------------------------------------- adb und scrcpy
static class Tools
{
    public static readonly string Dir = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "scrcpy");
    public static readonly string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SmfaHandyApps");
    static readonly object logLock = new object();

    public static void Log(string s)
    {
        try { lock (logLock) File.AppendAllText(Path.Combine(Data, "log.txt"), DateTime.Now.ToString("HH:mm:ss.fff") + "  " + s + "\r\n"); } catch { }
    }
    public static ProcessStartInfo Psi(string exe, string args)
    {
        var p = new ProcessStartInfo(Path.Combine(Dir, exe), args)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Dir, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        p.EnvironmentVariables["ADB"] = Path.Combine(Dir, "adb.exe");
        return p;
    }
    public static string Run(string exe, string args, int timeoutMs)
    {
        var sb = new StringBuilder();
        using (var p = new Process { StartInfo = Psi(exe, args) })
        {
            DataReceivedEventHandler add = delegate (object o, DataReceivedEventArgs e) { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
            p.OutputDataReceived += add; p.ErrorDataReceived += add;
            p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
            if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } }
            else if (exe != "adb.exe" || !args.StartsWith("connect")) p.WaitForExit(500);
        }
        lock (sb) return sb.ToString();
    }
    public static string Adb(string args, int timeoutMs) { return Run("adb.exe", args, timeoutMs); }
}

// ---------------------------------------------------------------- Geraet finden (gemerktes Geraet von Screen Mirror)
sealed class Device
{
    public string Target, Model, Serial;

    static string Field(string json, string name)
    {
        Match m = Regex.Match(json, "\"" + name + "\"\\s*:\\s*\"([^\"]*)\""); return m.Success ? m.Groups[1].Value : "";
    }
    static bool IsSerial(string target, string serial) { return Tools.Adb("-s " + target + " shell getprop ro.serialno", 2000).Trim() == serial; }

    public bool Alive() { return Tools.Adb("-s " + Target + " shell echo @@da", 2500).Contains("@@da"); }
    public static bool Known() { return Field(Saved(), "serial") != ""; }      // wurde je ein Handy eingerichtet?
    static string Saved()
    {
        string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), json = "";
        foreach (string id in new[] { "ScreenMirrorForAndroid", "AndroidScreenMirror" })
        {
            string f = Path.Combine(roaming, id, "device.json");
            if (File.Exists(f)) { json = File.ReadAllText(f); break; }
        }
        return json;
    }
    public static Device Find()
    {
        string json = Saved(), serial = Field(json, "serial"), ip = Field(json, "ip"), addr = Field(json, "addr"), model = Field(json, "model");
        if (serial == "") return null;
        var d = new Device { Serial = serial, Model = model == "" ? "Android" : model };

        string list = Tools.Adb("devices", 8000);
        Func<string, Device> done = delegate (string t)
        {
            // alte, abgerissene Eintraege desselben Handys (gleiche Adresse, frueherer Port) aufraeumen
            string host = t.Split(':')[0];
            foreach (Match m in Regex.Matches(list + Tools.Adb("devices", 4000), @"(?m)^(\S+):\d+\s+(?:offline|device)\s*$"))
                if (m.Groups[1].Value == host) { string old = m.Value.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)[0]; if (old != t) Tools.Adb("disconnect " + old, 3000); }
            if (t.Contains(":")) Remember(t); d.Target = t; return d;
        };
        foreach (Match m in Regex.Matches(list, @"(?m)^(\S+)\s+device\s*$"))
            if (m.Groups[1].Value == serial || IsSerial(m.Groups[1].Value, serial)) return done(m.Groups[1].Value);
        var tries = new List<string>();
        if (!string.IsNullOrEmpty(found)) tries.Add(found);
        foreach (Match m in Regex.Matches(Tools.Adb("mdns services", 6000), @"(?m)^adb-" + Regex.Escape(serial) + @"\S*\s+_adb\S*\s+(\S+:\d+)"))
            if (m.Value.IndexOf("pairing", StringComparison.Ordinal) < 0) tries.Add(m.Groups[1].Value);
        if (ip != "") tries.Add(ip + ":5555");
        if (addr != "") tries.Add(addr);
        foreach (string t in tries.Distinct())
        {
            if (!PortOpen(t)) continue;
            for (int i = 0; i < 2; i++)
            {
                Tools.Adb("connect " + t, 6000); string s = Tools.Adb("-s " + t + " shell getprop ro.serialno", 4000).Trim(); if (s == serial) return done(t);
                if (s != "" && !s.Contains("error")) break;      // ein anderes Geraet: in Ruhe lassen
                Tools.Adb("disconnect " + t, 3000);              // haengt noch an der abgerissenen Verbindung
            }
        }
        // Debugging ueber WLAN waehlt bei jedem Einschalten einen neuen Port; mDNS kommt nicht in jedem Netz an.
        // Gesucht wird an der zuletzt benutzten Adresse und an der von Screen Mirror gemerkten.
        if ((DateTime.UtcNow - lastScan).TotalSeconds >= 30)
        {
            var hosts = new List<string>(); if (!string.IsNullOrEmpty(found)) hosts.Add(found.Split(':')[0]); if (ip != "") hosts.Add(ip);
            foreach (string h in hosts.Distinct())
            {
                if (!Answers(h)) continue;
                lastScan = DateTime.UtcNow;
                foreach (int port in OpenPorts(h))
                {
                    string t = h + ":" + port; if (tries.Contains(t)) continue;
                    Tools.Adb("connect " + t, 6000);
                    string s = Tools.Adb("-s " + t + " shell getprop ro.serialno", 4000).Trim();
                    if (s == serial) { Tools.Log("Portsuche: Handy auf Port " + port); return done(t); }
                    Tools.Adb("disconnect " + t, 3000);
                }
                Tools.Log("Portsuche: nichts gefunden");
            }
        }
        return null;
    }
    // zuletzt funktionierende Adresse, auch ueber einen Neustart von Handy-Apps hinweg
    static readonly string foundFile = Path.Combine(Tools.Data, "adresse.txt");
    static string found = File.Exists(foundFile) ? File.ReadAllText(foundFile).Trim() : null;
    static DateTime lastScan = DateTime.MinValue;
    static void Remember(string t) { if (t == found) return; found = t; try { File.WriteAllText(foundFile, t); } catch { } }
    // Ist das Geraet ueberhaupt im Netz? Android beantwortet geschlossene Ports nicht, daher per Ping.
    static bool Answers(string ip)
    {
        for (int i = 0; i < 2; i++)
            using (var p = new System.Net.NetworkInformation.Ping())
                try { if (p.Send(ip, 800).Status == System.Net.NetworkInformation.IPStatus.Success) return true; } catch { }
        return false;
    }
    static List<int> OpenPorts(string ip)
    {
        var open = new List<int>();
        for (int start = 30000; start < 50000; start += 2500)
        {
            var ports = new List<int>(); var clients = new List<System.Net.Sockets.TcpClient>(); var tasks = new List<System.Threading.Tasks.Task>();
            for (int port = start; port < start + 2500; port++)
            {
                var c = new System.Net.Sockets.TcpClient();
                try { tasks.Add(c.ConnectAsync(ip, port)); ports.Add(port); clients.Add(c); } catch { c.Close(); }
            }
            Thread.Sleep(600);
            for (int i = 0; i < tasks.Count; i++) { if (tasks[i].Status == System.Threading.Tasks.TaskStatus.RanToCompletion) open.Add(ports[i]); clients[i].Close(); }
            foreach (var t in tasks) t.ContinueWith(x => { var ignored = x.Exception; });   // Fehler der abgebrochenen Versuche abholen
        }
        return open;
    }
    static bool PortOpen(string t)
    {
        string[] p = t.Split(':');
        using (var c = new System.Net.Sockets.TcpClient())
            try { return c.ConnectAsync(p[0], int.Parse(p[1])).Wait(600) && c.Connected; } catch { return false; }
    }

    // Apps im App-Menue des Handys, mit ihrer Android-Kategorie (-1 = keine Angabe)
    public Dictionary<string, int> Launchable()
    {
        var d = new Dictionary<string, int>(); string pkg = null;
        foreach (string l in Tools.Adb("-s " + Target + " shell cmd package query-activities -a android.intent.action.MAIN -c android.intent.category.LAUNCHER", 15000).Split('\n'))
        {
            Match m = Regex.Match(l, @"^\s*packageName=(\S+)"); if (m.Success) { pkg = m.Groups[1].Value; if (!d.ContainsKey(pkg)) d[pkg] = -1; continue; }
            m = Regex.Match(l, @"^\s*category=(-?\d+)"); if (m.Success && pkg != null) d[pkg] = int.Parse(m.Groups[1].Value);
        }
        return d;
    }
    public Dictionary<string, string> Versions()
    {
        var d = new Dictionary<string, string>();
        foreach (Match m in Regex.Matches(Tools.Adb("-s " + Target + " shell cmd package list packages --show-versioncode", 15000), @"package:(\S+) versionCode:(\d+)")) d[m.Groups[1].Value] = m.Groups[2].Value;
        return d;
    }
    public List<AppInfo> ListApps()
    {
        var l = new List<AppInfo>();
        foreach (Match m in Regex.Matches(Tools.Run("scrcpy.exe", "-s " + Target + " --list-apps", 30000), @"(?m)^\s+([-*]) (.+?)\s+([A-Za-z][\w]*(?:\.\w+)+)\s*$"))
            l.Add(new AppInfo { System = m.Groups[1].Value == "*", Name = m.Groups[2].Value.Trim(), Package = m.Groups[3].Value });
        return l;
    }
}

