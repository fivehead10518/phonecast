// Windows-Kern (Standardbaustein; wird als Kopie in jedes App-Projekt uebernommen, zur Laufzeit hat jede App
// ihre eigene Kopie in ihrem eigenen Installationsordner - keine Abhaengigkeit zwischen Apps).
// Nur Windows-eigene Bausteine: Aufgabendialog (TaskDialogIndirect, comctl32 v6), Shell-Verknuepfungen
// (IShellLinkW + IPropertyStore), DWM und user32. Keine eigenen Steuerelemente, nichts nachgebaut.
//
// Kompilierbar mit dem in Windows enthaltenen C#-Compiler (.NET Framework 4.x, C# 5):
//   csc.exe /target:library /out:<App>.Native.dll Native.cs
// bzw. direkt zusammen mit Setup.cs in Setup.exe.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;

namespace WinNative
{
    // ------------------------------------------------------------------ Sprache
    public static class Lang
    {
        public static bool German { get { return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "de"; } }
        public static string T(string de, string en) { return German ? de : en; }
    }

    // ------------------------------------------------------------------ Aufgabendialog
    public enum TaskDialogIcon { None, App, Information, Warning, Error, Shield }

    public static class TaskDialogButtons
    {
        public const int OK = 0x1, Yes = 0x2, No = 0x4, Cancel = 0x8, Retry = 0x10, Close = 0x20;
        public const int IdOK = 1, IdCancel = 2, IdRetry = 4, IdYes = 6, IdNo = 7, IdClose = 8;
    }

    public class TaskDialogButton
    {
        public int Id; public string Text;
        public TaskDialogButton(int id, string text) { Id = id; Text = text; }
    }

    public class TaskDialogPage
    {
        public string Title, Instruction, Content, Footer, ExpandedInfo, ExpandedLabel, CollapsedLabel, VerificationText;
        public bool VerificationChecked;
        public TaskDialogIcon Icon = TaskDialogIcon.App;
        public List<TaskDialogButton> Buttons = new List<TaskDialogButton>();
        public List<TaskDialogButton> RadioButtons = new List<TaskDialogButton>();
        public int CommonButtons;
        public int DefaultButton, DefaultRadio;
        public bool CommandLinks, ProgressBar, Marquee;
        public bool AllowCancel = true;               // Esc / Schliessen-Kreuz erlaubt
        // Rueckgabe einer Seite = zu dieser Seite wechseln; null = Dialog mit diesem Knopf schliessen
        public Func<int, TaskDialogPage> OnButton;
        // Laeuft im Hintergrund, sobald die Seite sichtbar ist (Knoepfe sind solange gesperrt)
        public Action<TaskDialogContext> Work;
        // Ergebnisse
        public int SelectedRadio; public bool Verification;
    }

    public class TaskDialogContext
    {
        internal TaskDialogRunner R;
        public IntPtr Handle { get { return R.Hwnd; } }
        public void SetProgress(int percent) { R.Send(TaskDialogRunner.TDM_SET_PROGRESS_BAR_POS, (IntPtr)Math.Max(0, Math.Min(100, percent)), IntPtr.Zero); }
        public void SetContent(string text) { R.SetElementText(0, text); }
        public void SetInstruction(string text) { R.SetElementText(3, text); }
        public void Navigate(TaskDialogPage page) { R.Navigate(page); }
        public void Close(int buttonId) { R.CloseByCode(buttonId); }
    }

    public static class TaskDialog
    {
        // Programmsymbol fuer TaskDialogIcon.App (aus einer .exe oder .ico)
        public static string IconSource;

        // Zeigt den Dialog; gibt den Knopf zurueck, mit dem die letzte Seite geschlossen wurde.
        public static int Show(TaskDialogPage page) { return Show(page, IntPtr.Zero); }
        public static int Show(TaskDialogPage page, IntPtr owner)
        {
            VisualStyles.Ensure();
            return new TaskDialogRunner().Run(page, owner);
        }
    }

