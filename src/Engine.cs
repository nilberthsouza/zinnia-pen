using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Threading;
using System.Windows.Forms;

namespace ZinniaPen
{
    // Turns tablet reports into pen, mouse and keyboard input according to the settings.
    public class Engine
    {
        public readonly Config Config;

        public event Action<int, bool> ButtonChanged; // logical button 0..7
        public event Action<int> RawButtonPressed;    // hardware bit, while identifying
        public event Action<string> AppCommand;       // "toggle" or "settings"
        public event Action<double, double> CalibrationTap; // tablet position, 0..1

        readonly object sync = new object();
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly System.Threading.Timer timer;

        bool enabled = true;
        bool identifying;
        Rectangle area;
        bool inRange, touching, inkStroke;
        double smoothX, smoothY, pressure;
        int lastX, lastY;
        long lastPacket, lastInject, nextScroll;
        int keys;
        int penButton = -1;
        readonly string[] heldKeys = new string[16];  // action started by each hardware bit
        readonly string[] heldPen = new string[2];

        // Raw pressure measured on the tablet: about 1650 hovering, about 900 pressing hard.
        const int IdleRaw = 1600;
        const int FullRaw = 900;
        bool calibrating, calibrationDown, keysFromPen;

        public Engine(Config config)
        {
            Config = config;
            RefreshScreens();
            timer = new System.Threading.Timer(Tick, null, 20, 20);
        }

        public bool Enabled
        {
            get { return enabled; }
            set
            {
                lock (sync)
                {
                    if (enabled == value) return;
                    enabled = value;
                    if (!value) ReleaseAll(false);
                }
            }
        }

        public bool Identifying
        {
            get { return identifying; }
            set
            {
                lock (sync)
                {
                    ReleaseAll(true);
                    identifying = value;
                }
            }
        }

        public bool Calibrating
        {
            get { return calibrating; }
            set
            {
                lock (sync)
                {
                    LiftPen();
                    calibrating = value;
                    calibrationDown = true; // wait for the pen to be lifted before the first tap
                }
            }
        }

        public void RefreshScreens()
        {
            lock (sync)
            {
                if (Config.Monitor == "*")
                {
                    area = SystemInformation.VirtualScreen;
                    return;
                }
                area = Screen.PrimaryScreen.Bounds;
                foreach (Screen screen in Screen.AllScreens)
                    if (screen.DeviceName == Config.Monitor) area = screen.Bounds;
            }
        }

        public void Reset()
        {
            lock (sync) { ReleaseAll(true); }
        }

        public void Process(byte[] data, int length)
        {
            TabletReport report;
            if (!Protocol.TryParse(data, length, out report)) return;
            lock (sync)
            {
                // Button-only reports are authoritative. Pen reports only count while
                // they carry a held button, so they cannot cancel one they don't know about.
                if (!report.HasPen)
                {
                    keysFromPen = false;
                    ProcessKeys(report.Keys);
                    return;
                }
                if (report.Keys != 0)
                {
                    keysFromPen = true;
                    ProcessKeys(report.Keys);
                }
                else if (keysFromPen)
                {
                    keysFromPen = false;
                    ProcessKeys(0);
                }

                if (calibrating) Calibrate(report);
                else if (enabled && !identifying) ProcessPen(report);
            }
        }

        // ---- pen ----

        static double Force(int raw)
        {
            return Math.Max(0, Math.Min(1, (IdleRaw - raw) / (double)(IdleRaw - FullRaw)));
        }

        void Calibrate(TabletReport report)
        {
            bool down = Force(report.RawPressure) > 0.15;
            if (down && !calibrationDown && CalibrationTap != null)
                CalibrationTap(report.X / (double)Protocol.MaxAxis, report.Y / (double)Protocol.MaxAxis);
            calibrationDown = down;
        }

