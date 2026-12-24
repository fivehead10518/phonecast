// Verschluesselter Tunnel zu adb, PC-Seite. Gemeinsamer Baustein von Phonecast und Mouse Bridge for Android (in beiden Projekten dieselbe Datei, C# 5).
// adb und scrcpy verbinden sich mit 127.0.0.1:<Port>; von dort geht alles per TLS an das Hilfsprogramm am Geraet (Tunnel.java).
// Beide Seiten pruefen das Zertifikat der anderen exakt. Unverschluesselt (Port 5555) geht nichts uebers Netz.
public static class AdbTunnel {
  public const int Port = 45177; const int Version = 1;
  const string Remote = "/data/local/tmp/adbtunnel";
  public static System.Func<string, int, string> Adb;                 // adb mit Argumenten und Zeitgrenze (ms) aufrufen
  public static System.Action<string> Log = delegate(string s) { };
  public static string Dex;                                           // tunnel.dex auf dem PC
  static readonly string Dir = System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "AdbTunnel");
  static readonly object gate = new object();

  // Erlaubte Wege uebers Netz: Debugging ueber WLAN (TLS) und der Tunnel. USB hat keinen Doppelpunkt.
  // Schnellmodus von adb: Pakete ohne Warten auf die Bestaetigung des vorigen senden. Sonst kommen Mausbewegungen in Haeppchen an (gemessen im
  // Hotspot, 125 Bewegungen/s: 405-479 statt 625 Ankuenfte in 5 s). Gilt fuer den ganzen adb-Server: laeuft schon einer ohne, ihn neu starten,
  // aber nie, waehrend ein Bild oder die Maus darueber laeuft.
  public static void FastMode() {
    System.Environment.SetEnvironmentVariable("ADB_BURST_MODE", "1");
    using (var m = new System.Threading.Mutex(false, @"Local\AdbTunnelServer")) {
      try { if (!m.WaitOne(15000)) return; } catch (System.Threading.AbandonedMutexException) { }
      try {
        if (Adb("server-status", 15000).Contains("burst_mode: false") && System.Diagnostics.Process.GetProcessesByName("scrcpy").Length == 0) { Log("adb-Server: Schnellmodus eingeschaltet"); Adb("kill-server", 5000); }
        Adb("start-server", 15000);
      } catch { } finally { m.ReleaseMutex(); }
    }
  }
  public static bool Secure(string target) { return !target.Contains(":") || Local(target) || !target.EndsWith(":5555"); }
  public static bool Local(string target) { return target.StartsWith("127.0.0.1:"); }

  // ---- Schluessel
  static System.Security.Cryptography.X509Certificates.X509Certificate2 mine;
  static byte[] NewCert(string name, string password) {
    using (var rsa = new System.Security.Cryptography.RSACng(2048)) {
      var r = new System.Security.Cryptography.X509Certificates.CertificateRequest("CN=" + name, rsa, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1);
      using (var c = r.CreateSelfSigned(System.DateTimeOffset.UtcNow.AddDays(-2), System.DateTimeOffset.UtcNow.AddYears(30)))
        return c.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pfx, password);
    }
  }
  static System.Security.Cryptography.X509Certificates.X509Certificate2 Mine() {
    lock (gate) {
      if (mine != null) return mine;
      using (var m = new System.Threading.Mutex(false, @"Local\AdbTunnelKey")) {
        try { m.WaitOne(); } catch (System.Threading.AbandonedMutexException) { }
        try {
          System.IO.Directory.CreateDirectory(Dir); string f = System.IO.Path.Combine(Dir, "pc.key"); byte[] pfx = null;
          if (System.IO.File.Exists(f)) try { pfx = System.Security.Cryptography.ProtectedData.Unprotect(System.IO.File.ReadAllBytes(f), null, System.Security.Cryptography.DataProtectionScope.CurrentUser); } catch { }
          if (pfx == null) { pfx = NewCert("AdbTunnel PC", "tunnel"); System.IO.File.WriteAllBytes(f, System.Security.Cryptography.ProtectedData.Protect(pfx, null, System.Security.Cryptography.DataProtectionScope.CurrentUser)); }
          return mine = new System.Security.Cryptography.X509Certificates.X509Certificate2(pfx, "tunnel");
        } finally { m.ReleaseMutex(); }
      }
    }
  }
  static string FileOf(string serial, string ext) { return System.IO.Path.Combine(Dir, System.Text.RegularExpressions.Regex.Replace(serial, "[^A-Za-z0-9._-]", "_") + ext); }
  static byte[] Pin(string serial) { try { return System.IO.File.ReadAllBytes(FileOf(serial, ".cer")); } catch { return null; } }
  public static bool Known(string serial) { return serial != "" && System.IO.File.Exists(FileOf(serial, ".cer")); }
  public static string LastHost(string serial) { try { return System.IO.File.ReadAllText(FileOf(serial, ".addr")).Trim(); } catch { return ""; } }
  static void Keep(string serial, string host) { if (LastHost(serial) != host) try { System.IO.File.WriteAllText(FileOf(serial, ".addr"), host); } catch { } }

  // ---- Verbindung zum Geraet: erst nach beidseitiger Pruefung fliessen Daten
  sealed class Pipe : System.IDisposable {
    public System.Net.Sockets.TcpClient C = new System.Net.Sockets.TcpClient(); public System.Net.Security.SslStream S;
    public void Dispose() { try { C.Close(); } catch { } }
  }
  static bool Dial(System.Net.Sockets.TcpClient c, string host, int port, int ms) {
    try { var t = c.ConnectAsync(host, port); t.ContinueWith(x => { var e = x.Exception; }); return t.Wait(ms) && c.Connected; } catch { return false; }
  }
  public static bool PortOpen(string host, int ms) { using (var c = new System.Net.Sockets.TcpClient()) return Dial(c, host, Port, ms); }
  static Pipe Connect(string serial, string host, char what, int ms) {
    byte[] pin = Pin(serial); if (pin == null) return null; var p = new Pipe();
    try {
      if (!Dial(p.C, host, Port, ms)) { p.Dispose(); return null; }
      p.C.NoDelay = true; var k = new byte[12]; System.BitConverter.GetBytes(1).CopyTo(k, 0); System.BitConverter.GetBytes(3000).CopyTo(k, 4); System.BitConverter.GetBytes(1000).CopyTo(k, 8);
      p.C.Client.IOControl(System.Net.Sockets.IOControlCode.KeepAliveValues, k, null);
      p.C.ReceiveTimeout = p.C.SendTimeout = 4000; var me = Mine();
      p.S = new System.Net.Security.SslStream(p.C.GetStream(), false, (o, cert, chain, err) => cert != null && System.Linq.Enumerable.SequenceEqual(cert.GetRawCertData(), pin), (o, h, l, r, i) => me);
      p.S.AuthenticateAsClient("AdbTunnel", new System.Security.Cryptography.X509Certificates.X509CertificateCollection { me }, System.Security.Authentication.SslProtocols.Tls12, false);
      if (!p.S.IsEncrypted || !p.S.IsMutuallyAuthenticated) { p.Dispose(); return null; }
      p.S.Write(new[] { (byte)what }, 0, 1); p.S.Flush(); return p;
    } catch { p.Dispose(); return null; }
  }
  // Ist das Hilfsprogramm dieses Geraets unter der Adresse da, in dieser Fassung und mit laufendem adb?
  public static bool Ping(string serial, string host, int ms) {
    using (var p = Connect(serial, host, 'P', ms)) {
      if (p == null) return false;
      try { var r = new System.IO.StreamReader(p.S, System.Text.Encoding.ASCII); string l = r.ReadLine(); return l == "TUNNEL " + Version + " " + serial + " adb"; } catch { return false; }
    }
  }

  // ---- Oertlicher Anschluss fuer adb, je Geraet einer, solange das Programm laeuft
  sealed class Link { public string Serial; public volatile string Host; public int LocalPort; public string Target { get { return "127.0.0.1:" + LocalPort; } } }
  static readonly System.Collections.Generic.Dictionary<string, Link> links = new System.Collections.Generic.Dictionary<string, Link>();
  static Link LinkFor(string serial, string host) {
    lock (gate) {
      Link k; if (links.TryGetValue(serial, out k)) { k.Host = host; return k; }
      var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); l.Start();
      k = new Link { Serial = serial, Host = host, LocalPort = ((System.Net.IPEndPoint)l.LocalEndpoint).Port }; links[serial] = k;
      Run(delegate { while (true) { var c = l.AcceptTcpClient(); Run(delegate { Serve(k, c); }); } }); return k;
    }
  }
  static void Run(System.Threading.ThreadStart a) { new System.Threading.Thread(delegate() { try { a(); } catch { } }) { IsBackground = true, Priority = System.Threading.ThreadPriority.AboveNormal }.Start(); }
  static void Serve(Link k, System.Net.Sockets.TcpClient c) {
    using (c) using (var p = Connect(k.Serial, k.Host, 'C', 3000)) {
      if (p == null) return;
      p.C.ReceiveTimeout = 0; c.NoDelay = true; var a = c.GetStream();
      Run(delegate { try { Copy(a, p.S); } finally { c.Close(); p.Dispose(); } });
      try { Copy(p.S, a); } catch { }      // reisst TLS ab, endet auch die oertliche Verbindung: adb merkt es sofort
    }
  }
  static void Copy(System.IO.Stream a, System.IO.Stream b) { var buf = new byte[1 << 16]; int n; while ((n = a.Read(buf, 0, buf.Length)) > 0) { b.Write(buf, 0, n); b.Flush(); } }
  // Adresse des Geraets hinter einem oertlichen Anschluss dieses Programms, sonst null
  public static string HostOf(string target) { lock (gate) foreach (var k in links.Values) if (k.Target == target) return k.Host; return null; }
  public static string TargetOf(string serial) { lock (gate) { Link k; return links.TryGetValue(serial, out k) ? k.Target : null; } }

  // ---- Suche: letzte Adresse, Standardgateways (Hotspot des Geraets selbst), dann das eigene private Netz
  public static System.Collections.Generic.List<string> Gateways() {
    var r = new System.Collections.Generic.List<string>();
    try {
      foreach (var n in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
        if (n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up) foreach (var g in n.GetIPProperties().GatewayAddresses)
          if (g.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && g.Address.ToString() != "0.0.0.0" && !r.Contains(g.Address.ToString())) r.Add(g.Address.ToString());
    } catch { }
    return r;
  }
  static System.DateTime lastSweep = System.DateTime.MinValue;
  static System.Collections.Generic.List<string> Sweep() {
    var hit = new System.Collections.Generic.List<string>(); lock (gate) { if ((System.DateTime.UtcNow - lastSweep).TotalSeconds < 12) return hit; lastSweep = System.DateTime.UtcNow; }
    var nets = new System.Collections.Generic.HashSet<string>();
    foreach (string g in Gateways()) { string[] b = g.Split('.'); if (b[0] == "10" || b[0] == "192" && b[1] == "168" || b[0] == "172" && int.Parse(b[1]) >= 16 && int.Parse(b[1]) < 32) nets.Add(b[0] + "." + b[1] + "." + b[2] + "."); }
    foreach (string net in nets) {
      var all = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, System.Net.Sockets.TcpClient>>(); var ok = new System.Collections.Concurrent.ConcurrentQueue<string>();
      for (int i = 1; i < 255; i++) {
        string ip = net + i; var c = new System.Net.Sockets.TcpClient(); all.Add(new System.Collections.Generic.KeyValuePair<string, System.Net.Sockets.TcpClient>(ip, c));
        try { c.ConnectAsync(ip, Port).ContinueWith(x => { if (x.Exception == null) ok.Enqueue(ip); }); } catch { }
      }
      System.Threading.Thread.Sleep(1300); foreach (var x in all) x.Value.Close(); hit.AddRange(ok);
    }
    return hit;
  }
  // Findet das Geraet und liefert das Ziel fuer adb (127.0.0.1:<Port>), noch ohne "adb connect". null: nicht da.
  public static string Open(string serial, System.Collections.Generic.IEnumerable<string> hints, bool sweep) {
    if (!Known(serial)) return null;
    var hosts = new System.Collections.Generic.List<string>(); if (LastHost(serial) != "") hosts.Add(LastHost(serial)); hosts.AddRange(hints); hosts.AddRange(Gateways());
    string h = FirstOf(serial, hosts); if (h == null && sweep) h = FirstOf(serial, Sweep()); if (h == null) return null;
    Keep(serial, h); return LinkFor(serial, h).Target;
  }
  static string FirstOf(string serial, System.Collections.Generic.IEnumerable<string> hosts) {
    var all = System.Linq.Enumerable.ToList(System.Linq.Enumerable.Select(System.Linq.Enumerable.Distinct(System.Linq.Enumerable.Where(hosts, x => x != "" && x != "127.0.0.1")),
      x => new { x, t = System.Threading.Tasks.Task.Factory.StartNew(() => Ping(serial, x, 1200), System.Threading.Tasks.TaskCreationOptions.LongRunning) }));
    while (all.Count > 0) {      // wer zuerst richtig antwortet; tote Adressen halten nicht auf
      System.Threading.Tasks.Task.WaitAny(System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Select(all, a => (System.Threading.Tasks.Task)a.t)));
      foreach (var a in all) if (a.t.IsCompleted && a.t.Result) return a.x;
      all.RemoveAll(a => a.t.IsCompleted);
    }
    return null;
  }

  // ---- Einrichten ueber eine schon sichere Verbindung (Debugging ueber WLAN oder USB). "bereit": laeuft; "neu": adb am Geraet startet neu,
  // danach neu verbinden und noch einmal aufrufen; "besetzt": spaeter; sonst eine Fehlermeldung.
  public static string Setup(string serial, string target) {
    if (!Secure(target)) return "unsicherer Weg";
    using (var m = new System.Threading.Mutex(false, @"Local\AdbTunnelSetup")) {
      try { if (!m.WaitOne(20000)) return "besetzt"; } catch (System.Threading.AbandonedMutexException) { }
      try {
        string at = "-s " + target + " "; if (Local(target)) return "bereit";
        string s = Adb(at + "shell \"echo @tcp=$(getprop service.adb.tcp.port)@usb=$(settings get global adb_enabled)@cast=$(pgrep -f com.genymobile.scrcpy.[S]erver | wc -l)@; ip -4 -o addr show; echo @cert=$(base64 " + Remote + "/device.cer 2>/dev/null | tr -d '\\n')@\"", 8000);
        System.Func<string, string> field = n => System.Text.RegularExpressions.Regex.Match(s, "@" + n + "=([^@]*)@").Groups[1].Value.Trim();
        var mt = System.Text.RegularExpressions.Regex.Match(s, "@tcp=([^@]*)@usb=([^@]*)@cast=([^@]*)@"); if (!mt.Success) return "keine Antwort";
        var ips = new System.Collections.Generic.List<string>(); if (target.Contains(":")) ips.Add(target.Split(':')[0]);
        foreach (System.Text.RegularExpressions.Match x in System.Text.RegularExpressions.Regex.Matches(s, @"\d+: (?:wlan|ap_|softap|swlan)\S*\s+inet (\d+\.\d+\.\d+\.\d+)/")) ips.Add(x.Groups[1].Value);
        string cert = field("cert"), up = null; byte[] pin = Pin(serial);
        if (pin != null && cert == System.Convert.ToBase64String(pin)) { up = FirstOf(serial, ips); if (up != null) { Keep(serial, up); return "bereit"; } }
        if (mt.Groups[2].Value.Trim() != "1") return "USB-Debugging ist aus";
        if (mt.Groups[1].Value.Trim() != "5555") {
          if (mt.Groups[3].Value.Trim() != "0") return "besetzt";      // ein laufendes Bild wuerde abreissen
          Adb(at + "tcpip 5555", 8000); return "neu";
        }
        Adb(at + "shell \"mkdir -p -m 700 " + Remote + " " + Remote + "/clients; chmod 700 " + Remote + "\"", 5000);
        string tmp = System.IO.Path.Combine(Dir, "neu-" + System.Guid.NewGuid().ToString("N"));
        try {
          var me = Mine(); System.IO.File.WriteAllBytes(tmp, me.RawData); Adb(at + "push \"" + tmp + "\" " + Remote + "/clients/" + me.Thumbprint + ".cer", 8000);
          if (cert == "") {      // Schluessel des Geraets: hier erzeugt, nur ueber die sichere Verbindung uebertragen, am PC nicht aufgehoben
            byte[] pfx = NewCert("AdbTunnel " + serial, "tunnel"); var c = new System.Security.Cryptography.X509Certificates.X509Certificate2(pfx, "tunnel"); cert = System.Convert.ToBase64String(c.RawData);
            System.IO.File.WriteAllBytes(tmp, pfx); Adb(at + "push \"" + tmp + "\" " + Remote + "/device.p12", 8000);
            System.IO.File.WriteAllBytes(tmp, c.RawData); Adb(at + "push \"" + tmp + "\" " + Remote + "/device.cer", 8000);
          }
        } finally { try { System.IO.File.Delete(tmp); } catch { } }
        System.IO.File.WriteAllBytes(FileOf(serial, ".cer"), System.Convert.FromBase64String(cert));
        Adb(at + "push \"" + Dex + "\" " + Remote + "/tunnel.dex", 8000);
        string r; Adb(at + "shell \"cd " + Remote + "; chmod 600 device.* clients/*; chmod 400 tunnel.dex\"", 8000);
        Adb(at + "shell \"pkill -f '[T]unnel " + Remote + "'\"", 5000); System.Threading.Thread.Sleep(300);
        r = Adb(at + "shell \"CLASSPATH=" + Remote + "/tunnel.dex setsid app_process / Tunnel " + Remote + " " + Port + " " + serial + " >" + Remote + "/log.txt 2>&1 </dev/null & sleep 1.5; cat " + Remote + "/log.txt\"", 10000);
        for (int i = 0; i < 6; i++) { up = FirstOf(serial, ips); if (up != null) { Keep(serial, up); Log("Tunnel eingerichtet: " + up); return "bereit"; } System.Threading.Thread.Sleep(500); }
        return "Hilfsprogramm antwortet nicht: " + r.Trim();
      } catch (System.Exception ex) { return ex.Message; } finally { m.ReleaseMutex(); }
    }
  }
}
