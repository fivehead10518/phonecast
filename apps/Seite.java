// Welche Webseite zeigt die App, die am Handy gerade vorne ist? Laeuft als Shell-Programm am Handy (app_process), es wird nichts installiert.
// Android fragt dafuer die App selbst (onProvideAssistContent), wie fuer den Link in der Uebersicht der letzten Apps.
// Aufruf: Seite <Paket,Paket,...>. Ausgabe nur bei Aenderung: "@Paket Adresse", ohne Adresse "@Paket -". Nichts wird gespeichert.
// Endet die Verbindung zum PC (Eingabe zu Ende), endet auch das Programm.
import android.os.Bundle;
import java.lang.reflect.Field;
import java.lang.reflect.Method;
import java.util.Arrays;
import java.util.HashMap;
import java.util.HashSet;
import java.util.List;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.TimeUnit;

public class Seite {
  static Object atm, power; static Method tasks, ask, awake;

  static Method find(String cls, String name) throws Exception {
    for (Method m : Class.forName(cls).getMethods()) if (m.getName().equals(name)) return m;
    throw new NoSuchMethodException(name);
  }
  // Aufgabe und Paket, die auf dem Handy-Bildschirm vorne sind (Paket, mit dem sie begann: Gemini laeuft in der Google-App); null: Bildschirm aus oder nichts Passendes
  static Object[] front() throws Exception {
    if (!(Boolean) awake.invoke(power)) return null;
    Class<?>[] p = tasks.getParameterTypes(); Object[] v = new Object[p.length];
    for (int i = 0; i < p.length; i++) v[i] = p[i] == int.class ? (Object) (i == 0 ? (p.length > 3 ? 1 : 10) : 0) : (Object) false;
    for (Object t : (List<?>) tasks.invoke(atm, v)) {
      Class<?> c = t.getClass(); if (c.getField("displayId").getInt(t) != 0) continue;
      Object start = c.getField("baseIntent").get(t), top = start == null ? null : start.getClass().getMethod("getComponent").invoke(start);
      if (top == null) top = c.getField("topActivity").get(t); if (top == null || !c.getField("isVisible").getBoolean(t)) return null;
      return new Object[] { c.getField("taskId").getInt(t), top.getClass().getMethod("getPackageName").invoke(top) };
    }
    return null;
  }
  // null: keine Antwort, "-": keine Webadresse
  static String page(int task) throws Exception {
    final CountDownLatch done = new CountDownLatch(1); final String[] got = { null };
    android.app.IAssistDataReceiver.Stub r = new android.app.IAssistDataReceiver.Stub() {
      public void onHandleAssistData(Bundle b) {
        try {
          Object c = b == null ? null : b.get("content"); Object u = c == null ? null : c.getClass().getMethod("getWebUri").invoke(c);
          String s = u == null ? "" : u.toString(); got[0] = s.matches("https?://\\S+") ? s : "-";
        } catch (Throwable t) { }
        done.countDown();
      }
      public void onHandleAssistScreenshot(android.graphics.Bitmap b) { }
    };
    Class<?>[] p = ask.getParameterTypes(); Object[] v = new Object[p.length]; boolean named = false;
    for (int i = 0; i < p.length; i++) {
      if (p[i] == int.class) v[i] = task; else if (p[i] == boolean.class) v[i] = false;
      else if (p[i] == String.class) { v[i] = named ? null : "com.android.shell"; named = true; } else v[i] = r;
    }
    if (!(Boolean) ask.invoke(atm, v)) return null; done.await(3, TimeUnit.SECONDS); return got[0];
  }
  public static void main(String[] a) throws Exception {
    Thread end = new Thread() { public void run() { try { while (System.in.read() >= 0) { } } catch (Exception e) { } Runtime.getRuntime().halt(0); } }; end.setDaemon(true); end.start();
    atm = Class.forName("android.app.ActivityTaskManager").getMethod("getService").invoke(null);
    tasks = find("android.app.IActivityTaskManager", "getTasks"); ask = find("android.app.IActivityTaskManager", "requestAssistDataForTask"); awake = find("android.os.IPowerManager", "isInteractive");
    Object b = Class.forName("android.os.ServiceManager").getMethod("getService", String.class).invoke(null, "power");
    power = Class.forName("android.os.IPowerManager$Stub").getMethod("asInterface", Class.forName("android.os.IBinder")).invoke(null, b);
    HashSet<String> ok = new HashSet<String>(Arrays.asList(a[0].split(","))); HashMap<String, String> last = new HashMap<String, String>();
    System.out.println("@bereit"); System.out.flush();
    Object task = null; int n = 0;      // jede Frage kostet Rechenzeit: nach einem App-Wechsel dreimal schnell hintereinander, danach nur noch alle 6 Sekunden
    while (true) {
      try {
        Object[] f = front(); if (f == null || !f[0].equals(task)) { task = f == null ? null : f[0]; n = 0; }
        if (f != null && ok.contains(f[1]) && (++n <= 3 || n % 4 == 0)) {
          String s = page((Integer) f[0]); Object[] g = front();      // mitten im Wechsel antwortet die App leer: nur werten, wenn sie danach noch vorne ist
          if (s != null && g != null && g[0].equals(f[0]) && !s.equals(last.get(f[1]))) { last.put((String) f[1], s); System.out.println("@" + f[1] + " " + s); System.out.flush(); }
        }
      } catch (Throwable t) { }
      Thread.sleep(1500);
    }
  }
}
