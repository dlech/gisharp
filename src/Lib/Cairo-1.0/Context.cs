// SPDX-License-Identifier: MIT

using System;
using System.Runtime.InteropServices;
using GISharp.Runtime;

namespace GISharp.Lib.Cairo
{
    // (written by hand: the GIR has none of cairo's functions; only what is
    // drawn with colors, paths and text, without patterns and surfaces)
    unsafe partial class Context
    {
        /// <inheritdoc/>
        protected override void Dispose(bool disposing)
        {
            // (no PopUnhandledException(): it calls nothing managed, and a
            // DrawingArea disposes it in a callback, where that would throw
            // the exception of another area in place of its own)
            if (handle != IntPtr.Zero)
            {
                BoxedFree(_GType, handle);
            }
            base.Dispose(disposing);
        }

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern double cairo_get_line_width(UnmanagedStruct* cr);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_set_line_width(UnmanagedStruct* cr, double value);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern LineCap cairo_get_line_cap(UnmanagedStruct* cr);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_set_line_cap(UnmanagedStruct* cr, LineCap value);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern LineJoin cairo_get_line_join(UnmanagedStruct* cr);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_set_line_join(UnmanagedStruct* cr, LineJoin value);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern double cairo_get_miter_limit(UnmanagedStruct* cr);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_set_miter_limit(UnmanagedStruct* cr, double value);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern Operator cairo_get_operator(UnmanagedStruct* cr);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_set_operator(UnmanagedStruct* cr, Operator value);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern FillRule cairo_get_fill_rule(UnmanagedStruct* cr);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_set_fill_rule(UnmanagedStruct* cr, FillRule value);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern Antialias cairo_get_antialias(UnmanagedStruct* cr);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_set_antialias(UnmanagedStruct* cr, Antialias value);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern double cairo_get_tolerance(UnmanagedStruct* cr);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_set_tolerance(UnmanagedStruct* cr, double value);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_save(UnmanagedStruct* cr);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_restore(UnmanagedStruct* cr);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_set_source_rgb(
            UnmanagedStruct* cr,
            double red,
            double green,
            double blue
        );

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_set_source_rgba(
            UnmanagedStruct* cr,
            double red,
            double green,
            double blue,
            double alpha
        );

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_paint(UnmanagedStruct* cr);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_paint_with_alpha(UnmanagedStruct* cr, double alpha);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_stroke(UnmanagedStruct* cr);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_stroke_preserve(UnmanagedStruct* cr);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_fill(UnmanagedStruct* cr);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_fill_preserve(UnmanagedStruct* cr);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_clip(UnmanagedStruct* cr);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_clip_preserve(UnmanagedStruct* cr);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_new_path(UnmanagedStruct* cr);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_new_sub_path(UnmanagedStruct* cr);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_close_path(UnmanagedStruct* cr);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_move_to(UnmanagedStruct* cr, double x, double y);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_line_to(UnmanagedStruct* cr, double x, double y);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_curve_to(
            UnmanagedStruct* cr,
            double x1,
            double y1,
            double x2,
            double y2,
            double x3,
            double y3
        );

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_rel_move_to(UnmanagedStruct* cr, double dx, double dy);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_rel_line_to(UnmanagedStruct* cr, double dx, double dy);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_rectangle(
            UnmanagedStruct* cr,
            double x,
            double y,
            double width,
            double height
        );

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_arc(
            UnmanagedStruct* cr,
            double xc,
            double yc,
            double radius,
            double angle1,
            double angle2
        );

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_arc_negative(
            UnmanagedStruct* cr,
            double xc,
            double yc,
            double radius,
            double angle1,
            double angle2
        );

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_translate(UnmanagedStruct* cr, double tx, double ty);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_scale(UnmanagedStruct* cr, double sx, double sy);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_rotate(UnmanagedStruct* cr, double angle);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_identity_matrix(UnmanagedStruct* cr);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_set_font_size(UnmanagedStruct* cr, double size);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_set_dash(
            UnmanagedStruct* cr,
            double* dashes,
            int numDashes,
            double offset
        );

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern Runtime.Boolean cairo_has_current_point(UnmanagedStruct* cr);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_get_current_point(UnmanagedStruct* cr, double* x, double* y);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_select_font_face(
            UnmanagedStruct* cr,
            byte* family,
            FontSlant slant,
            FontWeight weight
        );

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_show_text(UnmanagedStruct* cr, byte* utf8);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern void cairo_text_extents(
            UnmanagedStruct* cr,
            byte* utf8,
            TextExtents* extents
        );

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern Status cairo_status(UnmanagedStruct* cr);