    // Suchanzeige ("... wird gesucht") in eigenem Thread; erscheint erst nach einer Verzoegerung
    public class BusyDialog
    {
        TaskDialogRunner runner; Thread thread; volatile bool stopped; volatile bool cancelled;
        readonly ManualResetEvent shown = new ManualResetEvent(false);
        readonly ManualResetEvent stopEvent = new ManualResetEvent(false);   // beendet die Wartezeit sofort
        public bool Cancelled { get { return cancelled; } }

        public static BusyDialog Start(string title, string instruction, string content, int delayMs)
        {
            var b = new BusyDialog();
            b.thread = new Thread(() =>
            {
                if (b.stopEvent.WaitOne(delayMs) || b.stopped) return;
                Win.SetThreadDpiAwarenessContext((IntPtr)(-4));
                var page = new TaskDialogPage
                {
                    Title = title, Instruction = instruction, Content = content, Marquee = true,
                    CommonButtons = TaskDialogButtons.Cancel
                };
                VisualStyles.Ensure();
                b.runner = new TaskDialogRunner();
                b.runner.Created = () => b.shown.Set();
                int r = b.runner.Run(page, IntPtr.Zero);
                if (!b.runner.ClosedByCode && r == TaskDialogButtons.IdCancel) b.cancelled = true;
            });
            b.thread.SetApartmentState(ApartmentState.STA);
            b.thread.IsBackground = true;
            b.thread.Start();
            return b;
        }

        public void Stop()
        {
            stopped = true; stopEvent.Set();
            if (runner != null) { shown.WaitOne(3000); runner.CloseByCode(TaskDialogButtons.IdCancel); }
            if (thread != null) thread.Join(3000);
        }
    }

    internal class TaskDialogRunner
    {
        const int WM_USER = 0x400;
        internal const int TDM_NAVIGATE_PAGE = WM_USER + 101, TDM_CLICK_BUTTON = WM_USER + 102,
            TDM_SET_MARQUEE_PROGRESS_BAR = WM_USER + 103, TDM_SET_PROGRESS_BAR_RANGE = WM_USER + 105,
            TDM_SET_PROGRESS_BAR_POS = WM_USER + 106, TDM_SET_PROGRESS_BAR_MARQUEE = WM_USER + 107,
            TDM_SET_ELEMENT_TEXT = WM_USER + 108, TDM_ENABLE_BUTTON = WM_USER + 111;
        const int TDN_CREATED = 0, TDN_NAVIGATED = 1, TDN_BUTTON_CLICKED = 2, TDN_HYPERLINK_CLICKED = 3,
            TDN_RADIO_BUTTON_CLICKED = 6, TDN_VERIFICATION_CLICKED = 8;
        const int TDF_ENABLE_HYPERLINKS = 0x1, TDF_USE_HICON_MAIN = 0x2, TDF_ALLOW_DIALOG_CANCELLATION = 0x8,
            TDF_USE_COMMAND_LINKS = 0x10, TDF_VERIFICATION_FLAG_CHECKED = 0x100, TDF_SHOW_PROGRESS_BAR = 0x200,
            TDF_SHOW_MARQUEE_PROGRESS_BAR = 0x400, TDF_SIZE_TO_CONTENT = 0x1000000;

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct TASKDIALOGCONFIG
        {
            public int cbSize; public IntPtr hwndParent, hInstance; public int dwFlags, dwCommonButtons;
            public IntPtr pszWindowTitle, hMainIcon, pszMainInstruction, pszContent;
            public int cButtons; public IntPtr pButtons; public int nDefaultButton;
            public int cRadioButtons; public IntPtr pRadioButtons; public int nDefaultRadioButton;
            public IntPtr pszVerificationText, pszExpandedInformation, pszExpandedControlText, pszCollapsedControlText,
                hFooterIcon, pszFooter, pfCallback, lpCallbackData;
            public int cxWidth;
        }
        delegate int Callback(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, IntPtr refData);

