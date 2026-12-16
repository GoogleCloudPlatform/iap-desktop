//
// Copyright 2026 Google LLC
//
// Licensed to the Apache Software Foundation (ASF) under one
// or more contributor license agreements.  See the NOTICE file
// distributed with this work for additional information
// regarding copyright ownership.  The ASF licenses this file
// to you under the Apache License, Version 2.0 (the
// "License"); you may not use this file except in compliance
// with the License.  You may obtain a copy of the License at
// 
//   http://www.apache.org/licenses/LICENSE-2.0
// 
// Unless required by applicable law or agreed to in writing,
// software distributed under the License is distributed on an
// "AS IS" BASIS, WITHOUT WARRANTIES OR CONDITIONS OF ANY
// KIND, either express or implied.  See the License for the
// specific language governing permissions and limitations
// under the License.
//

using Google.Solutions.Iap.Net;
using Google.Solutions.Testing.Apis;
using Moq;
using NUnit.Framework;
using System;
using System.IO;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;

namespace Google.Solutions.Iap.Test.Net
{
    [TestFixture]
    public class TestNetworkStreamExtensions
    {
        //---------------------------------------------------------------------
        // Relay.
        //---------------------------------------------------------------------

        [Test]
        public async Task RelayTo_WhenReadReturnsDataThenZero_ThenForwardsDataAndClosesWriteStream()
        {
            var payload = new byte[] { 1, 2, 3, 4 };
            var readCall = 0;
            byte[]? written = null;

            var readStream = new Mock<INetworkStream>();
            readStream
                .Setup(s => s.ReadAsync(
                    It.IsAny<byte[]>(),
                    It.IsAny<int>(),
                    It.IsAny<int>(),
                    It.IsAny<CancellationToken>()))
                .Returns<byte[], int, int, CancellationToken>((buffer, offset, _, __) =>
                {
                    if (readCall++ == 0)
                    {
                        Array.Copy(payload, 0, buffer, offset, payload.Length);
                        return Task.FromResult(payload.Length);
                    }

                    return Task.FromResult(0);
                });

            var writeStream = new Mock<INetworkStream>();
            writeStream
                .Setup(s => s.WriteAsync(
                    It.IsAny<byte[]>(),
                    It.IsAny<int>(),
                    It.IsAny<int>(),
                    It.IsAny<CancellationToken>()))
                .Returns<byte[], int, int, CancellationToken>((buffer, offset, count, _) =>
                {
                    written = new byte[count];
                    Array.Copy(buffer, offset, written, 0, count);
                    return Task.CompletedTask;
                });

            await readStream.Object.RelayToAsync(
                    writeStream.Object,
                    16,
                    CancellationToken.None)
                .ConfigureAwait(false);

            Assert.That(written, Is.EqualTo(payload));
            writeStream.Verify(
                s => s.CloseAsync(It.IsAny<CancellationToken>()),
                Times.Once);
        }

        [Test]
        public async Task RelayTo_WhenReadThrowsNetworkStreamClosed_ThenClosesWriteStreamAndReturns()
        {
            var readStream = new Mock<INetworkStream>();
            readStream
                .Setup(s => s.ReadAsync(
                    It.IsAny<byte[]>(),
                    It.IsAny<int>(),
                    It.IsAny<int>(),
                    It.IsAny<CancellationToken>()))
                .ThrowsAsync(new NetworkStreamClosedException("closed"));

            var writeStream = new Mock<INetworkStream>();

            await readStream.Object.RelayToAsync(
                    writeStream.Object,
                    16,
                    CancellationToken.None)
                .ConfigureAwait(false);

            writeStream.Verify(
                s => s.CloseAsync(It.IsAny<CancellationToken>()),
                Times.Once);
        }

        [Test]
        public async Task RelayTo_WhenCloseAfterNetworkStreamClosedFails_ThenReturnsNormally()
        {
            var readStream = new Mock<INetworkStream>();
            readStream
                .Setup(s => s.ReadAsync(
                    It.IsAny<byte[]>(),
                    It.IsAny<int>(),
                    It.IsAny<int>(),
                    It.IsAny<CancellationToken>()))
                .ThrowsAsync(new NetworkStreamClosedException("closed"));

            var writeStream = new Mock<INetworkStream>();
            writeStream
                .Setup(s => s.CloseAsync(It.IsAny<CancellationToken>()))
                .ThrowsAsync(new WebSocketStreamClosedByClientException());

            await readStream.Object.RelayToAsync(
                    writeStream.Object,
                    16,
                    CancellationToken.None)
                .ConfigureAwait(false);

            writeStream.Verify(
                s => s.CloseAsync(It.IsAny<CancellationToken>()),
                Times.Once);
        }

