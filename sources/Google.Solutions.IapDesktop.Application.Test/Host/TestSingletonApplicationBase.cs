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

using Google.Solutions.IapDesktop.Application.Host;
using NUnit.Framework;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Google.Solutions.IapDesktop.Application.Test.Host
{
    [TestFixture]
    public class TestSingletonApplicationBase
    {
        private class Singleton : SingletonApplicationBase
        {
            private readonly AutoResetEvent runningEvent = new AutoResetEvent(false);
            private readonly AutoResetEvent quitEvent = new AutoResetEvent(false);

            public string[]? FirstInvocationArgs = null;
            public string[]? SubsequentInvocationArgs = null;
            public Exception? SubsequentInvocationException = null;

            public Singleton(string name) : base(name)
            {
            }

            protected override int HandleFirstInvocation(string[] args)
            {
                this.FirstInvocationArgs = args;

                this.runningEvent.Set();
                this.quitEvent.WaitOne();

                return 1;
            }

            protected override int HandleSubsequentInvocation(string[] args)
            {
                this.SubsequentInvocationArgs = args;

                this.runningEvent.Set();

                return 2;
            }

            protected override void HandleSubsequentInvocationException(Exception e)
            {
                this.SubsequentInvocationException = e;
            }

            public void WaitTillRunning()
            {
                this.runningEvent.WaitOne();
            }

            public void Quit()
            {
                this.quitEvent.Set();
            }
        }

        private class HungSingleton : Singleton
        {
            public HungSingleton(string name) : base(name)
            {
            }

            protected override int HandleSubsequentInvocation(string[] args)
            {
                throw new TimeoutException("unresponsive");
            }
        }

        private class FailingSingleton : SingletonApplicationBase
        {
            public int InvocationCount { get; private set; }

            public FailingSingleton(string name) : base(name)
            {
            }

            protected override int HandleFirstInvocation(string[] args)
            {
                this.InvocationCount++;
                throw new IOException("Simulated network/IO error");
            }

            protected override int HandleSubsequentInvocation(string[] args)
            {
                return 0;
            }

            protected override void HandleSubsequentInvocationException(Exception e)
            {
            }
        }

        //---------------------------------------------------------------------
        // Run.
        //---------------------------------------------------------------------

        [Test]
        public void Run_WhenNoInstanceRunning_ThenRunStartsNewInstance(
            [Values(
                new string[0],
                new [] {"one", "two"},
                new [] {"one two", "three"}
            )] string[] args)
        {
            var app = new Singleton(Guid.NewGuid().ToString());
            Task.Factory.StartNew(() =>
            {
                app.Run(args);
            },
            TaskCreationOptions.LongRunning);

            // Wait for first app to start.
            app.WaitTillRunning();

            app.Quit();
            Assert.That(app.FirstInvocationArgs, Is.EqualTo(args));
        }

        [Test]
        public void Run_WhenInstanceRunning_ThenRunPassesArgumentsToFirstInstance(
            [Values(
                new string[0],
                new [] {"one", "two"},
                new [] {"one two", "three"}
            )] string[] args)
        {
            var app = new Singleton(Guid.NewGuid().ToString());
            Task.Factory.StartNew(() =>
            {
                app.Run(new[] { "first", "app" });
            },
            TaskCreationOptions.LongRunning);

            // Wait for first app to start.
            app.WaitTillRunning();

            app.Run(args);

            // Wait till first app received data.
            app.WaitTillRunning();
            Assert.That(app.SubsequentInvocationArgs, Is.EqualTo(args));

            app.Run(new[] { "third" });
            Assert.That(app.SubsequentInvocationArgs, Is.EqualTo(new[] { "third" }));

            app.Quit();
        }

        [Test]
        public void Run_WhenFirstInstanceHung_ThenRunStartsNewInstance()
        {
            var appName = Guid.NewGuid().ToString();

            var first = new HungSingleton(appName);
            Task.Factory.StartNew(() =>
            {
                first.Run(new[] { "first" });
            },
            TaskCreationOptions.LongRunning);

            // Wait for first app to start.
            first.WaitTillRunning();

            var second = new Singleton(appName);

            Task.Factory.StartNew(() =>
            {
                second.Run(new[] { "second" });
            },
            TaskCreationOptions.LongRunning);

            second.WaitTillRunning();

            first.Quit();
            second.Quit();

            Assert.That(second.FirstInvocationArgs, Is.EqualTo(new[] { "second" }));
        }

        [Test]
        public void Run_WhenInstanceNamesOnlyDifferInCasing_ThenRunPassesArgumentsToFirstInstance()
        {
            var guid = Guid.NewGuid().ToString();
            var first = new Singleton("TEST_" + guid);
            Task.Factory.StartNew(() => first.Run(new[] { "first" }));
            first.WaitTillRunning();

            var second = new Singleton("test_" + guid);
            Task.Factory.StartNew(() => second.Run(new[] { "second" }));

            first.WaitTillRunning();
            Assert.That(
                first.SubsequentInvocationArgs, Is.EqualTo(new[] { "second" }));

            first.Quit();
            second.Quit();
        }

        [Test]
        public void Run_WhenFirstInvocationThrowsException_ThenExceptionPropagatesAndNoRetryIsAttempted()
        {
            var app = new FailingSingleton(Guid.NewGuid().ToString());

            Assert.Throws<IOException>(() => app.Run(Array.Empty<string>()));
            Assert.That(app.InvocationCount, Is.EqualTo(1));
        }

        //---------------------------------------------------------------------
        // Object names.
        //---------------------------------------------------------------------

        [Test]
        public void ObjectName_IsLocal()
        {
            var app = new Singleton("test");
            Assert.That(app.MutexName, Does.StartWith("Local\\test_"));
            Assert.That(app.PipeName, Does.StartWith("test_"));
        }

        [Test]
        public void ObjectName_IncludeSessionId()
        {
            var app = new Singleton("test");
            Assert.That(app.MutexName, Does.Contain($"_{app.SessionId:X}_"));
            Assert.That(app.PipeName, Does.Contain($"_{app.SessionId:X}_"));
        }

        [Test]
        public void ObjectName_IncludeUsername()
        {
            var app = new Singleton("test");
            Assert.That(app.MutexName, Does.Contain(Environment.UserName.ToLower()));
            Assert.That(app.PipeName, Does.Contain(Environment.UserName.ToLower()));
        }
    }
}