        [DllImport("cairo", CallingConvention = CallingConvention.Cdecl)]
        static extern byte* cairo_status_to_string(Status status);

        UnmanagedStruct* Handle => (UnmanagedStruct*)UnsafeHandle;

        // (a context with an error stays in it, and draws nothing any more)
        void Check()
        {
            var status = cairo_status(Handle);
            GC.KeepAlive(this);
            if (status != Status.Success)
            {
                throw new InvalidOperationException(
                    Marshal.PtrToStringUTF8((IntPtr)cairo_status_to_string(status))
                );
            }
        }

        /// <summary>
        /// Gets and sets the width of a line, 2 at first.
        /// </summary>
        public double LineWidth
        {
            get
            {
                var ret = cairo_get_line_width(Handle);
                Check();
                return ret;
            }
            set
            {
                cairo_set_line_width(Handle, value);
                Check();
            }
        }

        /// <summary>
        /// Gets and sets how lines end.
        /// </summary>
        public LineCap LineCap
        {
            get
            {
                var ret = cairo_get_line_cap(Handle);
                Check();
                return ret;
            }
            set
            {
                cairo_set_line_cap(Handle, value);
                Check();
            }
        }

        /// <summary>
        /// Gets and sets how lines are joined.
        /// </summary>
        public LineJoin LineJoin
        {
            get
            {
                var ret = cairo_get_line_join(Handle);
                Check();
                return ret;
            }
            set
            {
                cairo_set_line_join(Handle, value);
                Check();
            }
        }

        /// <summary>
        /// Gets and sets how long the point of a <see cref="Cairo.LineJoin.Miter"/> can be.
        /// </summary>
        public double MiterLimit
        {
            get
            {
                var ret = cairo_get_miter_limit(Handle);
                Check();
                return ret;
            }
            set
            {
                cairo_set_miter_limit(Handle, value);
                Check();
            }
        }

        /// <summary>
        /// Gets and sets how the source is combined with what is drawn already.
        /// </summary>
        public Operator Operator
        {
            get
            {
                var ret = cairo_get_operator(Handle);
                Check();
                return ret;
            }
            set
            {
                cairo_set_operator(Handle, value);
                Check();
            }
        }

        /// <summary>
        /// Gets and sets which points are inside a path.
        /// </summary>
        public FillRule FillRule
        {
            get
            {
                var ret = cairo_get_fill_rule(Handle);
                Check();
                return ret;
            }
            set
            {
                cairo_set_fill_rule(Handle, value);
                Check();
            }
        }

        /// <summary>
        /// Gets and sets how edges are smoothed.
        /// </summary>
        public Antialias Antialias
        {
            get
            {
                var ret = cairo_get_antialias(Handle);
                Check();
                return ret;
            }
            set
            {
                cairo_set_antialias(Handle, value);
                Check();
            }
        }

        /// <summary>
        /// Gets and sets how far a curve can be from the lines that it is drawn as.
        /// </summary>
        public double Tolerance
        {
            get
            {
                var ret = cairo_get_tolerance(Handle);
                Check();
                return ret;
            }
            set
            {
                cairo_set_tolerance(Handle, value);
                Check();
            }
        }

        /// <summary>
        /// Saves the state (the source, the line width, the transformation,
        /// the clip …), to restore it by <see cref="Restore"/>.
        /// </summary>
        public void Save()
        {
            cairo_save(Handle);
            Check();
        }

