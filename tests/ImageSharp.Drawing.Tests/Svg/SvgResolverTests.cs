// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

using System.Globalization;
using System.Numerics;
using System.Text;
using SixLabors.Fonts;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.Drawing.Svg;
using SixLabors.ImageSharp.PixelFormats;

namespace SixLabors.ImageSharp.Drawing.Tests.Svg;

/// <summary>
/// Tests the shared resolve helpers that the phase 2 compositing and paint features build on: the object bounding box
/// (SVG 2, "Bounding boxes"), the computed style of the phase 2 properties (CSS Cascade Level 4 and the property
/// definitions), and the entry point for referenced content.
/// </summary>
public class SvgResolverTests
{
    private const string SvgOpen = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"200\" height=\"200\">";

    [Theory]
    [InlineData("<rect id=\"e\" x=\"10\" y=\"20\" width=\"30\" height=\"40\" stroke=\"black\" stroke-width=\"10\"/>", 10F, 20F, 30F, 40F)]
    [InlineData("<circle id=\"e\" cx=\"50\" cy=\"60\" r=\"10\"/>", 40F, 50F, 20F, 20F)]
    [InlineData("<ellipse id=\"e\" cx=\"50\" cy=\"60\" rx=\"10\" ry=\"5\"/>", 40F, 55F, 20F, 10F)]
    [InlineData("<path id=\"e\" d=\"M 10 10 L 30 10 L 30 50 Z\"/>", 10F, 10F, 20F, 40F)]
    [InlineData("<polygon id=\"e\" points=\"0 0 10 5 4 20\"/>", 0F, 0F, 10F, 20F)]
    [InlineData("<rect id=\"e\" x=\"10%\" width=\"50%\" height=\"1em\" font-size=\"8\"/>", 20F, 0F, 100F, 8F)]
    [InlineData("<line id=\"e\" x1=\"10\" y1=\"20\" x2=\"50\" y2=\"20\"/>", 10F, 20F, 40F, 0F)]
    public void ObjectBoundingBox_OfAShapeIsItsFillGeometry(string content, float x, float y, float width, float height)
        => AssertBox(content, "e", new RectangleF(x, y, width, height));

    [Fact]
    public void ObjectBoundingBox_OfAGroupIsTheUnionOfItsTransformedChildren()
        => AssertBox(
            "<g id=\"e\" transform=\"translate(1000)\">"
            + "<rect width=\"10\" height=\"10\" transform=\"translate(20 30)\"/>"
            + "<g transform=\"scale(2)\"><circle cx=\"50\" cy=\"50\" r=\"5\"/></g>"
            + "<rect width=\"10\" height=\"10\" transform=\"rotate(45)\"/>"
            + "</g>",
            "e",

            // The rotated square maps to the box of its rotated corners, as browsers compute it: x from -7.07 to 7.07.
            RectangleF.FromLTRB(-7.0710678F, 0F, 110F, 110F));

    // SVG 2: display: none removes an element from the box; visibility and opacity do not.
    [Fact]
    public void ObjectBoundingBox_SkipsDisplayNoneButKeepsHiddenChildren()
        => AssertBox(
            "<g id=\"e\">"
            + "<rect x=\"500\" width=\"10\" height=\"10\" display=\"none\"/>"
            + "<rect x=\"10\" width=\"10\" height=\"10\" visibility=\"hidden\"/>"
            + "<rect x=\"30\" width=\"10\" height=\"10\" opacity=\"0\"/>"
            + "<linearGradient><stop/></linearGradient>"
            + "<rect x=\"-100\" width=\"0\" height=\"10\"/>"
            + "</g>",
            "e",
            new RectangleF(10F, 0F, 30F, 10F));

    [Theory]
    [InlineData("<g id=\"e\"/>")]
    [InlineData("<g id=\"e\"><defs><rect width=\"10\" height=\"10\"/></defs></g>")]
    [InlineData("<g id=\"e\"><g display=\"none\"><rect width=\"10\" height=\"10\"/></g></g>")]
    [InlineData("<rect id=\"e\" width=\"0\" height=\"10\"/>")]
    [InlineData("<use id=\"e\" href=\"#missing\"/>")]
    [InlineData("<g id=\"e\"><use id=\"u\" href=\"#e\"/></g>")]
    [InlineData("<use id=\"e\" href=\"#v\"/><use id=\"v\" href=\"#e\"/>")]
    public void ObjectBoundingBox_IsMissingWhenNothingDraws(string content)
    {
        SvgElementTree tree = Read(content);
        SvgResolver resolver = new(tree, new SvgLoadOptions());

        Assert.False(resolver.TryGetObjectBoundingBox(Index(tree, "e"), Context(resolver, tree, "e"), out _));
    }

