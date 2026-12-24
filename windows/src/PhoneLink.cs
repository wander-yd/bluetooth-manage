using System;
using System.ComponentModel;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace EarSwitch
{
    /// <summary>SOCKADDR_BTH: a Bluetooth address plus a service id or a channel.</summary>
    public class BluetoothEndPoint : EndPoint
    {
        public const int Size = 30;
        public const int AnyPort = -1;
        public readonly long Address;
        public readonly Guid Service;
        public readonly int Port;

        public BluetoothEndPoint(long address, Guid service, int port)
        {
            Address = address;
            Service = service;
            Port = port;
        }

        public override AddressFamily AddressFamily { get { return (AddressFamily)32; } }

        public byte[] ToBytes()
        {
            byte[] b = new byte[Size];
            b[0] = 32;
            BitConverter.GetBytes(Address).CopyTo(b, 2);
            Service.ToByteArray().CopyTo(b, 10);
            BitConverter.GetBytes(Port).CopyTo(b, 26);
            return b;
        }

        public override SocketAddress Serialize()
        {
            SocketAddress s = new SocketAddress(AddressFamily, Size);
            byte[] b = ToBytes();
            for (int i = 2; i < Size; i++) s[i] = b[i];
            return s;
        }

        public override EndPoint Create(SocketAddress s)
        {
            byte[] b = new byte[Size];
            for (int i = 0; i < Size && i < s.Size; i++) b[i] = s[i];
            byte[] guid = new byte[16];
            Array.Copy(b, 10, guid, 0, 16);
            return new BluetoothEndPoint(BitConverter.ToInt64(b, 2), new Guid(guid), BitConverter.ToInt32(b, 26));
        }
    }

    public static class Bluetooth
    {
        public static Socket NewSocket()
        {
            Socket s = new Socket((AddressFamily)32, SocketType.Stream, (ProtocolType)3);
            // SOL_RFCOMM: SO_BTH_AUTHENTICATE and SO_BTH_ENCRYPT. Only paired devices get through.
            s.SetSocketOption((SocketOptionLevel)3, unchecked((SocketOptionName)(int)0x80000001), 1);
            s.SetSocketOption((SocketOptionLevel)3, (SocketOptionName)2, 1);
            return s;
        }

        /// <summary>Reads one line, byte by byte so that nothing past it is taken.</summary>
        public static string ReadLine(Stream stream)
        {
            MemoryStream line = new MemoryStream();
            while (true)
            {
                int b = stream.ReadByte();
                if (b < 0)
                {
                    if (line.Length == 0) throw new EndOfStreamException("closed without an answer");
                    break;
                }
                if (b == '\n') break;
                if (line.Length >= Protocol.MaxLine) throw new InvalidDataException("line too long");
                line.WriteByte((byte)b);
            }
            return Encoding.UTF8.GetString(line.ToArray()).TrimEnd('\r');
        }

        public static void WriteLine(Stream stream, string line)
        {
            byte[] b = Encoding.UTF8.GetBytes(line + "\n");
            stream.Write(b, 0, b.Length);
            stream.Flush();
        }
    }

    /// <summary>Calls the phone app.</summary>
    public class PhoneClient : IPhoneLink
    {
        private readonly Func<long> phoneAddress;

        public PhoneClient(Func<long> phoneAddress) { this.phoneAddress = phoneAddress; }

        public string Request(string line)
        {
            long address = phoneAddress();
            if (address == 0) throw new InvalidOperationException("no phone chosen");
            using (Socket s = Bluetooth.NewSocket())
            {
                s.ReceiveTimeout = 40000;
                s.SendTimeout = 10000;
                s.Connect(new BluetoothEndPoint(address, Protocol.PhoneService, 0));
                using (NetworkStream stream = new NetworkStream(s))
                {
                    Bluetooth.WriteLine(stream, line);
                    string answer = Bluetooth.ReadLine(stream);
                    Log.Write("phone " + line + " -> " + answer);
                    return answer;
                }
            }
        }
    }

    /// <summary>Waits for the phone app's requests and answers them.</summary>
    public class LaptopServer
    {
        private readonly Func<string, long, string> answer;
        private volatile Socket listener;
        public volatile string Problem = "正在啟動";

        /// <param name="answer">Takes the request line and the caller's address, returns the answer line.</param>
        public LaptopServer(Func<string, long, string> answer) { this.answer = answer; }

        public void Start()
        {
            Thread t = new Thread(Run);
            t.IsBackground = true;
            t.Start();
        }

        /// <summary>Opens the service again, for example after the laptop slept.</summary>
        public void Restart()
        {
            Socket s = listener;
            if (s != null) s.Close();
        }

        private void Run()
        {
            string lastProblem = null;
            while (true)
            {
                try
                {
                    using (Socket s = Bluetooth.NewSocket())
                    {
                        s.Bind(new BluetoothEndPoint(0, Guid.Empty, BluetoothEndPoint.AnyPort));
                        s.Listen(2);
                        Advertise((BluetoothEndPoint)s.LocalEndPoint);
                        listener = s;
                        Problem = null;
                        lastProblem = null;
                        Log.Write("listening");
                        while (true)
                        {
                            Socket client = s.Accept();
                            ThreadPool.QueueUserWorkItem(delegate { Serve(client); });
                        }
                    }
                }
                catch (Exception e)
                {
                    if (!(e is SocketException || e is ObjectDisposedException || e is Win32Exception)) Log.Write(e.ToString());
                    Problem = "電腦藍牙沒有開啟或無法使用";
                    if (e.Message != lastProblem) Log.Write("listener: " + e.Message);
                    lastProblem = e.Message;
                }
                listener = null;
                Thread.Sleep(3000);
            }
        }

        private void Serve(Socket client)
        {
            try
            {
                using (client)
                {
                    client.ReceiveTimeout = 10000;
                    client.SendTimeout = 10000;
                    long from = ((BluetoothEndPoint)client.RemoteEndPoint).Address;
                    using (NetworkStream stream = new NetworkStream(client))
                    {
                        string line = Bluetooth.ReadLine(stream);
                        string reply = answer(line, from);
                        Log.Write("asked " + line + " -> " + reply);
                        Bluetooth.WriteLine(stream, reply);
                        // Let the phone close first, so the answer isn't cut off.
                        try { stream.ReadByte(); } catch (IOException) { }
                    }
                }
            }
            catch (Exception e) { Log.Write("serve: " + e.Message); }
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct SOCKET_ADDRESS { public IntPtr Address; public int Length; }

        [StructLayout(LayoutKind.Sequential)]
        public struct CSADDR_INFO
        {
            public SOCKET_ADDRESS Local;
            public SOCKET_ADDRESS Remote;
            public int SocketType;
            public int Protocol;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct WSAQUERYSET
        {
            public int dwSize;
            [MarshalAs(UnmanagedType.LPWStr)] public string ServiceInstanceName;
            public IntPtr ServiceClassId;
            public IntPtr Version;
            [MarshalAs(UnmanagedType.LPWStr)] public string Comment;
            public int NameSpace;
            public IntPtr NSProviderId;
            public IntPtr Context;
            public int NumberOfProtocols;
            public IntPtr Protocols;
            public IntPtr QueryString;
            public int NumberOfCsAddrs;
            public IntPtr CsAddrs;
            public int OutputFlags;
            public IntPtr Blob;
        }

        [DllImport("ws2_32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int WSASetServiceW(ref WSAQUERYSET query, int operation, int flags);

        /// <summary>Publishes the service id, so that the phone can find the channel. Windows removes it when the program ends.</summary>
        private static void Advertise(BluetoothEndPoint local)
        {
            byte[] address = local.ToBytes();
            IntPtr addressMemory = Marshal.AllocHGlobal(address.Length);
            IntPtr serviceMemory = Marshal.AllocHGlobal(16);
            IntPtr infoMemory = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(CSADDR_INFO)));
            try
            {
                Marshal.Copy(address, 0, addressMemory, address.Length);
                Marshal.Copy(EarSwitch.Protocol.LaptopService.ToByteArray(), 0, serviceMemory, 16);
                CSADDR_INFO info = new CSADDR_INFO();
                info.Local.Address = addressMemory;
                info.Local.Length = address.Length;
                info.Remote = info.Local;
                info.SocketType = 1;
                info.Protocol = 3;
                Marshal.StructureToPtr(info, infoMemory, false);
                WSAQUERYSET query = new WSAQUERYSET();
                query.dwSize = Marshal.SizeOf(typeof(WSAQUERYSET));
                query.ServiceInstanceName = "EarSwitch";
                query.ServiceClassId = serviceMemory;
                query.NameSpace = 16;
                query.NumberOfCsAddrs = 1;
                query.CsAddrs = infoMemory;
                if (WSASetServiceW(ref query, 0, 0) != 0) throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            finally
            {
                Marshal.FreeHGlobal(addressMemory);
                Marshal.FreeHGlobal(serviceMemory);
                Marshal.FreeHGlobal(infoMemory);
            }
        }
    }
}
