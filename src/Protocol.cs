namespace ZinniaPen
{
    public struct TabletReport
    {
        public int X, Y;        // 0 .. Protocol.MaxAxis
        public int RawPressure; // high when the pen is not touching
        public int PenButton;   // 0 or 1, -1 when none
        public int Keys;        // bit set = tablet button held
        public bool HasPen;     // false for button-only reports, sent while the pen is away
    }

    // Layout of the full-area reports sent by the 10moons chip.
    public static class Protocol
    {
        public const int MaxAxis = 4095;
        const int ReportId = 6;
        const int IdleKeys = 0x33FF;
        const int ButtonOnly = 0x1A;

        public static bool TryParse(byte[] r, int length, out TabletReport report)
        {
            report = new TabletReport();
            report.PenButton = -1;
            if (length < 13 || r[0] != ReportId) return false;

            report.HasPen = r[7] != ButtonOnly;
            report.X = System.Math.Min(MaxAxis, (r[1] << 8) | r[2]);
            report.Y = System.Math.Min(MaxAxis, (r[3] << 8) | r[4]);
            report.RawPressure = (r[5] << 8) | r[6];
            if (r[9] == 4) report.PenButton = 0;
            else if (r[9] == 6) report.PenButton = 1;
            report.Keys = IdleKeys & ~(r[11] | (r[12] << 8));
            return true;
        }
    }
}