    // A use element is a container of its referenced content, translated by x and y after the transform of the target.
    [Fact]
    public void ObjectBoundingBox_OfAUseElementIsItsReferencedContent()
        => AssertBox(
            "<defs><rect id=\"r\" width=\"10\" height=\"20\" transform=\"scale(2)\"/></defs>"
            + "<use id=\"e\" href=\"#r\" x=\"5\" y=\"7\" transform=\"translate(1000)\"/>",
            "e",
            new RectangleF(5F, 7F, 20F, 40F));

    // A symbol referenced by use takes the size of the use element and maps its content through its view box.
    [Fact]
    public void ObjectBoundingBox_OfAUsedSymbolMapsItsViewBox()
        => AssertBox(
            "<symbol id=\"s\" viewBox=\"0 0 10 10\"><rect x=\"5\" width=\"5\" height=\"5\"/></symbol>"
            + "<use id=\"e\" href=\"#s\" x=\"100\" width=\"50\" height=\"50\"/>",
            "e",
            new RectangleF(125F, 0F, 25F, 25F));

    [Fact]
    public void ObjectBoundingBox_OfANestedSvgMapsItsViewBox()
        => AssertBox(
            "<svg id=\"e\" x=\"10\" y=\"10\" width=\"100\" height=\"100\" viewBox=\"0 0 50 50\"><rect x=\"10\" y=\"10\" width=\"10\" height=\"10\"/></svg>",
            "e",
            new RectangleF(30F, 30F, 20F, 20F));

    // The transform-origin of a child applies when its box maps into the parent.
    [Fact]
    public void ObjectBoundingBox_AppliesTheTransformOriginOfChildren()
        => AssertBox(
            "<g id=\"e\"><rect x=\"90\" y=\"90\" width=\"20\" height=\"20\" transform=\"scale(2)\" transform-origin=\"center\"/></g>",
            "e",
            new RectangleF(80F, 80F, 40F, 40F));

    // The own transform of the element is not part of its box: the box is in the user space of the element.
    [Fact]
    public void ObjectBoundingBox_IgnoresTheOwnTransform()
        => AssertBox("<rect id=\"e\" width=\"10\" height=\"10\" transform=\"translate(50 50)\"/>", "e", new RectangleF(0F, 0F, 10F, 10F));

    [Fact]
    public void ComputedStyle_InheritsAndResetsThePhase2Properties()
    {
        SvgElementTree tree = Read(
            "<g id=\"parent\" clip-path=\"url(#c)\" clip-rule=\"evenodd\" mask=\"url(#m)\" mask-type=\"alpha\""
            + " style=\"mix-blend-mode: screen; isolation: isolate\" paint-order=\"stroke\" vector-effect=\"non-scaling-stroke\" overflow=\"scroll\""
            + " marker-start=\"url(#a)\" marker-mid=\"url(#b)\" marker-end=\"url(#d)\" image-rendering=\"pixelated\""
            + " shape-rendering=\"crispEdges\" color-interpolation=\"linearRGB\" transform-origin=\"center\">"
            + "<rect id=\"child\"/></g>");
        SvgResolver resolver = new(tree, new SvgLoadOptions());

        SvgComputedStyle child = resolver.ComputeDocumentStyle(Index(tree, "child"));

        // Inherited properties take the parent value.
        Assert.Equal(SvgFillRule.EvenOdd, child.ClipRule);
        Assert.Equal(SvgPaintOrder.StrokeFillMarkers, child.PaintOrder);
        Assert.Equal("a", child.MarkerStart.Id);
        Assert.Equal("b", child.MarkerMid.Id);
        Assert.Equal("d", child.MarkerEnd.Id);
        Assert.Equal(SvgImageRendering.Pixelated, child.ImageRendering);
        Assert.Equal(SvgShapeRendering.CrispEdges, child.ShapeRendering);
        Assert.Equal(SvgColorInterpolation.LinearRgb, child.ColorInterpolation);

        // Properties that do not inherit take the initial value.
        Assert.True(child.ClipPath.IsNone);
        Assert.True(child.Mask.IsNone);
        Assert.Equal(SvgMaskType.Luminance, child.MaskType);
        Assert.Equal(SvgBlendMode.Normal, child.MixBlendMode);
        Assert.Equal(SvgIsolation.Auto, child.Isolation);
        Assert.Equal(SvgVectorEffect.None, child.VectorEffect);
        Assert.Equal(SvgOverflow.Visible, child.Overflow);
        Assert.Equal(new SvgLength(0, SvgLengthUnit.Px), child.TransformOriginX);
        Assert.Equal(new SvgLength(0, SvgLengthUnit.Px), child.TransformOriginY);
    }

