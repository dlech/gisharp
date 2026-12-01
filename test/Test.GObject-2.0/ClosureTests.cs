// SPDX-License-Identifier: MIT
// Copyright (c) 2016-2021 David Lechner <david@lechnology.com>

using System;
using GISharp.Lib.GObject;
using NUnit.Framework;

namespace GISharp.Test.GObject
{
    public class ClosureTests
    {
        [Test]
        public void TestInvoke()
        {
            var callbackInvoked = false;

            object? callback(object?[] arg)
            {
                Assert.That(arg.Length, Is.EqualTo(2));
                Assert.That(arg[0], Is.EqualTo(1));
                Assert.That(arg[1], Is.EqualTo("string"));
                callbackInvoked = true;

                return true;
            }

            using var closure = new Closure(callback);
            var ret = closure.Invoke<bool>(1, "string");

            Assert.That(callbackInvoked, Is.True);
            Assert.That(ret, Is.True);
        }

        [Test]
        public void TestInvokeThatThrows()
        {
            // (the exception of the callback is rethrown, as of a callback)
            using var closure = new Closure(_ => throw new InvalidOperationException("test"));
            Assert.That(
                () => closure.Invoke<bool>(),
                Throws.Exception.With.InnerException.TypeOf<InvalidOperationException>()
            );
        }

        [Test]
        public void TestInvokeWithNull()
        {
            // (the GType of null is not known)
            using var closure = new Closure(_ => true);
            Assert.That(() => closure.Invoke<bool>(1, null), Throws.ArgumentException);
        }

        [Test]
        public void TestInvokeReturningUtf8()
        {
            // the return value is converted to the requested string type
            using var closure = new Closure(_ => new GISharp.Runtime.Utf8("ret"));
            using var ret = closure.Invoke<GISharp.Runtime.Utf8>();
            Assert.That(ret.ToString(), Is.EqualTo("ret"));
            Assert.That(closure.Invoke<string>(), Is.EqualTo("ret"));
        }
    }
}
