using Oracle.ManagedDataAccess.Client;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace MigrationConsole.Migration
{
    public sealed class MigrationAuditRepository
    {
        private readonly string _connectionString;

        public MigrationAuditRepository(string connectionString)
        {
            _connectionString = connectionString;
        }

        public async Task UpsertAsync(
            string tableName,
            object rowId,
            string blobColumn,
            string objectKey,
            string bucket,
            string status,
            long bytes,
            int attempts,
            string etag,
            string errorMessage,
            CancellationToken cancellationToken)
        {
            const string sql = @"
MERGE INTO OBJECT_STORAGE_MIGRATION_LOG t
USING (
    SELECT :P_TABLE_NAME TABLE_NAME,
           :P_ROW_ID ROW_ID_VALUE,
           :P_BLOB_COLUMN BLOB_COLUMN,
           :P_OBJECT_KEY OBJECT_KEY
    FROM DUAL
) s
ON (
    t.TABLE_NAME = s.TABLE_NAME
    AND t.ROW_ID_VALUE = s.ROW_ID_VALUE
    AND t.BLOB_COLUMN = s.BLOB_COLUMN
)
WHEN MATCHED THEN UPDATE SET
    t.OBJECT_KEY = s.OBJECT_KEY,
    t.BUCKET_NAME = :P_BUCKET,
    t.STATUS = :P_STATUS,
    t.BYTES_MIGRATED = :P_BYTES,
    t.ATTEMPTS = :P_ATTEMPTS,
    t.ETAG = :P_ETAG,
    t.ERROR_MESSAGE = :P_ERROR,
    t.UPDATED_DATE = SYSDATE
WHEN NOT MATCHED THEN INSERT
(
    TABLE_NAME, ROW_ID_VALUE, BLOB_COLUMN, OBJECT_KEY, BUCKET_NAME,
    STATUS, BYTES_MIGRATED, ATTEMPTS, ETAG, ERROR_MESSAGE,
    CREATED_DATE, UPDATED_DATE
)
VALUES
(
    s.TABLE_NAME, s.ROW_ID_VALUE, s.BLOB_COLUMN, s.OBJECT_KEY, :P_BUCKET,
    :P_STATUS, :P_BYTES, :P_ATTEMPTS, :P_ETAG, :P_ERROR,
    SYSDATE, SYSDATE
)";

            try
            {
                using (var connection = new OracleConnection(_connectionString))
                {
                    await connection.OpenAsync(cancellationToken);
                    using (var command = connection.CreateCommand())
                    {
                        command.BindByName = true;
                        command.CommandText = sql;
                        command.Parameters.Add("P_TABLE_NAME", OracleDbType.Varchar2, tableName, System.Data.ParameterDirection.Input);
                        command.Parameters.Add("P_ROW_ID", OracleDbType.Varchar2, Convert.ToString(rowId), System.Data.ParameterDirection.Input);
                        command.Parameters.Add("P_BLOB_COLUMN", OracleDbType.Varchar2, blobColumn, System.Data.ParameterDirection.Input);
                        command.Parameters.Add("P_OBJECT_KEY", OracleDbType.Varchar2, objectKey, System.Data.ParameterDirection.Input);
                        command.Parameters.Add("P_BUCKET", OracleDbType.Varchar2, bucket, System.Data.ParameterDirection.Input);
                        command.Parameters.Add("P_STATUS", OracleDbType.Varchar2, status, System.Data.ParameterDirection.Input);
                        command.Parameters.Add("P_BYTES", OracleDbType.Int64, bytes, System.Data.ParameterDirection.Input);
                        command.Parameters.Add("P_ATTEMPTS", OracleDbType.Int32, attempts, System.Data.ParameterDirection.Input);
                        command.Parameters.Add("P_ETAG", OracleDbType.Varchar2, (object)etag ?? DBNull.Value, System.Data.ParameterDirection.Input);
                        command.Parameters.Add("P_ERROR", OracleDbType.Varchar2, (object)Truncate(errorMessage, 3900) ?? DBNull.Value, System.Data.ParameterDirection.Input);
                        await command.ExecuteNonQueryAsync(cancellationToken);
                    }
                }
            }
            catch
            {
                // Audit failure must be logged by caller but should not corrupt an otherwise
                // successful object migration.
                throw;
            }
        }

        private static string Truncate(string value, int max)
        {
            if (string.IsNullOrEmpty(value)) return value;
            return value.Length <= max ? value : value.Substring(0, max);
        }
    }
}
