// Zwischenstueck in der lokalen Verbindung zwischen scrcpy und dem Handy (nur 127.0.0.1).
// scrcpy meldet die Fenstergroesse 1:1 in PC-Pixeln ans Handy. Der virtuelle Bildschirm soll aber die Dichte des Handys haben, also mehr Pixel:
// nur diese eine Meldung (RESIZE_DISPLAY) wird umgerechnet, alles andere geht unveraendert durch.
using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;

class SizeLink
{
    readonly TcpListener listener; readonly Func<int, int, int[]> scale; readonly object gate = new object(); NetworkStream control; volatile bool closed;
    public readonly int Port, AdbPort;
    public SizeLink(Func<int, int, int[]> scale)
    {
        this.scale = scale; listener = new TcpListener(IPAddress.Loopback, 0); listener.Start(); Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var t = new TcpListener(IPAddress.Loopback, 0); t.Start(); AdbPort = ((IPEndPoint)t.LocalEndpoint).Port; t.Stop();
        Run(delegate { while (!closed) { TcpClient c = listener.AcceptTcpClient(); Run(delegate { Serve(c); }); } });
    }
    static void Run(Action a) { new Thread(delegate() { try { a(); } catch { } }) { IsBackground = true }.Start(); }
    public void Close() { closed = true; try { listener.Stop(); } catch { } }

