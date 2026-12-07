using System;
using System.IO;
using System.Text;

namespace MigrationConsole.Migration
{
    public sealed class ConsoleLogger
    {
        private readonly object _sync = new object();
        private readonly string _directory;

        public ConsoleLogger(string directory)
        {
            _directory = Path.GetFullPath(directory ?? "logs");
            Directory.CreateDirectory(_directory);
        }

        public void Info(string message) { Write("INFO", message); }
        public void Warn(string message) { Write("WARN", message); }
        public void Error(string message, Exception ex = null)
        {
            Write("ERROR", message + (ex == null ? "" : Environment.NewLine + ex));
        }

        private void Write(string level, string message)
        {
            var line = string.Format(
                "[{0:yyyy-MM-dd HH:mm:ss.fff}] [{1}] {2}",
                DateTime.Now, level, message);

            lock (_sync)
            {
                Console.WriteLine(line);
                var file = Path.Combine(_directory, "migration-" + DateTime.Now.ToString("yyyyMMdd") + ".log");
                File.AppendAllText(file, line + Environment.NewLine, Encoding.UTF8);
            }
        }
    }
}
