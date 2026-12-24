using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace EarSwitch
{
    /// <summary>
    /// What the phone and the laptop say to each other over Bluetooth RFCOMM.
    /// One UTF-8 line asks, one line answers:
    ///   PING              -> OK
    ///   LIST              -> OK [TAB MAC=1|0]...   (1 = headphones connected on this side)
    ///   CONNECT MAC       -> OK | ERR reason
    ///   DISCONNECT MAC    -> OK | ERR reason
    ///   RELEASE MAC       -> OK | ERR reason   (laptop only: disconnect here and on the other phones)
    /// The Android copy is android/src/app/earswitch/Protocol.java; keep them the same.
    /// </summary>
    public static class Protocol
    {
        public static readonly Guid LaptopService = new Guid("6f0f3b52-8f0e-4a53-9d5c-3c1a7be0e001");
        public static readonly Guid PhoneService = new Guid("6f0f3b52-8f0e-4a53-9d5c-3c1a7be0e002");
        public const int MaxLine = 4096;

        public static string FormatMac(long address)
        {
            string hex = (address & 0xFFFFFFFFFFFFL).ToString("X12");
            string[] parts = new string[6];
            for (int i = 0; i < 6; i++) parts[i] = hex.Substring(i * 2, 2);
            return string.Join(":", parts);
        }

        public static bool TryParseMac(string text, out long address)
        {
            address = 0;
            if (text == null || !Regex.IsMatch(text, "^([0-9A-Fa-f]{2}:){5}[0-9A-Fa-f]{2}$")) return false;
            address = Convert.ToInt64(text.Replace(":", ""), 16);
            return true;
        }

        public static string FormatList(IEnumerable<Headphones> all)
        {
            string line = "OK";
            foreach (Headphones h in all) line += "\t" + FormatMac(h.Address) + "=" + (h.Connected ? "1" : "0");
            return line;
        }

        /// <summary>Answers one request line using the given headphone control.</summary>
        public static string Answer(string line, IHeadphoneControl control)
        {
            string[] words = (line ?? "").Trim().Split(' ');
            if (words[0] == "PING") return "OK";
            if (words[0] == "LIST") return FormatList(control.List());
            long mac;
            if (words.Length != 2 || !TryParseMac(words[1], out mac)) return "ERR 看不懂的指令";
            string error;
            if (words[0] == "CONNECT") error = control.Connect(mac);
            else if (words[0] == "DISCONNECT") error = control.Disconnect(mac);
            else return "ERR 看不懂的指令";
            return error == null ? "OK" : "ERR " + error.Replace('\r', ' ').Replace('\n', ' ');
        }
    }

    public class Headphones
    {
        public long Address;
        public string Name;
        public bool Connected;
    }

    /// <summary>Headphones on this computer. Connect and Disconnect return null when it worked, or the reason it did not.</summary>
    public interface IHeadphoneControl
    {
        List<Headphones> List();
        string Connect(long address);
        string Disconnect(long address);
    }
}
