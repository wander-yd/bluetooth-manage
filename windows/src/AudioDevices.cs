using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;

namespace EarSwitch
{
    /// <summary>
    /// Connects and disconnects Bluetooth headphones the way the Windows sound settings do: by sending
    /// KSPROPERTY_ONESHOT_RECONNECT / _DISCONNECT to the Bluetooth audio driver behind each sound device.
    /// The driver only says that it will try, so the result is read back from the state of the sound devices.
    /// </summary>
    public class AudioDevices : IHeadphoneControl
    {
        private const int ReconnectId = 0;
        private const int DisconnectId = 1;
        private const int StateActive = 1;
        private const int StateUnplugged = 8;
        private static readonly Guid BtAudioSet = new Guid("7FA06C40-B8F6-4C7E-8556-E8C33A12E54D");

        private class Endpoint
        {
            public long Address;
            public Guid Container;
            public bool Active;
            public string FriendlyName;
            public string FilterId;
        }

        public List<Headphones> List()
        {
            Dictionary<long, Headphones> found = new Dictionary<long, Headphones>();
            foreach (Endpoint e in Endpoints())
            {
                Headphones h;
                if (!found.TryGetValue(e.Address, out h))
                {
                    h = new Headphones();
                    h.Address = e.Address;
                    h.Name = e.FriendlyName;
                    found[e.Address] = h;
                }
                h.Connected |= e.Active;
            }
            List<Headphones> all = new List<Headphones>();
            foreach (PairedDevice d in Radio.Paired())
            {
                Headphones h;
                // A phone paired with the laptop can show up as a sound device too. It is not headphones.
                if (d.IsPhone || !found.TryGetValue(d.Address, out h)) continue;
                if (!string.IsNullOrEmpty(d.Name)) h.Name = d.Name;
                all.Add(h);
            }
            return all;
        }

        public string Connect(long address)
        {
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                if (HasSound(address)) return null;
                if (!Send(address, ReconnectId)) return "電腦找不到這副耳機，請先在 Windows 配對";
                if (WaitForSound(address, 7000)) return null;
                Log.Write("connect attempt " + attempt + " did not take");
            }
            return "電腦連不上耳機，請確認耳機已開機、在附近，而且沒有被其他裝置佔用";
        }

        public string Disconnect(long address)
        {
            bool sent = Send(address, DisconnectId);
            if (sent && WaitForDisconnect(address, 4000) && WaitForLinkDown(address, 2000)) return null;
            // Something other than sound still holds the link, or the driver ignored the request.
            if (!LinkUp(address) && !IsConnected(address)) return null;
            Radio.DropLink(address);
            if (WaitForDisconnect(address, 4000)) return null;
            return "電腦無法斷開耳機";
        }

        private static bool LinkUp(long address)
        {
            foreach (PairedDevice d in Radio.Paired())
                if (d.Address == address) return d.Connected;
            return false;
        }

        private static bool WaitForLinkDown(long address, int milliseconds)
        {
            Stopwatch clock = Stopwatch.StartNew();
            while (LinkUp(address))
            {
                if (clock.ElapsedMilliseconds > milliseconds) return false;
                Thread.Sleep(200);
            }
            return true;
        }

        private static bool IsConnected(long address)
        {
            foreach (Endpoint e in Endpoints())
                if (e.Address == address && e.Active) return true;
            return false;
        }

        /// <summary>Whether music would play: the hands-free side alone is not enough.</summary>
        private static bool HasSound(long address)
        {
            foreach (Endpoint e in Endpoints())
                if (e.Address == address && e.Active && !e.FilterId.ToLowerInvariant().Contains("bthhfenum")) return true;
            return false;
        }

        private static bool WaitForSound(long address, int milliseconds)
        {
            Stopwatch clock = Stopwatch.StartNew();
            while (!HasSound(address))
            {
                if (clock.ElapsedMilliseconds > milliseconds) return false;
                Thread.Sleep(250);
            }
            return true;
        }

        private static bool WaitForDisconnect(long address, int milliseconds)
        {
            Stopwatch clock = Stopwatch.StartNew();
            while (IsConnected(address))
            {
                if (clock.ElapsedMilliseconds > milliseconds) return false;
                Thread.Sleep(250);
            }
            return true;
        }

        private static bool Send(long address, int propertyId)
        {
            bool any = false;
            IMMDeviceEnumerator devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            HashSet<string> done = new HashSet<string>();
            foreach (Endpoint e in Endpoints())
            {
                if (e.Address != address || !done.Add(e.FilterId)) continue;
                any = true;
                try
                {
                    IMMDevice filter;
                    Check(devices.GetDevice(e.FilterId, out filter));
                    object control;
                    Guid iid = typeof(IKsControl).GUID;
                    Check(filter.Activate(ref iid, 23, IntPtr.Zero, out control));
                    KSPROPERTY property = new KSPROPERTY();
                    property.Set = BtAudioSet;
                    property.Id = propertyId;
                    property.Flags = 1; // KSPROPERTY_TYPE_GET
                    int returned;
                    int hr = ((IKsControl)control).KsProperty(ref property, Marshal.SizeOf(typeof(KSPROPERTY)),
                        IntPtr.Zero, 0, out returned);
                    Log.Write((propertyId == ReconnectId ? "reconnect " : "disconnect ") + e.FilterId + ": 0x" + hr.ToString("X8"));
                }
                catch (COMException x) { Log.Write("send: " + x.Message); }
                catch (InvalidCastException x) { Log.Write("send: " + x.Message); }
            }
            return any;
        }

