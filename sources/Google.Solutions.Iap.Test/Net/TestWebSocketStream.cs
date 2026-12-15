//
// Copyright 2022 Google LLC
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
using Google.Solutions.Iap.Test.Util;
using Google.Solutions.Testing.Apis;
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
    public class TestWebSocketStream : IapFixtureBase
    {
        private WebSocketServer? server;

        private WebSocketServer Server
            => this.server ?? throw new InvalidOperationException();

        [OneTimeSetUp]
        public void StartServer()
        {
            this.server = new WebSocketServer();
        }

        [OneTimeTearDown]
        public void StopServer()
        {
            this.server?.Dispose();
        }

        private static byte[] FillBuffer(uint size)
        {
            var buffer = new byte[size];

            for (uint i = 0; i < size; i++)
            {
                buffer[i] = (byte)i;
            }

            return buffer;
        }

        //---------------------------------------------------------------------
        // Read: closing.
        //---------------------------------------------------------------------

        [Test]
        public async Task Read_WhenServerClosesConnectionWithError()
        {
            using (var connection = await this.Server.ConnectAsync())
            {
                await connection.Server
                    .CloseOutputAsync(WebSocketCloseStatus.InternalServerError)
                    .ConfigureAwait(false);

                using (var clientStream = new WebSocketStream(connection.Client))
                {
                    var buffer = new byte[32];

                    try
                    {
                        await clientStream
                            .ReadAsync(buffer, 0, buffer.Length, CancellationToken.None)
                            .ConfigureAwait(false);

                        Assert.Fail();
                    }
                    catch (WebSocketStreamClosedByServerException e)
                    {
                        Assert.That(
                            e.CloseStatus, Is.EqualTo(WebSocketCloseStatus.InternalServerError));
                        Assert.That(
                            e.CloseStatusDescription, Is.EqualTo(WebSocketCloseStatus.InternalServerError.ToString()));
                    }

                    await ExceptionAssert
                        .ThrowsAsync<NetworkStreamClosedException>(() => clientStream
                            .ReadAsync(buffer, 0, buffer.Length, CancellationToken.None))
                        .ConfigureAwait(false);
                }
            }
        }

        [Test]
        public async Task Read_WhenConnectionClosedByClient()
        {
            using (var connection = await this.Server.ConnectAsync())
            {
                using (var clientStream = new WebSocketStream(connection.Client))
                {
                    await clientStream
                        .CloseAsync(CancellationToken.None)
                        .ConfigureAwait(false);

                    var buffer = new byte[32];
                    await ExceptionAssert
                        .ThrowsAsync<NetworkStreamClosedException>(() => clientStream
                            .ReadAsync(buffer, 0, buffer.Length, CancellationToken.None))
                        .ConfigureAwait(false);
                }
            }
        }

        [Test]
        public async Task Read_WhenServerClosesConnectionNormally()
        {
            using (var connection = await this.Server.ConnectAsync())
            {
                await connection.Server
                    .CloseOutputAsync(WebSocketCloseStatus.NormalClosure)
                    .ConfigureAwait(false);

                using (var clientStream = new WebSocketStream(connection.Client))
                {
                    var buffer = new byte[32];

                    var bytesRead = await clientStream
                        .ReadAsync(buffer, 0, buffer.Length, CancellationToken.None)
                        .ConfigureAwait(false);

                    Assert.That(bytesRead, Is.Zero);
                }
            }
        }

        [Test]
        public async Task Read_WhenServerClosesConnectionAndReadSizeZero()
        {
            using (var connection = await this.Server.ConnectAsync())
            {
                await connection.Server
                    .CloseOutputAsync(WebSocketCloseStatus.NormalClosure)
                    .ConfigureAwait(false);

                using (var clientStream = new WebSocketStream(connection.Client))
                {
                    var bytesRead = await clientStream
                        .ReadAsync(Array.Empty<byte>(), 0, 0, CancellationToken.None)
                        .ConfigureAwait(false);

                    Assert.That(bytesRead, Is.Zero);
                }
            }
        }

        //---------------------------------------------------------------------
        // Read: frame >= buffer.
        //---------------------------------------------------------------------

        [Test]
        public async Task Read_WhenFrameSizeEqualsReadSize()
        {
            using (var connection = await this.Server.ConnectAsync())
            {
                var frame = FillBuffer(8);
                await connection.Server
                    .SendBinaryFrameAsync(frame)
                    .ConfigureAwait(false);

                using (var clientStream = new WebSocketStream(connection.Client))
                {
                    var buffer = new byte[8];
                    var bytesRead = await clientStream
                        .ReadAsync(buffer, 0, buffer.Length, CancellationToken.None)
                        .ConfigureAwait(false);

                    Assert.That(bytesRead, Is.EqualTo(8));
                    Assert.That(buffer, Is.EquivalentTo(frame));
                }
            }
        }

        [Test]
        public async Task Read_WhenFrameSizeEqualToTwiceReadSize()
        {
            using (var connection = await this.Server.ConnectAsync())
            {
                var frame = FillBuffer(8);
                await connection.Server
                    .SendBinaryFrameAsync(frame)
                    .ConfigureAwait(false);

                using (var clientStream = new WebSocketStream(connection.Client))
                {
                    var buffer = new byte[8];

                    // Read first half
                    var bytesRead = await clientStream
                        .ReadAsync(buffer, 0, 4, CancellationToken.None)
                        .ConfigureAwait(false);

                    // Read next half.
                    bytesRead += await clientStream
                        .ReadAsync(buffer, 4, 4, CancellationToken.None)
                        .ConfigureAwait(false);

                    Assert.That(bytesRead, Is.EqualTo(8));
                    Assert.That(buffer, Is.EquivalentTo(frame));
                }
            }
        }

        [Test]
        public async Task Read_WhenFrameLessThanSizeTwiceReadSize()
        {
            using (var connection = await this.Server.ConnectAsync())
            {
                var frame = FillBuffer(8);
                await connection.Server
                    .SendBinaryFrameAsync(frame)
                    .ConfigureAwait(false);

                using (var clientStream = new WebSocketStream(connection.Client))
                {
                    var buffer = new byte[9];

                    // Read first half
                    var bytesRead = await clientStream
                        .ReadAsync(buffer, 0, 4, CancellationToken.None)
                        .ConfigureAwait(false);

                    // Read next half.
                    bytesRead += await clientStream
                        .ReadAsync(buffer, 4, 5, CancellationToken.None)
                        .ConfigureAwait(false);

                    Assert.That(bytesRead, Is.EqualTo(8));
                }
            }
        }

        //---------------------------------------------------------------------
        // Read: frame < buffer.
        //---------------------------------------------------------------------

        [Test]
        public async Task Read_WhenFrameLessThanReadSize()
        {
            using (var connection = await this.Server.ConnectAsync())
            {
                // Send 2 frames
                var frame = FillBuffer(4);
                await connection.Server
                    .SendBinaryFrameAsync(frame)
                    .ConfigureAwait(false);
                await connection.Server
                    .SendBinaryFrameAsync(frame)
                    .ConfigureAwait(false);

                using (var clientStream = new WebSocketStream(connection.Client))
                {
                    // Use a buffer that could fit both frames.
                    var buffer = new byte[8];

                    // Read first frame
                    var bytesRead1 = await clientStream
                        .ReadAsync(buffer, 0, buffer.Length, CancellationToken.None)
                        .ConfigureAwait(false);

                    Assert.That(bytesRead1, Is.EqualTo(4));

                    var bytesRead2 = await clientStream
                        .ReadAsync(buffer, 0, buffer.Length, CancellationToken.None)
                        .ConfigureAwait(false);

                    Assert.That(bytesRead2, Is.EqualTo(4));
                }
            }
        }

        //---------------------------------------------------------------------
        // Write: closing.
        //---------------------------------------------------------------------

        [Test]
        public async Task Write_WhenServerClosedConnection()
        {
            using (var connection = await this.Server.ConnectAsync())
            {
                await connection.Server
                    .CloseOutputAsync(WebSocketCloseStatus.InternalServerError)
                    .ConfigureAwait(false);

                using (var clientStream = new WebSocketStream(connection.Client))
                {
                    var buffer = FillBuffer(8);
                    await clientStream
                        .WriteAsync(buffer, 0, buffer.Length, CancellationToken.None)
                        .ConfigureAwait(false);

                    var frame = new byte[8];
                    await connection.Server
                        .ReceiveBinaryFrameAsync(frame)
                        .ConfigureAwait(false);

                    Assert.That(frame, Is.EquivalentTo(buffer));
                }
            }
        }

        [Test]
        public async Task Write_WhenConnectionClosedByClient()
        {
            using (var connection = await this.Server.ConnectAsync())
            {
                using (var clientStream = new WebSocketStream(connection.Client))
                {
                    await clientStream
                        .CloseAsync(CancellationToken.None)
                        .ConfigureAwait(false);

                    var buffer = FillBuffer(8);
                    await ExceptionAssert
                        .ThrowsAsync<NetworkStreamClosedException>(() => clientStream
                            .WriteAsync(buffer, 0, buffer.Length, CancellationToken.None))
                        .ConfigureAwait(false);
                }
            }
        }

        //---------------------------------------------------------------------
        // Close.
        //---------------------------------------------------------------------

        [Test]
        public async Task Close_WhenConnectionClosedByClient()
        {
            using (var connection = await this.Server.ConnectAsync())
            {
                using (var clientStream = new WebSocketStream(connection.Client))
                {
                    await clientStream
                        .CloseAsync(CancellationToken.None)
                        .ConfigureAwait(false);

                    await ExceptionAssert
                        .ThrowsAsync<WebSocketStreamClosedByClientException>(() => clientStream
                            .CloseAsync(CancellationToken.None))
                        .ConfigureAwait(false);
                }
            }
        }

        //---------------------------------------------------------------------
        // Abnormal disconnects.
        //---------------------------------------------------------------------

        private sealed class FakeWebSocket : WebSocket
        {
            public Func<CancellationToken, Task<WebSocketReceiveResult>>? OnReceive { get; set; }
            public Func<CancellationToken, Task>? OnSend { get; set; }
            public Func<CancellationToken, Task>? OnCloseOutput { get; set; }

            public WebSocketState CurrentState { get; set; } = WebSocketState.Open;
            public override WebSocketCloseStatus? CloseStatus => null;
            public override string? CloseStatusDescription => null;
            public override WebSocketState State => this.CurrentState;
            public override string? SubProtocol => null;

            public override void Abort()
            {
                this.CurrentState = WebSocketState.Aborted;
            }

            public override Task CloseAsync(
                WebSocketCloseStatus closeStatus,
                string? statusDescription,
                CancellationToken cancellationToken)
            {
                this.CurrentState = WebSocketState.Closed;
                return Task.CompletedTask;
            }

            public override Task CloseOutputAsync(
                WebSocketCloseStatus closeStatus,
                string? statusDescription,
                CancellationToken cancellationToken)
            {
                if (this.OnCloseOutput != null)
                {
                    return this.OnCloseOutput(cancellationToken);
                }

                this.CurrentState = WebSocketState.CloseSent;
                return Task.CompletedTask;
            }

            public override void Dispose()
            {
                this.CurrentState = WebSocketState.Closed;
            }

            public override Task<WebSocketReceiveResult> ReceiveAsync(
                ArraySegment<byte> buffer,
                CancellationToken cancellationToken)
            {
                if (this.OnReceive != null)
                {
                    return this.OnReceive(cancellationToken);
                }

                return Task.FromResult(new WebSocketReceiveResult(
                    0,
                    WebSocketMessageType.Close,
                    true,
                    WebSocketCloseStatus.NormalClosure,
                    string.Empty));
            }

            public override Task SendAsync(
                ArraySegment<byte> buffer,
                WebSocketMessageType messageType,
                bool endOfMessage,
                CancellationToken cancellationToken)
            {
                if (this.OnSend != null)
                {
                    return this.OnSend(cancellationToken);
                }

                return Task.CompletedTask;
            }
        }

        [Test]
        public async Task Read_WhenSocketDisconnectsAbnormally_ThenThrowsClosedByServerException(
            [Values(
                SocketError.ConnectionAborted,
                SocketError.ConnectionReset,
                SocketError.NetworkReset,
                SocketError.TimedOut)] SocketError socketError)
        {
            var innerSocketError = new SocketException((int)socketError);
            var socket = new FakeWebSocket()
            {
                OnReceive = _ => throw new WebSocketException(
                    (int)socketError,
                    new IOException("transport failed", innerSocketError))
            };

            using (var clientStream = new WebSocketStream(socket))
            {
                var buffer = new byte[16];
                var exception = await ExceptionAssert
                    .ThrowsAsync<WebSocketStreamClosedByServerException>(() => clientStream
                        .ReadAsync(buffer, 0, buffer.Length, CancellationToken.None))
                    .ConfigureAwait(false);

                Assert.That(exception.CloseStatus, Is.EqualTo((WebSocketCloseStatus)1006));
                Assert.That(exception.CloseStatusDescription, Does.Contain(innerSocketError.Message));
            }
        }

        [Test]
        public async Task Read_WhenWebSocketExceptionHasNativeSocketError_ThenThrowsClosedByServerException(
            [Values(
                SocketError.ConnectionAborted,
                SocketError.ConnectionReset,
                SocketError.NetworkReset,
                SocketError.TimedOut)] SocketError socketError)
        {
            var socket = new FakeWebSocket()
            {
                OnReceive = _ => throw new WebSocketException((int)socketError, "native error")
            };

            using (var clientStream = new WebSocketStream(socket))
            {
                var buffer = new byte[16];
                var exception = await ExceptionAssert
                    .ThrowsAsync<WebSocketStreamClosedByServerException>(() => clientStream
                        .ReadAsync(buffer, 0, buffer.Length, CancellationToken.None))
                    .ConfigureAwait(false);

                Assert.That(exception.CloseStatus, Is.EqualTo((WebSocketCloseStatus)1006));
            }
        }

        [Test]
        public async Task Read_WhenSocketResetNestedInAggregateException_ThenThrowsClosedByServerException()
        {
            var socket = new FakeWebSocket()
            {
                OnReceive = _ => throw new AggregateException(
                    new InvalidOperationException("unrelated"),
                    new SocketException((int)SocketError.ConnectionReset))
            };

            using (var clientStream = new WebSocketStream(socket))
            {
                var buffer = new byte[16];
                var exception = await ExceptionAssert
                    .ThrowsAsync<WebSocketStreamClosedByServerException>(() => clientStream
                        .ReadAsync(buffer, 0, buffer.Length, CancellationToken.None))
                    .ConfigureAwait(false);

                Assert.That(exception.CloseStatus, Is.EqualTo((WebSocketCloseStatus)1006));
            }
        }

        [Test]
        public async Task Read_WhenWebSocketFaultsOrAborts_ThenThrowsClosedByServerException(
            [Values(
                WebSocketError.ConnectionClosedPrematurely,
                WebSocketError.Faulted,
                WebSocketError.InvalidState)] WebSocketError webSocketError)
        {
            var socket = new FakeWebSocket();
            socket.OnReceive = _ =>
            {
                if (webSocketError == WebSocketError.InvalidState)
                {
                    socket.CurrentState = WebSocketState.Aborted;
                }

                throw new WebSocketException(webSocketError, "aborted");
            };

            using (var clientStream = new WebSocketStream(socket))
            {
                var buffer = new byte[16];
                var exception = await ExceptionAssert
                    .ThrowsAsync<WebSocketStreamClosedByServerException>(() => clientStream
                        .ReadAsync(buffer, 0, buffer.Length, CancellationToken.None))
                    .ConfigureAwait(false);

                Assert.That(exception.CloseStatus, Is.EqualTo((WebSocketCloseStatus)1006));
            }
        }

        [Test]
        public async Task Read_WhenInvalidStateAndNotAborted_ThenRethrowsWebSocketException()
        {
            var socket = new FakeWebSocket();
            socket.OnReceive = _ =>
            {
                socket.CurrentState = WebSocketState.Closed;
                throw new WebSocketException(WebSocketError.InvalidState, "closed");
            };

            using (var clientStream = new WebSocketStream(socket))
            {
                var buffer = new byte[16];
                await ExceptionAssert
                    .ThrowsAsync<WebSocketException>(() => clientStream
                        .ReadAsync(buffer, 0, buffer.Length, CancellationToken.None))
                    .ConfigureAwait(false);
            }
        }

        [Test]
        public async Task Write_WhenSocketDisconnectsAbnormally_ThenThrowsClosedByServerException(
            [Values(
                SocketError.ConnectionAborted,
                SocketError.ConnectionReset,
                SocketError.NetworkReset,
                SocketError.TimedOut)] SocketError socketError)
        {
            var innerSocketError = new SocketException((int)socketError);
            var socket = new FakeWebSocket()
            {
                OnSend = _ => throw new WebSocketException(
                    (int)socketError,
                    new IOException("transport failed", innerSocketError))
            };

            using (var clientStream = new WebSocketStream(socket))
            {
                var buffer = FillBuffer(8);
                var exception = await ExceptionAssert
                    .ThrowsAsync<WebSocketStreamClosedByServerException>(() => clientStream
                        .WriteAsync(buffer, 0, buffer.Length, CancellationToken.None))
                    .ConfigureAwait(false);

                Assert.That(exception.CloseStatus, Is.EqualTo((WebSocketCloseStatus)1006));
                Assert.That(exception.CloseStatusDescription, Does.Contain(innerSocketError.Message));
            }
        }

        [Test]
        public async Task Write_WhenWebSocketFaultsOrAborts_ThenThrowsClosedByServerException(
            [Values(
                WebSocketError.ConnectionClosedPrematurely,
                WebSocketError.Faulted,
                WebSocketError.InvalidState)] WebSocketError webSocketError)
        {
            var socket = new FakeWebSocket();
            socket.OnSend = _ =>
            {
                if (webSocketError == WebSocketError.InvalidState)
                {
                    socket.CurrentState = WebSocketState.Aborted;
                }

                throw new WebSocketException(webSocketError, "aborted");
            };

            using (var clientStream = new WebSocketStream(socket))
            {
                var buffer = FillBuffer(8);
                var exception = await ExceptionAssert
                    .ThrowsAsync<WebSocketStreamClosedByServerException>(() => clientStream
                        .WriteAsync(buffer, 0, buffer.Length, CancellationToken.None))
                    .ConfigureAwait(false);

                Assert.That(exception.CloseStatus, Is.EqualTo((WebSocketCloseStatus)1006));
            }
        }

        [Test]
        public async Task Close_WhenSocketDisconnectsAbnormally_ThenIgnoresError(
            [Values(
                SocketError.ConnectionAborted,
                SocketError.ConnectionReset,
                SocketError.NetworkReset,
                SocketError.TimedOut)] SocketError socketError)
        {
            var socket = new FakeWebSocket()
            {
                OnCloseOutput = _ => throw new WebSocketException(
                    (int)socketError,
                    new SocketException((int)socketError))
            };

            using (var clientStream = new WebSocketStream(socket))
            {
                await clientStream
                    .CloseAsync(CancellationToken.None)
                    .ConfigureAwait(false);
            }
        }
    }
}
