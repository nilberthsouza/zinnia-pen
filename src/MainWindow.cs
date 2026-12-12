using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Screen = System.Windows.Forms.Screen;

namespace ZinniaPen
{
    public class MainWindow
    {
        public readonly Window Window;

        readonly Engine engine;
        readonly Config config;
        readonly Device device;
        readonly DispatcherTimer saveTimer;
        readonly List<Border> buttonRows = new List<Border>();

        CheckBox enabledSwitch;
        Button identifyButton;
        TextBlock identifyHint;
        List<int> identified;
        Button calibrateButton;
        Point? firstTap;
        Action<KeyEventArgs> recordKey;
        Action cancelRecording;
        bool loading = true;

        public event Action<bool> EnabledChanged;

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        public MainWindow(Engine engine, Device device)
        {
            this.engine = engine;
            this.device = device;
            config = engine.Config;

            using (Stream xaml = Assembly.GetExecutingAssembly().GetManifestResourceStream("MainWindow.xaml"))
                Window = (Window)XamlReader.Load(xaml);

            saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            saveTimer.Tick += delegate { saveTimer.Stop(); config.Save(); };

            Window.SourceInitialized += delegate
            {
                int dark = 1;
                DwmSetWindowAttribute(new WindowInteropHelper(Window).Handle, 20, ref dark, 4);
            };
            Window.Closing += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                // Closing only hides: the driver keeps running in the tray.
                e.Cancel = true;
                StopIdentifying();
                StopCalibrating();
                StopRecording();
                Window.Hide();
            };
            Window.PreviewKeyDown += delegate(object s, KeyEventArgs e) { if (recordKey != null) recordKey(e); };
            Window.PreviewKeyUp += delegate(object s, KeyEventArgs e) { if (recordKey != null) recordKey(e); };
            Window.Deactivated += delegate { StopRecording(); };

            enabledSwitch = Find<CheckBox>("EnabledSwitch");
            enabledSwitch.Click += delegate
            {
                if (EnabledChanged != null) EnabledChanged(enabledSwitch.IsChecked == true);
            };

            BindSlider("Sensitivity", "SensitivityValue", config.Sensitivity,
                delegate(double v) { config.Sensitivity = v; }, delegate(double v) { return v.ToString("0.00") + "×"; });
            BindSlider("Curve", "CurveValue", config.PressureCurve,
                delegate(double v) { config.PressureCurve = v; }, DescribeCurve);
            BindSlider("Threshold", "ThresholdValue", config.ClickThreshold,
                delegate(double v) { config.ClickThreshold = v; }, Percent);
            BindSlider("Smoothing", "SmoothingValue", config.Smoothing,
                delegate(double v) { config.Smoothing = v; }, Percent);

            BindCombo("Rotation", new string[] { "0", "90", "180", "270" },
                new string[] { "Normal (0°)", "Girada 90°", "Invertida (180°)", "Girada 270°" },
                config.Rotation.ToString(), delegate(string v) { config.Rotation = int.Parse(v); });

            List<string> monitorIds = new List<string> { "" };
            List<string> monitorNames = new List<string> { "Monitor principal" };
            Screen[] screens = Screen.AllScreens;
            for (int i = 0; i < screens.Length; i++)
            {
                monitorIds.Add(screens[i].DeviceName);
                monitorNames.Add("Monitor " + (i + 1) + " (" + screens[i].Bounds.Width + "×" + screens[i].Bounds.Height + ")");
            }
            if (screens.Length > 1)
            {
                monitorIds.Add("*");
                monitorNames.Add("Todos os monitores");
            }
            BindCombo("Monitor", monitorIds.ToArray(), monitorNames.ToArray(), config.Monitor,
                delegate(string v) { config.Monitor = v; engine.RefreshScreens(); });

            CheckBox startup = Find<CheckBox>("Startup");
            startup.IsChecked = config.StartWithWindows;
            startup.Click += delegate
            {
                config.StartWithWindows = startup.IsChecked == true;
                Program.ApplyStartup(config.StartWithWindows);
                Changed();
            };

            CheckBox ink = Find<CheckBox>("Ink");
            ink.IsChecked = config.WindowsInk;
            ink.Click += delegate
            {
                engine.Reset();
                config.WindowsInk = ink.IsChecked == true;
                Changed();
            };

