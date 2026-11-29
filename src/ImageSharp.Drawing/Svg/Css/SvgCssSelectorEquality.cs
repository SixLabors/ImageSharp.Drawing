// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

using System.Runtime.InteropServices;

namespace SixLabors.ImageSharp.Drawing.Svg;

/// <summary>
/// Compares parts of the selectors of a completed <see cref="SvgStyleSheet"/> by structure, so that
/// <see cref="SvgCssMatcher"/> can share one memo or position table between equal parts of different rules.
/// </summary>
/// <remarks>
/// Two parts are equal when they match the same elements for the same reason: the same simple selectors in the same
/// order (kind, name, attribute test, An+B, and arguments), the same compounds, and the same combinators. Equal parts
/// written in another order count as different, which only loses a chance to share. The comparison recurses into the
/// arguments of functional pseudo-classes, whose nesting the parser bounds with
/// <see cref="SvgStyleSheet.MaxSelectorNesting"/>.
/// </remarks>
internal sealed class SvgCssSelectorEquality
{
    private readonly SvgStyleSheet sheet;

    /// <summary>
    /// Initializes a new instance of the <see cref="SvgCssSelectorEquality"/> class.
    /// </summary>
    /// <param name="sheet">The completed style sheet.</param>
    public SvgCssSelectorEquality(SvgStyleSheet sheet)
    {
        this.sheet = sheet;
        this.Arguments = new ArgumentComparer(this);
        this.Prefixes = new PrefixComparer(this);
    }

    /// <summary>
    /// Gets the comparer of the argument lists of functional pseudo-classes, by the index of the simple selector.
    /// </summary>
    public IEqualityComparer<int> Arguments { get; }

    /// <summary>
    /// Gets the comparer of ranges of compounds, as the first and the last compound index.
    /// </summary>
    public IEqualityComparer<(int First, int Last)> Prefixes { get; }