        private static List<Endpoint> Endpoints()
        {
            List<Endpoint> all = new List<Endpoint>();
            IMMDeviceEnumerator devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            IMMDeviceCollection collection;
            Check(devices.EnumAudioEndpoints(2, StateActive | StateUnplugged, out collection));
            int count;
            Check(collection.GetCount(out count));
            for (int i = 0; i < count; i++)
            {
                try
                {
                    IMMDevice device;
                    Check(collection.Item(i, out device));
                    object o;
                    Guid iid = typeof(IDeviceTopology).GUID;
                    Check(device.Activate(ref iid, 23, IntPtr.Zero, out o));
                    IConnector connector;
                    Check(((IDeviceTopology)o).GetConnector(0, out connector));
                    string filterId;
                    if (connector.GetDeviceIdConnectedTo(out filterId) != 0 || filterId == null) continue;
                    if (!IsBluetooth(filterId)) continue;

                    IPropertyStore store;
                    Check(device.OpenPropertyStore(0, out store));
                    Endpoint e = new Endpoint();
                    e.FilterId = filterId;
                    e.Container = ReadGuid(store, new Guid("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c"), 2);
                    e.Address = AddressFrom(filterId, e.Container);
                    e.FriendlyName = ReadString(store, new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 14) ?? "藍牙耳機";
                    int state;
                    Check(device.GetState(out state));
                    e.Active = state == StateActive;
                    all.Add(e);
                }
                catch (COMException x) { Log.Write("endpoint " + i + ": " + x.Message); }
                catch (InvalidCastException x) { Log.Write("endpoint " + i + ": " + x.Message); }
            }
            // The hands-free side often has no address of its own, but shares its container id with the stereo side.
            Dictionary<Guid, long> addresses = new Dictionary<Guid, long>();
            foreach (Endpoint e in all)
                if (e.Address != 0 && e.Container != Guid.Empty) addresses[e.Container] = e.Address;
            foreach (Endpoint e in all)
                if (e.Address == 0 && !addresses.TryGetValue(e.Container, out e.Address))
                    Log.Write("no address for " + e.FilterId);
            all.RemoveAll(delegate(Endpoint e) { return e.Address == 0; });
            return all;
        }

        public static bool IsBluetooth(string filterId)
        {
            return Regex.IsMatch(filterId, @"\\\\\?\\bth", RegexOptions.IgnoreCase);
        }

        /// <summary>
        /// The headphones' address. The stereo driver has it in its device path; the hands-free one does not,
        /// but on some computers Windows gives the device a container id that ends in its address.
        /// </summary>
        public static long AddressFrom(string filterId, Guid container)
        {
            Match m = Regex.Match(filterId, "&([0-9a-f]{12})_c[0-9a-f]{8}", RegexOptions.IgnoreCase);
            if (m.Success) return Convert.ToInt64(m.Groups[1].Value, 16);
            m = Regex.Match(container.ToString(), "^00000000-0000-0000-ffff-([0-9a-f]{12})$", RegexOptions.IgnoreCase);
            return m.Success ? Convert.ToInt64(m.Groups[1].Value, 16) : 0;
        }

        private static string ReadString(IPropertyStore store, Guid format, int id)
        {
            PROPVARIANT v = Read(store, format, id);
            try { return v.Type == 31 ? Marshal.PtrToStringUni(v.Pointer) : null; }
            finally { PropVariantClear(ref v); }
        }

        private static Guid ReadGuid(IPropertyStore store, Guid format, int id)
        {
            PROPVARIANT v = Read(store, format, id);
            try { return v.Type == 72 ? (Guid)Marshal.PtrToStructure(v.Pointer, typeof(Guid)) : Guid.Empty; }
            finally { PropVariantClear(ref v); }
        }

        private static PROPVARIANT Read(IPropertyStore store, Guid format, int id)
        {
            PROPERTYKEY key = new PROPERTYKEY();
            key.Format = format;
            key.Id = id;
            PROPVARIANT v;
            Check(store.GetValue(ref key, out v));
            return v;
        }

        private static void Check(int hr)
        {
            if (hr < 0) throw new COMException("0x" + hr.ToString("X8"), hr);
        }

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PROPVARIANT v);

        [StructLayout(LayoutKind.Sequential)]
        private struct KSPROPERTY { public Guid Set; public int Id; public int Flags; }

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct PROPERTYKEY { public Guid Format; public int Id; }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROPVARIANT
        {
            public ushort Type;
            private ushort r1, r2, r3;
            public IntPtr Pointer;
            private IntPtr rest;
        }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int flow, int stateMask, out IMMDeviceCollection devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
            [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int Item(int index, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
            [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
            [PreserveSig] int GetState(out int state);
        }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int GetAt(int index, out PROPERTYKEY key);
            [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
        }

        [ComImport, Guid("2A07407E-6497-4A18-9787-32F79BD0D98F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDeviceTopology
        {
            [PreserveSig] int GetConnectorCount(out int count);
            [PreserveSig] int GetConnector(int index, out IConnector connector);
        }

        [ComImport, Guid("9C2C4058-23F5-41DE-877A-DF3AF236A09E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IConnector
        {
            [PreserveSig] int GetConnectorType(out int type);
            [PreserveSig] int GetDataFlow(out int flow);
            [PreserveSig] int ConnectTo(IConnector other);
            [PreserveSig] int Disconnect();
            [PreserveSig] int IsConnected(out int connected);
            [PreserveSig] int GetConnectedTo(out IConnector other);
            [PreserveSig] int GetConnectorIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
            [PreserveSig] int GetDeviceIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
        }

        [ComImport, Guid("28F54685-06FD-11D2-B27A-00A0C9223196"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IKsControl
        {
            [PreserveSig] int KsProperty(ref KSPROPERTY property, int propertyLength, IntPtr data, int dataLength, out int returned);
        }
    }
}
