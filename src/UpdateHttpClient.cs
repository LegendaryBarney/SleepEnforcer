using System;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;

namespace SleepEnforcer
{
    public interface IUpdateHttpClient
    {
        string FetchReleasesJson(CancellationToken cancellationToken);
        string FetchTextFile(
            string url,
            long maxBytes,
            int connectTimeoutMs,
            int readTimeoutMs,
            CancellationToken cancellationToken);
        void DownloadFile(
            string url,
            string destinationPartPath,
            long maxBytes,
            int connectTimeoutMs,
            int readTimeoutMs,
            Action<long, long> progressCallback,
            CancellationToken cancellationToken);
    }

    public sealed class UpdateHttpClient : IUpdateHttpClient
    {
        private const int BufferSize = 8192;
        private const int ProgressThrottleMs = 80;

        private readonly string _userAgent;

        public UpdateHttpClient(string currentVersion)
        {
            EnsureTls12Enabled();
            _userAgent = UpdatePolicy.BuildUserAgent(UpdateChannel.Windows, currentVersion);
        }

        public static void EnsureTls12Enabled()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; // TLS 1.2
            }
            catch
            {
                // Ignore if runtime restricts changing ServicePointManager protocol flags.
            }

            try
            {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)12288; // TLS 1.3
            }
            catch
            {
                // Older Windows/.NET builds may not define TLS 1.3; TLS 1.2 remains enabled.
            }
        }

        public string FetchReleasesJson(CancellationToken cancellationToken)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                ExecuteGet(
                    UpdatePolicy.ReleasesApiUrl,
                    true,
                    UpdatePolicy.MaxApiResponseBytes,
                    UpdatePolicy.ApiTimeoutMs,
                    UpdatePolicy.ApiTimeoutMs,
                    ms,
                    null,
                    cancellationToken);

                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        public string FetchTextFile(
            string url,
            long maxBytes,
            int connectTimeoutMs,
            int readTimeoutMs,
            CancellationToken cancellationToken)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                ExecuteGet(
                    url,
                    false,
                    maxBytes,
                    connectTimeoutMs,
                    readTimeoutMs,
                    ms,
                    null,
                    cancellationToken);

                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        public void DownloadFile(
            string url,
            string destinationPartPath,
            long maxBytes,
            int connectTimeoutMs,
            int readTimeoutMs,
            Action<long, long> progressCallback,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(destinationPartPath))
            {
                throw new UpdateException(UpdateErrorKind.DiskError, UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.DiskError));
            }

            try
            {
                string dir = Path.GetDirectoryName(destinationPartPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                using (FileStream fs = new FileStream(destinationPartPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    ExecuteGet(
                        url,
                        false,
                        maxBytes,
                        connectTimeoutMs,
                        readTimeoutMs,
                        fs,
                        progressCallback,
                        cancellationToken);
                    fs.Flush();
                }
            }
            catch (UpdateException)
            {
                TryDeleteFile(destinationPartPath);
                throw;
            }
            catch (IOException ex)
            {
                TryDeleteFile(destinationPartPath);
                throw new UpdateException(UpdateErrorKind.DiskError, UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.DiskError), ex);
            }
            catch (UnauthorizedAccessException ex)
            {
                TryDeleteFile(destinationPartPath);
                throw new UpdateException(UpdateErrorKind.DiskError, UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.DiskError), ex);
            }
            catch (Exception ex)
            {
                TryDeleteFile(destinationPartPath);
                throw new UpdateException(UpdateErrorKind.Offline, UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.Offline), ex);
            }
        }

        private void ExecuteGet(
            string initialUrl,
            bool isApiRequest,
            long maxBytes,
            int connectTimeoutMs,
            int readTimeoutMs,
            Stream destination,
            Action<long, long> progressCallback,
            CancellationToken cancellationToken)
        {
            EnsureTls12Enabled();

            Uri currentUri;
            if (!UpdatePolicy.ValidateHttpsWhitelistUri(initialUrl, out currentUri))
            {
                throw new UpdateException(
                    UpdateErrorKind.RedirectBlocked,
                    UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.RedirectBlocked));
            }

            for (int hop = 0; ; hop++)
            {
                ThrowIfCancelled(cancellationToken);

                HttpWebRequest request = CreateRequest(currentUri, isApiRequest, connectTimeoutMs, readTimeoutMs);
                HttpWebResponse response = null;

                using (CancellationTokenRegistration registration = cancellationToken.Register(delegate
                {
                    try
                    {
                        request.Abort();
                    }
                    catch
                    {
                        // Best-effort abort during cancellation.
                    }
                }))
                {
                    try
                    {
                        response = (HttpWebResponse)request.GetResponse();
                    }
                    catch (WebException wex)
                    {
                        if (cancellationToken.IsCancellationRequested || wex.Status == WebExceptionStatus.RequestCanceled)
                        {
                            throw new UpdateException(
                                UpdateErrorKind.Cancelled,
                                UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.Cancelled),
                                wex);
                        }

                        HttpWebResponse errorResponse = wex.Response as HttpWebResponse;
                        if (errorResponse != null)
                        {
                            using (errorResponse)
                            {
                                int errStatus = (int)errorResponse.StatusCode;
                                if (UpdatePolicy.IsRedirectStatusCode(errStatus))
                                {
                                    currentUri = ResolveNextRedirectUri(currentUri, errorResponse.Headers["Location"], hop);
                                    continue;
                                }

                                UpdateErrorKind httpErr = UpdatePolicy.ClassifyHttpStatusError(
                                    errStatus,
                                    errorResponse.Headers["X-RateLimit-Remaining"]);
                                throw new UpdateException(httpErr, UpdatePolicy.GetFriendlyErrorMessage(httpErr), wex);
                            }
                        }

                        UpdateErrorKind netErr = wex.Status == WebExceptionStatus.Timeout
                            ? UpdateErrorKind.Timeout
                            : UpdateErrorKind.Offline;
                        throw new UpdateException(netErr, UpdatePolicy.GetFriendlyErrorMessage(netErr), wex);
                    }
                }

                using (response)
                {
                    int statusCode = (int)response.StatusCode;
                    if (UpdatePolicy.IsRedirectStatusCode(statusCode))
                    {
                        currentUri = ResolveNextRedirectUri(currentUri, response.Headers["Location"], hop);
                        continue;
                    }

                    if (statusCode < 200 || statusCode >= 300)
                    {
                        UpdateErrorKind statusErr = UpdatePolicy.ClassifyHttpStatusError(
                            statusCode,
                            response.Headers["X-RateLimit-Remaining"]);
                        throw new UpdateException(statusErr, UpdatePolicy.GetFriendlyErrorMessage(statusErr));
                    }

                    long expectedLength = response.ContentLength;
                    if (expectedLength > maxBytes)
                    {
                        throw new UpdateException(
                            UpdateErrorKind.SizeMismatch,
                            UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.SizeMismatch));
                    }

                    using (CancellationTokenRegistration streamCancelReg = cancellationToken.Register(delegate
                    {
                        try
                        {
                            request.Abort();
                        }
                        catch
                        {
                            // Best-effort abort during streaming read cancellation.
                        }
                    }))
                    using (Stream responseStream = response.GetResponseStream())
                    {
                        if (responseStream == null)
                        {
                            throw new UpdateException(
                                UpdateErrorKind.InvalidResponse,
                                UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.InvalidResponse));
                        }

                        CopyWithLimit(responseStream, destination, maxBytes, expectedLength, progressCallback, cancellationToken);
                    }

                    return;
                }
            }
        }

        private HttpWebRequest CreateRequest(Uri uri, bool isApiRequest, int connectTimeoutMs, int readTimeoutMs)
        {
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(uri);
            request.Method = "GET";
            request.AllowAutoRedirect = false;
            request.Timeout = connectTimeoutMs;
            request.ReadWriteTimeout = readTimeoutMs;
            request.UserAgent = _userAgent;
            request.KeepAlive = false;

            if (isApiRequest)
            {
                request.Accept = "application/vnd.github+json";
                request.Headers["X-GitHub-Api-Version"] = "2022-11-28";
                request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            }
            else
            {
                request.AutomaticDecompression = DecompressionMethods.None;
            }

            return request;
        }

        private static Uri ResolveNextRedirectUri(Uri currentUri, string locationHeader, int currentHop)
        {
            if (currentHop >= UpdatePolicy.MaxRedirects || string.IsNullOrWhiteSpace(locationHeader))
            {
                throw new UpdateException(
                    UpdateErrorKind.RedirectBlocked,
                    UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.RedirectBlocked));
            }

            Uri nextUri;
            if (!UpdatePolicy.ValidateHttpsWhitelistUri(currentUri, locationHeader, out nextUri))
            {
                throw new UpdateException(
                    UpdateErrorKind.RedirectBlocked,
                    UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.RedirectBlocked));
            }

            return nextUri;
        }

        private static void CopyWithLimit(
            Stream source,
            Stream destination,
            long maxBytes,
            long reportedContentLength,
            Action<long, long> progressCallback,
            CancellationToken cancellationToken)
        {
            byte[] buffer = new byte[BufferSize];
            long totalRead = 0;
            int lastReportTick = Environment.TickCount;

            try
            {
                while (true)
                {
                    ThrowIfCancelled(cancellationToken);
                    int read = source.Read(buffer, 0, buffer.Length);
                    if (read <= 0)
                    {
                        break;
                    }

                    if (totalRead + read > maxBytes)
                    {
                        throw new UpdateException(
                            UpdateErrorKind.SizeMismatch,
                            UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.SizeMismatch));
                    }

                    destination.Write(buffer, 0, read);
                    totalRead += read;

                    if (progressCallback != null)
                    {
                        int nowTick = Environment.TickCount;
                        if (unchecked(nowTick - lastReportTick) >= ProgressThrottleMs)
                        {
                            lastReportTick = nowTick;
                            progressCallback(totalRead, reportedContentLength);
                        }
                    }
                }
            }
            catch (UpdateException)
            {
                throw;
            }
            catch (IOException ex)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    throw new UpdateException(
                        UpdateErrorKind.Cancelled,
                        UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.Cancelled),
                        ex);
                }
                throw new UpdateException(
                    UpdateErrorKind.DiskError,
                    UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.DiskError),
                    ex);
            }
            catch (WebException wex)
            {
                if (cancellationToken.IsCancellationRequested || wex.Status == WebExceptionStatus.RequestCanceled)
                {
                    throw new UpdateException(
                        UpdateErrorKind.Cancelled,
                        UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.Cancelled),
                        wex);
                }
                UpdateErrorKind errKind = wex.Status == WebExceptionStatus.Timeout
                    ? UpdateErrorKind.Timeout
                    : UpdateErrorKind.Offline;
                throw new UpdateException(errKind, UpdatePolicy.GetFriendlyErrorMessage(errKind), wex);
            }
            catch (ObjectDisposedException ex)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    throw new UpdateException(
                        UpdateErrorKind.Cancelled,
                        UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.Cancelled),
                        ex);
                }
                throw new UpdateException(
                    UpdateErrorKind.Offline,
                    UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.Offline),
                    ex);
            }

            if (progressCallback != null)
            {
                progressCallback(totalRead, reportedContentLength > 0 ? reportedContentLength : totalRead);
            }
        }

        private static void ThrowIfCancelled(CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                throw new UpdateException(
                    UpdateErrorKind.Cancelled,
                    UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.Cancelled));
            }
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // Ignore cleanup failure so original exception is preserved.
            }
        }
    }
}
