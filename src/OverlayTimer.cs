// Overlay Timer - an always-on-top focus / stopwatch / countdown widget for Windows.
// Pure-code WPF (no XAML) so it compiles with the csc.exe that ships with Windows (.NET Framework 4.x).
// Build: see build.ps1

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using WF = System.Windows.Forms;
using SD = System.Drawing;

namespace OverlayTimer
{
    enum Mode { Focus, Stopwatch, Countdown }
    enum Phase { Work, ShortBreak, LongBreak }

    // ---------------------------------------------------------------- settings
    class Settings
    {
        public Mode Mode = Mode.Focus;
        public double Left = double.NaN, Top = double.NaN;
        public int CountdownSeconds = 600;
        public int WorkMin = 25, ShortMin = 5, LongMin = 15, LongEvery = 4;
        public bool AutoStart = true, Sound = true, ClickThrough = false;
        public double Scale = 1.0, BgOpacity = 0.8;
        public string Task = "";
        public string Distractions = "youtube, reddit, twitter, instagram, facebook, tiktok, netflix, twitch";
        // quirks
        public bool QBreath = true, QSleepy = true, QTick = true, QFade = true, QSnap = true,
                    QFullscreen = true, QNudge = true, QShake = true;

        public static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public static string Dir { get { return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OverlayTimer"); } }
        static string FilePath { get { return System.IO.Path.Combine(Dir, "settings.ini"); } }

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                if (!File.Exists(FilePath)) return s;
                foreach (var raw in File.ReadAllLines(FilePath))
                {
                    int i = raw.IndexOf('=');
                    if (i <= 0) continue;
                    string k = raw.Substring(0, i).Trim(), v = raw.Substring(i + 1).Trim();
                    switch (k)
                    {
                        case "mode": Mode m; if (Enum.TryParse(v, out m)) s.Mode = m; break;
                        case "left": s.Left = D(v, s.Left); break;
                        case "top": s.Top = D(v, s.Top); break;
                        case "countdown": s.CountdownSeconds = Math.Max(1, I(v, s.CountdownSeconds)); break;
                        case "work": s.WorkMin = Math.Max(1, I(v, s.WorkMin)); break;
                        case "short": s.ShortMin = Math.Max(1, I(v, s.ShortMin)); break;
                        case "long": s.LongMin = Math.Max(1, I(v, s.LongMin)); break;
                        case "longEvery": s.LongEvery = Math.Max(1, I(v, s.LongEvery)); break;
                        case "autoStart": s.AutoStart = B(v, s.AutoStart); break;
                        case "sound": s.Sound = B(v, s.Sound); break;
                        case "clickThrough": s.ClickThrough = B(v, s.ClickThrough); break;
                        case "scale": s.Scale = Math.Max(0.5, Math.Min(3, D(v, s.Scale))); break;
                        case "bgOpacity": s.BgOpacity = Math.Max(0.1, Math.Min(1, D(v, s.BgOpacity))); break;
                        case "task": s.Task = v; break;
                        case "distractions": s.Distractions = v; break;
                        case "qBreath": s.QBreath = B(v, s.QBreath); break;
                        case "qSleepy": s.QSleepy = B(v, s.QSleepy); break;
                        case "qTick": s.QTick = B(v, s.QTick); break;
                        case "qFade": s.QFade = B(v, s.QFade); break;
                        case "qSnap": s.QSnap = B(v, s.QSnap); break;
                        case "qFullscreen": s.QFullscreen = B(v, s.QFullscreen); break;
                        case "qNudge": s.QNudge = B(v, s.QNudge); break;
                        case "qShake": s.QShake = B(v, s.QShake); break;
                    }
                }
            }
            catch { }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                File.WriteAllLines(FilePath, new[] {
                    "mode=" + Mode,
                    "left=" + Left.ToString("R", Inv),
                    "top=" + Top.ToString("R", Inv),
                    "countdown=" + CountdownSeconds.ToString(Inv),
                    "work=" + WorkMin.ToString(Inv),
                    "short=" + ShortMin.ToString(Inv),
                    "long=" + LongMin.ToString(Inv),
                    "longEvery=" + LongEvery.ToString(Inv),
                    "autoStart=" + AutoStart,
                    "sound=" + Sound,
                    "clickThrough=" + ClickThrough,
                    "scale=" + Scale.ToString("R", Inv),
                    "bgOpacity=" + BgOpacity.ToString("R", Inv),
                    "task=" + OneLine(Task),
                    "distractions=" + OneLine(Distractions),
                    "qBreath=" + QBreath, "qSleepy=" + QSleepy, "qTick=" + QTick, "qFade=" + QFade,
                    "qSnap=" + QSnap, "qFullscreen=" + QFullscreen, "qNudge=" + QNudge, "qShake=" + QShake,
                });
            }
            catch { }
        }

