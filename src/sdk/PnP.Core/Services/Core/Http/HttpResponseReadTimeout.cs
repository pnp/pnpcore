using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace PnP.Core.Services
{
    /// <summary>
    /// Bounds the reading of an HTTP response body by the <see cref="HttpClient.Timeout"/> and the caller's cancellation token.
    /// </summary>
    /// <remarks>
    /// When a request is sent with <see cref="HttpCompletionOption.ResponseHeadersRead"/> the <see cref="HttpClient.Timeout"/>
    /// only applies until the response headers arrive, so a body that stalls would be awaited forever. Create an instance
    /// right before sending the request, so the timeout covers sending the request and reading the body, the same way
    /// it does for requests sent with <see cref="HttpCompletionOption.ResponseContentRead"/>.
    /// </remarks>
    internal sealed class HttpResponseReadTimeout : IDisposable
    {
        private readonly CancellationTokenSource tokenSource;
        private readonly CancellationToken callerToken;
        private readonly TimeSpan timeout;

        /// <summary>
        /// Starts the timeout
        /// </summary>
        /// <param name="timeout">Time allowed to send the request and read the response body, <see cref="Timeout.InfiniteTimeSpan"/> for no limit</param>
        /// <param name="callerToken">Caller's cancellation token, also stops the response body read</param>
        internal HttpResponseReadTimeout(TimeSpan timeout, CancellationToken callerToken)
        {
            this.timeout = timeout;
            this.callerToken = callerToken;
            tokenSource = CancellationTokenSource.CreateLinkedTokenSource(callerToken);
            if (timeout != Timeout.InfiniteTimeSpan)
            {
                tokenSource.CancelAfter(timeout);
            }
        }

        /// <summary>
        /// Reads the response body as a string, failing with a <see cref="TaskCanceledException"/> when the timeout elapses or the caller's token is cancelled
        /// </summary>
        /// <param name="response">Response to read the body of</param>
        /// <returns>The response body</returns>
        internal async Task<string> ReadAsStringAsync(HttpResponseMessage response)
        {
            CancellationToken token = tokenSource.Token;
            try
            {
#if NET7_0_OR_GREATER
                using (Stream stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false))
                using (StreamReader reader = new StreamReader(stream))
                {
                    return await reader.ReadToEndAsync(token).ConfigureAwait(false);
                }
#else
                // Not every stream honours the token passed to ReadAsync, disposing the response aborts the underlying connection
                using (token.Register(() => response.Dispose()))
                using (Stream stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using (MemoryStream buffer = new MemoryStream())
                {
                    await stream.CopyToAsync(buffer, 81920, token).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    buffer.Position = 0;
                    using (StreamReader reader = new StreamReader(buffer))
                    {
                        return await reader.ReadToEndAsync().ConfigureAwait(false);
                    }
                }
#endif
            }
            catch (Exception ex) when (token.IsCancellationRequested)
            {
                if (callerToken.IsCancellationRequested)
                {
#if NET5_0_OR_GREATER
                    throw new TaskCanceledException("Reading the response content was canceled.", ex, callerToken);
#else
                    throw new TaskCanceledException("Reading the response content was canceled.", ex);
#endif
                }

                string message = $"Reading the response content was canceled due to the configured HttpClient.Timeout of {timeout.TotalSeconds} seconds elapsing.";
                throw new TaskCanceledException(message, new TimeoutException(message, ex));
            }
        }

        /// <summary>
        /// Stops the timeout
        /// </summary>
        public void Dispose()
        {
            tokenSource.Dispose();
        }
    }
}
