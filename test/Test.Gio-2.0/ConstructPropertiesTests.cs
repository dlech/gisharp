// SPDX-License-Identifier: MIT

using GISharp.Lib.Gio;
using GISharp.Lib.GLib;
using NUnit.Framework;

namespace GISharp.Test.Gio
{
    // new T(new() { ... }): construct-only properties, by the ConstructProperties of a class
    public class ConstructPropertiesTests
    {
        [Test]
        public void TestConstructOnly()
        {
            using var parameterType = VariantType.String;
            using var action = new SimpleAction(
                new()
                {
                    Name = "open",
                    ParameterType = parameterType,
                    Enabled = false,
                }
            );
            Assert.That(action.Name, Is.EqualTo("open"));
            Assert.That(action.ParameterType!.ToString(), Is.EqualTo("s"));
            Assert.That(action.Enabled, Is.False);
        }

        [Test]
        public void TestNotReadable()
        {
            // (construct-only, with no C constructor that takes both; an array
            // of strings is a string[]; PropertyAction's object and
            // property-name below are not readable)
            using var icon = new ThemedIcon(
                new() { Names = ["a", "b"], UseDefaultFallbacks = true }
            );
            Assert.That(icon.UseDefaultFallbacks, Is.True);
            var names = new System.Collections.Generic.List<string>();
            foreach (var name in icon.Names)
            {
                names.Add(name.ToString());
            }
            // (with the generic fallbacks of the names)
            Assert.That(names, Does.Contain("a").And.Contain("b"));

            using var target = new SimpleAction("target", null);
            using var action = new PropertyAction(
                new()
                {
                    Name = "enabled",
                    Object = target,
                    PropertyName = "enabled",
                }
            );
            Assert.That(action.Name, Is.EqualTo("enabled"));
            Assert.That((bool)action.State!, Is.True);
        }

        [Test]
        public void TestNone()
        {
            // (none set: the defaults)
            using var action = new SimpleAction(new());
            Assert.That(action.Name, Is.Null);
            Assert.That(action.Enabled, Is.True);
        }

        [Test]
        public void TestCopies()
        {
            // (a copy that sets one more does not change the first)
            var properties = new SimpleAction.ConstructProperties { Name = "a" };
            var more = properties with { Enabled = false };
            using var a = new SimpleAction(properties);
            using var b = new SimpleAction(more);
            Assert.That(a.Enabled, Is.True);
            Assert.That(b.Enabled, Is.False);
            Assert.That(b.Name, Is.EqualTo("a"));

            // (one that sets one again replaces it: GLib takes a construct
            // property only once)
            using var c = new SimpleAction(properties with { Name = "c" });
            Assert.That(c.Name, Is.EqualTo("c"));
        }
    }
}
