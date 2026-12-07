using Oracle.ManagedDataAccess.Client;
using System;
using System.Data;
using System.Threading;
using System.Threading.Tasks;

namespace MigrationConsole.Migration
{
    public sealed class DocumentStorageRepository
    {
        private readonly string _cs;
        public DocumentStorageRepository(string connectionString) { _cs = connectionString; }

        public async Task<long> EnsureAsync(DocumentStorageRecord d, CancellationToken ct)
        {
            const string find = "SELECT DOCUMENT_ID FROM DOCUMENT_STORAGE WHERE BUCKET_NAME=:B AND OBJECT_KEY=:K AND STATUS<>'HARD_DELETED' FETCH FIRST 1 ROWS ONLY";
            using (var cn = new OracleConnection(_cs))
            {
                await cn.OpenAsync(ct);
                using (var cmd = cn.CreateCommand())
                {
                    cmd.BindByName = true; cmd.CommandText = find;
                    Add(cmd, "B", d.Bucket);
                    Add(cmd, "K", d.ObjectKey);
                    var x = await cmd.ExecuteScalarAsync(ct);
                    if (x != null && x != DBNull.Value) return Convert.ToInt64(x);
                }
                const string ins = @"INSERT INTO DOCUMENT_STORAGE
(DOCUMENT_ID,APPLICATION_CODE,CASE_ID,PPO_NO,EMPLOYEE_CODE,DOCUMENT_TYPE,ORIGINAL_FILE_NAME,STORED_FILE_NAME,
 BUCKET_NAME,OBJECT_KEY,CONTENT_TYPE,FILE_SIZE,SHA256_HASH,VERSION_ID,VERSION_NO,STATUS,CREATED_BY,CREATED_DATE)
VALUES(SEQ_DOCUMENT_STORAGE.NEXTVAL,:A,:C,:P,:E,:T,:O,:S,:B,:K,:CT,:SZ,:H,:V,1,'ACTIVE',:U,SYSTIMESTAMP)
RETURNING DOCUMENT_ID INTO :ID";
                try
                {
                    using (var cmd = cn.CreateCommand())
                    {
                        cmd.BindByName = true; cmd.CommandText = ins;
                        Add(cmd, "A", d.ApplicationCode); Add(cmd, "C", d.CaseId); Add(cmd, "P", d.PpoNo); Add(cmd, "E", d.EmployeeCode);
                        Add(cmd, "T", d.DocumentType); Add(cmd, "O", d.OriginalFileName); Add(cmd, "S", d.StoredFileName); Add(cmd, "B", d.Bucket); Add(cmd, "K", d.ObjectKey);
                        Add(cmd, "CT", d.ContentType); cmd.Parameters.Add("SZ", OracleDbType.Int64).Value = d.FileSize; Add(cmd, "H", d.Sha256Hash); Add(cmd, "V", d.VersionId); Add(cmd, "U", d.CreatedBy);
                        var id = cmd.Parameters.Add("ID", OracleDbType.Int64); id.Direction = ParameterDirection.Output;
                        await cmd.ExecuteNonQueryAsync(ct); return Convert.ToInt64(id.Value.ToString());
                    }
                }
                catch (OracleException ex) when (ex.Number == 1)
                {
                    using (var cmd = cn.CreateCommand()) { cmd.BindByName = true; cmd.CommandText = find; Add(cmd, "B", d.Bucket); Add(cmd, "K", d.ObjectKey); return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct)); }
                }
            }
        }

        public async Task AuditAsync(long id, string app, string action, string result, string remarks, CancellationToken ct)
        {
            const string sql = "INSERT INTO DOCUMENT_STORAGE_AUDIT(AUDIT_ID,DOCUMENT_ID,ACTION,USER_ID,APPLICATION_CODE,RESULT,REMARKS,ACTION_DATE) VALUES(SEQ_DOCUMENT_AUDIT.NEXTVAL,:I,:A,:U,:C,:R,:M,SYSTIMESTAMP)";
            using (var cn = new OracleConnection(_cs))
            {
                await cn.OpenAsync(ct);
                using (var cmd = cn.CreateCommand())
                {
                    cmd.BindByName = true; cmd.CommandText = sql;
                    cmd.Parameters.Add(    "P_ID",    OracleDbType.Int64,    ParameterDirection.Input).Value = id;
                    Add(cmd, "A", action);
                    Add(cmd, "U", "MIGRATION_CONSOLE");
                    Add(cmd, "C", app);
                    Add(cmd, "R", result);
                    Add(cmd, "M", remarks);
                    await cmd.ExecuteNonQueryAsync(ct);
                }
            }
        }
        static void Add(OracleCommand c, string n, object v) { c.Parameters.Add(n, OracleDbType.Varchar2).Value = v ?? (object)DBNull.Value; }
    }

    public sealed class DocumentStorageRecord
    {
        public string ApplicationCode { get; set; }
        public string CaseId { get; set; }
        public string PpoNo { get; set; }
        public string EmployeeCode { get; set; }
        public string DocumentType { get; set; }
        public string OriginalFileName { get; set; }
        public string StoredFileName { get; set; }
        public string Bucket { get; set; }
        public string ObjectKey { get; set; }
        public string ContentType { get; set; }
        public long FileSize { get; set; }
        public string Sha256Hash { get; set; }
        public string VersionId { get; set; }
        public string CreatedBy { get; set; }
    }
}
