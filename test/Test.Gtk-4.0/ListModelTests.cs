// SPDX-License-Identifier: MIT

using System;
using System.Linq;
using System.Runtime.CompilerServices;
using GISharp.Lib.Gio;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using NUnit.Framework;
using ListStore = GISharp.Lib.Gio.ListStore;
using Object = GISharp.Lib.GObject.Object;

namespace GISharp.Test.Gtk
{
    public class ListModelTests
    {
        [SetUp]
        public void SetUp() => GtkDisplay.InitOrIgnore();

        static string[] Strings(IListModel model) =>
            Enumerable
                .Range(0, (int)model.NItems)
                .Select(i => ((StringObject)model.GetItem((uint)i)!).String)
                .ToArray();

        static PropertyExpression StringProperty() =>
            new(typeof(StringObject).ToGType(), null, "string");

        [Test]
        public void TestStringList()
        {
            var list = new StringList(["a", "ü"]);
            list.Append("c");
            Assert.That(Strings(list), Is.EqualTo(new[] { "a", "ü", "c" }));
            list.Splice(0, 2, ["x", "y", "z"]);
            Assert.That(Strings(list), Is.EqualTo(new[] { "x", "y", "z", "c" }));
            Assert.That(list.GetString(3), Is.EqualTo("c"));
            Assert.That(list.GetString(4), Is.Null);
            list.Remove(0);
            Assert.That(list.NItems, Is.EqualTo(3));
        }

        [Test]
        public void TestCustomFilter()
        {
            // (without a function, all items match)
            var all = new CustomFilter(new CustomFilter.ConstructProperties());
            Assert.That(all.Strictness, Is.EqualTo(FilterMatch.All));
            var list = new StringList(["a", "bb", "c"]);
            var length = 1;
            var filter = new CustomFilter(x => ((StringObject)x).String.Length == length);
            var model = new FilterListModel(list, filter);
            Assert.That(Strings(model), Is.EqualTo(new[] { "a", "c" }));
            length = 2;
            filter.Changed(FilterChange.Different);
            Assert.That(Strings(model), Is.EqualTo(new[] { "bb" }));
            // (the model and the filter keep what they were created with)
            Assert.That(model.Model, Is.SameAs(list));
            Assert.That(model.Filter, Is.SameAs(filter));
        }

        [Test]
        public void TestCustomSorter()
        {
            var list = new StringList(["b", "c", "a"]);
            var sign = 1;
            var sorter = new CustomSorter(
                (a, b) =>
                    sign * string.CompareOrdinal(((StringObject)a).String, ((StringObject)b).String)
            );
            var model = new SortListModel(list, sorter);
            Assert.That(Strings(model), Is.EqualTo(new[] { "a", "b", "c" }));
            sign = -1;
            sorter.Changed(SorterChange.Inverted);
            Assert.That(Strings(model), Is.EqualTo(new[] { "c", "b", "a" }));
        }

        [Test]
        public void TestStringFilter()
        {
            using var expression = StringProperty();
            var filter = new StringFilter(expression)
            {
                MatchMode = StringFilterMatchMode.Prefix,
                Search = "ap",
            };
            var model = new FilterListModel(new StringList(["apple", "pear", "Apricot"]), filter);
            Assert.That(Strings(model), Is.EqualTo(new[] { "apple", "Apricot" }));
            filter.IgnoreCase = false;
            Assert.That(Strings(model), Is.EqualTo(new[] { "apple" }));
            // (the filter took a reference of its own)
            Assert.That(expression.ValueType, Is.EqualTo(GType.String));

            // (also as a property of a new object)
            var other = new StringFilter(new() { Expression = expression, Search = "ap" });
            Assert.That(other.Expression, Is.InstanceOf<PropertyExpression>());
            Assert.That(other.Expression!.UnsafeHandle, Is.EqualTo(expression.UnsafeHandle));
        }