        /// <summary>
        /// Restores the state that the last <see cref="Save"/> saved.
        /// </summary>
        public void Restore()
        {
            cairo_restore(Handle);
            Check();
        }

        /// <summary>
        /// Sets the source to an opaque color.
        /// </summary>
        /// <param name="red">
        /// the red part, from 0 to 1
        /// </param>
        /// <param name="green">
        /// the green part, from 0 to 1
        /// </param>
        /// <param name="blue">
        /// the blue part, from 0 to 1
        /// </param>
        public void SetSourceRgb(double red, double green, double blue)
        {
            cairo_set_source_rgb(Handle, red, green, blue);
            Check();
        }

        /// <summary>
        /// Sets the source to a color.
        /// </summary>
        /// <param name="red">
        /// the red part, from 0 to 1
        /// </param>
        /// <param name="green">
        /// the green part, from 0 to 1
        /// </param>
        /// <param name="blue">
        /// the blue part, from 0 to 1
        /// </param>
        /// <param name="alpha">
        /// the opacity, from 0 to 1
        /// </param>
        public void SetSourceRgba(double red, double green, double blue, double alpha)
        {
            cairo_set_source_rgba(Handle, red, green, blue, alpha);
            Check();
        }

        /// <summary>
        /// Paints the source everywhere within the clip.
        /// </summary>
        public void Paint()
        {
            cairo_paint(Handle);
            Check();
        }

        /// <summary>
        /// Paints the source everywhere within the clip, with an opacity.
        /// </summary>
        /// <param name="alpha">
        /// the opacity, from 0 to 1
        /// </param>
        public void PaintWithAlpha(double alpha)
        {
            cairo_paint_with_alpha(Handle, alpha);
            Check();
        }

        /// <summary>
        /// Draws the path as a line, and clears the path.
        /// </summary>
        public void Stroke()
        {
            cairo_stroke(Handle);
            Check();
        }

        /// <summary>
        /// Draws the path as a line, and keeps the path.
        /// </summary>
        public void StrokePreserve()
        {
            cairo_stroke_preserve(Handle);
            Check();
        }

        /// <summary>
        /// Fills the path, and clears it.
        /// </summary>
        public void Fill()
        {
            cairo_fill(Handle);
            Check();
        }

        /// <summary>
        /// Fills the path, and keeps it.
        /// </summary>
        public void FillPreserve()
        {
            cairo_fill_preserve(Handle);
            Check();
        }

        /// <summary>
        /// Restricts drawing to the inside of the path (and of the clip until
        /// now), and clears the path. <see cref="Save"/> and
        /// <see cref="Restore"/> undo it.
        /// </summary>
        public void Clip()
        {
            cairo_clip(Handle);
            Check();
        }

        /// <summary>
        /// Restricts drawing to the inside of the path (and of the clip until
        /// now), and keeps the path.
        /// </summary>
        public void ClipPreserve()
        {
            cairo_clip_preserve(Handle);
            Check();
        }

        /// <summary>
        /// Clears the path.
        /// </summary>
        public void NewPath()
        {
            cairo_new_path(Handle);
            Check();
        }

        /// <summary>
        /// Starts a new part of the path, without a current point, e.g.
        /// before an arc that isn't connected to the path.
        /// </summary>
        public void NewSubPath()
        {
            cairo_new_sub_path(Handle);
            Check();
        }

        /// <summary>
        /// Adds a line to the start of the current part of the path.
        /// </summary>
        public void ClosePath()
        {
            cairo_close_path(Handle);
            Check();
        }

        /// <summary>
        /// Starts a new part of the path at a point.
        /// </summary>
        /// <param name="x">
        /// the horizontal position
        /// </param>
        /// <param name="y">
        /// the vertical position
        /// </param>
        public void MoveTo(double x, double y)
        {
            cairo_move_to(Handle, x, y);
            Check();
        }