    void Serve(TcpClient c)
    {
        var s = new TcpClient();
        try
        {
            s.Connect(IPAddress.Loopback, AdbPort); c.NoDelay = s.NoDelay = true; NetworkStream a = c.GetStream(), b = s.GetStream();
            Run(delegate { try { Up(a, b); } finally { c.Close(); s.Close(); } });
            var buf = new byte[1 << 16]; int n; var v = new Video(this); while ((n = b.Read(buf, 0, buf.Length)) > 0) { while (v.Is && Held && !closed) Thread.Sleep(5); a.Write(buf, 0, n); v.Read(buf, n); }
        }
        finally { c.Close(); s.Close(); }
    }
    // Wann hat das Handy zuletzt eine neue Bildgroesse gemeldet, und kam danach schon ein Bild?
    // Bild anhalten: scrcpy zeigt dann weiter das letzte. Laesst nach 1,5 s von selbst los.
    long holdUntil; bool Held { get { return DateTime.UtcNow.Ticks < Interlocked.Read(ref holdUntil); } }
    public void Hold(bool on) { Interlocked.Exchange(ref holdUntil, on ? DateTime.UtcNow.AddMilliseconds(1500).Ticks : 0); }
    long sizeAt, frameAt, newest, real; volatile bool empty;
    public DateTime Newest { get { return new DateTime(Interlocked.Read(ref newest), DateTimeKind.Utc); } }      // letztes Bild ueberhaupt
    public DateTime Real { get { return new DateTime(Interlocked.Read(ref real), DateTimeKind.Utc); } }      // letztes Bild mit Inhalt: ein leerer Bildschirm schickt nur Bilder um 100 Byte (gemessen)
    public DateTime SizeAt { get { return new DateTime(Interlocked.Read(ref sizeAt), DateTimeKind.Utc); } }
    public bool Empty { get { return empty || (DateTime.UtcNow.Ticks - Interlocked.Read(ref frameAt)) < TimeSpan.TicksPerSecond * 3 / 2; } }      // das erste Bild muss noch entpackt und gezeichnet werden
    // Liest im Videostrom mit (scrcpy 5.1): 1 + 64 + 4 Byte Vorspann, dann Koepfe zu 12 Byte; Bit 7 = neue Groesse (ohne Inhalt), Bit 6 = nur Einstellungen, sonst ein Bild
    class Video
    {
        readonly SizeLink link; readonly byte[] head = new byte[12]; int have, lead; long skip; bool off;
        public Video(SizeLink l) { link = l; }
        public bool Is { get { return lead >= 69 && !off; } }
        public void Read(byte[] b, int n)
        {
            for (int i = 0; i < n && !off; )
            {
                if (lead < 69) { if (lead == 65 && b[i] != 'h' && b[i] != 'a' || lead == 0 && b[i] != 0) off = true; lead++; i++; continue; }
                if (skip > 0) { int k = (int)Math.Min(skip, n - i); skip -= k; i += k; continue; }
                head[have++] = b[i++]; if (have < 12) continue; have = 0;
                if ((head[0] & 0x80) != 0) { link.empty = true; Interlocked.Exchange(ref link.sizeAt, DateTime.UtcNow.Ticks); continue; }
                skip = (uint)Int(head, 8); if ((head[0] & 0x40) == 0) { Interlocked.Exchange(ref link.newest, DateTime.UtcNow.Ticks); if (skip > 1500) Interlocked.Exchange(ref link.real, DateTime.UtcNow.Ticks); }
                if ((head[0] & 0x40) == 0 && link.empty) { Interlocked.Exchange(ref link.frameAt, DateTime.UtcNow.Ticks); link.empty = false; }
            }
        }
    }
    // Steuernachrichten einzeln weitergeben (nur die Steuerverbindung sendet ueberhaupt zum Handy)
    void Up(NetworkStream a, NetworkStream b)
    {
        var buf = new byte[1 << 19]; int have = 0, n;
        while ((n = a.Read(buf, have, buf.Length - have)) > 0)
        {
            have += n; int at = 0;
            while (at < have)
            {
                int len = Length(buf, at, have - at); if (len < 0) { Tools.Log("Leitung: unbekannte Nachricht " + buf[at]); lock (gate) { control = null; b.Write(buf, at, have - at); } Pass(a, b); return; }
                if (len == 0 || len > have - at) break;
                if (buf[at] == 21) { int[] z = scale(buf[at + 1] << 8 | buf[at + 2], buf[at + 3] << 8 | buf[at + 4]); Put(buf, at, z[0], z[1]); }
                lock (gate) { control = b; b.Write(buf, at, len); }
                at += len;
            }
            Buffer.BlockCopy(buf, at, buf, 0, have - at); have -= at;
        }
    }
    static void Pass(NetworkStream a, NetworkStream b) { var buf = new byte[1 << 16]; int n; while ((n = a.Read(buf, 0, buf.Length)) > 0) b.Write(buf, 0, n); }
    static void Put(byte[] m, int i, int w, int h) { m[i] = 21; m[i + 1] = (byte)(w >> 8); m[i + 2] = (byte)w; m[i + 3] = (byte)(h >> 8); m[i + 4] = (byte)h; }
    // Groesse selbst melden, z. B. wenn das Fenster auf einen Monitor mit anderer Skalierung wandert
    public bool Send(int w, int h) { var m = new byte[5]; Put(m, 0, w, h); lock (gate) { if (control == null) return false; try { control.Write(m, 0, 5); return true; } catch { return false; } } }

    // Laenge einer Nachricht nach scrcpy 5.1 (control_msg.c); 0: noch nicht vollstaendig, -1: unbekannt
    static int Length(byte[] b, int i, int have)
    {
        switch (b[i])
        {
            case 0: return 14;
            case 1: case 22: return have < 5 ? 0 : 5 + Int(b, i + 1);
            case 2: return 32;
            case 3: return 21;
            case 4: case 8: case 10: case 18: return 2;
            case 5: case 6: case 7: case 11: case 15: case 17: case 19: case 20: return 1;
            case 9: return have < 14 ? 0 : 14 + Int(b, i + 10);
            case 12: { if (have < 8) return 0; int n = 8 + b[i + 7]; return have < n + 2 ? 0 : n + 2 + (b[i + n] << 8 | b[i + n + 1]); }
            case 13: return have < 5 ? 0 : 5 + (b[i + 3] << 8 | b[i + 4]);
            case 14: return 3;
            case 16: return have < 2 ? 0 : 2 + b[i + 1];
            case 21: return 5;
            default: return -1;
        }
    }
    static int Int(byte[] b, int i) { return b[i] << 24 | b[i + 1] << 16 | b[i + 2] << 8 | b[i + 3]; }
}