    [Fact]
    public void ComputedStyle_InheritKeywordTakesTheParentValueOfAPropertyThatDoesNotInherit()
    {
        SvgElementTree tree = Read(
            "<g clip-path=\"url(#c)\" style=\"mix-blend-mode: multiply\"><rect id=\"child\" clip-path=\"inherit\" style=\"mix-blend-mode: inherit\"/></g>");
        SvgResolver resolver = new(tree, new SvgLoadOptions());

        SvgComputedStyle child = resolver.ComputeDocumentStyle(Index(tree, "child"));

        Assert.Equal("c", child.ClipPath.Id);
        Assert.Equal(SvgBlendMode.Multiply, child.MixBlendMode);
    }

    // SVG 2 user agent style sheet: svg:not(:root), symbol, image, marker, pattern { overflow: hidden }.
    [Theory]
    [InlineData("<svg id=\"e\"/>", (int)SvgOverflow.Hidden)]
    [InlineData("<symbol id=\"e\"/>", (int)SvgOverflow.Hidden)]
    [InlineData("<image id=\"e\"/>", (int)SvgOverflow.Hidden)]
    [InlineData("<marker id=\"e\"/>", (int)SvgOverflow.Hidden)]
    [InlineData("<pattern id=\"e\"/>", (int)SvgOverflow.Hidden)]
    [InlineData("<g id=\"e\"/>", (int)SvgOverflow.Visible)]
    [InlineData("<marker id=\"e\" overflow=\"visible\"/>", (int)SvgOverflow.Visible)]
    [InlineData("<marker id=\"e\" style=\"overflow: initial\"/>", (int)SvgOverflow.Visible)]
    [InlineData("<marker id=\"e\" overflow=\"auto\"/>", (int)SvgOverflow.Auto)]
    [InlineData("<g overflow=\"auto\"><marker id=\"e\" overflow=\"inherit\"/></g>", (int)SvgOverflow.Auto)]
    public void ComputedStyle_OverflowFollowsTheUserAgentStyleSheet(string content, int expected)
    {
        SvgElementTree tree = Read(content);
        SvgResolver resolver = new(tree, new SvgLoadOptions());

        Assert.Equal((SvgOverflow)expected, resolver.ComputeDocumentStyle(Index(tree, "e")).Overflow);
    }

    // Lengths of transform-origin compute to pixels with the font size of the element; percentages stay.
    [Fact]
    public void ComputedStyle_TransformOriginComputesFontRelativeLengths()
    {
        SvgElementTree tree = Read("<rect id=\"e\" font-size=\"10\" transform-origin=\"2em 30%\"/>");
        SvgResolver resolver = new(tree, new SvgLoadOptions());

        SvgComputedStyle style = resolver.ComputeDocumentStyle(Index(tree, "e"));

        Assert.Equal(new SvgLength(20, SvgLengthUnit.Px), style.TransformOriginX);
        Assert.Equal(new SvgLength(30, SvgLengthUnit.Percent), style.TransformOriginY);
        Assert.Equal(new Vector2(20F, 15F), style.GetTransformOrigin(new SizeF(100F, 50F), SvgUnitBasis.ForRoot(96F)));
    }

