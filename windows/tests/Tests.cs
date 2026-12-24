using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using EarSwitch;

public static class Tests
{
    private static int failed, passed;
    private static void Same(object want, object got, string what)
    {
        if (Equals(want, got)) { passed++; return; }
        failed++;
        Console.WriteLine("FAIL " + what + ": want " + want + ", got " + got);
    }

    private class Fake : IHeadphoneControl, IPhoneLink
    {
        public List<string> Steps = new List<string>();
        public string ConnectError;
        public Dictionary<string, string> Phone = new Dictionary<string, string>();
        public bool PhoneAway;
        public List<Headphones> List()
        {
            return new List<Headphones> { new Headphones { Address = 0x0102030405FF, Connected = true, Name = "a" }, new Headphones { Address = 1, Name = "b" } };
        }
        public string Connect(long a) { lock (Steps) Steps.Add("local connect"); return ConnectError; }
        public string Disconnect(long a) { lock (Steps) Steps.Add("local disconnect"); return null; }
        public string Request(long phone, string line)
        {
            if (PhoneAway) throw new IOException("away");
            string verb = line.Split(' ')[0];
            lock (Steps) Steps.Add("phone" + phone + " " + verb);
            string r;
            return Phone.TryGetValue(verb, out r) ? r : "OK";
        }
    }

    private static readonly Phone first = new Phone { Address = 1, Name = "P1" }, second = new Phone { Address = 2, Name = "P2" };
    private static Switcher Two(Fake f) { return new Switcher(f, f, delegate { return new List<Phone> { first, second }; }); }
    /// <summary>Steps that run at the same time have no fixed order, so compare them sorted.</summary>
    private static string Sorted(Fake f) { f.Steps.Sort(string.CompareOrdinal); return string.Join(",", f.Steps); }

    public static int Main()
    {
        long mac;
        Same("01:02:03:04:05:FF", Protocol.FormatMac(0x0102030405FF), "format mac");
        Same(true, Protocol.TryParseMac("01:02:03:04:05:ff", out mac), "parse mac");
        Same(0x0102030405FFL, mac, "parsed value");
        Same(false, Protocol.TryParseMac("01:02:03:04:05", out mac), "short mac");

        Fake f = new Fake();
        Same("OK", Protocol.Answer("PING", f), "ping");
        Same("OK\t01:02:03:04:05:FF=1\t00:00:00:00:00:01=0", Protocol.Answer("LIST", f), "list");
        Same("OK", Protocol.Answer("DISCONNECT 01:02:03:04:05:FF", f), "disconnect");
        Same("local disconnect", string.Join(",", f.Steps), "disconnect ran");
        f.ConnectError = "a\nb";
        Same("ERR a b", Protocol.Answer("CONNECT 01:02:03:04:05:FF", f), "error on one line");
        Same("ERR 看不懂的指令", Protocol.Answer("CONNECT", f), "no mac");
        Same("ERR 看不懂的指令", Protocol.Answer("FORMAT 01:02:03:04:05:FF", f), "unknown verb");
        Same("ERR 看不懂的指令", Protocol.Answer(null, f), "empty");

        Headphones h = new Headphones { Address = 1, Name = "H" };
        bool ok;
        f = new Fake();
        Two(f).ToLaptop(h, out ok);
        Same("local connect", f.Steps[f.Steps.Count - 1], "to laptop: phones let go first");
        Same("True local connect,phone1 DISCONNECT,phone2 DISCONNECT", ok + " " + Sorted(f), "to laptop");
        f = new Fake { PhoneAway = true };
        Two(f).ToLaptop(h, out ok);
        Same("True local connect", ok + " " + string.Join(",", f.Steps), "to laptop, phone away");
        f = new Fake();
        Two(f).ToPhone(h, first, out ok);
        Same("phone1 PING", f.Steps[0], "to phone: check first");
        Same("phone1 CONNECT", f.Steps[f.Steps.Count - 1], "to phone: connect last");
        Same("True local disconnect,phone1 CONNECT,phone1 PING,phone2 DISCONNECT", ok + " " + Sorted(f), "to phone");
        f = new Fake { PhoneAway = true };
        Two(f).ToPhone(h, first, out ok);
        Same("False ", ok + " " + string.Join(",", f.Steps), "to phone, phone away: laptop keeps them");
        f = new Fake();
        f.Phone["CONNECT"] = "ERR x";
        Same("電腦已斷開，但 P1 沒連上：x", Two(f).ToPhone(h, first, out ok), "phone refused");
        Same(false, ok, "phone refused result");

        f = new Fake();
        Same("OK", Two(f).Answer("RELEASE 01:02:03:04:05:FF", 1), "release");
        Same("local disconnect,phone2 DISCONNECT", Sorted(f), "release reaches the other phone, not the caller");
        f = new Fake();
        Same("OK", Two(f).Answer("CONNECT 01:02:03:04:05:FF", 2), "connect from phone");
        Same("phone1 DISCONNECT,local connect", string.Join(",", f.Steps), "other phone lets go before the laptop connects");
        f = new Fake();
        Two(f).Answer("DISCONNECT 01:02:03:04:05:FF", 1);
        Same("local disconnect", string.Join(",", f.Steps), "plain disconnect leaves the other phone alone");

        string stereo = @"{2}.\\?\bthenum#{0000110b-0000-1000-8000-00805f9b34fb}_vid&0002054c_pid&0d58#7&1a2b3c4d&0&94db56aabbcc_c00000000#{6994ad04-93ef-11d0-a3cc-00a0c9223196}\src";
        string hands = @"{2}.\\?\bthhfenum#bthhfpaudio#8&1234abcd&0&97#{6994ad04-93ef-11d0-a3cc-00a0c9223196}\hfp";
        Same(0x94DB56AABBCCL, AudioDevices.AddressFrom(stereo, Guid.Empty), "address from path");
        Same(0x94DB56AABBCCL, AudioDevices.AddressFrom(hands, new Guid("00000000-0000-0000-ffff-94db56aabbcc")), "address from container");
        Same(0L, AudioDevices.AddressFrom(hands, Guid.NewGuid()), "random container");
        Same(true, AudioDevices.IsBluetooth(hands), "hands-free is bluetooth");
        Same(false, AudioDevices.IsBluetooth(@"{2}.\\?\hdaudio#func_01&ven_10ec"), "speakers are not");

        BluetoothEndPoint e = new BluetoothEndPoint(0x94DB56AABBCC, Protocol.PhoneService, 7);
        BluetoothEndPoint back = (BluetoothEndPoint)new BluetoothEndPoint(0, Guid.Empty, 0).Create(e.Serialize());
        Same(30, e.Serialize().Size, "address size");
        Same(e.Address + "" + e.Service + e.Port, back.Address + "" + back.Service + back.Port, "address round trip");
        // Sizes from the Windows SDK headers for 64-bit.
        Same(560, Marshal.SizeOf(typeof(Radio.BLUETOOTH_DEVICE_INFO)), "BLUETOOTH_DEVICE_INFO");
        Same(40, Marshal.SizeOf(typeof(LaptopServer.CSADDR_INFO)), "CSADDR_INFO");
        Same(120, Marshal.SizeOf(typeof(LaptopServer.WSAQUERYSET)), "WSAQUERYSET");

        MemoryStream m = new MemoryStream(Encoding.UTF8.GetBytes("OK 好\r\nrest"));
        Same("OK 好", Bluetooth.ReadLine(m), "read line");
        Same((int)'r', m.ReadByte(), "nothing past the line is taken");

        Console.WriteLine(passed + " passed, " + failed + " failed");
        return failed == 0 ? 0 : 1;
    }
}
