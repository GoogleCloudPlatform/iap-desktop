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
using System.Threading;
using System.Windows.Forms;

namespace Google.Solutions.Terminal.Test.Controls
{
    [TestFixture]
    [RequiresInteraction]
    [Apartment(ApartmentState.STA)]
    public class TestRdpClientFullScreen
    {
        private class SampleRdpClient : RdpClient
        {
            public void SimulateLoggedOn()
            {
                OnBeforeConnect();
                OnAfterConnect();
                OnAfterLogin();
            }

            public void SimulateConnecting()
            {
                OnBeforeConnect();
            }

            public void RaiseRdpRequestGoFullScreen()
            {
                OnRdpRequestGoFullScreen(this, EventArgs.Empty);
            }

            public void RaiseRdpRequestLeaveFullScreen()
            {
                OnRdpRequestLeaveFullScreen(this, EventArgs.Empty);
            }

            public void RaiseRdpDisconnected(int disconnectReason)
            {
                OnRdpDisconnected(
                    this,
                    new IMsTscAxEvents_OnDisconnectedEvent(disconnectReason));
            }
        }

        private sealed class RdpClientHost : IDisposable
        {
            public Form Form { get; }
            public SampleRdpClient Client { get; }

            private RdpClientHost(Form form, SampleRdpClient client)
            {
                this.Form = form;
                this.Client = client;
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

                return new RdpClientHost(form, client);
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
        public void IsContainerFullScreen_WhenFirstClientIsFullScreen()
        {
            using (var host1 = RdpClientHost.Create())
            using (var host2 = RdpClientHost.Create())
            {
                host1.Client.SimulateLoggedOn();
                host2.Client.SimulateLoggedOn();

                try
                {
                    host1.Client.RaiseRdpRequestGoFullScreen();

                    Assert.That(host1.Client.IsContainerFullScreen, Is.True);
                    Assert.That(host2.Client.IsContainerFullScreen, Is.False);
                    Assert.That(host2.Client.CanEnterFullScreen, Is.False);
                }
                finally
                {
                    if (host1.Client.IsContainerFullScreen)
                    {
                        host1.Client.RaiseRdpRequestLeaveFullScreen();
                    }
                }
            }
        }

        [WindowsFormsTest]
        public void ContainerFullScreen_WhenSecondClientDisconnects()
        {
            using (var host1 = RdpClientHost.Create())
            using (var host2 = RdpClientHost.Create())
            {
                var host1InitialControlCount = host1.Client.Controls.Count;
                var host2InitialControlCount = host2.Client.Controls.Count;

                host1.Client.SimulateLoggedOn();
                host2.Client.SimulateConnecting();

                try
                {
                    host1.Client.RaiseRdpRequestGoFullScreen();
                    Assert.That(host1.Client.IsContainerFullScreen, Is.True);

                    //
                    // A second, non-fullscreen client disconnecting must not
                    // exit full-screen mode or move host1's controls into host2.
                    //
                    host2.Client.RaiseRdpDisconnected(516);

                    Assert.That(host1.Client.IsContainerFullScreen, Is.True);
                    Assert.That(
                        host2.Client.Controls,
                        Has.Count.EqualTo(host2InitialControlCount));
                }
                finally
                {
                    if (host1.Client.IsContainerFullScreen)
                    {
                        host1.Client.RaiseRdpRequestLeaveFullScreen();
                    }
                }

                Assert.That(host1.Client.IsContainerFullScreen, Is.False);
                Assert.That(
                    host1.Client.Controls,
                    Has.Count.EqualTo(host1InitialControlCount));
            }
        }

        [WindowsFormsTest]
        public void ContainerFullScreen_WhenSecondClientRequestsGoFullScreen()
        {
            using (var host1 = RdpClientHost.Create())
            using (var host2 = RdpClientHost.Create())
            {
                var host2InitialControlCount = host2.Client.Controls.Count;

                host1.Client.SimulateLoggedOn();
                host2.Client.SimulateLoggedOn();

                try
                {
                    host1.Client.RaiseRdpRequestGoFullScreen();
                    Assert.That(host1.Client.IsContainerFullScreen, Is.True);

                    host2.Client.RaiseRdpRequestGoFullScreen();

                    Assert.That(host1.Client.IsContainerFullScreen, Is.True);
                    Assert.That(host2.Client.IsContainerFullScreen, Is.False);
                    Assert.That(
                        host2.Client.Controls,
                        Has.Count.EqualTo(host2InitialControlCount));
                }
                finally
                {
                    if (host1.Client.IsContainerFullScreen)
                    {
                        host1.Client.RaiseRdpRequestLeaveFullScreen();
                    }
                }
            }
        }

        [WindowsFormsTest]
        public void OnFormClosing_WhenAnotherClientIsFullScreen()
        {
            using (var host1 = RdpClientHost.Create())
            using (var host2 = RdpClientHost.Create())
            {
                host1.Client.SimulateLoggedOn();

                var secondFormClosingCancelled = false;
                host2.Form.FormClosing += (_, args) =>
                {
                    secondFormClosingCancelled = args.Cancel;
                };

                try
                {
                    host1.Client.RaiseRdpRequestGoFullScreen();
                    Assert.That(host1.Client.IsContainerFullScreen, Is.True);

                    host2.Form.Close();

                    Assert.That(secondFormClosingCancelled, Is.False);
                    Assert.That(host1.Client.IsContainerFullScreen, Is.True);
                }
                finally
                {
                    if (host1.Client.IsContainerFullScreen)
                    {
                        host1.Client.RaiseRdpRequestLeaveFullScreen();
                    }
                }
            }
        }

        [WindowsFormsTest]
        public void Dispose_WhenOwningClientDisposedWhileFullScreen()
        {
            using (var host1 = RdpClientHost.Create())
            {
                host1.Client.SimulateLoggedOn();
                host1.Client.RaiseRdpRequestGoFullScreen();
                Assert.That(host1.Client.IsContainerFullScreen, Is.True);
            }

            using (var host2 = RdpClientHost.Create())
            {
                host2.Client.SimulateLoggedOn();

                Assert.That(host2.Client.CanEnterFullScreen, Is.True);

                try
                {
                    Assert.DoesNotThrow(() => host2.Client.RaiseRdpRequestGoFullScreen());
                    Assert.That(host2.Client.IsContainerFullScreen, Is.True);
                }
                finally
                {
                    if (host2.Client.IsContainerFullScreen)
                    {
                        host2.Client.RaiseRdpRequestLeaveFullScreen();
                    }
                }
            }
        }

        [WindowsFormsTest]
        public void ContainerFullScreen_WhenPreviousMainWindowDisposed()
        {
            using (var host1 = RdpClientHost.Create())
            {
                host1.Client.SimulateLoggedOn();

                host1.Client.RaiseRdpRequestGoFullScreen();
                Assert.That(host1.Client.IsContainerFullScreen, Is.True);

                host1.Client.RaiseRdpRequestLeaveFullScreen();
                Assert.That(host1.Client.IsContainerFullScreen, Is.False);
            }

            using (var host2 = RdpClientHost.Create())
            {
                host2.Client.SimulateLoggedOn();

                try
                {
                    Assert.DoesNotThrow(() => host2.Client.RaiseRdpRequestGoFullScreen());
                    Assert.That(host2.Client.IsContainerFullScreen, Is.True);
                }
                finally
                {
                    if (host2.Client.IsContainerFullScreen)
                    {
                        host2.Client.RaiseRdpRequestLeaveFullScreen();
                    }
                }
            }
        }
    }
}
