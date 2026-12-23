// SPDX-License-Identifier: MIT

namespace GISharp.Lib.Gtk
{
    partial class DrawingArea
    {
        /// <summary>
        /// Sets the function that draws the contents, which is called whenever
        /// they have to be drawn (see <see cref="Widget.QueueDraw"/>).
        /// </summary>
        /// <param name="drawFunc">
        /// the function, or <c>null</c> to draw nothing; its context is
        /// disposed when it returns
        /// </param>
        public void SetDrawFunc(DrawingAreaDrawFunc? drawFunc) =>
            SetDrawFuncCore(
                drawFunc is null
                    ? null
                    : (drawingArea, cr, width, height) =>
                    {
                        // (not when it is collected: the renderer uses what was
                        // drawn, in other threads)
                        using (cr)
                        {
                            drawFunc(drawingArea, cr, width, height);
                        }
                    }
            );
    }
}