        [Test]
        public void TestExpression()
        {
            using var expression = StringProperty();
            Assert.That(expression.TryEvaluate(new StringObject("a"), out var value), Is.True);
            Assert.That(value, Is.EqualTo("a"));
            Assert.That(expression.TryEvaluate(null, out value), Is.False);
            Assert.That(value, Is.Null);
            // (an object of another class)
            Assert.That(expression.TryEvaluate(new StringList(["a"]), out value), Is.False);
            Assert.That(value, Is.Null);
            Assert.That(
                () => new PropertyExpression(typeof(StringObject).ToGType(), null, "typo"),
                Throws.ArgumentException
            );
            // (of an interface)
            using var text = new PropertyExpression(typeof(IEditable).ToGType(), null, "text");
            Assert.That(text.TryEvaluate(new Entry { Text = "hi" }, out value), Is.True);
            Assert.That(value, Is.EqualTo("hi"));
            Assert.That(
                () => new PropertyExpression(typeof(IEditable).ToGType(), null, "typo"),
                Throws.ArgumentException
            );
            Assert.That(
                () => new PropertyExpression(GType.String, null, "length"),
                Throws.ArgumentException
            );
        }

        [Test]
        public void TestDropDown()
        {
            var dropDown = new DropDown(["a", "b"]) { Selected = 1 };
            Assert.That(((StringObject)dropDown.SelectedItem!).String, Is.EqualTo("b"));
            var notified = 0;
            ((System.ComponentModel.INotifyPropertyChanged)dropDown).PropertyChanged += (_, e) =>
                notified += e.PropertyName == nameof(DropDown.Selected) ? 1 : 0;
            dropDown.Selected = 0;
            Assert.That(notified, Is.EqualTo(1));

            using var expression = StringProperty();
            var list = new StringList(["x"]);
            var searchable = new DropDown(list, expression) { EnableSearch = true };
            Assert.That(searchable.Model, Is.SameAs(list));
            // (as what it is)
            using var got = (PropertyExpression)searchable.Expression!;
            var pspec = got.Pspec;
            Assert.That(pspec.Name, Is.EqualTo("string"));
            Assert.That(got.Expression, Is.Null);
            Assert.That(expression.ValueType, Is.EqualTo(GType.String));
        }

        static SignalListItemFactory Factory()
        {
            var factory = new SignalListItemFactory();
            factory.SetupSignal += (_, item) => ((ListItem)item).Child = new Label("");
            factory.BindSignal += (_, item) =>
                ((Label)((ListItem)item).Child!).Text = (
                    (StringObject)((ListItem)item).Item!
                ).String;
            return factory;
        }

        [Test]
        public void TestGridView()
        {
            var selection = new SingleSelection(new StringList(["a", "b"]));
            var factory = Factory();
            var view = new GridView(selection, factory) { MaxColumns = 3 };
            Assert.That(view.Model, Is.SameAs(selection));
            Assert.That(view.Factory, Is.SameAs(factory));
            uint? activated = null;
            view.ActivateSignal += (_, position) => activated = position;
            view.Emit(Signal.Lookup<GridView>("activate"), default, 1u);
            Assert.That(activated, Is.EqualTo(1));
        }

        [Test]
        public void TestColumnView()
        {
            var sorter = new CustomSorter(
                (a, b) => string.CompareOrdinal(((StringObject)a).String, ((StringObject)b).String)
            );
            var column = new ColumnViewColumn("Name", Factory()) { Sorter = sorter };
            var view = new ColumnView(null);
            view.AppendColumn(column);
            // (sorted by the column that is clicked)
            var sorted = new SortListModel(new StringList(["b", "a"]), view.Sorter);
            view.Model = new SingleSelection(sorted);
            Assert.That(view.Columns.NItems, Is.EqualTo(1));
            Assert.That(column.ColumnView, Is.SameAs(view));
            Assert.That(Strings(sorted), Is.EqualTo(new[] { "b", "a" }));
            view.SortByColumn(column, SortType.Ascending);
            Assert.That(Strings(sorted), Is.EqualTo(new[] { "a", "b" }));
            view.SortByColumn(column, SortType.Descending);
            Assert.That(Strings(sorted), Is.EqualTo(new[] { "b", "a" }));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static (WeakReference, FilterListModel) CreateFiltered()
        {
            var captured = new object();
            var filter = new CustomFilter(x => captured is not null);
            return (
                new WeakReference(captured),
                new FilterListModel(new StringList(["a"]), filter)
            );
        }

        [Test]
        public void TestFilterFuncIsReleased()
        {
            // (kept by the filter, also when only GTK has it)
            var (captured, model) = CreateFiltered();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Assert.That(captured.IsAlive, Is.True);
            Assert.That(Strings(model), Is.EqualTo(new[] { "a" }));
            model.Filter = null;
            for (var i = 0; i < 20 && captured.IsAlive; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GISharp.Lib.GLib.MainContext.Default.Iteration(false);
            }
            Assert.That(captured.IsAlive, Is.False);
        }
    }
}
