// adb, scrcpy und Geraetesuche fuer die App-Fenster von Phonecast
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

[assembly: AssemblyTitle("Phonecast")]
[assembly: AssemblyVersion("2.3.0.0")]
[assembly: AssemblyFileVersion("2.3.0.0")]
[assembly: AssemblyProduct("Phonecast")]

sealed class AppInfo { public string Name, Package, Version = ""; public bool System; public int Category = -1; public string Roles = ""; public bool Is(string role) { return ("," + Roles + ",").Contains("," + role + ","); } }      // Roles: Aufgaben, fuer die sich die App bei Android angemeldet hat (Device.Roles)

// ---------------------------------------------------------------- adb und scrcpy
static class Tools
{
    public static readonly string Dir = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "scrcpy");
    public static readonly string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Phonecast");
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

// ---------------------------------------------------------------- Geraet finden (gemerktes Geraet des Hauptfensters)
sealed class Device
{
    public string Target, Model, Serial;

    static string Field(string json, string name)
    {
        Match m = Regex.Match(json, "\"" + name + "\"\\s*:\\s*\"([^\"]*)\""); return m.Success ? m.Groups[1].Value : "";
    }
    static string Ask(string target, int ms) { return Tools.Adb("-s " + target + " shell getprop ro.serialno", ms).Trim(); }

