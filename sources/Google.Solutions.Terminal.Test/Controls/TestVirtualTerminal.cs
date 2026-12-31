//
// Copyright 2024 Google LLC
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

using Google.Solutions.Platform.IO;
using Google.Solutions.Terminal.Controls;
using Moq;
using NUnit.Framework;
using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Google.Solutions.Terminal.Test.Controls
{
    [TestFixture]
    [Apartment(ApartmentState.STA)]
    internal class TestVirtualTerminal
    {
        private class TerminalForm : Form
        {
            public VirtualTerminal VirtualTerminal { get; }

            private TerminalForm()
            {
                this.VirtualTerminal = new VirtualTerminal()
                {
                    Dock = DockStyle.Fill
                };

                this.Controls.Add(this.VirtualTerminal);
            }

            internal static TerminalForm Create()
            {
                var form = new TerminalForm()
                {
                    Size = new Size(800, 600)
                };

                //
                // When run in a headless environment, the terminal
                // might not be initialized automatically, so force
                // initialization if necessary.
                //
                if (!form.VirtualTerminal.TerminalHandleCreated)
                {
                    form.VirtualTerminal.CreateTerminalHandle();
                }

                return form;
            }
        }

        //---------------------------------------------------------------------
        // Resizing.
        //---------------------------------------------------------------------

        [Test]
        public void Size_WhenChanged_ThenUpdatesDimensions()
        {
            using (var form = TerminalForm.Create())
            {
                form.Show();

                var initialDimensions = form.VirtualTerminal.Dimensions;

                Assert.That(initialDimensions.Width, Is.Not.Zero);
                Assert.That(initialDimensions.Height, Is.Not.Zero);

                form.Size = new Size(form.Size.Width + 100, form.Size.Height + 100);
                Application.DoEvents();

                Assert.That(form.VirtualTerminal.Dimensions.Width, Is.GreaterThan(initialDimensions.Width));
                Assert.That(form.VirtualTerminal.Dimensions.Height, Is.GreaterThan(initialDimensions.Height));

                form.Close();
            }
        }

        //---------------------------------------------------------------------
        // SimulateKey
        //---------------------------------------------------------------------

        [Test]
        public void SimulateKey_CharKey()
        {
            using (var form = TerminalForm.Create())
            {
                form.Show();

                VirtualTerminalAssert.RaisesUserInputEvent(
                    form.VirtualTerminal,
                    "a",
                    () => form.VirtualTerminal.SimulateKey(Keys.A));

                form.Close();
            }
        }

        [Test]
        public void SimulateKey_EnterKey()
        {
            using (var form = TerminalForm.Create())
            {
                form.Show();

                VirtualTerminalAssert.RaisesUserInputEvent(
                    form.VirtualTerminal,
                    "\r",
                    () => form.VirtualTerminal.SimulateKey(Keys.Enter));

                form.Close();
            }
        }

        [Test]
        public void SimulateKey_LeftKey()
        {
            using (var form = TerminalForm.Create())
            {
                form.Show();

                VirtualTerminalAssert.RaisesUserInputEvent(
                    form.VirtualTerminal,
                    "\u001b[D",
                    () => form.VirtualTerminal.SimulateKey(Keys.Left));

                form.Close();
            }
        }

        //---------------------------------------------------------------------
        // Device.
        //---------------------------------------------------------------------

        [Test]
        public void Device_WhenChanged_ThenClearsScreen()
        {
            using (var form = TerminalForm.Create())
            {
                form.VirtualTerminal.Device = new Mock<IPseudoTerminal>().Object;
                form.Show();

                var receivedData = string.Empty;
                form.VirtualTerminal.Output += (_, args) => receivedData += args.Data;

                // Change device.
                form.VirtualTerminal.Device = new Mock<IPseudoTerminal>().Object;

                form.Close();

                Assert.That(receivedData, Does.Contain("\u001b[2J"));
            }
        }

        [Test]
        public void Device_WhenChanged_ThenDisposesPreviousBindingAndClearsScreen()
        {
            using (var form = TerminalForm.Create())
            {
                var device = new Mock<IPseudoTerminal>();

                form.VirtualTerminal.Device = device.Object;
                form.Show();

                // Change device.
                form.VirtualTerminal.Device = new Mock<IPseudoTerminal>().Object;

                form.Close();

                device.Verify(d => d.Dispose(), Times.Once);
            }
        }

        [Test]
        public void Device_WhenDisposed_ThenDisposesDevice()
        {
            var device = new Mock<IPseudoTerminal>();

            using (var form = TerminalForm.Create())
            {
                form.VirtualTerminal.Device = device.Object;
                form.Show();
                form.Close();
            }

            device.Verify(d => d.Dispose(), Times.Once);
        }

        //---------------------------------------------------------------------
        // Theme.
        //---------------------------------------------------------------------

        [Test]
        public void ForeColor_WhenChanged()
        {
            using (var form = TerminalForm.Create())
            {
                form.Show();

                var themeChangeEventRaised = false;
                form.VirtualTerminal.ThemeChanged += (_, __) => themeChangeEventRaised = true;

                form.VirtualTerminal.ForeColor = Color.Yellow;
                form.Close();

                Assert.That(themeChangeEventRaised, Is.True);
            }
        }

        [Test]
        public void BackColor_WhenChanged()
        {
            using (var form = TerminalForm.Create())
            {
                form.Show();

                var themeChangeEventRaised = false;
                form.VirtualTerminal.ThemeChanged += (_, __) => themeChangeEventRaised = true;

                form.VirtualTerminal.BackColor = Color.Yellow;
                form.Close();

                Assert.That(themeChangeEventRaised, Is.True);
            }
        }

        [Test]
        public void Font_WhenChanged()
        {
            using (var form = TerminalForm.Create())
            {
                form.Show();

                var themeChangeEventRaised = false;
                form.VirtualTerminal.ThemeChanged += (_, __) => themeChangeEventRaised = true;

                form.VirtualTerminal.Font = SystemFonts.DialogFont;
                form.Close();

                Assert.That(themeChangeEventRaised, Is.True);
            }
        }

        [Test]
        public void SelectionBackColor_WhenChanged()
        {
            using (var form = TerminalForm.Create())
            {
                form.Show();

                var themeChangeEventRaised = false;
                form.VirtualTerminal.ThemeChanged += (_, __) => themeChangeEventRaised = true;

                form.VirtualTerminal.SelectionBackColor = Color.AliceBlue;
                form.Close();

                Assert.That(themeChangeEventRaised, Is.True);
            }
        }

        [Test]
        public void SelectionBackgroundAlpha_WhenChanged()
        {
            using (var form = TerminalForm.Create())
            {
                form.Show();

                var themeChangeEventRaised = false;
                form.VirtualTerminal.ThemeChanged += (_, __) => themeChangeEventRaised = true;

                form.VirtualTerminal.SelectionBackgroundAlpha = .99f;
                form.Close();

                Assert.That(themeChangeEventRaised, Is.True);
            }
        }

        [Test]
        public void CaretStyle_WhenChanged()
        {
            using (var form = TerminalForm.Create())
            {
                form.Show();

                var themeChangeEventRaised = false;
                form.VirtualTerminal.ThemeChanged += (_, __) => themeChangeEventRaised = true;

                form.VirtualTerminal.Caret = VirtualTerminal.CaretStyle.BlinkingUnderline;
                form.Close();

                Assert.That(themeChangeEventRaised, Is.True);
            }
        }

        //---------------------------------------------------------------------
        // Dimensions.
        //---------------------------------------------------------------------

        [Test]
        public void Dimensions()
        {
            using (var form = TerminalForm.Create())
            {
                form.Show();

                Assert.That(form.VirtualTerminal.Dimensions.Width, Is.GreaterThan(80));
                Assert.That(form.VirtualTerminal.Dimensions.Height, Is.GreaterThan(20));

                form.Close();
            }
        }

        [Test]
        public void Dimensions_WhenMinimized()
        {
            using (var form = TerminalForm.Create())
            {
                form.Show();

                var dimensions = form.VirtualTerminal.Dimensions;

                form.WindowState = FormWindowState.Minimized;
                Assert.That(form.VirtualTerminal.Dimensions, Is.EqualTo(dimensions));

                form.WindowState = FormWindowState.Normal;
                Assert.That(form.VirtualTerminal.Dimensions, Is.EqualTo(dimensions));

                form.Close();
            }
        }

        [Test]
        public void Dimensions_WhenResizedNarrowerThanScrollbar()
        {
            using (var form = TerminalForm.Create())
            {
                form.Show();

                //
                // Undock so the control can be resized smaller than the
                // Win32 minimum tracking width of a top-level Form.
                //
                form.VirtualTerminal.Dock = DockStyle.None;
                form.VirtualTerminal.Size = new Size(600, 400);

                var dimensions = form.VirtualTerminal.Dimensions;
                var scrollbarWidth = SystemInformation.VerticalScrollBarWidth;

                //
                // Exact scrollbar width (terminalWidth == 0), narrower
                // (terminalWidth < 0), and zero height.
                //
                form.VirtualTerminal.Size = new Size(scrollbarWidth, 100);
                Assert.That(form.VirtualTerminal.Width, Is.EqualTo(scrollbarWidth));
                Assert.That(form.VirtualTerminal.Dimensions, Is.EqualTo(dimensions));

                form.VirtualTerminal.Size = new Size(1, 100);
                Assert.That(form.VirtualTerminal.Width, Is.EqualTo(1));
                Assert.That(form.VirtualTerminal.Dimensions, Is.EqualTo(dimensions));

                form.VirtualTerminal.Size = new Size(100, 0);
                Assert.That(form.VirtualTerminal.Height, Is.Zero);
                Assert.That(form.VirtualTerminal.Dimensions, Is.EqualTo(dimensions));

                //
                // Subsequent valid resize still updates dimensions.
                //
                form.VirtualTerminal.Size = new Size(300, 200);
                Assert.That(form.VirtualTerminal.Dimensions.Width, Is.GreaterThan(0));
                Assert.That(form.VirtualTerminal.Dimensions.Height, Is.GreaterThan(0));
                Assert.That(form.VirtualTerminal.Dimensions.Width, Is.LessThan(dimensions.Width));
                Assert.That(form.VirtualTerminal.Dimensions.Height, Is.LessThan(dimensions.Height));

                form.Close();
            }
        }

        [Test]
        public void Dimensions_WhenResizedSmallerThanSingleCell()
        {
            using (var form = TerminalForm.Create())
            {
                form.Show();

                var scrollbarWidth = SystemInformation.VerticalScrollBarWidth;
                form.VirtualTerminal.Dock = DockStyle.None;

                //
                // Positive terminal pixel area, but smaller than a single cell.
                //
                form.VirtualTerminal.Size = new Size(scrollbarWidth + 1, 1);

                Assert.That(form.VirtualTerminal.Dimensions.Width, Is.GreaterThan(0));
                Assert.That(form.VirtualTerminal.Dimensions.Height, Is.GreaterThan(0));

                form.Close();
            }
        }

        [Test]
        public void Dimensions_WhenHandleCreatedWhileNarrow()
        {
            using (var form = new Form()
            {
                Size = new Size(800, 600)
            })
            {
                var terminal = new VirtualTerminal()
                {
                    Dock = DockStyle.None,
                    Size = new Size(1, 100)
                };
                form.Controls.Add(terminal);
                form.Show();

                if (!terminal.TerminalHandleCreated)
                {
                    terminal.CreateTerminalHandle();
                }

                Assert.That(terminal.Dimensions, Is.EqualTo(PseudoTerminalSize.Default));

                terminal.Size = new Size(400, 300);
                Assert.That(terminal.Dimensions.Width, Is.GreaterThan(0));
                Assert.That(terminal.Dimensions.Height, Is.GreaterThan(0));
                Assert.That(terminal.Dimensions.Width, Is.LessThan(PseudoTerminalSize.Default.Width));

                form.Close();
            }
        }

        //---------------------------------------------------------------------
        // Caret blink timer.
        //---------------------------------------------------------------------

        [Test]
        public void CaretBlinkTimer_WhenBlinkTimeIsZeroOrInfinite_DisablesTimer()
        {
            using (var zeroTimer = new VirtualTerminal.CaretBlinkTimer(0, () => { }))
            {
                Assert.That(zeroTimer.Interval, Is.Zero);
                Assert.That(zeroTimer.IsEnabled, Is.False);

                zeroTimer.Start();
                Assert.That(zeroTimer.IsEnabled, Is.False);

                zeroTimer.Restart();
                Assert.That(zeroTimer.IsEnabled, Is.False);
            }

            using (var infiniteTimer = new VirtualTerminal.CaretBlinkTimer(uint.MaxValue, () => { }))
            {
                Assert.That(infiniteTimer.Interval, Is.Zero);
                Assert.That(infiniteTimer.IsEnabled, Is.False);

                infiniteTimer.Start();
                Assert.That(infiniteTimer.IsEnabled, Is.False);

                infiniteTimer.Restart();
                Assert.That(infiniteTimer.IsEnabled, Is.False);
            }
        }

        [Test]
        public void CaretBlinkTimer_WhenBlinkTimeExceedsIntMax_ClampsInterval()
        {
            using (var timer = new VirtualTerminal.CaretBlinkTimer((uint)int.MaxValue + 1, () => { }))
            {
                Assert.That(timer.Interval, Is.EqualTo(int.MaxValue));
                Assert.That(timer.IsEnabled, Is.False);
            }
        }

        [Test]
        public void CaretBlinkTimer_WhenValidBlinkTime_StartsRestartsAndStops()
        {
            using (var timer = new VirtualTerminal.CaretBlinkTimer(500, () => { }))
            {
                Assert.That(timer.Interval, Is.EqualTo(500));
                Assert.That(timer.IsEnabled, Is.False);

                timer.Start();
                Assert.That(timer.IsEnabled, Is.True);

                timer.Restart();
                Assert.That(timer.IsEnabled, Is.True);

                timer.Stop();
                Assert.That(timer.IsEnabled, Is.False);
            }
        }

        [Test]
        public void CaretBlinkTimer_WhenCreatedUnfocused_IsStopped()
        {
            using (var terminal = new VirtualTerminal())
            {
                Assert.That(terminal.BlinkTimer.IsEnabled, Is.False);
            }

            using (var form = TerminalForm.Create())
            {
                Assert.That(form.VirtualTerminal.BlinkTimer.IsEnabled, Is.False);
            }

            using (var form = new Form()
            {
                Size = new Size(800, 600)
            })
            {
                var button = new Button()
                {
                    TabIndex = 0
                };
                var terminal = new VirtualTerminal()
                {
                    TabIndex = 1,
                    Dock = DockStyle.Fill
                };
                form.Controls.Add(button);
                form.Controls.Add(terminal);
                form.Show();

                if (!terminal.TerminalHandleCreated)
                {
                    terminal.CreateTerminalHandle();
                }

                Assert.That(terminal.BlinkTimer.IsEnabled, Is.False);

                form.Close();
            }
        }

        [Test]
        public void CaretBlinkTimer_WhenKeyPressed_StartsTimer()
        {
            using (var form = TerminalForm.Create())
            {
                form.Show();

                Assume.That(form.VirtualTerminal.BlinkTimer.Interval, Is.GreaterThan(0));

                form.VirtualTerminal.BlinkTimer.Stop();
                Assert.That(form.VirtualTerminal.BlinkTimer.IsEnabled, Is.False);

                form.VirtualTerminal.SimulateKey(Keys.A);
                Assert.That(form.VirtualTerminal.BlinkTimer.IsEnabled, Is.True);

                form.Close();
            }
        }

        //---------------------------------------------------------------------
        // Focus.
        //---------------------------------------------------------------------

        private class FocusTestableVirtualTerminal : VirtualTerminal
        {
            public void InvokeOnGotFocus()
            {
                OnGotFocus(EventArgs.Empty);
            }
        }

        [Test]
        public void OnGotFocus_WhenHandleNotCreatedOrDestroyed()
        {
            using (var terminal = new FocusTestableVirtualTerminal())
            {
                var gotFocusRaised = false;
                terminal.GotFocus += (_, __) => gotFocusRaised = true;

                Assert.DoesNotThrow(() => terminal.InvokeOnGotFocus());
                Assert.That(gotFocusRaised, Is.True);
            }

            FocusTestableVirtualTerminal disposedTerminal;
            using (var form = new Form()
            {
                Size = new Size(800, 600)
            })
            {
                disposedTerminal = new FocusTestableVirtualTerminal()
                {
                    Dock = DockStyle.Fill
                };
                form.Controls.Add(disposedTerminal);
                form.Show();

                if (!disposedTerminal.TerminalHandleCreated)
                {
                    disposedTerminal.CreateTerminalHandle();
                }

                form.Close();
            }

            Assert.DoesNotThrow(() => disposedTerminal.InvokeOnGotFocus());
        }

        [Test]
        public void OnGotFocus_WhenTriggeredDuringThemeChangedInHandleCreation()
        {
            using (var form = new Form()
            {
                Size = new Size(800, 600)
            })
            {
                var terminal = new FocusTestableVirtualTerminal()
                {
                    Dock = DockStyle.Fill
                };

                var themeChangedCalled = false;
                terminal.ThemeChanged += (_, __) =>
                {
                    themeChangedCalled = true;
                    terminal.InvokeOnGotFocus();
                };

                form.Controls.Add(terminal);
                form.Show();

                if (!terminal.TerminalHandleCreated)
                {
                    terminal.CreateTerminalHandle();
                }

                Assert.That(themeChangedCalled, Is.True);

                form.Close();
            }
        }

        //---------------------------------------------------------------------
        // Cross-thread Receive.
        //---------------------------------------------------------------------

        [Test]
        public void Receive_WhenHandleNotCreated()
        {
            using (var terminal = new VirtualTerminal())
            {
                var outputRaised = false;
                var errorRaised = false;
                var closedRaised = false;

                terminal.Output += (_, __) => outputRaised = true;
                terminal.DeviceError += (_, __) => errorRaised = true;
                terminal.DeviceClosed += (_, __) => closedRaised = true;

                terminal.ReceiveOutput("data");
                terminal.ReceiveError(new InvalidOperationException("mock"));
                terminal.ReceiveClose();

                Task.Run(() =>
                {
                    terminal.ReceiveOutput("data");
                    terminal.ReceiveError(new InvalidOperationException("mock"));
                    terminal.ReceiveClose();
                }).GetAwaiter().GetResult();

                // Expect event to be ignored.
                Assert.That(outputRaised, Is.False);
                Assert.That(errorRaised, Is.False);
                Assert.That(closedRaised, Is.False);
            }
        }

        [Test]
        public void Receive_WhenCalledFromBackgroundThread()
        {
            using (var form = TerminalForm.Create())
            {
                form.Show();

                var uiThreadId = Thread.CurrentThread.ManagedThreadId;
                int? outputThreadId = null;
                int? errorThreadId = null;
                int? closedThreadId = null;

                form.VirtualTerminal.Output += (_, __) =>
                    outputThreadId = Thread.CurrentThread.ManagedThreadId;
                form.VirtualTerminal.DeviceError += (_, __) =>
                    errorThreadId = Thread.CurrentThread.ManagedThreadId;
                form.VirtualTerminal.DeviceClosed += (_, __) =>
                    closedThreadId = Thread.CurrentThread.ManagedThreadId;

                var task = Task.Run(() =>
                {
                    form.VirtualTerminal.ReceiveOutput("hello");
                    form.VirtualTerminal.ReceiveError(new InvalidOperationException("mock"));
                    form.VirtualTerminal.ReceiveClose();
                });

                while (!task.IsCompleted)
                {
                    Application.DoEvents();
                    Thread.Sleep(5);
                }

                task.GetAwaiter().GetResult();

                // Expect events to be processed on UI thread.
                Assert.That(outputThreadId, Is.EqualTo(uiThreadId));
                Assert.That(errorThreadId, Is.EqualTo(uiThreadId));
                Assert.That(closedThreadId, Is.EqualTo(uiThreadId));

                form.Close();
            }
        }

        [Test]
        public void Receive_WhenCalledAfterDispose()
        {
            VirtualTerminal terminal;
            var outputRaised = false;
            var errorRaised = false;
            var closedRaised = false;

            using (var form = TerminalForm.Create())
            {
                form.Show();
                terminal = form.VirtualTerminal;

                terminal.Output += (_, __) => outputRaised = true;
                terminal.DeviceError += (_, __) => errorRaised = true;
                terminal.DeviceClosed += (_, __) => closedRaised = true;

                form.Close();
            }

            Assert.DoesNotThrow(() =>
            {
                terminal.ReceiveOutput("data");
                terminal.ReceiveError(new InvalidOperationException("mock"));
                terminal.ReceiveClose();
            });

            Assert.DoesNotThrow(() => Task.Run(() =>
            {
                terminal.ReceiveOutput("data");
                terminal.ReceiveError(new InvalidOperationException("mock"));
                terminal.ReceiveClose();
            }).GetAwaiter().GetResult());

            // Expect event to be ignored.
            Assert.That(outputRaised, Is.False);
            Assert.That(errorRaised, Is.False);
            Assert.That(closedRaised, Is.False);
        }

        //---------------------------------------------------------------------
        // ReceiveOutput.
        //---------------------------------------------------------------------

        [Test]
        public void ReceiveOutput_WhenDataContainsEmbeddedNuls_DoesNotTruncate()
        {
            using (var form = new Form()
            {
                Size = new Size(800, 600)
            })
            {
                var terminal = new ScrollTestableVirtualTerminal()
                {
                    Dock = DockStyle.Fill
                };
                form.Controls.Add(terminal);
                form.Show();

                if (!terminal.TerminalHandleCreated)
                {
                    terminal.CreateTerminalHandle();
                }

                string? outputEventData = null;
                terminal.Output += (_, args) => outputEventData = args.Data;

                //
                // Embedded NUL before newlines: if TerminalSendOutput truncated
                // at '\0', no newlines would reach the terminal and the
                // scrollbar would stay at 0.
                //
                var middleNul = "prefix\0" + new string('\n', terminal.Dimensions.Height + 5);
                terminal.ReceiveOutput(middleNul);
                Application.DoEvents();

                Assert.That(outputEventData, Is.EqualTo(middleNul));
                Assert.That(terminal.ScrollBar.Value, Is.GreaterThanOrEqualTo(5));

                //
                // Leading, consecutive, and trailing NULs interleaved with
                // newlines: all 3 newlines must scroll the terminal by 3 lines.
                //
                var scrollBefore = terminal.ScrollBar.Value;
                terminal.ReceiveOutput("\0\n\0\0\n\0\n\0");
                Application.DoEvents();

                Assert.That(terminal.ScrollBar.Value, Is.EqualTo(scrollBefore + 3));

                //
                // NUL-only chunk should be a no-op for the native terminal
                // while still raising Output.
                //
                scrollBefore = terminal.ScrollBar.Value;
                outputEventData = null;
                terminal.ReceiveOutput("\0\0\0");
                Application.DoEvents();

                Assert.That(outputEventData, Is.EqualTo("\0\0\0"));
                Assert.That(terminal.ScrollBar.Value, Is.EqualTo(scrollBefore));

                form.Close();
            }
        }

        //---------------------------------------------------------------------
        // Scrolling.
        //---------------------------------------------------------------------

        private class ScrollTestableVirtualTerminal : VirtualTerminal
        {
            public int UserScrollCount { get; private set; }
            public int? LastUserScrollViewTop { get; private set; }
            public bool ThrowOnTerminalScrolled { get; set; }
            public int ThrownScrollExceptions { get; private set; }

            public VScrollBar ScrollBar
            {
                get => this.Controls.OfType<VScrollBar>().Single();
            }

            public void InvokeOnTerminalScrolled(
                int viewTop,
                int viewHeight,
                int bufferSize)
            {
                OnTerminalScrolled(viewTop, viewHeight, bufferSize);
            }

            protected override void OnTerminalScrolled(
                int viewTop,
                int viewHeight,
                int bufferSize)
            {
                if (this.ThrowOnTerminalScrolled)
                {
                    this.ThrownScrollExceptions++;
                    throw new InvalidOperationException("scroll failure");
                }

                base.OnTerminalScrolled(viewTop, viewHeight, bufferSize);
            }

            protected override void OnUserScrolled(int viewTop)
            {
                this.UserScrollCount++;
                this.LastUserScrollViewTop = viewTop;

                base.OnUserScrolled(viewTop);
            }
        }

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(
            IntPtr hWnd,
            int msg,
            IntPtr wParam,
            IntPtr lParam);

        [Test]
        public void OnTerminalScrolled_DoesNotReenterTerminalUserScroll()
        {
            using (var form = new Form()
            {
                Size = new Size(800, 600)
            })
            {
                var terminal = new ScrollTestableVirtualTerminal()
                {
                    Dock = DockStyle.Fill
                };
                form.Controls.Add(terminal);
                form.Show();

                if (!terminal.TerminalHandleCreated)
                {
                    terminal.CreateTerminalHandle();
                }

                //
                // Programmatic scrollbar updates from ScrollCallback must not
                // re-enter TerminalUserScroll, even when Maximum shrinks and
                // clamps Value (e.g., entering alternate screen buffer).
                //
                terminal.InvokeOnTerminalScrolled(50, 30, 100);
                Assert.That(terminal.ScrollBar.Minimum, Is.Zero);
                Assert.That(terminal.ScrollBar.Maximum, Is.EqualTo(99));
                Assert.That(terminal.ScrollBar.LargeChange, Is.EqualTo(30));
                Assert.That(terminal.ScrollBar.Value, Is.EqualTo(50));
                Assert.That(terminal.UserScrollCount, Is.Zero);

                terminal.InvokeOnTerminalScrolled(0, 30, 30);
                Assert.That(terminal.ScrollBar.Maximum, Is.EqualTo(29));
                Assert.That(terminal.ScrollBar.LargeChange, Is.EqualTo(30));
                Assert.That(terminal.ScrollBar.Value, Is.Zero);
                Assert.That(terminal.UserScrollCount, Is.Zero);

                //
                // Real native ScrollCallback triggered by output must also not
                // re-enter TerminalUserScroll.
                //
                terminal.ReceiveOutput(new string('\n', 80));
                Application.DoEvents();

                Assert.That(terminal.ScrollBar.Maximum, Is.GreaterThan(0));
                Assert.That(terminal.ScrollBar.Value, Is.GreaterThan(0));
                Assert.That(terminal.UserScrollCount, Is.Zero);

                //
                // User/programmatic scroll still forwards to TerminalUserScroll
                // exactly once (without re-entering from the resulting callback).
                //
                terminal.ScrollBar.Value = 0;
                Assert.That(terminal.UserScrollCount, Is.EqualTo(1));
                Assert.That(terminal.LastUserScrollViewTop, Is.Zero);

                form.Close();
            }
        }

        [Test]
        public void OnTerminalScrolled_UserScrollbarReachesBottomForShortAndLongScrollback()
        {
            const int WM_VSCROLL = 0x0115;
            const int SB_TOP = 6;
            const int SB_BOTTOM = 7;

            using (var form = new Form()
            {
                Size = new Size(800, 600)
            })
            {
                var terminal = new ScrollTestableVirtualTerminal()
                {
                    Dock = DockStyle.Fill
                };

                //
                // Initial scrollbar state before any output.
                //
                Assert.That(terminal.ScrollBar.Minimum, Is.Zero);
                Assert.That(terminal.ScrollBar.Maximum, Is.Zero);
                Assert.That(terminal.ScrollBar.LargeChange, Is.EqualTo(1));
                Assert.That(terminal.ScrollBar.Value, Is.Zero);

                form.Controls.Add(terminal);
                form.Show();

                if (!terminal.TerminalHandleCreated)
                {
                    terminal.CreateTerminalHandle();
                }

                //
                // Short scrollback (< 10 lines, previously unreachable with default
                // LargeChange=10).
                //
                terminal.ReceiveOutput(new string('\n', terminal.Dimensions.Height + 4));
                Application.DoEvents();

                var shortMaxScroll = terminal.ScrollBar.Value;
                Assert.That(shortMaxScroll, Is.InRange(1, 9));
                Assert.That(terminal.ScrollBar.LargeChange, Is.EqualTo(terminal.Dimensions.Height));
                Assert.That(
                    terminal.ScrollBar.Maximum,
                    Is.EqualTo(shortMaxScroll + terminal.ScrollBar.LargeChange - 1));

                SendMessage(terminal.Handle, WM_VSCROLL, (IntPtr)SB_TOP, terminal.ScrollBar.Handle);
                Assert.That(terminal.ScrollBar.Value, Is.Zero);
                Assert.That(terminal.LastUserScrollViewTop, Is.Zero);

                SendMessage(terminal.Handle, WM_VSCROLL, (IntPtr)SB_BOTTOM, terminal.ScrollBar.Handle);
                Assert.That(terminal.ScrollBar.Value, Is.EqualTo(shortMaxScroll));
                Assert.That(terminal.LastUserScrollViewTop, Is.EqualTo(shortMaxScroll));

                //
                // Longer scrollback: user scrolling to bottom reaches full scrollback,
                // not (bufferSize - viewHeight - 9).
                //
                terminal.ReceiveOutput(new string('\n', 80));
                Application.DoEvents();

                var longMaxScroll = terminal.ScrollBar.Value;
                Assert.That(longMaxScroll, Is.GreaterThanOrEqualTo(80));
                Assert.That(terminal.ScrollBar.LargeChange, Is.EqualTo(terminal.Dimensions.Height));
                Assert.That(
                    terminal.ScrollBar.Maximum,
                    Is.EqualTo(longMaxScroll + terminal.ScrollBar.LargeChange - 1));

                SendMessage(terminal.Handle, WM_VSCROLL, (IntPtr)SB_TOP, terminal.ScrollBar.Handle);
                Assert.That(terminal.ScrollBar.Value, Is.Zero);
                Assert.That(terminal.LastUserScrollViewTop, Is.Zero);

                SendMessage(terminal.Handle, WM_VSCROLL, (IntPtr)SB_BOTTOM, terminal.ScrollBar.Handle);
                Assert.That(terminal.ScrollBar.Value, Is.EqualTo(longMaxScroll));
                Assert.That(terminal.LastUserScrollViewTop, Is.EqualTo(longMaxScroll));

                form.Close();
            }
        }

        [Test]
        public void MouseWheel_WhenScrollingDownPastBottom_ClampsToMaxScrollPosition()
        {
            const int WM_MOUSEWHEEL = 0x020A;

            using (var form = new Form()
            {
                Size = new Size(800, 600)
            })
            {
                var terminal = new ScrollTestableVirtualTerminal()
                {
                    Dock = DockStyle.Fill
                };
                form.Controls.Add(terminal);
                form.Show();

                if (!terminal.TerminalHandleCreated)
                {
                    terminal.CreateTerminalHandle();
                }

                terminal.ReceiveOutput(new string('\n', terminal.Dimensions.Height + 4));
                Application.DoEvents();

                var maxScroll = terminal.ScrollBar.Value;
                Assert.That(maxScroll, Is.InRange(1, 9));
                Assert.That(terminal.ScrollBar.Maximum, Is.GreaterThan(maxScroll));

                terminal.ScrollBar.Value = 0;

                //
                // Scroll down well past the bottom (10 wheel notches).
                //
                SendMessage(
                    terminal.TerminalWindowHandle,
                    WM_MOUSEWHEEL,
                    (IntPtr)(-1200 << 16),
                    IntPtr.Zero);

                Assert.That(terminal.ScrollBar.Value, Is.EqualTo(maxScroll));
                Assert.That(terminal.LastUserScrollViewTop, Is.EqualTo(maxScroll));

                form.Close();
            }
        }

        [Test]
        public void OnTerminalScrolled_WhenArgumentsOutOfRange()
        {
            using (var form = new Form()
            {
                Size = new Size(800, 600)
            })
            {
                var terminal = new ScrollTestableVirtualTerminal()
                {
                    Dock = DockStyle.Fill
                };
                form.Controls.Add(terminal);
                form.Show();

                if (!terminal.TerminalHandleCreated)
                {
                    terminal.CreateTerminalHandle();
                }

                // bufferSize < viewHeight (negative bufferSize - viewHeight).
                Assert.DoesNotThrow(() => terminal.InvokeOnTerminalScrolled(0, 30, 10));
                Assert.That(terminal.ScrollBar.LargeChange, Is.EqualTo(30));
                Assert.That(terminal.ScrollBar.Maximum, Is.EqualTo(29));
                Assert.That(terminal.ScrollBar.Value, Is.Zero);

                // Negative viewTop.
                Assert.DoesNotThrow(() => terminal.InvokeOnTerminalScrolled(-5, 30, 100));
                Assert.That(terminal.ScrollBar.LargeChange, Is.EqualTo(30));
                Assert.That(terminal.ScrollBar.Maximum, Is.EqualTo(99));
                Assert.That(terminal.ScrollBar.Value, Is.Zero);

                // viewTop > bufferSize - viewHeight.
                Assert.DoesNotThrow(() => terminal.InvokeOnTerminalScrolled(999, 30, 100));
                Assert.That(terminal.ScrollBar.LargeChange, Is.EqualTo(30));
                Assert.That(terminal.ScrollBar.Maximum, Is.EqualTo(99));
                Assert.That(terminal.ScrollBar.Value, Is.EqualTo(70));

                form.Close();
            }
        }

        [Test]
        public void OnTerminalScrolled_WhenDisposed()
        {
            ScrollTestableVirtualTerminal terminal;
            using (var form = new Form()
            {
                Size = new Size(800, 600)
            })
            {
                terminal = new ScrollTestableVirtualTerminal()
                {
                    Dock = DockStyle.Fill
                };
                form.Controls.Add(terminal);
                form.Show();

                if (!terminal.TerminalHandleCreated)
                {
                    terminal.CreateTerminalHandle();
                }

                form.Close();
            }

            Assert.DoesNotThrow(() => terminal.InvokeOnTerminalScrolled(10, 30, 100));
        }

        [Test]
        public void ScrollCallback_WhenOnTerminalScrolledThrows()
        {
            using (var form = new Form()
            {
                Size = new Size(800, 600)
            })
            {
                var terminal = new ScrollTestableVirtualTerminal()
                {
                    Dock = DockStyle.Fill
                };
                form.Controls.Add(terminal);
                form.Show();

                if (!terminal.TerminalHandleCreated)
                {
                    terminal.CreateTerminalHandle();
                }

                terminal.ThrowOnTerminalScrolled = true;
                Assert.DoesNotThrow(() =>
                {
                    terminal.ReceiveOutput(new string('\n', 80));
                    Application.DoEvents();
                });

                Assert.That(terminal.ThrownScrollExceptions, Is.GreaterThan(0));

                terminal.ThrowOnTerminalScrolled = false;
                form.Close();
            }
        }

        //---------------------------------------------------------------------
        // Handle lifecycle.
        //---------------------------------------------------------------------

        private class HandleTestableVirtualTerminal : VirtualTerminal
        {
            public bool SuppressAutoCreateTerminalHandle { get; set; }
            public bool ThrowOnThemeChanged { get; set; }
            public int HandleCreatedCount { get; private set; }
            public int HandleDestroyedCount { get; private set; }

            public void TriggerRecreateHandle()
            {
                RecreateHandle();
            }

            protected override void OnHandleCreated(EventArgs e)
            {
                this.HandleCreatedCount++;
                if (!this.SuppressAutoCreateTerminalHandle)
                {
                    base.OnHandleCreated(e);
                }
            }

            protected override void OnHandleDestroyed(EventArgs e)
            {
                this.HandleDestroyedCount++;
                base.OnHandleDestroyed(e);
            }

            protected override void OnThemeChanged()
            {
                if (this.ThrowOnThemeChanged)
                {
                    throw new InvalidOperationException("theme failure");
                }

                base.OnThemeChanged();
            }
        }

        [Test]
        public void Handle_WhenRecreated_ReinitializesTerminal()
        {
            using (var form = new Form()
            {
                Size = new Size(800, 600)
            })
            {
                var terminal = new HandleTestableVirtualTerminal()
                {
                    Dock = DockStyle.Fill
                };
                form.Controls.Add(terminal);
                form.Show();

                if (!terminal.TerminalHandleCreated)
                {
                    terminal.CreateTerminalHandle();
                }

                var initialCreatedCount = terminal.HandleCreatedCount;
                var initialDestroyedCount = terminal.HandleDestroyedCount;

                // Recreate handle twice to verify clean repeated teardown/creation.
                terminal.TriggerRecreateHandle();
                Assert.That(terminal.HandleDestroyedCount, Is.EqualTo(initialDestroyedCount + 1));
                Assert.That(terminal.HandleCreatedCount, Is.EqualTo(initialCreatedCount + 1));
                Assert.That(terminal.TerminalHandleCreated, Is.True);

                terminal.TriggerRecreateHandle();
                Assert.That(terminal.HandleDestroyedCount, Is.EqualTo(initialDestroyedCount + 2));
                Assert.That(terminal.HandleCreatedCount, Is.EqualTo(initialCreatedCount + 2));
                Assert.That(terminal.TerminalHandleCreated, Is.True);
                Assert.That(terminal.Dimensions.Width, Is.GreaterThan(0));
                Assert.That(terminal.Dimensions.Height, Is.GreaterThan(0));

                // Verify theme changes still work (CanUseTerminal == true).
                var themeChanged = false;
                terminal.ThemeChanged += (_, __) => themeChanged = true;
                terminal.ForeColor = Color.Yellow;
                Assert.That(themeChanged, Is.True);

                // Verify output and keyboard input still work after recreation.
                Assert.DoesNotThrow(() => terminal.ReceiveOutput("hello after recreate"));
                VirtualTerminalAssert.RaisesUserInputEvent(
                    terminal,
                    "a",
                    () => terminal.SimulateKey(Keys.A));

                form.Close();
            }
        }

        [Test]
        public void CreateTerminalHandle_WhenInitializationFails_CleansUpPartialState()
        {
            using (var form = new Form()
            {
                Size = new Size(800, 600)
            })
            {
                var terminal = new HandleTestableVirtualTerminal()
                {
                    Dock = DockStyle.Fill,
                    SuppressAutoCreateTerminalHandle = true,
                    ThrowOnThemeChanged = true
                };
                form.Controls.Add(terminal);
                form.Show();

                Assert.That(terminal.TerminalHandleCreated, Is.False);
                Assert.Throws<InvalidOperationException>(
                    () => terminal.CreateTerminalHandle());
                Assert.That(terminal.TerminalHandleCreated, Is.False);

                // Subsequent creation succeeds cleanly once the failure condition clears.
                terminal.ThrowOnThemeChanged = false;
                terminal.CreateTerminalHandle();
                Assert.That(terminal.TerminalHandleCreated, Is.True);

                VirtualTerminalAssert.RaisesUserInputEvent(
                    terminal,
                    "a",
                    () => terminal.SimulateKey(Keys.A));

                form.Close();
            }
        }

        [Test]
        public void CreateTerminalHandle_WhenCalledTwice_ThrowsInvalidOperationException()
        {
            using (var form = TerminalForm.Create())
            {
                form.Show();

                Assert.Throws<InvalidOperationException>(
                    () => form.VirtualTerminal.CreateTerminalHandle());

                form.Close();
            }
        }

        //---------------------------------------------------------------------
        // SanitizeTextForPasting.
        //---------------------------------------------------------------------

        [Test]
        public void SanitizeTextForPasting_TypographicQuoteConversion()
        {
            var terminal = new VirtualTerminal()
            {
                EnableBracketedPaste = false,
                EnableTypographicQuoteConversion = false,
            };

            Assert.That(
                terminal.SanitizeTextForPasting("\u00ABThis\u00BB\r\nand that"),
                Is.EqualTo("\u00ABThis\u00BB\rand that"));

            terminal.EnableTypographicQuoteConversion = true;

            Assert.That(
                terminal.SanitizeTextForPasting("\u00ABThis\u00BB\r\nand that"),
                Is.EqualTo("\"This\"\rand that"));
        }

        [Test]
        public void SanitizeTextForPasting_SanitizeWhitespace()
        {
            var terminal = new VirtualTerminal();

            Assert.That(
                terminal.SanitizeTextForPasting("\t\r\n  one\t\r\ntwo \t\r\n "),
                Is.EqualTo("\t\r  one\t\rtwo"));
        }

        [Test]
        public void SanitizeTextForPasting_BracketedPasting_SingleLine()
        {
            var terminal = new VirtualTerminal()
            {
                EnableBracketedPaste = false,
                EnableTypographicQuoteConversion = false,
            };

            Assert.That(
                terminal.SanitizeTextForPasting("\u00ABThis\u00BBand that\n"),
                Is.EqualTo("\u00ABThis\u00BBand that"));

            terminal.EnableBracketedPaste = true;

            Assert.That(
                terminal.SanitizeTextForPasting("\u00ABThis\u00BBand that\n"),
                Is.EqualTo("\u00ABThis\u00BBand that"));
        }

        [Test]
        public void SanitizeTextForPasting_BracketedPasting_MultiLine()
        {
            var terminal = new VirtualTerminal()
            {
                EnableBracketedPaste = false,
                EnableTypographicQuoteConversion = false,
            };

            Assert.That(
                terminal.SanitizeTextForPasting("\u00ABThis\u00BB\r\nand that\n"),
                Is.EqualTo("\u00ABThis\u00BB\rand that"));

            terminal.EnableBracketedPaste = true;

            Assert.That(
                terminal.SanitizeTextForPasting("\u00ABThis\u00BB\r\nand that\n"),
                Is.EqualTo("\u001b[200~\u00ABThis\u00BB\rand that\u001b[201~"));
        }

        [Test]
        public void SanitizeTextForPasting_BracketedPasting_MultiLineLfOnly()
        {
            using (var terminal = new VirtualTerminal()
            {
                EnableBracketedPaste = false,
                EnableTypographicQuoteConversion = false,
            })
            {
                Assert.That(
                    terminal.SanitizeTextForPasting("first\nsecond\n"),
                    Is.EqualTo("first\rsecond"));

                terminal.EnableBracketedPaste = true;

                Assert.That(
                    terminal.SanitizeTextForPasting("first\nsecond\n"),
                    Is.EqualTo("\u001b[200~first\rsecond\u001b[201~"));
                Assert.That(
                    terminal.SanitizeTextForPasting("one\r\ntwo\nthree\n"),
                    Is.EqualTo("\u001b[200~one\rtwo\rthree\u001b[201~"));
            }
        }

        [Test]
        public void SanitizeTextForPasting_StripsControlCharactersAndPreventsBracketedPasteBreakout()
        {
            using (var terminal = new VirtualTerminal()
            {
                EnableBracketedPaste = true,
                EnableTypographicQuoteConversion = false,
            })
            {
                // 7-bit ESC[201~ breakout attempt.
                Assert.That(
                    terminal.SanitizeTextForPasting("line1\u001b[201~\nline2\n"),
                    Is.EqualTo("\u001b[200~line1[201~\rline2\u001b[201~"));

                // Nested ESC[201~ reassembly attempt.
                Assert.That(
                    terminal.SanitizeTextForPasting("line1\u001b[\u001b[201~201~\nline2"),
                    Is.EqualTo("\u001b[200~line1[[201~201~\rline2\u001b[201~"));

                // 8-bit C1 CSI (0x9B) breakout attempt.
                Assert.That(
                    terminal.SanitizeTextForPasting("line1\u009b201~\nline2"),
                    Is.EqualTo("\u001b[200~line1201~\rline2\u001b[201~"));

                // Other C0/C1 control characters stripped, tabs and Unicode preserved,
                // trailing whitespace before a control character still trimmed.
                Assert.That(
                    terminal.SanitizeTextForPasting("\t\u0003hello\0\u00ABworld\u00BB\u007f \n\u0007"),
                    Is.EqualTo("\thello\u00ABworld\u00BB"));
            }
        }
    }

    public static class VirtualTerminalAssert
    {
        public static void RaisesUserInputEvent(
            VirtualTerminal terminal,
            string expectedData,
            Action action)
        {
            var receiveBuffer = new StringBuilder();
            void AccumulateData(object sender, VirtualTerminalInputEventArgs args)
            {
                receiveBuffer.Append(args.Data);
            }

            terminal.UserInput += AccumulateData;
            action();
            terminal.UserInput -= AccumulateData;

            Assert.That(receiveBuffer.ToString(), Is.EqualTo(expectedData));
        }
    }
}