        // The rotation that best puts these two taps on the top-left and top-right corners.
        public static int RotationFor(double u1, double v1, double u2, double v2)
        {
            int best = 0;
            double bestError = double.MaxValue;
            for (int rotation = 0; rotation < 360; rotation += 90)
            {
                double x1, y1, x2, y2;
                Map(u1, v1, rotation, 1, out x1, out y1);
                Map(u2, v2, rotation, 1, out x2, out y2);
                double error = x1 * x1 + y1 * y1 + (1 - x2) * (1 - x2) + y2 * y2;
                if (error < bestError) { bestError = error; best = rotation; }
            }
            return best;
        }

        void ProcessPen(TabletReport report)
        {
            double x, y;
            Map(report.X / (double)Protocol.MaxAxis, report.Y / (double)Protocol.MaxAxis,
                Config.Rotation, Config.Sensitivity, out x, out y);

            long now = clock.ElapsedMilliseconds;
            if (!inRange)
            {
                smoothX = x;
                smoothY = y;
                inRange = true;
            }
            else
            {
                double keep = Config.Smoothing * 0.9;
                smoothX = smoothX * keep + x * (1 - keep);
                smoothY = smoothY * keep + y * (1 - keep);
            }
            lastPacket = now;
            lastX = area.Left + (int)Math.Round(smoothX * (area.Width - 1));
            lastY = area.Top + (int)Math.Round(smoothY * (area.Height - 1));

            double force = Force(report.RawPressure);

            bool wasTouching = touching;
            double threshold = Config.ClickThreshold;
            touching = wasTouching ? force > threshold * 0.6 : force > threshold;
            double scaled = Math.Max(0, (force - threshold) / (1 - threshold));
            pressure = Math.Pow(scaled, Math.Pow(2, -1.5 * Config.PressureCurve));

            if (!wasTouching && touching) inkStroke = Config.WindowsInk && Output.PenAvailable();

            if (Config.WindowsInk && Output.PenAvailable() && (inkStroke || !wasTouching))
            {
                Output.PenPhase phase = touching
                    ? (wasTouching ? Output.PenPhase.Contact : Output.PenPhase.Down)
                    : (wasTouching ? Output.PenPhase.Up : Output.PenPhase.Hover);
                Output.Pen(phase, lastX, lastY, pressure);
                lastInject = now;
            }
            else
            {
                Output.MoveMouse(lastX, lastY);
                if (touching != wasTouching) Output.MouseButton("left", touching);
            }

            ProcessPenButton(report.PenButton);
        }

        // Normalised tablet position to normalised screen position.
        public static void Map(double u, double v, int rotation, double sensitivity, out double x, out double y)
        {
            if (rotation == 90) { x = 1 - v; y = u; }
            else if (rotation == 180) { x = 1 - u; y = 1 - v; }
            else if (rotation == 270) { x = v; y = 1 - u; }
            else { x = u; y = v; }
            x = Math.Max(0, Math.Min(1, (x - 0.5) * sensitivity + 0.5));
            y = Math.Max(0, Math.Min(1, (y - 0.5) * sensitivity + 0.5));
        }

        void Tick(object state)
        {
            if (!Monitor.TryEnter(sync)) return;
            try
            {
                long now = clock.ElapsedMilliseconds;
                if (inRange && now - lastPacket > (touching ? 600 : 200)) LiftPen();
                else if (touching && inkStroke && now - lastInject > 50)
                {
                    // Windows cancels an injected stroke that stops being refreshed.
                    Output.Pen(Output.PenPhase.Contact, lastX, lastY, pressure);
                    lastInject = now;
                }
                if (now >= nextScroll) RepeatScroll(now);
            }
            finally { Monitor.Exit(sync); }
        }

