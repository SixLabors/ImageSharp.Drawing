// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

namespace SixLabors.ImageSharp.Drawing.Svg;

/// <summary>
/// The computed styles that the box queries of one resolve compute for the descendants of an element, kept so that the
/// queries of the other boxes and the walk of the resolve take them instead of computing them again.
/// </summary>
/// <remarks>
/// <para>
/// A clip, a mask, or a basic shape of an element asks for its object bounding box and its stroke box before the walk
/// resolves its children, and each box query computes the style of every descendant it visits. In a document with
/// custom properties each such computation substitutes <c>var()</c> again and parses the result again, which was most of
/// the time of the resolve (<c>SVG_DESIGN.md</c> 22.4).
/// </para>
/// <para>
/// A computed style is a function of the specified style of the element, the computed style of the parent, and the
/// state of the substitution: the budget (<see cref="SvgSubstitutionBudget"/>) and the table of the math functions of
/// substituted values (<see cref="SvgStyleContext.SubstitutionCalc"/>). The parent style is identified by a key: every
/// style that this cache computes or returns gets one, and a <see cref="SvgResolveContext"/> carries the key of its style
/// only when it holds that exact style value. A context built with a changed style has key 0, and a style computed
/// under it is neither looked up nor kept.
/// </para>
/// <para>
/// Each computation charges the budget and adds to the table. A style from the cache charges the budget with the
/// characters that its computation charged, and adds the expressions that its computation added again, so the budget
/// and the table reach every later point in the state that computing again would reach. When they do not cover the
/// whole charge, the style is computed again, which then fails at the same substitution as without the cache. A
/// computation during which a charge or an addition could have failed is not kept.
/// </para>
/// <para>
/// The cache also holds what the resolver keeps per style key: the key of each cached shape whose geometry comes from
/// CSS, and the stroke boxes of shapes. A key names one style value, so a shape or a box computed for it is the one that
/// computing again would give.
/// </para>
/// <para>
/// Every style of the walk and of the box queries has a key, in every document; the resolver counts the keys itself
/// (<see cref="NewKey(ref int)"/>), so a document needs no cache to give them. The resolver creates the cache at the
/// start of the resolve for documents with custom properties or <c>var()</c> (<see cref="IsUsedFor(SvgElementTree)"/>),
/// and in any other document when a box query first keeps a style. Such a cache keeps only the key of a style whose
/// computation substituted nothing, and the caller computes the style again, which gives the same value: in a document
/// without custom properties a computation is cheap and a kept style is large. So a document without custom properties
/// and without box queries of children allocates nothing for the cache, and a document whose clipped groups ask for
/// the boxes of their descendants builds each path and stroke box, and each box of a group, once per parent style
/// instead of once per group. It
/// keeps at most one style, one shape key, and one stroke box per element (the last key wins) and lives as long as its
/// resolver, so everything it holds is released when the resolve ends. It is not thread-safe; the resolve stage is
/// single-threaded.
/// </para>
/// </remarks>
internal sealed class SvgStyleCache
{
    private readonly SvgElementTree tree;
    private readonly SvgUnitBasis units;
    private readonly SvgStyleContext context;

    // Whether the cache keeps the computed styles themselves (documents with custom properties), or only their keys.
    private readonly bool keepsStyles;
    private Dictionary<int, Entry>? entries;

    // The kept keys of a cache that keeps no styles, per element: the parent key in the high 32 bits, the key in the low.
    private Dictionary<int, long>? keys;

    // The style key of each cached shape with geometry from CSS, 0 for a shape from attributes; created on the first
    // such shape.
    private int[]? shapeKeys;

    // The stroke box of a shape per element, with the style key and the viewport it was computed for.
    private Dictionary<int, StrokeBox>? strokeBoxes;

    // The object bounding box and the stroke box of a group per element, with what their computation charged.
    private Dictionary<int, GroupBox>? groupObjectBoxes;
    private Dictionary<int, GroupBox>? groupStrokeBoxes;

