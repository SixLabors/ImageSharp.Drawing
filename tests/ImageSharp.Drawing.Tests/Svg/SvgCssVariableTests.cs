// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

using System.Globalization;
using SixLabors.ImageSharp.Drawing.Svg;
using SixLabors.ImageSharp.PixelFormats;

namespace SixLabors.ImageSharp.Drawing.Tests.Svg;

/// <summary>
/// <c>var()</c> substitution at computed-value time (CSS Custom Properties Level 1). Each case was checked with the
/// Chromium oracle (tests/SvgTools/render-svg.cs) on the same markup.
/// </summary>
public class SvgCssVariableTests
{
    private const string SvgOpen = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"200\" height=\"100\">";

    private static readonly Rgba32 Green = new(0, 128, 0, 255);

    [Theory]
    [InlineData("<rect id=\"r\" fill=\"red\" style=\"--c: green; fill: var(--c)\"/>")]
    [InlineData("<rect id=\"r\" fill=\"red\" style=\"fill: var(--missing, green)\"/>")]
    [InlineData("<rect id=\"r\" fill=\"red\" style=\"--g: green; fill: var(--missing, var(--g))\"/>")]
    [InlineData("<rect id=\"r\" fill=\"red\" style=\"fill: var(--missing, rgb(0, 128, 0))\"/>")]
    [InlineData("<g style=\"--c: green\"><rect id=\"r\" fill=\"red\" style=\"fill: var(--c)\"/></g>")]
    [InlineData("<rect id=\"r\" fill=\"var(--c)\" style=\"--c: green\"/>")]
    [InlineData("<rect id=\"r\" fill=\"red\" style=\"--k: green; fill: VAR( --k )\"/>")]
    [InlineData("<rect id=\"r\" fill=\"red\" style=\"--g: 128; fill: rgb(0 var(--g) 0)\"/>")]
    [InlineData("<rect id=\"r\" fill=\"red\" style=\"--a: green; --b: var(--a); --c: var(--b); fill: var(--c)\"/>")]
    [InlineData("<g style=\"--c: red\"><rect id=\"r\" fill=\"red\" style=\"--c: initial; fill: var(--c, green)\"/></g>")]
    [InlineData("<rect id=\"r\" fill=\"red\" style=\"--c:; fill: var(--c) green\"/>")]
    [InlineData("<rect id=\"r\" fill=\"red\" style=\"--c: 0 /* g */ 128 /* b */ 0; fill: rgb(var(--c))\"/>")]
    [InlineData("<rect id=\"r\" fill=\"red\" style=\"--c: 0 /* var(--nope) */ 128 0; fill: rgb(var(--c))\"/>")]
    [InlineData("<rect id=\"r\" fill=\"red\" style=\"--c: gr\\65 en; fill: var(--c)\"/>")]
    [InlineData("<rect id=\"r\" fill=\"red\" style=\"--g: green; fill: var(--missing, var(--g\"/>")]
    public void Var_SubstitutesValuesAndFallbacks(string content)
        => Assert.Equal(Green, Compute(content, "r").Fill.Color.ToPixel<Rgba32>());

    // A custom property computes where it is declared: the child redeclaring --b does not change --a.
    [Fact]
    public void Var_CustomPropertySubstitutesWhereItIsDeclared()
    {
        const string content = """
            <g style="--a: var(--b); --b: green"><g style="--b: red"><rect id="r" style="fill: var(--a)"/></g></g>
            """;

        Assert.Equal(Green, Compute(content, "r").Fill.Color.ToPixel<Rgba32>());
    }

    // Invalid at computed-value time makes the property unset: an inherited property takes the parent value, another
    // property its initial value, whatever the attribute says.
    [Theory]
    [InlineData("--a: var(--b); --b: var(--a); fill: var(--a)")]
    [InlineData("--c: 10px; fill: var(--c)")]
    [InlineData("fill: var(--nope)")]
    [InlineData("--n: 25; fill: rgb(0 var(--n)5 0)")]
    public void Var_InvalidAtComputedValueTimeIsUnset(string style)
    {
        string content = $"<g fill=\"green\"><rect id=\"r\" fill=\"red\" opacity=\"0.5\" style=\"{style}\"/></g>";
        Assert.Equal(Green, Compute(content, "r").Fill.Color.ToPixel<Rgba32>());

        SvgComputedStyle opacity = Compute("<rect id=\"r\" opacity=\"0.5\" style=\"--c: abc; opacity: var(--c)\"/>", "r");
        Assert.Equal(1F, opacity.Opacity);
    }

