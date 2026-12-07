using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace MigrationConsole.Storage
{
    public interface IObjectStorageProvider
    {
        Task<StorageUploadResult> UploadAsync(string bucketName, string objectKey, Stream stream, string contentType, CancellationToken cancellationToken);
        Task<StorageObjectInfo> HeadAsync(string bucketName, string objectKey, CancellationToken cancellationToken);
    }

    public sealed class StorageUploadResult
    {
        public string ETag { get; set; }
    }

    public sealed class StorageObjectInfo
    {
        public string ObjectName { get; set; }
        public long Size { get; set; }
        public string ETag { get; set; }
        public string ContentType { get; set; }
    }

    public sealed class StorageProviderException : Exception
    {
        public string ErrorCode { get; private set; }

        public StorageProviderException(string code, string message, Exception inner)
            : base(message, inner)
        {
            ErrorCode = code;
        }
    }
}
