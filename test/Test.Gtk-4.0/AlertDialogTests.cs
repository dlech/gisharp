// SPDX-License-Identifier: MIT

using System;
using System.Linq;
using System.Threading.Tasks;
using GISharp.Lib.Gio;
using GISharp.Lib.GLib;
using GISharp.Lib.Gtk;
using NUnit.Framework;

namespace GISharp.Test.Gtk
{
    public class AlertDialogTests
    {
        [SetUp]
        public void SetUp() => GtkDisplay.InitOrIgnore();

        static T Wait<T>(Task<T> task)
        {
            var end = System.DateTime.UtcNow.AddSeconds(20);
            while (!task.IsCompleted)
            {
                Assert.That(System.DateTime.UtcNow, Is.LessThan(end), "no answer");
                MainContext.Default.Iteration(false);
            }
            return task.GetAwaiter().GetResult();
        }

#pragma warning disable CS0612, CS0618 // (the window of an AlertDialog is a GtkDialog)
        static void Respond(int response)
        {
            var windows = Window.Toplevels;
            Enumerable
                .Range(0, (int)windows.NItems)
                .Select(i => windows.GetItem((uint)i))
                .OfType<Dialog>()
                .Single()
                .Response(response);
        }
#pragma warning restore CS0612, CS0618

        [Test]
        public void TestProperties()
        {
            var dialog = new AlertDialog("100 %s")
            {
                Detail = "They are lost.",
                Buttons = ["Cancel", "Löschen"],
                CancelButton = 0,
                DefaultButton = 1,
                Modal = false,
            };
            Assert.That(dialog.Message, Is.EqualTo("100 %s"));
            Assert.That(dialog.Detail, Is.EqualTo("They are lost."));
            Assert.That(dialog.Buttons, Is.EqualTo(new[] { "Cancel", "Löschen" }));
            Assert.That((dialog.CancelButton, dialog.DefaultButton), Is.EqualTo((0, 1)));
            Assert.That(dialog.Modal, Is.False);

            var empty = new AlertDialog(new());
            Assert.That(empty.Message, Is.Null);
            Assert.That(empty.Detail, Is.Null);
            Assert.That(empty.Buttons, Is.Null);
            Assert.That(() => new AlertDialog((string)null!), Throws.ArgumentNullException);
        }

        [Test]
        public void TestChooseAsync()
        {
            var dialog = new AlertDialog("Save?") { Buttons = ["Cancel", "Save"] };
            var task = dialog.ChooseAsync(null);
            Respond(1);
            Assert.That(Wait(task), Is.EqualTo(1));

            // (closed without a cancel button)
            task = dialog.ChooseAsync(null);
            Respond((int)ResponseType.DeleteEvent);
            var ex = Assert.Throws<Error.Exception>(() => Wait(task));
            Assert.That(ex!.Matches(DialogError.Dismissed), Is.True);

            dialog.CancelButton = 0;
            task = dialog.ChooseAsync(null);
            Respond((int)ResponseType.DeleteEvent);
            Assert.That(Wait(task), Is.EqualTo(0));
        }

        [Test]
        public void TestCancelledChooseAsync()
        {
            var dialog = new AlertDialog("Save?");
            var cancellable = new Cancellable();
            var task = dialog.ChooseAsync(null, cancellable);
            cancellable.Cancel();
            var ex = Assert.Throws<Error.Exception>(() => Wait(task));
            Assert.That(ex!.Matches(IOErrorEnum.Cancelled), Is.True);
        }
    }
}