    // CSS Transforms 1: the effective transform is translate(origin) transform translate(-origin).
    [Fact]
    public void TryGetLocalTransform_RotatesAboutTheOrigin()
    {
        SvgElementTree tree = Read("<rect id=\"e\" transform=\"rotate(90)\" transform-origin=\"50% 50%\"/>");
        SvgResolver resolver = new(tree, new SvgLoadOptions());
        int index = Index(tree, "e");
        SvgComputedStyle style = resolver.ComputeDocumentStyle(index);

        Assert.True(resolver.TryGetLocalTransform(index, in style, new SizeF(200F, 100F), out Matrix3x2 transform));

        // The origin (100, 50) is fixed; (110, 50) turns to (100, 60).
        Assert.Equal(new Vector2(100F, 50F), Vector2.Transform(new Vector2(100F, 50F), transform));
        Vector2 turned = Vector2.Transform(new Vector2(110F, 50F), transform);
        Assert.Equal(100F, turned.X, 4);
        Assert.Equal(60F, turned.Y, 4);
    }

    // Content of a referenced element inherits from the ancestors of that element and renders through the normal walk.
    [Fact]
    public void ResolveContent_ResolvesTheChildrenAndTakesTheirNodes()
    {
        SvgElementTree tree = Read(
            "<g fill=\"red\"><mask id=\"m\" fill=\"blue\"><rect width=\"10\" height=\"10\"/><circle r=\"5\" opacity=\"0.5\" stroke=\"red\"/></mask></g>");
        SvgResolver resolver = new(tree, new SvgLoadOptions());
        int mask = Index(tree, "m");
        SvgComputedStyle style = resolver.ComputeDocumentStyle(mask);
        SvgResolveContext context = new(in style, Matrix3x2.Identity, new SizeF(200F, 200F), 1);

        int start = resolver.NodeCount;
        Assert.True(resolver.ResolveContent(mask, in context));
        SvgRenderNode[] nodes = resolver.TakeNodes(start, out int depth);

        // The rectangle, then a layer for the circle with fill and stroke under opacity.
        Assert.Equal(
            [SvgRenderNodeKind.Draw, SvgRenderNodeKind.BeginLayer, SvgRenderNodeKind.Draw, SvgRenderNodeKind.EndLayer],
            nodes.Select(n => n.Kind));
        Assert.Equal(3, nodes[1].End);
        Assert.Equal(1, depth);
        Assert.Equal(start, resolver.NodeCount);
        Assert.Equal(new Rgba32(0, 0, 255, 255), ((SolidBrush)nodes[0].Fill!).Color.ToPixel<Rgba32>());
    }

    [Fact]
    public void ResolveContent_ReturnsFalseForACycle()
    {
        SvgElementTree tree = Read("<pattern id=\"p\"><rect width=\"10\" height=\"10\"/></pattern>");
        SvgResolver resolver = new(tree, new SvgLoadOptions());
        int pattern = Index(tree, "p");
        SvgComputedStyle style = resolver.ComputeDocumentStyle(pattern);
        SvgResolveContext context = new(in style, Matrix3x2.Identity, new SizeF(200F, 200F), 1);

        Assert.True(resolver.TryEnterReference(pattern));
        Assert.True(resolver.IsReferenceActive(pattern));
        Assert.False(resolver.ResolveContent(pattern, in context));
        Assert.Equal(0, resolver.NodeCount);
        resolver.ExitReference();

        Assert.False(resolver.IsReferenceActive(pattern));
        Assert.True(resolver.ResolveContent(pattern, in context));
        Assert.Equal(1, resolver.NodeCount);
    }

    [Fact]
    public void Resolver_ReceivesThePhase2Options()
    {
        SvgLoadOptions options = new()
        {
            Languages = ["fr", "en-GB"],
            ResourceBaseDirectory = "images",
            Limits = new SvgLimits { MaxImagePixels = 100, MaxPatternTilePixels = 200 },
        };

        SvgResolver resolver = new(Read(string.Empty), options);

        Assert.Equal<string>(["fr", "en-GB"], resolver.Languages);
        Assert.Equal("images", resolver.ResourceBaseDirectory);
        Assert.Equal(100, resolver.MaxImagePixels);
        Assert.Equal(200, resolver.MaxPatternTilePixels);
    }

