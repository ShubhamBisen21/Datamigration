using MigrationConsole.Configuration;
using MigrationConsole.Data;
using MigrationConsole.Storage;
using Oracle.ManagedDataAccess.Client;
using System;
using System.Collections.Generic;
using System.Configuration;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace MigrationConsole.Migration
{
    public sealed class MigrationEngine
    {
        private readonly MigrationOptions _options;
        private readonly IObjectStorageProvider _storage;
        private readonly OracleMigrationReader _reader;
        private readonly MigrationAuditRepository _audit;
        private readonly DocumentStorageRepository _documents;
        private readonly ConsoleLogger _log;
        private readonly string _connectionString;

        public MigrationEngine(MigrationOptions options, IObjectStorageProvider storage, string connectionString, ConsoleLogger log)
        {
            _options = options;
            _storage = storage;
            _connectionString = connectionString;
            _reader = new OracleMigrationReader(connectionString, options.CommandTimeoutSeconds);
            _audit = new MigrationAuditRepository(connectionString);
            _documents = new DocumentStorageRepository(connectionString);
            _log = log;
        }

        public async Task RunAsync(string onlyTable, int maxRows, bool dryRun, CancellationToken cancellationToken)
        {
            foreach (var table in _options.Tables)
            {
                if (!string.IsNullOrWhiteSpace(onlyTable) &&
                    !string.Equals(onlyTable, table.Name, StringComparison.OrdinalIgnoreCase))
                    continue;

                await RunTableAsync(table, maxRows, dryRun, cancellationToken);
            }
        }

        private async Task RunTableAsync(TableMigrationDefinition table, int maxRows, bool dryRun, CancellationToken cancellationToken)
        {
            ValidateTable(table);

            _log.Info("============================================================");
            _log.Info("TABLE START : " + table.Name);
            _log.Info("BUCKET      : " + table.Bucket);
            _log.Info("MAPPINGS    : " + table.Mappings.Count);
            _log.Info("DRY RUN     : " + dryRun);

            var rows = 0;
            var success = 0;
            var failed = 0;

            await _reader.ProcessAsync(table, async (row, token) =>
            {
                rows++;
                var rowSuccess = true;

                foreach (var item in row.Items)
                {
                    try
                    {
                        if (!string.IsNullOrWhiteSpace(item.ExtractionError))
                            throw new InvalidOperationException("BLOB extraction failed: " + item.ExtractionError);

                        if (dryRun)
                        {
                            _log.Info(string.Format("[DRY-RUN] {0} Row={1} {2}->{3} Bytes={4}", table.Name, row.RowId, item.Mapping.BlobColumn, item.ObjectKey, item.Length));
                            continue;
                        }

                        var result = await MigrateItemWithRetryAsync(table, row.RowId, item, token);
                        var doc = await EnsureDocumentAsync(table, row, item, result, token);
                        await SafeAuditAsync(table, row.RowId, item, "SUCCESS", result.Bytes, result.Attempts, result.ETag, null, token);
                        _log.Info(string.Format("SUCCESS Table={0} Row={1} Blob={2} Key={3} DocId={4} Bytes={5}", table.Name, row.RowId, item.Mapping.BlobColumn, item.ObjectKey, doc, result.Bytes));
                    }
                    catch (Exception ex)
                    {
                        rowSuccess = false;
                        failed++;

                        await SafeAuditAsync(table, row.RowId, item, "FAILED", item.Length, 0, null, ex.ToString(), token);

                        _log.Error(string.Format("FAILED Table={0} Row={1} Blob={2} Key={3}", table.Name, row.RowId, item.Mapping.BlobColumn, item.ObjectKey), ex);

                        if (_options.StopOnRowFailure)
                            throw;
                    }
                    finally
                    {
                        if (_options.DeleteTempFiles)
                            OracleMigrationReader.TryDelete(item.TempFile);
                    }
                }

                if (!dryRun)
                {
                    await MarkRowMigratedAsync(table, row.RowId, rowSuccess ? (table.StatusSuccessValue ?? "Y") : (table.StatusFailureValue ?? "N"), token);
                    if (rowSuccess)
                        success++;
                }
            },
                maxRows,
                cancellationToken);

            _log.Info(string.Format("TABLE END   : {0} Rows={1} SuccessfulRows={2} FailedItems={3}", table.Name, rows, success, failed));
        }

        private async Task<MigrateResult> MigrateItemWithRetryAsync(TableMigrationDefinition table, object rowId, BlobWorkItem item, CancellationToken cancellationToken)
        {
            Exception last = null;

            for (var attempt = 1; attempt <= Math.Max(1, _options.MaxRetries); attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    using (var file = new FileStream(item.TempFile, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 1024, true))
                    {
                        var existing = await _storage.HeadAsync(table.Bucket, BuildObjectKey(table, item.ObjectKey), cancellationToken);
                        if (_options.SkipIfObjectExistsWithSameSize && existing != null && existing.Size == item.Length)
                        {
                            return new MigrateResult
                            {
                                Bytes = item.Length,
                                Attempts = attempt,
                                ETag = existing.ETag
                            };
                        }

                        file.Position = 0;

                        var upload = await _storage.UploadAsync(table.Bucket, BuildObjectKey(table, item.ObjectKey), file, item.Mapping.ContentType, cancellationToken);

                        if (_options.VerifyAfterUpload)
                        {
                            var verify = await _storage.HeadAsync(table.Bucket, BuildObjectKey(table, item.ObjectKey), cancellationToken);

                            if (verify == null)
                                throw new InvalidOperationException("Upload returned success but object was not found during verification.");

                            if (verify.Size != item.Length)
                                throw new InvalidOperationException(string.Format("Upload verification failed. Expected {0} bytes but OCI reports {1}.", item.Length, verify.Size));
                        }

                        return new MigrateResult
                        {
                            Bytes = item.Length,
                            Attempts = attempt,
                            ETag = upload == null ? null : upload.ETag
                        };
                    }
                }
                catch (Exception ex)
                {
                    last = ex;

                    if (attempt >= Math.Max(1, _options.MaxRetries))
                        break;

                    var delay = TimeSpan.FromSeconds(Math.Max(1, _options.RetryDelaySeconds) * attempt);

                    _log.Warn(string.Format("Retry {0}/{1} Table={2} Row={3} Blob={4} Key={5} after {6}s: {7}", attempt, _options.MaxRetries, table.Name, rowId, item.Mapping.BlobColumn, item.ObjectKey, delay.TotalSeconds, ex.Message));

                    await Task.Delay(delay, cancellationToken);
                }
            }

            throw new InvalidOperationException("Migration failed after " + _options.MaxRetries + " attempt(s).", last);
        }

        private async Task<long> EnsureDocumentAsync(TableMigrationDefinition table, MigrationRow row, BlobWorkItem item, MigrateResult result, CancellationToken ct)
        {
            var m = item.Mapping; var key = item.ObjectKey; var hash = await Sha256Async(item.TempFile, ct);
            var d = new DocumentStorageRecord
            {
                ApplicationCode = Resolve(m.ApplicationCode, row, m, "PENSION"),
                CaseId = Resolve(m.CaseId, row, m, Convert.ToString(row.RowId)),
                PpoNo = Resolve(m.PpoNo, row, m, null),
                EmployeeCode = Resolve(m.EmployeeCode, row, m, null),
                DocumentType = Resolve(m.DocumentType, row, m, m.BlobColumn),
                OriginalFileName = Template(m.OriginalFileName, row, m, key, m.BlobColumn + ".pdf"),
                StoredFileName = System.IO.Path.GetFileName(key),
                Bucket = table.Bucket,
                ObjectKey = BuildObjectKey(table, key),
                ContentType = m.ContentType,
                FileSize = result.Bytes,
                Sha256Hash = hash,
                CreatedBy = Resolve(m.CreatedBy, row, m, "MIGRATION_CONSOLE")
            };
            var id = await _documents.EnsureAsync(d, ct);
            await _documents.AuditAsync(id, d.ApplicationCode, "MIGRATION", "SUCCESS", "Oracle BLOB migrated to OCI Object Storage.", ct);
            return id;
        }

        private static async Task<string> Sha256Async(string file, CancellationToken ct)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create()) using (var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 1024, true))
            { ct.ThrowIfCancellationRequested(); var h = sha.ComputeHash(s); ct.ThrowIfCancellationRequested(); return BitConverter.ToString(h).Replace("-", "").ToLowerInvariant(); }
        }
        private static string Resolve(string spec, MigrationRow row, BlobMapping m, string fallback)
        {
            if (string.IsNullOrWhiteSpace(spec)) return fallback;
            spec = spec.Trim(); if (spec.StartsWith("$")) { var n = spec.Substring(1); if (string.Equals(n, "KEY", StringComparison.OrdinalIgnoreCase)) return m.KeyColumn; object v; return row.Values.TryGetValue(n, out v) ? Convert.ToString(v) : fallback; }
            return spec;
        }
        private static string Template(string spec, MigrationRow row, BlobMapping m, string key, string fallback)
        {
            var s = Resolve(spec, row, m, fallback); return s.Replace("{KEY}", key ?? "").Replace("{ROWID}", Convert.ToString(row.RowId)).Replace("{BLOB}", m.BlobColumn);
        }

        private async Task MarkRowMigratedAsync(TableMigrationDefinition table, object rowId, string status, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(table.StatusSql))
                return;

            using (var connection = new OracleConnection(_connectionString))
            {
                await connection.OpenAsync(cancellationToken);
                using (var command = connection.CreateCommand())
                {
                    command.BindByName = true;
                    command.CommandText = table.StatusSql;
                    command.Parameters.Add("status", OracleDbType.Varchar2, status, System.Data.ParameterDirection.Input);
                    command.Parameters.Add("rowunique", OracleDbType.Varchar2, Convert.ToString(rowId), System.Data.ParameterDirection.Input);
                    await command.ExecuteNonQueryAsync(cancellationToken);
                }
            }
        }

        private async Task SafeAuditAsync(TableMigrationDefinition table, object rowId, BlobWorkItem item, string status, long bytes, int attempts, string etag, string error, CancellationToken cancellationToken)
        {
            try
            {
                await _audit.UpsertAsync(table.Name, rowId, item.Mapping.BlobColumn, item.ObjectKey, table.Bucket, status, bytes, attempts, etag, error, cancellationToken);
            }
            catch (Exception auditEx)
            {
                _log.Error("AUDIT FAILED for " + table.Name + "/" + item.ObjectKey, auditEx);
            }
        }

        private static string BuildObjectKey(TableMigrationDefinition table, string key)
        {
            var prefix = (table.ObjectPrefix ?? "").Trim().Trim('/');
            var cleanKey = (key ?? "").Trim().TrimStart('/');

            return string.IsNullOrWhiteSpace(prefix) ? cleanKey : prefix + "/" + cleanKey;
        }

        private static void ValidateTable(TableMigrationDefinition table)
        {
            if (string.IsNullOrWhiteSpace(table.Name))
                throw new InvalidOperationException("Migration table Name is required.");

            if (string.IsNullOrWhiteSpace(table.SelectSql))
                throw new InvalidOperationException(table.Name + ": SelectSql is required.");

            if (string.IsNullOrWhiteSpace(table.Bucket))
                throw new InvalidOperationException(table.Name + ": Bucket is required.");

            if (table.Mappings == null || table.Mappings.Count == 0)
                throw new InvalidOperationException(table.Name + ": At least one blob mapping is required.");

            foreach (var m in table.Mappings)
            {
                if (string.IsNullOrWhiteSpace(m.BlobColumn) || string.IsNullOrWhiteSpace(m.KeyColumn))
                    throw new InvalidOperationException(table.Name + ": BlobColumn and KeyColumn are required.");
            }
        }

        private sealed class MigrateResult
        {
            public long Bytes { get; set; }
            public int Attempts { get; set; }
            public string ETag { get; set; }
        }
    }
}
