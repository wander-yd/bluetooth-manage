using System;

namespace EarSwitch
{
    /// <summary>Sends one request line to the phone and returns its answer. Throws when the phone can't be reached.</summary>
    public interface IPhoneLink
    {
        string Request(string line);
    }

    public class NoPhoneChosenException : Exception { }

    /// <summary>The order of steps for moving headphones from one side to the other. Each method returns the text to show.</summary>
    public class Switcher
    {
        private readonly IHeadphoneControl local;
        private readonly IPhoneLink phone;

        public Switcher(IHeadphoneControl local, IPhoneLink phone)
        {
            this.local = local;
            this.phone = phone;
        }

        public string ToLaptop(Headphones h, out bool ok)
        {
            // The phone may be off or away, and then it isn't holding the headphones, so carry on without it.
            string phoneProblem = Ask("DISCONNECT " + Protocol.FormatMac(h.Address));
            string error = local.Connect(h.Address);
            ok = error == null;
            if (ok) return h.Name + " 已連到電腦";
            return error + (phoneProblem == null ? "" : "\n手機：" + phoneProblem);
        }

        public string ToPhone(Headphones h, out bool ok)
        {
            // Check first: with no phone to take over, letting go would only leave the headphones unconnected.
            ok = false;
            string problem = Ask("PING");
            if (problem != null) return "沒有切換。手機：" + problem;
            string error = local.Disconnect(h.Address);
            if (error != null) return error;
            problem = Ask("CONNECT " + Protocol.FormatMac(h.Address));
            if (problem != null) return "電腦已斷開，但手機沒連上：" + problem;
            ok = true;
            return h.Name + " 已切到手機";
        }

        private string Ask(string line)
        {
            try
            {
                string answer = phone.Request(line);
                if (answer == "OK" || answer.StartsWith("OK\t")) return null;
                return answer.StartsWith("ERR ") ? answer.Substring(4) : "回覆不正確";
            }
            catch (NoPhoneChosenException) { return "請先在選單的「我的手機」選擇要用的手機"; }
            catch (Exception e)
            {
                Log.Write("phone " + line + ": " + e.Message);
                return "聯絡不到（請確認手機藍牙已開、App 正在執行）";
            }
        }
    }
}
