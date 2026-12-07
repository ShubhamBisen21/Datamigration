using MigrationConsole.Configuration;
using MigrationConsole.Migration;
using MigrationConsole.Storage;
using Newtonsoft.Json;
using System;
using System.Configuration;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MigrationConsole
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            try
            {
                return RunAsync(args).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                return 1;
            }
        }

        private static async Task<int> RunAsync(string[] args)
        {
            var configFile = GetArg(args, "--config") ?? "migration.json";
            var onlyTable = GetArg(args, "--table");
            var maxRows = GetIntArg(args, "--max-rows", 0);
            var dryRun = HasFlag(args, "--dry-run");

            if (!File.Exists(configFile))
                throw new FileNotFoundException("Migration configuration not found.", configFile);

            var options = JsonConvert.DeserializeObject<MigrationOptions>(
                File.ReadAllText(configFile));

            if (options == null)
                throw new InvalidOperationException("Invalid migration.json.");

            var connectionString =
                ConfigurationManager.ConnectionStrings[options.OracleConnectionName];

            if (connectionString == null || string.IsNullOrWhiteSpace(connectionString.ConnectionString))
                throw new InvalidOperationException(
                    "Oracle connection string '" + options.OracleConnectionName + "' is not configured.");

            var parUrl = Environment.GetEnvironmentVariable("OCI_PENSION_PAR_URL");
            if (string.IsNullOrWhiteSpace(parUrl))
                parUrl = ConfigurationManager.AppSettings["OCI_PENSION_PAR_URL"];

            if (string.IsNullOrWhiteSpace(parUrl))
                throw new InvalidOperationException(
                    "OCI PAR URL is missing. Set environment variable OCI_PENSION_PAR_URL or App.config appSettings.");

            var logger = new ConsoleLogger(options.LogDirectory);

            logger.Info("MigrationConsole starting.");
            logger.Info("Config : " + Path.GetFullPath(configFile));
            logger.Info("Table  : " + (onlyTable ?? "ALL"));
            logger.Info("Mode   : " + (dryRun ? "DRY-RUN" : "LIVE"));

            using (var storage = new OciParObjectStorageProvider(parUrl, TimeSpan.FromMinutes(Math.Max(1, options.UploadTimeoutMinutes))))
            {
                var engine = new MigrationEngine(options, storage, connectionString.ConnectionString, logger);
                using (var cts = new CancellationTokenSource())
                {
                    Console.CancelKeyPress += (s, e) =>
                    {
                        e.Cancel = true;
                        cts.Cancel();
                        logger.Warn("Cancellation requested. Current item will finish/cancel safely.");
                    };
                    await engine.RunAsync(onlyTable, maxRows, dryRun, cts.Token);
                }
            }

            logger.Info("MigrationConsole completed successfully.");
            return 0;
        }

        private static string GetArg(string[] args, string name)
        {
            for (var i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            return null;
        }

        private static int GetIntArg(string[] args, string name, int defaultValue)
        {
            var value = GetArg(args, name);
            int parsed;
            return int.TryParse(value, out parsed) ? parsed : defaultValue;
        }

        private static bool HasFlag(string[] args, string flag)
        {
            return args.Any(x => string.Equals(x, flag, StringComparison.OrdinalIgnoreCase));
        }
    }
}
