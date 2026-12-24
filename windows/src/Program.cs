using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("耳機切換")]
[assembly: AssemblyProduct("耳機切換")]
[assembly: AssemblyVersion("2.0.0.0")]

namespace EarSwitch
{
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length > 0) return CommandLine(args);
            bool first;
            using (Mutex mutex = new Mutex(true, "Local\\EarSwitch", out first))
            {
                if (!first)
                {
                    MessageBox.Show("耳機切換已經在執行，請看螢幕右下角的耳機圖示。", "耳機切換");
                    return 0;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Log.Write("start");
                Application.Run(new Tray());
                GC.KeepAlive(mutex);
            }
            return 0;
        }

        /// <summary>
        /// For checking without the tray: --list FILE writes what the program sees and changes nothing;
        /// --connect MAC FILE and --disconnect MAC FILE do one step. The program has no console, hence the file.
        /// </summary>
        private static int CommandLine(string[] args)
        {
            AudioDevices audio = new AudioDevices();
            StringBuilder text = new StringBuilder();
            string file = args[args.Length - 1];
            long mac;
            if (args[0] == "--list" && args.Length == 2)
            {
                foreach (PairedDevice d in Radio.Paired())
                    text.AppendLine("paired " + Protocol.FormatMac(d.Address) + " connected=" + d.Connected + " phone=" + d.IsPhone + " " + d.Name);
                foreach (Headphones h in audio.List())
                    text.AppendLine("headphones " + Protocol.FormatMac(h.Address) + " connected=" + h.Connected + " " + h.Name);
            }
            else if (args.Length == 3 && Protocol.TryParseMac(args[1], out mac) && (args[0] == "--connect" || args[0] == "--disconnect"))
                text.AppendLine((args[0] == "--connect" ? audio.Connect(mac) : audio.Disconnect(mac)) ?? "OK");
            else return 2;
            File.WriteAllText(file, text.ToString(), Encoding.UTF8);
            return 0;
        }
    }

    public class Tray : ApplicationContext
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private readonly string phoneFile = Path.Combine(Log.Folder, "phone.txt");
        private readonly NotifyIcon icon;
        private readonly ContextMenuStrip menu = new ContextMenuStrip();
        private readonly AudioDevices audio = new AudioDevices();
        private readonly Switcher switcher;
        private readonly LaptopServer server;
        private readonly SynchronizationContext ui;
        private readonly object busy = new object();
        private long phone;

        public Tray()
        {
            ui = new WindowsFormsSynchronizationContext();
            phone = LoadPhone();
            switcher = new Switcher(audio, new PhoneClient(delegate { return CurrentPhone(); }));
            server = new LaptopServer(Answer);
            icon = new NotifyIcon();
            icon.Icon = DrawIcon();
            icon.Text = "耳機切換";
            icon.ContextMenuStrip = menu;
            icon.Visible = true;
            // An empty menu never opens, so there is always at least one line in it.
            menu.Items.Add("…");
            menu.Opening += delegate { FillMenu(); };
            icon.MouseClick += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) return;
                // The way NotifyIcon opens its own menu, so that a click elsewhere closes it again.
                typeof(NotifyIcon).GetMethod("ShowContextMenu", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(icon, null);
            };
            SystemEvents.PowerModeChanged += delegate(object sender, PowerModeChangedEventArgs e)
            {
                if (e.Mode == PowerModes.Resume) server.Restart();
            };
            server.Start();
            Show("已在右下角執行。按耳機圖示就可以切換。", true);
        }

        private void FillMenu()
        {
            menu.Items.Clear();
            List<Headphones> all;
            List<PairedDevice> paired;
            try
            {
                all = audio.List();
                paired = Radio.Paired();
            }
            catch (Exception e)
            {
                Log.Write(e.ToString());
                all = new List<Headphones>();
                paired = new List<PairedDevice>();
            }
            if (all.Count == 0) AddLabel("找不到已配對的藍牙耳機");
            foreach (Headphones h in all)
            {
                Headphones chosen = h;
                AddLabel(h.Name.Replace("&", "&&") + (h.Connected ? "（連著電腦）" : "（沒連電腦）"));
                Add("　切到電腦", delegate { Work(delegate(out bool ok) { return switcher.ToLaptop(chosen, out ok); }); });
                Add("　切到手機", delegate { Work(delegate(out bool ok) { return switcher.ToPhone(chosen, out ok); }); });
                if (h.Connected) Add("　只斷開電腦", delegate
                {
                    Work(delegate(out bool ok)
                    {
                        string error = audio.Disconnect(chosen.Address);
                        ok = error == null;
                        return error ?? chosen.Name + " 已從電腦斷開";
                    });
                });
                menu.Items.Add(new ToolStripSeparator());
            }

            ToolStripMenuItem phones = new ToolStripMenuItem("我的手機");
            long current = CurrentPhone();
            foreach (PairedDevice d in paired)
            {
                if (!d.IsPhone && d.Address != current) continue;
                long address = d.Address;
                ToolStripMenuItem item = new ToolStripMenuItem(d.Name.Replace("&", "&&"));
                item.Checked = address == current;
                item.Click += delegate { SavePhone(address); };
                phones.DropDownItems.Add(item);
            }
            if (phones.DropDownItems.Count == 0)
                phones.DropDownItems.Add(new ToolStripMenuItem("請先在 Windows 藍牙設定配對手機") { Enabled = false });
            menu.Items.Add(phones);
            if (server.Problem != null) AddLabel("手機暫時不能控制：" + server.Problem);

            ToolStripMenuItem startup = new ToolStripMenuItem("開機時自動執行");
            startup.Checked = StartsWithWindows();
            startup.Click += delegate { SetStartsWithWindows(!StartsWithWindows()); };
            menu.Items.Add(startup);
            Add("打開記錄", delegate { if (File.Exists(Log.FilePath)) Process.Start("notepad.exe", "\"" + Log.FilePath + "\""); });
            Add("結束", delegate
            {
                icon.Visible = false;
                ExitThread();
            });
        }

        private void AddLabel(string text) { menu.Items.Add(new ToolStripMenuItem(text) { Enabled = false }); }
        private void Add(string text, EventHandler click) { menu.Items.Add(new ToolStripMenuItem(text, null, click)); }

        private delegate string Job(out bool ok);

        private void Work(Job job)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                if (!Monitor.TryEnter(busy))
                {
                    Show("上一個動作還沒完成，請稍等。", false);
                    return;
                }
                bool ok = false;
                string text;
                try { text = job(out ok); }
                catch (Exception e)
                {
                    Log.Write(e.ToString());
                    text = "出現問題：" + e.Message;
                }
                finally { Monitor.Exit(busy); }
                Show(text, ok);
            });
        }

        /// <summary>Answers the phone. A phone that calls is the one the menu should talk to.</summary>
        private string Answer(string line, long from)
        {
            if (from != Interlocked.Read(ref phone)) SavePhone(from);
            bool changes = line.StartsWith("CONNECT ") || line.StartsWith("DISCONNECT ");
            if (!changes) return Protocol.Answer(line, audio);
            // Never wait here: the laptop may itself be waiting for an answer from the phone.
            if (!Monitor.TryEnter(busy)) return "ERR 電腦正在處理上一個動作";
            try { return Protocol.Answer(line, audio); }
            catch (Exception e)
            {
                Log.Write(e.ToString());
                return "ERR 電腦出現問題";
            }
            finally { Monitor.Exit(busy); }
        }

        private void Show(string text, bool ok)
        {
            Log.Write("show: " + text);
            ui.Post(delegate { icon.ShowBalloonTip(4000, "耳機切換", text, ok ? ToolTipIcon.Info : ToolTipIcon.Warning); }, null);
        }

        private long CurrentPhone()
        {
            long saved = Interlocked.Read(ref phone);
            if (saved != 0) return saved;
            // With several phones paired, guessing could move the headphones to the wrong one.
            long only = 0;
            foreach (PairedDevice d in Radio.Paired())
            {
                if (!d.IsPhone) continue;
                if (only != 0) return 0;
                only = d.Address;
            }
            return only;
        }

        private long LoadPhone()
        {
            long address = 0;
            try { if (File.Exists(phoneFile)) Protocol.TryParseMac(File.ReadAllText(phoneFile).Trim(), out address); }
            catch (IOException) { }
            return address;
        }

        private void SavePhone(long address)
        {
            Interlocked.Exchange(ref phone, address);
            try
            {
                Directory.CreateDirectory(Log.Folder);
                File.WriteAllText(phoneFile, Protocol.FormatMac(address));
            }
            catch (IOException e) { Log.Write("save phone: " + e.Message); }
        }

        private static string RunCommand { get { return "\"" + Application.ExecutablePath + "\""; } }

        private static bool StartsWithWindows()
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey))
                return key != null && (key.GetValue("EarSwitch") as string) == RunCommand;
        }

        private static void SetStartsWithWindows(bool on)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) key.SetValue("EarSwitch", RunCommand);
                else key.DeleteValue("EarSwitch", false);
            }
        }

        private static Icon DrawIcon()
        {
            using (Bitmap b = new Bitmap(32, 32))
            {
                using (Graphics g = Graphics.FromImage(b))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (Brush back = new SolidBrush(Color.FromArgb(37, 99, 235))) g.FillEllipse(back, 0, 0, 31, 31);
                    using (Pen band = new Pen(Color.White, 3)) g.DrawArc(band, 8, 7, 15, 17, 180, 180);
                    g.FillRectangle(Brushes.White, 6, 15, 5, 9);
                    g.FillRectangle(Brushes.White, 20, 15, 5, 9);
                }
                return Icon.FromHandle(b.GetHicon());
            }
        }
    }
}
