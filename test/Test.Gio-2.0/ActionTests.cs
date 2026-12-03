// SPDX-License-Identifier: MIT
// Copyright (c) 2016-2021 David Lechner <david@lechnology.com>

using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using GISharp.Lib.Gio;
using GISharp.Lib.GIRepository;
using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;
using static GISharp.TestHelpers;
using InterfaceInfo = GISharp.Lib.GIRepository.InterfaceInfo;
using Object = GISharp.Lib.GObject.Object;
using Transfer = GISharp.Runtime.Transfer;

namespace GISharp.Test.Gio
{
    public class ActionTests
    {
        [Test]
        public void TestGType()
        {
            var gtype = typeof(IAction).ToGType();
            Assert.That(gtype.Name, Is.EqualTo("GAction"));
            var info = (InterfaceInfo)Repository.Default.FindByGtype(gtype);
            Assert.That(
                Marshal.SizeOf<ActionInterface.UnmanagedStruct>(),
                Is.EqualTo(info.IfaceStruct.Size)
            );
        }

        [Test]
        public void TestEnabledProperty()
        {
            using var obj = TestAction.New();
            // default value is true
            Assert.That(obj.Enabled, Is.True);
            Assert.That(obj.GetEnabled(), Is.True);
            Assert.That(obj.GetProperty("enabled"), Is.True);
        }

        [Test]
        public void TestNameProperty()
        {
            var expected = "test-action-name";
            using var obj = TestAction.New(expected);
            Assert.That<string>(obj.Name!, Is.EqualTo(expected));
            Assert.That<string>(obj.GetName(), Is.EqualTo(expected));
            Assert.That(obj.GetProperty("name"), Is.EqualTo(expected));
        }

        [Test]
        public void TestParameterTypeProperty()
        {
            using var obj = TestAction.New();
            Assert.That(obj.ParameterType, Is.EqualTo(VariantType.Boolean));
            Assert.That(obj.GetParameterType(), Is.EqualTo(VariantType.Boolean));
            Assert.That(obj.GetProperty("parameter-type"), Is.EqualTo(VariantType.Boolean));
        }

        [Test]
        public void TestStateProperty()
        {
            using var obj = TestAction.New();
            Assert.That((int)obj.State!, Is.EqualTo(2));
            Assert.That((int)obj.GetState()!, Is.EqualTo(2));
            Assert.That((int)(Variant)obj.GetProperty("state")!, Is.EqualTo(2));
        }

        [Test]
        public void TestStateTypeProperty()
        {
            using var obj = TestAction.New();
            Assert.That(obj.StateType, Is.EqualTo(VariantType.Int32));
            Assert.That(obj.GetStateType(), Is.EqualTo(VariantType.Int32));
            Assert.That(obj.GetProperty("state-type"), Is.EqualTo(VariantType.Int32));
        }

        [Test]
        public void TestThatActivateImplementationIsCalled()
        {
            using var obj = TestAction.New();
            using var parameter = new Variant(1);
            Assume.That(obj.ActivateCallbackCount, Is.EqualTo(0));
            obj.Activate(parameter);
            Assert.That(obj.ActivateCallbackCount, Is.EqualTo(1));
        }

        [Test]
        public void TestThatChangeStateImplementationIsCalled()
        {
            using var obj = TestAction.New();
            using var value = new Variant(1);
            Assume.That(obj.ChangeStateCallbackCount, Is.EqualTo(0));
            obj.ChangeState(value);
            Assert.That(obj.ChangeStateCallbackCount, Is.EqualTo(1));
        }

        [Test]
        public void TestThatGetEnabledImplementationIsCalled()
        {
            using var obj = TestAction.New();
            Assume.That(obj.GetEnabledCallbackCount, Is.EqualTo(0));
            var actual = obj.GetEnabled();
            Assert.That(actual, Is.True);
            Assert.That(obj.GetEnabledCallbackCount, Is.EqualTo(1));
        }

