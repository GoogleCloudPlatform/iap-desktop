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

using AxMSTSCLib;
using Google.Solutions.Terminal.Controls;
using Google.Solutions.Testing.Apis;
using Google.Solutions.Testing.Apis.Integration;
using NUnit.Framework;
using System;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace Google.Solutions.Terminal.Test.Controls
{
    [TestFixture]
    [Apartment(ApartmentState.STA)]
    public class TestRdpClientLogonError
    {
        private class SampleRdpClient : RdpClient
        {
            public void SimulateConnecting()
            {
                OnBeforeConnect();
            }

            public void SimulateConnected()
            {
                OnBeforeConnect();
                OnAfterConnect();
            }

            public void SimulateLoggedOn()
            {
                OnBeforeConnect();
                OnAfterConnect();
                OnAfterLogin();
            }

            public void RaiseRdpLogonError(int errorCode)
            {
                OnRdpLogonError(
                    this,
                    new IMsTscAxEvents_OnLogonErrorEvent(errorCode));
            }

            public void RaiseRdpRequestGoFullScreen()
            {
                OnRdpRequestGoFullScreen(this, EventArgs.Empty);
            }

            public void RaiseRdpRequestLeaveFullScreen()
            {
                OnRdpRequestLeaveFullScreen(this, EventArgs.Empty);
            }
        }

        private sealed class RdpClientHost : IDisposable
        {
            public Form Form { get; }
            public SampleRdpClient Client { get; }
            public ClientStatePanel StatePanel { get; }

            private RdpClientHost(
                Form form,
                SampleRdpClient client,
                ClientStatePanel statePanel)
            {
                this.Form = form;
                this.Client = client;
                this.StatePanel = statePanel;
            }

            public static RdpClientHost Create()
            {
                var form = new Form()
                {
                    Size = new Size(800, 600),
                    StartPosition = FormStartPosition.Manual,
                    Location = new Point(-2000, -2000),
                    ShowInTaskbar = false
                };

                var client = new SampleRdpClient()
                {
                    Dock = DockStyle.Fill,
                    Size = form.ClientSize,
                    MainWindow = form,
                    EnableAutoResize = false
                };

                form.Controls.Add(client);
                form.Show();
                WindowsFormsTest.DoEvents();

                var statePanel = client.Controls
                    .OfType<ClientStatePanel>()
                    .Single();

                return new RdpClientHost(form, client, statePanel);
            }

            public void Dispose()
            {
                if (!this.Form.IsDisposed)
                {
                    this.Form.Dispose();
                }
            }
        }

        [WindowsFormsTest]
        public void OnRdpLogonError_WhenConnecting_ThenStateRemainsConnecting(
            [Values(-1, 0, 1, 2, 3)] int errorCode)
        {
            using (var host = RdpClientHost.Create())
            {
                host.Client.SimulateConnecting();

                var failureEvents = 0;
                var closedEvents = 0;
                host.Client.ConnectionFailed += (_, args) => failureEvents++;
                host.Client.ConnectionClosed += (_, args) => closedEvents++;

                host.Client.RaiseRdpLogonError(errorCode);

                Assert.That(host.Client.State, Is.EqualTo(ClientState.Connecting));
                Assert.That(failureEvents, Is.Zero);
                Assert.That(closedEvents, Is.Zero);
            }
        }

        [WindowsFormsTest]
        public void OnRdpLogonError_WhenConnected_ThenStateRemainsConnected(
            [Values(
                -1073741715, // STATUS_LOGON_FAILURE
                -1073741714, // STATUS_ACCOUNT_RESTRICTION
                -1073741276, // STATUS_PASSWORD_MUST_CHANGE
                -7,
                -2,
                -1,          // ERROR_CODE_ACCESS_DENIED
                0,           // LOGON_FAILED_BAD_PASSWORD
                1,           // LOGON_FAILED_UPDATE_PASSWORD
                2,           // LOGON_FAILED_OTHER
                3,           // LOGON_WARNING
                999)] int errorCode)
        {
            using (var host = RdpClientHost.Create())
            {
                host.Client.SimulateConnected();

                var failureEvents = 0;
                var closedEvents = 0;
                host.Client.ConnectionFailed += (_, args) => failureEvents++;
                host.Client.ConnectionClosed += (_, args) => closedEvents++;

                host.Client.RaiseRdpLogonError(errorCode);

                Assert.That(host.Client.State, Is.EqualTo(ClientState.Connected));
                Assert.That(host.StatePanel.Visible, Is.False);
                Assert.That(failureEvents, Is.Zero);
                Assert.That(closedEvents, Is.Zero);
            }
        }

        [WindowsFormsTest]
        public void OnRdpLogonError_WhenLoggedOn_ThenStateRemainsLoggedOn(
            [Values(-1, 0, 1, 2, 3)] int errorCode)
        {
            using (var host = RdpClientHost.Create())
            {
                host.Client.SimulateLoggedOn();

                var failureEvents = 0;
                host.Client.ConnectionFailed += (_, args) => failureEvents++;

                host.Client.RaiseRdpLogonError(errorCode);

                Assert.That(host.Client.State, Is.EqualTo(ClientState.LoggedOn));
                Assert.That(host.StatePanel.Visible, Is.False);
                Assert.That(failureEvents, Is.Zero);
            }
        }

        [WindowsFormsTest]
        [RequiresInteraction]
        public void OnRdpLogonError_WhenFullScreen_ThenRemainsFullScreen()
        {
            using (var host = RdpClientHost.Create())
            {
                host.Client.SimulateLoggedOn();

                var failureEvents = 0;
                host.Client.ConnectionFailed += (_, args) => failureEvents++;

                try
                {
                    host.Client.RaiseRdpRequestGoFullScreen();
                    Assert.That(host.Client.IsContainerFullScreen, Is.True);

                    host.Client.RaiseRdpLogonError(2);

                    Assert.That(host.Client.IsContainerFullScreen, Is.True);
                    Assert.That(host.Client.State, Is.EqualTo(ClientState.LoggedOn));
                    Assert.That(failureEvents, Is.Zero);
                }
                finally
                {
                    if (host.Client.IsContainerFullScreen)
                    {
                        host.Client.RaiseRdpRequestLeaveFullScreen();
                    }
                }
            }
        }
    }
}
