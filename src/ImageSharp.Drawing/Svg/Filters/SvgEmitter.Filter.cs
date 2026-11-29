// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

using System.Numerics;
using SixLabors.ImageSharp.Drawing.Processing;

namespace SixLabors.ImageSharp.Drawing.Svg;

/// <content>
/// Filter nodes.
/// </content>
internal static partial class SvgEmitter
{
    /// <summary>
    /// Computes where the filter of a filter node runs for a draw: the transform from its user space to device space and
    /// the device rectangle that can show its result. <see cref="EmitState.DrawFilter"/> and the prefetch of
    /// <see cref="SvgFilterPrefetch"/> both use it, so both run the filter with the same arguments.
    /// </summary>
    /// <remarks>
    /// A projective caller transform cannot be split into a scale along the user axes, so the filter then runs in the
    /// space before the caller transform, scaled uniformly by the largest scale of the linear part of the caller
    /// transform, and the result draws through the caller transform like any other content.
    /// </remarks>
    /// <param name="caller">The caller transform of the draw.</param>
    /// <param name="canvasBounds">The bounds of the canvas.</param>
    /// <param name="nodeToViewport">The transform of the node times the viewport transform of the draw.</param>
    /// <param name="destination">The destination rectangle of the render, which clips the document.</param>
    /// <param name="projective">Receives whether the caller transform is projective.</param>
    /// <param name="callerAffine">Receives the affine part of the caller transform that the filter runs under.</param>
    /// <param name="userToDevice">Receives the transform from the user space of the node to the space of the filter result.</param>
    /// <returns>The device rectangle that can show the result; it can be empty.</returns>
    internal static RectangleF GetFilterPlacement(
        in Matrix4x4 caller,
        Rectangle canvasBounds,
        Matrix3x2 nodeToViewport,
        RectangleF destination,
        out bool projective,
        out Matrix3x2 callerAffine,
        out Matrix3x2 userToDevice)
    {
        projective = caller.M14 != 0F || caller.M24 != 0F || caller.M44 != 1F;
        RectangleF visible;
        if (projective)
        {
            float scale = GetMaxScale(caller);
            scale = scale > 0F && float.IsFinite(scale) ? scale : 1F;
            callerAffine = Matrix3x2.CreateScale(scale);

            // The canvas bounds do not map back through a projective transform as a rectangle in general, so only the
            // clip of the document bounds what can show.
            visible = EmitState.TransformRectangle(destination, callerAffine);
        }
        else
        {
            callerAffine = new Matrix3x2(caller.M11, caller.M12, caller.M21, caller.M22, caller.M41, caller.M42);

            // Only the part of the result inside the canvas and inside the clip of the document can show.
            visible = RectangleF.Intersect(canvasBounds, EmitState.TransformRectangle(destination, callerAffine));
        }

        userToDevice = nodeToViewport * callerAffine;
        return visible;
    }