    // A cycle makes each member the guaranteed-invalid value, so a reference takes its fallback.
    [Fact]
    public void Var_CycleMembersTakeTheirFallback()
    {
        SvgComputedStyle style = Compute("<rect id=\"r\" fill=\"red\" style=\"--a: var(--a); --b: var(--x, var(--b)); fill: var(--b, green)\"/>", "r");
        Assert.Equal(Green, style.Fill.Color.ToPixel<Rgba32>());
        Assert.True(style.CustomProperties!.TryGetValue("--a", out string a));
        Assert.Null(a);
    }

    // A malformed var() is invalid at parse time: the declaration of next lower precedence applies.
    [Fact]
    public void Var_MalformedReferenceKeepsTheLowerDeclaration()
        => Assert.Equal(Green, Compute("<rect id=\"r\" fill=\"green\" style=\"fill: var(c)\"/>", "r").Fill.Color.ToPixel<Rgba32>());

    // A shorthand with var() sets each longhand; a later longhand declaration without var() keeps its value.
    [Fact]
    public void Var_InShorthands()
    {
        const string content = """
            <path id="m" d="M0 0 L10 0" style="--m: url(#a); marker: var(--m)"/>
            <text id="f" style="--f: 30px serif; font: var(--f); font-size: 12px">a</text>
            <text id="i" font-size="20" style="font: var(--x) bogus">a</text>
            """;

        SvgComputedStyle marker = Compute(content, "m");
        Assert.Equal("a", marker.MarkerStart.Id);
        Assert.Equal("a", marker.MarkerEnd.Id);

        Assert.Equal(12F, Compute(content, "f").FontSize);

        // Invalid at computed-value time: font-size is unset, which inherits the 16px of the root, not the attribute.
        Assert.Equal(16F, Compute(content, "i").FontSize);
    }

    // A substituted font-size applies to the em lengths of the same element.
    [Fact]
    public void Var_FontSizeAppliesToEmLengths()
    {
        SvgComputedStyle style = Compute("<rect id=\"r\" style=\"--fs: 10px; font-size: var(--fs); stroke-width: 2em\"/>", "r");
        Assert.Equal(10F, style.FontSize);
        Assert.Equal(20F, style.StrokeWidth.Value);
    }

    // Geometry and the CSS transform from var(), which the reader cannot fold.
    [Fact]
    public void Var_InGeometryAndTransform()
    {
        SvgDocument document = SvgDocument.Parse(
            SvgOpen + "<rect height=\"10\" style=\"--w: 30px; width: var(--w); --t: 5px; transform: translate(var(--t), 0px)\"/></svg>");

        RectangleF bounds = document.Nodes[0].Path!.Bounds;
        Assert.Equal(30F, bounds.Width, 3);
        Assert.Equal(new System.Numerics.Vector2(5F, 0F), document.Transforms[document.Nodes[0].TransformIndex].Translation);
    }

    // A chain that doubles its length at each step stops at the substitution limit, which makes the reference invalid,
    // so its fallback applies.
    [Fact]
    public void Var_DoublingChainStopsAtTheLimit()
    {
        System.Text.StringBuilder style = new("--v0: abcdefgh;");
        for (int i = 1; i <= 24; i++)
        {
            style.Append(CultureInfo.InvariantCulture, $" --v{i}: var(--v{i - 1}) var(--v{i - 1});");
        }

        style.Append(" fill: var(--v24, green)");
        SvgComputedStyle computed = Compute($"<rect id=\"r\" fill=\"red\" style=\"{style}\"/>", "r");

        Assert.Equal(Green, computed.Fill.Color.ToPixel<Rgba32>());
        Assert.True(computed.CustomProperties!.TryGetValue("--v10", out string short10));
        Assert.Equal(8 << 10, short10.Replace(" ", string.Empty).Length);
        Assert.True(computed.CustomProperties.TryGetValue("--v24", out string long24));
        Assert.Null(long24);
    }