        [Test]
        public async Task RelayTo_WhenReadThrowsUnhandledException_ThenClosesWriteStreamAndRethrows()
        {
            var inner = new SocketException((int)SocketError.ConnectionReset);
            var outer = new WebSocketException(
                (int)SocketError.ConnectionReset,
                new IOException("transport reset", inner));

            var readStream = new Mock<INetworkStream>();
            readStream
                .Setup(s => s.ReadAsync(
                    It.IsAny<byte[]>(),
                    It.IsAny<int>(),
                    It.IsAny<int>(),
                    It.IsAny<CancellationToken>()))
                .ThrowsAsync(outer);

            var writeStream = new Mock<INetworkStream>();

            await ExceptionAssert
                .ThrowsAsync<WebSocketException>(
                    () => readStream.Object.RelayToAsync(
                        writeStream.Object,
                        16,
                        CancellationToken.None))
                .ConfigureAwait(false);

            writeStream.Verify(
                s => s.CloseAsync(It.IsAny<CancellationToken>()),
                Times.Once);
        }

        [Test]
        public async Task RelayTo_WhenCloseAfterUnhandledExceptionFails_ThenOriginalExceptionIsRethrown()
        {
            var readStream = new Mock<INetworkStream>();
            readStream
                .Setup(s => s.ReadAsync(
                    It.IsAny<byte[]>(),
                    It.IsAny<int>(),
                    It.IsAny<int>(),
                    It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("read failed"));

            var writeStream = new Mock<INetworkStream>();
            writeStream
                .Setup(s => s.CloseAsync(It.IsAny<CancellationToken>()))
                .ThrowsAsync(new IOException("close failed"));

            var exception = await ExceptionAssert
                .ThrowsAsync<InvalidOperationException>(
                    () => readStream.Object.RelayToAsync(
                        writeStream.Object,
                        16,
                        CancellationToken.None))
                .ConfigureAwait(false);

            Assert.That(exception.Message, Is.EqualTo("read failed"));
            writeStream.Verify(
                s => s.CloseAsync(It.IsAny<CancellationToken>()),
                Times.Once);
        }

        [Test]
        public async Task RelayTo_WhenCancelled_ThenDoesNotCloseWriteStream()
        {
            using (var cts = new CancellationTokenSource())
            {
                var readStream = new Mock<INetworkStream>();
                readStream
                    .Setup(s => s.ReadAsync(
                        It.IsAny<byte[]>(),
                        It.IsAny<int>(),
                        It.IsAny<int>(),
                        It.IsAny<CancellationToken>()))
                    .Returns<byte[], int, int, CancellationToken>(async (_, __, ___, token) =>
                    {
                        cts.Cancel();
                        await Task.Delay(Timeout.InfiniteTimeSpan, token)
                            .ConfigureAwait(false);
                        return 0;
                    });

                var writeStream = new Mock<INetworkStream>();

                await ExceptionAssert
                    .ThrowsAsync<TaskCanceledException>(
                        () => readStream.Object.RelayToAsync(
                            writeStream.Object,
                            16,
                            cts.Token))
                    .ConfigureAwait(false);

                writeStream.Verify(
                    s => s.CloseAsync(It.IsAny<CancellationToken>()),
                    Times.Never);
            }
        }

        [Test]
        public async Task RelayTo_WhenUnrequestedCancellationThrown_ThenClosesWriteStreamAndRethrows()
        {
            var readStream = new Mock<INetworkStream>();
            readStream
                .Setup(s => s.ReadAsync(
                    It.IsAny<byte[]>(),
                    It.IsAny<int>(),
                    It.IsAny<int>(),
                    It.IsAny<CancellationToken>()))
                .ThrowsAsync(new TaskCanceledException("sibling closed stream"));

            var writeStream = new Mock<INetworkStream>();

            await ExceptionAssert
                .ThrowsAsync<TaskCanceledException>(
                    () => readStream.Object.RelayToAsync(
                        writeStream.Object,
                        16,
                        CancellationToken.None))
                .ConfigureAwait(false);

            writeStream.Verify(
                s => s.CloseAsync(It.IsAny<CancellationToken>()),
                Times.Once);
        }
    }
}
