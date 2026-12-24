// SPDX-License-Identifier: MIT

using System;
using System.Runtime.InteropServices;
using GISharp.Runtime;

namespace GISharp.Lib.GObject
{
    /// <summary>
    /// A GValue that managed code owns, e.g. a value that has no other managed
    /// representation (a boxed type without a managed type, a generic
    /// container, as a GPtrArray, or a custom fundamental type), which
    /// <see cref="Value.Get()"/> returns as one, or a
    /// copy of a <see cref="Value"/> that is only lent for the length of a
    /// call (e.g. to a callback).
    /// </summary>
    /// <remarks>
    /// Disposing is optional: the finalizer frees the value too (after GTK is
    /// initialized, on the default main context, like <see cref="Opaque"/>
    /// wrappers, since the value may hold a GTK object). It can be
    /// set to a <see cref="Value"/> of a compatible type with
    /// <see cref="Value.Set(object?)"/>, e.g. to pass it on.
    /// </remarks>
    public sealed unsafe class OwnedValue : IDisposable
    {
        Value* handle;

        /// <summary>
        /// Creates a copy of <paramref name="value"/>.
        /// </summary>
        /// <exception cref="ArgumentException">
        /// The value is not initialized.
        /// </exception>
        public OwnedValue(in Value value)
        {
            if (value.ValueGType == GType.Invalid)
            {
                throw new ArgumentException("The value is not initialized.", nameof(value));
            }
            var handle = (Value*)NativeMemory.AllocZeroed((nuint)sizeof(Value));
            try
            {
                *handle = new Value(value.ValueGType);
                value.Copy(ref *handle);
            }
            catch
            {
                Free(handle);
                throw;
            }
            this.handle = handle;
        }

        /// <summary>
        /// Creates a value of type <paramref name="type"/> set to
        /// <paramref name="value"/> (see <see cref="Value.Set(object?)"/>).
        /// </summary>
        public OwnedValue(GType type, object? value)
        {
            var handle = (Value*)NativeMemory.AllocZeroed((nuint)sizeof(Value));
            try
            {
                *handle = new Value(type);
                handle->Set(value);
            }
            catch
            {
                Free(handle);
                throw;
            }
            this.handle = handle;
        }

        Value* Handle =>
            handle is null ? throw new ObjectDisposedException(nameof(OwnedValue)) : handle;

        // (disposed)
        internal bool IsDisposed => handle is null;

        /// <summary>
        /// The GType of the value.
        /// </summary>
        public GType ValueGType
        {
            get
            {
                var ret = Handle->ValueGType;
                GC.KeepAlive(this);
                return ret;
            }
        }

        /// <summary>
        /// Gets the value (see <see cref="Value.Get()"/>), e.g. another
        /// <see cref="OwnedValue"/> for a type that has no other managed
        /// representation.
        /// </summary>
        public object? Get()
        {
            var ret = Handle->Get();
            GC.KeepAlive(this);
            return ret;
        }

        /// <summary>
        /// Gets the value as <paramref name="type"/> (see
        /// <see cref="Value.Get(Type)"/>), e.g. a GPtrArray as a
        /// <see cref="GISharp.Lib.GLib.PtrArray{T}"/>.
        /// </summary>
        public object? Get(Type type)
        {
            var ret = Handle->Get(type);
            GC.KeepAlive(this);
            return ret;
        }

        /// <summary>
        /// Gets the value converted to <typeparamref name="T"/> (see
        /// <see cref="Value.Get{T}()"/>).
        /// </summary>
        public T Get<T>()
        {
            var ret = Handle->Get<T>();
            GC.KeepAlive(this);
            return ret;
        }

        /// <summary>
        /// Copies the value into <paramref name="dest"/>, which must already
        /// be of a compatible GType (see <see cref="Value.TypeCompatible"/>).
        /// </summary>
        /// <exception cref="ArgumentException">
        /// <paramref name="dest"/> is not of a compatible GType.
        /// </exception>
        public void CopyTo(ref Value dest)
        {
            Handle->Copy(ref dest);
            GC.KeepAlive(this);
        }

        /// <summary>
        /// Gets a string that says the GType of the value, e.g.
        /// <c>OwnedValue(PangoAttrList)</c>.
        /// </summary>
        public override string ToString() =>
            handle is null
                ? $"{nameof(OwnedValue)}(disposed)"
                : $"{nameof(OwnedValue)}({ValueGType.Name})";

        static void Free(Value* handle)
        {
            if (handle->ValueGType != GType.Invalid)
            {
                handle->Unset();
            }
            NativeMemory.Free(handle);
        }

        /// <summary>
        /// Frees the value.
        /// </summary>
        public void Dispose()
        {
            if (handle is not null)
            {
                Free(handle);
                handle = null;
            }
            GC.SuppressFinalize(this);
        }

        /// <summary>
        /// Frees the value.
        /// </summary>
        ~OwnedValue()
        {
            if (handle is not null)
            {
                var value = (IntPtr)handle;
                handle = null;
                // (it may hold e.g. the last reference to a GTK object)
                if (!MainContextFinalizer.TryDefer(() => Free((Value*)value)))
                {
                    Free((Value*)value);
                }
            }
        }
    }
}
