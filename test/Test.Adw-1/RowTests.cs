// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using GISharp.Lib.Adw;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.Adw;

// the rows of preferences
public class RowTests
{
    [SetUp]
    public void SetUp() => AdwDisplay.InitOrIgnore();

    [Test]
    public void TestComboRow()
    {
        using var row = new ComboRow { Title = "Color" };
        Assert.That(row.Selected, Is.EqualTo(uint.MaxValue));
        using var model = new StringList(["Red", "Green"]);
        row.Model = model;
        Assert.That(row.Model, Is.SameAs(model));
        Assert.That(row.Selected, Is.Zero);
        var changes = new List<uint>();
        row.NotifySignal += (_, pspec) =>
        {
            if (pspec.Name == "selected")
            {
                changes.Add(row.Selected);
            }
        };
        row.Selected = 1;
        Assert.That(((StringObject)row.SelectedItem!).String, Is.EqualTo("Green"));
        Assert.That(changes, Is.EqualTo(new[] { 1u }));

        row.UseSubtitle = true;
        row.Expression = new PropertyExpression(typeof(StringObject).ToGType(), null, "string");
        row.EnableSearch = true;
        Assert.That((row.UseSubtitle, row.EnableSearch), Is.EqualTo((true, true)));
    }

    [Test]
    public void TestSpinRow()
    {
        using var row = new SpinRow(0, 10, 0.5) { Title = "Size", Digits = 1 };
        var changes = 0;
        row.NotifySignal += (_, pspec) => changes += pspec.Name == "value" ? 1 : 0;
        row.Value = 2.5;
        Assert.That((row.Value, row.Text), Is.EqualTo((2.5, "2.5")));
        Assert.That(changes, Is.EqualTo(1));
        row.Value = 11;
        Assert.That(row.Value, Is.EqualTo(10));
        row.SetRange(0, 5);
        Assert.That(row.Value, Is.EqualTo(5));
        Assert.That(row.Adjustment.StepIncrement, Is.EqualTo(0.5));
        // (typed: it is taken when the row loses the focus, or here)
        row.Text = "3";
        row.Update();
        Assert.That(row.Value, Is.EqualTo(3));
    }

    [Test]
    public void TestSwitchRow()
    {
        using var row = new SwitchRow { Title = "Dark" };
        var changes = 0;
        row.NotifySignal += (_, pspec) => changes += pspec.Name == "active" ? 1 : 0;
        row.Active = true;
        Assert.That(row.Active, Is.True);
        row.Active = false;
        Assert.That(row.Active, Is.False);
        Assert.That(changes, Is.EqualTo(2));
    }

    [Test]
    public void TestExpanderRow()
    {
        using var prefix = new Button();
        using var suffix = new Button();
        using var child = new ActionRow();
        using var row = new ExpanderRow
        {
            Title = "More",
            Subtitle = "options",
            ShowEnableSwitch = true,
        };
        row.AddPrefix(prefix);
        row.AddSuffix(suffix);
        row.AddRow(child);
        Assert.That(child.IsAncestor(row), Is.True);
        Assert.That((row.Title, row.Subtitle), Is.EqualTo(("More", "options")));
        row.EnableExpansion = true;
        row.Expanded = true;
        Assert.That(row.Expanded, Is.True);
        row.EnableExpansion = false;
        Assert.That(row.Expanded, Is.False);
        row.Remove(child);
        Assert.That(child.Parent, Is.Null);
    }

    [Test]
    public void TestBannerAndSpinner()
    {
        using var banner = new Banner("Offline")
        {
            ButtonLabel = "Retry",
            ButtonStyle = BannerButtonStyle.Suggested,
            UseMarkup = false,
        };
        var clicks = 0;
        banner.ButtonClickedSignal += _ => clicks++;
        banner.Revealed = true;
        Signal.Emit(banner, Signal.Lookup<Banner>("button-clicked"));
        Assert.That((banner.Title, banner.ButtonLabel), Is.EqualTo(("Offline", "Retry")));
        Assert.That(banner.ButtonStyle, Is.EqualTo(BannerButtonStyle.Suggested));
        Assert.That((banner.UseMarkup, banner.Revealed, clicks), Is.EqualTo((false, true, 1)));
        using var spinner = new Lib.Adw.Spinner();
        Assert.That(spinner.Parent, Is.Null);
    }
}