        [Test]
        public void TestThatGetNameImplementationIsCalled()
        {
            const string expected = "test-action-name";
            using var obj = TestAction.New(expected);
            Assume.That(obj.GetNameCallbackCount, Is.EqualTo(0));
            var actual = obj.GetName();
            Assert.That<string>(actual, Is.EqualTo(expected));
            Assert.That(obj.GetNameCallbackCount, Is.EqualTo(1));
        }

        [Test]
        public void TestThatGetParameterTypeImplementationIsCalled()
        {
            using var obj = TestAction.New();
            Assume.That(obj.GetParameterTypeCallbackCount, Is.EqualTo(0));
            var actual = obj.GetParameterType();
            Assert.That(actual, Is.EqualTo(VariantType.Boolean));
            Assert.That(obj.GetParameterTypeCallbackCount, Is.EqualTo(1));
        }

        [Test]
        public void TestThatGetStateImplementationIsCalled()
        {
            using var obj = TestAction.New();
            Assume.That(obj.GetStateCallbackCount, Is.EqualTo(0));
            var actual = obj.GetState();
            Assert.That((int)actual!, Is.EqualTo(2));
            Assert.That(obj.GetStateCallbackCount, Is.EqualTo(1));
        }

        [Test]
        public void TestThatGetStateHintImplementationIsCalled()
        {
            using var obj = TestAction.New();
            Assume.That(obj.GetStateHintCallbackCount, Is.EqualTo(0));
            var actual = obj.GetStateHint();
            Assert.That(actual, Is.Null);
            Assert.That(obj.GetStateHintCallbackCount, Is.EqualTo(1));
        }

        [Test]
        public void TestThatGetStateTypeImplementationIsCalled()
        {
            using var obj = TestAction.New();
            Assume.That(obj.GetStateTypeCallbackCount, Is.EqualTo(0));
            var actual = obj.GetStateType();
            Assert.That(actual, Is.EqualTo(VariantType.Int32));
            Assert.That(obj.GetStateTypeCallbackCount, Is.EqualTo(1));
        }

        [Test]
        public void TestNameIsValidNullArgument()
        {
            Assert.That(IAction.NameIsValid("test"), Is.True);
            Assert.That(IAction.NameIsValid(""), Is.False);
        }

        [Test]
        public void TestNameIsValidEmptyIsNotValid()
        {
            Assert.That(IAction.NameIsValid(string.Empty), Is.False);
        }

        [Test]
        public void TestNameIsValidWithValid()
        {
            Assert.That(IAction.NameIsValid("a.valid-name123"), Is.True);
        }

        [Test]
        public void TestNameIsValidWithInvalidName()
        {
            Assert.That(IAction.NameIsValid("not a valid name"), Is.False);
        }

        [Test]
        public void TestParseDetailedNameWithInvalidName()
        {
            Assert.That(
                () => IAction.ParseDetailedName("invalid name", out var actionName, out var target),
                ThrowsGErrorException(VariantParseError.Failed)
            );
        }

        [Test]
        public void TestParseDetailedNameActionWithNoTarget()
        {
            IAction.ParseDetailedName("action", out var actionName, out var target);
            try
            {
                Assert.That(actionName, Is.EqualTo("action"));
                Assert.That(target, Is.Null);
            }
            finally
            {
                target?.Dispose();
            }
        }

        [Test]
        public void TestParseDetailedNameActionWithStringTarget()
        {
            IAction.ParseDetailedName("action::target", out var actionName, out var target);
            try
            {
                Assert.That(actionName, Is.EqualTo("action"));
                Assert.That((string)target!, Is.EqualTo("target"));
            }
            finally
            {
                target?.Dispose();
            }
        }

        [Test]
        public void TestParseDetailedNameActionWithIntTarget()
        {
            IAction.ParseDetailedName("action(42)", out var actionName, out var target);
            try
            {
                Assert.That(actionName, Is.EqualTo("action"));
                Assert.That((int)target!, Is.EqualTo(42));
            }
            finally
            {
                target?.Dispose();
            }
        }