    // The box queries of clip shapes compute the styles of the descendants before the walk does, and the resolve keeps
    // the styles, the paths, the stroke boxes, and the boxes of groups for the later queries and the walk, also in a
    // document without custom properties. The draws must be those of the same document without the clips, which asks for
    // no box of children and so keeps nothing: in nested clips, in a layer, in a nested viewport, and in use instances
    // that inherit different values into the same elements. The clips are the stroke boxes of SVG 2 inset by the CSS
    // value: a rectangle with a stroke of width w and miter joins adds w / 2 on each side.
    [Fact]
    public void BoxQueriesOfClipShapes_WithoutCustomProperties_ResolveAsTheDocumentWithoutClips()
    {
        const string clipped = """
            <style>.box { width: 20px; height: 10px }</style>
            <g style="clip-path: inset(1px)" fill="green" stroke="navy" stroke-width="2">
              <rect x="10" y="10" width="20" height="10"/>
              <g style="clip-path: inset(1px) stroke-box; opacity: 0.5"><rect class="box" x="40" y="10"/><circle cx="50" cy="15" r="3"/></g>
              <svg x="70" width="40" height="40" style="clip-path: inset(2px)"><rect width="50%" height="25%" stroke-width="10%"/></svg>
            </g>
            <defs><g id="u" style="clip-path: inset(1px)"><rect width="20" height="10"/><g style="clip-path: inset(1px)"><rect class="box" y="15"/></g></g></defs>
            <use href="#u" x="10" y="60" fill="red" stroke="black" stroke-width="2"/>
            <use href="#u" x="50" y="60" fill="blue" stroke="black" stroke-width="4"/>
            """;

        const string unclipped = """
            <style>.box { width: 20px; height: 10px }</style>
            <g fill="green" stroke="navy" stroke-width="2">
              <rect x="10" y="10" width="20" height="10"/>
              <g style="opacity: 0.5"><rect class="box" x="40" y="10"/><circle cx="50" cy="15" r="3"/></g>
              <svg x="70" width="40" height="40"><rect width="50%" height="25%" stroke-width="10%"/></svg>
            </g>
            <defs><g id="u"><rect width="20" height="10"/><g><rect class="box" y="15"/></g></g></defs>
            <use href="#u" x="10" y="60" fill="red" stroke="black" stroke-width="2"/>
            <use href="#u" x="50" y="60" fill="blue" stroke="black" stroke-width="4"/>
            """;

        // The outer group: its rectangle [9, 9, 22, 12], the inner group [39, 9, 22, 12], and the nested viewport at
        // x = 70, whose rectangle is 20 by 10 with a stroke of 10% of 40; the inner group: its box rectangle (the circle
        // lies inside it); the nested viewport: its own stroke box, then its viewport. Each use instance: the group, from
        // its two rectangles with the stroke width of the instance, then the inner group.
        string[] clips =
        [
            "clip 10 -1 81 21",
            "clip 40 10 20 10",
            "clip 70 0 20 10",
            "clip 70 0 40 40",
            "clip 10 60 20 25",
            "clip 10 75 20 10",
            "clip 49 59 22 27",
            "clip 49 74 22 12",
        ];

        List<string> nodes = SvgCssVariableTests.DescribeNodes(SvgDocument.Parse(SvgOpen + clipped + "</svg>"));
        List<string> expected = SvgCssVariableTests.DescribeNodes(SvgDocument.Parse(SvgOpen + unclipped + "</svg>"));
        static bool IsClip(string node) => node.StartsWith("clip ", StringComparison.Ordinal) || node == nameof(SvgRenderNodeKind.EndClip);

        Assert.Equal(expected.Where(node => !IsClip(node)), nodes.Where(node => !IsClip(node)));
        Assert.Equal(clips, nodes.Where(node => node.StartsWith("clip ", StringComparison.Ordinal)));
    }

    // ValueEquals names every member by hand. A member that it misses makes two styles that differ in it share a text
    // layout, which draws the wrong paint without any error, so this test changes each settable member of the computed
    // style and of its text, filter, and geometry parts in turn and expects the comparison to see it. A new member that
    // is not added to ValueEquals fails here.
    [Fact]
    public void ValueEquals_SeesEveryMemberOfTheComputedStyle()
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance
            | System.Reflection.BindingFlags.Public
            | System.Reflection.BindingFlags.NonPublic;
        System.Reflection.MethodInfo clone = typeof(object).GetMethod("MemberwiseClone", flags)!;

        SvgComputedStyle style = SvgComputedStyle.CreateInitial(Color.Black);
        Assert.True(style.ValueEquals(in style));