        [DllImport("comctl32.dll")] static extern int TaskDialogIndirect(ref TASKDIALOGCONFIG c, out int button, out int radio, out bool verification);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);

        internal IntPtr Hwnd;
        internal Action Created;
        internal bool ClosedByCode;
        TaskDialogPage current; IntPtr owner;
        readonly Callback callback;
        readonly List<IntPtr> allocs = new List<IntPtr>();
        readonly object gate = new object();
        volatile bool working;

        internal TaskDialogRunner() { callback = OnCallback; }

        internal int Run(TaskDialogPage page, IntPtr ownerHwnd)
        {
            owner = ownerHwnd; current = page;
            var cfg = Build(page);
            int button, radio; bool verification;
            try
            {
                int hr = TaskDialogIndirect(ref cfg, out button, out radio, out verification);
                if (hr != 0) Marshal.ThrowExceptionForHR(hr);
                current.SelectedRadio = radio; current.Verification = verification;
                return button;
            }
            finally { lock (gate) { foreach (var p in allocs) Marshal.FreeHGlobal(p); allocs.Clear(); } GC.KeepAlive(callback); }
        }

        IntPtr Str(string s)
        {
            if (s == null) return IntPtr.Zero;
            var p = Marshal.StringToHGlobalUni(s); lock (gate) allocs.Add(p); return p;
        }
        IntPtr ButtonArray(List<TaskDialogButton> list)
        {
            if (list == null || list.Count == 0) return IntPtr.Zero;
            int size = 4 + IntPtr.Size;
            var p = Marshal.AllocHGlobal(size * list.Count); lock (gate) allocs.Add(p);
            for (int i = 0; i < list.Count; i++)
            {
                Marshal.WriteInt32(p, i * size, list[i].Id);
                Marshal.WriteIntPtr(p, i * size + 4, Str(list[i].Text));
            }
            return p;
        }

        TASKDIALOGCONFIG Build(TaskDialogPage p)
        {
            var c = new TASKDIALOGCONFIG();
            c.cbSize = Marshal.SizeOf(typeof(TASKDIALOGCONFIG));
            c.hwndParent = owner;
            c.dwFlags = TDF_ENABLE_HYPERLINKS | TDF_SIZE_TO_CONTENT;
            if (p.AllowCancel) c.dwFlags |= TDF_ALLOW_DIALOG_CANCELLATION;
            if (p.CommandLinks) c.dwFlags |= TDF_USE_COMMAND_LINKS;
            if (p.VerificationChecked) c.dwFlags |= TDF_VERIFICATION_FLAG_CHECKED;
            if (p.Marquee) c.dwFlags |= TDF_SHOW_MARQUEE_PROGRESS_BAR;
            else if (p.ProgressBar) c.dwFlags |= TDF_SHOW_PROGRESS_BAR;
            c.dwCommonButtons = p.CommonButtons;
            c.pszWindowTitle = Str(p.Title);
            switch (p.Icon)
            {
                case TaskDialogIcon.App:
                    IntPtr h = AppIcon.Get();
                    if (h != IntPtr.Zero) { c.dwFlags |= TDF_USE_HICON_MAIN; c.hMainIcon = h; }
                    else c.hMainIcon = (IntPtr)0xFFFD;
                    break;
                case TaskDialogIcon.Information: c.hMainIcon = (IntPtr)0xFFFD; break;
                case TaskDialogIcon.Warning: c.hMainIcon = (IntPtr)0xFFFF; break;
                case TaskDialogIcon.Error: c.hMainIcon = (IntPtr)0xFFFE; break;
                case TaskDialogIcon.Shield: c.hMainIcon = (IntPtr)0xFFFC; break;
            }
            c.pszMainInstruction = Str(p.Instruction);
            c.pszContent = Str(p.Content);
            c.cButtons = p.Buttons.Count; c.pButtons = ButtonArray(p.Buttons); c.nDefaultButton = p.DefaultButton;
            c.cRadioButtons = p.RadioButtons.Count; c.pRadioButtons = ButtonArray(p.RadioButtons); c.nDefaultRadioButton = p.DefaultRadio;
            c.pszVerificationText = Str(p.VerificationText);
            c.pszExpandedInformation = Str(p.ExpandedInfo);
            c.pszExpandedControlText = Str(p.ExpandedLabel);
            c.pszCollapsedControlText = Str(p.CollapsedLabel);
            c.pszFooter = Str(p.Footer);
            c.pfCallback = Marshal.GetFunctionPointerForDelegate(callback);
            return c;
        }

