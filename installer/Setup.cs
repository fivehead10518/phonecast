// Installer fuer Phonecast (gleiches Muster wie Mouse Bridge for Android).
// Oberflaeche: ausschliesslich der Windows-Aufgabendialog (siehe shared\Native.cs).
// Installation pro Benutzer, ohne Administratorrechte, mit Eintrag unter "Installierte Apps".
//
//   Setup.exe                    installieren (erwartet den Ordner "app" daneben)
//   Setup.exe /quiet             still installieren
//   Setup.exe /uninstall         deinstallieren (so ruft Windows es auf)
//   Setup.exe /uninstall /quiet  still deinstallieren (Einstellungen bleiben erhalten)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using Microsoft.Win32;
using WinNative;

[assembly: AssemblyTitle("Phonecast Setup")]
[assembly: AssemblyDescription("Phonecast Setup")]
[assembly: AssemblyProduct("Phonecast")]
[assembly: AssemblyVersion("2.0.2.0")]
[assembly: AssemblyFileVersion("2.0.2.0")]
[assembly: AssemblyInformationalVersion("2.0.2")]

namespace AppSetup
{
    // ================================================================== App-spezifischer Teil
    static class App
    {
        public const string Id = "Phonecast";              // Ordner, Registry, App-ID
        public const string Name = "Phonecast";       // Anzeigename (Startmenue, Taskleiste, Apps)
        public static readonly string[] OldIds = { "ScreenMirrorForAndroid", "AndroidScreenMirror" }, OldNames = { "Screen Mirror for Android", "Android Screen Mirror" };   // 2.0.0 und bis 1.0.8
        public const string Version = "2.0.2";
        public const string Publisher = "Phonecast";
        public const string Exe = "Phonecast.exe";       // Starter im Installationsordner

        public static string Description
        {
            get
            {
                return Lang.T(
                    "Zeigt den Bildschirm Ihres Android-Geräts in einem Fenster auf diesem PC an – per WLAN oder USB. " +
                    "Die App wird nur für Ihr Benutzerkonto installiert und benötigt keine Administratorrechte.",
                    "Shows the screen of your Android device in a window on this PC – over Wi-Fi or USB. " +
                    "It's installed for your user account only and doesn't need administrator rights.") + "\n\n" + Lang.T(
                    "Neu in 2.0: Jede App Ihres Handys erscheint im Startmenü und öffnet sich in einem eigenen Fenster.",
                    "New in 2.0: every app on your phone appears in the Start menu and opens in its own window.");
            }
        }