    public bool Alive() { return Tools.Adb("-s " + Target + " shell echo @@da", 2500).Contains("@@da"); }
    // Hinweis "Debugging ueber WLAN verbunden" am Handy zurueckstellen. Abschalten laesst Android diesen Kanal nicht.
    // Erkannt am Kanal, nicht am Text: gilt fuer jede Sprache. Gibt zurueck, was das Handy dazu meldet (leer: nichts zu tun).
    public string HideDebugNote()
    {
        return Tools.Adb("-s " + Target + " shell \"for k in $(dumpsys notification --noredact 2>/dev/null | sed -n '/Notification List:/,/Snoozed notifications/{s/.*NotificationRecord(.*pkg=android .*key=\\([^:]*\\): .*channel=DEVELOPER_IMPORTANT.*/\\1/p;}'); do cmd notification snooze --for 14400000 $k; done\"", 8000).Trim();
    }
    public static bool Known() { return Field(Saved(), "serial") != ""; }      // wurde je ein Handy eingerichtet?
    static string Saved()
    {
        string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), json = "";
        foreach (string id in new[] { "Phonecast", "ScreenMirrorForAndroid", "AndroidScreenMirror" })
        {
            string f = Path.Combine(roaming, id, "device.json");
            if (File.Exists(f)) { json = File.ReadAllText(f); break; }
        }
        return json;
    }
    static Device()
    {
        AdbTunnel.Adb = Tools.Adb; AdbTunnel.Log = Tools.Log; AdbTunnel.Dex = Path.Combine(Path.GetDirectoryName(Tools.Dir), "tunnel.dex");
    }
    // Verschluesselten Tunnel am Handy bereithalten (fuer den Hotspot des Handys, siehe Tunnel.cs). Laeuft im Hintergrund, nie waehrend ein Bild offen ist.
    // Muss adb am Handy dafuer neu starten, bricht die Verbindung kurz ab; die uebliche Suche stellt sie wieder her und ruft das hier noch einmal auf.
    static int preparing; static DateTime prepareAfter = DateTime.MinValue;
    public void Prepare()
    {
        if (AdbTunnel.Local(Target) || DateTime.UtcNow < prepareAfter || Interlocked.Exchange(ref preparing, 1) == 1) return;
        ThreadPool.QueueUserWorkItem(delegate
        {
            try
            {
                string r = AdbTunnel.Setup(Serial, Target); if (r == "bereit" || r == "neu") { if (r == "neu") { Tools.Log("Tunnel: adb am Handy startet neu"); Hurry(); } return; }
                Tools.Log("Tunnel: " + r); prepareAfter = DateTime.UtcNow.AddMinutes(r == "besetzt" ? 0.5 : 10);
            }
            catch (Exception ex) { Tools.Log("Tunnel: " + ex.Message); prepareAfter = DateTime.UtcNow.AddMinutes(10); }
            finally { Interlocked.Exchange(ref preparing, 0); }
        });
    }
    public static Device Find()
    {
        // Ist das Handy selbst der Hotspot dieses PCs? Laeuft neben der ganzen Suche her: gleich nach dem Wechsel meldet das Handy noch seinen
        // Debugging-Port aus dem WLAN, und die Versuche dort kosteten 20 s (gemessen), bevor der Tunnel an die Reihe kam.
        bool stop = false; string hot = null, serial = Field(Saved(), "serial");
        if (serial != "") new Thread(delegate ()
        {
            while (!Volatile.Read(ref stop) && hot == null) { foreach (string g in AdbTunnel.Gateways()) if (AdbTunnel.Ping(serial, g, 1200)) Volatile.Write(ref hot, g); Thread.Sleep(300); }
        }) { IsBackground = true }.Start();
        try { using (var asker = new Asker()) return Find(asker, () => Volatile.Read(ref hot)); } finally { Volatile.Write(ref stop, true); }
    }
    static Device Find(Asker asker, Func<string> hotspot)
    {
        string json = Saved(), serial = Field(json, "serial"), ip = Field(json, "ip"), addr = Field(json, "addr"), model = Field(json, "model");
        if (serial == "") return null;
        var d = new Device { Serial = serial, Model = model == "" ? "Android" : model };

        var hosts = new List<string>(); if (!string.IsNullOrEmpty(found)) hosts.Add(found.Split(':')[0]); if (ip != "") hosts.Add(ip); hosts = hosts.Distinct().ToList();
        asker.Start(serial, hosts); AdbTunnel.FastMode(); string list = Tools.Adb("devices", 8000);
        Func<string, Device> done = delegate (string t)
        {
            // alte, abgerissene Eintraege desselben Handys (gleiche Adresse, frueherer Port) aufraeumen
            string host = t.Split(':')[0];
            if (!AdbTunnel.Local(t)) foreach (Match m in Regex.Matches(list + Tools.Adb("devices", 4000), @"(?m)^(\S+):\d+\s+(?:offline|device)\s*$"))
                if (m.Groups[1].Value == host) { string old = m.Value.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)[0]; if (old != t) Tools.Adb("disconnect " + old, 3000); }
            if (t.Contains(":")) Remember(t); d.Target = t; return d;
        };
        var tried = new HashSet<string>();
        Func<string, bool> connect = delegate (string t)
        {
            tried.Add(t);
            for (int i = 0; i < 2; i++)
            {
                Tools.Adb("connect " + t, 6000); string s = Ask(t, 4000); if (s == serial) return true;
                bool other = s != "" && !s.Contains("error"); if (!other || !list.Contains(t + "\tdevice")) Tools.Adb("disconnect " + t, 3000);      // haengt noch an der abgerissenen Verbindung
                if (other) break;      // ein anderes Geraet: war es schon verbunden, in Ruhe lassen
                if (!AdbTunnel.Local(t) && hotspot() != null) break;
            }
            return false;
        };
        Func<string, bool> tunneled = delegate (string t)
        {
            if (t == null) return false; if (list.Contains(t + "\t")) Tools.Adb("disconnect " + t, 3000);
            if (!connect(t)) return false; Tools.Log("Tunnel zum Handy: " + AdbTunnel.HostOf(t)); return true;
        };
        Func<string> direct = () => { string g = hotspot(); string t = g == null ? null : AdbTunnel.Open(serial, new[] { g }, false); return tunneled(t) ? t : null; };
        string hot = direct(); if (hot != null) return done(hot);
        // Bestehende Verbindungen, das eigene Handy zuerst. Nach einem WLAN-Ausfall fuehrt adb die tote Verbindung noch als "device":
        // erst den Port pruefen (0,6 s statt 2 s), und antwortet sie trotz offenem Port nicht, trennen - sonst bliebe "adb connect" daran haengen.
        Func<string, bool> own = t => hosts.Contains(t.Split(':')[0]) || t.Contains(serial) || t == AdbTunnel.TargetOf(serial);
        foreach (string t in Regex.Matches(list, @"(?m)^(\S+)\s+device\s*$").Cast<Match>().Select(m => m.Groups[1].Value).OrderBy(t => own(t) ? 0 : 1))
        {
            if (t == serial) return done(t);
            if (!AdbTunnel.Secure(t)) continue;      // unverschluesselt (Port 5555): nicht benutzen
            if (t.Contains(":") && !PortOpen(t)) { if (t == AdbTunnel.TargetOf(serial)) Tools.Adb("disconnect " + t, 3000); continue; }
            string s = Ask(t, 2000); if (s == serial) return done(t);
            if (own(t) && (s == "" || s.Contains("error"))) Tools.Adb("disconnect " + t, 3000);
        }
        // Das Handy nennt seinen Port selbst, sobald es wieder im Netz ist (gemessen: nach 0,1 s)
        Func<string, bool> heard = delegate (string t)
        {
            if (t == null || tried.Contains(t) || !connect(t)) return false;
            Tools.Log("Handy meldet Port " + t.Split(':')[1]); return true;
        };
        string told = asker.Wait(300); if ((hot = direct()) != null) return done(hot); if (heard(told)) return done(told);
        var tries = new List<string>();
        if (!string.IsNullOrEmpty(found)) tries.Add(found);
        tries.AddRange(Announced(serial));
        if (addr != "") tries.Add(addr);
        foreach (string t in Together(tries.Distinct().Where(AdbTunnel.Secure).Where(t => !list.Contains(t + "\tdevice") || own(t)), PortOpen)) if (connect(t)) return done(t);
        // Kein "Debugging ueber WLAN" zu finden (z. B. im Hotspot des Handys): der verschluesselte Tunnel
        string tunnel = AdbTunnel.Open(serial, hosts, Hurried);
        if (tunneled(tunnel)) return done(tunnel);
        told = asker.Wait(Hurried ? 2000 : 300); if (heard(told)) return done(told);
        // Reserve, falls das Handy auf Nachfrage schweigt. Debugging ueber WLAN waehlt bei jedem Einschalten einen neuen Port; mDNS kommt nicht in jedem Netz an.
        // Gesucht wird an der zuletzt benutzten Adresse und an der vom Hauptfenster gemerkten. Kurz nach einem Abriss oder auf Knopfdruck
        // bald noch einmal: das Handy ist oft schon im Netz, bevor es Debugging wieder einschaltet.
        if ((DateTime.UtcNow - lastScan).TotalSeconds < (Hurried ? 5 : 30)) return null;
        foreach (string h in Together(hosts, Answers))
        {
            var sw = Stopwatch.StartNew();
            int turn = 0;
            foreach (int port in OpenPorts(h))
            {
                if ((hot = direct()) != null) return done(hot); told = asker.Wait(0); if (heard(told)) return done(told);
                if (port == 0)
                {   // zwischendurch: hat sich das Handy inzwischen selbst gemeldet?
                    if (++turn % 4 == 0) foreach (string t in Announced(serial)) if (!tried.Contains(t) && PortOpen(t) && connect(t)) { Tools.Log("mDNS: Handy auf Port " + t.Split(':')[1] + " nach " + sw.ElapsedMilliseconds + " ms"); return done(t); }
                    continue;
                }
                string u = h + ":" + port; if (tried.Contains(u) || !SpeaksAdb(h, port)) continue;
                Tools.Log("Portsuche: adb auf Port " + port + " nach " + sw.ElapsedMilliseconds + " ms"); if (connect(u)) return done(u);
            }
            lastScan = DateTime.UtcNow; Tools.Log("Portsuche: nichts gefunden (" + sw.ElapsedMilliseconds + " ms)");
        }
        return null;
    }
    // Fragt das Handy waehrend der ganzen Suche alle 0,3 s nach seinem Debugging-Port (mDNS, direkt an die bekannten Adressen und an alle im Netz).
    // adb fragt selbst nur in wachsenden Abstaenden und erfaehrt den neuen Port deshalb oft erst nach etlichen Sekunden.
    sealed class Asker : IDisposable
    {
        readonly ManualResetEvent got = new ManualResetEvent(false); volatile bool stop; volatile string address; System.Net.Sockets.UdpClient u;
        public string Wait(int ms) { got.WaitOne(ms); return address; }
        public void Dispose() { stop = true; if (u != null) u.Close(); }
        public void Start(string serial, List<string> hosts)
        {
            try { u = new System.Net.Sockets.UdpClient(0, System.Net.Sockets.AddressFamily.InterNetwork); u.Client.IOControl(unchecked((int)0x9800000C), new byte[4], null); }      // "nicht erreichbar" nicht als Fehler melden
            catch (Exception ex) { Tools.Log("mDNS: " + ex.Message); return; }
            var q = new List<byte> { 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0 };
            foreach (string l in new[] { "_adb-tls-connect", "_tcp", "local" }) { q.Add((byte)l.Length); q.AddRange(Encoding.ASCII.GetBytes(l)); }
            q.AddRange(new byte[] { 0, 0, 12, 0x80, 1 }); byte[] ask = q.ToArray();
            new Thread(delegate ()
            {
                while (!stop)
                {
                    foreach (string h in hosts.Concat(new[] { "224.0.0.251" })) try { u.Send(ask, ask.Length, h, 5353); } catch { }      // ohne Netz: weiter versuchen
                    Thread.Sleep(300);
                }
            }) { IsBackground = true }.Start();
            new Thread(delegate ()
            {
                while (!stop)
                    try
                    {
                        var from = new System.Net.IPEndPoint(0, 0); byte[] m = u.Receive(ref from);
                        if (Encoding.ASCII.GetString(m).IndexOf("adb-" + serial + "-", StringComparison.Ordinal) < 0) continue;
                        // SRV-Eintrag: 0-Ende bzw. Verweis des Namens, Typ 33, Klasse 1, Gueltigkeit (4), Laenge (2), Rang (2), Gewicht (2), Port (2)
                        for (int k = 12; k + 15 < m.Length; k++)
                            if (m[k] == 0 && m[k + 1] == 33 && (m[k + 2] & 0x7f) == 0 && m[k + 3] == 1 && (m[k + 14] << 8 | m[k + 15]) >= 1024) { address = from.Address + ":" + (m[k + 14] << 8 | m[k + 15]); got.Set(); break; }
                    }
                    catch { if (!stop) Thread.Sleep(100); }
            }) { IsBackground = true }.Start();
        }
    }
    // Nach einem Abriss, einem Netzwechsel oder auf Knopfdruck: drei Minuten lang in kurzen Abstaenden suchen, die naechste Portsuche sofort
    static DateTime hurryUntil = DateTime.UtcNow.AddMinutes(3);
    public static bool Hurried { get { return DateTime.UtcNow < hurryUntil; } }
    public static void Hurry() { hurryUntil = DateTime.UtcNow.AddMinutes(3); lastScan = DateTime.MinValue; }
    // Adressen, unter denen sich das Handy selbst im Netz meldet (mDNS)
    static List<string> Announced(string serial)
    {
        return Regex.Matches(Tools.Adb("mdns services", 6000), @"(?m)^adb-" + Regex.Escape(serial) + @"\S*\s+_adb\S*\s+(\S+:\d+)").Cast<Match>()
            .Where(m => m.Value.IndexOf("pairing", StringComparison.Ordinal) < 0).Select(m => m.Groups[1].Value).ToList();
    }
    // Alle gleichzeitig pruefen, damit sich die Wartezeiten nicht addieren; geliefert wird der Reihe nach, sobald es feststeht
    static IEnumerable<string> Together(IEnumerable<string> all, Func<string, bool> test)
    {
        var tasks = all.Select(t => new { t, ok = System.Threading.Tasks.Task.Factory.StartNew(() => test(t), System.Threading.Tasks.TaskCreationOptions.LongRunning) }).ToList();
        return tasks.Where(x => x.ok.Result).Select(x => x.t);
    }
    // Antwortet der Port der Verbindung noch? (USB: immer ja)
    public bool Reachable() { return !Target.Contains(":") || PortOpen(Far); }
    // Adresse, unter der das Handy selbst antwortet: beim Tunnel nicht der oertliche Anschluss, der ist immer offen
    string Far { get { string h = AdbTunnel.HostOf(Target); return h == null ? Target : h + ":" + AdbTunnel.Port; } }
    // adb meldet jede Aenderung an seiner Geraeteliste von selbst (track-devices); so faellt ein sauberer Abriss sofort auf
    public static readonly AutoResetEvent News = new AutoResetEvent(false); static volatile string listed;
    public static void Track()
    {
        while (true)
        {
            try
            {
                using (var c = new System.Net.Sockets.TcpClient("127.0.0.1", 5037))
                {
                    var r = new BinaryReader(c.GetStream()); byte[] q = Encoding.ASCII.GetBytes("0012host:track-devices"); c.GetStream().Write(q, 0, q.Length);
                    if (Encoding.ASCII.GetString(r.ReadBytes(4)) == "OKAY")
                        while (true)
                        {
                            int n = int.Parse(Encoding.ASCII.GetString(r.ReadBytes(4)), NumberStyles.HexNumber); byte[] b = r.ReadBytes(n); if (b.Length < n) break;
                            listed = Encoding.UTF8.GetString(b); News.Set();
                        }
                }
            }
            catch { }      // adb laeuft (noch) nicht oder wurde neu gestartet
            listed = null; Thread.Sleep(1000);
        }
    }
    // Ist die Verbindung weg? Nennt den Grund, sonst null. Geht das WLAN am Handy aus, merkt adb das erst nach 11 s (gemessen), deshalb selbst fragen.
    // Einzelne Anfragen gehen im WLAN verloren: alle 0,15 s eine neue an den Port von adb; eine Antwort genuegt, meist schon die erste.
    // Kein ARP: das stoert die uebrigen Anfragen (gemessen: 11 von 101 Pruefungen falsch, ohne ARP 0 von 154).
    // Kein Ping.SendAsync: endet das Programm, waehrend eine Antwort aussteht, stuerzt es in ntdll ab.
    public string Gone()
    {
        string l = listed; if (l != null && !l.Split('\n').Any(x => x.StartsWith(Target + "\tdevice", StringComparison.Ordinal))) return "adb";
        if (!Target.Contains(":")) return null;
        string[] at = Far.Split(':'); int port = int.Parse(at[1]); var open = new List<IDisposable>(); var yes = new ManualResetEvent(false);
        try
        {
            for (int i = 0; i < 6; i++)
            {
                var c = new System.Net.Sockets.TcpClient(); open.Add(c);
                try { c.ConnectAsync(at[0], port).ContinueWith(x => { if (x.Exception == null) yes.Set(); }); } catch { }      // liest auch den Fehler abgebrochener Versuche aus
                if (yes.WaitOne(150)) return null;
            }
            return "keine Antwort";
        }
        finally { foreach (IDisposable x in open) x.Dispose(); }
    }
    // Ist das gemerkte Handy im Netz? Ohne Antwort wartet Windows bis zu 4 s und fragt in der Zeit mehrmals.
    public static bool Near()
    {
        string f = found; string ip = !string.IsNullOrEmpty(f) && f.Contains(":") ? f.Split(':')[0] : Field(Saved(), "ip"); if (ip != "" && Arp(ip).Result) return true;
        // im Hotspot des Handys ist es selbst das Gateway; ein Router antwortet auf diesem Port nicht
        return Known() && AdbTunnel.Gateways().Any(g => AdbTunnel.PortOpen(g, 400));
    }
    static System.Threading.Tasks.Task<bool> Arp(string ip)
    {
        return System.Threading.Tasks.Task.Factory.StartNew(() =>
        {
            System.Net.IPAddress a; if (!System.Net.IPAddress.TryParse(ip, out a) || a.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return false;
            var mac = new byte[6]; int n = 6; return SendARP(BitConverter.ToUInt32(a.GetAddressBytes(), 0), 0, mac, ref n) == 0 && n > 0;
        }, System.Threading.Tasks.TaskCreationOptions.LongRunning);
    }
    // zuletzt funktionierende Adresse, auch ueber einen Neustart hinweg
    static readonly string foundFile = Path.Combine(Tools.Data, "adresse.txt");
    static string found = File.Exists(foundFile) ? File.ReadAllText(foundFile).Trim() : null;
    static DateTime lastScan = DateTime.MinValue;
    static void Remember(string t) { if (t == found || AdbTunnel.Local(t) || AdbTunnel.Gateways().Contains(t.Split(':')[0])) return; found = t; try { File.WriteAllText(foundFile, t); } catch { } }      // im Hotspot die Adresse aus dem gewohnten WLAN behalten
    // Ist das Geraet ueberhaupt im Netz? Android beantwortet geschlossene Ports nicht und Pings im Stromsparen oft auch nicht (gemessen: 1 von 15).
    // Auf die Frage nach seiner Hardware-Adresse (ARP) muss es im selben Netz antworten; der Ping hilft nur ueber Netzgrenzen hinweg.
    [DllImport("iphlpapi.dll")] static extern int SendARP(uint ip, uint from, byte[] mac, ref int len);
    static bool Answers(string ip)
    {
        System.Net.IPAddress a; if (!System.Net.IPAddress.TryParse(ip, out a) || a.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return false;
        var arp = Arp(ip);
        for (int i = 0; i < 2; i++)
        {
            using (var p = new System.Net.NetworkInformation.Ping())
                try { if (p.Send(a, 800).Status == System.Net.NetworkInformation.IPStatus.Success) return true; } catch { }
            if (arp.Wait(i * 800) && arp.Result) return true;
        }
        return false;
    }
    // Offene Ports von 30000 bis 49999, sobald sie antworten; 0 = Gelegenheit, zwischendurch anderes zu pruefen. Alle 0,25 s kommen 1000 Ports dazu,
    // jeder bleibt 2 s offen: geht im WLAN ein Paket verloren, wiederholt Windows die Anfrage erst nach 1 s.
    static IEnumerable<int> OpenPorts(string ip)
    {
        var wait = new Queue<KeyValuePair<long, Dictionary<int, System.Net.Sockets.TcpClient>>>(); var open = new System.Collections.Concurrent.ConcurrentQueue<int>(); var sw = Stopwatch.StartNew(); int next = 30000, port;
        try
        {
            for (int round = 1; next < 50000 || wait.Count > 0; round++)
            {
                long began = sw.ElapsedMilliseconds;
                if (next < 50000)
                {
                    var block = new Dictionary<int, System.Net.Sockets.TcpClient>();
                    for (int end = next + 1000; next < end; next++)
                    {
                        var c = new System.Net.Sockets.TcpClient(); int n = next; block[n] = c;
                        try { c.ConnectAsync(ip, n).ContinueWith(x => { if (x.Exception == null) open.Enqueue(n); }); } catch { }      // liest auch den Fehler abgebrochener Versuche aus
                    }
                    wait.Enqueue(new KeyValuePair<long, Dictionary<int, System.Net.Sockets.TcpClient>>(sw.ElapsedMilliseconds, block));
                }
                yield return 0;
                Thread.Sleep((int)Math.Max(0, 250 - (sw.ElapsedMilliseconds - began)));
                while (open.TryDequeue(out port)) yield return port;
                while (wait.Count > 0 && sw.ElapsedMilliseconds - wait.Peek().Key > 2000) foreach (var c in wait.Dequeue().Value.Values) c.Close();
            }
            while (open.TryDequeue(out port)) yield return port;
        }
        finally { foreach (var b in wait) foreach (var c in b.Value.Values) c.Close(); }
    }
    // Antwortet hinter dem offenen Port wirklich adb? An anderen Diensten des Handys bleibt "adb connect" sonst viele Sekunden haengen.
    // Begruessung nach dem adb-Protokoll (CNXN), adb antwortet mit STLS, AUTH oder CNXN.
    static bool SpeaksAdb(string ip, int port)
    {
        var m = new byte[31]; Buffer.BlockCopy(new uint[] { 0x4e584e43, 0x01000001, 0x100000, 7, 0, 0x4e584e43 ^ 0xffffffff }, 0, m, 0, 24); System.Text.Encoding.ASCII.GetBytes("host::", 0, 6, m, 24);
        uint sum = 0; for (int i = 24; i < 31; i++) sum += m[i]; Buffer.BlockCopy(new[] { sum }, 0, m, 16, 4);
        try
        {
            using (var c = new System.Net.Sockets.TcpClient())
            {
                if (!c.ConnectAsync(ip, port).Wait(1500)) return false;
                var s = c.GetStream(); s.ReadTimeout = 1500; s.Write(m, 0, m.Length);
                var r = new byte[4]; int have = 0, n; while (have < 4 && (n = s.Read(r, have, 4 - have)) > 0) have += n;
                string a = System.Text.Encoding.ASCII.GetString(r, 0, have); return a == "STLS" || a == "AUTH" || a == "CNXN";
            }
        }
        catch { return false; }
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
        foreach (string l in Tools.Adb("-s " + Target + " shell \"cmd package query-activities -a android.intent.action.MAIN -c android.intent.category.LAUNCHER; echo @@E\"", 15000).Split('\n'))
        {
            if (l.StartsWith("@@E")) return d;
            Match m = Regex.Match(l, @"^\s*packageName=(\S+)"); if (m.Success) { pkg = m.Groups[1].Value; if (!d.ContainsKey(pkg)) d[pkg] = -1; continue; }
            m = Regex.Match(l, @"^\s*category=(-?\d+)"); if (m.Success && pkg != null) d[pkg] = int.Parse(m.Groups[1].Value);
        }
        return new Dictionary<string, int>();      // abgebrochene Antwort: lieber keine Liste als eine halbe
    }
    // Alle installierten und eingeschalteten Pakete mit Version (rund 0,3 s). Ohne vollstaendige Antwort null: daraus darf niemand auf eine Deinstallation schliessen.
    public Dictionary<string, string> Versions()
    {
        var d = new Dictionary<string, string>(); string r = Tools.Adb("-s " + Target + " shell \"cmd package list packages -e --show-versioncode --user current; echo @@E\"", 15000); if (!r.Contains("@@E")) return null;
        foreach (Match m in Regex.Matches(r, @"package:(\S+) versionCode:(\d+)")) d[m.Groups[1].Value] = m.Groups[2].Value;
        return d.ContainsKey("android") ? d : null;
    }
    // Wer ist hier Browser, Kamera, Telefon ...? Android fragen statt Paketnamen zu kennen: das stimmt auf jedem Handy (rund 2 s). null: keine vollstaendige Antwort
    public Dictionary<string, string> Roles()
    {
        string main = "-a android.intent.action.MAIN -c android.intent.category.APP_"; var ask = new Dictionary<string, string> { { "settings", "-a android.settings.SETTINGS" }, { "camera", "-a android.media.action.STILL_IMAGE_CAMERA" }, { "phone", "-a android.intent.action.DIAL -d tel:1" },
            { "clock", "-a android.intent.action.SHOW_ALARMS" }, { "recorder", "-a android.provider.MediaStore.RECORD_SOUND" }, { "search", "-a android.intent.action.WEB_SEARCH" }, { "browser", main + "BROWSER" }, { "calculator", main + "CALCULATOR" }, { "contacts", main + "CONTACTS" },
            { "files", main + "FILES" }, { "messages", main + "MESSAGING" }, { "music", main + "MUSIC" }, { "weather", main + "WEATHER" }, { "store", main + "MARKET" } };
        string r = Tools.Adb("-s " + Target + " shell \"" + string.Join("; ", ask.Select(a => "echo @" + a.Key + "; cmd package query-activities --brief " + a.Value).ToArray()) + "; echo @@E\"", 20000); if (!r.Contains("@@E")) return null;
        var d = new Dictionary<string, string>(); string role = "";
        foreach (string l in r.Split('\n').Select(x => x.Trim())) { if (l.StartsWith("@", StringComparison.Ordinal)) { role = l.Substring(1); continue; } Match m = Regex.Match(l, @"^([\w.]+)/[\w.$]+$"); string old; if (m.Success && !("," + (d.TryGetValue(m.Groups[1].Value, out old) ? old : "") + ",").Contains("," + role + ",")) d[m.Groups[1].Value] = string.IsNullOrEmpty(old) ? role : old + "," + role; }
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