            StackPanel rows = Find<StackPanel>("ButtonRows");
            for (int i = 0; i < 8; i++)
            {
                int index = i;
                Border row = ActionRow("Botão " + (i + 1), config.Buttons[i], delegate(string a) { config.Buttons[index] = a; });
                buttonRows.Add(row);
                rows.Children.Add(row);
            }
            StackPanel penRows = Find<StackPanel>("PenRows");
            for (int i = 0; i < 2; i++)
            {
                int index = i;
                Border row = ActionRow("Lateral " + (i + 1), config.PenButtons[i], delegate(string a) { config.PenButtons[index] = a; });
                buttonRows.Add(row);
                penRows.Children.Add(row);
            }

            calibrateButton = Find<Button>("Calibrate");
            calibrateButton.Click += delegate
            {
                if (engine.Calibrating) StopCalibrating();
                else StartCalibrating();
            };

            identifyButton = Find<Button>("Identify");
            identifyHint = Find<TextBlock>("IdentifyHint");
            identifyButton.Click += delegate
            {
                if (identified == null) StartIdentifying();
                else StopIdentifying();
            };

            loading = false;
            SetConnected(device.Connected);
            CheckVendorSoftware();
        }

        T Find<T>(string name) where T : class
        {
            return (T)Window.FindName(name);
        }

        void Changed()
        {
            if (loading) return;
            saveTimer.Stop();
            saveTimer.Start();
        }

        // ---- status ----

        public void SetConnected(bool connected)
        {
            Find<Ellipse>("StatusDot").Fill = Paint(connected ? "#34D399" : "#6B7280");
            Find<TextBlock>("StatusText").Text = connected ? "Mesa conectada" : "Mesa desconectada — conecte o cabo USB";
        }

        public void SetEnabled(bool enabled)
        {
            enabledSwitch.IsChecked = enabled;
            enabledSwitch.Content = enabled ? "Ativado" : "Desativado";
        }

        public void CheckVendorSoftware()
        {
            bool running = System.Diagnostics.Process.GetProcessesByName("TabletService").Length > 0;
            Find<Border>("Warning").Visibility = running ? Visibility.Visible : Visibility.Collapsed;
            Find<TextBlock>("WarningText").Text =
                "O programa original da mesa (TabletService) está aberto e vai disputar o cursor. Feche-o ou desinstale-o.";
        }

        // ---- sliders and lists ----

        void BindSlider(string name, string label, double value, Action<double> set, Func<double, string> describe)
        {
            Slider slider = Find<Slider>(name);
            TextBlock text = Find<TextBlock>(label);
            slider.Value = value;
            text.Text = describe(value);
            slider.ValueChanged += delegate
            {
                set(slider.Value);
                text.Text = describe(slider.Value);
                Changed();
            };
        }

        static string Percent(double v)
        {
            return Math.Round(v * 100) + "%";
        }

        static string DescribeCurve(double v)
        {
            if (Math.Abs(v) < 0.025) return "Normal";
            return (v > 0 ? "Macia " : "Dura ") + Math.Round(Math.Abs(v) * 100) + "%";
        }

        void BindCombo(string name, string[] ids, string[] names, string selected, Action<string> set)
        {
            ComboBox combo = Find<ComboBox>(name);
            foreach (string item in names) combo.Items.Add(item);
            combo.SelectedIndex = Math.Max(0, Array.IndexOf(ids, selected));
            combo.SelectionChanged += delegate
            {
                set(ids[combo.SelectedIndex]);
                Changed();
            };
        }

        static SolidColorBrush Paint(string color)
        {
            return new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        }

        // ---- button actions ----

