using Newtonsoft.Json.Linq;
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace MigrationConsole.Storage
{
    /// <summary>
    /// OCI Object Storage provider based on the same PAR implementation used by the supplied API.
    /// No OCI SDK is required for PAR mode, which keeps this .NET Framework console portable.
    /// </summary>
    public sealed class OciParObjectStorageProvider : IObjectStorageProvider, IDisposable
    {
        private readonly HttpClient _httpClient;
        private readonly string _baseUrl;

        public OciParObjectStorageProvider(string parUrl, TimeSpan timeout)
        {
            if (string.IsNullOrWhiteSpace(parUrl))
                throw new ArgumentException("OCI PAR URL is required.", "parUrl");

            _baseUrl = parUrl.Trim().TrimEnd('/') + "/";
            _httpClient = new HttpClient();
            _httpClient.Timeout = timeout;
            _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("Pension-MigrationConsole/1.0");
        }

        public async Task<StorageUploadResult> UploadAsync(
            string bucketName,
            string objectKey,
            Stream stream,
            string contentType,
            CancellationToken cancellationToken)
        {
            try
            {
                var url = BuildObjectUrl(objectKey);
                using (var content = new StreamContent(stream))
                {
                    content.Headers.ContentType = new MediaTypeHeaderValue(string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType);

                    using (var request = new HttpRequestMessage(HttpMethod.Put, url))
                    {
                        request.Content = content;
                        using (var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken))
                        {
                            await EnsureSuccess(response, "OCI upload failed.");
                            return new StorageUploadResult
                            {
                                ETag = GetHeader(response, "ETag")
                            };
                        }
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (StorageProviderException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new StorageProviderException("OCI_UPLOAD_FAILED",
                    "OCI Object Storage upload failed.", ex);
            }
        }

        public async Task<StorageObjectInfo> HeadAsync(string bucketName, string objectKey, CancellationToken cancellationToken)
        {
            try
            {
                using (var request = new HttpRequestMessage(HttpMethod.Head, BuildObjectUrl(objectKey)))
                using (var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken))
                {
                    if (response.StatusCode == HttpStatusCode.NotFound)
                        return null;

                    await EnsureSuccess(response, "OCI HEAD operation failed.");

                    return new StorageObjectInfo
                    {
                        ObjectName = objectKey,
                        Size = response.Content.Headers.ContentLength ?? 0,
                        ContentType = response.Content.Headers.ContentType == null ? null : response.Content.Headers.ContentType.MediaType,
                        ETag = GetHeader(response, "ETag")
                    };
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (StorageProviderException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new StorageProviderException("OCI_HEAD_FAILED", "OCI Object Storage HEAD operation failed.", ex);
            }
        }

        private string BuildObjectUrl(string objectKey)
        {
            var relativePath = string.Join("/",
                objectKey.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries)
                         .Select(Uri.EscapeDataString));

            return _baseUrl + relativePath;
        }

        private static string GetHeader(HttpResponseMessage response, string name)
        {
            IEnumerable<string> values;
            if (response.Headers.TryGetValues(name, out values))
                return values.FirstOrDefault();

            if (response.Content.Headers.TryGetValues(name, out values))
                return values.FirstOrDefault();

            return null;
        }

        private static async Task EnsureSuccess(HttpResponseMessage response, string defaultMessage)
        {
            if (response.IsSuccessStatusCode)
                return;

            var body = string.Empty;
            try { body = await response.Content.ReadAsStringAsync(); } catch { }

            var code = response.StatusCode == HttpStatusCode.NotFound ? "OBJECT_NOT_FOUND"
                     : response.StatusCode == HttpStatusCode.Unauthorized ? "OCI_UNAUTHORIZED"
                     : response.StatusCode == HttpStatusCode.Forbidden ? "OCI_FORBIDDEN"
                     : response.StatusCode == HttpStatusCode.BadRequest ? "OCI_BAD_REQUEST"
                     : "OCI_REQUEST_FAILED";

            throw new StorageProviderException(
                code,
                string.IsNullOrWhiteSpace(body)
                    ? defaultMessage + " HTTP " + (int)response.StatusCode + " " + response.ReasonPhrase
                    : defaultMessage + " HTTP " + (int)response.StatusCode + ".",
                new HttpRequestException("OCI returned HTTP " + (int)response.StatusCode + "."));
        }

        public void Dispose()
        {
            _httpClient.Dispose();
        }
    }
}