        int members = 0;
        foreach (System.Reflection.PropertyInfo property in typeof(SvgComputedStyle).GetProperties(flags))
        {
            if (!property.CanWrite)
            {
                continue;
            }

            Type type = property.PropertyType;
            if (type == typeof(SvgTextStyle) || type == typeof(SvgFilterStyle) || type == typeof(SvgGeometryStyle))
            {
                // A copy of a part with equal members is equal; each member of the part must be seen.
                object part = property.GetValue(style)!;
                object equal = style;
                property.SetValue(equal, clone.Invoke(part, null));
                Assert.True(style.ValueEquals((SvgComputedStyle)equal), property.Name);

                foreach (System.Reflection.PropertyInfo member in type.GetProperties(flags))
                {
                    if (!member.CanWrite)
                    {
                        continue;
                    }

                    object copy = clone.Invoke(part, null)!;
                    member.SetValue(copy, Different(member.PropertyType, member.GetValue(copy)));
                    object changedPart = style;
                    property.SetValue(changedPart, copy);
                    Assert.False(style.ValueEquals((SvgComputedStyle)changedPart), $"{property.Name}.{member.Name}");
                    members++;
                }

                continue;
            }

            object changed = style;
            property.SetValue(changed, Different(type, property.GetValue(changed)));
            Assert.False(style.ValueEquals((SvgComputedStyle)changed), property.Name);
            members++;
        }

        // The loops found the members: 34 of the style itself, and those of its three parts.
        Assert.True(members > 80, $"{members} members");

        static object Different(Type type, object current)
        {
            if (type.IsEnum)
            {
                foreach (object value in Enum.GetValues(type))
                {
                    if (!value.Equals(current))
                    {
                        return value;
                    }
                }
            }

            if (type.IsArray)
            {
                return Array.CreateInstance(type.GetElementType()!, 1);
            }

            object result = type switch
            {
                _ when type == typeof(float) => float.IsNaN((float)current) ? 1F : (float)current + 1F,
                _ when type == typeof(Color) => (Color)current == Color.Red ? Color.Blue : Color.Red,
                _ when type == typeof(SvgLength) => new SvgLength(((SvgLength)current).Value == 7F ? 8F : 7F, SvgLengthUnit.Px),
                _ when type == typeof(SvgPaint) => new SvgPaint(SvgPaintKind.Url, default, "other", SvgPaintKind.None),
                _ when type == typeof(SvgDashArray) => new SvgDashArray(((SvgDashArray)current).Start + 3, ((SvgDashArray)current).Count + 1),
                _ when type == typeof(SvgReference) => SvgReference.FromUrl("other"),
                _ when type == typeof(Matrix3x2) => Matrix3x2.CreateTranslation(3F, 4F),
                _ when type == typeof(SvgPropertySet) => new SvgPropertySet(((SvgPropertySet)current).Low ^ 1UL, 0UL),
                _ when type == typeof(IPath) => new RectanglePolygon(0F, 0F, 1F, 1F),
                _ when type.IsClass => System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type),
                _ => throw new InvalidOperationException($"Add a value of type {type} to this test."),
            };

