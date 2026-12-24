using System;
using System.Collections.Generic;
using System.Threading;

namespace EarSwitch
{
    public class Phone
    {
        public long Address;
        public string Name;
    }

    /// <summary>Sends one request line to a phone and returns its answer. Throws when the phone can't be reached.</summary>
    public interface IPhoneLink
    {
        string Request(long phone, string line);
    }

    /// <summary>The order of steps for moving headphones between the laptop and the phones. Each method returns the text to show.</summary>
    public class Switcher
    {
        private const int ReleaseLimit = 15000;
        private readonly IHeadphoneControl local;
        private readonly IPhoneLink link;
        private readonly Func<List<Phone>> phones;

        public Switcher(IHeadphoneControl local, IPhoneLink link, Func<List<Phone>> phones)
        {
            this.local = local;
            this.link = link;
            this.phones = phones;
        }

        public string ToLaptop(Headphones h, out bool ok)
        {
            // Phones may be off or away, and then they aren't holding the headphones, so carry on without them.
            string phoneProblems = StartRelease(h.Address, 0)();
            string error = local.Connect(h.Address);
            ok = error == null;
            return ok ? h.Name + " 已連到電腦" : error + phoneProblems;
        }

        public string ToPhone(Headphones h, Phone to, out bool ok)
        {
            // Check first: with no phone to take over, letting go would only leave the headphones unconnected.
            ok = false;
            string problem = Ask(to.Address, "PING");
            if (problem != null) return "沒有切換。" + to.Name + "：" + problem;
            Func<string> others = StartRelease(h.Address, to.Address);
            string error = local.Disconnect(h.Address);
            string otherProblems = others();
            if (error != null) return error;
            problem = Ask(to.Address, "CONNECT " + Protocol.FormatMac(h.Address));
            if (problem != null) return "電腦已斷開，但 " + to.Name + " 沒連上：" + problem + otherProblems;
            ok = true;
            return h.Name + " 已切到 " + to.Name;
        }

        /// <summary>Answers a request from a phone. Phones only know the laptop, so the laptop passes the release on to the other phones.</summary>
        public string Answer(string line, long from)
        {
            string[] words = (line ?? "").Trim().Split(' ');
            long mac;
            if (words.Length != 2 || !Protocol.TryParseMac(words[1], out mac)) return Protocol.Answer(line, local);
            if (words[0] == "RELEASE")
            {
                Func<string> others = StartRelease(mac, from);
                string answer = Protocol.Answer("DISCONNECT " + words[1], local);
                others();
                return answer;
            }
            if (words[0] == "CONNECT") StartRelease(mac, from)();
            return Protocol.Answer(line, local);
        }

        /// <summary>
        /// Asks every phone but one to let go, all at once because an absent phone takes seconds to give up on.
        /// The returned function waits for them and gives the problems as extra lines, or an empty text.
        /// </summary>
        private Func<string> StartRelease(long mac, long except)
        {
            List<Thread> threads = new List<Thread>();
            List<string> problems = new List<string>();
            foreach (Phone phone in phones())
            {
                if (phone.Address == except) continue;
                Phone p = phone;
                Thread t = new Thread(delegate()
                {
                    string problem = Ask(p.Address, "DISCONNECT " + Protocol.FormatMac(mac));
                    if (problem != null) lock (problems) problems.Add("\n" + p.Name + "：" + problem);
                });
                t.IsBackground = true;
                t.Start();
                threads.Add(t);
            }
            return delegate
            {
                DateTime end = DateTime.UtcNow.AddMilliseconds(ReleaseLimit);
                foreach (Thread t in threads) t.Join(Math.Max(0, (int)(end - DateTime.UtcNow).TotalMilliseconds));
                lock (problems) return string.Concat(problems);
            };
        }

        private string Ask(long phone, string line)
        {
            try
            {
                string answer = link.Request(phone, line);
                if (answer == "OK" || answer.StartsWith("OK\t")) return null;
                return answer.StartsWith("ERR ") ? answer.Substring(4) : "回覆不正確";
            }
            catch (Exception e)
            {
                Log.Write("phone " + Protocol.FormatMac(phone) + " " + line + ": " + e.Message);
                return "聯絡不到（請確認手機藍牙已開、App 正在執行）";
            }
        }
    }
}
