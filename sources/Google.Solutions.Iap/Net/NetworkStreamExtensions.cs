//
// Copyright 2019 Google LLC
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

using Google.Solutions.Common.Diagnostics;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Google.Solutions.Iap.Net
{
    /// <summary>
    /// Extension methods for INetworkStream.
    /// </summary>
    public static class NetworkStreamExtensions
    {
        /// <summary>
        /// Relay data from one stream to another. Similar to CopyTo, but
        /// also closes the write-side if the read-side is closed.
        /// </summary>
        public static Task RelayToAsync(
            this INetworkStream readStream,
            INetworkStream writeStream,
            int bufferSize,
            CancellationToken token)
        {
            return Task.Run(async () =>
            {
                var buffer = new byte[bufferSize];

                while (true)
                {
                    token.ThrowIfCancellationRequested();

                    try
                    {
                        IapTraceSource.Log.TraceVerbose(
                            "NetworkStream [{0} > {1}]: Reading...",
                            readStream,
                            writeStream);

                        var bytesRead = await readStream
                            .ReadAsync(
                                buffer,
                                0,
                                buffer.Length,
                                token)
                            .ConfigureAwait(false);

                        if (bytesRead > 0)
                        {
                            IapTraceSource.Log.TraceVerbose(
                                "NetworkStream [{0} > {1}]: Relaying {2} bytes",
                                readStream,
                                writeStream,
                                bytesRead);

                            await writeStream
                                .WriteAsync(buffer, 0, bytesRead, token)
                                .ConfigureAwait(false);
                        }
                        else
                        {
                            IapTraceSource.Log.TraceVerbose(
                                "NetworkStream [{0} > {1}]: " +
                                "gracefully closed connection",
                                readStream,
                                writeStream);

                            //
                            // Propagate close-event to the other stream.
                            //

                            await closeWriteStreamAsync()
                                .ConfigureAwait(false);

                            break;
                        }
                    }
                    catch (OperationCanceledException)
                    when (token.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (NetworkStreamClosedException e)
                    {
                        IapTraceSource.Log.TraceWarning(
                            "NetworkStream [{0} > {1}]: " +
                            "forcefully closed connection: {2}",
                            readStream,
                            writeStream,
                            e.Message);

                        if (!token.IsCancellationRequested)
                        {
                            //
                            // Propagate close-event to the other stream.
                            //

                            await closeWriteStreamAsync()
                                .ConfigureAwait(false);
                        }

                        break;
                    }

                    catch (Exception e)
                    {
                        IapTraceSource.Log.TraceWarning(
                            "NetworkStream [{0} > {1}]: " +
                            "Caught unhandled exception: {2}",
                            readStream,
                            writeStream,
                            e);

                        if (!token.IsCancellationRequested)
                        {
                            //
                            // Propagate close-event to the other stream.
                            //

                            await closeWriteStreamAsync()
                                .ConfigureAwait(false);
                        }

                        throw;
                    }
                }

                async Task closeWriteStreamAsync()
                {
                    try
                    {
                        await writeStream
                            .CloseAsync(token)
                            .ConfigureAwait(false);
                    }
                    catch (Exception closeException)
                    {
                        IapTraceSource.Log.TraceVerbose(
                            "NetworkStream [{0} > {1}]: " +
                            "Closing write stream failed: {2}",
                            readStream,
                            writeStream,
                            closeException);
                    }
                }
            });
        }
    }
}