        // Eine Option als Kontrollkaestchen auf der ersten Seite
        public static string OptionText { get { return Lang.T("Verknüpfung auf dem Desktop erstellen", "Create a desktop shortcut"); } }
        public static bool OptionDefault { get { return false; } }
        public static bool OptionCurrent() { return File.Exists(DesktopLink) || OldDesktopLinks.Any(File.Exists); }
        public static void ApplyOption(bool on)
        {
            if (on) AppModel.CreateShortcut(DesktopLink, Setup.LauncherPath, null, Setup.InstallDir, Setup.LauncherPath, Name, Id);
            else if (File.Exists(DesktopLink)) File.Delete(DesktopLink);
        }
        public static void RemoveOption() { if (File.Exists(DesktopLink)) File.Delete(DesktopLink); }
        public static string[] OldDesktopLinks { get { return OldNames.Select(n => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), n + ".lnk")).ToArray(); } }
        static string DesktopLink { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Name + ".lnk"); } }

        public static string DoneText
        {
            get
            {
                return Lang.T(
                    "Sie finden die App unter „Alle Apps“ im Startmenü. Zum Anheften an die Taskleiste: rechte Maustaste auf den Eintrag › „An Taskleiste anheften“.\n\n" +
                    "Beim ersten Start: Schalten Sie in den Entwickleroptionen Ihres Android-Geräts „USB-Debugging“ ein und schließen Sie das Gerät einmal per USB-Kabel an. Danach verbindet sich die App auch per WLAN.",
                    "You'll find the app under \"All apps\" in the Start menu. To pin it to the taskbar: right-click the entry › \"Pin to taskbar\".\n\n" +
                    "On first start: turn on \"USB debugging\" in the developer options of your Android device and connect the device once with a USB cable. After that, the app also connects over Wi-Fi.") + "\n\n" + Lang.T(
                    "Sobald Ihr Handy verbunden ist, erscheinen seine Apps unter „Alle Apps“ in der Kategorie „Telefon“. Das Handysymbol im Infobereich zeigt, ob das Handy verbunden ist.",
                    "As soon as your phone is connected, its apps appear under \"All apps\" in the \"Phone\" category. The phone icon in the notification area shows whether the phone is connected.");
            }
        }
        public static string KeptText { get { return Lang.T("Ihre Einstellungen sind erhalten geblieben.", "Your settings have been kept."); } }
        public static string UninstallText
        {
            get
            {
                return Lang.T("Entfernt das Programm, die Einträge im Startmenü (auch die der Apps Ihres Handys) und die Desktop-Verknüpfung.",
                              "This removes the program, its Start menu entries (including those of your phone's apps) and its desktop shortcut.");
            }
        }
        public static string DeleteSettingsText { get { return Lang.T("Auch Einstellungen löschen (gemerktes Gerät)", "Also delete settings (remembered device)"); } }
        public static string UninstalledText
        {
            get
            {
                return Lang.T(
                    "Ein an die Taskleiste angeheftetes Symbol entfernen Sie mit rechter Maustaste › „Von Taskleiste lösen“.\n\n" +
                    "Wenn Sie die App nicht mehr verwenden, können Sie „USB-Debugging“ und die Entwickleroptionen auf Ihrem Android-Gerät wieder ausschalten.",
                    "To remove an icon pinned to the taskbar: right-click it › \"Unpin from taskbar\".\n\n" +
                    "If you no longer use the app, you can turn off \"USB debugging\" and the developer options on your Android device.");
            }
        }
    }

    // ================================================================== Gemeinsamer Teil (beide Apps gleich)
    static class Setup
    {
        public static readonly string InstallDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", App.Id);
        public static string LauncherPath { get { return Path.Combine(InstallDir, App.Exe); } }
        static readonly string SelfPath = Assembly.GetExecutingAssembly().Location;
        static readonly string SelfDir = Path.GetDirectoryName(SelfPath);
        static readonly string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + App.Id;
        static readonly string StartMenuLink = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), App.Name + ".lnk");
        static readonly string SettingsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), App.Id);
        static readonly string LocalDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), App.Id);
        static readonly string LocalApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Startup = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
        // Installationen unter frueheren Namen (2.0.0, bis 1.0.8): werden beim Installieren uebernommen und entfernt
        static readonly string[] OldInstallDirs = App.OldIds.Select(i => Path.Combine(LocalApp, "Programs", i)).ToArray();
        static readonly string[] OldUninstallKeys = App.OldIds.Select(i => @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + i).ToArray();
        static readonly string[] OldStartMenuLinks = App.OldNames.Select(n => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), n + ".lnk")).ToArray();
        static readonly string[] OldSettingsDirs = App.OldIds.Select(i => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), i)).ToArray();
        static readonly string[] OldLocalDataDirs = App.OldIds.Select(i => Path.Combine(LocalApp, i)).ToArray();
        static string Title { get { return App.Name; } }
        // App-Fenster: eigenes Programm im Unterordner, startet mit Windows (Symbol im Infobereich, Eintraege im Startmenue)
        const string PhoneName = "PhonecastApps";
        static readonly string PhoneExe = Path.Combine(InstallDir, "apps", PhoneName + ".exe");
        static readonly string PhoneAutostart = Path.Combine(Startup, App.Name + ".lnk");
        static readonly string PhoneData = LocalDataDir;
        // Fruehere Fassungen der App-Fenster hatten eigene Namen, Ordner und Verknuepfungen: werden beim Installieren entfernt.
        static readonly string[] OldPhoneProcesses = { "Phonecast", "HandyApps" };
        static readonly string[] OldPhoneExes = { Path.Combine(OldInstallDirs[0], "phonecast", "Phonecast.exe"), Path.Combine(OldInstallDirs[0], "phone-apps", "HandyApps.exe"), Path.Combine(LocalApp, "Programs", "HandyApps", "HandyApps.exe") };
        static readonly string[] OldPhoneDirs = { Path.Combine(LocalApp, "Programs", "HandyApps") };
        static readonly string[] OldPhoneLinks = { Path.Combine(Startup, App.OldNames[0] + " - Phone apps.lnk"), Path.Combine(Startup, "Handy-Apps.lnk") };
        static readonly string[] OldPhoneData = { Path.Combine(LocalApp, "SmfaHandyApps") };

        [STAThread]
        static int Main(string[] args)
        {
            TaskDialog.IconSource = SelfPath;
            bool quiet = args.Any(a => a.Equals("/quiet", StringComparison.OrdinalIgnoreCase));
            bool uninstall = args.Any(a => a.Equals("/uninstall", StringComparison.OrdinalIgnoreCase))
                             || (args.Length == 0 && SamePath(SelfDir, InstallDir));
            try
            {
                return uninstall ? Uninstall(quiet) : Install(quiet);
            }
            catch (Exception ex)
            {
                if (!quiet) ShowError(Lang.T("Ein unerwarteter Fehler ist aufgetreten", "An unexpected error occurred"), ex.Message);
                return 1;
            }
        }

        // ------------------------------------------------------------------ Installieren
        static int Install(bool quiet)
        {
            string source = Path.Combine(SelfDir, "app");
            if (!File.Exists(Path.Combine(source, App.Exe)))
            {
                if (!quiet) ShowError(Lang.T("Die Installation ist fehlgeschlagen", "Installation failed"),
                    Lang.T("Die Programmdateien wurden nicht gefunden. Entpacken Sie zuerst das gesamte ZIP-Archiv und starten Sie Setup.exe dann aus dem entpackten Ordner.",
                           "The program files were not found. First extract the entire ZIP archive, then run Setup.exe from the extracted folder."));
                return 2;
            }
            bool installed = Registry.CurrentUser.OpenSubKey(UninstallKey) != null || OldUninstallKeys.Any(k => Registry.CurrentUser.OpenSubKey(k) != null);
            bool option = installed ? App.OptionCurrent() : App.OptionDefault;

            if (quiet) { DoInstall(source, option, null); return 0; }

            var done = new TaskDialogPage
            {
                Title = Title, Icon = TaskDialogIcon.App,
                Instruction = Lang.T(App.Name + " ist installiert", App.Name + " is installed"),
                Content = App.DoneText + (installed ? "\n\n" + App.KeptText : ""),
                VerificationText = Lang.T(App.Name + " jetzt starten", "Start " + App.Name + " now"),
                VerificationChecked = true,
                CommonButtons = TaskDialogButtons.Close
            };
            var first = new TaskDialogPage
            {
                Title = Title, Icon = TaskDialogIcon.App,
                Instruction = installed ? Lang.T(App.Name + " neu installieren?", "Reinstall " + App.Name + "?")
                                        : Lang.T(App.Name + " installieren?", "Install " + App.Name + "?"),
                Content = App.Description + (installed ? "\n\n" + Lang.T("Die vorhandene Installation wird ersetzt. Ihre Einstellungen bleiben erhalten.",
                                                                       "The existing installation will be replaced. Your settings are kept.") : ""),
                Footer = Lang.T("Speicherort: ", "Location: ") + InstallDir,
                VerificationText = App.OptionText, VerificationChecked = option,
                CommonButtons = TaskDialogButtons.Cancel, DefaultButton = 100
            };
            first.Buttons.Add(new TaskDialogButton(100, installed ? Lang.T("Neu installieren", "Reinstall") : Lang.T("Installieren", "Install")));
            first.OnButton = id =>
            {
                if (id != 100) return null;
                bool chosen = first.Verification;
                return new TaskDialogPage
                {
                    Title = Title, Icon = TaskDialogIcon.App, ProgressBar = true, AllowCancel = false,
                    Instruction = Lang.T(App.Name + " wird installiert", "Installing " + App.Name),
                    Content = Lang.T("Bitte warten …", "Please wait …"),
                    CommonButtons = TaskDialogButtons.Cancel,
                    Work = ctx =>
                    {
                        try { DoInstall(source, chosen, ctx); }
                        catch (Exception ex) { ctx.Navigate(ErrorPage(Lang.T("Die Installation ist fehlgeschlagen", "Installation failed"), ex.Message)); return; }
                        ctx.SetProgress(100);
                        Thread.Sleep(300);
                        ctx.Navigate(done);
                    }
                };
            };

            int result = TaskDialog.Show(first);
            if (result == TaskDialogButtons.IdClose && done.Verification && File.Exists(LauncherPath))
                Process.Start(new ProcessStartInfo(LauncherPath) { WorkingDirectory = InstallDir, UseShellExecute = true });
            return 0;
        }

        static void DoInstall(string source, bool option, TaskDialogContext ctx)
        {
            Progress(ctx, 5);
            // Ein von einer frueheren Deinstallation vorgemerktes Aufraeumen darf die neue Installation nicht loeschen
            using (var ro = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\RunOnce", true))
                if (ro != null) ro.DeleteValue(App.Id + "Cleanup", false);
            QuitPhoneApps(PhoneExe); foreach (string e in OldPhoneExes) QuitPhoneApps(e);
            StopOwnProcesses(false, InstallDir);
            foreach (string d in OldInstallDirs) StopOwnProcesses(false, d);
            StopOwnProcesses(false, OldPhoneDirs[0]);
            Directory.CreateDirectory(InstallDir);

            // Programmdateien kopieren (unveraenderte Dateien werden uebersprungen). app\arm64\ enthaelt die ARM64-Ausgabe
            // der scrcpy-Dateien, die sich unterscheiden: auf Windows on ARM (z. B. Snapdragon X) ersetzt sie die
            // x64-Dateien im Programmordner - nativ statt emuliert -, sonst wird sie nicht installiert. Der Programmordner
            // bleibt flach (kein arm64-Unterordner).
            var plan = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // Ziel -> Quelle
            string armDir = Path.Combine(source, "arm64");
            foreach (var f in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
                if (!f.StartsWith(armDir + "\\", StringComparison.OrdinalIgnoreCase))
                    plan[Path.Combine(InstallDir, f.Substring(source.Length).TrimStart('\\'))] = f;
            if (IsArm64() && Directory.Exists(armDir))
                foreach (var f in Directory.GetFiles(armDir)) plan[Path.Combine(InstallDir, Path.GetFileName(f))] = f;
            var wanted = new HashSet<string>(plan.Keys, StringComparer.OrdinalIgnoreCase);
            int done = 0;
            foreach (var kv in plan)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(kv.Key));
                CopyFile(kv.Value, kv.Key);
                Progress(ctx, 10 + 70 * (++done) / plan.Count);
            }
            // Setup.exe als Deinstallationsprogramm mitkopieren
            string uninstaller = Path.Combine(InstallDir, "Setup.exe");
            wanted.Add(uninstaller);
            if (!SamePath(SelfPath, uninstaller)) CopyFile(SelfPath, uninstaller);
            // Dateien einer alten Version entfernen
            foreach (var f in Directory.GetFiles(InstallDir, "*", SearchOption.AllDirectories))
                if (!wanted.Contains(f)) { try { File.Delete(f); } catch { } }

            Progress(ctx, 85);
            AppModel.CreateShortcut(StartMenuLink, LauncherPath, null, InstallDir, LauncherPath, App.Name, App.Id);
            App.ApplyOption(option);

            Progress(ctx, 95);
            using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", App.Name);
                k.SetValue("DisplayVersion", App.Version);
                k.SetValue("DisplayIcon", LauncherPath + ",0");
                k.SetValue("Publisher", App.Publisher);
                k.SetValue("InstallLocation", InstallDir);
                k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
                k.SetValue("EstimatedSize", (int)(DirSize(InstallDir) / 1024), RegistryValueKind.DWord);
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("UninstallString", "\"" + uninstaller + "\" /uninstall");
                k.SetValue("QuietUninstallString", "\"" + uninstaller + "\" /uninstall /quiet");
            }
            RemoveOldInstallation();
            RemovePhoneAppsTest();
            if (File.Exists(PhoneExe))
            {
                AppModel.CreateShortcut(PhoneAutostart, PhoneExe, null, Path.GetDirectoryName(PhoneExe), PhoneExe, App.Name, null);
                try { Process.Start(new ProcessStartInfo(PhoneExe) { WorkingDirectory = Path.GetDirectoryName(PhoneExe), UseShellExecute = false }); } catch { }
            }
        }

        // App-Fenster geordnet beenden (das Programm raeumt seine Fenster und Bildprozesse selbst auf)
        static void QuitPhoneApps(string exe)
        {
            if (!File.Exists(exe)) return;
            try { using (var p = Process.Start(new ProcessStartInfo(exe, "/quit") { UseShellExecute = false, CreateNoWindow = true })) p.WaitForExit(5000); } catch { }
            for (int i = 0; i < 50 && PhoneAppsRunning(exe); i++) Thread.Sleep(100);
        }
        static bool PhoneAppsRunning(string exe)
        {
            foreach (string n in new[] { PhoneName }.Concat(OldPhoneProcesses))
                foreach (var p in Process.GetProcessesByName(n))
                    try { if (SamePath(p.MainModule.FileName, exe)) return true; } catch { }
            return false;
        }
        static void RemovePhoneAppsTest()
        {
            foreach (string l in OldPhoneLinks) try { if (File.Exists(l)) File.Delete(l); } catch { }
            foreach (string d in OldPhoneDirs)
            {
                if (!Directory.Exists(d)) continue;
                foreach (var f in Directory.GetFiles(d, "*", SearchOption.AllDirectories)) { try { File.Delete(f); } catch { } }
                try { Directory.Delete(d, true); }
                catch
                {
                    using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\RunOnce"))
                        k.SetValue(App.Id + "Cleanup" + Path.GetFileName(d), "\"" + Path.Combine(Environment.SystemDirectory, "cmd.exe") + "\" /d /c rmdir /s /q \"" + d + "\"");
                }
            }
        }

        // Bis 1.0.8 hiess die App "Android Screen Mirror", in 2.0.0 "Screen Mirror for Android": Einstellungen
        // uebernehmen (der neuere Stand zuerst), die alten Eintraege entfernen. Erst am Ende, wenn die neue Installation vollstaendig ist.
        static void RemoveOldInstallation()
        {
            foreach (string old in OldSettingsDirs)
            {
                if (!Directory.Exists(old) || Directory.Exists(SettingsDir)) continue;
                try { Directory.Move(old, SettingsDir); }
                catch
                {
                    Directory.CreateDirectory(SettingsDir);
                    foreach (var f in Directory.GetFiles(old)) { try { File.Copy(f, Path.Combine(SettingsDir, Path.GetFileName(f)), true); } catch { } }
                }
            }
            foreach (var f in OldStartMenuLinks.Concat(App.OldDesktopLinks)) { try { if (File.Exists(f)) File.Delete(f); } catch { } }
            for (int i = 0; i < App.OldIds.Length; i++)
            {
                Registry.CurrentUser.DeleteSubKeyTree(OldUninstallKeys[i], false);
                string dir = OldInstallDirs[i];
                if (!Directory.Exists(dir)) continue;
                foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories)) { try { File.Delete(f); } catch { } }
                try { Directory.Delete(dir, true); }
                catch
                {
                    // adb.exe laeuft noch als gemeinsamer Server: Rest bei der naechsten Anmeldung entfernen
                    using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\RunOnce"))
                        k.SetValue(App.OldIds[i] + "Cleanup", "\"" + Path.Combine(Environment.SystemDirectory, "cmd.exe") + "\" /d /c rmdir /s /q \"" + dir + "\"");
                }
            }
        }

        // ------------------------------------------------------------------ Deinstallieren
        static int Uninstall(bool quiet)
        {
            if (quiet) { DoUninstall(false); ScheduleFolderRemoval(); return 0; }

            var done = new TaskDialogPage
            {
                Title = Title, Icon = TaskDialogIcon.App,
                Instruction = Lang.T(App.Name + " wurde deinstalliert", App.Name + " has been uninstalled"),
                Content = App.UninstalledText,
                CommonButtons = TaskDialogButtons.Close
            };
            var first = new TaskDialogPage
            {
                Title = Title, Icon = TaskDialogIcon.App,
                Instruction = Lang.T(App.Name + " deinstallieren?", "Uninstall " + App.Name + "?"),
                Content = App.UninstallText,
                VerificationText = App.DeleteSettingsText,
                CommonButtons = TaskDialogButtons.Cancel, DefaultButton = 101
            };
            first.Buttons.Add(new TaskDialogButton(101, Lang.T("Deinstallieren", "Uninstall")));
            bool ran = false;
            first.OnButton = id =>
            {
                if (id != 101) return null;
                bool deleteSettings = first.Verification;
                return new TaskDialogPage
                {
                    Title = Title, Icon = TaskDialogIcon.App, ProgressBar = true, AllowCancel = false,
                    Instruction = Lang.T(App.Name + " wird deinstalliert", "Uninstalling " + App.Name),
                    Content = Lang.T("Bitte warten …", "Please wait …"),
                    CommonButtons = TaskDialogButtons.Cancel,
                    Work = ctx =>
                    {
                        try { ctx.SetProgress(20); DoUninstall(deleteSettings); ran = true; }
                        catch (Exception ex) { ctx.Navigate(ErrorPage(Lang.T("Die Deinstallation ist fehlgeschlagen", "Uninstall failed"), ex.Message)); return; }
                        ctx.SetProgress(100);
                        Thread.Sleep(300);
                        ctx.Navigate(done);
                    }
                };
            };
            TaskDialog.Show(first);
            if (ran) ScheduleFolderRemoval();
            return 0;
        }

        static void DoUninstall(bool deleteSettings)
        {
            // adb nicht beenden: ein laufender adb-Server wird auch von anderen Programmen genutzt.
            // Bleibt adb.exe dadurch gesperrt, entfernt ScheduleFolderRemoval den Rest bei der naechsten Anmeldung.
            QuitPhoneApps(PhoneExe);
            if (File.Exists(PhoneExe))      // entfernt die Startmenue-Eintraege von Phonecast
                try { using (var p = Process.Start(new ProcessStartInfo(PhoneExe, "/clean") { UseShellExecute = false, CreateNoWindow = true })) p.WaitForExit(15000); } catch { }
            try { if (File.Exists(PhoneAutostart)) File.Delete(PhoneAutostart); } catch { }
            StopOwnProcesses(false, InstallDir);
            if (File.Exists(StartMenuLink)) File.Delete(StartMenuLink);
            App.RemoveOption();
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
            if (Directory.Exists(InstallDir))
                foreach (var f in Directory.GetFiles(InstallDir, "*", SearchOption.AllDirectories))
                    if (!SamePath(f, SelfPath)) { try { File.Delete(f); } catch { } }
            if (deleteSettings)
            {
                foreach (var d in new[] { SettingsDir, LocalDataDir }.Concat(OldPhoneData).Concat(OldLocalDataDirs).Concat(OldSettingsDirs))
                    if (Directory.Exists(d)) { try { Directory.Delete(d, true); } catch { } }
            }
        }

        // Installationsordner entfernen, nachdem sich Setup.exe beendet hat
        static void ScheduleFolderRemoval()
        {
            if (!Directory.Exists(InstallDir)) return;
            string rmdir = "rmdir /s /q \"" + InstallDir + "\"";
            // Falls noch eine Datei gesperrt ist (z. B. laufender adb-Server): bei der naechsten Anmeldung entfernen
            using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\RunOnce"))
                k.SetValue(App.Id + "Cleanup", "\"" + Path.Combine(Environment.SystemDirectory, "cmd.exe") + "\" /d /c " + rmdir);
            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                "/d /c ping -n 3 127.0.0.1 >nul & " + rmdir + " & if not exist \"" + InstallDir + "\" reg delete HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\RunOnce /v " + App.Id + "Cleanup /f")
            { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() };
            Process.Start(psi);
        }

        // ------------------------------------------------------------------ Hilfsfunktionen
        // Nur die EIGENEN Prozesse beenden (Programmdatei oder Befehlszeile im Installationsordner).
        // adb nur, wenn eine geaenderte adb.exe sonst nicht ersetzt werden kann: es ist ein gemeinsamer Server,
        // den auch andere Programme nutzen.
        static void StopOwnProcesses(bool includeAdb, string root)
        {
            int self = Process.GetCurrentProcess().Id;
            string dir = root.TrimEnd('\\') + "\\";
            using (var s = new ManagementObjectSearcher("SELECT ProcessId, ExecutablePath, CommandLine FROM Win32_Process"))
            {
                foreach (ManagementObject o in s.Get())
                {
                    int pid = Convert.ToInt32(o["ProcessId"]);
                    if (pid == self) continue;
                    string exe = (o["ExecutablePath"] as string) ?? "";
                    string cmd = (o["CommandLine"] as string) ?? "";
                    bool ours = exe.StartsWith(dir, StringComparison.OrdinalIgnoreCase) || cmd.IndexOf(dir, StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!ours) continue;
                    if (!includeAdb && Path.GetFileName(exe).Equals("adb.exe", StringComparison.OrdinalIgnoreCase)) continue;
                    try { var p = Process.GetProcessById(pid); p.Kill(); p.WaitForExit(3000); } catch { }
                }
            }
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern bool IsWow64Process2(IntPtr process, out ushort processMachine, out ushort nativeMachine);

        // Windows on ARM? IsWow64Process2 meldet die echte Prozessorarchitektur, auch wenn Setup selbst emuliert laeuft
        // (ab Windows 10 1709; sonst Umgebungsvariable). Im Zweifel x64 - das laeuft auch auf ARM (emuliert).
        static bool IsArm64()
        {
            try { ushort pm, nm; if (IsWow64Process2(Process.GetCurrentProcess().Handle, out pm, out nm)) return nm == 0xAA64; } catch { }
            string a = Environment.GetEnvironmentVariable("PROCESSOR_ARCHITEW6432") ?? Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE");
            return string.Equals(a, "ARM64", StringComparison.OrdinalIgnoreCase);
        }

        static void CopyFile(string src, string dest)
        {
            if (File.Exists(dest) && SameContent(src, dest)) return;
            try { File.Copy(src, dest, true); }
            catch (IOException)
            {
                // Datei in Benutzung (z. B. adb-Server dieser App): eigenen Prozess beenden und erneut versuchen
                StopOwnProcesses(true, InstallDir);
                Thread.Sleep(500);
                File.Copy(src, dest, true);
            }
        }

        static bool SameContent(string a, string b)
        {
            var fa = new FileInfo(a); var fb = new FileInfo(b);
            if (fa.Length != fb.Length) return false;
            using (var h = SHA256.Create())
            using (var sa = File.OpenRead(a))
            using (var sb = File.Open(b, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                return h.ComputeHash(sa).SequenceEqual(h.ComputeHash(sb));
        }

        static long DirSize(string dir)
        {
            return Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
        }

        static bool SamePath(string a, string b)
        {
            return string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        static void Progress(TaskDialogContext ctx, int pct) { if (ctx != null) ctx.SetProgress(pct); }

        static TaskDialogPage ErrorPage(string instruction, string details)
        {
            return new TaskDialogPage
            {
                Title = Title, Icon = TaskDialogIcon.Error, Instruction = instruction,
                Content = details, CommonButtons = TaskDialogButtons.Close
            };
        }

        static void ShowError(string instruction, string details) { TaskDialog.Show(ErrorPage(instruction, details)); }
    }
}
