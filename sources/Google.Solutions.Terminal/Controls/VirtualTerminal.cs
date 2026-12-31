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

using Google.Solutions.Common.Diagnostics;
using Google.Solutions.Common.Text;
using Google.Solutions.Common.Util;
using Google.Solutions.Mvvm.Controls;
using Google.Solutions.Mvvm.Interop;
using Google.Solutions.Mvvm.Theme;
using Google.Solutions.Platform.Interop;
using Google.Solutions.Platform.IO;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace Google.Solutions.Terminal.Controls
{
    /// <summary>
    /// A virtual terminal based on the Windows Terminal aka "Cascadia".
    /// </summary>
    public partial class VirtualTerminal : DpiAwareUserControl
    {
        private const string DefaultFontFamily = "Consolas";
        private const float DefaultFontSize = 9.75f;
        private const int MinimumFontSizeForScrolling = 6;
        private const int MaximumFontSizeForScrolling = 36;
        private const string Esc = "\u001b";

        private TerminalSafeHandle? terminal = null;
        private IntPtr terminalHwnd;
        private SubclassCallback? terminalSubclass;
        private readonly CaretBlinkTimer caretBlinkTimer;

        private PseudoTerminalSize dimensions = PseudoTerminalSize.Default;
        private VirtualTerminalBinding? deviceBinding;

        private readonly NativeMethods.WriteCallback writeCallback;
        private readonly NativeMethods.ScrollCallback scrollCallback;
        private bool isUpdatingScrollBar;

        //
        // NB. The Windows Terminal calls the caret "cursor", which can be
        // confusing in a GUI environment where "cursor" typically refers to
        // the mouse pointer.
        //
        // For consistency's sake, we use the term "caret" here.
        //

        public VirtualTerminal()
        {
            InitializeComponent();

            //
            // Adjust scrollbar to match system settings.
            //
            this.scrollBar.Width = SystemInformation.VerticalScrollBarWidth;
            this.scrollBar.Location = new Point(this.Width - this.scrollBar.Width, 0);

            this.writeCallback = new NativeMethods.WriteCallback(OnUserInput);
            this.scrollCallback = new NativeMethods.ScrollCallback((viewTop, viewHeight, bufferSize) =>
            {
                try
                {
                    OnTerminalScrolled(viewTop, viewHeight, bufferSize);
                }
                catch (Exception e)
                {
                    //
                    // Never allow a managed exception to unwind across the
                    // unmanaged C++ callback boundary.
                    //
                    TerminalTraceSource.Log.TraceError(e);
                }
            });

            this.caretBlinkTimer = new CaretBlinkTimer(
                this.DesignMode
                    ? uint.MaxValue
                    : NativeMethods.GetCaretBlinkTime(),
                () =>
                {
                    if (this.terminal != null && this.CanUseTerminal)
                    {
                        NativeMethods.TerminalBlinkCursor(this.terminal);
                    }
                });
        }

        /// <summary>
        /// Sanitize text from clipboard before pasting.
        /// </summary>
        internal string SanitizeTextForPasting(string text)
        {
            //
            // Replace pretty quotes with ASCII quotes.
            //
            if (this.EnableTypographicQuoteConversion)
            {
                text = TypographicQuotes.ToAsciiQuotes(text);
            }

            //
            // Normalize CRLF and LF line breaks to CR, because most applications
            // (incl. bash) expect CR and would otherwise interpret CRLF as two
            // line breaks or miss LF-only multi-line bracketed paste.
            //
            text = text
                .Replace("\r\n", "\r")
                .Replace("\n", "\r");

            //
            // Strip C0/C1 control characters (other than tab and CR) to prevent
            // escape-sequence injection and bracketed-paste breakout (e.g.
            // embedded ESC[201~ or C1 CSI 201~).
            //
            var filtered = new StringBuilder(text.Length);
            foreach (var c in text)
            {
                if (!char.IsControl(c) || c == '\t' || c == '\r')
                {
                    filtered.Append(c);
                }
            }

            text = filtered.ToString();

            //
            // Remove excess whitespace at end. Keep leading whitespace
            // as it can be intentional.
            //
            text = text.TrimEnd();

            //
            // Pasting multiple lines at once can inadvertently
            // cause the shell to execute commands before the user
            // gets a chance to press Enter.
            //
            // By using bracketed paste, we can avoid that problem,
            // but at the expense of possibly causing issues if we're
            // pasting to a password prompt.
            //
            // By restricting bracketed paste to multi-line paste,
            // we mitigate the risk of breaking password prompts
            // while maintaining most of the benefits.
            //
            if (this.EnableBracketedPaste && text.Contains("\r"))
            {
                text = "\u001b[200~" + text + "\u001b[201~";
            }

            return text;
        }

        /// <summary>
        /// Create terminal handle. This triggers the native DLL to be loaded.
        /// 
        /// For unit testing, it can be necessary to call this method explicitly.
        /// During normal operation, it's invoked in OnHandleCreated.
        /// </summary>
        internal void CreateTerminalHandle()
        {
            if (this.DesignMode)
            {
                return;
            }

            if (this.terminal != null || this.terminalSubclass != null)
            {
                throw new InvalidOperationException(
                    "Handle has been created already");
            }

            //
            // Accessing this.Handle creates the WinForms handle if needed,
            // which invokes OnHandleCreated -> CreateTerminalHandle()
            // re-entrantly. Return if that call already created the terminal.
            //
            var parentHandle = this.Handle;
            if (this.terminal != null)
            {
                return;
            }

            //
            // Reset per-handle state in case the WinForms handle is being
            // recreated after DestroyHandle() or a prior WM_DESTROY.
            //
            this.terminalWindowDestructionBegun = false;
            this.ignoreWmCharBecauseOfAccelerator = false;
            this.currentSubclassedMessage = null;

            //
            // Create terminal. This loads the native DLL if it's the first time.
            //
            var hr = NativeMethods.CreateTerminal(
                parentHandle,
                out var hwnd,
                out var terminalHandle);
            if (hr != 0)
            {
                terminalHandle?.Dispose();
                throw VirtualTerminalException.FromHresult(
                    hr,
                    "Allocating a terminal failed");
            }

            this.terminalHwnd = hwnd;
            this.terminal = terminalHandle;

            try
            {
                NativeMethods.TerminalRegisterWriteCallback(
                    this.terminal,
                    this.writeCallback);
                NativeMethods.TerminalRegisterScrollCallback(
                    this.terminal,
                    this.scrollCallback);

                OnThemeChanged();

                //
                // Install a subclassing hook so that we can handle some of the
                // terminal HWND's messages.
                //
                this.terminalSubclass = new SubclassCallback(
                    this.terminalHwnd,
                    this,
                    TerminalSubclassWndProc);
                this.terminalSubclass.UnhandledException += (_, ex)
                    => Application.OnThreadException(ex);

                //
                // Resize terminal so that it fills the entire control.
                //
                OnResize(EventArgs.Empty);

                if (NativeMethods.GetFocus() == this.terminalSubclass.WindowHandle)
                {
                    this.caretBlinkTimer.Start();
                }
                else
                {
                    this.caretBlinkTimer.Stop();
                    NativeMethods.TerminalSetCursorVisible(this.terminal, false);
                }
            }
            catch
            {
                DestroyTerminalHandle();
                throw;
            }
        }

        private void DestroyTerminalHandle()
        {
            this.terminalWindowDestructionBegun = true;
            this.caretBlinkTimer.Stop();

            var subclass = this.terminalSubclass;
            var handle = this.terminal;

            this.terminalSubclass = null;
            this.terminal = null;
            this.terminalHwnd = IntPtr.Zero;
            this.ignoreWmCharBecauseOfAccelerator = false;
            this.currentSubclassedMessage = null;

            subclass?.Dispose();
            handle?.Dispose();
        }

        /// <summary>
        /// Check if it's safe to use the terminal control.
        /// </summary>
        private bool CanUseTerminal
        {
            get =>
                !this.IsDisposed &&

                //
                // Don't touch the terminal in design mode because it might
                // crash VS.
                //
                !this.DesignMode &&

                //
                // Don't touch the terminal if it's been closed already,
                // or if it's already processed a WM_DESTROY message because
                // that might cause an access violation.
                //
                this.terminal != null &&
                !this.terminalWindowDestructionBegun;
        }

        //---------------------------------------------------------------------
        // Publics.
        //---------------------------------------------------------------------

        /// <summary>
        /// Clear the screen.
        /// </summary>
        public void Clear()
        {
            ReceiveOutput(Esc + "[2J");
        }

        /// <summary>
        /// Get or set dimensions of terminal (in characters).
        /// </summary>
        public PseudoTerminalSize Dimensions
        {
            get => this.dimensions;
            internal set
            {
                Debug.Assert(!this.InvokeRequired, "Must be called on GUI thread");

                this.dimensions = value;
                OnDimensionsChanged();
            }
        }

        /// <summary>
        /// Get or set the device to interact with.
        /// </summary>
        public IPseudoTerminal? Device
        {
            get => this.deviceBinding?.Device;
            set
            {
                Debug.Assert(!this.InvokeRequired, "Must be called on GUI thread");

                if (this.deviceBinding != null)
                {
                    Clear();
                    this.deviceBinding.Dispose();
                    this.deviceBinding = null;
                }

                if (value != null)
                {
                    this.deviceBinding = new VirtualTerminalBinding(
                        this,
                        value);
                }
            }
        }

        //---------------------------------------------------------------------
        // VT binding.
        //---------------------------------------------------------------------

        private void InvokeOnUiThread(Action action)
        {
            if (this.IsDisposed || this.Disposing || !this.IsHandleCreated)
            {
                return;
            }

            if (this.InvokeRequired)
            {
                try
                {
                    Invoke(action);
                }
                catch (Exception e) when (
                    (e is InvalidAsynchronousStateException ||
                     e is ObjectDisposedException ||
                     e is InvalidOperationException) &&
                    (this.IsDisposed || this.Disposing || !this.IsHandleCreated))
                {
                    //
                    // We hit an unavoidable race condition where the window was
                    // being disposed or its handle destroyed during the call. We
                    // can just ignore that.
                    //
                }
            }
            else
            {
                action();
            }
        }

        /// <summary>
        /// Receive data to display. The data can contain xterm control
        /// characters.
        /// </summary>
        internal void ReceiveOutput(string data)
        {
            InvokeOnUiThread(() => OnOutputReceived(data));
        }

        /// <summary>
        /// Process error received from device.
        /// </summary>
        internal void ReceiveError(Exception e)
        {
            InvokeOnUiThread(() => OnDeviceError(e));
        }

        /// <summary>
        /// Process device closure.
        /// </summary>
        internal void ReceiveClose()
        {
            InvokeOnUiThread(OnDeviceClosed);
        }

        //---------------------------------------------------------------------
        // Events.
        //---------------------------------------------------------------------

        public event EventHandler? DimensionsChanged;

        /// <summary>
        /// Terminal is about to receive (and display) new data.
        /// </summary>
        public event EventHandler<VirtualTerminalOutputEventArgs>? Output;

        /// <summary>
        /// Terminal received user input that needs to be sent to the device.
        /// </summary>
        public event EventHandler<VirtualTerminalInputEventArgs>? UserInput;

        /// <summary>
        /// The device has failed.
        /// </summary>
        public event EventHandler<VirtualTerminalErrorEventArgs>? DeviceError;

        /// <summary>
        /// Device has been closed, this might be because the user ended the
        /// session.
        /// </summary>
        public event EventHandler? DeviceClosed;

        /// <summary>
        /// Terminal theme changed.
        /// </summary>
        public event EventHandler? ThemeChanged;

        protected virtual void OnDimensionsChanged()
        {
            this.DimensionsChanged?.Invoke(this, EventArgs.Empty);
        }

        protected virtual void OnTerminalScrolled(
            int viewTop,
            int viewHeight,
            int bufferSize)
        {
            if (this.IsDisposed || this.Disposing || this.scrollBar.IsDisposed)
            {
                return;
            }

            //
            // In WinForms, the maximum user-reachable scrollbar value is
            // Maximum - LargeChange + 1, and LargeChange sets the proportional
            // thumb size. Set LargeChange = viewHeight and Maximum so that
            // Maximum - LargeChange + 1 == max(0, bufferSize - viewHeight).
            // Suppress ValueChanged so updating the scrollbar doesn't
            // re-entrantly call TerminalUserScroll.
            //
            var largeChange = Math.Max(1, viewHeight);
            var maxScroll = Math.Max(0, bufferSize - largeChange);
            var maximum = maxScroll + largeChange - 1;
            var value = Math.Max(0, Math.Min(viewTop, maxScroll));

            this.isUpdatingScrollBar = true;
            try
            {
                this.scrollBar.Minimum = 0;
                this.scrollBar.Maximum = maximum;
                this.scrollBar.LargeChange = largeChange;
                this.scrollBar.Value = value;
            }
            finally
            {
                this.isUpdatingScrollBar = false;
            }
        }

        protected virtual void OnUserScrolled(int viewTop)
        {
            if (this.terminal != null && this.CanUseTerminal)
            {
                NativeMethods.TerminalUserScroll(
                    this.terminal,
                    viewTop);
            }
        }

        /// <summary>
        /// Invoked when the terminal received user input that needs to
        /// be sent to the device.
        /// </summary>
        protected virtual void OnUserInput(string data)
        {
            if (this.currentSubclassedMessage == WindowMessage.WM_RBUTTONDOWN)
            {
                //
                // Our subclass handles keyboard accelerators for pasting,
                // and we make sure the pasted content is sanitized first.
                //
                // Right-click pasting is handled by the terminal itself
                // (in src/cascadia/TerminalControl/HwndTerminal.cpp), but
                // without sanitization.
                //
                // If we're receiving output during a WM_RBUTTONDOWN,
                // then the output must be such unsanitized clipboard
                // contents.
                //
                data = SanitizeTextForPasting(data);
            }

            this.UserInput?.Invoke(this, new VirtualTerminalInputEventArgs(data));
        }

        /// <summary>
        /// Invoked when the device produced output that needs to be
        /// sent to the terminal for rendering.
        /// </summary>
        protected virtual void OnOutputReceived(string data)
        {
            if (this.DesignMode)
            {
                return;
            }

            if (this.IsDisposed || this.Disposing)
            {
                //
                // It's not safe to touch the control anymore.
                //
                return;
            }

            if (this.terminal != null && this.CanUseTerminal && !string.IsNullOrEmpty(data))
            {
                //
                // TerminalSendOutput takes a NUL-terminated LPCWSTR, so any
                // embedded NUL would truncate the remainder of the chunk.
                // In VT100/Windows Terminal, NUL is a no-op padding character,
                // so strip embedded NULs before sending to native code.
                //
                var output = data.IndexOf('\0') >= 0
                    ? data.Replace("\0", string.Empty)
                    : data;

                if (output.Length > 0)
                {
                    NativeMethods.TerminalSendOutput(this.terminal, output);
                }
            }

            this.Output?.Invoke(this, new VirtualTerminalOutputEventArgs(data));
        }

        protected virtual void OnDeviceError(Exception e)
        {
            if (this.IsDisposed || this.Disposing)
            {
                return;
            }

            this.DeviceError?.Invoke(this, new VirtualTerminalErrorEventArgs(e));
        }

        protected virtual void OnDeviceClosed()
        {
            if (this.IsDisposed || this.Disposing)
            {
                return;
            }

            this.DeviceClosed?.Invoke(this, EventArgs.Empty);
        }

        protected virtual void OnThemeChanged()
        {
            if (this.terminal == null || !this.CanUseTerminal)
            {
                //
                // Too early or late to process this event, ignore.
                //
                return;
            }

            var theme = new TerminalTheme()
            {
                DefaultBackground = (uint)ColorTranslator.ToWin32(this.BackColor),
                DefaultForeground = (uint)ColorTranslator.ToWin32(this.ForeColor),
                DefaultSelectionBackground = (uint)ColorTranslator.ToWin32(this.SelectionBackColor),
                SelectionBackgroundAlpha = this.SelectionBackgroundAlpha,
                CursorStyle = this.caretStyle,
                ColorTable = this.terminalColors.ToNative()
            };

            NativeMethods.TerminalSetTheme(
                this.terminal,
                theme,
                this.Font.FontFamily.Name,
                (short)this.Font.Size,
                DeviceCapabilities.Current.Dpi);

            this.ThemeChanged?.Invoke(this, EventArgs.Empty);

            //
            // Changing the font might have an impact on dimensions.
            // Trigger a pseudo-resize to cause the terminal to re-calculate
            // dimensions and bring our Dimensions property back into sync.
            //
            OnResize(EventArgs.Empty);
        }

        //---------------------------------------------------------------------
        // Window events.
        //---------------------------------------------------------------------

        private void OnScrollbarValueChanged(object sender, System.EventArgs e)
        {
            if (!this.isUpdatingScrollBar)
            {
                OnUserScrolled(this.scrollBar.Value);
            }
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            switch (keyData & ~(Keys.Shift | Keys.Control | Keys.Alt))
            {
                case Keys.Up:
                case Keys.Down:
                case Keys.Left:
                case Keys.Right:
                    //
                    // Prevent the scrollbar from processing these keys.
                    //
                    return false;

                default:
                    return base.ProcessDialogKey(keyData);
            }
        }

        protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
        {
            base.ScaleControl(factor, specified);

            //
            // The scrollbar width isn't adjusted automatically.
            //
            this.scrollBar.Width = LogicalToDeviceUnits(SystemInformation.VerticalScrollBarWidth);
        }

        //---------------------------------------------------------------------
        // Overrides.
        //---------------------------------------------------------------------

        protected override void OnPaint(PaintEventArgs e)
        {
            if (this.DesignMode)
            {
                //
                // Draw a placeholder where the terminal would appear.
                //
                e.Graphics.DrawRectangle(
                    SystemPens.Highlight,
                    this.Bounds);
                TextRenderer.DrawText(
                    e.Graphics,
                    "Terminal",
                    this.font,
                    this.Bounds,
                    SystemColors.Control,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
            ;

            base.OnPaint(e);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            CreateTerminalHandle();
            base.OnHandleCreated(e);
        }

        protected override void OnResize(EventArgs e)
        {
            var terminalWidth = this.Width - SystemInformation.VerticalScrollBarWidth;
            var terminalHeight = this.Height;

            //
            // Notify terminal so that it can adjust dimensions, unless the
            // window is minimized or narrower than the scrollbar.
            //
            if (terminalWidth > 0 &&
                terminalHeight > 0 &&
                this.terminal != null &&
                this.CanUseTerminal)
            {
                var hr = NativeMethods.TerminalTriggerResize(
                    this.terminal,
                    terminalWidth,
                    terminalHeight,
                    out var dimensions);
                if (hr == HRESULT.E_INVALIDARG)
                {
                    //
                    // The control is too small to fit a single character cell
                    // (or exceeds the terminal's supported bounds). Keep the
                    // previous dimensions.
                    //
                }
                else if (hr != HRESULT.S_OK)
                {
                    throw VirtualTerminalException.FromHresult(
                        hr,
                        "Adjusting terminal size failed");
                }
                else if (dimensions.X > 0 && dimensions.Y > 0)
                {
                    Debug.Assert(dimensions.X <= ushort.MaxValue);
                    Debug.Assert(dimensions.Y <= ushort.MaxValue);

                    this.Dimensions = new PseudoTerminalSize(
                        (ushort)dimensions.X,
                        (ushort)dimensions.Y);

                    Debug.Assert(this.Dimensions.Width > 0);
                    Debug.Assert(this.Dimensions.Height > 0);
                }
            }

            base.OnResize(e);
        }

        protected override void DestroyHandle()
        {
            DestroyTerminalHandle();
            base.DestroyHandle();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                this.caretBlinkTimer.Dispose();
                this.components?.Dispose();
            }

            base.Dispose(disposing);
        }

        protected override void OnGotFocus(EventArgs e)
        {
            if (this.CanUseTerminal && this.terminalSubclass != null)
            {
                NativeMethods.SetFocus(this.terminalSubclass.WindowHandle);
            }

            base.OnGotFocus(e);
        }

        protected override void OnForeColorChanged(EventArgs e)
        {
            OnThemeChanged();
            base.OnForeColorChanged(e);
        }

        protected override void OnBackColorChanged(EventArgs e)
        {
            OnThemeChanged();
            base.OnBackColorChanged(e);
        }

        protected override void OnPreviewKeyDown(PreviewKeyDownEventArgs e)
        {
            if (e.KeyCode == Keys.Tab)
            {
                //
                // Process TAB as a normal input key instead of moving
                // the focus away from this control.
                //
                e.IsInputKey = true;
            }

            base.OnPreviewKeyDown(e);
        }

        //---------------------------------------------------------------------
        // Terminal subclass.
        //---------------------------------------------------------------------

        private bool terminalWindowDestructionBegun = false;
        private bool ignoreWmCharBecauseOfAccelerator = false;
        private WindowMessage? currentSubclassedMessage;

        private void TerminalSubclassWndProc(ref Message m)
        {
            bool IsAcceleratorForCopyingCurrentSelection(Keys key)
            {
                //
                // Ctrl+Shift+C is unlikely to cause collisions, so
                // it's always active. Most other combinations might
                // collide, so they're configurable.
                //
                if (ModifierKeys == (Keys.Control | Keys.Shift) && key == Keys.C)
                {
                    return true;
                }
                else if (ModifierKeys == Keys.None && key == Keys.Enter)
                {
                    //
                    // Consistent with the classic Windows console, treat
                    // Enter as a "copy" command.
                    //
                    return true;
                }
                else if (ModifierKeys == Keys.Control && key == Keys.Insert)
                {
                    return this.EnableCtrlInsert;
                }
                else if (ModifierKeys == Keys.Control && key == Keys.C)
                {
                    //
                    // NB. Powershell handles Ctrl+C itself, but cmd and bash
                    // don't.
                    //
                    return this.EnableCtrlC;
                }
                else
                {
                    return false;
                }
            }

            bool IsAcceleratorForPasting(Keys key)
            {
                //
                // Ctrl+Shift+V is unlikely to cause collisions, so
                // it's always active. All other combinations might
                // collide, so they're configurable.
                //
                if (ModifierKeys == (Keys.Control | Keys.Shift) && key == Keys.V)
                {
                    return true;
                }
                else if (ModifierKeys == Keys.Shift && key == Keys.Insert)
                {
                    return this.EnableShiftInsert;
                }
                else if (ModifierKeys == Keys.Control && key == Keys.V)
                {
                    return this.EnableCtrlV;
                }
                else
                {
                    return false;
                }
            }

            bool IsAcceleratorForScrollingToTop(Keys key)
            {
                if (ModifierKeys == Keys.Control && key == Keys.Home)
                {
                    return this.EnableCtrlHomeEnd;
                }
                else
                {
                    return false;
                }
            }

            bool IsAcceleratorForScrollingToBottom(Keys key)
            {
                if (ModifierKeys == Keys.Control && key == Keys.End)
                {
                    return this.EnableCtrlHomeEnd;
                }
                else
                {
                    return false;
                }
            }

            bool IsAcceleratorForScrollingUpOnePage(Keys key)
            {
                if (ModifierKeys == Keys.Control && key == Keys.PageUp)
                {
                    return this.EnableCtrlPageUpDown;
                }
                else
                {
                    return false;
                }
            }

            bool IsAcceleratorForScrollingDownOnePage(Keys key)
            {
                if (ModifierKeys == Keys.Control && key == Keys.PageDown)
                {
                    return this.EnableCtrlPageUpDown;
                }
                else
                {
                    return false;
                }
            }

            int MaxScrollPosition()
            {
                return Math.Max(
                    this.scrollBar.Minimum,
                    this.scrollBar.Maximum - this.scrollBar.LargeChange + 1);
            }

            /// <summary>
            /// Scroll the terminal up or down by a certain number of lines.
            /// </summary>
            void ScrollTerminal(int linesDelta)
            {
                var currentValue = this.scrollBar.Value;
                if (linesDelta > 0)
                {
                    //
                    // Scrolling up.
                    //
                    this.scrollBar.Value = Math.Max(
                        this.scrollBar.Minimum,
                        currentValue - linesDelta);
                }
                else
                {
                    //
                    // Scrolling down.
                    //
                    this.scrollBar.Value = Math.Min(
                        MaxScrollPosition(),
                        currentValue - linesDelta);
                }
            }

            Debug.Assert(!this.DesignMode);

            var msgId = (WindowMessage)m.Msg;
            if (msgId == WindowMessage.WM_DESTROY)
            {
                //
                // Pass through and set a flag.
                //
                // From this point on, it's no longer safe to make 
                // any further TerminalXxx P/Invoke calls. In
                // particular, we must ignore the WM_KILLFOCUS 
                // message that might be coming next.
                //
                this.currentSubclassedMessage = null;
                this.terminalWindowDestructionBegun = true;
                SubclassCallback.DefaultWndProc(ref m);
                return;
            }
            else if (this.terminalWindowDestructionBegun)
            {
                //
                // Pass through and skip all subclass logic.
                //
                this.currentSubclassedMessage = null;
                SubclassCallback.DefaultWndProc(ref m);
                return;
            }
            else
            {
                this.currentSubclassedMessage = msgId;
            }

            var terminalHandle = Invariant.ExpectNotNull(this.terminal, "Terminal");

            switch (msgId)
            {
                case WindowMessage.WM_SETFOCUS:
                    {
                        NativeMethods.TerminalSetFocus(terminalHandle);
                        this.caretBlinkTimer.Start();
                        break;
                    }

                case WindowMessage.WM_KILLFOCUS:
                    {
                        NativeMethods.TerminalKillFocus(terminalHandle);

                        this.caretBlinkTimer.Stop();
                        NativeMethods.TerminalSetCursorVisible(terminalHandle, false);
                        break;
                    }

                case WindowMessage.WM_MOUSEACTIVATE:
                    {
                        Focus();
                        NativeMethods.TerminalSetFocus(terminalHandle);

                        break;
                    }

                case WindowMessage.WM_SYSKEYDOWN:
                case WindowMessage.WM_KEYDOWN:
                    {
                        var keyParams = new WmKeyUpDownParams(m);

                        NativeMethods.TerminalSetCursorVisible(terminalHandle, true);
                        this.caretBlinkTimer.Restart();

                        if (IsAcceleratorForCopyingCurrentSelection((Keys)keyParams.VirtualKey) &&
                            NativeMethods.TerminalIsSelectionActive(terminalHandle))
                        {
                            //
                            // Copy selection to clipboard.
                            //
                            // NB. Instead of performing the operation in WM_KEYUP, we perform
                            //     it here and then ignore the corresponding WM_KEYUP message.
                            //     This is because depending on the order in which the user releases
                            //     the key and modifier key, the corresponding key-up event may
                            //     be delivered as two separate WM_KEYUP messages (one for
                            //     Control, one for the character).
                            //
                            var selection = NativeMethods.TerminalGetSelection(terminalHandle);
                            if (!string.IsNullOrWhiteSpace(selection))
                            {
                                ClipboardUtil.SetText(selection);
                            }

                            NativeMethods.TerminalClearSelection(terminalHandle);

                            //
                            // Ignore the subsequent WM_CHAR.
                            //
                            this.ignoreWmCharBecauseOfAccelerator = true;
                        }
                        else if (IsAcceleratorForPasting((Keys)keyParams.VirtualKey))
                        {
                            //
                            // Paste clipboard contents.
                            //
                            // NB. Instead of performing the operation in WM_KEYUP, we perform
                            //     it here and then ignore the corresponding WM_KEYUP message.
                            //     This is because depending on the order in which the user releases
                            //     the key and modifier key, the corresponding key-up event may
                            //     be delivered as two separate WM_KEYUP messages (one for
                            //     Control, one for the character).
                            //
                            var contents = ClipboardUtil.GetText();
                            if (!string.IsNullOrWhiteSpace(contents))
                            {
                                OnUserInput(SanitizeTextForPasting(contents));
                            }

                            //
                            // Ignore the subsequent WM_CHAR.
                            //
                            this.ignoreWmCharBecauseOfAccelerator = true;
                        }
                        else if (IsAcceleratorForScrollingToTop((Keys)keyParams.VirtualKey))
                        {
                            this.scrollBar.Value = 0;
                        }
                        else if (IsAcceleratorForScrollingToBottom((Keys)keyParams.VirtualKey))
                        {
                            this.scrollBar.Value = MaxScrollPosition();
                        }
                        else if (IsAcceleratorForScrollingUpOnePage((Keys)keyParams.VirtualKey))
                        {
                            ScrollTerminal(this.Dimensions.Height);
                        }
                        else if (IsAcceleratorForScrollingDownOnePage((Keys)keyParams.VirtualKey))
                        {
                            ScrollTerminal(-this.Dimensions.Height);
                        }
                        else
                        {
                            NativeMethods.TerminalSendKeyEvent(
                                terminalHandle,
                                keyParams.VirtualKey,
                                keyParams.ScanCode,
                                keyParams.Flags,
                                true);
                        }

                        break;
                    }

                case WindowMessage.WM_SYSKEYUP:
                case WindowMessage.WM_KEYUP:
                    {
                        var keyParams = new WmKeyUpDownParams(m);

                        if (IsAcceleratorForCopyingCurrentSelection((Keys)keyParams.VirtualKey) ||
                            IsAcceleratorForPasting((Keys)keyParams.VirtualKey) ||
                            IsAcceleratorForScrollingToTop((Keys)keyParams.VirtualKey) ||
                            IsAcceleratorForScrollingToBottom((Keys)keyParams.VirtualKey) ||
                            IsAcceleratorForScrollingUpOnePage((Keys)keyParams.VirtualKey) ||
                            IsAcceleratorForScrollingDownOnePage((Keys)keyParams.VirtualKey))
                        {
                            //
                            // We handled these in WM_KEYUP already, so don't pass a stray
                            // WM_KEYDOWN to the terminal.
                            //
                        }
                        else
                        {
                            NativeMethods.TerminalSendKeyEvent(
                                terminalHandle,
                                keyParams.VirtualKey,
                                keyParams.ScanCode,
                                keyParams.Flags,
                                false);
                        }

                        break;
                    }

                case WindowMessage.WM_CHAR:
                    {
                        if (this.ignoreWmCharBecauseOfAccelerator)
                        {
                            //
                            // Ignore because it's part of an accelerator.
                            //
                            this.ignoreWmCharBecauseOfAccelerator = false;
                        }
                        else
                        {
                            var charParams = new WmCharParams(m);
                            NativeMethods.TerminalSendCharEvent(
                                terminalHandle,
                                charParams.Character,
                                charParams.ScanCode,
                                charParams.Flags);
                        }

                        break;
                    }

                case WindowMessage.WM_LBUTTONDOWN:
                case WindowMessage.WM_RBUTTONDOWN:
                    {
                        if (NativeMethods.TerminalIsSelectionActive(terminalHandle))
                        {
                            //
                            // Get (and clear) selected text.
                            //
                            var selection = NativeMethods.TerminalGetSelection(terminalHandle);

                            if (string.IsNullOrWhiteSpace(selection))
                            {
                                //
                                // Clear clipboard instead of copying some whitespace.
                                // This is concistent with how the Windows console
                                // handles this case.
                                //
                                ClipboardUtil.Clear();
                            }
                            else
                            {
                                ClipboardUtil.SetText(selection);
                            }
                        }

                        //
                        // Continue processing message.
                        //
                        // NB. In case of WM_RBUTTONDOWN, the terminal will cause 
                        //     the copied text to be pasted right away.
                        //
                        goto default;
                    }

                case WindowMessage.WM_MOUSEWHEEL:
                    {
                        //
                        // The hi-word contains the distance, in multiples
                        // of 120. 
                        //
                        var delta = (short)(((long)m.WParam) >> 16);
                        if (Control.ModifierKeys.HasFlag(Keys.Control))
                        {
                            //
                            // Control key pressed -> Zoom.
                            //
                            // We only need the sign of the delta to know
                            // whether to zoom in or out.
                            //

                            var oldFont = this.Font;

                            var newFontSize = (delta > 0)
                                ? Math.Min(this.Font.Size + 1, MaximumFontSizeForScrolling)
                                : Math.Max(this.Font.Size - 1, MinimumFontSizeForScrolling);
                            this.Font = new Font(
                                this.Font.FontFamily,
                                newFontSize);

                            oldFont.Dispose();
                        }
                        else
                        {
                            //
                            // Control key not pressed -> scroll.
                            //
                            // Translate delta to the number of lines (+/-) to scroll.
                            //
                            var linesDelta = delta / 120 *
                                Math.Max(SystemInformation.MouseWheelScrollLines, 1);
                            ScrollTerminal(linesDelta);
                        }

                        break;
                    }

                default:
                    SubclassCallback.DefaultWndProc(ref m);
                    break;
            }
        }

        //---------------------------------------------------------------------
        // Testing-only methods.
        //---------------------------------------------------------------------

        internal bool TerminalHandleCreated
        {
            get => this.terminal != null;
        }

        internal IntPtr TerminalWindowHandle
        {
            get => this.terminalSubclass?.WindowHandle ?? IntPtr.Zero;
        }

        internal CaretBlinkTimer BlinkTimer
        {
            get => this.caretBlinkTimer;
        }

        internal void SimulateKey(Keys keyCode)
        {
            Debug.Assert(!this.InvokeRequired, "Must be called on GUI thread");

            var subclass = Invariant.ExpectNotNull(
                this.terminalSubclass,
                "Subclass");

            foreach (var message in KeyboardUtil.ToMessageSequence(
                subclass.WindowHandle,
                keyCode))
            {
                var m = message;
                TerminalSubclassWndProc(ref m);
            }
        }

        internal void SimulateSend(string data)
        {
            Debug.Assert(!this.InvokeRequired, "Must be called on GUI thread");
            OnUserInput(data);
        }

        //---------------------------------------------------------------------
        // Caret blink timer.
        //---------------------------------------------------------------------

        internal sealed class CaretBlinkTimer : IDisposable
        {
            private readonly Timer? timer;

            public bool IsEnabled
            {
                get => this.timer != null && this.timer.Enabled;
            }

            public int Interval
            {
                get => this.timer?.Interval ?? 0;
            }

            public CaretBlinkTimer(uint blinkTime, Action onBlink)
            {
                onBlink.ExpectNotNull(nameof(onBlink));

                if (blinkTime == 0 || blinkTime == uint.MaxValue)
                {
                    //
                    // Caret does not blink (or querying the system setting failed).
                    //
                    this.timer = null;
                }
                else
                {
                    this.timer = new Timer()
                    {
                        Interval = (int)Math.Min(blinkTime, (uint)int.MaxValue)
                    };
                    this.timer.Tick += (_, __) => onBlink();
                }
            }

            public void Start()
            {
                this.timer?.Start();
            }

            public void Stop()
            {
                this.timer?.Stop();
            }

            public void Restart()
            {
                if (this.timer != null)
                {
                    this.timer.Stop();
                    this.timer.Start();
                }
            }

            public void Dispose()
            {
                this.timer?.Dispose();
            }
        }
    }
}