    // The box queries of clip shapes compute the styles of the descendants before the walk does, and the resolve keeps
    // those styles, the shapes, and the stroke boxes for the walk. The values must be those of the same document written
    // without var(): in nested clips, in a layer, in a nested viewport, and in use instances that substitute different
    // values into the same element.
    [Fact]
    public void Var_InBoxQueriesOfClipShapes_ResolvesAsLiteralValues()
    {
        const string variables = """
            <style>
            svg { --pad: 4px; --w: 20px; --c: green; --sw: 2px }
            .cell { clip-path: inset(1px round var(--pad)) }
            .box { x: var(--pad); y: var(--pad); width: var(--w); height: calc(var(--w) / 2); fill: var(--c); stroke: var(--c); stroke-width: var(--sw); clip-path: circle(45%) }
            </style>
            <g class="cell" style="transform: translate(10px, 10px)">
              <rect class="box"/>
              <g style="clip-path: inset(0); opacity: 0.5"><circle style="cx: calc(var(--w) * 2); cy: var(--w); r: var(--pad); fill: var(--c)"/><rect class="box" style="--w: 30px"/></g>
              <svg x="40" width="50" height="50"><rect class="box" style="mix-blend-mode: multiply"/></svg>
            </g>
            <defs><g id="u" class="cell"><rect class="box"/></g></defs>
            <use href="#u" x="60" style="--w: 12px"/>
            <use href="#u" x="90" style="--pad: 2px"/>
            <g style="clip-path: inset(0)"><g style="clip-path: inset(0) stroke-box"><rect class="box" style="--sw: 4px; stroke-linejoin: round"/></g></g>
            """;

        const string literals = """
            <style>
            .cell { clip-path: inset(1px round 4px) }
            .box { x: 4px; y: 4px; width: 20px; height: 10px; fill: green; stroke: green; stroke-width: 2px; clip-path: circle(45%) }
            </style>
            <g class="cell" style="transform: translate(10px, 10px)">
              <rect class="box"/>
              <g style="clip-path: inset(0); opacity: 0.5"><circle style="cx: 40px; cy: 20px; r: 4px; fill: green"/><rect class="box" style="width: 30px; height: 15px"/></g>
              <svg x="40" width="50" height="50"><rect class="box" style="mix-blend-mode: multiply"/></svg>
            </g>
            <g transform="translate(60 0)"><g class="cell"><rect class="box" style="width: 12px; height: 6px"/></g></g>
            <g transform="translate(90 0)"><g class="cell" style="clip-path: inset(1px round 2px)"><rect class="box" style="x: 2px; y: 2px"/></g></g>
            <g style="clip-path: inset(0)"><g style="clip-path: inset(0) stroke-box"><rect class="box" style="stroke-width: 4px; stroke-linejoin: round"/></g></g>
            """;

        Assert.Equal(DescribeNodes(SvgDocument.Parse(SvgOpen + literals + "</svg>")), DescribeNodes(SvgDocument.Parse(SvgOpen + variables + "</svg>")));
    }

