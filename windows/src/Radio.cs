using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace EarSwitch
{
    public class PairedDevice
    {
        public long Address;
        public string Name;
        public bool Connected;
        public bool IsPhone;
    }

    /// <summary>Paired Bluetooth devices, from the Windows Bluetooth API.</summary>
    public static class Radio
    {
        private const uint IOCTL_BTH_DISCONNECT_DEVICE = 0x41000C;

        [StructLayout(LayoutKind.Sequential)]
        private struct SYSTEMTIME
        {
            public ushort Year, Month, DayOfWeek, Day, Hour, Minute, Second, Milliseconds;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct BLUETOOTH_DEVICE_INFO
        {
            public int dwSize;
            public long Address;
            public uint ulClassofDevice;
            public int fConnected;
            public int fRemembered;
            public int fAuthenticated;
            private SYSTEMTIME stLastSeen;
            private SYSTEMTIME stLastUsed;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)]
            public string szName;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BLUETOOTH_DEVICE_SEARCH_PARAMS
        {
            public int dwSize;
            public int fReturnAuthenticated;
            public int fReturnRemembered;
            public int fReturnUnknown;
            public int fReturnConnected;
            public int fIssueInquiry;
            public byte cTimeoutMultiplier;
            public IntPtr hRadio;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BLUETOOTH_FIND_RADIO_PARAMS
        {
            public int dwSize;
        }

        [DllImport("bthprops.cpl", SetLastError = true)]
        private static extern IntPtr BluetoothFindFirstDevice(ref BLUETOOTH_DEVICE_SEARCH_PARAMS search, ref BLUETOOTH_DEVICE_INFO info);
        [DllImport("bthprops.cpl", SetLastError = true)]
        private static extern bool BluetoothFindNextDevice(IntPtr find, ref BLUETOOTH_DEVICE_INFO info);
        [DllImport("bthprops.cpl")]
        private static extern bool BluetoothFindDeviceClose(IntPtr find);
        [DllImport("bthprops.cpl", SetLastError = true)]
        private static extern IntPtr BluetoothFindFirstRadio(ref BLUETOOTH_FIND_RADIO_PARAMS search, out IntPtr radio);
        [DllImport("bthprops.cpl")]
        private static extern bool BluetoothFindRadioClose(IntPtr find);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(IntPtr device, uint code, ref long input, int inputSize,
            IntPtr output, int outputSize, out int returned, IntPtr overlapped);
        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        public static List<PairedDevice> Paired()
        {
            List<PairedDevice> all = new List<PairedDevice>();
            BLUETOOTH_DEVICE_SEARCH_PARAMS search = new BLUETOOTH_DEVICE_SEARCH_PARAMS();
            search.dwSize = Marshal.SizeOf(typeof(BLUETOOTH_DEVICE_SEARCH_PARAMS));
            search.fReturnAuthenticated = 1;
            search.fReturnRemembered = 1;
            BLUETOOTH_DEVICE_INFO info = NewInfo();
            IntPtr find = BluetoothFindFirstDevice(ref search, ref info);
            if (find == IntPtr.Zero) return all;
            try
            {
                do
                {
                    PairedDevice d = new PairedDevice();
                    d.Address = info.Address;
                    d.Name = info.szName;
                    d.Connected = info.fConnected != 0;
                    d.IsPhone = ((info.ulClassofDevice >> 8) & 0x1F) == 2;
                    all.Add(d);
                    info = NewInfo();
                }
                while (BluetoothFindNextDevice(find, ref info));
            }
            finally { BluetoothFindDeviceClose(find); }
            return all;
        }

        private static BLUETOOTH_DEVICE_INFO NewInfo()
        {
            BLUETOOTH_DEVICE_INFO info = new BLUETOOTH_DEVICE_INFO();
            info.dwSize = Marshal.SizeOf(typeof(BLUETOOTH_DEVICE_INFO));
            return info;
        }

        /// <summary>Drops the whole Bluetooth link to a device, whatever is using it.</summary>
        public static bool DropLink(long address)
        {
            BLUETOOTH_FIND_RADIO_PARAMS p = new BLUETOOTH_FIND_RADIO_PARAMS();
            p.dwSize = Marshal.SizeOf(typeof(BLUETOOTH_FIND_RADIO_PARAMS));
            IntPtr radio;
            IntPtr find = BluetoothFindFirstRadio(ref p, out radio);
            if (find == IntPtr.Zero) return false;
            try
            {
                int returned;
                bool ok = DeviceIoControl(radio, IOCTL_BTH_DISCONNECT_DEVICE, ref address, 8, IntPtr.Zero, 0, out returned, IntPtr.Zero);
                Log.Write("drop link: " + (ok ? "ok" : "error " + Marshal.GetLastWin32Error()));
                return ok;
            }
            finally
            {
                CloseHandle(radio);
                BluetoothFindRadioClose(find);
            }
        }
    }
}