        /// <summary>
        /// Adds a line from the current point.
        /// </summary>
        /// <param name="x">
        /// the horizontal position
        /// </param>
        /// <param name="y">
        /// the vertical position
        /// </param>
        public void LineTo(double x, double y)
        {
            cairo_line_to(Handle, x, y);
            Check();
        }

        /// <summary>
        /// Adds a cubic Bézier curve from the current point.
        /// </summary>
        /// <param name="x1">
        /// the horizontal position of the first control point
        /// </param>
        /// <param name="y1">
        /// the vertical position of the first control point
        /// </param>
        /// <param name="x2">
        /// the horizontal position of the second control point
        /// </param>
        /// <param name="y2">
        /// the vertical position of the second control point
        /// </param>
        /// <param name="x3">
        /// the horizontal position of the end
        /// </param>
        /// <param name="y3">
        /// the vertical position of the end
        /// </param>
        public void CurveTo(double x1, double y1, double x2, double y2, double x3, double y3)
        {
            cairo_curve_to(Handle, x1, y1, x2, y2, x3, y3);
            Check();
        }

        /// <summary>
        /// Starts a new part of the path at a distance from the current
        /// point.
        /// </summary>
        /// <param name="dx">
        /// the horizontal distance from the current point
        /// </param>
        /// <param name="dy">
        /// the vertical distance from the current point
        /// </param>
        public void RelMoveTo(double dx, double dy)
        {
            cairo_rel_move_to(Handle, dx, dy);
            Check();
        }

        /// <summary>
        /// Adds a line from the current point.
        /// </summary>
        /// <param name="dx">
        /// the horizontal distance from the current point
        /// </param>
        /// <param name="dy">
        /// the vertical distance from the current point
        /// </param>
        public void RelLineTo(double dx, double dy)
        {
            cairo_rel_line_to(Handle, dx, dy);
            Check();
        }

        /// <summary>
        /// Adds a rectangle to the path.
        /// </summary>
        /// <param name="x">
        /// the left side
        /// </param>
        /// <param name="y">
        /// the top
        /// </param>
        /// <param name="width">
        /// the width
        /// </param>
        /// <param name="height">
        /// the height
        /// </param>
        public void Rectangle(double x, double y, double width, double height)
        {
            cairo_rectangle(Handle, x, y, width, height);
            Check();
        }

        /// <summary>
        /// Adds a part of a circle, clockwise, with a line to it from the
        /// current point if there is one.
        /// </summary>
        /// <param name="xc">
        /// the horizontal position of the center
        /// </param>
        /// <param name="yc">
        /// the vertical position of the center
        /// </param>
        /// <param name="radius">
        /// the radius
        /// </param>
        /// <param name="angle1">
        /// the angle to start at, in radians, clockwise from the right
        /// </param>
        /// <param name="angle2">
        /// the angle to end at, in radians
        /// </param>
        public void Arc(double xc, double yc, double radius, double angle1, double angle2)
        {
            cairo_arc(Handle, xc, yc, radius, angle1, angle2);
            Check();
        }

        /// <summary>
        /// Adds a part of a circle, counterclockwise, with a line to it from
        /// the current point if there is one.
        /// </summary>
        /// <param name="xc">
        /// the horizontal position of the center
        /// </param>
        /// <param name="yc">
        /// the vertical position of the center
        /// </param>
        /// <param name="radius">
        /// the radius
        /// </param>
        /// <param name="angle1">
        /// the angle to start at, in radians, clockwise from the right
        /// </param>
        /// <param name="angle2">
        /// the angle to end at, in radians
        /// </param>
        public void ArcNegative(double xc, double yc, double radius, double angle1, double angle2)
        {
            cairo_arc_negative(Handle, xc, yc, radius, angle1, angle2);
            Check();
        }

        /// <summary>
        /// Moves the origin of what is drawn next.
        /// </summary>
        /// <param name="tx">
        /// the horizontal distance
        /// </param>
        /// <param name="ty">
        /// the vertical distance
        /// </param>
        public void Translate(double tx, double ty)
        {
            cairo_translate(Handle, tx, ty);
            Check();
        }