            return result;
        }
    }

    // A text layout is reused for a style with equal values: the box query of a clipped group and the draw compute the
    // style of the text twice, and two use instances that inherit equal values compute it once each. A text with its own
    // font-family gets a new copy of its text values in every computation, so a comparison of the style by reference
    // laid it out for each. Instances that inherit different values must not share a layout: the layout holds the
    // styles of its spans, whose fill the draw uses.
    [Theory]
    [InlineData("<g style=\"clip-path: inset(1px)\"><text font-family=\"x\" x=\"10\" y=\"20\">Hi</text></g>", 1, 1)]
    [InlineData("<g mask=\"url(#m)\"><text font-family=\"x\" x=\"10\" y=\"20\">Hi</text></g>", 1, 1)]
    [InlineData("<defs><text id=\"t\" font-family=\"x\" x=\"10\" y=\"20\">Hi</text></defs><use href=\"#t\" fill=\"red\"/><use href=\"#t\" fill=\"red\" y=\"20\"/>", 1, 1)]
    [InlineData("<defs><text id=\"t\" font-family=\"x\" x=\"10\" y=\"20\">Hi</text></defs><use href=\"#t\" fill=\"red\"/><use href=\"#t\" fill=\"blue\" y=\"20\"/>", 2, 2)]
    [InlineData("<defs><text id=\"t\" x=\"10\" y=\"20\">Hi<tspan font-size=\"20\">!</tspan></text></defs><use href=\"#t\" fill=\"red\"/><use href=\"#t\" font-size=\"10\"/>", 2, 2)]
    public void TextLayouts_AreSharedByStylesWithEqualValues(string content, int layouts, int fills)
    {
        FontCollection fonts = new();
        fonts.Add(TestFontUtilities.GetPath("OpenSans-Regular.ttf"));
        SvgElementTree tree = Read("<mask id=\"m\"><rect width=\"200\" height=\"200\" fill=\"white\"/></mask>" + content);
        using SvgResolver resolver = new(tree, new SvgLoadOptions { FontCollection = fonts, DefaultFontFamily = "Open Sans" });
        SvgDocument document = resolver.ResolveDocument();

        Assert.Equal(layouts, resolver.TextState.LayoutCount);

        // Each instance draws its glyphs with the fill of its own style; the mask content is the only wide draw.
        Assert.Equal(
            fills,
            document.Nodes.ToArray()
                .Where(node => node.Kind == SvgRenderNodeKind.Draw && node.Fill is SolidBrush && node.Bounds.Width < 100F)
                .Select(node => ((SolidBrush)node.Fill!).Color)
                .Distinct()
                .Count());
    }

    // A character that no listed face has falls back to the fallback families, the default family, and then every family
    // of the collection. Chains with distinct font-family values share that part of the order, so the collection is
    // scanned once per set of font properties, not once per value, and every character keeps the face of the order of
    // SvgLoadOptions.FontCollection. Each distinct value scanned the collection again.
    [Fact]
    public void FallbackOrder_IsSharedByDistinctFamilyLists()
    {
        FontCollection fonts = new();
        fonts.Add(TestFontUtilities.GetPath("OpenSans-Regular.ttf"));
        fonts.Add(TestFontUtilities.GetPath("WendyOne-Regular.ttf"));
        fonts.Add(TestFontUtilities.GetPath("TwemojiMozilla.ttf"));
        StringBuilder text = new("<text y=\"20\">");
        for (int i = 0; i < 300; i++)
        {
            text.Append(CultureInfo.InvariantCulture, $"<tspan font-family=\"F{i}, {(i % 2 == 0 ? "Open Sans" : "Wendy One")}\">a\U0001F600</tspan>");
        }

        SvgElementTree tree = Read(text.Append("</text>").ToString());
        using SvgResolver resolver = new(tree, new SvgLoadOptions { FontCollection = fonts, DefaultFontFamily = "Open Sans" });
        _ = resolver.ResolveDocument();

        Assert.Equal(1, resolver.TextState.FontMatcher.CollectionScans);
        SvgShapedGlyph[] glyphs = resolver.TextState.Layouts.Values.Single().Layout.Glyphs.ToArray();
        Assert.Equal(600, glyphs.Length);
        for (int i = 0; i < 300; i++)
        {
            Assert.Equal(i % 2 == 0 ? "Open Sans" : "Wendy One", glyphs[2 * i].Font.Family.Name);
            Assert.Equal("Twemoji Mozilla", glyphs[(2 * i) + 1].Font.Family.Name);
        }
    }

    private static void AssertBox(string content, string id, RectangleF expected)
    {
        SvgElementTree tree = Read(content);
        SvgResolver resolver = new(tree, new SvgLoadOptions());

        Assert.True(resolver.TryGetObjectBoundingBox(Index(tree, id), Context(resolver, tree, id), out RectangleF box));
        Assert.Equal(expected.X, box.X, 3);
        Assert.Equal(expected.Y, box.Y, 3);
        Assert.Equal(expected.Width, box.Width, 3);
        Assert.Equal(expected.Height, box.Height, 3);
    }

    private static SvgResolveContext Context(SvgResolver resolver, SvgElementTree tree, string id)
    {
        SvgComputedStyle style = resolver.ComputeDocumentStyle(Index(tree, id));
        return new SvgResolveContext(in style, Matrix3x2.Identity, new SizeF(200F, 200F), 1);
    }

    private static int Index(SvgElementTree tree, string id)
    {
        Assert.True(tree.TryGetElementById(id, out int index));
        return index;
    }

    private static SvgElementTree Read(string content) => SvgReader.Read(SvgOpen + content + "</svg>", SvgReaderOptions.Default);
}
