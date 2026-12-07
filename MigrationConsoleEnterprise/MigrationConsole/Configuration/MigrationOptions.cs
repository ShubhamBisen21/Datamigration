using System.Collections.Generic;

namespace MigrationConsole.Configuration
{
    public sealed class MigrationOptions
    {
        public string OracleConnectionName { get; set; }
        public string LogDirectory { get; set; }
        public string TempDirectory { get; set; }
        public int BatchSize { get; set; }
        public int CommandTimeoutSeconds { get; set; }
        public int UploadTimeoutMinutes { get; set; }
        public int MaxRetries { get; set; }
        public int RetryDelaySeconds { get; set; }
        public bool VerifyAfterUpload { get; set; }
        public bool SkipIfObjectExistsWithSameSize { get; set; }
        public bool DeleteTempFiles { get; set; }
        public bool StopOnRowFailure { get; set; }
        public string OnlyProcessWhere { get; set; }
        public List<TableMigrationDefinition> Tables { get; set; }

        public MigrationOptions()
        {
            LogDirectory = "logs";
            TempDirectory = "temp";
            BatchSize = 500;
            CommandTimeoutSeconds = 1800;
            UploadTimeoutMinutes = 30;
            MaxRetries = 4;
            RetryDelaySeconds = 3;
            VerifyAfterUpload = true;
            SkipIfObjectExistsWithSameSize = true;
            DeleteTempFiles = true;
            Tables = new List<TableMigrationDefinition>();
        }
    }

    public sealed class TableMigrationDefinition
    {
        public string Name { get; set; }
        public string SelectSql { get; set; }
        public string RowIdColumn { get; set; }
        public string StatusColumn { get; set; }
        public string StatusSuccessValue { get; set; }
        public string StatusFailureValue { get; set; }
        public string StatusSql { get; set; }
        public string Bucket { get; set; }
        public string ObjectPrefix { get; set; }
        public List<BlobMapping> Mappings { get; set; }

        public TableMigrationDefinition()
        {
            Mappings = new List<BlobMapping>();
            ObjectPrefix = "";
        }
    }

    public sealed class BlobMapping
    {
        public string BlobColumn { get; set; }
        public string KeyColumn { get; set; }
        public string ContentType { get; set; }
        public string ApplicationCode { get; set; }
        public string DocumentType { get; set; }
        public string CaseId { get; set; }
        public string PpoNo { get; set; }
        public string EmployeeCode { get; set; }
        public string OriginalFileName { get; set; }
        public string CreatedBy { get; set; }

        public BlobMapping()
        {
            ContentType = "application/octet-stream";
        }
    }
}
