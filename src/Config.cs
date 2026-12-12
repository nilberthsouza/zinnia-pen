using System;
using System.IO;
using System.Xml.Serialization;

namespace ZinniaPen
{
    // Button actions are stored as short strings:
    //   ""                    nothing
    //   "keys:17,90"          virtual key codes, held while the button is held
    //   "mouse:left|right|middle|double"
    //   "scroll:up|down"
    //   "app:toggle|settings"
    public class Config
    {
        public double Sensitivity = 1.0;        // 1 = whole tablet covers the whole screen
        public double PressureCurve = 0.0;      // -1 (hard) .. +1 (soft)
        public double ClickThreshold = 0.04;    // fraction of full pressure that counts as a touch
        public double Smoothing = 0.25;         // 0 .. 0.9
        public int Rotation = 0;                // 0, 90, 180, 270
        public string Monitor = "";             // "" = primary, "*" = all, otherwise device name
        public bool WindowsInk = true;
        public bool StartWithWindows = true;

        [XmlArrayItem("Bit")]
        public int[] ButtonBits = DefaultBits();

        [XmlArrayItem("Action")]
        public string[] Buttons = DefaultButtons();

        [XmlArrayItem("Action")]
        public string[] PenButtons = DefaultPenButtons();

        public static int[] DefaultBits()
        {
            return new int[] { 8, 13, 9, 12, 6, 7, 5, 4 }; // measured on the Zinnia tablet
        }

        public static string[] DefaultButtons()
        {
            return new string[]
            {
                "keys:17,90",    // Ctrl+Z
                "keys:17,89",    // Ctrl+Y
                "keys:66",       // B
                "keys:69",       // E
                "keys:17,189",   // Ctrl+-
                "keys:17,187",   // Ctrl++
                "keys:32",       // Space
                "keys:17,83"     // Ctrl+S
            };
        }

        public static string[] DefaultPenButtons()
        {
            return new string[] { "mouse:right", "mouse:middle" };
        }

        public static string Folder
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ZinniaPen"); }
        }

        static string FilePath
        {
            get { return Path.Combine(Folder, "config.xml"); }
        }

        public static Config Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    using (FileStream stream = File.OpenRead(FilePath))
                    {
                        Config config = (Config)new XmlSerializer(typeof(Config)).Deserialize(stream);
                        config.Repair();
                        return config;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Write("config load: " + ex.Message);
            }
            return new Config();
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Folder);
                string temp = FilePath + ".tmp";
                using (FileStream stream = File.Create(temp))
                {
                    new XmlSerializer(typeof(Config)).Serialize(stream, this);
                }
                File.Copy(temp, FilePath, true);
                File.Delete(temp);
            }
            catch (Exception ex)
            {
                Log.Write("config save: " + ex.Message);
            }
        }

        // A hand-edited or truncated file must not crash the driver.
        void Repair()
        {
            if (ButtonBits == null || ButtonBits.Length != 8) ButtonBits = DefaultBits();
            if (Buttons == null || Buttons.Length != 8) Buttons = DefaultButtons();
            if (PenButtons == null || PenButtons.Length != 2) PenButtons = DefaultPenButtons();
            Sensitivity = Clamp(Sensitivity, 1.0, 3.0);
            PressureCurve = Clamp(PressureCurve, -1.0, 1.0);
            ClickThreshold = Clamp(ClickThreshold, 0.01, 0.6);
            Smoothing = Clamp(Smoothing, 0.0, 0.9);
            if (Rotation != 90 && Rotation != 180 && Rotation != 270) Rotation = 0;
            if (Monitor == null) Monitor = "";
        }

        static double Clamp(double v, double min, double max)
        {
            if (double.IsNaN(v)) return min;
            return v < min ? min : (v > max ? max : v);
        }
    }

    public static class Log
    {
        static readonly object sync = new object();

        public static void Write(string message)
        {
            try
            {
                lock (sync)
                {
                    Directory.CreateDirectory(Config.Folder);
                    string path = Path.Combine(Config.Folder, "log.txt");
                    if (File.Exists(path) && new FileInfo(path).Length > 200000) File.Delete(path);
                    File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + message + Environment.NewLine);
                }
            }
            catch (Exception) { }
        }
    }
}
