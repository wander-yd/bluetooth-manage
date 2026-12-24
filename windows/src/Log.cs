using System;
using System.IO;
using System.Text;

namespace EarSwitch
{
    public static class Log
    {
        private static readonly object Gate = new object();
        public static readonly string Folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EarSwitch");
        public static readonly string FilePath = Path.Combine(Folder, "log.txt");

        public static void Write(string text)
        {
            lock (Gate)
            {
                try
                {
                    Directory.CreateDirectory(Folder);
                    FileInfo f = new FileInfo(FilePath);
                    if (f.Exists && f.Length > 500000) f.Delete();
                    File.AppendAllText(FilePath,
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff ") + text + "\r\n", Encoding.UTF8);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
