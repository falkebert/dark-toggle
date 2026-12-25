// Dark Toggle - a small tray app that switches Windows between light and dark mode.
//
//   Left-click the icon:    switch between light and dark
//   Right-click:            menu (switch, automatic mode, start with Windows, exit)
//   Automatic mode:         dark once the sun has fully set, light from sunrise
//   DarkToggle.exe --toggle     switch once and exit immediately
//
// install.ps1 builds this with the C# compiler that ships with Windows.
// That compiler only supports C# 5, so don't use newer language features.

using System;
using System.Device.Location;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Dark Toggle")]
[assembly: AssemblyProduct("Dark Toggle")]

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--toggle")
        {
            Theme.SetDark(!Theme.IsDark());
            return;
        }

        // Only one tray icon, even if the app is started several times.
        bool isFirst;
        using (new Mutex(true, "DarkToggle-Tray", out isFirst))
        {
            if (!isFirst) return;
            Native.SetProcessDPIAware(); // otherwise the icon is blurry on scaled displays
            Application.EnableVisualStyles();
            Application.Run(new TrayApp());
        }
    }
}

/// <summary>Reads and sets the Windows color mode (registry of the current user).</summary>
static class Theme
{
    const string Key = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    const string Apps = "AppsUseLightTheme";      // windows and apps
    const string System = "SystemUsesLightTheme"; // taskbar and Start menu

    // If the value is missing, the Windows default applies: light.
    static bool IsLight(string name)
    {
        return !0.Equals(Registry.GetValue(Key, name, 1));
    }

    public static bool IsDark() { return !IsLight(Apps); }
    public static bool IsTaskbarDark() { return !IsLight(System); }

    public static void SetDark(bool dark)
    {
        int light = dark ? 0 : 1;
        Registry.SetValue(Key, Apps, light, RegistryValueKind.DWord);
        Registry.SetValue(Key, System, light, RegistryValueKind.DWord);
        Native.BroadcastThemeChange(); // tells all open apps about the change
    }
}

/// <summary>The "Start with Windows" entry.</summary>
static class Autostart
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Name = "DarkToggle";

    static string Command { get { return "\"" + Application.ExecutablePath + "\""; } }

    public static bool IsEnabled()
    {
        using (RegistryKey key = Registry.CurrentUser.OpenSubKey(Key))
            return key != null && Command.Equals(key.GetValue(Name) as string, StringComparison.OrdinalIgnoreCase);
    }

    public static void Set(bool enabled)
    {
        using (RegistryKey key = Registry.CurrentUser.CreateSubKey(Key))
        {
            if (enabled) key.SetValue(Name, Command);
            else key.DeleteValue(Name, false);
        }
    }
}

/// <summary>Calculates whether the sun is above the horizon at a location (approximation, good to about a minute).</summary>
static class Sun
{
    // "Fully set" means the upper edge is gone too. The center is then 0.833 degrees below
    // the horizon (half the sun's diameter plus atmospheric refraction).
    const double SetAltitude = -0.833;

    public static bool IsDown(DateTime utc, double latitude, double longitude)
    {
        return Altitude(utc, latitude, longitude) < SetAltitude;
    }

    /// <summary>Next sunrise or sunset (UTC); null if there is none within 48 hours (polar regions).</summary>
    public static DateTime? NextChange(DateTime utc, double latitude, double longitude)
    {
        bool now = IsDown(utc, latitude, longitude);
        for (int minute = 1; minute <= 48 * 60; minute++)
        {
            DateTime time = utc.AddMinutes(minute);
            if (IsDown(time, latitude, longitude) != now) return time;
        }
        return null;
    }

    /// <summary>Altitude of the sun's center above the horizon, in degrees.</summary>
    static double Altitude(DateTime utc, double latitude, double longitude)
    {
        const double Rad = Math.PI / 180;
        double days = (utc - new DateTime(2000, 1, 1, 12, 0, 0, DateTimeKind.Utc)).TotalDays;

        // Position of the sun in the sky
        double anomaly = (357.528 + 0.9856003 * days) * Rad;
        double ecliptic = (280.460 + 0.9856474 * days + 1.915 * Math.Sin(anomaly) + 0.020 * Math.Sin(2 * anomaly)) * Rad;
        double tilt = 23.439 * Rad;
        double ascension = Math.Atan2(Math.Cos(tilt) * Math.Sin(ecliptic), Math.Cos(ecliptic));
        double declination = Math.Asin(Math.Sin(tilt) * Math.Sin(ecliptic));

        // Rotation of the earth: how far is the sun from its noon position at this location?
        double siderealDegrees = (18.697374558 + 24.06570982441908 * days) * 15;
        double hourAngle = (siderealDegrees + longitude) * Rad - ascension;

        return Math.Asin(Math.Sin(latitude * Rad) * Math.Sin(declination)
            + Math.Cos(latitude * Rad) * Math.Cos(declination) * Math.Cos(hourAngle)) / Rad;
    }
}