    /// <summary>
    /// Returns whether two argument lists are equal.
    /// </summary>
    /// <param name="a">The first functional selector.</param>
    /// <param name="b">The second functional selector.</param>
    /// <returns><see langword="true"/> if the lists are equal.</returns>
    private bool ArgumentsEqual(in SvgCssFunctionalSelector a, in SvgCssFunctionalSelector b)
    {
        if (a.ArgumentCount != b.ArgumentCount)
        {
            return false;
        }

        ReadOnlySpan<SvgCssComplexSelector> arguments = CollectionsMarshal.AsSpan(this.sheet.Arguments);
        for (int i = 0; i < a.ArgumentCount; i++)
        {
            SvgCssComplexSelector x = arguments[a.ArgumentStart + i];
            SvgCssComplexSelector y = arguments[b.ArgumentStart + i];
            if (x.CompoundCount != y.CompoundCount
                || !this.CompoundsEqual(x.CompoundStart, y.CompoundStart, x.CompoundCount))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Returns a hash of an argument list, consistent with <see cref="ArgumentsEqual"/>.
    /// </summary>
    /// <param name="functional">The functional selector.</param>
    /// <returns>The hash.</returns>
    private int HashArguments(in SvgCssFunctionalSelector functional)
    {
        HashCode hash = default;
        hash.Add(functional.ArgumentCount);
        ReadOnlySpan<SvgCssComplexSelector> arguments = CollectionsMarshal.AsSpan(this.sheet.Arguments);
        for (int i = 0; i < functional.ArgumentCount; i++)
        {
            SvgCssComplexSelector argument = arguments[functional.ArgumentStart + i];
            hash.Add(this.HashCompounds(argument.CompoundStart, argument.CompoundCount));
        }

        return hash.ToHashCode();
    }

    /// <summary>
    /// Returns whether two runs of compounds of the same length are equal.
    /// </summary>
    /// <param name="a">The first compound of the first run.</param>
    /// <param name="b">The first compound of the second run.</param>
    /// <param name="count">The number of compounds.</param>
    /// <returns><see langword="true"/> if the runs are equal.</returns>
    private bool CompoundsEqual(int a, int b, int count)
    {
        ReadOnlySpan<SvgCssCompoundSelector> compounds = CollectionsMarshal.AsSpan(this.sheet.Compounds);
        ReadOnlySpan<SvgCssSimpleSelector> simples = CollectionsMarshal.AsSpan(this.sheet.SimpleSelectors);
        for (int i = 0; i < count; i++)
        {
            SvgCssCompoundSelector x = compounds[a + i];
            SvgCssCompoundSelector y = compounds[b + i];
            if (x.Combinator != y.Combinator || x.SimpleCount != y.SimpleCount)
            {
                return false;
            }

            for (int k = 0; k < x.SimpleCount; k++)
            {
                if (!this.SimpleEqual(in simples[x.SimpleStart + k], in simples[y.SimpleStart + k]))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>
    /// Returns a hash of a run of compounds, consistent with <see cref="CompoundsEqual"/>.
    /// </summary>
    /// <param name="start">The first compound.</param>
    /// <param name="count">The number of compounds.</param>
    /// <returns>The hash.</returns>
    private int HashCompounds(int start, int count)
    {
        HashCode hash = default;
        ReadOnlySpan<SvgCssCompoundSelector> compounds = CollectionsMarshal.AsSpan(this.sheet.Compounds);
        ReadOnlySpan<SvgCssSimpleSelector> simples = CollectionsMarshal.AsSpan(this.sheet.SimpleSelectors);
        for (int i = 0; i < count; i++)
        {
            SvgCssCompoundSelector compound = compounds[start + i];
            hash.Add(compound.Combinator);
            hash.Add(compound.SimpleCount);
            for (int k = 0; k < compound.SimpleCount; k++)
            {
                ref readonly SvgCssSimpleSelector simple = ref simples[compound.SimpleStart + k];
                hash.Add(simple.Kind);
                hash.Add(simple.Name, StringComparer.Ordinal);
                if (IsFunctional(simple.Kind))
                {
                    ref readonly SvgCssFunctionalSelector functional = ref this.Functional(simple.Data);
                    hash.Add(functional.A);
                    hash.Add(functional.B);
                    hash.Add(this.HashArguments(in functional));
                }
            }
        }

        return hash.ToHashCode();
    }

    /// <summary>
    /// Returns whether two simple selectors are equal.
    /// </summary>
    /// <param name="x">The first simple selector.</param>
    /// <param name="y">The second simple selector.</param>
    /// <returns><see langword="true"/> if the selectors are equal.</returns>
    private bool SimpleEqual(in SvgCssSimpleSelector x, in SvgCssSimpleSelector y)
    {
        if (x.Kind != y.Kind || !string.Equals(x.Name, y.Name, StringComparison.Ordinal))
        {
            return false;
        }

        if (x.Kind == SvgCssSimpleSelectorKind.Attribute)
        {
            ReadOnlySpan<SvgCssAttributeSelector> tests = CollectionsMarshal.AsSpan(this.sheet.AttributeSelectors);
            ref readonly SvgCssAttributeSelector a = ref tests[x.Data];
            ref readonly SvgCssAttributeSelector b = ref tests[y.Data];
            return a.Operator == b.Operator
                && string.Equals(a.Value, b.Value, StringComparison.Ordinal)
                && a.IgnoreCase == b.IgnoreCase
                && a.AnyNamespace == b.AnyNamespace;
        }

        if (IsFunctional(x.Kind))
        {
            ref readonly SvgCssFunctionalSelector a = ref this.Functional(x.Data);
            ref readonly SvgCssFunctionalSelector b = ref this.Functional(y.Data);
            return a.A == b.A && a.B == b.B && a.IsComplex == b.IsComplex && this.ArgumentsEqual(in a, in b);
        }

        // The other kinds keep everything they match in the kind and the name.
        return true;
    }

    /// <summary>
    /// Gets a functional selector of the sheet.
    /// </summary>
    /// <param name="data">The index of the functional selector.</param>
    /// <returns>The functional selector.</returns>
    private ref readonly SvgCssFunctionalSelector Functional(int data)
        => ref CollectionsMarshal.AsSpan(this.sheet.FunctionalSelectors)[data];

    /// <summary>
    /// Returns whether a kind of simple selector keeps its data in <see cref="SvgStyleSheet.FunctionalSelectors"/>.
    /// </summary>
    /// <param name="kind">The kind.</param>
    /// <returns><see langword="true"/> for the functional pseudo-classes.</returns>
    private static bool IsFunctional(SvgCssSimpleSelectorKind kind)
        => kind is SvgCssSimpleSelectorKind.NthChild
            or SvgCssSimpleSelectorKind.NthLastChild
            or SvgCssSimpleSelectorKind.NthOfType
            or SvgCssSimpleSelectorKind.NthLastOfType
            or SvgCssSimpleSelectorKind.Not
            or SvgCssSimpleSelectorKind.Is
            or SvgCssSimpleSelectorKind.Where;

    /// <summary>
    /// Compares the argument lists of functional pseudo-classes by the index of the simple selector.
    /// </summary>
    private sealed class ArgumentComparer : IEqualityComparer<int>
    {
        private readonly SvgCssSelectorEquality owner;

        /// <summary>
        /// Initializes a new instance of the <see cref="ArgumentComparer"/> class.
        /// </summary>
        /// <param name="owner">The equality of the sheet.</param>
        public ArgumentComparer(SvgCssSelectorEquality owner) => this.owner = owner;

        /// <inheritdoc/>
        public bool Equals(int x, int y)
        {
            ReadOnlySpan<SvgCssSimpleSelector> simples = CollectionsMarshal.AsSpan(this.owner.sheet.SimpleSelectors);
            return x == y || this.owner.ArgumentsEqual(in this.owner.Functional(simples[x].Data), in this.owner.Functional(simples[y].Data));
        }

        /// <inheritdoc/>
        public int GetHashCode(int obj)
            => this.owner.HashArguments(in this.owner.Functional(CollectionsMarshal.AsSpan(this.owner.sheet.SimpleSelectors)[obj].Data));
    }

    /// <summary>
    /// Compares ranges of compounds.
    /// </summary>
    private sealed class PrefixComparer : IEqualityComparer<(int First, int Last)>
    {
        private readonly SvgCssSelectorEquality owner;

        /// <summary>
        /// Initializes a new instance of the <see cref="PrefixComparer"/> class.
        /// </summary>
        /// <param name="owner">The equality of the sheet.</param>
        public PrefixComparer(SvgCssSelectorEquality owner) => this.owner = owner;

        /// <inheritdoc/>
        public bool Equals((int First, int Last) x, (int First, int Last) y)
            => x == y || (x.Last - x.First == y.Last - y.First && this.owner.CompoundsEqual(x.First, y.First, x.Last - x.First + 1));

        /// <inheritdoc/>
        public int GetHashCode((int First, int Last) obj) => this.owner.HashCompounds(obj.First, obj.Last - obj.First + 1);
    }
}