    /// <content>
    /// The per-render state for filter nodes.
    /// </content>
    private ref partial struct EmitState
    {
        /// <summary>
        /// Draws a filter node: runs the filter for the device transform of this render and draws the result as an image.
        /// </summary>
        /// <remarks>
        /// The result is a texture in filter space. It draws as a rectangle filled with a texture brush under the
        /// transform from texels to device space, which is an integer translation when the element is only scaled and
        /// translated, so the texels land on device pixels unchanged. The node opacity multiplies the brush: the result is
        /// one image, so this equals a group opacity. Inside a layer the result composites source-over; outside every
        /// layer it uses the caller's graphics options, as a draw node does.
        /// <para>
        /// A projective caller transform cannot be split into a scale along the user axes, so the filter then runs in the
        /// space before the caller transform, scaled uniformly by the largest scale of the linear part of the caller
        /// transform, and the result draws through the caller transform like any other content. Where the perspective
        /// enlarges the result more than that scale, it is resampled.
        /// </para>
        /// <para>
        /// When the draw computed the result of this node ahead of the walk (<see cref="SvgFilterPrefetch"/>), the node
        /// takes that result, which the same filter run with the same arguments gave.
        /// </para>
        /// </remarks>
        /// <param name="node">The filter node.</param>
        /// <param name="nodeIndex">The index of the node in the nodes of the document.</param>
        /// <param name="filter">The filter data of the node.</param>
        /// <param name="destination">The destination rectangle of the render, which clips the document.</param>
        /// <param name="prefetch">The results computed ahead of the walk, or <see langword="null"/>.</param>
        public void DrawFilter(in SvgRenderNode node, int nodeIndex, SvgFilterNode filter, RectangleF destination, SvgFilterPrefetch? prefetch)
        {
            Matrix4x4 caller = this.CallerTransform;
            RectangleF visible = GetFilterPlacement(
                in caller,
                this.canvas.Bounds,
                this.transforms[node.TransformIndex] * this.viewport,
                destination,
                out bool projective,
                out Matrix3x2 callerAffine,
                out Matrix3x2 userToDevice);

            if (!(visible.Width > 0F) || !(visible.Height > 0F))
            {
                return;
            }

            SvgTexture? texture;
            Matrix3x2 textureToDevice;
            if (prefetch is null || !prefetch.TryTake(nodeIndex, out bool rendered, out texture, out textureToDevice))
            {
                rendered = SvgFilterEngine.TryRender(
                    filter,
                    userToDevice,
                    visible,
                    filter.MaxPixels,
                    this.canvas.GetConfiguration(),
                    out texture,
                    out textureToDevice);
            }

            if (!rendered)
            {
                return;
            }

            // The texture holds a pooled buffer that the brush samples when the canvas renders its commands, which can be
            // after this draw returns or, through a retained scene, after the canvas is gone. The canvas takes it and
            // disposes it at the right time. A canvas that cannot (a canvas implementation of another library) gets a
            // managed copy, which the garbage collector frees with the last command that refers to it.
            if (!this.canvas.TryTakeOwnership(texture!))
            {
                SvgTexture pooled = texture!;
                texture = pooled.ToManaged();
                pooled.Dispose();
            }

            // For a projective caller transform, textureToDevice ends in the scaled space before the caller transform.
            Matrix4x4 textureTransform = projective
                ? new Matrix4x4(textureToDevice * Matrix3x2.CreateScale(1F / callerAffine.M11)) * caller
                : new Matrix4x4(textureToDevice);

            GraphicsOptions graphics = this.LayerDepth > 0 ? this.innerGraphics : this.outerGraphics;
            this.canvas.RestoreTo(this.ScopeBase);
            _ = this.canvas.Save(new DrawingOptions(graphics, IntersectionRule.NonZero, textureTransform, this.textContrast));
            this.CurrentKey = -1;

            SvgTextureBrush brush = new(texture!, Matrix3x2.Identity, WrapMode.Clamp, false, node.Opacity);
            this.canvas.Fill(brush, new RectanglePolygon(0F, 0F, texture!.Width, texture.Height));
        }

        /// <summary>
        /// Returns the axis-aligned bounding box of a transformed rectangle.
        /// </summary>
        /// <param name="rectangle">The rectangle.</param>
        /// <param name="transform">The transform.</param>
        /// <returns>The bounding box.</returns>
        internal static RectangleF TransformRectangle(RectangleF rectangle, Matrix3x2 transform)
        {
            if (transform.IsIdentity)
            {
                return rectangle;
            }

            Vector2 a = Vector2.Transform(new Vector2(rectangle.Left, rectangle.Top), transform);
            Vector2 b = Vector2.Transform(new Vector2(rectangle.Right, rectangle.Top), transform);
            Vector2 c = Vector2.Transform(new Vector2(rectangle.Left, rectangle.Bottom), transform);
            Vector2 d = Vector2.Transform(new Vector2(rectangle.Right, rectangle.Bottom), transform);
            Vector2 min = Vector2.Min(Vector2.Min(a, b), Vector2.Min(c, d));
            Vector2 max = Vector2.Max(Vector2.Max(a, b), Vector2.Max(c, d));
            return RectangleF.FromLTRB(min.X, min.Y, max.X, max.Y);
        }
    }
}
