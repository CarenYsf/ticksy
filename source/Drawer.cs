// Ticksy: the drawer itself.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]
[assembly: AssemblyTitle("Ticksy")]
[assembly: AssemblyProduct("Ticksy")]
[assembly: AssemblyVersion("1.1.0.0")]

namespace Ticksy
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            bool first;
            using (var one = new Mutex(true, "Ticksy.OneInstance", out first))
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, "Ticksy.Show"))
            using (var quit = new EventWaitHandle(false, EventResetMode.AutoReset, "Ticksy.Quit"))
            {
                bool askQuit = args.Contains("--quit"), atStartup = args.Contains("--startup");
                if (!first) { if (askQuit) quit.Set(); else show.Set(); return 0; }
                if (askQuit) return 0;

                AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e) { Log.Write((Exception)e.ExceptionObject); };
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.DispatcherUnhandledException += delegate(object s, DispatcherUnhandledExceptionEventArgs e) { Log.Write(e.Exception); e.Handled = true; };
                using (var x = Assembly.GetExecutingAssembly().GetManifestResourceStream("Theme.xaml"))
                    app.Resources = (ResourceDictionary)XamlReader.Load(x);

                var drawer = new Drawer(Store.Load());
                Startup.Refresh();
                Notifier.Setup();
                app.SessionEnding += delegate { drawer.SaveNow(); };
                CtrlTap.Tapped += delegate { drawer.Dispatcher.BeginInvoke(new Action(drawer.Toggle)); };
                CtrlTap.Start();
                ThreadPool.RegisterWaitForSingleObject(show, delegate { drawer.Dispatcher.BeginInvoke(new Action(drawer.Open)); }, null, -1, false);
                ThreadPool.RegisterWaitForSingleObject(quit, delegate { drawer.Dispatcher.BeginInvoke(new Action(drawer.Quit)); }, null, -1, false);
                if (!atStartup) drawer.Dispatcher.BeginInvoke(new Action(drawer.Open), DispatcherPriority.ApplicationIdle);
                return app.Run();
            }
        }
    }

    public class Drawer : Window
    {
        static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-GB");
        static readonly Brush Ink = B("#14222B"), Soft = B("#2E444F"), Accent = B("#11678F"), Card = B("#0F143C4B"), Line = B("#24143C4B"),
            Red = B("#B3372C"), Field = B("#14143C4B"), Clear = Brushes.Transparent, White = Brushes.White;

        readonly Data data;
        readonly DispatcherTimer saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        readonly DispatcherTimer clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        readonly DispatcherTimer undoTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(7) };

        TextBlock dayText, countText, undoText;
        StackPanel tabs, items;
        ScrollViewer tabScroll, itemScroll, stickyScroll;
        TextBox addBox, noteBox, stickyBox;
        Border tabBar, notePanel;
        DockPanel dayRow;
        Grid stickyGrid;
        Button todoView, stickyView, todayButton;
        bool sticky;                // showing sticky notes instead of the to-do list
        DateTime? picked;           // the day chosen in the calendar, or null for today
        DateTime Day { get { return picked ?? DateTime.Today; } }
        Border undoBar, updateBar;
        TextBlock updateText;
        Button pinButton, moreButton;
        Action undo;
        string openTask;
        int renaming = -1;
        bool building, isOpen;

        IntPtr hwnd, previous;
        int x, y, w, h, hiddenX;

        TodoList L { get { return data.Lists[data.Active]; } }

        public Drawer(Data d)
        {
            data = d;
            sticky = data.StickyFirst;
            Title = "Ticksy";
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false; Topmost = true; Background = Clear;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = -20000; Top = 0; Width = 392; Height = 800;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"); FontSize = 14; Foreground = Ink;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            Content = BuildFrame();

            saveTimer.Tick += delegate { SaveNow(); };
            undoTimer.Tick += delegate { HideUndo(); };
            clock.Tick += delegate { CheckReminders(); CheckDaily(); };
            clock.Start();
            Deactivated += delegate { if (isOpen && !data.Pinned) Close(false); };
            PreviewKeyDown += OnKeys;
            Closing += delegate(object s, System.ComponentModel.CancelEventArgs e) { if (!quitting) { e.Cancel = true; Close(true); } };
            Render();

            hwnd = new WindowInteropHelper(this).EnsureHandle();
            HwndSource.FromHwnd(hwnd).CompositionTarget.BackgroundColor = Colors.Transparent;
            Native.Prepare(hwnd);
            ApplyGlass();
        }

        // ---------- Showing and hiding ----------
        public void Toggle()
        {
            if (isOpen) Close(true);
            else if (!Native.GameOrPresentation()) Open();
        }

        public void Open()
        {
            if (!isOpen)
            {
                previous = Native.GetForegroundWindow();
                Native.POINT p; Native.GetCursorPos(out p);
                IntPtr mon = Native.MonitorFromPoint(p, 2);
                var mi = new Native.MONITORINFO { Size = Marshal.SizeOf(typeof(Native.MONITORINFO)) };
                Native.GetMonitorInfo(mon, ref mi);
                uint dx, dy; if (Native.GetDpiForMonitor(mon, 0, out dx, out dy) != 0) dx = 96;
                double s = dx / 96.0;
                int gap = (int)(12 * s);
                w = (int)(392 * s); h = mi.Work.Bottom - mi.Work.Top - 2 * gap; y = mi.Work.Top + gap;
                int shownX = mi.Work.Right - gap - w;
                // With another screen on the right, slide a short way so nothing appears over there.
                bool neighbour = Native.MonitorFromPoint(new Native.POINT { X = mi.Monitor.Right + 20, Y = y + 20 }, 0) != IntPtr.Zero;
                hiddenX = neighbour ? shownX + (int)(40 * s) : mi.Monitor.Right;
                if (!IsVisible) { x = hiddenX; Place(); Show(); }
                Place(); Place();       // twice: the first move can change the scale
                isOpen = true;
                sticky = data.StickyFirst; picked = null;      // always start on the default view, on today
                Render();
                Native.TakeFocus(hwnd);
                Activate();
                FocusBox();
                // Let everything finish drawing off screen first, then slide.
                Dispatcher.BeginInvoke(new Action(delegate { if (isOpen) Slide(shownX, null); }), DispatcherPriority.ContextIdle);
                return;
            }
            Native.TakeFocus(hwnd);
            Activate();
            Later(FocusBox);
        }

        void FocusBox() { if (sticky) stickyBox.Focus(); else addBox.Focus(); }

        void ShowView(bool notes)
        {
            sticky = notes; openTask = null; renaming = -1;
            Render(); FocusBox();
        }

        void GoToDay(DateTime day)
        {
            picked = day.Date; openTask = null;
            Render(); itemScroll.ScrollToTop(); addBox.Focus();
        }

        void Close(bool giveFocusBack)
        {
            if (!isOpen) return;
            isOpen = false;
            if (calendar != null) calendar.IsOpen = false;
            SaveNow(); HideUndo();
            if (giveFocusBack && previous != IntPtr.Zero && Native.IsWindowVisible(previous)) Native.SetForegroundWindow(previous);
            Slide(hiddenX, delegate { Hide(); openTask = null; });
        }

        void Place() { Native.SetWindowPos(hwnd, new IntPtr(-1), x, y, w, h, 0x10); }

        // Moves the finished window once per screen refresh. Nothing is redrawn on the way, so it stays smooth.
        void Slide(int target, Action done)
        {
            int from = x;
            double ms = SystemParameters.ClientAreaAnimation ? 260 : 0;
            var t = Stopwatch.StartNew();
            while (ms > 0)
            {
                double k = t.Elapsed.TotalMilliseconds / ms;
                if (k >= 1) break;
                int next = (int)Math.Round(from + (target - from) * (1 - Math.Pow(1 - k, 4)));
                if (next != x) { x = next; Native.SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, 0x15); }   // keep size and order, stay inactive
                if (Native.DwmFlush() != 0) Thread.Sleep(8);
            }
            x = target; Place();
            if (done != null) done();
        }

        bool quitting;
        public void Quit() { quitting = true; SaveNow(); Application.Current.Shutdown(); }

        // Background: solid white (the default), then two see-through strengths.
        static readonly uint[] Whites = { 0xFFFFFFFF, 0xE6FFFFFF, 0xC8FFFFFF };
        void ApplyGlass() { Native.Glass(hwnd, Whites[Math.Max(0, Math.Min(data.Look, 2))]); }

        void OnKeys(object s, KeyEventArgs e)
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            if (calendar != null && calendar.IsOpen) calendar.IsOpen = false;
            else if (renaming >= 0) { renaming = -1; Render(); }
            else if (openTask != null) { openTask = null; Render(); addBox.Focus(); }
            else Close(true);
        }

        // ---------- Saving, undo, reminders ----------
        void Changed() { saveTimer.Stop(); saveTimer.Start(); }
        public void SaveNow() { saveTimer.Stop(); Store.Save(data); }

        void OfferUndo(string text, Action a) { undo = a; undoText.Text = text; undoBar.Visibility = Visibility.Visible; undoTimer.Stop(); undoTimer.Start(); }
        void HideUndo() { undoTimer.Stop(); undo = null; undoBar.Visibility = Visibility.Collapsed; }

        void CheckReminders()
        {
            var now = DateTime.Now;
            var due = new List<KeyValuePair<TodoList, Todo>>();
            foreach (var l in data.Lists) foreach (var t in l.Tasks)
                if (!t.Done && !t.Reminded && t.RemindAt != null && t.RemindAt <= now) due.Add(new KeyValuePair<TodoList, Todo>(l, t));
            if (due.Count == 0) return;
            foreach (var d in due) d.Value.Reminded = true;
            SaveNow();
            var f = due[0];
            bool ok;
            if (due.Count > 3) ok = Notifier.Show(due.Count + " tasks are due", string.Join(", ", due.Take(3).Select(d => d.Value.Title)) + " and more", delegate { Reveal(f.Key, null); });
            else
            {
                ok = true;
                foreach (var d in due) { var one = d; ok &= Notifier.Show(one.Value.Title, one.Key.Name + " \u00B7 " + When(one.Value), delegate { Reveal(one.Key, one.Value); }); }
            }
            if (!ok) Reveal(f.Key, f.Value);
        }

        // ---------- New versions ----------
        bool checking;
        void CheckDaily()
        {
            if (data.NoUpdateCheck) return;
            DateTime last;
            if (DateTime.TryParse(data.LastUpdateCheck, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out last)
                && Math.Abs((DateTime.UtcNow - last).TotalHours) < 24) return;
            CheckForUpdates(false);
        }

        void CheckForUpdates(bool asked)
        {
            if (checking) return;
            checking = true;
            Updates.Check(delegate(string found)
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    checking = false;
                    data.LastUpdateCheck = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
                    if (found != null) data.FoundVersion = found;
                    if (asked) data.HiddenVersion = "";
                    Changed(); ShowUpdate();
                    if (asked && updateBar.Visibility != Visibility.Visible)
                    {
                        var m = new ContextMenu();
                        m.Items.Add(Item(found == null ? "Could not reach GitHub. Try again later." : "You have the latest version (" + Updates.Current.ToString(2) + ").", delegate { }));
                        OpenMenu(m, moreButton);
                    }
                }));
            });
        }

        void ShowUpdate()
        {
            bool show = Updates.IsNewer(data.FoundVersion) && data.HiddenVersion != data.FoundVersion;
            updateText.Text = "Version " + data.FoundVersion + " is available";
            updateBar.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        }

        void Reveal(TodoList l, Todo t)
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                int i = data.Lists.IndexOf(l);
                if (i >= 0) data.Active = i;
                Open();
                sticky = false; picked = null;
                openTask = t == null ? null : t.Id;
                Render();
            }));
        }

        // ---------- Fixed parts of the drawer ----------
        UIElement BuildFrame()
        {
            var g = new Grid { Margin = new Thickness(20, 16, 20, 20) };
            for (int i = 0; i < 8; i++) g.RowDefinitions.Add(new RowDefinition { Height = i == 5 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });

            // Round window buttons and the view switch
            var top = new DockPanel { Margin = new Thickness(-4, 0, 0, 10) };
            var dots = new StackPanel { Orientation = Orientation.Horizontal };
            dots.Children.Add(Dot("#EE6A5F", "M0,0 L5,5 M5,0 L0,5", "Close (or tap Ctrl)", delegate { Close(true); }));
            pinButton = Dot("#E9B340", "M2.5,0 L2.5,6 M0,2 L5,2", "Keep open", delegate { data.Pinned = !data.Pinned; Changed(); ShowPin(); });
            dots.Children.Add(pinButton);
            Button more = null;
            more = Dot("#5BBB5C", "M0,1 L5,1 M0,4 L5,4", "Options", delegate { OpenMenu(OptionsMenu(), more); });
            dots.Children.Add(more); moreButton = more;
            top.Children.Add(dots);
            var views = new StackPanel { Orientation = Orientation.Horizontal };
            todoView = Btn(Txt("To-do", 12.5, Ink), delegate { ShowView(false); }, "To-do list");
            stickyView = Btn(Txt("Sticky notes", 12.5, Ink), delegate { ShowView(true); }, "Sticky notes");
            foreach (var v in new[] { todoView, stickyView }) { v.Height = 24; v.Padding = new Thickness(11, 0, 11, 1); v.SetValue(Border.CornerRadiusProperty, new CornerRadius(7)); views.Children.Add(v); }
            top.Children.Add(new Border { Background = B("#1F143C4B"), CornerRadius = new CornerRadius(9), Padding = new Thickness(3), Child = views, HorizontalAlignment = HorizontalAlignment.Right });
            top.Background = Clear;
            Put(g, top, 0);

            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            var name = Txt("Ticksy", 30, Ink, true); name.FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"); name.LineHeight = 38;
            head.Children.Add(name);
            countText = Txt("", 13, Soft); countText.HorizontalAlignment = HorizontalAlignment.Right; countText.VerticalAlignment = VerticalAlignment.Bottom; countText.Margin = new Thickness(0, 0, 0, 7);
            head.Children.Add(countText);
            Put(g, head, 1);

            // Lists
            var bar = new DockPanel();
            var plus = Btn(new TextBlock { Text = "+", FontSize = 18, Margin = new Thickness(0, -3, 0, 0) }, delegate { AddList(); }, "New list");
            plus.Width = 32; plus.Height = 32; DockPanel.SetDock(plus, Dock.Right); bar.Children.Add(plus);
            tabs = new StackPanel { Orientation = Orientation.Horizontal };
            tabScroll = new ScrollViewer { Content = tabs, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
            tabScroll.PreviewMouseWheel += delegate(object s, MouseWheelEventArgs e) { tabScroll.ScrollToHorizontalOffset(tabScroll.HorizontalOffset - e.Delta); e.Handled = true; };
            bar.Children.Add(tabScroll);
            tabBar = new Border { Background = B("#1F143C4B"), CornerRadius = new CornerRadius(11), Padding = new Thickness(4), Child = bar, Margin = new Thickness(0, 0, 0, 10) };
            Put(g, tabBar, 2);

            // The day being shown: arrows, the calendar, and Today
            dayRow = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            todayButton = Btn(Txt("Today", 13, Ink), delegate { GoToDay(DateTime.Today); }, "Go to today");
            todayButton.Height = 32; todayButton.Padding = new Thickness(14, 0, 14, 1); todayButton.Margin = new Thickness(6, 0, 0, 0); DockPanel.SetDock(todayButton, Dock.Right); dayRow.Children.Add(todayButton);
            var before = Btn(Txt("\u2039", 18, Ink), delegate { GoToDay(Day.AddDays(-1)); }, "Previous day"); before.Width = 32; before.Height = 32; dayRow.Children.Add(before);
            var after = Btn(Txt("\u203A", 18, Ink), delegate { GoToDay(Day.AddDays(1)); }, "Next day"); after.Width = 32; after.Height = 32; DockPanel.SetDock(after, Dock.Right); dayRow.Children.Add(after);
            var dayFace = new StackPanel { Orientation = Orientation.Horizontal };
            dayFace.Children.Add(new Path { Data = Geometry.Parse("M1,3 L13,3 L13,13 L1,13 Z M1,6.5 L13,6.5 M4.5,1 L4.5,4 M9.5,1 L9.5,4"), Stroke = Accent, StrokeThickness = 1.4, StrokeLineJoin = PenLineJoin.Round, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            dayText = Txt("", 14, Ink, true); dayText.VerticalAlignment = VerticalAlignment.Center; dayFace.Children.Add(dayText);
            Button dayButton = null;
            dayButton = Btn(dayFace, delegate { OpenCalendar(dayButton, Day, GoToDay, d => L.Tasks.Any(t => !t.Done && t.DueAt != null && t.DueAt.Value.Date == d)); }, "Open the calendar");
            dayButton.Height = 32; dayButton.ToolTip = "Pick a day"; dayRow.Children.Add(dayButton);
            Put(g, dayRow, 3);

            addBox = new TextBox { Background = Card, BorderBrush = Line, Tag = "Add a task, then press Enter", Height = 44, FontSize = 14, Padding = new Thickness(11, 0, 11, 0), VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 14), MaxLength = 500 };
            addBox.SetValue(Border.CornerRadiusProperty, new CornerRadius(11));
            Name(addBox, "Add a task");
            addBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key != Key.Enter || addBox.Text.Trim() == "") return;
                var added = new Todo { Title = addBox.Text.Trim() };
                if (picked != null) added.SetDue(picked, false);       // added while looking at another day
                L.Tasks.Insert(0, added);
                addBox.Text = ""; openTask = null; Changed(); Render(); itemScroll.ScrollToTop();
            };
            Put(g, addBox, 4);

            // Sticky notes share the same two rows
            stickyBox = new TextBox { Background = Card, BorderBrush = Line, Tag = "Write a sticky note, then press Enter", MinHeight = 44, MaxHeight = 160, FontSize = 14, Padding = new Thickness(11, 11, 11, 11), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 0, 0, 14), ToolTip = "Shift+Enter starts a new line" };
            stickyBox.SetValue(Border.CornerRadiusProperty, new CornerRadius(11));
            Name(stickyBox, "Write a sticky note");
            stickyBox.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key != Key.Enter || Keyboard.Modifiers == ModifierKeys.Shift) return;
                e.Handled = true; AddSticky();
            };
            Put(g, stickyBox, 4);
            stickyGrid = new Grid { Margin = new Thickness(0, 0, 12, 0) };
            stickyGrid.ColumnDefinitions.Add(new ColumnDefinition());
            stickyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            stickyGrid.ColumnDefinitions.Add(new ColumnDefinition());
            stickyScroll = new ScrollViewer { Content = stickyGrid, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 0, -12, 10), Style = (Style)Application.Current.Resources["Slim"] };
            // The notes are text boxes, which would otherwise keep the wheel to themselves.
            stickyScroll.PreviewMouseWheel += delegate(object s, MouseWheelEventArgs e) { stickyScroll.ScrollToVerticalOffset(stickyScroll.VerticalOffset - e.Delta / 2.0); e.Handled = true; };
            Put(g, stickyScroll, 5);

            items = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
            itemScroll = new ScrollViewer { Content = items, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 0, -12, 10), Style = (Style)Application.Current.Resources["Slim"] };
            Put(g, itemScroll, 5);

            var ub = new DockPanel();
            var un = Btn(new TextBlock { Text = "Undo", Foreground = White, FontWeight = FontWeights.SemiBold, FontSize = 13 }, delegate { var a = undo; HideUndo(); if (a != null) { a(); Changed(); Render(); } }, "Undo");
            un.Padding = new Thickness(10, 5, 10, 5); un.Background = B("#33FFFFFF"); DockPanel.SetDock(un, Dock.Right); ub.Children.Add(un);
            undoText = Txt("", 13, White); undoText.VerticalAlignment = VerticalAlignment.Center; undoText.TextTrimming = TextTrimming.CharacterEllipsis; ub.Children.Add(undoText);
            undoBar = new Border { Background = Ink, CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 6, 6, 6), Margin = new Thickness(0, 0, 0, 10), Child = ub, Visibility = Visibility.Collapsed };
            var upd = new DockPanel();
            var hide = Btn(Cross(), delegate { data.HiddenVersion = data.FoundVersion; Changed(); ShowUpdate(); }, "Hide this message");
            hide.Width = 28; hide.Height = 28; DockPanel.SetDock(hide, Dock.Right); upd.Children.Add(hide);
            var get = Btn(Txt("Download", 13, White, true), delegate { Process.Start(Updates.Page); }, "Open the download page");
            get.Background = Accent; get.Padding = new Thickness(10, 5, 10, 6); get.Margin = new Thickness(8, 0, 4, 0); DockPanel.SetDock(get, Dock.Right); upd.Children.Add(get);
            updateText = Txt("", 13, Ink); updateText.VerticalAlignment = VerticalAlignment.Center; updateText.TextWrapping = TextWrapping.Wrap; upd.Children.Add(updateText);
            updateBar = new Border { Background = B("#DCEBF1"), CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 6, 6, 6), Margin = new Thickness(0, 0, 0, 10), Child = upd, Visibility = Visibility.Collapsed };
            var bars = new StackPanel(); bars.Children.Add(updateBar); bars.Children.Add(undoBar);
            Put(g, bars, 6);

            var n = new StackPanel();
            var nl = Txt("Note", 13, Ink, true); nl.Margin = new Thickness(14, 12, 14, 0); n.Children.Add(nl);
            noteBox = new TextBox { Tag = "Write anything for this list", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 62, MaxHeight = 170, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Background = Clear, BorderBrush = Clear, Padding = new Thickness(11, 4, 11, 10) };
            noteBox.SetValue(Border.CornerRadiusProperty, new CornerRadius(12));
            Name(noteBox, "Note for this list");
            noteBox.TextChanged += delegate { if (!building) { L.Note = noteBox.Text; Changed(); } };
            n.Children.Add(noteBox);
            notePanel = new Border { Background = Card, CornerRadius = new CornerRadius(12), Child = n };
            Put(g, notePanel, 7);
            return g;
        }

        void ShowPin()
        {
            var e = (Ellipse)((Grid)pinButton.Content).Children[0];
            e.Stroke = data.Pinned ? Ink : null; e.StrokeThickness = 1.5;
            ((Path)((Grid)pinButton.Content).Children[1]).Opacity = data.Pinned ? 1 : 0;
            pinButton.ToolTip = data.Pinned ? "Pinned open (click to unpin)" : "Keep open when I click elsewhere";
            Name(pinButton, data.Pinned ? "Unpin" : "Keep open");
        }

        ContextMenu OptionsMenu()
        {
            var m = new ContextMenu();
            int i = data.Active;
            if (!sticky)
            {
                m.Items.Add(Item("Rename \u201C" + L.Name + "\u201D", delegate { Rename(i); }));
                m.Items.Add(Item("Delete \u201C" + L.Name + "\u201D", delegate { DeleteList(i); }, data.Lists.Count > 1));
            }
            var first = Item("Open with the to-do list", delegate { data.StickyFirst = false; Changed(); });
            first.IsChecked = !data.StickyFirst; m.Items.Add(first);
            var second = Item("Open with sticky notes", delegate { data.StickyFirst = true; Changed(); });
            second.IsChecked = data.StickyFirst; m.Items.Add(second);
            var names = new[] { "Solid white", "Slightly see-through", "More see-through" };
            for (int n = 0; n < 3; n++)
            {
                int v = n; var look = Item(names[v], delegate { data.Look = v; ApplyGlass(); Changed(); });
                look.IsChecked = data.Look == v; m.Items.Add(look);
            }
            var s = Item("Start with Windows", delegate { Startup.Enabled = !Startup.Enabled; });
            s.IsChecked = Startup.Enabled; m.Items.Add(s);
            var u = Item("Check for updates every day", delegate { data.NoUpdateCheck = !data.NoUpdateCheck; Changed(); });
            u.IsChecked = !data.NoUpdateCheck; m.Items.Add(u);
            m.Items.Add(Item("Check for updates now", delegate { CheckForUpdates(true); }));
            m.Items.Add(Item("Quit Ticksy", delegate { Quit(); }));
            return m;
        }

        static void OpenMenu(ContextMenu m, UIElement at) { m.PlacementTarget = at; m.Placement = PlacementMode.Bottom; m.IsOpen = true; }
        static MenuItem Item(string text, Action a, bool enabled = true)
        {
            var i = new MenuItem { Header = new TextBlock { Text = text }, IsEnabled = enabled };
            i.Click += delegate { a(); }; return i;
        }

        // ---------- Lists ----------
        void AddList()
        {
            data.Lists.Add(new TodoList { Name = "New list" });
            data.Active = data.Lists.Count - 1; openTask = null; Changed(); Rename(data.Active);
        }
        void Rename(int i) { data.Active = i; renaming = i; Render(); }
        void DeleteList(int i)
        {
            if (data.Lists.Count < 2) return;
            var l = data.Lists[i]; data.Lists.RemoveAt(i);
            data.Active = Math.Min(data.Active, data.Lists.Count - 1); openTask = null; Changed(); Render();
            OfferUndo("Deleted \u201C" + l.Name + "\u201D", delegate { int at = Math.Min(i, data.Lists.Count); data.Lists.Insert(at, l); data.Active = at; });
        }

        void RenderTabs()
        {
            tabs.Children.Clear();
            double width = Math.Max(96, 310.0 / data.Lists.Count);
            for (int n = 0; n < data.Lists.Count; n++)
            {
                int i = n; var l = data.Lists[i]; bool on = i == data.Active;
                if (renaming == i)
                {
                    var box = new TextBox { Text = l.Name, Width = width, Height = 32, FontSize = 13, Padding = new Thickness(6, 0, 6, 0), VerticalContentAlignment = VerticalAlignment.Center, Background = White, MaxLength = 40 };
                    Name(box, "List name");
                    box.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Enter) { FinishRename(l, box.Text); addBox.Focus(); } };
                    box.LostKeyboardFocus += delegate { if (!building && renaming == i) Later(delegate { if (renaming == i) FinishRename(l, box.Text); }); };
                    tabs.Children.Add(box);
                    Later(delegate { box.Focus(); box.SelectAll(); box.BringIntoView(); });
                    continue;
                }
                var t = Txt(l.Name, 13, Ink, on); t.TextTrimming = TextTrimming.CharacterEllipsis; t.TextWrapping = TextWrapping.NoWrap; t.Margin = new Thickness(8, 0, 8, 0);
                var b = Btn(t, delegate { data.Active = i; openTask = null; Changed(); Render(); }, l.Name);
                b.Width = width; b.Height = 32; b.Background = on ? White : Clear;
                if (l.Name.Length > 11) b.ToolTip = l.Name;
                b.MouseDoubleClick += delegate { Rename(i); };
                var m = new ContextMenu();
                m.Items.Add(Item("Rename", delegate { Rename(i); }));
                m.Items.Add(Item("Move left", delegate { MoveList(i, -1); }, i > 0));
                m.Items.Add(Item("Move right", delegate { MoveList(i, 1); }, i < data.Lists.Count - 1));
                m.Items.Add(Item("Delete", delegate { DeleteList(i); }, data.Lists.Count > 1));
                b.ContextMenu = m;
                tabs.Children.Add(b);
                if (on) Later(delegate { b.BringIntoView(); });
            }
        }
        void FinishRename(TodoList l, string name) { renaming = -1; if (name.Trim() != "") l.Name = name.Trim(); Changed(); Render(); }
        void MoveList(int i, int by)
        {
            var active = L; var l = data.Lists[i]; data.Lists.RemoveAt(i); data.Lists.Insert(i + by, l);
            data.Active = data.Lists.IndexOf(active); Changed(); Render();
        }

        // ---------- Tasks ----------
        void Render()
        {
            building = true;
            try
            {
                ShowPin(); ShowUpdate();
                foreach (var e in new UIElement[] { tabBar, dayRow, addBox, itemScroll, notePanel }) e.Visibility = sticky ? Visibility.Collapsed : Visibility.Visible;
                stickyBox.Visibility = stickyScroll.Visibility = sticky ? Visibility.Visible : Visibility.Collapsed;
                todoView.Background = sticky ? Clear : White; ((TextBlock)todoView.Content).FontWeight = sticky ? FontWeights.Normal : FontWeights.SemiBold;
                stickyView.Background = sticky ? White : Clear; ((TextBlock)stickyView.Content).FontWeight = sticky ? FontWeights.SemiBold : FontWeights.Normal;
                if (sticky) { RenderStickies(); return; }

                var today = DateTime.Today;
                if (picked == today) picked = null;
                bool now = picked == null;
                dayText.Text = Day.ToString(Day.Year == today.Year ? "dddd d MMMM" : "ddd d MMMM yyyy", En);
                todayButton.Background = now ? Accent : Field;
                ((TextBlock)todayButton.Content).Foreground = now ? White : Ink;
                addBox.Tag = now ? "Add a task, then press Enter" : "Add a task for " + Day.ToString("ddd d MMMM", En);

                // Today also holds tasks without a date and overdue ones. Later tasks wait under Upcoming.
                var shown = L.Tasks.Where(t => OnDay(t, Day)).ToList();
                int done = shown.Count(t => t.Done);
                countText.Text = shown.Count == 0 ? "" : done + " of " + shown.Count + " done";
                RenderTabs();
                if (noteBox.Text != (L.Note ?? "")) noteBox.Text = L.Note ?? "";
                items.Children.Clear();
                var active = shown.Where(t => !t.Done).ToList();
                if (!now) active.AddRange(L.Tasks.Where(t => t.Id == openTask && !t.Done && !shown.Contains(t)));   // moved to another day while being edited
                if (!now && shown.Count == 0 && active.Count == 0)
                {
                    var e = Txt("Nothing in " + L.Name + " for this day.", 14, Soft); e.TextWrapping = TextWrapping.Wrap; e.Margin = new Thickness(2, 6, 0, 0); items.Children.Add(e);
                }
                if (now && L.Tasks.Count == 0)
                {
                    var e = Txt("No tasks in " + L.Name + " yet.", 14, Soft); e.Margin = new Thickness(2, 6, 0, 0); items.Children.Add(e);
                    var tip = Txt("Tap Ctrl on its own to open or close Ticksy.", 13, Soft); tip.Margin = new Thickness(2, 4, 0, 0); items.Children.Add(tip);
                }
                foreach (var t in active.OrderByDescending(t => t.Priority).ThenBy(t => t.DueAt ?? DateTime.MaxValue)) items.Children.Add(TaskCard(t));
                var later = now ? L.Tasks.Where(t => !t.Done && !shown.Contains(t)).OrderBy(t => t.DueAt).ToList() : new List<Todo>();
                if (later.Count > 0)
                {
                    var u = Txt("Upcoming", 13, Soft, true); u.Margin = new Thickness(2, 6, 0, 8); items.Children.Add(u);
                    foreach (var t in later) items.Children.Add(TaskCard(t));
                }
                if (done > 0)
                {
                    var d = new DockPanel { Margin = new Thickness(2, 6, 0, 2) };
                    var clear = Btn(Txt("Clear", 13, Accent, true), delegate { ClearDone(); }, "Clear completed tasks");
                    clear.Padding = new Thickness(8, 3, 8, 3); DockPanel.SetDock(clear, Dock.Right); d.Children.Add(clear);
                    var c = Txt("Completed", 13, Soft, true); c.VerticalAlignment = VerticalAlignment.Center; d.Children.Add(c);
                    items.Children.Add(d);
                    foreach (var t in shown.Where(t => t.Done)) items.Children.Add(TaskCard(t));
                }
            }
            finally { building = false; }
        }

        static bool OnDay(Todo t, DateTime day)
        {
            var due = t.DueAt;
            if (day == DateTime.Today) return due == null || due.Value.Date <= day;
            return due != null && due.Value.Date == day;
        }

        // Clears only the completed tasks on screen, not those of other days.
        void ClearDone()
        {
            var l = L; var day = Day; var gone = l.Tasks.Where(t => t.Done && OnDay(t, day)).ToList();
            l.Tasks.RemoveAll(t => gone.Contains(t)); openTask = null; Changed(); Render();
            OfferUndo(gone.Count == 1 ? "Cleared 1 task" : "Cleared " + gone.Count + " tasks", delegate { l.Tasks.AddRange(gone); });
        }

        // ---------- Sticky notes ----------
        static readonly string[] Papers = { "#FFEBA6", "#FFD6C6", "#D0ECCB", "#CBE5F5", "#E4D9F6" };
        static readonly string[] Inks = { "#E9B340", "#EE8A6F", "#5BBB5C", "#4A9CC4", "#9A7BD0" };
        static readonly string[] PaperNames = { "Yellow", "Coral", "Green", "Blue", "Purple" };

        void AddSticky()
        {
            string text = stickyBox.Text.Trim();
            if (text == "") return;
            // Each new note takes the next colour, so they are easy to tell apart.
            int color = data.Stickies.Count == 0 ? 0 : (data.Stickies[0].Color + 1) % Papers.Length;
            data.Stickies.Insert(0, new Sticky { Text = text, Color = color });
            stickyBox.Text = ""; Changed(); Render(); stickyScroll.ScrollToTop();
        }

        void RenderStickies()
        {
            int n = data.Stickies.Count;
            countText.Text = n == 0 ? "" : n == 1 ? "1 note" : n + " notes";
            stickyGrid.Children.Clear();
            if (n == 0)
            {
                var e = Txt("No sticky notes yet. Write anything you want to keep in sight.", 14, Soft); e.TextWrapping = TextWrapping.Wrap; e.Margin = new Thickness(2, 6, 0, 0);
                Grid.SetColumnSpan(e, 3); stickyGrid.Children.Add(e); return;
            }
            var left = new StackPanel(); var right = new StackPanel(); Grid.SetColumn(right, 2);
            stickyGrid.Children.Add(left); stickyGrid.Children.Add(right);
            double a = 0, b = 0;
            foreach (var s in data.Stickies)
            {
                // Put each note in the shorter column, going by a rough count of its lines.
                double tall = Math.Max(7, 3 + (s.Text ?? "").Split('\n').Sum(line => 1 + line.Length / 19));
                if (a <= b) { left.Children.Add(StickyCard(s)); a += tall; } else { right.Children.Add(StickyCard(s)); b += tall; }
            }
        }

        UIElement StickyCard(Sticky s)
        {
            int color = Math.Max(0, Math.Min(s.Color, Papers.Length - 1));
            var body = new DockPanel();
            var paper = new Border { Background = B(Papers[color]), CornerRadius = new CornerRadius(12), MinHeight = 140, Padding = new Thickness(4, 4, 4, 5), Margin = new Thickness(0, 0, 0, 10), Child = body };

            // Colours and delete, shown while the note is pointed at or being edited
            var tools = new DockPanel { Opacity = 0, Margin = new Thickness(5, 0, 2, 0) }; DockPanel.SetDock(tools, Dock.Bottom);
            var x = Btn(Cross(), delegate
            {
                int at = data.Stickies.IndexOf(s); data.Stickies.Remove(s); Changed(); Render();
                OfferUndo("Deleted a sticky note", delegate { data.Stickies.Insert(Math.Min(at, data.Stickies.Count), s); });
            }, "Delete this note");
            x.Width = 26; x.Height = 26; x.ToolTip = "Delete this note"; DockPanel.SetDock(x, Dock.Right); tools.Children.Add(x);
            var colors = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
            for (int n = 0; n < Papers.Length; n++)
            {
                int v = n;
                var c = Btn(new Ellipse { Width = 12, Height = 12, Fill = B(Inks[v]), Stroke = v == color ? Ink : null, StrokeThickness = 1.5 }, delegate { s.Color = v; Changed(); Render(); }, PaperNames[v]);
                c.Width = 20; c.Height = 26; c.ToolTip = PaperNames[v]; colors.Children.Add(c);
            }
            tools.Children.Add(colors); body.Children.Add(tools);
            Action show = delegate { tools.Opacity = paper.IsMouseOver || paper.IsKeyboardFocusWithin ? 1 : 0; };
            paper.MouseEnter += delegate { show(); }; paper.MouseLeave += delegate { show(); }; paper.IsKeyboardFocusWithinChanged += delegate { show(); };

            var box = new TextBox { Text = s.Text ?? "", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, FontSize = 14, Background = Clear, BorderBrush = Clear, Padding = new Thickness(6, 5, 6, 5), Tag = "Empty note" };
            Name(box, "Sticky note");
            box.TextChanged += delegate { s.Text = box.Text; Changed(); };
            body.Children.Add(box);
            return paper;
        }

        UIElement TaskCard(Todo t)
        {
            bool open = openTask == t.Id;
            var body = new StackPanel();
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var check = Check(t.Done, 22, delegate { t.Done = !t.Done; if (t.Done && openTask == t.Id) openTask = null; Changed(); Render(); }, (t.Done ? "Mark as not done: " : "Mark as done: ") + t.Title);
            check.VerticalAlignment = VerticalAlignment.Top; row.Children.Add(check);

            UIElement middle;
            if (open)
            {
                var box = new TextBox { Text = t.Title, FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 0, 0, 0), Padding = new Thickness(6, 3, 6, 4), MaxLength = 500, Background = Field, BorderBrush = Clear };
                Name(box, "Task name");
                box.TextChanged += delegate { if (box.Text.Trim() != "") { t.Title = box.Text.Trim(); Changed(); } };
                box.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Enter) { openTask = null; Render(); addBox.Focus(); } };
                middle = box;
            }
            else
            {
                var text = new StackPanel();
                var title = Txt(t.Title, 15, t.Done ? Soft : Ink, !t.Done); title.TextWrapping = TextWrapping.Wrap;
                if (t.Done) title.TextDecorations = TextDecorations.Strikethrough;
                text.Children.Add(title);
                if (t.DueAt != null && !t.Done)
                {
                    bool late = t.HasTime ? t.DueAt < DateTime.Now : t.DueAt.Value.Date < DateTime.Today;
                    var due = Txt((late ? "Overdue: " : "") + When(t), 12, late ? Red : Soft); due.Margin = new Thickness(0, 1, 0, 0); text.Children.Add(due);
                }
                var b = Btn(text, delegate { openTask = t.Id; Render(); }, "Edit " + t.Title);
                b.HorizontalContentAlignment = HorizontalAlignment.Stretch; b.Padding = new Thickness(6, 3, 6, 4); b.Margin = new Thickness(4, 0, 0, 0); b.VerticalAlignment = VerticalAlignment.Top;
                middle = b;
            }
            Grid.SetColumn(middle, 1); row.Children.Add(middle);

            if (t.Priority > 0 && !t.Done && !open)
            {
                var pill = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(9, 1, 9, 2), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(6, 4, 0, 0),
                    Background = B(t.Priority == 3 ? "#B3372C" : t.Priority == 2 ? "#F3D28C" : "#D3E4EB"),
                    Child = Txt(PriorityNames[t.Priority], 12, B(t.Priority == 3 ? "#FFFFFF" : t.Priority == 2 ? "#4A3200" : "#23414E")) };
                Grid.SetColumn(pill, 2); row.Children.Add(pill);
            }
            body.Children.Add(row);

            if (open) body.Children.Add(Details(t));
            else if (!t.Done && t.Steps.Count > 0)
            {
                var steps = new StackPanel { Margin = new Thickness(28, 4, 0, 2) };
                foreach (var one in t.Steps)
                {
                    var st = one;
                    var line = new DockPanel();
                    var mark = Circle(st.Done, 14); mark.VerticalAlignment = VerticalAlignment.Top; mark.Margin = new Thickness(0, 2, 9, 0); line.Children.Add(mark);
                    var tx = Txt(st.Title, 13, st.Done ? Soft : Ink); tx.TextWrapping = TextWrapping.Wrap; if (st.Done) tx.TextDecorations = TextDecorations.Strikethrough; line.Children.Add(tx);
                    var b = Btn(line, delegate { st.Done = !st.Done; Changed(); Render(); }, (st.Done ? "Mark as not done: " : "Mark as done: ") + st.Title);
                    b.HorizontalContentAlignment = HorizontalAlignment.Stretch; b.Padding = new Thickness(4, 3, 4, 3);
                    steps.Children.Add(b);
                }
                body.Children.Add(steps);
            }
            return new Border { Background = open ? White : t.Done ? Clear : Card, BorderBrush = open ? Line : Clear, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(11, t.Done ? 3 : 9, 11, t.Done ? 3 : 9), Margin = new Thickness(0, 0, 0, t.Done ? 0 : 8), Child = body };
        }

        static readonly string[] PriorityNames = { "None", "Low", "Medium", "High" };

        UIElement Details(Todo t)
        {
            var p = new StackPanel { Margin = new Thickness(32, 8, 0, 2) };

            foreach (var one in t.Steps)
            {
                var st = one; var line = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
                var c = Check(st.Done, 14, delegate { st.Done = !st.Done; Changed(); Render(); }, st.Title); line.Children.Add(c);
                var x = Btn(Cross(), delegate { int i = t.Steps.IndexOf(st); t.Steps.Remove(st); Changed(); Render(); OfferUndo("Deleted a subtask", delegate { t.Steps.Insert(Math.Min(i, t.Steps.Count), st); }); }, "Delete subtask");
                x.Width = 26; x.Height = 26; DockPanel.SetDock(x, Dock.Right); line.Children.Add(x);
                var box = new TextBox { Text = st.Title, FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 0, 2, 0), Padding = new Thickness(6, 3, 6, 3), MaxLength = 300, Background = Field, BorderBrush = Clear };
                Name(box, "Subtask name");
                box.TextChanged += delegate { if (box.Text.Trim() != "") { st.Title = box.Text.Trim(); Changed(); } };
                line.Children.Add(box); p.Children.Add(line);
            }
            var add = new TextBox { Tag = "Add a subtask, then press Enter", FontSize = 13, MaxLength = 300, Background = Field, BorderBrush = Clear };
            Name(add, "Add a subtask");
            add.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                if (add.Text.Trim() == "") return;
                t.Steps.Add(new Step { Title = add.Text.Trim() }); focusStep = true; Changed(); Render();
            };
            p.Children.Add(add);
            if (focusStep) { focusStep = false; Later(delegate { add.Focus(); }); }

            p.Children.Add(Label("Priority"));
            var pr = new UniformGrid { Rows = 1, Margin = new Thickness(0, 0, -4, 0) };
            for (int n = 0; n < 4; n++)
            {
                int v = n;
                pr.Children.Add(Chip(PriorityNames[v], t.Priority == v, delegate { t.Priority = v; Changed(); Render(); }));
            }
            p.Children.Add(pr);

            p.Children.Add(Label("Due"));
            var hint = Txt("", 12, Soft); hint.TextWrapping = TextWrapping.Wrap; hint.Margin = new Thickness(2, 6, 0, 0);
            Action showHint = delegate
            {
                hint.Text = t.RemindAt == null ? "" : t.RemindAt > DateTime.Now ? "Reminder " + t.RemindAt.Value.ToString("ddd d MMM, HH:mm", En)
                    : t.Reminded ? "That reminder time has passed. Pick a later time to be reminded." : "";
                hint.Visibility = hint.Text == "" ? Visibility.Collapsed : Visibility.Visible;
            };
            var today = DateTime.Today; var d = t.DueAt;
            Action<DateTime> setDay = delegate(DateTime day) { t.SetDue(day.Date + (t.HasTime ? t.DueAt.Value.TimeOfDay : TimeSpan.Zero), t.HasTime); Changed(); Render(); };
            var days = new UniformGrid { Rows = 1, Margin = new Thickness(0, 0, -4, 0) };
            days.Children.Add(Chip("Today", d != null && d.Value.Date == today, delegate { setDay(today); }));
            days.Children.Add(Chip("Tomorrow", d != null && d.Value.Date == today.AddDays(1), delegate { setDay(today.AddDays(1)); }));
            bool other = d != null && d.Value.Date != today && d.Value.Date != today.AddDays(1);
            Button pick = null;
            pick = Chip(other ? d.Value.ToString("d MMM", En) : "Pick date", other, delegate { OpenCalendar(pick, d ?? today, setDay); });
            days.Children.Add(pick);
            p.Children.Add(days);

            var tl = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            var time = new TextBox { Tag = "Time, e.g. 18:30", Background = Field, BorderBrush = Clear, Width = 128, HorizontalAlignment = HorizontalAlignment.Left, FontSize = 13, Text = t.HasTime ? t.DueAt.Value.ToString("HH:mm") : "" };
            Name(time, "Time");
            Func<bool> commit = delegate
            {
                string old = t.HasTime ? t.DueAt.Value.ToString("HH:mm") : "";
                if (time.Text.Trim() == old) return false;
                TimeSpan at;
                if (time.Text.Trim() == "") { if (t.DueAt != null) t.SetDue(t.DueAt.Value.Date, false); }
                else if (ParseTime(time.Text, out at))
                {
                    var day = t.DueAt != null ? t.DueAt.Value.Date : today + at > DateTime.Now ? today : today.AddDays(1);
                    t.SetDue(day + at, true); time.Text = t.DueAt.Value.ToString("HH:mm");
                }
                else { time.Text = old; return false; }
                Changed(); showHint(); return true;
            };
            time.LostKeyboardFocus += delegate { if (!building) commit(); };
            time.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Enter && commit()) Render(); };
            tl.Children.Add(time);
            if (d != null)
            {
                var cl = Btn(Txt("Remove date", 13, Accent), delegate { t.SetDue(null, false); Changed(); Render(); }, "Remove date");
                cl.Padding = new Thickness(8, 5, 8, 5); cl.HorizontalAlignment = HorizontalAlignment.Right; tl.Children.Add(cl);
            }
            p.Children.Add(tl); p.Children.Add(hint); showHint();

            var foot = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            var del = Btn(Txt("Delete task", 13, Red), delegate
            {
                var l = L; int i = l.Tasks.IndexOf(t); l.Tasks.Remove(t); openTask = null; Changed(); Render();
                OfferUndo("Deleted \u201C" + t.Title + "\u201D", delegate { l.Tasks.Insert(Math.Min(i, l.Tasks.Count), t); });
            }, "Delete task");
            del.Padding = new Thickness(8, 6, 8, 6); del.Margin = new Thickness(-8, 0, 0, 0); foot.Children.Add(del);
            var ok = Btn(Txt("Done editing", 13, White, true), delegate { openTask = null; Render(); addBox.Focus(); }, "Done editing");
            ok.Background = Accent; ok.Padding = new Thickness(12, 6, 12, 7); ok.HorizontalAlignment = HorizontalAlignment.Right; foot.Children.Add(ok);
            p.Children.Add(foot);
            return p;
        }
        bool focusStep;

        static bool ParseTime(string s, out TimeSpan t)
        {
            t = TimeSpan.Zero;
            var m = Regex.Match(s.Trim().ToLowerInvariant(), @"^(\d{1,2})(?:\s*[:h.]?\s*(\d{2})|\s*h)?\s*(am|pm)?$");
            if (!m.Success) return false;
            int h = int.Parse(m.Groups[1].Value), min = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0;
            if (m.Groups[3].Success) { if (h < 1 || h > 12) return false; h = h % 12 + (m.Groups[3].Value == "pm" ? 12 : 0); }
            if (h > 23 || min > 59) return false;
            t = new TimeSpan(h, min, 0); return true;
        }

        static string When(Todo t)
        {
            var d = t.DueAt.Value; int days = (d.Date - DateTime.Today).Days;
            string day = days == 0 ? "Today" : days == 1 ? "Tomorrow" : days == -1 ? "Yesterday" : d.ToString(d.Year == DateTime.Today.Year ? "ddd d MMM" : "d MMM yyyy", En);
            return t.HasTime ? day + ", " + d.ToString("HH:mm") : day;
        }

        Popup calendar;
        void OpenCalendar(UIElement at, DateTime start, Action<DateTime> chosen, Func<DateTime, bool> hasTasks = null)
        {
            var pop = new Popup { PlacementTarget = at, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 4 };
            var month = new DateTime(start.Year, start.Month, 1);
            var box = new StackPanel { Width = 238 };
            pop.Child = new Border { Background = B("#FAFDFE"), BorderBrush = B("#C4D3DA"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(10), Child = box };
            TextElement.SetFontFamily(pop.Child, FontFamily);
            Action draw = null;
            draw = delegate
            {
                box.Children.Clear();
                var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
                var back = Btn(Txt("\u2039", 18, Ink), delegate { month = month.AddMonths(-1); draw(); }, "Previous month"); back.Width = 32; back.Height = 32; head.Children.Add(back);
                var next = Btn(Txt("\u203A", 18, Ink), delegate { month = month.AddMonths(1); draw(); }, "Next month"); next.Width = 32; next.Height = 32; DockPanel.SetDock(next, Dock.Right); head.Children.Add(next);
                var name = Txt(month.ToString("MMMM yyyy", En), 14, Ink, true); name.HorizontalAlignment = HorizontalAlignment.Center; name.VerticalAlignment = VerticalAlignment.Center; head.Children.Add(name);
                box.Children.Add(head);
                var g = new UniformGrid { Columns = 7 };
                foreach (var n in new[] { "Mo", "Tu", "We", "Th", "Fr", "Sa", "Su" }) { var c = Txt(n, 12, Soft); c.HorizontalAlignment = HorizontalAlignment.Center; c.Margin = new Thickness(0, 2, 0, 4); g.Children.Add(c); }
                for (int i = ((int)month.DayOfWeek + 6) % 7; i > 0; i--) g.Children.Add(new Border());
                for (int i = 0; i < DateTime.DaysInMonth(month.Year, month.Month); i++)
                {
                    var day = month.AddDays(i); bool sel = day == start.Date, now = day == DateTime.Today;
                    bool busy = hasTasks != null && hasTasks(day);
                    var face = new Grid { Height = 32, Width = 32 };
                    var number = Txt(day.Day.ToString(), 13, sel ? White : now ? Accent : Ink, sel || now); number.HorizontalAlignment = HorizontalAlignment.Center; number.VerticalAlignment = VerticalAlignment.Center; face.Children.Add(number);
                    if (busy) face.Children.Add(new Ellipse { Width = 4, Height = 4, Fill = sel ? White : Accent, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 3) });
                    var b = Btn(face, delegate { pop.IsOpen = false; chosen(day); }, day.ToString("d MMMM yyyy", En) + (busy ? ", has tasks" : ""));
                    b.Height = 32; b.SetValue(Border.CornerRadiusProperty, new CornerRadius(16)); if (sel) b.Background = Accent;
                    g.Children.Add(b);
                }
                box.Children.Add(g);
            };
            draw();
            calendar = pop;
            pop.IsOpen = true;
        }

        // ---------- Small building blocks ----------
        static Brush B(string hex) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }
        static void Put(Grid g, UIElement e, int row) { Grid.SetRow(e, row); g.Children.Add(e); }
        static new void Name(DependencyObject o, string n) { AutomationProperties.SetName(o, n); }
        void Later(Action a) { Dispatcher.BeginInvoke(a, DispatcherPriority.Input); }
        static TextBlock Txt(string s, double size, Brush c, bool bold = false) { return new TextBlock { Text = s, FontSize = size, Foreground = c, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal }; }
        static Button Btn(object content, Action a, string name)
        {
            var b = new Button { Content = content, Style = (Style)Application.Current.Resources["Bare"] };
            b.Click += delegate { a(); }; Name(b, name); return b;
        }
        static Button Chip(string text, bool on, Action a)
        {
            var b = Btn(Txt(text, 12.5, on ? White : Ink, on), a, text);
            b.Background = on ? Accent : B("#14143C4B"); b.Height = 30; b.Margin = new Thickness(0, 0, 4, 0); return b;
        }
        static TextBlock Label(string s) { var t = Txt(s, 12, Soft, true); t.Margin = new Thickness(2, 12, 0, 5); return t; }
        static Path Cross() { return new Path { Data = Geometry.Parse("M0,0 L8,8 M8,0 L0,8"), Stroke = Soft, StrokeThickness = 1.5 }; }
        static Button Dot(string color, string glyph, string tip, Action a)
        {
            var g = new Grid { Width = 13, Height = 13 };
            g.Children.Add(new Ellipse { Fill = B(color) });
            var p = new Path { Data = Geometry.Parse(glyph), Stroke = B("#99000000"), StrokeThickness = 1.2, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0 };
            g.Children.Add(p);
            var b = Btn(g, a, tip); b.Width = 22; b.Height = 24; b.ToolTip = tip; b.SetValue(Border.CornerRadiusProperty, new CornerRadius(11));
            b.MouseEnter += delegate { p.Tag = p.Opacity; p.Opacity = 1; };
            b.MouseLeave += delegate { p.Opacity = b.ToolTip is string && ((string)b.ToolTip).StartsWith("Pinned") ? 1 : 0; };
            return b;
        }
        static Grid Circle(bool on, double size)
        {
            var g = new Grid { Width = size, Height = size };
            g.Children.Add(new Ellipse { Fill = on ? Accent : B("#01FFFFFF"), Stroke = Accent, StrokeThickness = size > 18 ? 2 : 1.5 });
            if (on) g.Children.Add(new Path { Data = Geometry.Parse("M0,3.5 L3,6.5 L8,0"), Stroke = White, StrokeThickness = 2, Stretch = Stretch.Uniform, Width = size * 0.45, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
            return g;
        }
        static Button Check(bool on, double size, Action a, string name)
        {
            var b = Btn(Circle(on, size), a, name); b.Width = b.Height = size + 6; b.SetValue(Border.CornerRadiusProperty, new CornerRadius(size)); return b;
        }
    }
}
