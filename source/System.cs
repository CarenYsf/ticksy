// Ticksy: Windows plumbing (Ctrl tap, window effects, notifications, start with Windows, saving).
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Ticksy
{
    // ---------- What gets saved ----------
    [DataContract] public class Step
    {
        [DataMember] public string Title = "";
        [DataMember] public bool Done;
    }

    [DataContract] public class Todo
    {
        [DataMember] public string Id = Guid.NewGuid().ToString("N");
        [DataMember] public string Title = "";
        [DataMember] public bool Done;
        [DataMember] public int Priority;          // 0 none, 1 low, 2 medium, 3 high
        [DataMember] public string Due = "";       // yyyy-MM-ddTHH:mm, empty when there is none
        [DataMember] public bool HasTime;
        [DataMember] public bool Reminded;
        [DataMember] public List<Step> Steps = new List<Step>();

        public DateTime? DueAt
        {
            get
            {
                DateTime d;
                if (DateTime.TryParseExact(Due ?? "", "yyyy-MM-ddTHH:mm", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out d)) return d;
                return null;
            }
        }
        // Tasks with a date but no time are announced at 09:00.
        public DateTime? RemindAt
        {
            get { var d = DueAt; if (d == null) return null; return HasTime ? d : d.Value.Date.AddHours(9); }
        }
        public void SetDue(DateTime? when, bool hasTime)
        {
            Due = when == null ? "" : when.Value.ToString("yyyy-MM-ddTHH:mm", System.Globalization.CultureInfo.InvariantCulture);
            HasTime = when != null && hasTime;
            Reminded = when != null && RemindAt.Value <= DateTime.Now;
        }
    }

    [DataContract] public class TodoList
    {
        [DataMember] public string Name = "";
        [DataMember] public string Note = "";
        [DataMember] public List<Todo> Tasks = new List<Todo>();
    }

    [DataContract] public class Sticky
    {
        [DataMember] public string Text = "";
        [DataMember] public int Color;             // position in Drawer.Papers
    }

    [DataContract] public class Data
    {
        [DataMember] public List<Sticky> Stickies = new List<Sticky>();
        [DataMember] public bool StickyFirst;      // which view Ticksy opens with
        [DataMember] public List<TodoList> Lists = new List<TodoList>();
        [DataMember] public int Active;
        [DataMember] public bool Pinned;
        [DataMember] public int Look;
        [DataMember] public bool NoUpdateCheck;
        [DataMember] public string LastUpdateCheck = "";     // yyyy-MM-ddTHH:mm:ssZ
        [DataMember] public string FoundVersion = "";        // newest version seen on GitHub
        [DataMember] public string HiddenVersion = "";       // the one the person dismissed
    }

    public static class Store
    {
        public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Ticksy");
        static readonly string FilePath = Path.Combine(Folder, "tasks.json");
        static readonly string Backup = FilePath + ".bak";

        public static Data Load()
        {
            Directory.CreateDirectory(Folder);
            Data d = Read(FilePath);
            if (d == null)
            {
                // Never overwrite a file we could not read: keep a copy, then try the backup.
                if (File.Exists(FilePath)) File.Copy(FilePath, FilePath + ".unreadable-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), true);
                d = Read(Backup);
            }
            if (d == null) d = new Data();
            if (d.Stickies == null) d.Stickies = new List<Sticky>();      // files from before 1.1 have none
            if (d.Lists == null) d.Lists = new List<TodoList>();
            if (d.Lists.Count == 0)
                foreach (var n in new[] { "Personal", "Work", "Ideas" }) d.Lists.Add(new TodoList { Name = n });
            foreach (var l in d.Lists)
            {
                if (l.Tasks == null) l.Tasks = new List<Todo>();
                foreach (var t in l.Tasks) if (t.Steps == null) t.Steps = new List<Step>();
            }
            d.Active = Math.Max(0, Math.Min(d.Active, d.Lists.Count - 1));
            return d;
        }

        static Data Read(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                using (var s = File.OpenRead(path)) return (Data)new DataContractJsonSerializer(typeof(Data)).ReadObject(s);
            }
            catch (Exception e) { Log.Write(e); return null; }
        }

        public static void Save(Data d)
        {
            try
            {
                string tmp = FilePath + ".tmp";
                using (var s = File.Create(tmp)) { new DataContractJsonSerializer(typeof(Data)).WriteObject(s, d); s.Flush(true); }
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, Backup); else File.Move(tmp, FilePath);
            }
            catch (Exception e) { Log.Write(e); }
        }
    }

    public static class Log
    {
        public static void Write(Exception e)
        {
            try { File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ticksy-errors.log"), DateTime.Now + "  " + e + Environment.NewLine + Environment.NewLine); }
            catch { }
        }
    }

    // ---------- Start with Windows ----------
    public static class Startup
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        static string Command { get { return "\"" + System.Reflection.Assembly.GetExecutingAssembly().Location + "\" --startup"; } }
        public static bool Enabled
        {
            get { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue("Ticksy") != null; }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                    if (value) k.SetValue("Ticksy", Command); else k.DeleteValue("Ticksy", false);
            }
        }
        public static void Refresh() { if (Enabled) Enabled = true; }   // keeps the path right if the folder moved
    }

    // ---------- New versions ----------
    // Asks GitHub which release is the latest. Nothing about the person or their tasks is sent,
    // and nothing is downloaded or installed: the Download button only opens the release page.
    public static class Updates
    {
        const string Repo = "carenysf/ticksy";
        public const string Page = "https://github.com/" + Repo + "/releases/latest";

        [DataContract] class Release { [DataMember] public string tag_name = ""; }

        public static Version Current { get { return System.Reflection.Assembly.GetExecutingAssembly().GetName().Version; } }

        public static bool IsNewer(string v) { Version p; return Version.TryParse(v ?? "", out p) && p > Current; }

        // Calls back with the latest version ("" when nothing is published yet), or null when GitHub could not be reached.
        public static void Check(Action<string> done)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                string found = null;
                try
                {
                    var r = (HttpWebRequest)WebRequest.Create("https://api.github.com/repos/" + Repo + "/releases/latest");
                    r.UserAgent = "Ticksy"; r.Accept = "application/vnd.github+json"; r.Timeout = 15000; r.ReadWriteTimeout = 15000;
                    using (var a = r.GetResponse()) using (var b = a.GetResponseStream())
                    {
                        var rel = (Release)new DataContractJsonSerializer(typeof(Release)).ReadObject(b);
                        Version v; string tag = (rel.tag_name ?? "").Trim().TrimStart('v', 'V');
                        found = Version.TryParse(tag, out v) ? tag : "";
                    }
                }
                catch (WebException e)
                {
                    var a = e.Response as HttpWebResponse;
                    if (a != null && a.StatusCode == HttpStatusCode.NotFound) found = "";
                }
                catch (Exception e) { Log.Write(e); }
                done(found);
            });
        }
    }

    // ---------- Ctrl on its own ----------
    // Only notices whether Ctrl was pressed and released with nothing else in between.
    // No key is ever stored, logged or sent anywhere.
    public static class CtrlTap
    {
        public static event Action Tapped;
        const int MaxTapMs = 450;
        static Native.HookProc keyProc, mouseProc;
        static IntPtr keyHook, mouseHook;
        static int held, downAt;
        static bool alone;
        static Dispatcher loop;

        public static void Start()
        {
            var t = new Thread(delegate()
            {
                loop = Dispatcher.CurrentDispatcher;
                keyProc = OnKey; mouseProc = OnMouse;
                keyHook = Native.SetWindowsHookEx(13, keyProc, Native.GetModuleHandle(null), 0);
                if (keyHook == IntPtr.Zero) Log.Write(new System.ComponentModel.Win32Exception());
                Dispatcher.Run();
            });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.STA);
            t.Priority = ThreadPriority.AboveNormal;
            t.Start();
        }

        static IntPtr OnKey(int code, IntPtr w, IntPtr l)
        {
            if (code >= 0)
            {
                int msg = (int)w, vk = Marshal.ReadInt32(l), scan = Marshal.ReadInt32(l, 4);
                bool down = msg == 0x100 || msg == 0x104;
                if (vk == 0x11) vk = 0xA2;
                if (vk == 0xA2 || vk == 0xA3)
                {
                    if (down)
                    {
                        if (held == 0)
                        {
                            held = vk; downAt = Environment.TickCount;
                            alone = scan != 0x21D && !OthersDown();     // 0x21D is the hidden Ctrl inside AltGr
                            loop.BeginInvoke(new Action(WatchMouse));
                        }
                        else if (vk != held) alone = false;
                    }
                    else if (vk == held)
                    {
                        held = 0;
                        loop.BeginInvoke(new Action(UnwatchMouse));
                        if (alone && Environment.TickCount - downAt <= MaxTapMs && Tapped != null) Tapped();
                        alone = false;
                    }
                }
                else if (down) alone = false;
            }
            return Native.CallNextHookEx(IntPtr.Zero, code, w, l);
        }

        static bool OthersDown()
        {
            foreach (int k in new[] { 0x10, 0x12, 0x5B, 0x5C, 1, 2, 4 }) if (Native.GetAsyncKeyState(k) < 0) return true;
            return false;
        }

        // The mouse is watched only while Ctrl is held, so Ctrl+click and Ctrl+scroll do not count as a tap.
        static void WatchMouse() { if (held != 0 && mouseHook == IntPtr.Zero) mouseHook = Native.SetWindowsHookEx(14, mouseProc, Native.GetModuleHandle(null), 0); }
        static void UnwatchMouse() { if (mouseHook != IntPtr.Zero) { Native.UnhookWindowsHookEx(mouseHook); mouseHook = IntPtr.Zero; } }
        static IntPtr OnMouse(int code, IntPtr w, IntPtr l)
        {
            if (code >= 0 && (int)w != 0x200) alone = false;
            return Native.CallNextHookEx(IntPtr.Zero, code, w, l);
        }
    }

    // ---------- Windows notifications ----------
    public static class Notifier
    {
        const string AppId = "Ticksy.App";
        static readonly List<object> alive = new List<object>();

        public static void Setup()
        {
            try
            {
                string icon = Path.Combine(Store.Folder, "icon.png");
                using (var s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("icon.png"))
                using (var f = File.Create(icon)) s.CopyTo(f);
                using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Classes\AppUserModelId\" + AppId))
                {
                    k.SetValue("DisplayName", "Ticksy");
                    k.SetValue("IconUri", icon);
                }
                Native.SetCurrentProcessExplicitAppUserModelID(AppId);
            }
            catch (Exception e) { Log.Write(e); }
        }

        public static bool Show(string title, string body, Action clicked)
        {
            try { ShowToast(title, body, clicked); return true; }
            catch (Exception e) { Log.Write(e); return false; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void ShowToast(string title, string body, Action clicked)
        {
            var doc = new Windows.Data.Xml.Dom.XmlDocument();
            doc.LoadXml("<toast duration=\"long\"><visual><binding template=\"ToastGeneric\"><text>" + Esc(title) + "</text><text>" + Esc(body)
                + "</text></binding></visual><audio src=\"ms-winsoundevent:Notification.Reminder\"/></toast>");
            var toast = new Windows.UI.Notifications.ToastNotification(doc);
            toast.Activated += delegate { clicked(); };
            alive.Add(toast);
            if (alive.Count > 20) alive.RemoveAt(0);
            Windows.UI.Notifications.ToastNotificationManager.CreateToastNotifier(AppId).Show(toast);
        }
        static string Esc(string s) { return System.Security.SecurityElement.Escape(s); }
    }

    // ---------- Win32 ----------
    public static class Native
    {
        public delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] public struct MONITORINFO { public int Size; public RECT Monitor, Work; public int Flags; }


        [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);
        [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(POINT p, int flags);
        [DllImport("user32.dll")] public static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO info);
        [DllImport("shcore.dll")] public static extern int GetDpiForMonitor(IntPtr m, int type, out uint x, out uint y);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int index);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int index, int value);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern void mouse_event(uint flags, int x, int y, uint data, IntPtr extra);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
        [DllImport("shell32.dll")] public static extern int SHQueryUserNotificationState(out int state);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern int SetCurrentProcessExplicitAppUserModelID(string id);

        public static void TakeFocus(IntPtr h)
        {
            mouse_event(1, 0, 0, 0, IntPtr.Zero);   // a zero-distance move: Windows then allows this app to come forward
            SetForegroundWindow(h);
        }

        public static bool GameOrPresentation()
        {
            int s; return SHQueryUserNotificationState(out s) == 0 && (s == 3 || s == 4);
        }

        [StructLayout(LayoutKind.Sequential)] struct ACCENT { public int State, Flags; public uint Color; public int Animation; }
        [StructLayout(LayoutKind.Sequential)] struct WCA { public int Attribute; public IntPtr Data; public int Size; }
        [DllImport("user32.dll")] static extern int SetWindowCompositionAttribute(IntPtr h, ref WCA data);
        [DllImport("dwmapi.dll")] public static extern int DwmFlush();

        public static void Prepare(IntPtr h)
        {
            SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x80);    // tool window: no taskbar button, not in Alt+Tab
            int round = 2; DwmSetWindowAttribute(h, 33, ref round, 4);
        }

        // A plain translucent colour (AABBGGRR). Unlike blur, it still works in energy saver.
        public static void Glass(IntPtr h, uint color)
        {
            var a = new ACCENT { State = 2, Flags = 2, Color = color };
            int size = Marshal.SizeOf(typeof(ACCENT));
            IntPtr p = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(a, p, false);
                var d = new WCA { Attribute = 19, Data = p, Size = size };
                SetWindowCompositionAttribute(h, ref d);
            }
            finally { Marshal.FreeHGlobal(p); }
        }
    }
}
