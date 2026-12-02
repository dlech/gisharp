// SPDX-License-Identifier: LGPL-2.0-or-later
//
// The signal handlers of the UI definition (widget-factory.ui), by the names
// that it uses. Copyright (C) 2011 Canonical Ltd (the original C program)

using GISharp.Lib.Gdk;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;

namespace GISharp.Samples.WidgetFactory
{
    static partial class Program
    {
        static DelegateBuilderScope NewScope()
        {
            var scope = new DelegateBuilderScope();
            scope.Add("on_entry_icon_release", OnEntryIconRelease);
            scope.Add("on_scale_button_value_changed", OnScaleButtonValueChanged);
            scope.Add("on_record_button_toggled", OnRecordButtonToggled);
            scope.Add("on_page_combo_changed", OnPageComboChanged);
            scope.Add("on_range_from_changed", OnRangeFromChanged);
            scope.Add("on_range_to_changed", OnRangeToChanged);
            scope.Add("on_picture_drag_prepare", OnPictureDragPrepare);
            scope.Add("on_picture_drop", OnPictureDrop);
            scope.Add("tab_close_cb", TabClose);
            scope.Add("increase_icon_size", IncreaseIconSize);
            scope.Add("decrease_icon_size", DecreaseIconSize);
            scope.Add("osd_frame_pressed", OsdFramePressed);
            scope.Add("age_entry_changed", AgeEntryChanged);
            scope.Add("validate_more_details", ValidateMoreDetails);
            scope.Add("mode_switch_state_set", ModeSwitchStateSet);
            scope.Add("level_scale_value_changed", LevelScaleValueChanged);
            scope.Add("transition_speed_changed", TransitionSpeedChanged);
            scope.Add("reset_icon_size", ResetIconSize);
            return scope;
        }

        // TODO: not ported yet (see the functions of the same names in
        // widget-factory.c)

        // (the entry's icon was released)
        static void OnEntryIconRelease(Entry entry, EntryIconPosition iconPos) { }

        static void OnScaleButtonValueChanged(ScaleButton button, double value) { }

        static void OnRecordButtonToggled(ToggleButton button) { }

        static void OnPageComboChanged(ComboBox combo) { }

        static void OnRangeFromChanged(SpinButton from) { }

        static void OnRangeToChanged(SpinButton to) { }

        static ContentProvider? OnPictureDragPrepare(DragSource source, double x, double y) => null;

        static bool OnPictureDrop(DropTarget dest, object? value, double x, double y) => false;

        static void TabClose(Widget page) { }

        static void IncreaseIconSize(Widget iv) { }

        static void DecreaseIconSize(Widget iv) { }

        static bool OsdFramePressed(GestureClick gesture, int press, double x, double y) => false;

        static void AgeEntryChanged(Entry entry, ParamSpec pspec) { }

        static void ValidateMoreDetails(Entry entry, ParamSpec pspec, Entry details) { }

        static bool ModeSwitchStateSet(Switch sw, bool state) => false;

        static void LevelScaleValueChanged(Range range) { }

        static void TransitionSpeedChanged(Range range) { }

        static void ResetIconSize(Widget iv) { }
    }
}