    // The content of a layer inherits from the computed style of the element, so the styles that the box query of a clip
    // computes for the children are the styles of the walk inside the layer. Here every opacity: inherit takes 0.5 (CSS
    // Cascading 4), under a layer for a clip that needs coverage, for isolation, and for a blend mode, and the document
    // resolves to the nodes of the same document written with literal values (which has no style cache).
    [Fact]
    public void Var_UnderALayerWithOpacityInherit_ResolvesAsLiteralValues()
    {
        const string variables = """
            <style>
            svg { --o: 0.5; --w: 20px; --c: green }
            .box { width: var(--w); height: var(--w); fill: var(--c); opacity: inherit }
            </style>
            <clipPath id="u"><rect width="15" height="40"/><rect x="15" width="40" height="40"/></clipPath>
            <g style="opacity: var(--o); clip-path: url(#u)">
              <rect class="box"/>
              <g style="opacity: inherit; clip-path: inset(1px)"><rect class="box" x="30" style="--w: 10px"/></g>
            </g>
            <g style="opacity: var(--o); isolation: isolate" transform="translate(100 0)">
              <rect class="box"/>
              <g style="opacity: inherit; mix-blend-mode: multiply"><rect class="box" x="30"/></g>
            </g>
            """;

        const string literals = """
            <style>
            .box { width: 20px; height: 20px; fill: green; opacity: 0.5 }
            </style>
            <clipPath id="u"><rect width="15" height="40"/><rect x="15" width="40" height="40"/></clipPath>
            <g style="opacity: 0.5; clip-path: url(#u)">
              <rect class="box"/>
              <g style="opacity: 0.5; clip-path: inset(1px)"><rect class="box" x="30" style="width: 10px; height: 10px"/></g>
            </g>
            <g style="opacity: 0.5; isolation: isolate" transform="translate(100 0)">
              <rect class="box"/>
              <g style="opacity: 0.5; mix-blend-mode: multiply"><rect class="box" x="30"/></g>
            </g>
            """;

        Assert.Equal(DescribeNodes(SvgDocument.Parse(SvgOpen + literals + "</svg>")), DescribeNodes(SvgDocument.Parse(SvgOpen + variables + "</svg>")));
    }

    // A radius that mixes units after the substitution is a math function, whose stored value is the index of its
    // expression and is negative in the resolve stage; the test for a negative radius must not reject it.
    [Theory]
    [InlineData("blur(min(var(--d), 1em))")]
    [InlineData("drop-shadow(2px 2px min(var(--d), 1em) black)")]
    public void Var_InAMixedUnitRadiusOfAFilterFunction_KeepsTheFilter(string filter)
    {
        SvgDocument document = SvgDocument.Parse(SvgOpen + $"<rect width=\"20\" height=\"20\" style=\"--d: 4px; filter: {filter}\"/></svg>");
        bool filtered = false;
        foreach (SvgRenderNode node in document.Nodes)
        {
            filtered |= node.Kind == SvgRenderNodeKind.Filter;
        }

        Assert.True(filtered);
    }

    internal static List<string> DescribeNodes(SvgDocument document)
    {
        static string Box(RectangleF box, System.Numerics.Matrix3x2 transform)
        {
            RectangleF mapped = RectangleF.Transform(box, transform);
            return string.Create(CultureInfo.InvariantCulture, $"{mapped.X:0.###} {mapped.Y:0.###} {mapped.Width:0.###} {mapped.Height:0.###}");
        }

        List<string> nodes = [];
        foreach (SvgRenderNode node in document.Nodes)
        {
            System.Numerics.Matrix3x2 transform = node.TransformIndex >= 0 ? document.Transforms[node.TransformIndex] : System.Numerics.Matrix3x2.Identity;
            if (node.Kind == SvgRenderNodeKind.Draw)
            {
                string fill = node.Fill is SixLabors.ImageSharp.Drawing.Processing.SolidBrush solid ? solid.Color.ToHex() : "-";
                string stroke = node.Stroke is null ? "-" : node.Stroke.StrokeWidth.ToString(CultureInfo.InvariantCulture);
                nodes.Add($"draw {Box(node.Path!.Bounds, transform)} {fill} {stroke}");
            }
            else if (node.Kind == SvgRenderNodeKind.BeginClip)
            {
                foreach (IPath clip in node.Clip!)
                {
                    nodes.Add($"clip {Box(clip.Bounds, transform)}");
                }
            }
            else if (node.Kind == SvgRenderNodeKind.BeginLayer)
            {
                nodes.Add(string.Create(CultureInfo.InvariantCulture, $"layer {node.Opacity} {node.BlendMode}"));
            }
            else
            {
                nodes.Add(node.Kind.ToString());
            }
        }

        return nodes;
    }

    private static SvgComputedStyle Compute(string content, string id)
    {
        SvgElementTree tree = SvgReader.Read(SvgOpen + content + "</svg>", SvgReaderOptions.Default);
        SvgResolver resolver = new(tree, new SvgLoadOptions());
        Assert.True(tree.TryGetElementById(id, out int index));
        return resolver.ComputeDocumentStyle(index);
    }
}
