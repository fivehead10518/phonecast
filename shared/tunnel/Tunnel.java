// Verschluesselter Tunnel zu adb, laeuft am Android-Geraet per app_process (keine App). Baustein von Phonecast und Mouse Bridge for Android.
// Nimmt nur TLS-Verbindungen von PCs an, deren Zertifikat in <Ordner>/clients liegt, und reicht sie an adb im Geraet weiter (127.0.0.1:5555).
// Bauen: siehe bauen.ps1. Aufruf: CLASSPATH=tunnel.dex app_process / Tunnel <Ordner> <Port> <Seriennummer>
import java.io.*;
import java.net.*;
import java.nio.file.*;
import java.security.*;
import java.security.cert.*;
import java.util.Arrays;
import java.util.concurrent.Semaphore;
import javax.net.ssl.*;

public class Tunnel {
    static final int VERSION = 1, ADB = 5555;
    static final Semaphore open = new Semaphore(32);

    public static void main(String[] a) throws Exception {
        final File dir = new File(a[0]); final int port = Integer.parseInt(a[1]); final String serial = a[2];
        KeyStore ks = KeyStore.getInstance("PKCS12"); char[] pw = "tunnel".toCharArray();      // Schutz ist das Dateirecht: nur adb darf lesen
        try (InputStream i = new FileInputStream(new File(dir, "device.p12"))) { ks.load(i, pw); }
        KeyManagerFactory km = KeyManagerFactory.getInstance(KeyManagerFactory.getDefaultAlgorithm()); km.init(ks, pw);
        X509TrustManager only = new X509TrustManager() {
            public void checkClientTrusted(X509Certificate[] c, String t) throws CertificateException {
                File[] l = new File(dir, "clients").listFiles();
                if (c != null && c.length > 0 && l != null) for (File f : l) try { if (MessageDigest.isEqual(Files.readAllBytes(f.toPath()), c[0].getEncoded())) return; } catch (IOException e) { }
                throw new CertificateException("PC nicht zugelassen");
            }
            public void checkServerTrusted(X509Certificate[] c, String t) throws CertificateException { throw new CertificateException(); }
            public X509Certificate[] getAcceptedIssuers() { return new X509Certificate[0]; }
        };
        SSLContext ctx = SSLContext.getInstance("TLS"); ctx.init(km.getKeyManagers(), new TrustManager[] { only }, null);
        final SSLSocketFactory tls = ctx.getSocketFactory();
        ServerSocket srv = new ServerSocket(); srv.setReuseAddress(true); srv.bind(new InetSocketAddress(port), 64);
        System.out.println("bereit");
        while (true) {
            final Socket raw;
            try { raw = srv.accept(); } catch (IOException e) { Thread.sleep(200); continue; }
            if (!open.tryAcquire()) { close(raw); continue; }
            Thread t = new Thread() { public void run() { try { serve(raw, tls, serial); } catch (Throwable e) { } finally { close(raw); open.release(); } } };
            t.setDaemon(true); t.start();
        }
    }

    static void serve(Socket raw, SSLSocketFactory tls, String serial) throws Exception {
        raw.setTcpNoDelay(true); raw.setSoTimeout(5000); watch(raw);
        SSLSocket s = (SSLSocket) tls.createSocket(raw, null, raw.getPort(), true);
        s.setUseClientMode(false); s.setNeedClientAuth(true);
        s.setEnabledProtocols(Arrays.stream(s.getSupportedProtocols()).filter(p -> p.equals("TLSv1.2") || p.equals("TLSv1.3")).toArray(String[]::new));
        s.startHandshake();
        InputStream in = s.getInputStream(); OutputStream out = s.getOutputStream();
        int what = in.read();
        if (what == 'P') {      // Nachfrage: wer ist da, und antwortet adb?
            boolean adb; try (Socket x = new Socket()) { x.connect(new InetSocketAddress("127.0.0.1", ADB), 1000); adb = true; } catch (IOException e) { adb = false; }
            out.write(("TUNNEL " + VERSION + " " + serial + " " + (adb ? "adb" : "-") + "\n").getBytes("US-ASCII")); out.flush(); s.close(); return;
        }
        if (what != 'C') { s.close(); return; }
        final Socket d = new Socket(); 
        try {
            d.connect(new InetSocketAddress("127.0.0.1", ADB), 2000); d.setTcpNoDelay(true); raw.setSoTimeout(0); s.setSoTimeout(0);
            final InputStream di = d.getInputStream();
            Thread down = new Thread() { public void run() { try { copy(di, out); } catch (Throwable e) { } finally { close(d); close(raw); } } };
            down.setDaemon(true); down.start(); copy(in, d.getOutputStream());
        } finally { close(d); close(raw); }
    }
    static void copy(InputStream i, OutputStream o) throws IOException { byte[] b = new byte[1 << 16]; int n; while ((n = i.read(b)) > 0) { o.write(b, 0, n); o.flush(); } }
    static void close(Closeable c) { try { c.close(); } catch (IOException e) { } }

    // Verschwindet der PC ohne Abschied, die Verbindung nach etwa 10 s aufgeben (Java selbst kennt nur Stunden)
    static void watch(Socket s) {
        try {
            s.setKeepAlive(true);
            Object p = Class.forName("android.os.ParcelFileDescriptor").getMethod("fromSocket", Socket.class).invoke(null, s);
            FileDescriptor fd = (FileDescriptor) p.getClass().getMethod("getFileDescriptor").invoke(p);
            java.lang.reflect.Method m = Class.forName("android.system.Os").getMethod("setsockoptInt", FileDescriptor.class, int.class, int.class, int.class);
            int[][] o = { { 4, 4 }, { 5, 2 }, { 6, 3 }, { 18, 10000 } };      // KEEPIDLE, KEEPINTVL, KEEPCNT, USER_TIMEOUT
            for (int[] x : o) m.invoke(null, fd, 6, x[0], x[1]);
            ((Closeable) p).close();
        } catch (Throwable e) { }
    }
}
