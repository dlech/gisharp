// SPDX-License-Identifier: LGPL-2.0-or-later
//
// GTestPermission of widget-factory.c: a permission that is acquired and
// released at once, always.
// Copyright (C) 2011 Canonical Ltd (the original C program)

using System;
using System.ComponentModel;
using GISharp.Lib.Gio;
using GISharp.Runtime;
using GioTask = GISharp.Lib.Gio.Task;
using IAsyncResult = GISharp.Lib.Gio.IAsyncResult;

namespace GISharp.Samples.WidgetFactory
{
    [GType("GISharpSamplesWidgetFactoryTestPermission")]
    sealed partial class TestPermission : Permission
    {
        // (as g_test_permission_init(): for every TestPermission, also one
        // that GtkBuilder or g_object_new() makes)
        protected override void DoConstructed()
        {
            base.DoConstructed();
            UpdateAllowed(true);
        }

        void UpdateAllowed(bool allowed) => ImplUpdate(allowed, true, true);

        protected override void DoAcquire(Cancellable? cancellable = null) => UpdateAllowed(true);

        protected override void DoAcquireAsync(
            AsyncReadyCallback? callback,
            Cancellable? cancellable = null
        ) => Complete(true, callback);

        protected override void DoAcquireFinish(IAsyncResult result) =>
            ((GioTask)result).PropagateBoolean();

        protected override void DoRelease(Cancellable? cancellable = null) => UpdateAllowed(false);

        protected override void DoReleaseAsync(
            AsyncReadyCallback? callback,
            Cancellable? cancellable = null
        ) => Complete(false, callback);

        protected override void DoReleaseFinish(IAsyncResult result) =>
            ((GioTask)result).PropagateBoolean();

        void Complete(bool allowed, AsyncReadyCallback? callback)
        {
            using var task = new GioTask(this, callback);
            UpdateAllowed(allowed);
            task.ReturnBoolean(true);
        }
    }
}