        [Test]
        public void TestDefaultProperties()
        {
            using var name = new Utf8("test");
            using var state = new Variant(42);
            var handle = g_simple_action_new_stateful(
                name.UnsafeHandle,
                IntPtr.Zero,
                state.UnsafeHandle
            );
#pragma warning disable GI1301 // (on purpose: a handle from C)
            using var action = new TestActionWrapper(handle, Transfer.Full);
#pragma warning restore GI1301
            IAction iface = action;
            Assert.That(iface.Enabled, Is.True);
            Assert.That(iface.Name?.ToString(), Is.EqualTo("test"));
            Assert.That(iface.ParameterType, Is.Null);
            Assert.That((int)iface.State!, Is.EqualTo(42));
            Assert.That(iface.StateType?.ToString(), Is.EqualTo("i"));
        }

        [DllImport("gio-2.0")]
        static extern IntPtr g_simple_action_new_stateful(
            IntPtr name,
            IntPtr parameterType,
            IntPtr state
        );

        // uses the default implementations of IAction
        sealed class TestActionWrapper : Object, IAction
        {
            public TestActionWrapper(IntPtr handle, Transfer ownership)
                : base(handle, ownership) { }
        }

        [Test]
        public void TestRegisterWithoutImplementationInterface()
        {
            Assert.That(
                () => typeof(TestIncompleteAction).ToGType(),
                Throws.ArgumentException.With.Message.Contains("IActionImplementation")
            );
            // an interface without properties, where GLib wouldn't complain
            Assert.That(
                () => typeof(TestIncompleteActionMap).ToGType(),
                Throws.ArgumentException.With.Message.Contains("IActionMapImplementation")
            );
        }

        [Test]
        public void TestSubclassOfExplicitProperties()
        {
            // inherits IAction, whose re-abstracted properties have no
            // implementation in IActionImplementation's interface map
            using var action = TestExplicitActionSubclass.New();
            Assert.That((bool)action.GetProperty("enabled")!, Is.True);
        }

        [Test]
        public void TestExplicitPropertyChanged()
        {
            using var action = TestExplicitAction.New();
            var names = new System.Collections.Generic.List<string?>();
            ((INotifyPropertyChanged)action).PropertyChanged += (_, e) => names.Add(e.PropertyName);
            action.Notify("enabled");
            Assert.That(names, Is.EqualTo(new[] { "Enabled" }));
        }

        [Test]
        public void TestExplicitProperties()
        {
            using var action = TestExplicitAction.New();
            Assert.That((bool)action.GetProperty("enabled")!, Is.True);
            // strings are System.String
            Assert.That(action.GetProperty("name"), Is.EqualTo("explicit"));
        }

        [Test]
        public void TestExplicitPropertiesByReflection()
        {
            // (as above, of a class without the generated code)
            using var action = Object.CreateInstance<TestExplicitActionByReflection>();
            Assert.That((bool)action.GetProperty("enabled")!, Is.True);
            Assert.That(action.GetProperty("name"), Is.EqualTo("explicit"));
        }
    }

    // compiles because IAction has default implementations, but GLib needs
    // the properties and virtual methods of IActionImplementation (which the
    // analyzer reports)
#pragma warning disable GI1106
    [GType]
    sealed partial class TestIncompleteAction : Object, IAction { }

    [GType]
    sealed partial class TestIncompleteActionMap : Object, IActionMap { }
#pragma warning restore GI1106

    [GType]
    sealed partial class TestExplicitActionSubclass : TestExplicitAction
    {
        public static new TestExplicitActionSubclass New() =>
            CreateInstance<TestExplicitActionSubclass>();
    }