/// <summary>Saved settings: automatic mode on/off and the last known location.</summary>
static class Settings
{
    const string Key = @"HKEY_CURRENT_USER\Software\DarkToggle";

    public static bool Automatic
    {
        get { return !0.Equals(Registry.GetValue(Key, "Automatic", 1)); }
        set { Registry.SetValue(Key, "Automatic", value ? 1 : 0, RegistryValueKind.DWord); }
    }

    // null = Windows has never reported a location.
    public static double? Latitude { get { return Read("Latitude"); } }
    public static double? Longitude { get { return Read("Longitude"); } }

    public static void SaveLocation(double latitude, double longitude)
    {
        // Rounded to roughly 10 km: enough for the sun, and nobody needs to store more than that.
        Registry.SetValue(Key, "Latitude", latitude.ToString("0.0", CultureInfo.InvariantCulture));
        Registry.SetValue(Key, "Longitude", longitude.ToString("0.0", CultureInfo.InvariantCulture));
    }

    static double? Read(string name)
    {
        double value;
        string text = Registry.GetValue(Key, name, null) as string;
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return value;
        return null;
    }
}

/// <summary>The icon in the notification area and its menu.</summary>
class TrayApp : ApplicationContext
{
    readonly NotifyIcon tray = new NotifyIcon();
    readonly ToolStripMenuItem darkItem = new ToolStripMenuItem("Dark mode");
    readonly ToolStripMenuItem automaticItem = new ToolStripMenuItem("Follow the sun");
    readonly ToolStripMenuItem infoItem = new ToolStripMenuItem();
    readonly ToolStripMenuItem autostartItem = new ToolStripMenuItem("Start with Windows");

    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    GeoCoordinateWatcher locationWatcher; // only set while waiting for the location
    bool? lastSunDown; // state of the sun at the last check; null = not checked yet

    public TrayApp()
    {
        infoItem.Enabled = false; // display only
        darkItem.Click += delegate { Toggle(); };
        automaticItem.Click += delegate
        {
            Settings.Automatic = !Settings.Automatic;
            StartOrStopAutomatic();
        };
        autostartItem.Click += delegate { Autostart.Set(!Autostart.IsEnabled()); };

        ContextMenuStrip menu = new ContextMenuStrip();
        menu.Items.Add(darkItem);
        menu.Items.Add(automaticItem);
        menu.Items.Add(infoItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(autostartItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, delegate { ExitThread(); });
        // Update the check marks when the menu opens, so they are always right.
        menu.Opening += delegate
        {
            darkItem.Checked = Theme.IsDark();
            automaticItem.Checked = infoItem.Visible = Settings.Automatic;
            infoItem.Text = DescribeNextChange();
            autostartItem.Checked = Autostart.IsEnabled();
        };

        tray.ContextMenuStrip = menu;
        tray.MouseClick += delegate(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) Toggle();
        };

        // Also react when the mode is changed elsewhere (e.g. in Windows Settings).
        SystemEvents.UserPreferenceChanged += OnPreferenceChanged;

        timer.Interval = 20 * 1000;
        timer.Tick += delegate { CheckSun(); };

        Refresh();
        tray.Visible = true;
        StartOrStopAutomatic();
    }

    void StartOrStopAutomatic()
    {
        lastSunDown = null; // apply immediately when switched on
        timer.Enabled = Settings.Automatic;
        if (Settings.Automatic)
        {
            FindLocation();
            CheckSun();
        }
        else StopLocation();
    }

    /// <summary>
    /// Only switches if the sun has risen or set since the last check.
    /// A manual choice therefore stays in place until the next sunrise or sunset.
    /// </summary>
    void CheckSun()
    {
        double? latitude = Settings.Latitude, longitude = Settings.Longitude;
        if (latitude == null || longitude == null) return; // no location, no sunset

        bool sunDown = Sun.IsDown(DateTime.UtcNow, latitude.Value, longitude.Value);
        if (sunDown == lastSunDown) return;
        lastSunDown = sunDown;
        if (Theme.IsDark() == sunDown && Theme.IsTaskbarDark() == sunDown) return;
        Theme.SetDark(sunDown);
        Refresh();
    }

