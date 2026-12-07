using MigrationConsole.Configuration;
using Oracle.ManagedDataAccess.Client;
using Oracle.ManagedDataAccess.Types;
using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace MigrationConsole.Data
{
    public sealed class MigrationRow
    {
        public object RowId { get; set; }
        public List<BlobWorkItem> Items { get; private set; }
        public Dictionary<string, object> Values { get; private set; }

        public MigrationRow()
        {
            Items = new List<BlobWorkItem>();
            Values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public sealed class BlobWorkItem
    {
        public BlobMapping Mapping { get; set; }
        public string ObjectKey { get; set; }
        public string TempFile { get; set; }
        public long Length { get; set; }
        public string ExtractionError { get; set; }
        public Dictionary<string, object> Values { get; set; }
    }

    public sealed class OracleMigrationReader
    {
        private readonly string _connectionString;
        private readonly int _commandTimeoutSeconds;

        public OracleMigrationReader(string connectionString, int commandTimeoutSeconds)
        {
            _connectionString = connectionString;
            _commandTimeoutSeconds = commandTimeoutSeconds;
        }

        public async Task ProcessAsync(
            TableMigrationDefinition table,
            Func<MigrationRow, CancellationToken, Task> rowHandler,
            int maxRows,
            CancellationToken cancellationToken)
        {
            using (var connection = new OracleConnection(_connectionString))
            {
                await connection.OpenAsync(cancellationToken);

                using (var command = connection.CreateCommand())
                {
                    command.BindByName = true;
                    command.CommandText = table.SelectSql;
                    command.CommandTimeout = _commandTimeoutSeconds;

                    using (var reader = await command.ExecuteReaderAsync(
                        CommandBehavior.Default, cancellationToken))
                    {
                        var rowOrdinal = reader.GetOrdinal(table.RowIdColumn);
                        var blobOrdinals = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                        var keyOrdinals = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

                        foreach (var mapping in table.Mappings)
                        {
                            blobOrdinals[mapping.BlobColumn] = reader.GetOrdinal(mapping.BlobColumn);
                            keyOrdinals[mapping.KeyColumn] = reader.GetOrdinal(mapping.KeyColumn);
                        }

                        var count = 0;
                        while (await reader.ReadAsync(cancellationToken))
                        {
                            cancellationToken.ThrowIfCancellationRequested();

                            var row = new MigrationRow
                            { RowId = reader.IsDBNull(rowOrdinal) ? null : reader.GetValue(rowOrdinal) };
                            for (var c = 0; c < reader.FieldCount; c++)
                                row.Values[reader.GetName(c)] = reader.IsDBNull(c) ? null : reader.GetValue(c);

                            foreach (var mapping in table.Mappings)
                            {
                                var blobOrdinal = blobOrdinals[mapping.BlobColumn];
                                var keyOrdinal = keyOrdinals[mapping.KeyColumn];

                                var key = reader.IsDBNull(keyOrdinal)
                                    ? null
                                    : Convert.ToString(reader.GetValue(keyOrdinal));

                                if (reader.IsDBNull(blobOrdinal))
                                {
                                    // A null BLOB means there is nothing to migrate for this mapping.
                                    continue;
                                }

                                var item = new BlobWorkItem
                                {
                                    Mapping = mapping,
                                    ObjectKey = key,
                                    Length = 0,
                                    Values = row.Values
                                };

                                try
                                {
                                    if (string.IsNullOrWhiteSpace(key))
                                        throw new InvalidOperationException(
                                            "Object key is NULL/empty for " + mapping.KeyColumn +
                                            " at row " + Convert.ToString(row.RowId));

                                    item.TempFile = await CopyBlobToTempFileAsync(
                                        reader.GetOracleBlob(blobOrdinal), cancellationToken);

                                    item.Length = new FileInfo(item.TempFile).Length;
                                }
                                catch (Exception extractionEx)
                                {
                                    item.ExtractionError = extractionEx.ToString();
                                }

                                row.Items.Add(item);
                            }

                            await rowHandler(row, cancellationToken);

                            count++;
                            if (maxRows > 0 && count >= maxRows)
                                break;
                        }
                    }
                }
            }
        }

        private static async Task<string> CopyBlobToTempFileAsync(
            OracleBlob blob,
            CancellationToken cancellationToken)
        {
            if (blob == null)
                throw new ArgumentNullException("blob");

            var file = Path.Combine(
                Path.GetTempPath(),
                "PensionMigration_" + Guid.NewGuid().ToString("N") + ".blob");

            try
            {
                using (blob)
                using (var output = new FileStream(
                    file, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1024 * 1024, true))
                {
                    await blob.CopyToAsync(output, 1024 * 1024, cancellationToken);
                    await output.FlushAsync(cancellationToken);
                }

                return file;
            }
            catch
            {
                TryDelete(file);
                throw;
            }
        }

        public static void TryDelete(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return;

            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch
            {
                // Cleanup must never hide the migration error.
            }
        }
    }
}