    /// <summary>
    /// Initializes a new instance of the <see cref="SvgStyleCache"/> class.
    /// </summary>
    /// <param name="tree">The element tree.</param>
    /// <param name="units">The unit basis of the resolve, with its style context.</param>
    /// <param name="keepsStyles">
    /// Whether to keep the computed styles: <see langword="true"/> for a document with custom properties, whose
    /// computations substitute and parse; <see langword="false"/> to keep only the keys, which the walk then gives the
    /// styles that it computes again.
    /// </param>
    public SvgStyleCache(SvgElementTree tree, SvgUnitBasis units, bool keepsStyles)
    {
        this.tree = tree;
        this.units = units;
        this.context = units.Context!;
        this.keepsStyles = keepsStyles;
    }

    /// <summary>
    /// Returns whether a document has <c>var()</c> or custom properties, the documents whose resolve creates the cache at
    /// its start: their computations substitute and parse, so the cache also keeps the paths and the stroke boxes of the
    /// queries of a single element. One pass over the specified styles.
    /// </summary>
    /// <param name="tree">The element tree.</param>
    /// <returns><see langword="true"/> if the resolve creates the cache at its start; otherwise, <see langword="false"/>.</returns>
    public static bool IsUsedFor(SvgElementTree tree)
    {
        for (int i = 0; i < tree.Count; i++)
        {
            if (tree.GetStyle(i).Extended?.Variables is not null)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Returns a new key from the key counter of a resolve, for every style that the resolve computes.
    /// </summary>
    /// <param name="lastKey">The last key that the resolve gave, 0 at its start.</param>
    /// <returns>The key, or 0 once the keys are used up.</returns>
    public static int NewKey(ref int lastKey)
    {
        // The keys of one resolve stay below int.MaxValue; a document that computes that many styles gets no more keys,
        // and its styles are then computed every time.
        if (lastKey == int.MaxValue)
        {
            return 0;
        }

        return ++lastKey;
    }

    /// <summary>
    /// Computes the style of an element, or takes it from the cache when it was computed for the same parent style.
    /// </summary>
    /// <param name="element">The element index.</param>
    /// <param name="parent">The computed style of the parent.</param>
    /// <param name="parentKey">The key of <paramref name="parent"/>, or 0 when it has none.</param>
    /// <param name="initial">The initial style.</param>
    /// <param name="kind">The kind of the element.</param>
    /// <param name="keep">Whether to keep a computed style for later calls: <see langword="true"/> for the box queries.</param>
    /// <param name="lastKey">The key counter of the resolve; see <see cref="NewKey(ref int)"/>.</param>
    /// <param name="key">When this method returns, contains the key of the style, or 0 when it has none.</param>
    /// <returns>The computed style.</returns>
    public SvgComputedStyle Compute(
        int element,
        in SvgComputedStyle parent,
        int parentKey,
        in SvgComputedStyle initial,
        SvgElementKind kind,
        bool keep,
        ref int lastKey,
        out int key)
    {
        ref readonly SvgSpecifiedStyle specified = ref this.tree.GetStyle(element);
        SvgSubstitutionBudget budget = this.context.Budget;
        if (parentKey != 0
            && this.keys is not null
            && this.keys.TryGetValue(element, out long keyPair)
            && (int)(keyPair >> 32) == parentKey)
        {
            // Only the key was kept: the computation is done again, and it gives the same value, because the kept one
            // substituted nothing (see below).
            key = (int)keyPair;
            return SvgComputedStyle.Compute(in specified, in parent, in initial, this.units, kind);
        }

        if (parentKey != 0
            && this.entries is not null
            && this.entries.TryGetValue(element, out Entry? entry)
            && entry.ParentKey == parentKey
            && this.context.SubstitutionCalcCount + entry.CalcCount <= SvgCalcTable.MaxExpressions
            && budget.TryChargeAll(entry.Charge))
        {
            // The checks above make both additions fit, so the table takes the expressions as a computation would.
            _ = entry.CalcCount == 0 || this.context.SubstitutionCalc.TryAddAgain(entry.CalcFirst, entry.CalcCount);
            key = entry.Key;
            return entry.Style;
        }

        long remaining = budget.Remaining;
        int calcFirst = this.context.SubstitutionCalcCount;
        SvgComputedStyle style = SvgComputedStyle.Compute(in specified, in parent, in initial, this.units, kind);
        key = NewKey(ref lastKey);

        // A failed charge leaves the budget at 0, and a failed addition only happens at a full table, so a computation
        // that ends with budget left and room in the table had no failure, and its result is the result of computing
        // again whenever the budget and the table cover its charge.
        int calcCount = this.context.SubstitutionCalcCount - calcFirst;
        if (keep && parentKey != 0 && key != 0 && budget.Remaining > 0 && calcFirst + calcCount < SvgCalcTable.MaxExpressions)
        {
            if (!this.keepsStyles)
            {
                // A computation that charged nothing and added nothing substituted nothing, so it is a function of the
                // specified style and the parent style alone: computing again gives the same value, and the key may
                // name it. One that substituted keeps no key, and its element is computed with a new key each time.
                if (remaining == budget.Remaining && calcCount == 0)
                {
                    (this.keys ??= [])[element] = ((long)parentKey << 32) | (uint)key;
                }

                return style;
            }

            this.entries ??= [];
            if (!this.entries.TryGetValue(element, out Entry? kept))
            {
                kept = new Entry();
                this.entries.Add(element, kept);
            }

            kept.ParentKey = parentKey;
            kept.Key = key;
            kept.Style = style;
            kept.Charge = remaining - budget.Remaining;
            kept.CalcFirst = calcFirst;
            kept.CalcCount = calcCount;
        }

        return style;
    }

    /// <summary>
    /// Returns the style key that the cached shape of an element was built for.
    /// </summary>
    /// <param name="element">The element index.</param>
    /// <returns>The key, or 0 for a shape from attributes or no shape.</returns>
    public int GetShapeKey(int element) => this.shapeKeys?[element] ?? 0;

    /// <summary>
    /// Records the style key that the cached shape of an element was built for.
    /// </summary>
    /// <param name="element">The element index.</param>
    /// <param name="key">The key, or 0 for a shape from attributes.</param>
    public void SetShapeKey(int element, int key)
    {
        if (key != 0)
        {
            this.shapeKeys ??= new int[this.tree.Count];
        }

        if (this.shapeKeys is not null)
        {
            this.shapeKeys[element] = key;
        }
    }

    /// <summary>
    /// Returns the stroke box of a shape that was computed for the same style key and viewport.
    /// </summary>
    /// <param name="element">The element index.</param>
    /// <param name="key">The style key, not 0.</param>
    /// <param name="viewport">The viewport.</param>
    /// <param name="bounds">When this method returns <see langword="true"/>, contains the box.</param>
    /// <param name="found">When this method returns <see langword="true"/>, contains whether the shape has a box.</param>
    /// <returns><see langword="true"/> if the box is known; otherwise, <see langword="false"/>.</returns>
    public bool TryGetStrokeBox(int element, int key, SizeF viewport, out RectangleF bounds, out bool found)
    {
        if (this.strokeBoxes is not null
            && this.strokeBoxes.TryGetValue(element, out StrokeBox box)
            && box.Key == key
            && box.Viewport == viewport)
        {
            bounds = box.Bounds;
            found = box.Found;
            return true;
        }

        bounds = default;
        found = false;
        return false;
    }

    /// <summary>
    /// Records the stroke box of a shape for a style key and a viewport.
    /// </summary>
    /// <param name="element">The element index.</param>
    /// <param name="key">The style key, not 0.</param>
    /// <param name="viewport">The viewport.</param>
    /// <param name="bounds">The box.</param>
    /// <param name="found">Whether the shape has a box.</param>
    public void SetStrokeBox(int element, int key, SizeF viewport, RectangleF bounds, bool found)
    {
        this.strokeBoxes ??= [];
        this.strokeBoxes[element] = new StrokeBox(key, viewport, bounds, found);
    }

    /// <summary>
    /// Returns the box of a group that was computed for the same style key, viewport, and depth, and charges the
    /// substitution budget and the table of math functions as computing it again would.
    /// </summary>
    /// <remarks>
    /// The box of a group is a function of the element, its style, the viewport, and the depth (the limit of the nesting
    /// depth applies to its descendants); the key names the style, and the styles of the descendants follow from it. A
    /// key exists only in the contexts of one place of the walk, so the chain of the references that the box query of a
    /// <c>use</c> descendant tests for cycles is the same at each request. Computing the box again computes the styles of
    /// the descendants again, and each of them charges the budget and adds to the table; the box takes their sum, as a
    /// kept style does (see <see cref="Compute"/>), and when the budget or the table does not cover it, the caller
    /// computes the box again.
    /// </remarks>
    /// <param name="stroke"><see langword="true"/> for the stroke box; <see langword="false"/> for the object bounding box.</param>
    /// <param name="element">The element index of the group.</param>
    /// <param name="key">The style key of the group, not 0.</param>
    /// <param name="viewport">The viewport.</param>
    /// <param name="depth">The depth of the context of the group.</param>
    /// <param name="bounds">When this method returns <see langword="true"/>, contains the box.</param>
    /// <param name="found">When this method returns <see langword="true"/>, contains whether the group has a box.</param>
    /// <returns><see langword="true"/> if the box is known; otherwise, <see langword="false"/>.</returns>
    public bool TryGetGroupBox(bool stroke, int element, int key, SizeF viewport, int depth, out RectangleF bounds, out bool found)
    {
        Dictionary<int, GroupBox>? boxes = stroke ? this.groupStrokeBoxes : this.groupObjectBoxes;
        if (boxes is not null
            && boxes.TryGetValue(element, out GroupBox box)
            && box.Key == key
            && box.Viewport == viewport
            && box.Depth == depth
            && this.context.SubstitutionCalcCount + box.CalcCount <= SvgCalcTable.MaxExpressions
            && this.context.Budget.TryChargeAll(box.Charge))
        {
            // The checks above make both additions fit, as in Compute.
            _ = box.CalcCount == 0 || this.context.SubstitutionCalc.TryAddAgain(box.CalcFirst, box.CalcCount);
            bounds = box.Bounds;
            found = box.Found;
            return true;
        }

        bounds = default;
        found = false;
        return false;
    }

    /// <summary>
    /// Records the box of a group for a style key, a viewport, and a depth, with what its computation charged, unless a
    /// charge or an addition could have failed during the computation.
    /// </summary>
    /// <param name="stroke"><see langword="true"/> for the stroke box; <see langword="false"/> for the object bounding box.</param>
    /// <param name="element">The element index of the group.</param>
    /// <param name="key">The style key of the group, not 0.</param>
    /// <param name="viewport">The viewport.</param>
    /// <param name="depth">The depth of the context of the group.</param>
    /// <param name="bounds">The box.</param>
    /// <param name="found">Whether the group has a box.</param>
    /// <param name="remaining">The characters that the budget covered before the computation.</param>
    /// <param name="calcFirst">The number of expressions in the table before the computation.</param>
    public void SetGroupBox(bool stroke, int element, int key, SizeF viewport, int depth, RectangleF bounds, bool found, long remaining, int calcFirst)
    {
        // The same rule as for a kept style: budget left and room in the table mean that nothing failed.
        SvgSubstitutionBudget budget = this.context.Budget;
        int calcCount = this.context.SubstitutionCalcCount - calcFirst;
        if (budget.Remaining <= 0 || calcFirst + calcCount >= SvgCalcTable.MaxExpressions)
        {
            return;
        }

        GroupBox box = new(key, viewport, depth, bounds, found, remaining - budget.Remaining, calcFirst, calcCount);
        if (stroke)
        {
            (this.groupStrokeBoxes ??= [])[element] = box;
        }
        else
        {
            (this.groupObjectBoxes ??= [])[element] = box;
        }
    }

    /// <summary>
    /// Drops the kept styles, shape keys, and boxes.
    /// </summary>
    public void Clear()
    {
        this.entries = null;
        this.keys = null;
        this.shapeKeys = null;
        this.strokeBoxes = null;
        this.groupObjectBoxes = null;
        this.groupStrokeBoxes = null;
    }

    /// <summary>
    /// A box of a group, with the style key, the viewport, and the depth that it was computed for, and what its
    /// computation charged.
    /// </summary>
    private readonly struct GroupBox
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="GroupBox"/> struct.
        /// </summary>
        /// <param name="key">The key of the style of the group.</param>
        /// <param name="viewport">The viewport.</param>
        /// <param name="depth">The depth of the context of the group.</param>
        /// <param name="bounds">The box.</param>
        /// <param name="found">Whether the group has a box.</param>
        /// <param name="charge">The characters that the computation charged to the substitution budget.</param>
        /// <param name="calcFirst">The position of the first expression that the computation added.</param>
        /// <param name="calcCount">The number of expressions that the computation added.</param>
        public GroupBox(int key, SizeF viewport, int depth, RectangleF bounds, bool found, long charge, int calcFirst, int calcCount)
        {
            this.Key = key;
            this.Viewport = viewport;
            this.Depth = depth;
            this.Bounds = bounds;
            this.Found = found;
            this.Charge = charge;
            this.CalcFirst = calcFirst;
            this.CalcCount = calcCount;
        }

        /// <summary>
        /// Gets the key of the style of the group.
        /// </summary>
        public int Key { get; }

        /// <summary>
        /// Gets the viewport.
        /// </summary>
        public SizeF Viewport { get; }

        /// <summary>
        /// Gets the depth of the context of the group.
        /// </summary>
        public int Depth { get; }

        /// <summary>
        /// Gets the box.
        /// </summary>
        public RectangleF Bounds { get; }

        /// <summary>
        /// Gets a value indicating whether the group has a box.
        /// </summary>
        public bool Found { get; }

        /// <summary>
        /// Gets the characters that the computation charged to the substitution budget.
        /// </summary>
        public long Charge { get; }

        /// <summary>
        /// Gets the position of the first expression that the computation added to the table of substituted math
        /// functions.
        /// </summary>
        public int CalcFirst { get; }

        /// <summary>
        /// Gets the number of expressions that the computation added.
        /// </summary>
        public int CalcCount { get; }
    }

    /// <summary>
    /// A stroke box of a shape, with the style key and the viewport that it was computed for.
    /// </summary>
    private readonly struct StrokeBox
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="StrokeBox"/> struct.
        /// </summary>
        /// <param name="key">The key of the style of the shape.</param>
        /// <param name="viewport">The viewport.</param>
        /// <param name="bounds">The box.</param>
        /// <param name="found">Whether the shape has a box.</param>
        public StrokeBox(int key, SizeF viewport, RectangleF bounds, bool found)
        {
            this.Key = key;
            this.Viewport = viewport;
            this.Bounds = bounds;
            this.Found = found;
        }

        /// <summary>
        /// Gets the key of the style of the shape.
        /// </summary>
        public int Key { get; }

        /// <summary>
        /// Gets the viewport.
        /// </summary>
        public SizeF Viewport { get; }

        /// <summary>
        /// Gets the box.
        /// </summary>
        public RectangleF Bounds { get; }

        /// <summary>
        /// Gets a value indicating whether the shape has a box.
        /// </summary>
        public bool Found { get; }
    }

    /// <summary>
    /// A kept style and what its computation cost.
    /// </summary>
    private sealed class Entry
    {
        /// <summary>
        /// Gets or sets the key of the parent style that the style was computed from.
        /// </summary>
        public int ParentKey { get; set; }

        /// <summary>
        /// Gets or sets the key of the style.
        /// </summary>
        public int Key { get; set; }

        /// <summary>
        /// Gets or sets the computed style.
        /// </summary>
        public SvgComputedStyle Style { get; set; }

        /// <summary>
        /// Gets or sets the characters that the computation charged to the substitution budget.
        /// </summary>
        public long Charge { get; set; }

        /// <summary>
        /// Gets or sets the position of the first expression that the computation added to the table of substituted math
        /// functions.
        /// </summary>
        public int CalcFirst { get; set; }

        /// <summary>
        /// Gets or sets the number of expressions that the computation added.
        /// </summary>
        public int CalcCount { get; set; }
    }
}