        internal void Send(int msg, IntPtr w, IntPtr l) { if (Hwnd != IntPtr.Zero) SendMessage(Hwnd, msg, w, l); }
        internal void SetElementText(int element, string text) { if (Hwnd != IntPtr.Zero) SendMessage(Hwnd, TDM_SET_ELEMENT_TEXT, (IntPtr)element, text); }

        internal void Navigate(TaskDialogPage page)
        {
            var cfg = Build(page);
            var p = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(TASKDIALOGCONFIG)));
            lock (gate) allocs.Add(p);
            Marshal.StructureToPtr(cfg, p, false);
            current = page; working = false;
            SendMessage(Hwnd, TDM_NAVIGATE_PAGE, IntPtr.Zero, p);
        }

        internal void CloseByCode(int buttonId)
        {
            ClosedByCode = true; working = false;
            if (Hwnd != IntPtr.Zero) SendMessage(Hwnd, TDM_CLICK_BUTTON, (IntPtr)buttonId, IntPtr.Zero);
        }

        int OnCallback(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, IntPtr refData)
        {
            try
            {
                switch (msg)
                {
                    case TDN_CREATED:
                    case TDN_NAVIGATED:
                        Hwnd = hwnd;
                        var page = current;
                        page.SelectedRadio = page.RadioButtons.Count > 0 ? (page.DefaultRadio != 0 ? page.DefaultRadio : page.RadioButtons[0].Id) : 0;
                        page.Verification = page.VerificationChecked;
                        if (page.Marquee) SendMessage(hwnd, TDM_SET_PROGRESS_BAR_MARQUEE, (IntPtr)1, (IntPtr)30);
                        else if (page.ProgressBar) SendMessage(hwnd, TDM_SET_PROGRESS_BAR_RANGE, IntPtr.Zero, (IntPtr)(100 << 16));
                        if (page.Work != null)
                        {
                            foreach (var b in page.Buttons) SendMessage(hwnd, TDM_ENABLE_BUTTON, (IntPtr)b.Id, IntPtr.Zero);
                            foreach (int id in new[] { 1, 2, 4, 6, 7, 8 }) SendMessage(hwnd, TDM_ENABLE_BUTTON, (IntPtr)id, IntPtr.Zero);
                            working = true;
                            var ctx = new TaskDialogContext { R = this };
                            var t = new Thread(() => page.Work(ctx)); t.IsBackground = true; t.Start();
                        }
                        if (msg == TDN_CREATED && Created != null) Created();
                        break;
                    case TDN_BUTTON_CLICKED:
                        if (ClosedByCode) return 0;
                        if (working) return 1;                       // waehrend der Arbeit nicht schliessen
                        if (current.OnButton != null)
                        {
                            var next = current.OnButton((int)wParam);
                            if (next != null) { Navigate(next); return 1; }
                        }
                        return 0;
                    case TDN_RADIO_BUTTON_CLICKED: current.SelectedRadio = (int)wParam; break;
                    case TDN_VERIFICATION_CLICKED: current.Verification = wParam != IntPtr.Zero; break;
                    case TDN_HYPERLINK_CLICKED:
                        var url = Marshal.PtrToStringUni(lParam);
                        if (url != null && (url.StartsWith("https://") || url.StartsWith("http://")))
                            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                        break;
                }
            }
            catch { }
            return 0;
        }
    }

    // Programmsymbol in passender Groesse fuer den Dialog
    internal static class AppIcon
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern uint PrivateExtractIcons(string file, int index, int cx, int cy, IntPtr[] icons, int[] ids, uint n, uint flags);
        [DllImport("user32.dll")] static extern uint GetDpiForSystem();
        static IntPtr cached;
        internal static IntPtr Get()
        {
            if (cached != IntPtr.Zero || string.IsNullOrEmpty(TaskDialog.IconSource)) return cached;
            int size = 32; try { size = (int)(32 * GetDpiForSystem() / 96); } catch { }
            var icons = new IntPtr[1]; var ids = new int[1];
            if (PrivateExtractIcons(TaskDialog.IconSource, 0, size, size, icons, ids, 1, 0) == 1) cached = icons[0];
            return cached;
        }
    }

    // Common Controls 6 aktivieren (noetig fuer den Aufgabendialog in Prozessen ohne passendes Manifest,
    // z. B. powershell.exe). Quelle: das Manifest in einer eigenen .exe (Ressource 1).
    public static class VisualStyles
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct ACTCTX
        {
            public int cbSize; public uint dwFlags; public string lpSource; public ushort wProcessorArchitecture, wLangId;
            public string lpAssemblyDirectory; public IntPtr lpResourceName; public string lpApplicationName; public IntPtr hModule;
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateActCtx(ref ACTCTX a);
        [DllImport("kernel32.dll")] static extern bool ActivateActCtx(IntPtr h, out IntPtr cookie);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr mod, string name);

        public static string ManifestSource;     // .exe mit Common-Controls-6-Manifest
        [ThreadStatic] static bool active;

        public static void Ensure()
        {
            if (active) return;
            IntPtr cc = GetModuleHandle("comctl32.dll");
            if (cc != IntPtr.Zero && GetProcAddress(cc, "TaskDialogIndirect") != IntPtr.Zero) { active = true; return; }
            if (string.IsNullOrEmpty(ManifestSource)) return;
            var a = new ACTCTX { cbSize = Marshal.SizeOf(typeof(ACTCTX)), dwFlags = 0x8, lpSource = ManifestSource, lpResourceName = (IntPtr)1 };
            IntPtr h = CreateActCtx(ref a);
            IntPtr cookie;
            if (h != (IntPtr)(-1) && ActivateActCtx(h, out cookie)) active = true;
        }
    }

    // ------------------------------------------------------------------ Verknuepfungen und App-ID
    [StructLayout(LayoutKind.Sequential, Pack = 4)] public struct PROPERTYKEY { public Guid fmtid; public uint pid; }
    [StructLayout(LayoutKind.Sequential)] public struct PROPVARIANT { public ushort vt; public ushort r1, r2, r3; public IntPtr p; public IntPtr p2; }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint c);
        [PreserveSig] int GetAt(uint i, out PROPERTYKEY k);
        [PreserveSig] int GetValue(ref PROPERTYKEY k, out PROPVARIANT v);
        [PreserveSig] int SetValue(ref PROPERTYKEY k, ref PROPVARIANT v);
        [PreserveSig] int Commit();
    }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder f, int cch, IntPtr fd, int flags);
        void GetIDList(out IntPtr pidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int cch);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string s);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int cch);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string s);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int cch);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string s);
        void GetHotkey(out short k);
        void SetHotkey(short k);
        void GetShowCmd(out int c);
        void SetShowCmd(int c);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int cch, out int i);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string s, int i);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string s, int r);
        void Resolve(IntPtr hwnd, int flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string s);
    }

    public static class AppModel
    {
        static readonly Guid FmtId = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");
        const uint PID_RELAUNCH_COMMAND = 2, PID_RELAUNCH_ICON = 3, PID_RELAUNCH_NAME = 4, PID_ID = 5;
        [DllImport("shell32.dll")] static extern int SHGetPropertyStoreForWindow(IntPtr h, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore ps);

        static void SetString(IPropertyStore ps, uint pid, string value)
        {
            var k = new PROPERTYKEY { fmtid = FmtId, pid = pid };
            var v = new PROPVARIANT { vt = 31, p = Marshal.StringToCoTaskMemUni(value) };
            int hr = ps.SetValue(ref k, ref v);
            Marshal.FreeCoTaskMem(v.p);
            if (hr != 0) Marshal.ThrowExceptionForHR(hr);
        }

        // Verknuepfung anlegen (Startmenue/Desktop) mit App-ID -> Fenster mit gleicher ID gruppieren sich darunter
        public static void CreateShortcut(string lnkPath, string target, string args, string workDir, string icon, string description, string appId)
        {
            object o = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046")));
            try
            {
                var link = (IShellLinkW)o;
                link.SetPath(target);
                if (!string.IsNullOrEmpty(args)) link.SetArguments(args);
                if (!string.IsNullOrEmpty(workDir)) link.SetWorkingDirectory(workDir);
                if (!string.IsNullOrEmpty(icon)) link.SetIconLocation(icon, 0);
                if (!string.IsNullOrEmpty(description)) link.SetDescription(description);
                if (!string.IsNullOrEmpty(appId))
                {
                    var ps = (IPropertyStore)o;
                    SetString(ps, PID_ID, appId);
                    ps.Commit();
                }
                ((IPersistFile)o).Save(lnkPath, true);
            }
            finally { Marshal.ReleaseComObject(o); }
        }

        // Fenster einer App-ID zuordnen (inkl. Relaunch-Infos fuer das Anheften)
        public static void SetWindow(IntPtr hwnd, string appId, string relaunchCommand, string displayName, string icon)
        {
            Guid g = new Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"); IPropertyStore ps;
            if (SHGetPropertyStoreForWindow(hwnd, ref g, out ps) != 0) return;
            try
            {
                SetString(ps, PID_RELAUNCH_COMMAND, relaunchCommand);
                SetString(ps, PID_RELAUNCH_NAME, displayName);
                SetString(ps, PID_RELAUNCH_ICON, icon);
                SetString(ps, PID_ID, appId);                   // zuletzt setzen
                ps.Commit();
            }
            finally { Marshal.ReleaseComObject(ps); }
        }
    }

    // ------------------------------------------------------------------ Feste Fenstergroesse
    // Haelt ein (auch fremdes) Fenster auf seiner Groesse, ohne den Ziehrahmen zu entfernen - so behaelt es die
    // regulaere Windows-Titelleistenhoehe. Groessenaenderungen (Ziehen am Rand, Andocken, Maximieren) werden sofort
    // zurueckgesetzt; Verschieben bleibt moeglich. Die Groesse ist immer fest (das Bild dreht nicht mit dem Geraet).
    public sealed class SizeLock
    {
        delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc proc, uint pid, uint tid, uint flags);
        [DllImport("user32.dll")] static extern int GetMessage(out MSG m, IntPtr h, uint min, uint max);
        [DllImport("user32.dll")] static extern bool TranslateMessage(ref MSG m);
        [DllImport("user32.dll")] static extern IntPtr DispatchMessage(ref MSG m);
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, int msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
        [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }

        const uint EVENT_SYSTEM_MOVESIZESTART = 0x000A, EVENT_SYSTEM_MOVESIZEEND = 0x000B, EVENT_OBJECT_LOCATIONCHANGE = 0x800B;
        const uint SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010;

        readonly IntPtr hwnd; int w, h;
        bool dragging, restoring; Win.RECT start;
        WinEventProc proc;                   // Referenz halten (sonst sammelt der GC den Rueckruf ein)

        SizeLock(IntPtr window) { hwnd = window; }

        public static SizeLock Start(IntPtr window, int processId)
        {
            var l = new SizeLock(window);
            var ready = new ManualResetEvent(false);
            var t = new Thread(() =>
            {
                // In echten Pixeln rechnen (sonst skaliert Windows die Werte bei 125/150 % um)
                Win.SetThreadDpiAwarenessContext((IntPtr)(-4));
                Win.RECT r; Win.GetWindowRect(window, out r);
                l.w = r.R - r.L; l.h = r.B - r.T;
                ready.Set();
                l.proc = l.OnEvent;
                SetWinEventHook(EVENT_SYSTEM_MOVESIZESTART, EVENT_SYSTEM_MOVESIZEEND, IntPtr.Zero, l.proc, (uint)processId, 0, 0);
                SetWinEventHook(EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE, IntPtr.Zero, l.proc, (uint)processId, 0, 0);
                MSG m;
                while (GetMessage(out m, IntPtr.Zero, 0, 0) > 0) { TranslateMessage(ref m); DispatchMessage(ref m); }
            });
            t.IsBackground = true;
            t.Start();
            ready.WaitOne(2000);
            return l;
        }

        void OnEvent(IntPtr hook, uint ev, IntPtr window, int idObject, int idChild, uint thread, uint time)
        {
            if (window != hwnd || idObject != 0 || restoring) return;
            if (ev == EVENT_SYSTEM_MOVESIZESTART) { dragging = true; Win.GetWindowRect(hwnd, out start); return; }
            if (ev == EVENT_SYSTEM_MOVESIZEEND) { dragging = false; }
            Enforce();
        }

        void Enforce()
        {
            if (IsIconic(hwnd)) return;
            if (IsZoomed(hwnd)) { ShowWindow(hwnd, 9); return; }                 // Maximieren -> wiederherstellen
            Win.RECT r; Win.GetWindowRect(hwnd, out r);
            int cw = r.R - r.L, ch = r.B - r.T;
            if (cw == w && ch == h) return;
            restoring = true;
            try
            {
                if (dragging)
                {
                    // Groessenziehen abbrechen und auf den Stand vor dem Ziehen zuruecksetzen
                    IntPtr res; SendMessageTimeout(hwnd, 0x001F /*WM_CANCELMODE*/, IntPtr.Zero, IntPtr.Zero, 0x2, 200, out res);
                    dragging = false;
                    Win.SetWindowPos(hwnd, IntPtr.Zero, start.L, start.T, w, h, SWP_NOZORDER | SWP_NOACTIVATE);
                }
                else Win.SetWindowPos(hwnd, IntPtr.Zero, r.L, r.T, w, h, SWP_NOZORDER | SWP_NOACTIVATE);
            }
            finally { restoring = false; }
        }
    }

    // ------------------------------------------------------------------ Fenster, Bildschirm, DPI
    public static class Win
    {
        // Fenstermenue eines (auch fremden) Fensters: Klick aufs Symbol oben links oeffnet kein Menue und ein Doppelklick
        // dort schliesst das Fenster nicht mehr (WTNCA_NOSYSMENU - das Symbol bleibt sichtbar, die Stelle zaehlt als
        // Titelleiste). Im Menue per Rechtsklick auf die Titelleiste / Alt+Leertaste fehlen "Groesse aendern" und
        // "Maximieren" - die Groesse ist fest.
        [StructLayout(LayoutKind.Sequential)] struct WTA_OPTIONS { public uint Flags, Mask; }
        [DllImport("uxtheme.dll")] static extern int SetWindowThemeAttribute(IntPtr h, int type, ref WTA_OPTIONS o, int size);
        [DllImport("user32.dll")] static extern IntPtr GetSystemMenu(IntPtr h, bool revert);
        [DllImport("user32.dll")] static extern bool DeleteMenu(IntPtr m, uint pos, uint flags);
        public static void LockSystemMenu(IntPtr h)
        {
            WTA_OPTIONS o; o.Flags = 0x4; o.Mask = 0x4;                     // WTA_NONCLIENT: WTNCA_NOSYSMENU
            try { SetWindowThemeAttribute(h, 1, ref o, Marshal.SizeOf(typeof(WTA_OPTIONS))); } catch { }
            IntPtr m = GetSystemMenu(h, false);
            if (m != IntPtr.Zero) { DeleteMenu(m, 0xF000 /*SC_SIZE*/, 0); DeleteMenu(m, 0xF030 /*SC_MAXIMIZE*/, 0); }
        }
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int cx, int cy, uint f);
        [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref POINT p);
        [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] public static extern bool RedrawWindow(IntPtr h, IntPtr r, IntPtr rgn, uint flags);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);
        [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
        [DllImport("user32.dll")] public static extern bool AdjustWindowRectExForDpi(ref RECT r, int style, bool menu, int exStyle, uint dpi);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr mon, ref MONITORINFO mi);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr mon, int type, out uint dx, out uint dy);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);

        public struct RECT { public int L, T, R, B; }
        public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }

        // Arbeitsbereich (ohne Taskleiste) und DPI des Hauptbildschirms, in echten Pixeln
        public static RECT PrimaryWorkArea(out uint dpi)
        {
            IntPtr mon = MonitorFromPoint(new POINT(), 1);
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
            GetMonitorInfo(mon, ref mi);
            uint dy; if (GetDpiForMonitor(mon, 0, out dpi, out dy) != 0) dpi = 96;
            return mi.rcWork;
        }

        // Sichtbares Fenster einer Klasse in einem Prozess (z. B. "SDL_app" = scrcpy) - nie das Konsolenfenster
        [DllImport("iphlpapi.dll")] static extern int SendARP(uint ip, uint from, byte[] mac, ref int len);
        // Ist die Adresse im eigenen Netz vergeben? Klappt auch bei Geraeten, die im Stromsparen keine Pings beantworten
        public static bool AnswersArp(string ip)
        {
            System.Net.IPAddress a; if (!System.Net.IPAddress.TryParse(ip, out a) || a.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return false;
            var mac = new byte[6]; int n = 6; return SendARP(BitConverter.ToUInt32(a.GetAddressBytes(), 0), 0, mac, ref n) == 0 && n > 0;
        }
        // Antwortet hinter dem offenen Port wirklich adb? An anderen Diensten des Handys bleibt "adb connect" sonst viele Sekunden haengen.
        // Begruessung nach dem adb-Protokoll (CNXN), adb antwortet mit STLS, AUTH oder CNXN.
        public static bool SpeaksAdb(string ip, int port)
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
        public static IntPtr FindWindowOfProcess(int pid, string className)
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows(delegate (IntPtr h, IntPtr l)
            {
                uint id; GetWindowThreadProcessId(h, out id);
                if (id != (uint)pid || !IsWindowVisible(h)) return true;
                var sb = new StringBuilder(64); GetClassName(h, sb, 64);
                if (sb.ToString() == className) { found = h; return false; }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        // Titelleiste hell/dunkel passend zu Windows (nur fuer Inhaltsfenster, nicht fuer Dialoge)
        public static bool AppsUseDarkMode()
        {
            using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            {
                object v = k == null ? null : k.GetValue("AppsUseLightTheme");
                return v is int && (int)v == 0;
            }
        }
        public static void SetDarkTitleBar(IntPtr hwnd, bool dark)
        {
            int v = dark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, 20, ref v, 4);           // DWMWA_USE_IMMERSIVE_DARK_MODE
        }

        public static void BringToFront(IntPtr hwnd)
        {
            if (IsIconic(hwnd)) ShowWindow(hwnd, 9);             // SW_RESTORE
            SetForegroundWindow(hwnd);
        }
    }
}
