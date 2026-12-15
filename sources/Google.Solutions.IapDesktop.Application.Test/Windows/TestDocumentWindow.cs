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

using Google.Solutions.IapDesktop.Application.Profile.Settings;
using Google.Solutions.IapDesktop.Application.Windows;
using Google.Solutions.IapDesktop.Core.ObjectModel;
using Google.Solutions.Testing.Application.Views;
using NUnit.Framework;
using System.Windows.Forms;
using WeifenLuo.WinFormsUI.Docking;

namespace Google.Solutions.IapDesktop.Application.Test.Windows
{
    [TestFixture]
    public class TestDocumentWindow : WindowTestFixtureBase
    {
        private class SampleDocumentWindow : DocumentWindow
        {
            public int DockBeginCount { get; private set; }
            public int DockEndCount { get; private set; }
            public bool CancelCloseInOverride { get; set; }

            public SampleDocumentWindow(
                IMainWindow mainWindow,
                ToolWindowStateRepository stateRepository)
                : base(mainWindow, stateRepository)
            {
            }

            protected override void OnFormClosing(FormClosingEventArgs e)
            {
                base.OnFormClosing(e);

                if (this.CancelCloseInOverride)
                {
                    e.Cancel = true;
                }
            }

            protected override void OnDockBegin()
            {
                this.DockBeginCount++;
                base.OnDockBegin();
            }

            protected override void OnDockEnd()
            {
                this.DockEndCount++;
                base.OnDockEnd();
            }
        }

        //---------------------------------------------------------------------
        // Drag/docking and close handling.
        //---------------------------------------------------------------------

        [Test]
        public void Close_WhenNotCancelled_ThenOnDockBeginIsNotInvoked()
        {
            using (var window = new SampleDocumentWindow(
                this.MainWindow,
                this.ServiceProvider.GetService<ToolWindowStateRepository>()))
            {
                window.Show(this.MainWindow.MainPanel, DockState.Document);
                PumpWindowMessages();

                window.Close();
                PumpWindowMessages();

                Assert.That(window.DockBeginCount, Is.EqualTo(0));
                Assert.That(window.IsClosed, Is.True);
                Assert.That(window.IsDisposed, Is.True);
            }
        }

        [Test]
        public void Close_WhenCancelledByHandler_ThenFloatingInvokesOnDockBegin()
        {
            using (var window = new SampleDocumentWindow(
                this.MainWindow,
                this.ServiceProvider.GetService<ToolWindowStateRepository>()))
            {
                var cancelClose = true;
                window.FormClosing += (_, args) => args.Cancel = cancelClose;

                window.Show(this.MainWindow.MainPanel, DockState.Document);
                PumpWindowMessages();

                int dockBeginAfterFloat;
                try
                {
                    window.Close();
                    PumpWindowMessages();

                    Assert.That(window.IsDisposed, Is.False);
                    Assert.That(window.IsClosed, Is.False);
                    Assert.That(window.DockBeginCount, Is.EqualTo(0));

                    var dockEndBeforeFloat = window.DockEndCount;
                    window.IsFloat = true;
                    PumpWindowMessages();

                    dockBeginAfterFloat = window.DockBeginCount;
                    Assert.That(window.IsFloat, Is.True);
                    Assert.That(dockBeginAfterFloat, Is.GreaterThanOrEqualTo(1));
                    Assert.That(window.DockEndCount, Is.GreaterThan(dockEndBeforeFloat));
                }
                finally
                {
                    cancelClose = false;
                }

                window.Close();
                PumpWindowMessages();

                Assert.That(window.DockBeginCount, Is.EqualTo(dockBeginAfterFloat));
                Assert.That(window.IsClosed, Is.True);
                Assert.That(window.IsDisposed, Is.True);
            }
        }

        [Test]
        public void Close_WhenCancelledByOverride_ThenFloatingInvokesOnDockBegin()
        {
            using (var window = new SampleDocumentWindow(
                this.MainWindow,
                this.ServiceProvider.GetService<ToolWindowStateRepository>()))
            {
                window.CancelCloseInOverride = true;

                window.Show(this.MainWindow.MainPanel, DockState.Document);
                PumpWindowMessages();

                int dockBeginAfterFloat;
                try
                {
                    window.Close();
                    PumpWindowMessages();

                    Assert.That(window.IsDisposed, Is.False);
                    Assert.That(window.IsClosed, Is.False);
                    Assert.That(window.DockBeginCount, Is.EqualTo(0));

                    var dockEndBeforeFloat = window.DockEndCount;
                    window.IsFloat = true;
                    PumpWindowMessages();

                    dockBeginAfterFloat = window.DockBeginCount;
                    Assert.That(window.IsFloat, Is.True);
                    Assert.That(dockBeginAfterFloat, Is.GreaterThanOrEqualTo(1));
                    Assert.That(window.DockEndCount, Is.GreaterThan(dockEndBeforeFloat));
                }
                finally
                {
                    window.CancelCloseInOverride = false;
                }

                window.Close();
                PumpWindowMessages();

                Assert.That(window.DockBeginCount, Is.EqualTo(dockBeginAfterFloat));
                Assert.That(window.IsClosed, Is.True);
                Assert.That(window.IsDisposed, Is.True);
            }
        }
    }
}
