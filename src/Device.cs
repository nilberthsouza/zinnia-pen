using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace ZinniaPen
{
    // Finds the tablet (10moons chip, 08F2:6811), switches it to full-area mode and
    // streams its reports. Reconnects by itself when the cable is pulled and put back.
    public class Device
    {
        const string HardwareId = "vid_08f2&pid_6811";
        static readonly byte[] FullAreaCommand = { 0x08, 0x03, 0x00, 0xff, 0xf0, 0x00, 0xff, 0xf0 };

        [StructLayout(LayoutKind.Sequential)]
        struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid guid; public int flags; public IntPtr reserved; }

        [StructLayout(LayoutKind.Sequential)]
        struct HIDP_CAPS
        {
            public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 27)]
            public ushort[] Rest;
        }

        [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid guid);
        [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr data);
        [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr data);
        [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr data, out HIDP_CAPS caps);
        [DllImport("hid.dll", SetLastError = true)] static extern bool HidD_SetFeature(SafeFileHandle h, byte[] buffer, int length);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevs(ref Guid guid, IntPtr enumerator, IntPtr parent, int flags);
        [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr info, ref Guid guid, int index, ref SP_DEVICE_INTERFACE_DATA data);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SP_DEVICE_INTERFACE_DATA data, IntPtr detail, int size, out int required, IntPtr info);
        [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

        public event Action<byte[], int> Report;
        public event Action<bool> ConnectionChanged;
        public volatile bool Connected;

        Thread thread;
        volatile bool stopping;
        volatile FileStream stream;
        readonly AutoResetEvent wake = new AutoResetEvent(false);

        public void Start()
        {
            thread = new Thread(Run);
            thread.IsBackground = true;
            thread.Priority = ThreadPriority.AboveNormal;
            thread.Start();
        }

        public void Stop()
        {
            stopping = true;
            Reconnect();
            if (thread != null) thread.Join(1000);
        }

        // Also used after the computer wakes up, when the tablet forgets its mode.
        public void Reconnect()
        {
            FileStream current = stream;
            if (current != null)
            {
                try { current.Dispose(); }
                catch (IOException) { }
            }
            wake.Set();
        }

        void Run()
        {
            while (!stopping)
            {
                try { Session(); }
                catch (Exception ex)
                {
                    if (Connected) Log.Write("device: " + ex.Message);
                }
                SetConnected(false);
                if (!stopping) wake.WaitOne(1500);
            }
        }

        void Session()
        {
            string control = null, input = null;
            int featureLength = 0, inputLength = 0;
            foreach (string path in Paths())
            {
                HIDP_CAPS caps;
                if (!Caps(path, out caps) || caps.UsagePage != 0xFFA0) continue;
                if (caps.FeatureReportByteLength >= FullAreaCommand.Length) { control = path; featureLength = caps.FeatureReportByteLength; }
                else if (caps.InputReportByteLength >= 16) { input = path; inputLength = caps.InputReportByteLength; }
            }
            if (control == null || input == null) return;

            SafeFileHandle handle = CreateFile(input, 0x80000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);
            if (handle.IsInvalid) return;
            using (FileStream reader = new FileStream(handle, FileAccess.Read, inputLength, true))
            {
                if (!SetFullArea(control, featureLength)) return;
                stream = reader;
                SetConnected(true);
                byte[] buffer = new byte[inputLength];
                while (!stopping)
                {
                    int read = reader.Read(buffer, 0, buffer.Length);
                    if (read <= 0) break;
                    Action<byte[], int> handler = Report;
                    if (handler == null) continue;
                    try { handler(buffer, read); }
                    catch (Exception ex) { Log.Write("report: " + ex); }
                }
            }
            stream = null;
        }

        static bool SetFullArea(string path, int length)
        {
            using (SafeFileHandle handle = CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                if (handle.IsInvalid) return false;
                byte[] buffer = new byte[length];
                Array.Copy(FullAreaCommand, buffer, FullAreaCommand.Length);
                bool ok = HidD_SetFeature(handle, buffer, buffer.Length);
                if (!ok) Log.Write("set full area failed, error " + Marshal.GetLastWin32Error());
                return ok;
            }
        }

        void SetConnected(bool value)
        {
            if (Connected == value) return;
            Connected = value;
            Log.Write(value ? "tablet connected" : "tablet disconnected");
            Action<bool> handler = ConnectionChanged;
            if (handler != null) handler(value);
        }

        static bool Caps(string path, out HIDP_CAPS caps)
        {
            caps = new HIDP_CAPS();
            using (SafeFileHandle handle = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                IntPtr data;
                if (handle.IsInvalid || !HidD_GetPreparsedData(handle, out data)) return false;
                HidP_GetCaps(data, out caps);
                HidD_FreePreparsedData(data);
                return true;
            }
        }

        static List<string> Paths()
        {
            Guid guid;
            HidD_GetHidGuid(out guid);
            List<string> paths = new List<string>();
            IntPtr set = SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero, 0x12);
            if (set == new IntPtr(-1)) return paths;
            try
            {
                for (int index = 0; ; index++)
                {
                    SP_DEVICE_INTERFACE_DATA data = new SP_DEVICE_INTERFACE_DATA();
                    data.cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA));
                    if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, index, ref data)) break;
                    int required;
                    SetupDiGetDeviceInterfaceDetail(set, ref data, IntPtr.Zero, 0, out required, IntPtr.Zero);
                    IntPtr detail = Marshal.AllocHGlobal(required);
                    try
                    {
                        Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                        if (!SetupDiGetDeviceInterfaceDetail(set, ref data, detail, required, out required, IntPtr.Zero)) continue;
                        string path = Marshal.PtrToStringUni(IntPtr.Add(detail, 4));
                        if (path.ToLowerInvariant().Contains(HardwareId)) paths.Add(path);
                    }
                    finally { Marshal.FreeHGlobal(detail); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return paths;
        }
    }
}
