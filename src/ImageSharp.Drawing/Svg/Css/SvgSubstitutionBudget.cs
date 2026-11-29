// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

namespace SixLabors.ImageSharp.Drawing.Svg;

/// <summary>
/// The number of characters that <c>var()</c> substitution may still produce for one document.
/// </summary>
/// <remarks>
/// Each substituted value is bounded by <see cref="SvgVariableSubstitution.MaxValueLength"/>, but a document can declare
/// many custom properties and the resolve stage computes the style of each <c>use</c> instance again. The budget bounds
/// the total: once it is spent, every further substitution fails, which makes its declaration invalid at computed-value
/// time. It is not thread-safe; the resolve stage is single-threaded.
/// </remarks>
internal sealed class SvgSubstitutionBudget
{
    /// <summary>
    /// The number of characters that the substitutions of one document may produce in total.
    /// </summary>
    public const long MaxCharacters = 16L * 1024 * 1024;

    private long remaining = MaxCharacters;

    /// <summary>
    /// Gets the number of characters that the budget still covers. It is 0 once a charge has failed.
    /// </summary>
    public long Remaining => this.remaining;

    /// <summary>
    /// Charges the characters of several substitutions at once, when the budget covers all of them.
    /// </summary>
    /// <remarks>
    /// A sequence of charges that <see cref="TryCharge(int)"/> makes all succeed exactly when their sum is at most
    /// <see cref="Remaining"/>, and then leave the budget where this call leaves it. On failure this call changes nothing,
    /// so the caller can make the charges one by one instead and fail at the same charge as they would.
    /// </remarks>
    /// <param name="count">The sum of the characters.</param>
    /// <returns><see langword="true"/> if the budget covered them and was charged; otherwise, <see langword="false"/>.</returns>
    public bool TryChargeAll(long count)
    {
        if (count > this.remaining)
        {
            return false;
        }

        this.remaining -= count;
        return true;
    }

    /// <summary>
    /// Charges characters to the budget.
    /// </summary>
    /// <param name="count">The number of characters.</param>
    /// <returns><see langword="true"/> if the budget covered them; otherwise, <see langword="false"/>.</returns>
    public bool TryCharge(int count)
    {
        if (count > this.remaining)
        {
            this.remaining = 0;
            return false;
        }

        this.remaining -= count;
        return true;
    }
}