        void LiftPen()
        {
            ProcessPenButton(-1);
            if (inRange && Config.WindowsInk && Output.PenAvailable())
            {
                if (touching && inkStroke) Output.Pen(Output.PenPhase.Up, lastX, lastY, 0);
                Output.Pen(Output.PenPhase.Leave, lastX, lastY, 0);
            }
            if (touching && !inkStroke) Output.MouseButton("left", false);
            touching = false;
            inkStroke = false;
            inRange = false;
        }

        void ReleaseAll(bool keepToggle)
        {
            LiftPen();
            for (int bit = 0; bit < heldKeys.Length; bit++)
            {
                if (heldKeys[bit] != null) End(heldKeys[bit]);
                heldKeys[bit] = null;
            }
            if (keepToggle) keys = 0;
        }

        // ---- buttons ----

        void ProcessKeys(int current)
        {
            int changed = current ^ keys;
            keys = current;
            for (int bit = 0; changed != 0; bit++, changed >>= 1)
            {
                if ((changed & 1) == 0) continue;
                bool down = (current & (1 << bit)) != 0;
                if (identifying)
                {
                    if (down && RawButtonPressed != null) RawButtonPressed(bit);
                    continue;
                }
                int button = Array.IndexOf(Config.ButtonBits, bit);
                if (button < 0) continue;
                if (ButtonChanged != null) ButtonChanged(button, down);

                if (down)
                {
                    string action = Config.Buttons[button] ?? "";
                    if (!enabled && action != "app:toggle") continue;
                    heldKeys[bit] = action;
                    Begin(action);
                }
                else if (heldKeys[bit] != null)
                {
                    End(heldKeys[bit]);
                    heldKeys[bit] = null;
                }
            }
        }

        void ProcessPenButton(int current)
        {
            if (current == penButton) return;
            if (penButton >= 0 && heldPen[penButton] != null)
            {
                End(heldPen[penButton]);
                heldPen[penButton] = null;
            }
            if (penButton >= 0 && ButtonChanged != null) ButtonChanged(8 + penButton, false);
            if (current >= 0 && ButtonChanged != null) ButtonChanged(8 + current, true);
            penButton = current;
            if (current >= 0)
            {
                heldPen[current] = Config.PenButtons[current] ?? "";
                Begin(heldPen[current]);
            }
        }

        public static List<int> KeyCodes(string action)
        {
            List<int> codes = new List<int>();
            if (action == null || !action.StartsWith("keys:", StringComparison.Ordinal)) return codes;
            foreach (string part in action.Substring(5).Split(','))
            {
                int code;
                if (int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out code) && code > 0 && code < 255)
                    codes.Add(code);
            }
            return codes;
        }

        void Begin(string action)
        {
            if (action.StartsWith("keys:", StringComparison.Ordinal)) Output.Keys(KeyCodes(action), true);
            else if (action == "mouse:double")
            {
                for (int i = 0; i < 2; i++)
                {
                    Output.MouseButton("left", true);
                    Output.MouseButton("left", false);
                }
            }
            else if (action.StartsWith("mouse:", StringComparison.Ordinal)) Output.MouseButton(action.Substring(6), true);
            else if (action.StartsWith("scroll:", StringComparison.Ordinal))
            {
                Output.Wheel(action == "scroll:up" ? 120 : -120);
                nextScroll = clock.ElapsedMilliseconds + 400;
            }
            else if (action.StartsWith("app:", StringComparison.Ordinal) && AppCommand != null) AppCommand(action.Substring(4));
        }

        void End(string action)
        {
            if (action.StartsWith("keys:", StringComparison.Ordinal)) Output.Keys(KeyCodes(action), false);
            else if (action.StartsWith("mouse:", StringComparison.Ordinal) && action != "mouse:double")
                Output.MouseButton(action.Substring(6), false);
        }

        void RepeatScroll(long now)
        {
            foreach (string action in heldKeys)
            {
                if (action == "scroll:up") Output.Wheel(120);
                else if (action == "scroll:down") Output.Wheel(-120);
            }
            nextScroll = now + 80;
        }
    }
}
