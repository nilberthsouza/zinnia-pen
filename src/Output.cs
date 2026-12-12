using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace ZinniaPen
{
    // Everything that is sent to Windows. None of it needs administrator rights.
    public static class Output
    {
        [StructLayout(LayoutKind.Sequential)]
        struct MOUSEINPUT { public int dx, dy; public int mouseData; public uint dwFlags, time; public IntPtr extra; }

        [StructLayout(LayoutKind.Sequential)]
        struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr extra; }

        [StructLayout(LayoutKind.Explicit)]
        struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mouse;
            [FieldOffset(0)] public KEYBDINPUT key;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct INPUT { public uint type; public InputUnion u; }

        [StructLayout(LayoutKind.Sequential)]
        struct POINT { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        struct POINTER_INFO
        {
            public uint pointerType, pointerId, frameId, pointerFlags;
            public IntPtr sourceDevice, hwndTarget;
            public POINT ptPixelLocation, ptHimetricLocation, ptPixelLocationRaw, ptHimetricLocationRaw;
            public uint dwTime, historyCount;
            public int InputData;
            public uint dwKeyStates;
            public ulong PerformanceCount;
            public int ButtonChangeType;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct POINTER_PEN_INFO
        {
            public POINTER_INFO pointerInfo;
            public uint penFlags, penMask, pressure, rotation;
            public int tiltX, tiltY;
        }

        // The native union is as large as POINTER_TOUCH_INFO, hence the padding.
        [StructLayout(LayoutKind.Sequential)]
        struct POINTER_TYPE_INFO
        {
            public uint type;
            public POINTER_PEN_INFO pen;
            public ulong pad1, pad2, pad3;
        }

        [DllImport("user32.dll", SetLastError = true)]
        static extern uint SendInput(uint n, INPUT[] inputs, int size);

        [DllImport("user32.dll")]
        static extern int GetSystemMetrics(int index);

        [DllImport("user32.dll")]
        static extern uint MapVirtualKey(uint code, uint mapType);

        [DllImport("user32.dll", SetLastError = true)]
        static extern IntPtr CreateSyntheticPointerDevice(uint pointerType, uint maxCount, uint mode);

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool InjectSyntheticPointerInput(IntPtr device, [In] POINTER_TYPE_INFO[] info, uint count);

        const uint PEN = 3;
        const uint F_INRANGE = 0x2, F_INCONTACT = 0x4, F_FIRST = 0x10, F_PRIMARY = 0x2000, F_CONFIDENCE = 0x4000;
        const uint F_DOWN = 0x10000, F_UPDATE = 0x20000, F_UP = 0x40000;

        static IntPtr penDevice = IntPtr.Zero;
        static bool penUnavailable;

        static void Send(INPUT input)
        {
            SendInput(1, new INPUT[] { input }, Marshal.SizeOf(typeof(INPUT)));
        }

        static void Mouse(uint flags, int dx, int dy, int data)
        {
            INPUT i = new INPUT();
            i.type = 0;
            i.u.mouse.dwFlags = flags;
            i.u.mouse.dx = dx;
            i.u.mouse.dy = dy;
            i.u.mouse.mouseData = data;
            Send(i);
        }

        // x and y are physical pixels on the virtual desktop.
        public static void MoveMouse(int x, int y)
        {
            int left = GetSystemMetrics(76), top = GetSystemMetrics(77);
            int width = Math.Max(2, GetSystemMetrics(78)), height = Math.Max(2, GetSystemMetrics(79));
            int ax = (int)Math.Round((x - left) * 65535.0 / (width - 1));
            int ay = (int)Math.Round((y - top) * 65535.0 / (height - 1));
            Mouse(0x0001 | 0x8000 | 0x4000, ax, ay, 0);
        }

        public static void MouseButton(string button, bool down)
        {
            if (button == "left") Mouse(down ? 0x0002u : 0x0004u, 0, 0, 0);
            else if (button == "right") Mouse(down ? 0x0008u : 0x0010u, 0, 0, 0);
            else if (button == "middle") Mouse(down ? 0x0020u : 0x0040u, 0, 0, 0);
        }

        public static void Wheel(int delta)
        {
            Mouse(0x0800, 0, 0, delta);
        }

        public static void Keys(IList<int> codes, bool down)
        {
            for (int n = 0; n < codes.Count; n++)
            {
                // Release in reverse order so modifiers come up last.
                int vk = codes[down ? n : codes.Count - 1 - n];
                INPUT i = new INPUT();
                i.type = 1;
                i.u.key.wVk = (ushort)vk;
                i.u.key.wScan = (ushort)MapVirtualKey((uint)vk, 0);
                uint flags = down ? 0u : 0x0002u;
                bool extended = (vk >= 0x21 && vk <= 0x2E) || vk == 0x5B || vk == 0x5C || (vk >= 0xA6 && vk <= 0xB7);
                if (extended) flags |= 0x0001u;
                i.u.key.dwFlags = flags;
                Send(i);
            }
        }

        public static bool PenAvailable()
        {
            if (penDevice != IntPtr.Zero) return true;
            if (penUnavailable) return false;
            try
            {
                penDevice = CreateSyntheticPointerDevice(PEN, 1, 1);
                if (penDevice == IntPtr.Zero)
                {
                    penUnavailable = true;
                    Log.Write("synthetic pen unavailable, error " + Marshal.GetLastWin32Error());
                }
            }
            catch (EntryPointNotFoundException)
            {
                penUnavailable = true;
            }
            return penDevice != IntPtr.Zero;
        }

        public enum PenPhase { Hover, Down, Contact, Up, Leave }

        public static bool Pen(PenPhase phase, int x, int y, double pressure)
        {
            if (!PenAvailable()) return false;
            POINTER_TYPE_INFO[] info = new POINTER_TYPE_INFO[1];
            info[0].type = PEN;
            info[0].pen.pointerInfo.pointerType = PEN;
            info[0].pen.pointerInfo.pointerId = 0;
            info[0].pen.pointerInfo.ptPixelLocation.X = x;
            info[0].pen.pointerInfo.ptPixelLocation.Y = y;

            uint flags = F_PRIMARY | F_CONFIDENCE;
            if (phase == PenPhase.Hover) flags |= F_INRANGE | F_UPDATE;
            else if (phase == PenPhase.Down) flags |= F_INRANGE | F_INCONTACT | F_FIRST | F_DOWN;
            else if (phase == PenPhase.Contact) flags |= F_INRANGE | F_INCONTACT | F_FIRST | F_UPDATE;
            else if (phase == PenPhase.Up) flags |= F_INRANGE | F_UP;
            else flags |= F_UPDATE;
            info[0].pen.pointerInfo.pointerFlags = flags;

            if (phase == PenPhase.Down || phase == PenPhase.Contact)
            {
                info[0].pen.penMask = 1;
                info[0].pen.pressure = (uint)Math.Max(1, Math.Min(1024, (int)Math.Round(pressure * 1024)));
            }
            bool ok = InjectSyntheticPointerInput(penDevice, info, 1);
            if (!ok && phase == PenPhase.Down) Log.Write("pen injection failed, error " + Marshal.GetLastWin32Error());
            return ok;
        }
    }
}
