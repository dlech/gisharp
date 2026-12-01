// SPDX-License-Identifier: MIT

using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.Gtk
{
    /// <summary>
    /// Tests of the deprecated widgets that gtk4-widget-factory uses.
    /// </summary>
    public class DeprecatedWidgetTests
    {
        [SetUp]
        public void SetUp() => GtkDisplay.InitOrIgnore();

        static ListStore NewListStore(params string[] rows)
        {
            var store = new ListStore([GType.String, GType.Int]);
            for (var i = 0; i < rows.Length; i++)
            {
                // the iter is filled in by the callee (caller-allocated)
                store.Append(out var iter);
                var text = new Value(GType.String);
                text.Set(rows[i]);
                store.SetValue(iter, 0, in text);
                text.Unset();
                var number = new Value(GType.Int, i);
                store.SetValue(iter, 1, in number);
                number.Unset();
            }
            return store;
        }

        [Test]
        public void TestListStoreWithObjects()
        {
            // (an int for a guint column, converted to the column's type)
            var store = new ListStore([GType.String, GType.UInt]);
            store.Append(out var iter);
            store.SetValue(iter, 0, "one");
            store.SetValue(iter, 1, 5);
            Assert.That(store.GetValue(iter, 0), Is.EqualTo("one"));
            Assert.That(store.GetValue(iter, 1), Is.EqualTo(5u));
            Assert.That(store.GetValue<int>(iter, 1), Is.EqualTo(5));
            Assert.That(() => store.SetValue(iter, 1, -1), Throws.ArgumentException);
            var tree = new TreeStore([GType.String]);
            tree.Append(out var row, null);
            tree.SetValue(row, 0, "a");
            Assert.That(tree.GetValue<string>(row, 0), Is.EqualTo("a"));
        }

        [Test]
        public void TestListStore()
        {
            var store = NewListStore("one", "two");
            Assert.That(store.NColumns, Is.EqualTo(2));
            Assert.That(store.GetColumnType(0), Is.EqualTo(GType.String));

            Assert.That(store.TryGetIterFirst(out var iter), Is.True);
            store.GetValue(iter, 0, out var text);
            Assert.That(text.Get(), Is.EqualTo("one"));
            text.Unset();
            // (the path owns the indices)
            var path = store.GetPath(iter);
            Assert.That(path.Indices.ToArray(), Is.EqualTo(new[] { 0 }));

            // the iter is changed in place
            Assert.That(store.IterNext(ref iter), Is.True);
            store.GetValue(iter, 1, out var number);
            Assert.That((int)number, Is.EqualTo(1));
            Assert.That(store.IterNext(ref iter), Is.False);

            Assert.That(store.TryGetIterFromString(out var second, "1"), Is.True);
            // (the same variable again, which has a string, without unsetting
            // it first, which leaks the string)
            store.GetValue(second, 0, out var reused);
            store.GetValue(second, 1, out reused);
            Assert.That((int)reused, Is.EqualTo(1));

            Assert.That(store.Remove(ref second), Is.False);
            Assert.That(store.IterNChildren(null), Is.EqualTo(1));
        }

        [Test]
        public void TestTreeStore()
        {
            var store = new TreeStore([GType.String]);
            store.Append(out var parent, null);
            store.Append(out var child, parent);
            Assert.That(store.IterHasChild(parent), Is.True);
            Assert.That(store.IterDepth(child), Is.EqualTo(1));
            Assert.That(store.IsAncestor(parent, child), Is.True);
            Assert.That(store.TryIterParent(out var found, child), Is.True);
            Assert.That(store.GetStringFromIter(found), Is.EqualTo("0"));
            Assert.That(store.TryIterNthChild(out var first, parent, 0), Is.True);
            Assert.That(store.GetStringFromIter(first), Is.EqualTo("0:0"));
        }

        [Test]
        public void TestTreePath()
        {
            var path = new TreePath("1:2");
            Assert.That(path.Depth, Is.EqualTo(2));
            Assert.That(path.Indices.ToArray(), Is.EqualTo(new[] { 1, 2 }));
            Assert.That(path.ToString(), Is.EqualTo("1:2"));
            path.Next();
            Assert.That(path.ToString(), Is.EqualTo("1:3"));
            Assert.That(path.Up(), Is.True);
            Assert.That(path.IsAncestor(new TreePath("1:0")), Is.True);
            // (strings that gtk_tree_path_new_from_string() rejects, with a
            // critical or a warning, or accepts)
            Assert.That(
                new[] { "", "abc", "-1", "1:", ":1", " +2", "1::2", "99999999999" },
                Has.All.Matches<string>(x =>
                {
                    try
                    {
                        _ = new TreePath(x);
                        return false;
                    }
                    catch (System.FormatException)
                    {
                        return true;
                    }
                })
            );
            // (not a constructor, which would be the same as new TreePath())
            Assert.That(TreePath.NewFirst().ToString(), Is.EqualTo("0"));
        }

        [Test]
        public void TestComboBoxText()
        {
            var comboBox = new ComboBoxText();
            comboBox.AppendText("one");
            comboBox.Append("id2", "two");
            comboBox.Active = 1;
            Assert.That(comboBox.ActiveText, Is.EqualTo("two"));
            Assert.That(comboBox.ActiveId, Is.EqualTo("id2"));
            Assert.That(comboBox.TryGetActiveIter(out var iter), Is.True);
            Assert.That(comboBox.Model!.GetStringFromIter(iter), Is.EqualTo("1"));
            Assert.That(comboBox.HasEntry, Is.False);

            // (not a constructor, which would be the same as new ComboBoxText())
            var withEntry = (ComboBoxText)ComboBoxText.NewWithEntry();
            Assert.That(withEntry.HasEntry, Is.True);
        }

        [Test]
        public void TestTreeView()
        {
            var store = NewListStore("one", "two");
            var treeView = new TreeView { Model = store };
            var column = new TreeViewColumn { Title = "Text" };
            var renderer = new CellRendererText();
            column.PackStart(renderer, true);
            column.AddAttribute(renderer, "text", 0);
            Assert.That(treeView.AppendColumn(column), Is.EqualTo(1));
            Assert.That(column.TreeView, Is.SameAs(treeView));

            treeView.Selection.SelectPath(new TreePath("1"));
            Assert.That(treeView.Selection.TryGetSelected(out var model, out var iter), Is.True);
            Assert.That(model, Is.SameAs(store));
            model!.GetValue(iter, 0, out var text);
            Assert.That(text.Get(), Is.EqualTo("two"));
            text.Unset();

            // (no model)
            Assert.That(new TreeView().Selection.TryGetSelected(out var none, out _), Is.False);
            Assert.That(none, Is.Null);
        }

        [Test]
        public void TestDialog()
        {
            var dialog = new Dialog();
            var button = dialog.AddButton("OK", (int)ResponseType.Ok);
            Assert.That(dialog.GetWidgetForResponse((int)ResponseType.Ok), Is.SameAs(button));
            Assert.That(dialog.GetResponseForWidget(button), Is.EqualTo((int)ResponseType.Ok));
            var response = 0;
            dialog.ResponseSignal += (_, id) => response = id;
            dialog.Response((int)ResponseType.Cancel);
            Assert.That(response, Is.EqualTo((int)ResponseType.Cancel));
            dialog.Destroy();
        }

        [Test]
        public void TestInfoBarAndStatusbar()
        {
            var infoBar = new InfoBar { MessageType = MessageType.Warning };
            Assert.That(infoBar.MessageType, Is.EqualTo(MessageType.Warning));

            var statusbar = new Statusbar();
            var context = statusbar.GetContextId("test");
            var pushed = "";
            statusbar.TextPushedSignal += (_, _, text) => pushed = text;
            statusbar.Push(context, "message");
            Assert.That(pushed, Is.EqualTo("message"));
        }
    }
}
