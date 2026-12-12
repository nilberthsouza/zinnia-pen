using System;
using System.Drawing.Drawing2D;
using Bitmap = System.Drawing.Bitmap;
using Color = System.Drawing.Color;
using Font = System.Drawing.Font;
using Graphics = System.Drawing.Graphics;
using Icon = System.Drawing.Icon;
using SolidBrush = System.Drawing.SolidBrush;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

[assembly: AssemblyTitle("Zinnia Pen")]
[assembly: AssemblyProduct("Zinnia Pen")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace ZinniaPen
{
    public static class Program
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Name = "ZinniaPen";

        static Forms.NotifyIcon tray;
        static Forms.ToolStripMenuItem enabledItem;
        static Engine engine;
        static Device device;
        static MainWindow window;

        [DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr handle);

        [STAThread]
        public static void Main(string[] args)
        {
            bool quit = Array.IndexOf(args, "--quit") >= 0;
            bool first;
            using (Mutex mutex = new Mutex(true, Name + ".instance", out first))
            using (EventWaitHandle show = new EventWaitHandle(false, EventResetMode.AutoReset, Name + ".show"))
            using (EventWaitHandle stop = new EventWaitHandle(false, EventResetMode.AutoReset, Name + ".quit"))
            {
                if (!first)
                {
                    if (quit) stop.Set(); else show.Set();
                    return;
                }
                if (quit) return;
                Run(Array.IndexOf(args, "--tray") >= 0, show, stop);
            }
        }

        static void Run(bool startHidden, EventWaitHandle show, EventWaitHandle stop)
        {
            Application app = new Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            app.DispatcherUnhandledException += delegate(object s, DispatcherUnhandledExceptionEventArgs e)
            {
                Log.Write("ui: " + e.Exception);
                e.Handled = true;
            };
            Dispatcher ui = app.Dispatcher;

            Config config = Config.Load();
            engine = new Engine(config);
            device = new Device();
            window = new MainWindow(engine, device);
            ApplyStartup(config.StartWithWindows);

            BuildTray(app);

            device.Report += engine.Process;
            device.ConnectionChanged += delegate(bool connected)
            {
                engine.Reset();
                ui.BeginInvoke(new Action(delegate
                {
                    window.SetConnected(connected);
                    window.CheckVendorSoftware();
                    UpdateTray();
                }));
            };
            engine.ButtonChanged += delegate(int b, bool down) { ui.BeginInvoke(new Action(delegate { window.ShowButton(b, down); })); };
            engine.RawButtonPressed += delegate(int bit) { ui.BeginInvoke(new Action(delegate { window.RawButton(bit); })); };
            engine.AppCommand += delegate(string command)
            {
                ui.BeginInvoke(new Action(delegate
                {
                    if (command == "toggle") SetEnabled(!engine.Enabled);
                    else ShowWindow();
                }));
            };
            engine.CalibrationTap += delegate(double u, double v) { ui.BeginInvoke(new Action(delegate { window.CalibrationTap(u, v); })); };
            window.EnabledChanged += SetEnabled;

            ThreadPool.RegisterWaitForSingleObject(show, delegate { ui.BeginInvoke(new Action(ShowWindow)); }, null, -1, false);
            ThreadPool.RegisterWaitForSingleObject(stop, delegate { ui.BeginInvoke(new Action(app.Shutdown)); }, null, -1, false);

            SystemEvents.DisplaySettingsChanged += delegate { engine.RefreshScreens(); };
            SystemEvents.PowerModeChanged += delegate(object s, PowerModeChangedEventArgs e)
            {
                if (e.Mode == PowerModes.Resume) device.Reconnect();
            };

            device.Start();
            if (!startHidden) ShowWindow();
            app.Run();

            engine.Reset();
            device.Stop();
            tray.Visible = false;
            tray.Dispose();
            config.Save();
        }

        static void BuildTray(Application app)
        {
            Forms.ContextMenuStrip menu = new Forms.ContextMenuStrip();
            Forms.ToolStripMenuItem open = new Forms.ToolStripMenuItem("Configurações");
            open.Font = new Font(open.Font, System.Drawing.FontStyle.Bold);
            open.Click += delegate { ShowWindow(); };
            enabledItem = new Forms.ToolStripMenuItem("Ativado");
            enabledItem.Checked = true;
            enabledItem.Click += delegate { SetEnabled(!engine.Enabled); };
            Forms.ToolStripMenuItem exit = new Forms.ToolStripMenuItem("Sair");
            exit.Click += delegate { app.Shutdown(); };
            menu.Items.AddRange(new Forms.ToolStripItem[] { open, enabledItem, new Forms.ToolStripSeparator(), exit });

            tray = new Forms.NotifyIcon();
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += delegate { ShowWindow(); };
            UpdateTray();
            tray.Visible = true;
        }

        static void ShowWindow()
        {
            window.CheckVendorSoftware();
            window.Window.Show();
            if (window.Window.WindowState == WindowState.Minimized) window.Window.WindowState = WindowState.Normal;
            window.Window.Activate();
        }

        static void SetEnabled(bool enabled)
        {
            engine.Enabled = enabled;
            enabledItem.Checked = enabled;
            window.SetEnabled(enabled);
            UpdateTray();
        }

        static void UpdateTray()
        {
            string state = !engine.Enabled ? "desativado" : (device.Connected ? "mesa conectada" : "mesa desconectada");
            Color color = !engine.Enabled ? Color.FromArgb(220, 90, 90)
                : (device.Connected ? Color.FromArgb(124, 108, 255) : Color.FromArgb(128, 134, 150));
            Icon old = tray.Icon;
            tray.Icon = MakeIcon(color);
            tray.Text = "Zinnia Pen — " + state;
            if (old != null) old.Dispose();
        }

        // A rounded tile with a pen stroke, coloured by state.
        static Icon MakeIcon(Color color)
        {
            using (Bitmap bitmap = new Bitmap(32, 32))
            {
                using (Graphics g = Graphics.FromImage(bitmap))
                using (GraphicsPath tile = new GraphicsPath())
                using (SolidBrush fill = new SolidBrush(color))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    tile.AddArc(0, 0, 14, 14, 180, 90);
                    tile.AddArc(17, 0, 14, 14, 270, 90);
                    tile.AddArc(17, 17, 14, 14, 0, 90);
                    tile.AddArc(0, 17, 14, 14, 90, 90);
                    tile.CloseFigure();
                    g.FillPath(fill, tile);
                    g.FillPolygon(System.Drawing.Brushes.White, new[] { new System.Drawing.Point(7, 25), new System.Drawing.Point(9, 18), new System.Drawing.Point(21, 6), new System.Drawing.Point(26, 11), new System.Drawing.Point(14, 23) });
                }
                IntPtr handle = bitmap.GetHicon();
                Icon icon = (Icon)Icon.FromHandle(handle).Clone();
                DestroyIcon(handle);
                return icon;
            }
        }

        // Per-user startup entry: no administrator rights involved.
        public static void ApplyStartup(bool enabled)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (enabled)
                        key.SetValue(Name, "\"" + Assembly.GetExecutingAssembly().Location + "\" --tray");
                    else
                        key.DeleteValue(Name, false);
                }
            }
            catch (Exception ex)
            {
                Log.Write("startup entry: " + ex.Message);
            }
        }
    }
}