    static string DescribeNextChange()
    {
        double? latitude = Settings.Latitude, longitude = Settings.Longitude;
        if (latitude == null || longitude == null) return "Location unavailable - turn it on in Windows Settings";

        DateTime now = DateTime.UtcNow;
        DateTime? next = Sun.NextChange(now, latitude.Value, longitude.Value);
        if (next == null) return "No sunrise or sunset in the next 48 hours";
        bool sunDown = Sun.IsDown(now, latitude.Value, longitude.Value);
        return (sunDown ? "Light at " : "Dark at ") + next.Value.ToLocalTime().ToString("t");
    }

    /// <summary>Asks Windows for the location once. If access is blocked, the last known location is used.</summary>
    void FindLocation()
    {
        StopLocation();
        locationWatcher = new GeoCoordinateWatcher(GeoPositionAccuracy.Default);
        locationWatcher.PositionChanged += delegate(object sender, GeoPositionChangedEventArgs<GeoCoordinate> e)
        {
            if (sender != locationWatcher || e.Position.Location.IsUnknown) return;
            Settings.SaveLocation(e.Position.Location.Latitude, e.Position.Location.Longitude);
            StopLocation();
            CheckSun();
        };
        locationWatcher.Start();
    }

    void StopLocation()
    {
        if (locationWatcher == null) return;
        GeoCoordinateWatcher old = locationWatcher;
        locationWatcher = null;
        old.Stop();
        old.Dispose();
    }

    void Toggle()
    {
        Theme.SetDark(!Theme.IsDark());
        Refresh();
    }

    void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs e) { Refresh(); }

    void Refresh()
    {
        bool dark = Theme.IsDark();
        tray.Text = dark ? "Dark mode - click for light" : "Light mode - click for dark";

        Icon old = tray.Icon;
        tray.Icon = TrayIcon.Draw(dark, Theme.IsTaskbarDark() ? Color.White : Color.Black);
        if (old != null) old.Dispose();
    }

    protected override void ExitThreadCore()
    {
        SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
        timer.Dispose();
        StopLocation();
        tray.Visible = false; // otherwise a dead icon stays behind
        tray.Dispose();
        base.ExitThreadCore();
    }
}

/// <summary>Draws the icon: a moon in dark mode, a sun in light mode.</summary>
static class TrayIcon
{
    public static Icon Draw(bool moon, Color color)
    {
        int size = SystemInformation.SmallIconSize.Width;
        using (Bitmap bitmap = new Bitmap(size, size))
        {
            using (Graphics g = Graphics.FromImage(bitmap))
            using (Brush brush = new SolidBrush(color))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.ScaleTransform(size / 16f, size / 16f); // from here on, draw on a 16x16 grid
                if (moon) DrawMoon(g, brush);
                else DrawSun(g, brush, color);
            }

            // Icon.FromHandle never frees the Windows handle, so copy the icon and clean up here.
            IntPtr handle = bitmap.GetHicon();
            try
            {
                using (Icon icon = Icon.FromHandle(handle)) return (Icon)icon.Clone();
            }
            finally { Native.DestroyIcon(handle); }
        }
    }

    static void DrawMoon(Graphics g, Brush brush)
    {
        using (GraphicsPath cutout = new GraphicsPath())
        {
            cutout.AddEllipse(5.5f, -0.5f, 11, 11);
            g.SetClip(cutout, CombineMode.Exclude); // circle minus offset circle = crescent
            g.FillEllipse(brush, 1.5f, 1.5f, 13, 13);
        }
    }

    static void DrawSun(Graphics g, Brush brush, Color color)
    {
        g.FillEllipse(brush, 4.5f, 4.5f, 7, 7);
        using (Pen pen = new Pen(color, 1.5f))
        {
            for (int i = 0; i < 8; i++)
            {
                double angle = i * Math.PI / 4;
                float x = (float)Math.Cos(angle), y = (float)Math.Sin(angle);
                g.DrawLine(pen, 8 + x * 5.2f, 8 + y * 5.2f, 8 + x * 7.6f, 8 + y * 7.6f);
            }
        }
    }
}

/// <summary>Direct Windows calls.</summary>
static class Native
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wParam, string lParam,
        uint flags, uint timeoutMs, out IntPtr result);

    [DllImport("user32.dll")]
    public static extern bool DestroyIcon(IntPtr handle);

    [DllImport("user32.dll")]
    public static extern bool SetProcessDPIAware();

    public static void BroadcastThemeChange()
    {
        IntPtr allWindows = new IntPtr(0xffff);
        const uint SettingChange = 0x001A;
        const uint AbortIfHung = 0x0002; // don't wait for apps that have hung
        IntPtr result;
        SendMessageTimeout(allWindows, SettingChange, IntPtr.Zero, "ImmersiveColorSet", AbortIfHung, 200, out result);
    }
}