    // (not partial: by reflection)
    [GType]
#pragma warning disable GI1001 // (not partial: the runtime's reflection path)
    sealed class TestExplicitActionByReflection : Object, IActionImplementation
#pragma warning restore GI1001
    {
        readonly Utf8 name = new("explicit");

        public TestExplicitActionByReflection(IntPtr handle, Transfer ownership)
            : base(handle, ownership) { }

        bool IAction.Enabled => true;

        string? IAction.Name => name;

        VariantType? IAction.ParameterType => null;

        Variant? IAction.State => null;

        VariantType? IAction.StateType => null;

        void IActionImplementation.DoActivate(Variant? parameter) { }

        void IActionImplementation.DoChangeState(Variant value) { }

        bool IActionImplementation.DoGetEnabled() => true;

        UnownedUtf8 IActionImplementation.DoGetName() => name;

        VariantType? IActionImplementation.DoGetParameterType() => null;

        Variant IActionImplementation.DoGetState() => null!;

        Variant? IActionImplementation.DoGetStateHint() => null;

        VariantType? IActionImplementation.DoGetStateType() => null;
    }

    // implements the properties explicitly
    [GType]
    partial class TestExplicitAction : Object, IActionImplementation
    {
        readonly Utf8 name = new("explicit");

        public static TestExplicitAction New() => CreateInstance<TestExplicitAction>();

        bool IAction.Enabled => true;

        string? IAction.Name => name;

        VariantType? IAction.ParameterType => null;

        Variant? IAction.State => null;

        VariantType? IAction.StateType => null;

        void IActionImplementation.DoActivate(Variant? parameter) { }

        void IActionImplementation.DoChangeState(Variant value) { }

        bool IActionImplementation.DoGetEnabled() => true;

        UnownedUtf8 IActionImplementation.DoGetName() => name;

        VariantType? IActionImplementation.DoGetParameterType() => null;

        Variant IActionImplementation.DoGetState() => null!;

        Variant? IActionImplementation.DoGetStateHint() => null;

        VariantType? IActionImplementation.DoGetStateType() => null;
    }

    [GType]
    sealed partial class TestAction : Object, IActionImplementation
    {
        Utf8? name;

        public bool Enabled => ((IActionImplementation)this).DoGetEnabled();

        public string? Name => name;

        public VariantType? ParameterType => ((IActionImplementation)this).DoGetParameterType();

        public Variant? State => ((IActionImplementation)this).DoGetState();

        public VariantType? StateType => ((IActionImplementation)this).DoGetStateType();

        public int ActivateCallbackCount;

        void IActionImplementation.DoActivate(Variant? parameter)
        {
            Assert.That((int)parameter!, Is.EqualTo(1));
            ActivateCallbackCount++;
        }

        public int ChangeStateCallbackCount;

        void IActionImplementation.DoChangeState(Variant value)
        {
            Assert.That((int)value, Is.EqualTo(1));
            ChangeStateCallbackCount++;
        }

        public int GetEnabledCallbackCount;

        bool IActionImplementation.DoGetEnabled()
        {
            GetEnabledCallbackCount++;
            return true;
        }

        public int GetNameCallbackCount;

        UnownedUtf8 IActionImplementation.DoGetName()
        {
            GetNameCallbackCount++;
            return name!;
        }

        public int GetParameterTypeCallbackCount;

        VariantType? IActionImplementation.DoGetParameterType()
        {
            GetParameterTypeCallbackCount++;
            return VariantType.Boolean;
        }

        public int GetStateCallbackCount;

        Variant IActionImplementation.DoGetState()
        {
            GetStateCallbackCount++;
            return new Variant(2);
        }

        public int GetStateHintCallbackCount;

        Variant? IActionImplementation.DoGetStateHint()
        {
            GetStateHintCallbackCount++;
            return null;
        }

        public int GetStateTypeCallbackCount;

        VariantType? IActionImplementation.DoGetStateType()
        {
            GetStateTypeCallbackCount++;
            return VariantType.Int32;
        }

        public static TestAction New() => New("TestAction");

        public static TestAction New(string name)
        {
            var instance = CreateInstance<TestAction>();
            // DoGetName() returns it, so it must outlive the call
            instance.name = new Utf8(name);
            return instance;
        }
    }
}
