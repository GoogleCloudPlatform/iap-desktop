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

using Google.Solutions.Common.Util;
using NUnit.Framework;
using System;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Google.Solutions.Common.Test.Util
{
    [TestFixture]
    public class TestExceptionExtensions : CommonFixtureBase
    {
        private static void ThrowArgumentException()
        {
            throw new ArgumentException("sample");
        }

        private static ArgumentException CreateException()
        {
            try
            {
                ThrowArgumentException();
                return null!;
            }
            catch (ArgumentException e)
            {
                return e;
            }
        }

        //---------------------------------------------------------------------
        // Unwrap.
        //---------------------------------------------------------------------

        [Test]
        public void Unwrap_WhenRegularException_ThenUnwrapDoesNothing()
        {
            var ex = new ApplicationException();

            var unwrapped = ex.Unwrap();

            Assert.That(unwrapped, Is.SameAs(ex));
        }

        [Test]
        public void Unwrap_WhenAggregateException()
        {
            var inner1 = new ApplicationException();
            var inner2 = new ApplicationException();
            var aggregate = new AggregateException(inner1, inner2);

            var unwrapped = aggregate.Unwrap();

            Assert.That(unwrapped, Is.SameAs(inner1));
        }

        [Test]
        public void Unwrap_WhenAggregateExceptionContainsAggregateException()
        {
            var inner1 = new ApplicationException();
            var inner2 = new ApplicationException();
            var aggregate = new AggregateException(
                new AggregateException(
                    new TargetInvocationException(inner1)), inner2);

            var unwrapped = aggregate.Unwrap();

            Assert.That(unwrapped, Is.SameAs(inner1));
        }

        [Test]
        public void Unwrap_WhenAggregateExceptionWithoutInnerException_ThenUnwrapDoesNothing()
        {
            var aggregate = new AggregateException();
            var unwrapped = aggregate.Unwrap();

            Assert.That(unwrapped, Is.SameAs(aggregate));
        }

        [Test]
        public void Unwrap_WhenTargetInvocationException()
        {
            var inner = new ApplicationException();
            var target = new TargetInvocationException("", inner);

            var unwrapped = target.Unwrap();

            Assert.That(unwrapped, Is.SameAs(inner));
        }

        //---------------------------------------------------------------------
        // FlattenInnerExceptions.
        //---------------------------------------------------------------------

        [Test]
        public void FlattenInnerExceptions_WhenRegularException_ThenReturnsSingleException()
        {
            var ex = new ArgumentException("sample");

            Assert.That(
                ex.FlattenInnerExceptions(),
                Is.EqualTo(new Exception[] { ex }));
        }

        [Test]
        public void FlattenInnerExceptions_WhenNestedInnerExceptions_ThenReturnsAllInOrder()
        {
            var leaf = new InvalidOperationException("leaf");
            var middle = new ApplicationException("middle", leaf);
            var root = new ArgumentException("root", middle);

            Assert.That(
                root.FlattenInnerExceptions(),
                Is.EqualTo(new Exception[] { root, middle, leaf }));
        }

        [Test]
        public void FlattenInnerExceptions_WhenAggregateException_ThenReturnsFullTree()
        {
            var leaf1 = new ArgumentException("leaf1");
            var leaf2 = new InvalidOperationException("leaf2");
            var leaf3 = new ApplicationException("leaf3");
            var branch = new Exception("branch", leaf3);
            var innerAggregate = new AggregateException(leaf1, leaf2);
            var rootAggregate = new AggregateException(innerAggregate, branch);

            Assert.That(
                rootAggregate.FlattenInnerExceptions(),
                Is.EqualTo(new Exception[]
                {
                    rootAggregate,
                    innerAggregate,
                    leaf1,
                    leaf2,
                    branch,
                    leaf3
                }));
        }

        [Test]
        public void FlattenInnerExceptions_WhenEmptyAggregateException_ThenReturnsAggregateException()
        {
            var aggregate = new AggregateException();

            Assert.That(
                aggregate.FlattenInnerExceptions(),
                Is.EqualTo(new Exception[] { aggregate }));
        }

        [Test]
        public void FlattenInnerExceptions_WhenExceptionWrapsAggregateException_ThenReturnsFullTree()
        {
            var inner1 = new ArgumentException("one");
            var inner2 = new InvalidOperationException("two");
            var aggregate = new AggregateException(inner1, inner2);
            var root = new ApplicationException("outer", aggregate);

            Assert.That(
                root.FlattenInnerExceptions(),
                Is.EqualTo(new Exception[] { root, aggregate, inner1, inner2 }));
        }

        //---------------------------------------------------------------------
        // FullMessage.
        //---------------------------------------------------------------------

        [Test]
        public void FullMessage_WhenExceptionHasNoInnerException_ThenFullMessageIsSameAsMessage()
        {
            var ex = new ArgumentException("something went wrong!");
            Assert.That(ex.FullMessage(), Is.EqualTo(ex.Message));
        }

        [Test]
        public void FullMessage_WhenExceptionHasInnerException_ThenFullMessageContainsAllMessages()
        {
            var ex = new ArgumentException("One",
                new InvalidOperationException("two",
                    new Exception("three")));
            Assert.That(ex.FullMessage(), Is.EqualTo("One: two: three"));
        }

        //---------------------------------------------------------------------
        // ToString.
        //---------------------------------------------------------------------

        [Test]
        public void ToString_WhenNoOptionsSet()
        {
            var ex = CreateException();
            Assert.That(
                ex.ToString(ExceptionFormatOptions.None), Is.EqualTo(ex.ToString()));
        }

        [Test]
        public void ToString_WhenIncludeOffsets()
        {
            var ex = CreateException();
            Assert.That(
                ex.ToString(ExceptionFormatOptions.IncludeOffsets), Does.Contain("CreateException() +IL_00"));
        }

        [Test]
        public void ToString_WhenCompact()
        {
            var ex = CreateException();
            Assert.That(
                ex.ToString(ExceptionFormatOptions.Compact), 
                Does.Contain($"{GetType().Name}.CreateException"));
        }

        //---------------------------------------------------------------------
        // IsComException.
        //---------------------------------------------------------------------

        [Test]
        public void IsComException()
        {
            Assert.That(new COMException().IsComException(), Is.True);
            Assert.That(new InvalidComObjectException().IsComException(), Is.True);
            Assert.That(new AggregateException(new COMException()).IsComException(), Is.True);
            Assert.That(new TargetInvocationException(new COMException()).IsComException(), Is.True);
            Assert.That(new InvalidOperationException("...", new COMException()).IsComException(), Is.False);
        }
    }
}