        Border ActionRow(string label, string current, Action<string> set)
        {
            Grid grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });

            TextBlock name = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
            ComboBox combo = new ComboBox { Margin = new Thickness(0, 0, 10, 0) };
            Button record = new Button { Content = "Gravar atalho", Height = 34, Padding = new Thickness(8, 0, 8, 0) };
            Grid.SetColumn(combo, 1);
            Grid.SetColumn(record, 2);
            grid.Children.Add(name);
            grid.Children.Add(combo);
            grid.Children.Add(record);

            string action = current ?? "";
            bool filling = false;
            Action fill = delegate
            {
                filling = true;
                combo.Items.Clear();
                ComboBoxItem chosen = null;
                foreach (string[] preset in Actions.Presets)
                {
                    ComboBoxItem item = new ComboBoxItem { Content = preset[1], Tag = preset[0] };
                    combo.Items.Add(item);
                    if (preset[0] == action) chosen = item;
                }
                if (chosen == null)
                {
                    chosen = new ComboBoxItem { Content = Actions.Describe(action), Tag = action };
                    combo.Items.Insert(0, chosen);
                }
                combo.SelectedItem = chosen;
                filling = false;
            };
            fill();

            combo.SelectionChanged += delegate
            {
                ComboBoxItem item = combo.SelectedItem as ComboBoxItem;
                if (filling || item == null) return;
                engine.Reset();
                action = (string)item.Tag;
                set(action);
                Changed();
            };

            record.Click += delegate
            {
                StopRecording();
                record.Content = "Pressione as teclas…";
                List<int> modifiers = new List<int>();
                cancelRecording = delegate
                {
                    recordKey = null;
                    cancelRecording = null;
                    record.Content = "Gravar atalho";
                };
                recordKey = delegate(KeyEventArgs e)
                {
                    e.Handled = true;
                    Key key = e.Key == Key.System ? e.SystemKey : (e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key);
                    int code = KeyInterop.VirtualKeyFromKey(key);
                    bool modifier = Actions.IsModifier(code);
                    if (e.IsDown)
                    {
                        if (e.IsRepeat) return;
                        if (key == Key.Escape) { cancelRecording(); return; }
                        if (modifier)
                        {
                            if (!modifiers.Contains(code)) modifiers.Add(code);
                            return;
                        }
                        if (code == 0) return;
                    }
                    // A modifier released on its own (Ctrl, Shift...) is a shortcut too.
                    else if (!modifier || modifiers.Count == 0) return;

                    List<int> codes = new List<int>(modifiers);
                    if (!modifier) codes.Add(code);
                    engine.Reset();
                    action = "keys:" + string.Join(",", codes);
                    set(action);
                    fill();
                    Changed();
                    cancelRecording();
                };
                record.Focus();
            };

            return new Border { Child = grid, CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 4, 8, 4), Background = Brushes.Transparent };
        }

        void StopRecording()
        {
            if (cancelRecording != null) cancelRecording();
        }

        public void ShowButton(int button, bool down)
        {
            buttonRows[button].Background = down ? Paint("#3A3470") : (Brush)Brushes.Transparent;
        }

        // ---- orientation: tap the two top corners ----

        void StartCalibrating()
        {
            StopIdentifying();
            firstTap = null;
            engine.Calibrating = true;
            calibrateButton.Content = "Cancelar";
            Find<TextBlock>("CalibrateHint").Text = "Toque com a caneta no canto SUPERIOR ESQUERDO da mesa.";
        }

        void StopCalibrating()
        {
            if (!engine.Calibrating) return;
            engine.Calibrating = false;
            calibrateButton.Content = "Calibrar";
            Find<TextBlock>("CalibrateHint").Text = "Cursor invertido? Calibre tocando em dois cantos.";
        }

        public void CalibrationTap(double u, double v)
        {
            if (!engine.Calibrating) return;
            if (firstTap == null)
            {
                firstTap = new Point(u, v);
                Find<TextBlock>("CalibrateHint").Text = "Agora toque no canto SUPERIOR DIREITO.";
                return;
            }
            Point first = firstTap.Value;
            // A second tap on the same spot is a bounce, not the other corner.
            if (Math.Abs(u - first.X) + Math.Abs(v - first.Y) < 0.4) return;
            int rotation = Engine.RotationFor(first.X, first.Y, u, v);
            Find<ComboBox>("Rotation").SelectedIndex = rotation / 90;
            StopCalibrating();
            Find<TextBlock>("CalibrateHint").Text = "Pronto! Orientação ajustada.";
        }

        // ---- "which button is which" ----

        void StartIdentifying()
        {
            StopCalibrating();
            identified = new List<int>();
            engine.Identifying = true;
            identifyButton.Content = "Cancelar";
            identifyHint.Text = device.Connected
                ? "Aperte na mesa o botão que será o Botão 1."
                : "Conecte a mesa e aperte o botão que será o Botão 1.";
        }

        void StopIdentifying()
        {
            if (identified == null) return;
            identified = null;
            engine.Identifying = false;
            identifyButton.Content = "Identificar botões";
            identifyHint.Text = "Aperte um botão na mesa para ver qual linha acende.";
        }

        public void RawButton(int bit)
        {
            if (identified == null || identified.Contains(bit)) return;
            identified.Add(bit);
            if (identified.Count < 8)
            {
                identifyHint.Text = "Agora aperte o Botão " + (identified.Count + 1) + ".";
                return;
            }
            config.ButtonBits = identified.ToArray();
            Changed();
            StopIdentifying();
            identifyHint.Text = "Pronto! Os 8 botões foram identificados.";
        }
    }
}
