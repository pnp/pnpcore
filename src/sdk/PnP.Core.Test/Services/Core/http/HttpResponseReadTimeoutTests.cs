using Microsoft.VisualStudio.TestTools.UnitTesting;
using PnP.Core.Services;
using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PnP.Core.Test.Services
{
    /// <summary>
    /// Tests for reading a response body under the HTTP timeout and the caller's token, see https://github.com/pnp/pnpcore/issues/1933
    /// </summary>
    [TestClass]
    public class HttpResponseReadTimeoutTests
    {
        [TestMethod]
        public async Task ReadsCompleteBody()
        {
            using var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"value\":\"ok\"}") };
            using var readTimeout = new HttpResponseReadTimeout(TimeSpan.FromSeconds(5), CancellationToken.None);

            Assert.AreEqual("{\"value\":\"ok\"}", await readTimeout.ReadAsStringAsync(response));
        }

        [TestMethod]
        public async Task StalledBodyFailsWhenTimeoutElapses()
        {
            using var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new StalledStream()) };
            using var readTimeout = new HttpResponseReadTimeout(TimeSpan.FromMilliseconds(200), CancellationToken.None);

            var ex = await Assert.ThrowsExceptionAsync<TaskCanceledException>(() => ReadWithSafetyNet(readTimeout, response));
            Assert.IsInstanceOfType(ex.InnerException, typeof(TimeoutException));
        }

        [TestMethod]
        public async Task StalledBodyFailsWhenCallerTokenIsCancelled()
        {
            using var cts = new CancellationTokenSource();
            using var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new StalledStream()) };
            using var readTimeout = new HttpResponseReadTimeout(Timeout.InfiniteTimeSpan, cts.Token);
            cts.CancelAfter(TimeSpan.FromMilliseconds(200));

            var ex = await Assert.ThrowsExceptionAsync<TaskCanceledException>(() => ReadWithSafetyNet(readTimeout, response));
            Assert.IsNotInstanceOfType(ex.InnerException, typeof(TimeoutException));
            Assert.AreEqual(cts.Token, ex.CancellationToken);
        }

        // Fails the test instead of hanging the test run when the read is not stopped
        private static async Task<string> ReadWithSafetyNet(HttpResponseReadTimeout readTimeout, HttpResponseMessage response)
        {
            var read = readTimeout.ReadAsStringAsync(response);
            if (await Task.WhenAny(read, Task.Delay(TimeSpan.FromSeconds(10))) != read)
            {
                Assert.Fail("Reading the stalled response body was not stopped");
            }
            return await read;
        }

        /// <summary>
        /// Body that never arrives, honours cancellation like a socket read
        /// </summary>
        private sealed class StalledStream : Stream
        {
            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => 0; set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return 0;
            }
            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
                => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }
}
