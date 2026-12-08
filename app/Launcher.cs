// Android Screen Mirror - Starter (ersetzt das fruehere VBScript)
// Startet AndroidScreenMirror.ps1 ohne sichtbares Konsolenfenster. Das eingebettete Manifest
// (shared\app.manifest) dient dem Skript zugleich als Quelle fuer Common Controls 6 (Aufgabendialog).
// Build: siehe source\build.ps1
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;

[assembly: AssemblyTitle("Android Screen Mirror")]
[assembly: AssemblyProduct("Android Screen Mirror")]
[assembly: AssemblyVersion("1.0.4.0")]
[assembly: AssemblyFileVersion("1.0.4.0")]

static class Launcher
{
    [STAThread]
    static int Main()
    {
        string dir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
        string script = Path.Combine(dir, "AndroidScreenMirror.ps1");
        string ps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),
                                 @"WindowsPowerShell\v1.0\powershell.exe");

        var psi = new ProcessStartInfo(ps,
            "-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + script + "\"")
        {
            WorkingDirectory = dir,
            UseShellExecute = false,
            CreateNoWindow = true      // kein Konsolenfenster
        };
        Process.Start(psi);
        return 0;
    }
}