        public static string OneLine(string v) { return (v ?? "").Replace("\r", " ").Replace("\n", " ").Trim(); }
        static double D(string v, double d) { double r; return double.TryParse(v, NumberStyles.Float, Inv, out r) ? r : d; }
        static int I(string v, int d) { int r; return int.TryParse(v, NumberStyles.Integer, Inv, out r) ? r : d; }
        static bool B(string v, bool d) { bool r; return bool.TryParse(v, out r) ? r : d; }
    }

    // ---------------------------------------------------------------- stats
    class DayStat { public double Seconds; public int Sessions; }

    class Stats
    {
        readonly Dictionary<DateTime, DayStat> days = new Dictionary<DateTime, DayStat>();
        public bool Dirty;
        static string DailyPath { get { return System.IO.Path.Combine(Settings.Dir, "daily.csv"); } }
        static string SessionsPath { get { return System.IO.Path.Combine(Settings.Dir, "sessions.csv"); } }

        public static Stats Load()
        {
            var st = new Stats();
            try
            {
                if (!File.Exists(DailyPath)) return st;
                foreach (var line in File.ReadAllLines(DailyPath))
                {
                    var p = line.Split(',');
                    DateTime d; double sec; int n;
                    if (p.Length >= 3 && DateTime.TryParseExact(p[0], "yyyy-MM-dd", Settings.Inv, DateTimeStyles.None, out d)
                        && double.TryParse(p[1], NumberStyles.Float, Settings.Inv, out sec) && int.TryParse(p[2], out n))
                        st.days[d.Date] = new DayStat { Seconds = sec, Sessions = n };
                }
            }
            catch { }
            return st;
        }

        public void Save()
        {
            if (!Dirty) return;
            try
            {
                Directory.CreateDirectory(Settings.Dir);
                var keys = new List<DateTime>(days.Keys);
                keys.Sort();
                var lines = new List<string>();
                foreach (var k in keys)
                    lines.Add(k.ToString("yyyy-MM-dd", Settings.Inv) + "," + Math.Round(days[k].Seconds).ToString(Settings.Inv) + "," + days[k].Sessions);
                File.WriteAllLines(DailyPath, lines);
                Dirty = false;
            }
            catch { }
        }

        public DayStat Day(DateTime d)
        {
            DayStat x;
            return days.TryGetValue(d.Date, out x) ? x : new DayStat();
        }

        DayStat Today()
        {
            DayStat x;
            if (!days.TryGetValue(DateTime.Today, out x)) { x = new DayStat(); days[DateTime.Today] = x; }
            return x;
        }

        public void AddFocus(double seconds)
        {
            Today().Seconds += seconds;
            Dirty = true;
        }

        public void AddSession(int minutes, string task)
        {
            Today().Sessions++;
            Dirty = true;
            Save();
            try
            {
                File.AppendAllText(SessionsPath, DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", Settings.Inv) + "," + minutes + "," +
                    Settings.OneLine(task) + Environment.NewLine);
            }
            catch { }
        }

        // Consecutive days (ending today, or yesterday if nothing is done yet today) with at least one finished session.
        public int Streak()
        {
            var d = DateTime.Today;
            if (Day(d).Sessions == 0) d = d.AddDays(-1);
            int n = 0;
            while (Day(d).Sessions > 0) { n++; d = d.AddDays(-1); }
            return n;
        }

        // (time, minutes, task) for sessions finished today, newest first.
        public List<string[]> TodayLog()
        {
            var r = new List<string[]>();
            try
            {
                if (!File.Exists(SessionsPath)) return r;
                string prefix = DateTime.Today.ToString("yyyy-MM-dd", Settings.Inv);
                foreach (var line in File.ReadAllLines(SessionsPath))
                {
                    if (!line.StartsWith(prefix)) continue;
                    var p = line.Split(new[] { ',' }, 3);
                    if (p.Length < 2) continue;
                    r.Add(new[] { p[0].Length >= 16 ? p[0].Substring(11, 5) : p[0], p[1], p.Length > 2 ? p[2] : "" });
                }
            }
            catch { }
            r.Reverse();
            return r;
        }
    }

    // ---------------------------------------------------------------- clock
    class Clock
    {
        readonly System.Diagnostics.Stopwatch sw = new System.Diagnostics.Stopwatch();
        public bool Running { get { return sw.IsRunning; } }
        public TimeSpan Elapsed { get { return sw.Elapsed; } }
        public void Start() { sw.Start(); }
        public void Pause() { sw.Stop(); }
        public void Reset() { sw.Reset(); }
    }

    // ---------------------------------------------------------------- win32
    static class Native
    {
        public const int GWL_EXSTYLE = -20;
        public const int WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_APPWINDOW = 0x40000;
        public const int WM_HOTKEY = 0x0312;
        public const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_NOREPEAT = 0x4000;
        public const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10;
        public const uint MONITOR_DEFAULTTONEAREST = 2;
        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);

        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] public struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

        [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr hWnd, int idx);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr hWnd, int idx, int val);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr hWnd, StringBuilder sb, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int max);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint flags);
        [DllImport("user32.dll")] public static extern bool GetMonitorInfo(IntPtr hMon, ref MONITORINFO mi);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hWnd, int attr, ref int value, int size);
        public const int DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWA_BORDER_COLOR = 34, DWMWCP_ROUND = 2;
    }

    // ---------------------------------------------------------------- theme
    // Dark, rounded Windows 11-style menus. .NET Framework WPF only ships the Windows 7-era "Aero2" menu look,
    // so the menu templates are defined here and merged into the application resources.
    static class Theme
    {
        const string MenuXaml = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                    xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <SolidColorBrush x:Key='MenuBg' Color='#FF202028'/>
  <SolidColorBrush x:Key='MenuBorder' Color='#3DFFFFFF'/>
  <SolidColorBrush x:Key='MenuFg' Color='#FFF2F2F5'/>
  <SolidColorBrush x:Key='MenuMuted' Color='#FF8E8E9A'/>
  <SolidColorBrush x:Key='MenuHover' Color='#1FFFFFFF'/>
  <FontFamily x:Key='MenuFont'>Segoe UI Variable Text, Segoe UI</FontFamily>
  <FontFamily x:Key='IconFont'>Segoe Fluent Icons, Segoe MDL2 Assets</FontFamily>

  <Style TargetType='ContextMenu'>
    <Setter Property='OverridesDefaultStyle' Value='True'/>
    <Setter Property='SnapsToDevicePixels' Value='True'/>
    <Setter Property='HasDropShadow' Value='False'/>
    <Setter Property='Foreground' Value='{StaticResource MenuFg}'/>
    <Setter Property='FontFamily' Value='{StaticResource MenuFont}'/>
    <Setter Property='FontSize' Value='13'/>
    <Setter Property='Grid.IsSharedSizeScope' Value='True'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='ContextMenu'>
          <Grid Margin='6,4,14,16'>
            <Border CornerRadius='10' Background='#FF000000' Opacity='0.5'>
              <Border.Effect><BlurEffect Radius='14'/></Border.Effect>
              <Border.RenderTransform><TranslateTransform Y='4'/></Border.RenderTransform>
            </Border>
            <Border Background='{StaticResource MenuBg}' BorderBrush='{StaticResource MenuBorder}'
                    BorderThickness='1' CornerRadius='10' Padding='4' MinWidth='200'>
              <StackPanel IsItemsHost='True' KeyboardNavigation.DirectionalNavigation='Cycle'/>
            </Border>
          </Grid>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key='{x:Static MenuItem.SeparatorStyleKey}' TargetType='Separator'>
    <Setter Property='OverridesDefaultStyle' Value='True'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='Separator'>
          <Border Height='1' Margin='10,4' Background='#24FFFFFF'/>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType='MenuItem'>
    <Setter Property='OverridesDefaultStyle' Value='True'/>
    <Setter Property='Foreground' Value='{StaticResource MenuFg}'/>
    <Setter Property='FontFamily' Value='{StaticResource MenuFont}'/>
    <Setter Property='FontSize' Value='13'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='MenuItem'>
          <Border x:Name='Bd' Background='Transparent' CornerRadius='6' Padding='8,6,8,6' Margin='0,1'>
            <Grid>
              <Grid.ColumnDefinitions>
                <ColumnDefinition Width='24'/>
                <ColumnDefinition Width='*'/>
                <ColumnDefinition Width='Auto' SharedSizeGroup='MenuGesture'/>
                <ColumnDefinition Width='18'/>
              </Grid.ColumnDefinitions>
              <TextBlock x:Name='Check' Text='&#xE73E;' FontFamily='{StaticResource IconFont}' FontSize='12'
                         VerticalAlignment='Center' Visibility='Hidden'/>
              <ContentPresenter Grid.Column='1' ContentSource='Header' RecognizesAccessKey='True' VerticalAlignment='Center'/>
              <TextBlock x:Name='Gesture' Grid.Column='2' Text='{TemplateBinding InputGestureText}' Margin='28,0,0,0'
                         Foreground='{StaticResource MenuMuted}' FontSize='12' VerticalAlignment='Center'/>
              <TextBlock x:Name='Arrow' Grid.Column='3' Text='&#xE76C;' FontFamily='{StaticResource IconFont}' FontSize='10'
                         Foreground='{StaticResource MenuMuted}' HorizontalAlignment='Right' VerticalAlignment='Center' Visibility='Collapsed'/>
              <Popup x:Name='PART_Popup' Placement='Right' HorizontalOffset='-2' VerticalOffset='-9'
                     IsOpen='{Binding IsSubmenuOpen, RelativeSource={RelativeSource TemplatedParent}}'
                     AllowsTransparency='True' Focusable='False' PopupAnimation='Fade'>
                <Grid Margin='6,4,14,16' Grid.IsSharedSizeScope='True'>
                  <Border CornerRadius='10' Background='#FF000000' Opacity='0.5'>
                    <Border.Effect><BlurEffect Radius='14'/></Border.Effect>
                    <Border.RenderTransform><TranslateTransform Y='4'/></Border.RenderTransform>
                  </Border>
                  <Border Background='{StaticResource MenuBg}' BorderBrush='{StaticResource MenuBorder}'
                          BorderThickness='1' CornerRadius='10' Padding='4' MinWidth='180'>
                    <StackPanel IsItemsHost='True' KeyboardNavigation.DirectionalNavigation='Cycle'/>
                  </Border>
                </Grid>
              </Popup>
            </Grid>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsHighlighted' Value='True'>
              <Setter TargetName='Bd' Property='Background' Value='{StaticResource MenuHover}'/>
            </Trigger>
            <Trigger Property='IsChecked' Value='True'>
              <Setter TargetName='Check' Property='Visibility' Value='Visible'/>
            </Trigger>
            <Trigger Property='Role' Value='SubmenuHeader'>
              <Setter TargetName='Arrow' Property='Visibility' Value='Visible'/>
              <Setter TargetName='Gesture' Property='Visibility' Value='Collapsed'/>
            </Trigger>
            <Trigger Property='IsEnabled' Value='False'>
              <Setter Property='Foreground' Value='{StaticResource MenuMuted}'/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
</ResourceDictionary>";

        public static void Apply(Application app)
        {
            app.Resources.MergedDictionaries.Add((ResourceDictionary)System.Windows.Markup.XamlReader.Parse(MenuXaml));
        }

        // ---- WinForms tray menu
        static readonly SD.Color Bg = SD.Color.FromArgb(32, 32, 40), Hover = SD.Color.FromArgb(52, 52, 62),
                                 Line = SD.Color.FromArgb(58, 58, 68), Fg = SD.Color.FromArgb(242, 242, 245);

        public static void Style(WF.ContextMenuStrip m)
        {
            m.Renderer = new DarkRenderer();
            m.BackColor = Bg;
            m.ForeColor = Fg;
            m.Font = new SD.Font("Segoe UI", 9.75f);
            m.ShowImageMargin = false;
            m.ShowCheckMargin = true;
            m.Padding = new WF.Padding(4, 6, 4, 6);
            foreach (WF.ToolStripItem it in m.Items)
                if (it is WF.ToolStripMenuItem) it.Padding = new WF.Padding(0, 4, 8, 4);
            m.Opened += (o, e) =>
            {
                int round = Native.DWMWCP_ROUND, border = Line.R | (Line.G << 8) | (Line.B << 16);
                try
                {
                    Native.DwmSetWindowAttribute(m.Handle, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, 4);
                    Native.DwmSetWindowAttribute(m.Handle, Native.DWMWA_BORDER_COLOR, ref border, 4);
                }
                catch { } // older Windows: square corners
            };
        }

        class DarkColors : WF.ProfessionalColorTable
        {
            public override SD.Color ToolStripDropDownBackground { get { return Bg; } }
            public override SD.Color ImageMarginGradientBegin { get { return Bg; } }
            public override SD.Color ImageMarginGradientMiddle { get { return Bg; } }
            public override SD.Color ImageMarginGradientEnd { get { return Bg; } }
            public override SD.Color MenuBorder { get { return Line; } }
            public override SD.Color MenuItemBorder { get { return Hover; } }
            public override SD.Color MenuItemSelected { get { return Hover; } }
            public override SD.Color SeparatorDark { get { return Line; } }
            public override SD.Color SeparatorLight { get { return Bg; } }
        }

        class DarkRenderer : WF.ToolStripProfessionalRenderer
        {
            public DarkRenderer() : base(new DarkColors()) { RoundedEdges = false; }

            protected override void OnRenderMenuItemBackground(WF.ToolStripItemRenderEventArgs e)
            {
                if (!e.Item.Selected || !e.Item.Enabled) return;
                var r = new SD.Rectangle(2, 1, e.Item.Width - 4, e.Item.Height - 2);
                e.Graphics.SmoothingMode = SD.Drawing2D.SmoothingMode.AntiAlias;
                using (var path = new SD.Drawing2D.GraphicsPath())
                using (var b = new SD.SolidBrush(Hover))
                {
                    int d = 8;
                    path.AddArc(r.Left, r.Top, d, d, 180, 90);
                    path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
                    path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                    path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
                    path.CloseFigure();
                    e.Graphics.FillPath(b, path);
                }
            }

            protected override void OnRenderItemText(WF.ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = Fg;
                base.OnRenderItemText(e);
            }

            protected override void OnRenderItemCheck(WF.ToolStripItemImageRenderEventArgs e)
            {
                using (var f = new SD.Font("Segoe MDL2 Assets", 9f))
                    WF.TextRenderer.DrawText(e.Graphics, "", f, e.ImageRectangle, Fg,
                        WF.TextFormatFlags.HorizontalCenter | WF.TextFormatFlags.VerticalCenter);
            }

            protected override void OnRenderSeparator(WF.ToolStripSeparatorRenderEventArgs e)
            {
                int y = e.Item.Height / 2;
                using (var p = new SD.Pen(Line))
                    e.Graphics.DrawLine(p, 10, y, e.Item.Width - 10, y);
            }

            protected override void OnRenderToolStripBorder(WF.ToolStripRenderEventArgs e) { } // DWM draws the rounded border
        }
    }

    // ---------------------------------------------------------------- overlay
    class OverlayWindow : Window
    {
        readonly Settings s;
        readonly Stats stats;
        readonly Clock swClock = new Clock(), cdClock = new Clock(), fcClock = new Clock();
        Phase phase = Phase.Work;
        int doneSessions;
        bool cdFired, dialogOpen, exiting;
        IntPtr hwnd;

        // UI
        Grid outer;
        Border card, flash, controls, playButton;
        string startKey = "Ctrl+Alt+Space";
        Ellipse dot;
        TextBlock label, timeText, playGlyph, taskText;
        Run mainRun, fracRun;
        Grid progressTrack;
        Rectangle progressFill;
        StackPanel dotsRow;
        ScaleTransform progressScale, sizeScale, dotScale, timeScale;
        TranslateTransform wiggle;
        WF.NotifyIcon tray;
        string lastTrayText = "";
        readonly List<string> hotkeyFailures = new List<string>();

        // quirk state
        readonly Random rng = new Random();
        readonly System.Diagnostics.Stopwatch uptime = System.Diagnostics.Stopwatch.StartNew();
        readonly int myPid = System.Diagnostics.Process.GetCurrentProcess().Id;
        readonly Dictionary<uint, string> procNames = new Dictionary<uint, string>();
        System.Media.SoundPlayer tickPlayer;
        DispatcherTimer tick, pulseTimer;
        long pulseStartMs;
        const int PulseFps = 10;
        static readonly TimeSpan FastTick = TimeSpan.FromMilliseconds(100), SlowTickInterval = TimeSpan.FromMilliseconds(250);
        static readonly SolidColorBrush OvertimeTextBrush = Frozen(Rgb(0xFCA5A5));
        static readonly Dictionary<Color, SolidColorBrush> accentBrushes = new Dictionary<Color, SolidColorBrush>();

        static SolidColorBrush Frozen(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        static SolidColorBrush AccentBrush(Color c)
        {
            SolidColorBrush b;
            if (!accentBrushes.TryGetValue(c, out b)) { b = Frozen(c); accentBrushes[c] = b; }
            return b;
        }
        long lastTickMs;
        int pulseKind = -1, lastTickSec = -1, lastDots = -1, distractSecs, slowCount;
        DateTime? pausedSince;
        bool sleepy, engaged, near, dragging, fullscreenFg, shrunk;
        DateTime insideSince = DateTime.MinValue, attentionUntil = DateTime.MinValue;
        double opacityTarget = 1;
        // shake detection
        double shakeLastX, shakeSegStart;
        int shakeDir;
        readonly List<DateTime> shakeTurns = new List<DateTime>();
        DateTime lastShake = DateTime.MinValue;

        static readonly FontFamily UiFont = new FontFamily("Segoe UI Variable Display, Segoe UI");
        static readonly FontFamily IconFont = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        static readonly Color FocusColor = Rgb(0xFF6B6B), BreakColor = Rgb(0x4ADE80), LongBreakColor = Rgb(0x22D3EE),
                              StopwatchColor = Rgb(0x60A5FA), CountdownColor = Rgb(0xFBBF24), OvertimeColor = Rgb(0xF87171);
        const string GlyphPlay = "", GlyphPause = "", GlyphReset = "", GlyphSwitch = "";
        const double EdgeMargin = 12; // transparent room around the card for wiggles, pops and snap spacing

        static readonly string[] BreakTips = {
            "Stretch your wrists and fingers.",
            "Refill your water.",
            "Look at something 20 ft away for 20 seconds.",
            "Roll your shoulders a few times.",
            "Stand up and walk around for a minute.",
            "Take five slow, deep breaths.",
            "Unclench your jaw and drop your shoulders.",
            "Open a window or step outside for fresh air.",
            "Do a few gentle neck stretches.",
            "Tidy one thing on your desk.",
            "Close your eyes for a minute.",
            "Grab a healthy snack.",
            "Fix your posture before the next round.",
        };

        static Color Rgb(int v) { return Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v); }
        static Color Argb(byte a, Color c) { return Color.FromArgb(a, c.R, c.G, c.B); }

        public OverlayWindow(Settings settings, Stats st)
        {
            s = settings;
            stats = st;
            Title = "Overlay Timer";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            WindowStartupLocation = WindowStartupLocation.Manual;
            var wa = SystemParameters.WorkArea;
            Left = double.IsNaN(s.Left) ? wa.Left + wa.Width / 2 - 120 : s.Left;
            Top = double.IsNaN(s.Top) ? wa.Top + 8 : s.Top;

            try { tickPlayer = new System.Media.SoundPlayer(new MemoryStream(MakeTickWav())); tickPlayer.Load(); } catch { tickPlayer = null; }

            BuildUi();
            BuildTray();

            SourceInitialized += OnSourceInitialized;
            Loaded += (o, e) =>
            {
                EnsureOnScreen();
                if (hotkeyFailures.Count > 0)
                    Notify("Some hotkeys are taken", string.Join(", ", hotkeyFailures) + " already used by another app.");
            };
            LocationChanged += OnLocationChanged;

            // Normal priority (not Render): the timer never needs to jump ahead of input or drawing.
            tick = new DispatcherTimer(DispatcherPriority.Normal) { Interval = SlowTickInterval };
            tick.Tick += (o, e) =>
            {
                // Stats and alarms always run so a hidden timer still counts and rings.
                AccumulateStats();
                ProcessAlarms();
                Render(); // a hidden window doesn't redraw; this keeps the tray tooltip current
                if (IsVisible)
                {
                    UpdateProximity();
                    UpdateOpacity();
                }
                // Only a running stopwatch shows tenths; everything else changes once a second.
                var want = IsVisible && s.Mode == Mode.Stopwatch && swClock.Running ? FastTick : SlowTickInterval;
                if (tick.Interval != want) tick.Interval = want;
            };
            tick.Start();
            IsVisibleChanged += (o, e) =>
            {
                if (IsVisible) Render();
                else UpdatePulse(0); // stop the endless pulse animation while nobody can see it
            };

            var slow = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            slow.Tick += (o, e) => SlowTick();
            slow.Start();

            Render();
        }

        Clock Current
        {
            get { return s.Mode == Mode.Stopwatch ? swClock : s.Mode == Mode.Countdown ? cdClock : fcClock; }
        }

        int PhaseSeconds(Phase p)
        {
            return 60 * (p == Phase.Work ? s.WorkMin : p == Phase.ShortBreak ? s.ShortMin : s.LongMin);
        }

        static Color PhaseColor(Phase p)
        {
            return p == Phase.Work ? FocusColor : p == Phase.ShortBreak ? BreakColor : LongBreakColor;
        }

        // ------------------------------------------------------------ UI
        void BuildUi()
        {
            sizeScale = new ScaleTransform(s.Scale, s.Scale);
            wiggle = new TranslateTransform();
            outer = new Grid { LayoutTransform = sizeScale, RenderTransform = wiggle, Margin = new Thickness(EdgeMargin) };

            card = new Border
            {
                CornerRadius = new CornerRadius(16),
                Padding = new Thickness(16, 9, 10, 11),
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x38, 255, 255, 255)),
            };
            ApplyBackground();

            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var header = new StackPanel { Orientation = Orientation.Horizontal };
            dotScale = new ScaleTransform(1, 1);
            dot = new Ellipse
            {
                Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center,
                RenderTransform = dotScale, RenderTransformOrigin = new Point(0.5, 0.5),
            };
            label = new TextBlock
            {
                FontFamily = UiFont, FontSize = 11, FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromArgb(0xC8, 255, 255, 255)),
                Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            };
            header.Children.Add(dot);
            header.Children.Add(label);

            timeScale = new ScaleTransform(1, 1);
            timeText = new TextBlock
            {
                FontFamily = UiFont, FontSize = 40, FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White, MinWidth = 118, Margin = new Thickness(0, -3, 0, 0),
                Effect = new DropShadowEffect { BlurRadius = 6, ShadowDepth = 0, Opacity = 0.85, Color = Colors.Black },
                RenderTransform = timeScale, RenderTransformOrigin = new Point(0.35, 0.55),
            };
            Typography.SetNumeralAlignment(timeText, FontNumeralAlignment.Tabular);
            mainRun = new Run();
            fracRun = new Run { FontSize = 22, Foreground = new SolidColorBrush(Color.FromArgb(0xA0, 255, 255, 255)) };
            timeText.Inlines.Add(mainRun);
            timeText.Inlines.Add(fracRun);

            progressTrack = new Grid { Height = 3, Margin = new Thickness(0, 1, 0, 0) };
            progressTrack.Children.Add(new Rectangle { RadiusX = 1.5, RadiusY = 1.5, Fill = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)) });
            progressScale = new ScaleTransform(0, 1);
            progressFill = new Rectangle { RadiusX = 1.5, RadiusY = 1.5, RenderTransform = progressScale };
            progressTrack.Children.Add(progressFill);

            taskText = new TextBlock
            {
                FontFamily = UiFont, FontSize = 12, Foreground = new SolidColorBrush(Color.FromArgb(0xD8, 255, 255, 255)),
                MaxWidth = 220, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 5, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed,
            };

            dotsRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };

            stack.Children.Add(header);
            stack.Children.Add(timeText);
            stack.Children.Add(progressTrack);
            stack.Children.Add(taskText);
            stack.Children.Add(dotsRow);
            g.Children.Add(stack);

            var buttons = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var play = IconButton(GlyphPlay, "Start / pause  (Ctrl+Alt+Space)", ToggleRun);
            playButton = play;
            playGlyph = (TextBlock)play.Child;
            buttons.Children.Add(play);
            buttons.Children.Add(IconButton(GlyphReset, "Reset  (Ctrl+Alt+R)", ResetCurrent));
            buttons.Children.Add(IconButton(GlyphSwitch, "Next mode  (Ctrl+Alt+M)", NextMode));
            controls = new Border { Child = buttons, Margin = new Thickness(10, 0, 0, 0), Opacity = 0, VerticalAlignment = VerticalAlignment.Top };
            Grid.SetColumn(controls, 1);
            g.Children.Add(controls);

            card.Child = g;
            flash = new Border { CornerRadius = new CornerRadius(16), Opacity = 0, IsHitTestVisible = false };
            outer.Children.Add(card);
            outer.Children.Add(flash);
            Content = outer;

            card.ToolTip = "Overlay Timer";
            ToolTipService.SetInitialShowDelay(card, 1200);
            card.ContextMenu = new ContextMenu();
            card.ContextMenuOpening += (o, e) => FillMenu(card.ContextMenu);
            card.MouseLeftButtonDown += (o, e) =>
            {
                if (e.ClickCount == 2) { ToggleRun(); return; }
                BeginDrag();
            };
            card.MouseWheel += OnWheel;
            MouseEnter += (o, e) => FadeControls(1);
            MouseLeave += (o, e) => FadeControls(0);
        }

        Border IconButton(string glyph, string tip, Action act)
        {
            var t = new TextBlock
            {
                Text = glyph, FontFamily = IconFont, FontSize = 12, Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
            var b = new Border
            {
                Width = 26, Height = 22, CornerRadius = new CornerRadius(6), Background = Brushes.Transparent,
                Child = t, ToolTip = tip, Margin = new Thickness(0, 1, 0, 1), Cursor = Cursors.Hand,
            };
            b.MouseEnter += (o, e) => b.Background = new SolidColorBrush(Color.FromArgb(0x38, 255, 255, 255));
            b.MouseLeave += (o, e) => b.Background = Brushes.Transparent;
            b.MouseLeftButtonDown += (o, e) => e.Handled = true;
            b.MouseLeftButtonUp += (o, e) => { e.Handled = true; act(); };
            return b;
        }

        void FadeControls(double to)
        {
            controls.BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(150)));
        }

        void ApplyBackground()
        {
            card.Background = new SolidColorBrush(Color.FromArgb((byte)Math.Round(s.BgOpacity * 255), 18, 18, 24));
        }

        void ApplyScale()
        {
            double target = s.Scale * (shrunk ? 0.7 : 1.0);
            var a = new DoubleAnimation(target, TimeSpan.FromMilliseconds(250)) { EasingFunction = new QuadraticEase() };
            sizeScale.BeginAnimation(ScaleTransform.ScaleXProperty, a);
            sizeScale.BeginAnimation(ScaleTransform.ScaleYProperty, a);
        }

        // ------------------------------------------------------------ main loop
        void AccumulateStats()
        {
            long now = uptime.ElapsedMilliseconds;
            double dt = (now - lastTickMs) / 1000.0;
            lastTickMs = now;
            if (fcClock.Running && phase == Phase.Work && dt > 0) stats.AddFocus(Math.Min(dt, 2.0));
        }

        void ProcessAlarms()
        {
            if (cdClock.Running && !cdFired && cdClock.Elapsed.TotalSeconds >= s.CountdownSeconds)
            {
                cdFired = true;
                Alarm(CountdownColor);
                Notify("Countdown finished", FormatDuration(s.CountdownSeconds) + " is up.");
            }
            if (fcClock.Running && fcClock.Elapsed.TotalSeconds >= PhaseSeconds(phase))
                AdvancePhase(true);
        }

        void Render()
        {
            var c = Current;
            Color accent;
            string lbl;
            double progress = -1, rem = 0;
            bool overtime = false, hasRem = false;

            if (s.Mode == Mode.Stopwatch)
            {
                accent = StopwatchColor;
                lbl = "STOPWATCH";
                var e = c.Elapsed;
                mainRun.Text = Hms((int)e.TotalSeconds);
                fracRun.Text = "." + (e.Milliseconds / 100);
            }
            else
            {
                int total = s.Mode == Mode.Countdown ? s.CountdownSeconds : PhaseSeconds(phase);
                rem = total - c.Elapsed.TotalSeconds;
                hasRem = true;
                overtime = rem < 0;
                mainRun.Text = overtime ? "−" + Hms((int)Math.Floor(-rem)) : Hms((int)Math.Ceiling(rem - 1e-6));
                fracRun.Text = "";
                progress = Math.Max(0, Math.Min(1, c.Elapsed.TotalSeconds / Math.Max(1, total)));
                if (s.Mode == Mode.Countdown)
                {
                    accent = overtime ? OvertimeColor : CountdownColor;
                    lbl = overtime ? "TIME'S UP" : "COUNTDOWN · " + FormatDuration(total).ToUpperInvariant();
                }
                else
                {
                    accent = PhaseColor(phase);
                    lbl = phase == Phase.Work
                        ? string.Format("FOCUS · {0}/{1}", doneSessions % s.LongEvery + 1, s.LongEvery)
                        : phase == Phase.ShortBreak ? "SHORT BREAK" : "LONG BREAK";
                }
            }

            // Sleepy mode: paused for 5+ minutes.
            bool paused = !c.Running && c.Elapsed > TimeSpan.Zero;
            if (paused) { if (pausedSince == null) pausedSince = DateTime.UtcNow; }
            else pausedSince = null;
            sleepy = s.QSleepy && paused && DateTime.UtcNow - pausedSince.Value > TimeSpan.FromMinutes(5);
            if (sleepy) lbl = "zzz…";
            else if (paused) lbl += " · PAUSED";

            if (label.Text != lbl) label.Text = lbl;
            var accentBrush = dot.Fill as SolidColorBrush;
            if (accentBrush == null || accentBrush.Color != accent)
            {
                var b = AccentBrush(accent);
                dot.Fill = b;
                progressFill.Fill = b;
            }
            timeText.Foreground = overtime ? OvertimeTextBrush : Brushes.White;
            timeText.Opacity = paused ? 0.6 : 1.0;
            progressTrack.Visibility = progress < 0 ? Visibility.Collapsed : Visibility.Visible;
            if (progress >= 0) progressScale.ScaleX = progress;
            playGlyph.Text = c.Running ? GlyphPause : GlyphPlay;

            UpdatePulse(s.Mode == Mode.Focus && c.Running ? (phase == Phase.Work ? 1 : 2) : 0);
            UpdateFinalSeconds(hasRem && c.Running && rem > 0 ? (int)Math.Ceiling(rem - 1e-6) : int.MaxValue);
            UpdateDots(s.Mode == Mode.Focus ? stats.Day(DateTime.Today).Sessions : 0);

            string task = s.Task ?? "";
            if (taskText.Text != task)
            {
                taskText.Text = task;
                taskText.Visibility = task.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            }

            string tt = "Overlay Timer - " + lbl.ToLowerInvariant() + " " + mainRun.Text;
            if (tt.Length > 63) tt = tt.Substring(0, 63);
            if (tt != lastTrayText && tray != null) { tray.Text = tt; lastTrayText = tt; }
        }

        // Runs once a second: fullscreen detection, distraction nudge, stats autosave, tooltip, topmost.
        void SlowTick()
        {
            slowCount++;

            fullscreenFg = s.QFullscreen && IsFullscreenForeground();

            if (s.QNudge && fcClock.Running && phase == Phase.Work && IsDistracted())
            {
                if (++distractSecs >= 30) { Nudge(); distractSecs = -90; } // again after 2 more minutes
            }
            else distractSecs = 0;

            if (slowCount % 30 == 0) stats.Save();

            string tip = StatsLine(true);
            if (!string.IsNullOrEmpty(s.Task)) tip += "\nTask: " + s.Task;
            tip += "\nDouble-click to start/pause · right-click for options";
            if (!(card.ToolTip is string) || (string)card.ToolTip != tip) card.ToolTip = tip;

            // Re-assert topmost so we stay above apps that grab the top of the z-order (fullscreen video, borderless games...)
            if (slowCount % 2 == 0 && hwnd != IntPtr.Zero && IsVisible && !dialogOpen && !card.ContextMenu.IsOpen)
                Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }

        string StatsLine(bool multiline)
        {
            var today = stats.Day(DateTime.Today);
            string line = FormatHm(today.Seconds) + " focused today";
            if (today.Sessions > 0) line += " · " + today.Sessions + (today.Sessions == 1 ? " session" : " sessions");
            int streak = stats.Streak();
            if (streak >= 2) line += (multiline ? "\n" : "  ") + "\U0001F525 " + streak + "-day streak";
            return line;
        }

        static string Hms(int secs)
        {
            int h = secs / 3600, m = secs % 3600 / 60, sec = secs % 60;
            return h > 0 ? string.Format("{0}:{1:00}:{2:00}", h, m, sec) : string.Format("{0:00}:{1:00}", m, sec);
        }

        static string FormatHm(double secs)
        {
            int m = (int)(secs / 60), h = m / 60;
            return h > 0 ? string.Format("{0}h {1:00}m", h, m % 60) : m + "m";
        }

        static string FormatDuration(int secs)
        {
            if (secs % 60 != 0) return Hms(secs);
            int h = secs / 3600, m = secs % 3600 / 60;
            if (h == 0) return m + " min";
            return m == 0 ? h + " h" : h + " h " + m + " min";
        }

        // ------------------------------------------------------------ visual quirks
        // Breathing dot: 0 = still, 1 = focus rhythm (4 s), 2 = break rhythm (7 s).
        void UpdatePulse(int kind)
        {
            if (!s.QBreath || !IsVisible) kind = 0;
            if (kind == pulseKind) return;
            pulseKind = kind;
            if (kind == 0)
            {
                if (pulseTimer != null) pulseTimer.Stop();
                dot.Opacity = 1;
                dotScale.ScaleX = dotScale.ScaleY = 1;
                return;
            }
            // Stepped by hand rather than with a WPF animation: an endless animation keeps WPF's clock
            // and the transparent (layered) window redrawing at full rate, which costs far more than
            // a few small updates a second. PulseFps steps look the same on a dot this size.
            pulseStartMs = uptime.ElapsedMilliseconds;
            if (pulseTimer == null)
            {
                pulseTimer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(1000.0 / PulseFps) };
                pulseTimer.Tick += (o, e) => StepPulse();
            }
            StepPulse();
            pulseTimer.Start();
        }

        // One breath: 0.4 -> 1 opacity and 0.8 -> 1.35 size and back, sine-eased (4 s focus, 7 s break).
        void StepPulse()
        {
            double period = pulseKind == 1 ? 4.0 : 7.0;
            double t = (uptime.ElapsedMilliseconds - pulseStartMs) / 1000.0 / period;
            double x = 0.5 - 0.5 * Math.Cos(2 * Math.PI * t);
            dot.Opacity = 0.4 + 0.6 * x;
            dotScale.ScaleX = dotScale.ScaleY = 0.8 + 0.55 * x;
        }

        // Last 10 seconds: soft tick each second and the digits grow a little.
        void UpdateFinalSeconds(int secsLeft)
        {
            if (s.QTick && secsLeft <= 10)
            {
                if (secsLeft == lastTickSec) return;
                lastTickSec = secsLeft;
                if (s.Sound && tickPlayer != null) { try { tickPlayer.Play(); } catch { } }
                PopTime(1 + (11 - secsLeft) * 0.012, true);
            }
            else if (lastTickSec != -1)
            {
                lastTickSec = -1;
                PopTime(1, false);
            }
        }

        void PopTime(double baseScale, bool pop)
        {
            var a = pop
                ? new DoubleAnimation(baseScale + 0.09, baseScale, TimeSpan.FromMilliseconds(320))
                : new DoubleAnimation(baseScale, TimeSpan.FromMilliseconds(200));
            a.EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut };
            timeScale.BeginAnimation(ScaleTransform.ScaleXProperty, a);
            timeScale.BeginAnimation(ScaleTransform.ScaleYProperty, a);
        }

        // One dot per focus session finished today (resets at midnight because it reads today's stats).
        void UpdateDots(int count)
        {
            if (count == lastDots) return;
            lastDots = count;
            dotsRow.Children.Clear();
            int n = Math.Min(count, 12);
            for (int i = 0; i < n; i++)
                dotsRow.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = new SolidColorBrush(FocusColor), Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center });
            if (count > 12)
                dotsRow.Children.Add(new TextBlock { Text = "+" + (count - 12), FontSize = 10, FontFamily = UiFont, Foreground = new SolidColorBrush(FocusColor), VerticalAlignment = VerticalAlignment.Center });
            dotsRow.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        // Mouse proximity: fade when the cursor is near; hovering on the widget ~0.6 s brings it back.
        void UpdateProximity()
        {
            if (hwnd == IntPtr.Zero || !IsVisible) { near = false; return; }
            if (dragging || card.ContextMenu.IsOpen) { engaged = true; return; }
            Native.POINT p;
            Native.RECT r;
            if (!Native.GetCursorPos(out p) || !Native.GetWindowRect(hwnd, out r)) return;
            const int pad = 60;
            bool inside = p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;
            near = p.X >= r.Left - pad && p.X < r.Right + pad && p.Y >= r.Top - pad && p.Y < r.Bottom + pad;
            var now = DateTime.UtcNow;
            if (inside && !s.ClickThrough)
            {
                if (insideSince == DateTime.MinValue) insideSince = now;
                if ((now - insideSince).TotalMilliseconds >= 600) engaged = true;
            }
            else
            {
                insideSince = DateTime.MinValue;
                if (!near) engaged = false;
            }
        }

        void UpdateOpacity()
        {
            bool attention = DateTime.UtcNow < attentionUntil;
            bool wantShrunk = fullscreenFg && !attention && !engaged;
            if (wantShrunk != shrunk) { shrunk = wantShrunk; ApplyScale(); }

            double target = 1;
            if (!attention && !engaged && !dialogOpen && !card.ContextMenu.IsOpen)
            {
                if (sleepy) target = Math.Min(target, 0.4);
                if (fullscreenFg) target = Math.Min(target, 0.45);
                if (s.QFade && near) target = Math.Min(target, 0.18);
            }
            if (Math.Abs(target - opacityTarget) < 0.001) return;
            opacityTarget = target;
            outer.BeginAnimation(OpacityProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(target < 0.3 ? 140 : 350)));
        }

        bool IsFullscreenForeground()
        {
            IntPtr fg = Native.GetForegroundWindow();
            if (fg == IntPtr.Zero || fg == hwnd || hwnd == IntPtr.Zero) return false;
            uint pid;
            Native.GetWindowThreadProcessId(fg, out pid);
            if (pid == myPid) return false;
            var sb = new StringBuilder(64);
            Native.GetClassName(fg, sb, sb.Capacity);
            string cls = sb.ToString();
            if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd") return false;
            Native.RECT r;
            if (!Native.GetWindowRect(fg, out r)) return false;
            IntPtr mon = Native.MonitorFromWindow(fg, Native.MONITOR_DEFAULTTONEAREST);
            if (Native.MonitorFromWindow(hwnd, Native.MONITOR_DEFAULTTONEAREST) != mon) return false;
            var mi = new Native.MONITORINFO();
            mi.cbSize = Marshal.SizeOf(typeof(Native.MONITORINFO));
            if (!Native.GetMonitorInfo(mon, ref mi)) return false;
            return r.Left <= mi.rcMonitor.Left && r.Top <= mi.rcMonitor.Top && r.Right >= mi.rcMonitor.Right && r.Bottom >= mi.rcMonitor.Bottom;
        }

        // ------------------------------------------------------------ behavior quirks
        bool IsDistracted()
        {
            IntPtr fg = Native.GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;
            var sb = new StringBuilder(512);
            Native.GetWindowText(fg, sb, sb.Capacity);
            string title = sb.ToString().ToLowerInvariant();
            uint pid;
            Native.GetWindowThreadProcessId(fg, out pid);
            string proc;
            if (!procNames.TryGetValue(pid, out proc))
            {
                try { proc = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName.ToLowerInvariant(); } catch { proc = ""; }
                procNames[pid] = proc;
            }
            foreach (var raw in (s.Distractions ?? "").Split(','))
            {
                string k = raw.Trim().ToLowerInvariant();
                if (k.EndsWith(".exe")) k = k.Substring(0, k.Length - 4);
                if (k.Length > 0 && (title.Contains(k) || proc == k)) return true;
            }
            return false;
        }

        void Nudge()
        {
            if (!IsVisible) return;
            attentionUntil = DateTime.UtcNow.AddSeconds(3);
            UpdateOpacity();
            Wiggle();
        }

        void Wiggle()
        {
            var k = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(640) };
            double[] xs = { 0, -9, 9, -7, 7, -4, 4, 0 };
            for (int i = 0; i < xs.Length; i++)
                k.KeyFrames.Add(new LinearDoubleKeyFrame(xs[i], KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(i * 80))));
            wiggle.BeginAnimation(TranslateTransform.XProperty, k);
        }

        void BeginDrag()
        {
            BeginAnimation(LeftProperty, null);
            BeginAnimation(TopProperty, null);
            dragging = true;
            shakeLastX = shakeSegStart = Left;
            shakeDir = 0;
            shakeTurns.Clear();
            try { DragMove(); } catch { }
            dragging = false;
            SnapToEdges();
        }

        // Shake to reset: 4+ quick direction reversals of at least 30 px within a second while dragging.
        void OnLocationChanged(object sender, EventArgs e)
        {
            if (!dragging || !s.QShake) return;
            double x = Left, dx = x - shakeLastX;
            shakeLastX = x;
            if (Math.Abs(dx) < 1) return;
            int d = Math.Sign(dx);
            var now = DateTime.UtcNow;
            if (d != shakeDir)
            {
                double prev = x - dx;
                if (shakeDir != 0 && Math.Abs(prev - shakeSegStart) >= 30) shakeTurns.Add(now);
                shakeSegStart = prev;
                shakeDir = d;
            }
            shakeTurns.RemoveAll(t => (now - t).TotalMilliseconds > 1000);
            if (shakeTurns.Count >= 4 && (now - lastShake).TotalMilliseconds > 1500)
            {
                lastShake = now;
                shakeTurns.Clear();
                ResetCurrent();
                Flash(Colors.White, 1);
            }
        }

        // Snap to the edges/corners of the current monitor's work area with a little overshoot.
        void SnapToEdges()
        {
            double l = Left, t = Top;
            if (!s.QSnap || hwnd == IntPtr.Zero) { SavePos(l, t); return; }
            var wa = WF.Screen.FromHandle(hwnd).WorkingArea;
            var src = PresentationSource.FromVisual(this);
            if (src == null || src.CompositionTarget == null) { SavePos(l, t); return; }
            var m = src.CompositionTarget.TransformFromDevice;
            Point tl = m.Transform(new Point(wa.Left, wa.Top)), br = m.Transform(new Point(wa.Right, wa.Bottom));
            double w = ActualWidth, h = ActualHeight, th = 36;
            double nl = l, nt = t;
            if (Math.Abs(l - tl.X) < th) nl = tl.X;
            else if (Math.Abs(l + w - br.X) < th) nl = br.X - w;
            if (Math.Abs(t - tl.Y) < th) nt = tl.Y;
            else if (Math.Abs(t + h - br.Y) < th) nt = br.Y - h;
            SavePos(nl, nt);
            if (nl == l && nt == t) return;
            var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.6 };
            var dur = TimeSpan.FromMilliseconds(340);
            Left = nl;
            Top = nt;
            if (nl != l) BeginAnimation(LeftProperty, new DoubleAnimation(l, nl, dur) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
            if (nt != t) BeginAnimation(TopProperty, new DoubleAnimation(t, nt, dur) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
        }

        // ------------------------------------------------------------ actions
        void ToggleRun()
        {
            var c = Current;
            if (c.Running) c.Pause();
            else
            {
                if (s.Mode == Mode.Countdown && cdFired) { cdClock.Reset(); cdFired = false; }
                c.Start();
            }
            Render();
        }

        void ResetCurrent()
        {
            switch (s.Mode)
            {
                case Mode.Stopwatch: swClock.Reset(); break;
                case Mode.Countdown: cdClock.Reset(); cdFired = false; break;
                case Mode.Focus:
                    // First reset rewinds the current phase; resetting again restarts the whole cycle.
                    if (fcClock.Elapsed > TimeSpan.Zero) fcClock.Reset();
                    else { phase = Phase.Work; doneSessions = 0; }
                    break;
            }
            Render();
        }

        void AdvancePhase(bool natural)
        {
            bool wasRunning = fcClock.Running;
            Phase next;
            string title, body;
            if (phase == Phase.Work)
            {
                doneSessions++;
                if (natural) stats.AddSession(s.WorkMin, s.Task);
                next = doneSessions % s.LongEvery == 0 ? Phase.LongBreak : Phase.ShortBreak;
                title = "Focus session done";
                body = string.Format("Take a {0}-minute break. {1}\n{2}", PhaseSeconds(next) / 60,
                    BreakTips[rng.Next(BreakTips.Length)], StatsLine(false));
            }
            else
            {
                next = Phase.Work;
                title = "Break's over";
                body = string.Format("Time to focus for {0} minutes.", s.WorkMin) +
                       (string.IsNullOrEmpty(s.Task) ? "" : "\nTask: " + s.Task);
            }
            phase = next;
            fcClock.Reset();
            if (natural ? s.AutoStart : wasRunning) fcClock.Start();
            if (natural)
            {
                Alarm(PhaseColor(next));
                Notify(title, s.AutoStart ? body : body + "\nPress start when you're ready.");
            }
            Render();
        }

        void NextMode()
        {
            SetMode(s.Mode == Mode.Focus ? Mode.Stopwatch : s.Mode == Mode.Stopwatch ? Mode.Countdown : Mode.Focus);
        }

        void SetMode(Mode m)
        {
            s.Mode = m;
            s.Save();
            Render();
        }

        void SetCountdown(int secs)
        {
            s.CountdownSeconds = Math.Max(1, secs);
            cdClock.Reset();
            cdFired = false;
            SetMode(Mode.Countdown);
        }

        void SetFocusTimings(int work, int sb, int lb, int every)
        {
            s.WorkMin = Math.Max(1, work);
            s.ShortMin = Math.Max(1, sb);
            s.LongMin = Math.Max(1, lb);
            s.LongEvery = Math.Max(1, every);
            SetMode(Mode.Focus);
        }

        void OnWheel(object sender, MouseWheelEventArgs e)
        {
            // Scroll on an idle countdown to adjust it: 1 minute per notch, Shift = 10 seconds.
            if (s.Mode != Mode.Countdown || cdClock.Running || cdClock.Elapsed > TimeSpan.Zero) return;
            int step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 10 : 60;
            int v = s.CountdownSeconds + (e.Delta > 0 ? step : -step);
            s.CountdownSeconds = Math.Max(10, Math.Min(24 * 3600 - 1, v));
            s.Save();
            Render();
            e.Handled = true;
        }

        void Alarm(Color c)
        {
            attentionUntil = DateTime.UtcNow.AddSeconds(10); // wake up from fade / fullscreen dimming
            Flash(c, 4);
            if (!s.Sound) return;
            try
            {
                string p = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media", "Alarm01.wav");
                if (File.Exists(p)) { new System.Media.SoundPlayer(p).Play(); return; }
            }
            catch { }
            System.Media.SystemSounds.Exclamation.Play();
        }

        void Flash(Color c, int times)
        {
            flash.Background = new SolidColorBrush(c);
            flash.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 0.6, TimeSpan.FromMilliseconds(220))
            {
                AutoReverse = true,
                RepeatBehavior = new RepeatBehavior(times),
            });
        }

        void Notify(string title, string body)
        {
            if (tray != null) tray.ShowBalloonTip(5000, title, body, WF.ToolTipIcon.Info);
        }

        void ToggleVisibility()
        {
            if (IsVisible) Hide(); else { Show(); EnsureOnScreen(); }
        }

        void ToggleClickThrough()
        {
            s.ClickThrough = !s.ClickThrough;
            ApplyClickThrough();
            s.Save();
            if (s.ClickThrough)
                Notify("Click-through on", "The timer now ignores the mouse. Press Ctrl+Alt+T or use the tray icon to turn it off.");
        }

        void ApplyClickThrough()
        {
            if (hwnd == IntPtr.Zero) return;
            int ex = Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE);
            ex = s.ClickThrough ? ex | Native.WS_EX_TRANSPARENT | Native.WS_EX_LAYERED : ex & ~Native.WS_EX_TRANSPARENT;
            Native.SetWindowLong(hwnd, Native.GWL_EXSTYLE, ex);
            if (s.ClickThrough) FadeControls(0);
        }

        void SetScale(double x)
        {
            s.Scale = x;
            ApplyScale();
            s.Save();
        }

        void SetTask()
        {
            var r = Prompt("What are you working on?", "Shown under the timer and saved with each focus session. Leave empty to clear.", s.Task ?? "");
            if (r == null) return;
            s.Task = Settings.OneLine(r);
            if (s.Task.Length > 80) s.Task = s.Task.Substring(0, 80);
            s.Save();
            Render();
        }

        void SavePos() { SavePos(Left, Top); }

        void SavePos(double l, double t)
        {
            s.Left = l;
            s.Top = t;
            s.Save();
        }

        void EnsureOnScreen()
        {
            var vs = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
                              SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            var me = new Rect(Left + 30, Top + 20, Math.Max(1, ActualWidth - 60), Math.Max(1, ActualHeight - 40));
            if (double.IsNaN(s.Left) || !vs.IntersectsWith(me)) MoveToTopCenter();
        }

        void MoveToTopCenter()
        {
            BeginAnimation(LeftProperty, null);
            BeginAnimation(TopProperty, null);
            var wa = SystemParameters.WorkArea;
            Left = wa.Left + (wa.Width - ActualWidth) / 2;
            Top = wa.Top + 8;
            SavePos();
        }

        // ------------------------------------------------------------ autostart
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        static bool IsAutostart()
        {
            using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey))
                return k != null && k.GetValue("OverlayTimer") != null;
        }

        static void ToggleAutostart()
        {
            using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (k.GetValue("OverlayTimer") != null) k.DeleteValue("OverlayTimer");
                else k.SetValue("OverlayTimer", "\"" + System.Reflection.Assembly.GetExecutingAssembly().Location + "\"");
            }
        }

        // ------------------------------------------------------------ menu
        static MenuItem Item(string header, Action act, string gesture = null)
        {
            var m = new MenuItem { Header = header.Replace("_", "__"), InputGestureText = gesture ?? "" };
            m.Click += (o, e) => act();
            return m;
        }

        static MenuItem Check(string header, bool on, Action act, string gesture = null)
        {
            var m = Item(header, act, gesture);
            m.IsChecked = on;
            return m;
        }

        MenuItem Flag(string header, bool on, Action<bool> set)
        {
            return Check(header, on, () => { set(!on); s.Save(); pulseKind = -1; lastTickSec = -1; Render(); });
        }

        void FillMenu(ContextMenu m)
        {
            m.Items.Clear();
            var c = Current;

            m.Items.Add(Item(StatsLine(false), ShowStats));
            m.Items.Add(Item(string.IsNullOrEmpty(s.Task) ? "Set task…" : "Task: " + s.Task, SetTask));
            if (!string.IsNullOrEmpty(s.Task)) m.Items.Add(Item("Clear task", () => { s.Task = ""; s.Save(); Render(); }));
            m.Items.Add(new Separator());

            m.Items.Add(Item(c.Running ? "Pause" : "Start", ToggleRun, startKey));
            m.Items.Add(Item(s.Mode == Mode.Focus && c.Elapsed == TimeSpan.Zero ? "Restart focus cycle" : "Reset", ResetCurrent, "Ctrl+Alt+R"));
            if (s.Mode == Mode.Focus)
                m.Items.Add(Item(phase == Phase.Work ? "Skip to break" : "Skip to focus", () => AdvancePhase(false)));
            m.Items.Add(new Separator());

            m.Items.Add(Check("Focus (Pomodoro)", s.Mode == Mode.Focus, () => SetMode(Mode.Focus)));
            m.Items.Add(Check("Stopwatch", s.Mode == Mode.Stopwatch, () => SetMode(Mode.Stopwatch)));
            m.Items.Add(Check("Countdown", s.Mode == Mode.Countdown, () => SetMode(Mode.Countdown)));
            m.Items.Add(new Separator());

            var cd = new MenuItem { Header = "Countdown length" };
            foreach (int min in new[] { 1, 3, 5, 10, 15, 20, 30, 45, 60, 90 })
            {
                int secs = min * 60;
                cd.Items.Add(Check(FormatDuration(secs), s.CountdownSeconds == secs, () => SetCountdown(secs)));
            }
            cd.Items.Add(new Separator());
            cd.Items.Add(Item("Custom…", CustomCountdown));
            m.Items.Add(cd);

            var fp = new MenuItem { Header = "Focus timings" };
            foreach (var p in new[] { new[] { 25, 5, 15, 4 }, new[] { 50, 10, 20, 3 }, new[] { 90, 20, 30, 2 } })
            {
                var q = p;
                bool on = s.WorkMin == q[0] && s.ShortMin == q[1] && s.LongMin == q[2] && s.LongEvery == q[3];
                fp.Items.Add(Check(string.Format("{0} focus / {1} break  (long {2} every {3})", q[0], q[1], q[2], q[3]), on,
                    () => SetFocusTimings(q[0], q[1], q[2], q[3])));
            }
            fp.Items.Add(Item("Custom…", CustomFocus));
            fp.Items.Add(new Separator());
            fp.Items.Add(Check("Auto-start next phase", s.AutoStart, () => { s.AutoStart = !s.AutoStart; s.Save(); }));
            m.Items.Add(fp);

            var look = new MenuItem { Header = "Appearance" };
            foreach (var sz in new[] { Tuple.Create("Small", 0.75), Tuple.Create("Medium", 1.0), Tuple.Create("Large", 1.4), Tuple.Create("Extra large", 2.0) })
            {
                var z = sz;
                look.Items.Add(Check(z.Item1, Math.Abs(s.Scale - z.Item2) < 0.01, () => SetScale(z.Item2)));
            }
            look.Items.Add(new Separator());
            foreach (int pct in new[] { 20, 40, 60, 80, 100 })
            {
                double v = pct / 100.0;
                look.Items.Add(Check("Background " + pct + "%", Math.Abs(s.BgOpacity - v) < 0.01,
                    () => { s.BgOpacity = v; ApplyBackground(); s.Save(); }));
            }
            m.Items.Add(look);

            var q2 = new MenuItem { Header = "Quirks" };
            q2.Items.Add(Flag("Breathing dot while focusing", s.QBreath, v => s.QBreath = v));
            q2.Items.Add(Flag("Sleepy after 5 min paused", s.QSleepy, v => s.QSleepy = v));
            q2.Items.Add(Flag("Tick in the last 10 seconds", s.QTick, v => s.QTick = v));
            q2.Items.Add(Flag("Fade when the mouse is near", s.QFade, v => s.QFade = v));
            q2.Items.Add(Flag("Snap to screen edges", s.QSnap, v => s.QSnap = v));
            q2.Items.Add(Flag("Dim over fullscreen apps", s.QFullscreen, v => s.QFullscreen = v));
            q2.Items.Add(Flag("Shake to reset", s.QShake, v => s.QShake = v));
            q2.Items.Add(new Separator());
            q2.Items.Add(Flag("Stay-focused nudge", s.QNudge, v => s.QNudge = v));
            q2.Items.Add(Item("Distraction apps & sites…", EditDistractions));
            m.Items.Add(q2);

            m.Items.Add(Check("Sound", s.Sound, () => { s.Sound = !s.Sound; s.Save(); }));
            m.Items.Add(Check("Click-through", s.ClickThrough, ToggleClickThrough, "Ctrl+Alt+T"));
            m.Items.Add(Check("Start with Windows", IsAutostart(), ToggleAutostart));
            m.Items.Add(Item("Move to top center", MoveToTopCenter));
            m.Items.Add(Item("Hide", ToggleVisibility, "Ctrl+Alt+H"));
            m.Items.Add(new Separator());
            m.Items.Add(Item("Exit", ExitApp));
        }

        void EditDistractions()
        {
            var r = Prompt("Distractions",
                "Comma-separated words matched against the active window's title or app name (e.g. youtube, reddit, discord.exe). " +
                "Spend 30 s in one during a focus session and the timer wiggles.", s.Distractions);
            if (r == null) return;
            s.Distractions = Settings.OneLine(r);
            s.Save();
        }

        void CustomCountdown()
        {
            var r = Prompt("Countdown length", "Enter a duration, e.g.  25   1:30   90s   1h30m   1:00:00", Hms(s.CountdownSeconds));
            if (r == null) return;
            int secs = ParseDuration(r);
            if (secs <= 0) { MessageBox.Show("Couldn't read \"" + r + "\" as a duration.", "Overlay Timer"); return; }
            SetCountdown(secs);
        }

        void CustomFocus()
        {
            string cur = string.Format("{0}/{1}/{2}/{3}", s.WorkMin, s.ShortMin, s.LongMin, s.LongEvery);
            var r = Prompt("Focus timings", "Minutes of focus / short break / long break / sessions before a long break.\nExample: 25/5/15/4", cur);
            if (r == null) return;
            var parts = r.Split(new[] { '/', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var n = new List<int>();
            foreach (var p in parts) { int v; if (int.TryParse(p, out v) && v > 0) n.Add(v); }
            if (n.Count < 2 || n.Count != parts.Length) { MessageBox.Show("Use the form focus/break/long/every, e.g. 25/5/15/4.", "Overlay Timer"); return; }
            SetFocusTimings(n[0], n[1], n.Count > 2 ? n[2] : n[1] * 3, n.Count > 3 ? n[3] : 4);
        }

        static int ParseDuration(string text)
        {
            string t = (text ?? "").Trim().ToLowerInvariant().Replace(" ", "");
            if (t.Length == 0) return 0;
            int v;
            if (t.Contains(":"))
            {
                var p = t.Split(':');
                if (p.Length > 3) return 0;
                int total = 0;
                foreach (var x in p) { if (!int.TryParse(x, out v)) return 0; total = total * 60 + v; }
                return total;
            }
            var ms = Regex.Matches(t, @"(\d+(?:\.\d+)?)([a-z]*)");
            double sum = 0;
            int consumed = 0;
            foreach (Match mt in ms)
            {
                consumed += mt.Length;
                double n = double.Parse(mt.Groups[1].Value, CultureInfo.InvariantCulture);
                string u = mt.Groups[2].Value;
                if (u == "" || u.StartsWith("m")) sum += n * 60;
                else if (u.StartsWith("h")) sum += n * 3600;
                else if (u.StartsWith("s")) sum += n;
                else return 0;
            }
            return consumed == t.Length ? (int)Math.Round(sum) : 0;
        }

        string Prompt(string title, string message, string initial)
        {
            var w = new Window
            {
                Title = title, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterScreen, Topmost = true,
            };
            var sp = new StackPanel { Margin = new Thickness(16), Width = 360 };
            sp.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
            var tb = new TextBox { Text = initial, Padding = new Thickness(4), FontSize = 14 };
            sp.Children.Add(tb);
            var bp = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            var ok = new Button { Content = "OK", IsDefault = true, Width = 80, Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = "Cancel", IsCancel = true, Width = 80 };
            ok.Click += (o, e) => w.DialogResult = true;
            bp.Children.Add(ok);
            bp.Children.Add(cancel);
            sp.Children.Add(bp);
            w.Content = sp;
            w.Loaded += (o, e) => { tb.Focus(); tb.SelectAll(); };
            dialogOpen = true;
            bool? r;
            try { r = w.ShowDialog(); } finally { dialogOpen = false; }
            return r == true ? tb.Text : null;
        }

        // ------------------------------------------------------------ stats popup
        Window statsWindow;

        void ShowStats()
        {
            if (statsWindow != null) { statsWindow.Activate(); return; }
            stats.Save();
            var bg = Rgb(0x16161C);
            var dim = new SolidColorBrush(Color.FromArgb(0x99, 255, 255, 255));
            var w = new Window
            {
                Title = "Focus stats", SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterScreen, Topmost = true,
                Background = new SolidColorBrush(bg), Foreground = Brushes.White, FontFamily = UiFont,
            };
            var root = new StackPanel { Margin = new Thickness(24, 20, 24, 20), MinWidth = 400 };

            var today = stats.Day(DateTime.Today);
            root.Children.Add(new TextBlock { Text = "TODAY", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = dim });
            root.Children.Add(new TextBlock
            {
                Text = FormatHm(today.Seconds) + " focused", FontSize = 30, FontWeight = FontWeights.SemiBold,
            });
            int streak = stats.Streak();
            string sub = today.Sessions + (today.Sessions == 1 ? " session finished" : " sessions finished");
            if (streak >= 1) sub += "   \U0001F525 " + streak + "-day streak";
            root.Children.Add(new TextBlock { Text = sub, FontSize = 13, Foreground = dim, Margin = new Thickness(0, 0, 0, 18) });

            // 7-day bar chart
            const double maxBar = 120;
            double max = 60;
            double weekSecs = 0;
            int weekSessions = 0;
            for (int i = 0; i < 7; i++)
            {
                var d = stats.Day(DateTime.Today.AddDays(-i));
                max = Math.Max(max, d.Seconds);
                weekSecs += d.Seconds;
                weekSessions += d.Sessions;
            }
            var chart = new Grid();
            for (int i = 0; i < 7; i++) chart.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int i = 6; i >= 0; i--)
            {
                var day = DateTime.Today.AddDays(-i);
                var d = stats.Day(day);
                var col = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(4, 0, 4, 0) };
                col.Children.Add(new TextBlock
                {
                    Text = d.Seconds >= 60 ? FormatHm(d.Seconds) : "", FontSize = 11, Foreground = dim,
                    HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 4),
                });
                col.Children.Add(new Rectangle
                {
                    Height = Math.Max(3, d.Seconds / max * maxBar), Width = 30, RadiusX = 5, RadiusY = 5,
                    Fill = new SolidColorBrush(i == 0 ? FocusColor : Argb(0x80, FocusColor)),
                    HorizontalAlignment = HorizontalAlignment.Center,
                });
                col.Children.Add(new TextBlock
                {
                    Text = i == 0 ? "Today" : day.ToString("ddd", CultureInfo.CurrentCulture), FontSize = 11,
                    Foreground = i == 0 ? Brushes.White : dim, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0),
                });
                Grid.SetColumn(col, 6 - i);
                chart.Children.Add(col);
            }
            var chartHost = new Grid { Height = maxBar + 44 };
            chartHost.Children.Add(chart);
            root.Children.Add(chartHost);
            root.Children.Add(new TextBlock
            {
                Text = string.Format("Last 7 days: {0} · {1} sessions", FormatHm(weekSecs), weekSessions),
                FontSize = 12, Foreground = dim, Margin = new Thickness(0, 12, 0, 0),
            });

            var log = stats.TodayLog();
            if (log.Count > 0)
            {
                root.Children.Add(new TextBlock { Text = "TODAY'S SESSIONS", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = dim, Margin = new Thickness(0, 18, 0, 6) });
                for (int i = 0; i < Math.Min(8, log.Count); i++)
                {
                    var e = log[i];
                    var row = new TextBlock { FontSize = 13, Margin = new Thickness(0, 2, 0, 2), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 400 };
                    row.Inlines.Add(new Run(e[0] + "   ") { Foreground = dim });
                    row.Inlines.Add(new Run(e[1] + " min") { Foreground = new SolidColorBrush(FocusColor) });
                    if (e[2].Length > 0) row.Inlines.Add(new Run("   " + e[2]));
                    root.Children.Add(row);
                }
            }

            w.Content = root;
            w.KeyDown += (o, e) => { if (e.Key == Key.Escape) w.Close(); };
            w.Closed += (o, e) => { statsWindow = null; dialogOpen = false; };
            statsWindow = w;
            dialogOpen = true;
            w.Show();
            w.Activate();
        }

        // ------------------------------------------------------------ tray
        void BuildTray()
        {
            tray = new WF.NotifyIcon { Icon = MakeIcon(), Text = "Overlay Timer", Visible = true };
            var m = new WF.ContextMenuStrip();
            m.Items.Add("Show / hide timer", null, (o, e) => ToggleVisibility());
            m.Items.Add("Start / pause", null, (o, e) => ToggleRun());
            m.Items.Add("Reset", null, (o, e) => ResetCurrent());
            m.Items.Add("Focus stats…", null, (o, e) => ShowStats());
            m.Items.Add(new WF.ToolStripSeparator());
            var miFocus = new WF.ToolStripMenuItem("Focus (Pomodoro)", null, (o, e) => SetMode(Mode.Focus));
            var miSw = new WF.ToolStripMenuItem("Stopwatch", null, (o, e) => SetMode(Mode.Stopwatch));
            var miCd = new WF.ToolStripMenuItem("Countdown", null, (o, e) => SetMode(Mode.Countdown));
            m.Items.Add(miFocus);
            m.Items.Add(miSw);
            m.Items.Add(miCd);
            m.Items.Add(new WF.ToolStripSeparator());
            var miClick = new WF.ToolStripMenuItem("Click-through", null, (o, e) => ToggleClickThrough());
            m.Items.Add(miClick);
            m.Items.Add("Move to top center", null, (o, e) => { if (!IsVisible) Show(); MoveToTopCenter(); });
            m.Items.Add(new WF.ToolStripSeparator());
            m.Items.Add("Exit", null, (o, e) => ExitApp());
            m.Opening += (o, e) =>
            {
                miFocus.Checked = s.Mode == Mode.Focus;
                miSw.Checked = s.Mode == Mode.Stopwatch;
                miCd.Checked = s.Mode == Mode.Countdown;
                miClick.Checked = s.ClickThrough;
            };
            Theme.Style(m);
            tray.ContextMenuStrip = m;
            tray.MouseClick += (o, e) => { if (e.Button == WF.MouseButtons.Left) ToggleVisibility(); };
        }

        static SD.Icon MakeIcon()
        {
            var bmp = new SD.Bitmap(32, 32);
            using (var g = SD.Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SD.Drawing2D.SmoothingMode.AntiAlias;
                var red = SD.Color.FromArgb(255, 0xFF, 0x6B, 0x6B);
                using (var b = new SD.SolidBrush(red))
                {
                    g.FillEllipse(b, 2, 4, 28, 28);
                    g.FillRectangle(b, 13, 0, 6, 4);
                }
                using (var p = new SD.Pen(SD.Color.White, 3f) { StartCap = SD.Drawing2D.LineCap.Round, EndCap = SD.Drawing2D.LineCap.Round })
                {
                    g.DrawLine(p, 16, 18, 16, 10);
                    g.DrawLine(p, 16, 18, 22, 21);
                }
            }
            return SD.Icon.FromHandle(bmp.GetHicon());
        }

        // A short, soft 1.5 kHz "tick" synthesized in memory (no sound file needed).
        static byte[] MakeTickWav()
        {
            const int rate = 22050;
            int n = rate * 45 / 1000;
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + n * 2);
            w.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16);
            w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write(Encoding.ASCII.GetBytes("data")); w.Write(n * 2);
            for (int i = 0; i < n; i++)
            {
                double t = i / (double)rate;
                double env = Math.Min(1, t * 2000) * Math.Exp(-t * 110);
                w.Write((short)(Math.Sin(2 * Math.PI * 1500 * t) * env * 5000));
            }
            w.Flush();
            return ms.ToArray();
        }

        // ------------------------------------------------------------ hotkeys / window plumbing
        void OnSourceInitialized(object sender, EventArgs e)
        {
            hwnd = new WindowInteropHelper(this).Handle;
            int ex = Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE);
            ex = (ex | Native.WS_EX_TOOLWINDOW) & ~Native.WS_EX_APPWINDOW; // keep out of Alt+Tab
            Native.SetWindowLong(hwnd, Native.GWL_EXSTYLE, ex);
            ApplyClickThrough();
            HwndSource.FromHwnd(hwnd).AddHook(WndProc);

            // Ctrl+Alt+Space is popular with launchers; fall back to Ctrl+Alt+P if it's taken.
            if (!Native.RegisterHotKey(hwnd, 1, Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, 0x20))
            {
                if (Native.RegisterHotKey(hwnd, 1, Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, 'P'))
                {
                    startKey = "Ctrl+Alt+P";
                    hotkeyFailures.Add("Ctrl+Alt+Space (start/pause is Ctrl+Alt+P instead)");
                }
                else hotkeyFailures.Add("Ctrl+Alt+Space and Ctrl+Alt+P");
            }
            playButton.ToolTip = "Start / pause  (" + startKey + ")";
            RegisterHotkey(2, 'R', "Ctrl+Alt+R");
            RegisterHotkey(3, 'H', "Ctrl+Alt+H");
            RegisterHotkey(4, 'M', "Ctrl+Alt+M");
            RegisterHotkey(5, 'T', "Ctrl+Alt+T");
        }

        void RegisterHotkey(int id, uint vk, string name)
        {
            if (!Native.RegisterHotKey(hwnd, id, Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, vk))
                hotkeyFailures.Add(name);
        }

        IntPtr WndProc(IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg != Native.WM_HOTKEY) return IntPtr.Zero;
            switch (wParam.ToInt32())
            {
                case 1: ToggleRun(); break;
                case 2: ResetCurrent(); break;
                case 3: ToggleVisibility(); break;
                case 4: NextMode(); if (!IsVisible) Show(); break;
                case 5: ToggleClickThrough(); break;
            }
            handled = true;
            return IntPtr.Zero;
        }

        void ExitApp()
        {
            exiting = true;
            Close();
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            // Alt+F4 on the overlay just hides it; real exit goes through the menu / tray.
            if (!exiting) { e.Cancel = true; Hide(); return; }
            base.OnClosing(e);
        }

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            stats.Save();
            s.Save();
            for (int i = 1; i <= 5; i++) Native.UnregisterHotKey(hwnd, i);
            tray.Visible = false;
            tray.Dispose();
            Application.Current.Shutdown();
        }
    }

    static class Program
    {
        [STAThread]
        static void Main()
        {
            bool created;
            using (var mutex = new Mutex(true, "OverlayTimer.SingleInstance.v1", out created))
            {
                if (!created)
                {
                    MessageBox.Show("Overlay Timer is already running - look for its icon in the system tray.", "Overlay Timer");
                    return;
                }
                WF.Application.EnableVisualStyles();
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                Theme.Apply(app);
                var w = new OverlayWindow(Settings.Load(), Stats.Load());
                w.Show();
                app.Run();
            }
        }
    }
}
