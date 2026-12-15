//
// Copyright 2020 Google LLC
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

using Google.Solutions.Apis.Auth;
using Google.Solutions.Apis.Locator;
using Google.Solutions.Iap.Net;
using Google.Solutions.Iap.Protocol;
using Google.Solutions.Testing.Apis;
using Google.Solutions.Testing.Apis.Integration;
using Moq;
using NUnit.Framework;
using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;

#pragma warning disable CS4014 // Because this call is not awaited, execution of the current method continues before the call is completed

namespace Google.Solutions.Iap.Test
{
    [TestFixture]
    [UsesCloudResources]
    public class TestIapListener : IapFixtureBase
    {
        private static void FillArray(byte[] array)
        {
            for (var i = 0; i < array.Length; i++)
            {
                array[i] = (byte)('A' + (i % 26));
            }
        }

        //---------------------------------------------------------------------
        // Relay.
        //---------------------------------------------------------------------

        [Test]
        public async Task Relay_WhenReadReturnsDataThenZero_ThenForwardsDataAndClosesWriteStream()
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

            await IapListener
                .RelayAsync(
                    readStream.Object,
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
        public async Task Relay_WhenReadThrowsNetworkStreamClosed_ThenClosesWriteStreamAndReturns()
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

            await IapListener
                .RelayAsync(
                    readStream.Object,
                    writeStream.Object,
                    16,
                    CancellationToken.None)
                .ConfigureAwait(false);

            writeStream.Verify(
                s => s.CloseAsync(It.IsAny<CancellationToken>()),
                Times.Once);
        }

        [Test]
        public async Task Relay_WhenCloseAfterNetworkStreamClosedFails_ThenReturnsNormally()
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

            await IapListener
                .RelayAsync(
                    readStream.Object,
                    writeStream.Object,
                    16,
                    CancellationToken.None)
                .ConfigureAwait(false);

            writeStream.Verify(
                s => s.CloseAsync(It.IsAny<CancellationToken>()),
                Times.Once);
        }

        [Test]
        public async Task Relay_WhenReadThrowsUnhandledException_ThenClosesWriteStreamAndRethrows()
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
                    () => IapListener
                        .RelayAsync(
                            readStream.Object,
                            writeStream.Object,
                            16,
                            CancellationToken.None))
                .ConfigureAwait(false);

            writeStream.Verify(
                s => s.CloseAsync(It.IsAny<CancellationToken>()),
                Times.Once);
        }

        [Test]
        public async Task Relay_WhenCloseAfterUnhandledExceptionFails_ThenOriginalExceptionIsRethrown()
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
                    () => IapListener
                        .RelayAsync(
                            readStream.Object,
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
        public async Task Relay_WhenCancelled_ThenDoesNotCloseWriteStream()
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
                        () => IapListener
                            .RelayAsync(
                                readStream.Object,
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
        public async Task Relay_WhenUnrequestedCancellationThrown_ThenClosesWriteStreamAndRethrows()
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
                    () => IapListener
                        .RelayAsync(
                            readStream.Object,
                            writeStream.Object,
                            16,
                            CancellationToken.None))
                .ConfigureAwait(false);

            writeStream.Verify(
                s => s.CloseAsync(It.IsAny<CancellationToken>()),
                Times.Once);
        }

        //---------------------------------------------------------------------
        // Listen.
        //---------------------------------------------------------------------

        [Test]
        public async Task Listen_WhenSendingMessagesToEchoServer_ThenStatisticsAreUpdated(
            [LinuxInstance(InitializeScript = InitializeScripts.InstallEchoServer)] ResourceTask<InstanceLocator> vm,
            [Credential(Role = PredefinedRole.IapTunnelUser)] ResourceTask<IAuthorization> auth,
            [Values(
                1,
                (int)SshRelayFormat.Data.MaxPayloadLength,
                (int)SshRelayFormat.Data.MaxPayloadLength * 2)] int length)
        {
            var policy = new Mock<IIapListenerPolicy>();
            policy.Setup(p => p.IsClientAllowed(It.IsAny<IPEndPoint>())).Returns(true);

            var message = new byte[length];
            FillArray(message);

            var locator = await vm;

            var client = new IapClient(
                IapClient.CreateEndpoint(),
                await auth,
                TestProject.UserAgent);

            var listener = new IapListener(
                client.GetTarget(
                    await vm,
                    7,
                    IapClient.DefaultNetworkInterface),
                policy.Object,
                null)
            {
                ClientAcceptLimit = 1 // Terminate after first connection.
            };

            listener.ListenAsync(CancellationToken.None).ContinueWith(_ => { });

            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            socket.Connect(listener.LocalEndpoint);

            var clientStreamStats = new NetworkStatistics();
            var clientStream = new SocketStream(socket, clientStreamStats);

            using (var tokenSource = new CancellationTokenSource())
            {
                // Write full payload.
                await clientStream
                    .WriteAsync(message, 0, message.Length, tokenSource.Token)
                    .ConfigureAwait(false);
                Assert.That(clientStreamStats.BytesTransmitted, Is.EqualTo(length));

                // Read entire response.
                var response = new byte[length];
                var totalBytesRead = 0;
                while (true)
                {
                    var bytesRead = await clientStream
                        .ReadAsync(
                            response,
                            totalBytesRead,
                            response.Length - totalBytesRead,
                            tokenSource.Token)
                        .ConfigureAwait(false);
                    totalBytesRead += bytesRead;

                    if (bytesRead == 0 || totalBytesRead >= length)
                    {
                        break;
                    }
                }

                await clientStream
                    .CloseAsync(tokenSource.Token)
                    .ConfigureAwait(false);

                await Task.Delay(50).ConfigureAwait(false);

                Assert.That(totalBytesRead, Is.EqualTo(length), "bytes read");
                Assert.That(clientStreamStats.BytesReceived, Is.EqualTo(length), "client received");
                Assert.That(listener.Statistics.BytesReceived, Is.EqualTo(length), "server received");
                Assert.That(listener.Statistics.BytesTransmitted, Is.EqualTo(length), "server sent");
            }
        }
    }
}