        /// <summary>
        /// Scales what is drawn next.
        /// </summary>
        /// <param name="sx">
        /// the horizontal factor
        /// </param>
        /// <param name="sy">
        /// the vertical factor
        /// </param>
        public void Scale(double sx, double sy)
        {
            cairo_scale(Handle, sx, sy);
            Check();
        }

        /// <summary>
        /// Rotates what is drawn next around the origin.
        /// </summary>
        /// <param name="angle">
        /// the angle in radians, clockwise
        /// </param>
        public void Rotate(double angle)
        {
            cairo_rotate(Handle, angle);
            Check();
        }

        /// <summary>
        /// Undoes all scaling, rotating and moving.
        /// </summary>
        public void IdentityMatrix()
        {
            cairo_identity_matrix(Handle);
            Check();
        }

        /// <summary>
        /// Sets the size of the text of <see cref="ShowText"/>.
        /// </summary>
        /// <param name="size">
        /// the size, 10 at first
        /// </param>
        public void SetFontSize(double size)
        {
            cairo_set_font_size(Handle, size);
            Check();
        }

        /// <summary>
        /// Draws lines with dashes.
        /// </summary>
        /// <param name="dashes">
        /// the lengths of the dashes and of the gaps between them, in turn; none
        /// for a solid line
        /// </param>
        /// <param name="offset">
        /// where in the dashes a line starts
        /// </param>
        public void SetDash(ReadOnlySpan<double> dashes, double offset = 0)
        {
            fixed (double* dashes_ = dashes)
            {
                cairo_set_dash(Handle, dashes_, dashes.Length, offset);
            }
            Check();
        }

        /// <summary>
        /// Gets the point that the path is at.
        /// </summary>
        /// <param name="x">
        /// the horizontal position
        /// </param>
        /// <param name="y">
        /// the vertical position
        /// </param>
        /// <returns>
        /// <c>false</c> if there is none, e.g. as the path is empty
        /// </returns>
        public bool TryGetCurrentPoint(out double x, out double y)
        {
            var ret = cairo_has_current_point(Handle).IsTrue();
            fixed (
                double* x_ = &x,
                    y_ = &y
            )
            {
                cairo_get_current_point(Handle, x_, y_);
            }
            Check();
            return ret;
        }

        /// <summary>
        /// Selects the font of the text of <see cref="ShowText"/>.
        /// </summary>
        /// <param name="family">
        /// the name of the font family, e.g. <c>sans-serif</c>
        /// </param>
        /// <param name="slant">
        /// whether the text is slanted
        /// </param>
        /// <param name="weight">
        /// whether the text is bold
        /// </param>
        public void SelectFontFace(
            string family,
            FontSlant slant = FontSlant.Normal,
            FontWeight weight = FontWeight.Normal
        )
        {
            ArgumentNullException.ThrowIfNull(family);
            using var family_ = new Utf8(family);
            cairo_select_font_face(Handle, (byte*)family_.UnsafeHandle, slant, weight);
            Check();
        }

        /// <summary>
        /// Draws text, with its left end and its baseline at the current point.
        /// </summary>
        /// <remarks>
        /// Without layout: line breaks and scripts that need shaping aren't
        /// supported.
        /// </remarks>
        /// <param name="text">
        /// the text
        /// </param>
        public void ShowText(string text)
        {
            ArgumentNullException.ThrowIfNull(text);
            using var text_ = new Utf8(text);
            cairo_show_text(Handle, (byte*)text_.UnsafeHandle);
            Check();
        }

        /// <summary>
        /// Gets the size of text that <see cref="ShowText"/> would draw.
        /// </summary>
        /// <param name="text">
        /// the text
        /// </param>
        /// <returns>
        /// the size
        /// </returns>
        public TextExtents GetTextExtents(string text)
        {
            ArgumentNullException.ThrowIfNull(text);
            using var text_ = new Utf8(text);
            TextExtents extents;
            cairo_text_extents(Handle, (byte*)text_.UnsafeHandle, &extents);
            Check();
            return extents;
        }
    }
}
