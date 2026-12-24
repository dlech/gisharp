// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using GISharp.Lib.Adw;
using GISharp.Lib.Gio;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using NUnit.Framework;
using AlertDialog = GISharp.Lib.Adw.AlertDialog;
using BindingFlags = System.Reflection.BindingFlags;
using Dialog = GISharp.Lib.Adw.Dialog;
using MainContext = GISharp.Lib.GLib.MainContext;
using Window = GISharp.Lib.Adw.Window;

namespace GISharp.Test.Adw;

// the window, its dialogs and breakpoints
public class DialogTests
{
    [SetUp]
    public void SetUp() => AdwDisplay.InitOrIgnore();

    static void Iterate(int ms = 50)
    {
        var end = Environment.TickCount64 + ms;
        while (Environment.TickCount64 < end)
        {
            MainContext.Default.Iteration(false);
        }
    }

    static Window ShowWindow()
    {
        var window = new Window
        {
            Content = new Label("x"),
            DefaultWidth = 600,
            DefaultHeight = 400,
        };
        window.Present();
        Iterate();
        return window;
    }

    [Test]
    public void TestDialog()
    {
        using var window = ShowWindow();
        using var child = new Button { Label = "x" };
        using var dialog = new Dialog
        {
            Title = "Edit",
            Child = child,
            ContentWidth = 300,
            DefaultWidget = child,
            PresentationMode = DialogPresentationMode.Floating,
        };
        var closed = 0;
        dialog.ClosedSignal += x =>
        {
            Assert.That(x, Is.SameAs(dialog));
            closed++;
        };
        dialog.Present(window);
        Iterate();
        Assert.That(window.VisibleDialog, Is.SameAs(dialog));
        Assert.That(window.Dialogs.NItems, Is.EqualTo(1));
        Assert.That((dialog.Title, dialog.ContentWidth), Is.EqualTo(("Edit", 300)));
        Assert.That(dialog.Child, Is.SameAs(child));
        Assert.That(dialog.CurrentBreakpoint, Is.Null);

        // (asks, but stays)
        var attempts = 0;
        dialog.CloseAttemptSignal += _ => attempts++;
        dialog.CanClose = false;
        Assert.That(dialog.Close(), Is.False);
        Assert.That((attempts, closed), Is.EqualTo((1, 0)));
        dialog.ForceClose();
        Iterate(500);
        Assert.That(closed, Is.EqualTo(1));
        Assert.That(window.VisibleDialog, Is.Null);
        window.Destroy();
    }

    [TestCase("delete")]
    [TestCase("cancel")]
    public void TestAlertDialog(string response)
    {
        using var window = ShowWindow();
        using var dialog = new AlertDialog("Delete?", "This can't be undone.")
        {
            CloseResponse = "cancel",
            DefaultResponse = "delete",
        };
        dialog.AddResponse("cancel", "Cancel");
        dialog.AddResponse("delete", "Delete");
        dialog.SetResponseAppearance("delete", ResponseAppearance.Destructive);
        Assert.That(
            (dialog.Heading, dialog.Body),
            Is.EqualTo(("Delete?", "This can't be undone."))
        );
        Assert.That(dialog.GetResponseLabel("delete"), Is.EqualTo("Delete"));
        Assert.That(
            dialog.GetResponseAppearance("delete"),
            Is.EqualTo(ResponseAppearance.Destructive)
        );
        Assert.That(dialog.HasResponse("x"), Is.False);
        var responses = new List<string>();
        dialog.ResponseSignal += (_, x) => responses.Add(x);
        var task = dialog.ChooseAsync(window);
        Iterate();
        if (response == "cancel")
        {
            dialog.Close();
        }
        else
        {
            Signal.Emit(
                TestTree.In(dialog).OfType<Button>().Single(x => x.Label == "Delete"),
                Signal.Lookup<Button>("clicked")
            );
        }
        Iterate(500);
        Assert.That(responses, Is.EqualTo(new[] { response }));
        Assert.That(task.IsCompleted, Is.True);
        Assert.That(task.Result, Is.EqualTo(response));
        window.Destroy();
    }

    [Test]
    public void TestBreakpointCondition()
    {
        static BreakpointCondition Narrow() =>
            new(BreakpointConditionLengthType.MaxWidth, 400, LengthUnit.Px);
        static BreakpointCondition Wide() => new(BreakpointConditionRatioType.MinAspectRatio, 4, 3);
        using var narrow = Narrow();
        Assert.That(narrow.ToString(), Is.EqualTo("max-width: 400px"));
        using var both = BreakpointCondition.And(narrow, Wide());
        using var either = BreakpointCondition.Or(Narrow(), Wide());
        Assert.That(both.ToString(), Does.Contain(" and "));
        Assert.That(either.ToString(), Does.Contain(" or "));
        // (it belongs to the other one now)
        Assert.Throws<ObjectDisposedException>(() => narrow.ToString());
        using var parsed = BreakpointCondition.Parse("max-width: 400px")!;
        Assert.That(parsed.ToString(), Is.EqualTo("max-width: 400px"));
        GISharp.Test.Setup.ExpectLog(
            "Unable to parse",
            () => Assert.That(BreakpointCondition.Parse("wide"), Is.Null)
        );
    }

    [Test]
    public void TestBreakpoint()
    {
        using var window = new Window
        {
            DefaultWidth = 300,
            DefaultHeight = 300,
            WidthRequest = 100,
            HeightRequest = 100,
        };
        using var label = new Label("wide");
        window.Content = label;
        using var breakpoint = new Breakpoint(BreakpointCondition.Parse("max-width: 400px")!);
        breakpoint.AddSetter(label, "label", "narrow");
        var applied = 0;
        breakpoint.ApplySignal += _ => applied++;
        Assert.Throws<ArgumentException>(() => breakpoint.AddSetter(label, "x", 1));
        window.AddBreakpoint(breakpoint);
        window.Present();
        Iterate(200);
        Assert.That(window.CurrentBreakpoint, Is.SameAs(breakpoint));
        Assert.That((label.Text, applied), Is.EqualTo(("narrow", 1)));
        window.Destroy();
    }

    // setting them ends the program
    [TestCase(typeof(Window), "Child", "Use Content.")]
    [TestCase(typeof(Lib.Adw.ApplicationWindow), "Child", "Use Content.")]
    [TestCase(typeof(Window), "Titlebar", "Use Content with")]
    [TestCase(typeof(Lib.Adw.ApplicationWindow), "Titlebar", "Use Content with")]
    public void TestChildIsAnErrorToUse(Type type, string name, string message)
    {
        const BindingFlags own =
            BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        foreach (var owner in new[] { type, type.GetNestedType("ConstructProperties")! })
        {
            var attribute = owner.GetProperty(name, own)!.GetCustomAttribute<ObsoleteAttribute>()!;
            Assert.That(attribute.IsError, Is.True);
            Assert.That(attribute.Message, Does.StartWith(message));
        }
    }
}

static class TestTree
{
    public static IEnumerable<Widget> In(Widget widget)
    {
        for (var child = widget.FirstChild; child is not null; child = child.NextSibling)
        {
            yield return child;
            foreach (var descendant in In(child))
            {
                yield return descendant;
            }
        }
    }
}
