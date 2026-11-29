# SVG Rendering: Register of Decisions

Date: 28 November 2026. State of the code: commit `80aa272` of the SVG branch of the fork.

This register lists the choices that the SVG work made without an answer from the user. On 28 November 2026 the user asked for these choices to be written down and kept, so that they can be revisited later. So every choice in Part A stays as implemented. Each entry stands alone: it says what was decided, why, what the other option would change, where the choice lives in the code and the tests, and what to check to reverse it. A later session can revisit one entry without the others.

The register has three parts:

- **Part A**: choices that the assistant made where the user was asked, or should have been asked, and gave no answer. Each entry has a stable identifier (D1, D2, ...). Identifiers are not reused.
- **Part B**: improvements that were proposed and not built.
- **Part C**: defects of upstream code that are tracked as issues in the fork, and what the SVG code does around each one.

Sources: `SVG_DESIGN.md` (the section numbers below refer to it), the code under `src/ImageSharp.Drawing/Svg/` and the tests under `tests/ImageSharp.Drawing.Tests/Svg/`, the reports that the assistant gave the user, and the answers of the user. "Not analysed" means that no source states the effect; it was not estimated for this register. A sentence marked "(inference)" is a reading of the sources, not a statement of them.

## Part A: Choices Made Without an Answer from the User

The status of every entry in this part is "chosen by the assistant, not confirmed by the user". The status field gives the date of the choice, or of the report that named it, where the sources give it.

### General rule

#### D1. The rule for open rendering choices

- **Question**: when the specifications leave a rendering case open, or when the specification and the browsers disagree, which behaviour does the renderer follow?
- **Choice**: the specification first; where the specification leaves a choice, the rendered output of Chromium (the oracle in `tests/SvgTools/`, used as a black box). `SVG_DESIGN.md` 15.1 and 16.1 describe the rule.
- **Reason**: the user asked on 25 November 2026 to follow what Skia and NetVips do, about the corners of rounded rectangles. The plans of the work had already chosen Chromium as the oracle for new reference images. Chromium renders the whole feature set, and its output can be produced for every test document; Svg.Skia and librsvg do not render all of it (section 4.2).
- **Alternative**: decide open cases by the output of Svg.Skia and NetVips (librsvg). Where those two disagree with each other or do not support a feature, a further rule would be needed. The effect on output and on the conformance count is not analysed.
- **Where**: code comments that say "as Chromium" or "as in Chromium" throughout `src/ImageSharp.Drawing/Svg/`; the tables of `SVG_DESIGN.md` 16.4 and 17.4.
- **To revisit**: confirm or replace the rule. Each later entry of this part that says "as Chromium" would then need a check against the new rule. Not analysed further.
- **Status**: chosen by the assistant, not confirmed by the user. The rule is in the plans from 25 November 2026. The reports to the user referred to it as "your rule" (inference: the assistant read the user's words about rounded corners as a general rule; the user did not object, and did not confirm it).

### Text (phase 3)

#### D2. `baseline-shift` on the `text` element

- **Question**: does `baseline-shift` apply when it is set on the `text` element itself?
- **Choice**: no. The shift adds up through the spans of a cluster, and the span of the `text` element is skipped.
- **Reason**: the specification applies the property to `tspan` and `textPath` only, not to `text`; resvg and the resvg suite follow that. Chromium applies it.
- **Alternative**: apply it as Chromium does. The change in conformance tests is not analysed.
- **Where**: `src/ImageSharp.Drawing/Svg/Text/SvgTextPositioner.Baselines.cs` (`ApplyBaselineShift`: "span 0 is the text element, where the property does not apply"); `SVG_DESIGN.md` 15.1.
- **To revisit**: include span 0 in the sum; run `SvgTextTests` and the text category of `SvgResvgConformanceTests`. Not analysed further.
- **Status**: chosen by the assistant, not confirmed by the user; reported on 26 November 2026 ("Tell me if you want Chromium's behaviour for any of them"), no answer.

#### D3. Paint and metrics of text decorations

- **Question**: which paint does an underline, overline, or line-through take, and how thick is it?
- **Choice**: each line takes the fill and stroke of the nearest span that sets the line (SVG 1.1 section 10.12). Position and thickness come from the metrics of the primary font of the span (`UnderlinePosition`, `UnderlineThickness`, `StrikeoutPosition`, `StrikeoutSize`; the overline on the ascent with the underline thickness), as resvg does. Lines are solid; `text-decoration-color` is not used.
- **Reason**: SVG 1.1 defines the paint rule, and resvg and the resvg suite follow it. Chromium paints every line of a fragment with the paint of the innermost span that sets any line, uses a thickness of a tenth of the font size, and puts the line-through at a third of the ascent.
- **Alternative**: Chromium's paint rule and metrics. The change in conformance tests is not analysed.
- **Where**: `src/ImageSharp.Drawing/Svg/Resolve/SvgResolver.TextDecorations.cs` (class remarks and `GetDecorationMetrics`); `SVG_DESIGN.md` 15.1 and 15.5.
- **To revisit**: change the paint lookup and `GetDecorationMetrics`; the reference images of the decoration feature tests and the TextDecorations benchmark document would change. Not analysed further.
- **Status**: chosen by the assistant, not confirmed by the user; reported on 26 November 2026, no answer.

#### D4. The `kerning` property

- **Question**: what does the SVG 1.1 `kerning` property do?
- **Choice**: a length value turns kerning off, as SVG 1.1 defines it. A `kerning` length adds no spacing (15.5).
- **Reason**: SVG 1.1 defines the property; SVG 2 removed it. Chromium, Firefox, and Safari ignore it.
- **Alternative**: ignore the property, as the browsers do.
- **Where**: `src/ImageSharp.Drawing/Svg/Text/SvgTextShaper.Features.cs` (`style.Kerning.IsSpecified` sets `KerningMode.None`); `SVG_DESIGN.md` 15.5.
- **To revisit**: remove the condition on `style.Kerning`; run `SvgTextTests` and the text conformance tests. Not analysed further.
- **Status**: chosen by the assistant, not confirmed by the user; reported on 26 November 2026, no answer.

#### D5. `tref` renders

- **Question**: does `tref` render?
- **Choice**: yes. A `tref` adds the character data of the `text` element that it references in the same document, as resvg does.
- **Reason**: the phase 3 plan said to follow Chromium (no rendering) unless support was cheap, and to report the choice. SVG 1.1 and resvg render it; the cost was small.
- **Alternative**: ignore `tref`, as SVG 2 and Chromium do. That removes `SvgTextCharacters.Tref.cs` and its limit test.
- **Where**: `src/ImageSharp.Drawing/Svg/Text/SvgTextCharacters.Tref.cs`, the `Tref` cases of `src/ImageSharp.Drawing/Svg/Parsing/SvgReader.cs`; `SvgTextHostileDocumentTests.TrefFanOut_StopsAtTheCharacterLimit`; `SVG_DESIGN.md` 15.1 and 15.2 (1 to 3 text tests fail on `tref`).
- **To revisit**: drop the `tref` characters; the `tref` tests of the resvg suite would change state. Which ones pass today is not analysed here.
- **Status**: chosen by the assistant, not confirmed by the user; listed among the "older choices I made that you never confirmed" on 28 November 2026.

#### D6. Text on a path follows Chromium where SVG 2 allows more

- **Question**: what may `textPath` reference, and do `method`, `spacing`, and closed paths act?
- **Choice**: only `path` elements and the `path` attribute; `method` and `spacing` have no effect; text does not wrap around a closed path. This follows Chromium.
- **Reason**: SVG 2 also allows basic shapes and defines `method` and `spacing`, but no browser renders those (17.8: "Text on basic shapes ... no browser renders it").
- **Alternative**: the SVG 2 rules. This is the opposite direction to D2 to D4, where the specification won over Chromium (inference: here the plan treated a feature that no browser renders as out of scope).
- **Where**: `src/ImageSharp.Drawing/Svg/Text/SvgTextPaths.OnPath.cs` (class remarks); `SVG_DESIGN.md` 15.1, 15.5, 17.8.
- **To revisit**: not analysed.
- **Status**: chosen by the assistant, not confirmed by the user; reported on 26 November 2026 ("T2 follows Chromium where the plan said otherwise"), no answer.

#### D7. Language matching of `systemLanguage` and its default

- **Question**: how does `systemLanguage` match the languages of the load options, and what is the default language?
- **Choice**: a tag matches when it is equal to an entry or starts with the entry followed by `-`, in both directions (`en` matches `en-US`, and `en-US` matches `en`). The default of `SvgLoadOptions.Languages` is `en`, not the culture of the machine.
- **Reason**: the stricter one-way rule broke two tests that passed before. A fixed default gives the same output on every machine.
- **Alternative**: one-way prefix matching; or a default from the current culture.
- **Where**: `src/ImageSharp.Drawing/Svg/SvgLoadOptions.cs` (`Languages`), `src/ImageSharp.Drawing/Svg/Parsing/SvgConditionalAttributes.cs`; `SVG_DESIGN.md` 4.2 (`switch`).
- **To revisit**: change the match; the two tests named in the phase 2 report would fail again (their names are not in the sources read for this register).
- **Status**: chosen by the assistant, not confirmed by the user; reported on 25 November 2026 ("One behaviour differs from the plan"), no answer.

### Filters (phase 4)

#### D8. A filter list has at most 32 entries

- **Question**: how long may a `filter` list be?
- **Choice**: a list of more than 32 entries does not draw the element. The limit is an internal constant, not a property of `SvgLimits`.
- **Reason**: before the cap, a list of 400 entries took 99 s. No real document comes near 32 entries, and the other bounds on primitive parameters are constants too (16.5).
- **Alternative**: a higher cap, or a public property in `SvgLimits` (new public API).
- **Where**: `src/ImageSharp.Drawing/Svg/Filters/SvgResolver.Filter.cs` (`MaxFilterListEntries`); `SvgFilterHostileDocumentTests` (a list of 20,000 entries); `SVG_DESIGN.md` 16.5.
- **To revisit**: change the constant; check that the hostile document test still finishes within its growth bound. No conformance test is known to depend on it (not analysed).
- **Status**: chosen by the assistant, not confirmed by the user; reported on 26 November 2026 ("Two limits were added without asking; say if you want them changed"), no answer.

#### D9. A convolution kernel has at most 256 entries

- **Question**: how large may an `feConvolveMatrix` kernel be?
- **Choice**: a valid kernel of more than 256 entries (16 × 16) gives transparent black.
- **Reason**: it bounds the work at 256 multiply-adds of four channels per output pixel; the phase 4 report gives 256 as the limit observed in the Chromium output.
- **Alternative**: a larger bound, or a bound on pixels times kernel entries.
- **Where**: `src/ImageSharp.Drawing/Svg/Filters/SvgFeConvolveMatrix.cs` (`MaxKernelEntries`); `SvgFilterHostileDocumentTests` (the 16 × 16 kernel case); `SVG_DESIGN.md` 16.5.
- **To revisit**: change the constant; run `SvgFilterHostileDocumentTests` and the `filters/feConvolveMatrix` conformance tests. Not analysed further.
- **Status**: chosen by the assistant, not confirmed by the user; reported on 26 November 2026, no answer.

#### D10. An `feImage` reference cycle

- **Question**: what happens when an `feImage` reference closes a cycle?
- **Choice**: the element that closes the cycle is dropped, as the resvg references show.
- **Reason**: reference cycles are errors in SVG, and Filter Effects 1 does not define the result. The phase 4 report said that "by your rule this should arguably be Chromium's behaviour". Chromium renders the content (32,041 to 90,000 mismatched pixels).
- **Alternative**: render as Chromium does: −3 passing tests (16.4).
- **Where**: `src/ImageSharp.Drawing/Svg/Filters/SvgFeImage.cs` and the cycle checks of the resolve stage; `SVG_DESIGN.md` 16.4 (row "An `feImage` cycle drops the element that closes it").
- **To revisit**: three passing `feImage` tests would fail (16.4).
- **Status**: the user decided on 26 November 2026 to keep the specification for the phase 4 filter rules. This rule is listed in the same table, but the specification does not settle it, so it is not clear that the decision covers it (inference). Listed here so that it can be confirmed.

#### D11. `feTurbulence` from the W3C reference code

- **Question**: may the turbulence code follow the reference code of the W3C specifications, and which version of it?
- **Choice**: the random number generator, the lattice setup, the noise function, and the turbulence function follow the reference code of Filter Effects 1, translated to C# and changed to compute four channels at a time. The gradient setup follows the reference code of SVG 1.1 (every vector normalized), not the newer code of Filter Effects 1 (a new gradient when a vector is longer than 1), and keeps the guard of the newer code against a zero vector. `THIRD-PARTY-NOTICES` carries a W3C notice that names both specifications.
- **Reason**: the reference code defines the output, so it cannot be rewritten from the text alone. With the SVG 1.1 table every turbulence render of the suite matches the Chromium oracle within one or two 8-bit levels; with the newer table the noise is a different pattern.
- **Alternative**: the setup of Filter Effects 1; the output of every turbulence test and of the FilterChain benchmark document would change (not analysed further).
- **Where**: `src/ImageSharp.Drawing/Svg/Filters/SvgFeTurbulence.cs` (class remarks); `THIRD-PARTY-NOTICES` (section "W3C specifications"); `SVG_DESIGN.md` 16.1.
- **To revisit**: unresolved: SVG 1.1 was published under the older W3C document license, and the notice links the current W3C software and document license. Whether the terms of SVG 1.1 permit this use was not checked. The user's decision on Chromium-derived code did not cover W3C reference code.
- **Status**: chosen by the assistant, not confirmed by the user; reported on 26 November 2026 ("check that if the exact terms matter to you"), no answer.

#### D12. Color conversions from the CSS Color 4 sample code

- **Question**: may the conversions between CSS color spaces follow the sample code of CSS Color 4?
- **Choice**: yes. The white points, the conversion matrices, and the transfer functions follow the sample code, translated to C#, with a W3C notice in `THIRD-PARTY-NOTICES`.
- **Reason**: the sample code defines the values; the W3C software license asks only for the notice.
- **Alternative**: derive the conversions from the text of the specification; whether that gives the same values is not analysed.
- **Where**: `src/ImageSharp.Drawing/Svg/Parsing/SvgCssColor.cs`; `THIRD-PARTY-NOTICES`.
- **To revisit**: not analysed.
- **Status**: chosen by the assistant, not confirmed by the user; reported on 26 November 2026 as a license note, without a question.

### Phase 5: the specification against Chromium (`SVG_DESIGN.md` 17.4)

The rows of 17.4 that the user decided are not entries of this part. Of the other rows, these are not entries: `font-feature-settings` with a value above 1 and `"calt" 0` are limits of SixLabors.Fonts (Part C, issue 10); `currentColor` inside `color-mix()` is a known gap (17.7); `Identify` went with the decoder. Each entry below is one row; "Fail" and "If changed" are the counts of 17.4, which are 0 for every row here, so no conformance test changes state for any of them.

#### D13. `ch`

- **Question**: is `ch` the exact advance of "0" or a rounded one?
- **Choice**: the exact advance. Chromium rounds to whole pixels (10ch of Open Sans at 20px is 110px there, 114.4px here).
- **Reason**: CSS Values 4 defines the advance; the reference image of `shapes/rect/ch-values` has the exact length.
- **Alternative**: round as Chromium; `shapes/rect/ch-values` would likely fail (inference from 17.2).
- **Where**: the `ch` conversion (`SvgUnitBasis.WithFont` callers, 17.7); `SVG_DESIGN.md` 17.4.
- **To revisit**: not analysed.
- **Status**: chosen by the assistant, not confirmed by the user; 26 November 2026.

#### D14. `rec2020` in `color()`

- **Question**: which transfer curve does `rec2020` use?
- **Choice**: the power 2.4 of the CSS Color 4 sample code. Chromium uses another curve: `color(rec2020 0.5 0.3 0.2)` is (163, 83, 61) there and (144, 56, 32) here.
- **Reason**: the specification.
- **Alternative**: Chromium's curve.
- **Where**: `src/ImageSharp.Drawing/Svg/Parsing/SvgCssColor.cs`, `src/ImageSharp.Drawing/Svg/Parsing/SvgColorSpace.cs`; `SVG_DESIGN.md` 17.4.
- **To revisit**: the color tests of phase 5; not analysed further.
- **Status**: chosen by the assistant, not confirmed by the user; 26 November 2026.

#### D15. Gradient interpolation of the new color functions

- **Question**: in which space do gradient stops given with `oklch()` and the other new functions interpolate?
- **Choice**: sRGB, for every color. Chromium uses Oklab (an `oklch()` gradient differs by up to 24 levels in the middle).
- **Reason**: SVG 2 and `color-interpolation` define sRGB.
- **Alternative**: Oklab for non-legacy colors.
- **Where**: the gradient paint of the resolve stage; `SVG_DESIGN.md` 17.4 and 17.7.
- **To revisit**: the cross-feature document with new colors in gradient stops (`SvgCrossFeatureRenderTests`) would change. Not analysed further.
- **Status**: chosen by the assistant, not confirmed by the user; 26 November 2026.

#### D16. Division by zero in `calc()`

- **Question**: what does a `calc()` that divides by zero give?
- **Choice**: the declaration is dropped (a result that is not finite is refused), so the attribute applies.
- **Reason**: 17.4 records the rule without a reason. CSS Values 4 gives infinity, clamped to the range of the property; Chromium gives the largest width it supports. So this rule follows neither the specification nor Chromium.
- **Alternative**: clamp infinity to the range of the property, as the specification says.
- **Where**: `src/ImageSharp.Drawing/Svg/Parsing/SvgCalc.cs` (`TryNarrow`); `SVG_DESIGN.md` 17.4.
- **To revisit**: the math function tests of phase 5. Not analysed further.
- **Status**: chosen by the assistant, not confirmed by the user; reported on 26 November 2026, no answer.

#### D17. `hsl()` saturation above 100%

- **Question**: is a saturation above 100% clamped?
- **Choice**: yes. Chromium does the same for the cases checked.
- **Reason**: CSS Color 4.
- **Alternative**: none known; the specification and Chromium agree.
- **Where**: the color parser under `src/ImageSharp.Drawing/Svg/Parsing/`; `SVG_DESIGN.md` 17.4.
- **To revisit**: not analysed.
- **Status**: chosen by the assistant, not confirmed by the user; 26 November 2026.

#### D18. `:lang()`

- **Question**: which form of `:lang()` is supported?
- **Choice**: Selectors 4: lists, quoted ranges, wildcards, and extended filtering (`de-DE` matches `de-Latn-DE`). Chromium has the Level 3 form only; both agree on every Level 3 selector.
- **Reason**: the specification.
- **Alternative**: the Level 3 form.
- **Where**: `src/ImageSharp.Drawing/Svg/Css/SvgCssLanguageRanges.cs`; `SVG_DESIGN.md` 17.4.
- **To revisit**: not analysed.
- **Status**: chosen by the assistant, not confirmed by the user; 26 November 2026.

#### D19. `pathLength="0"` with a pattern that starts with a zero dash

- **Question**: what draws?
- **Choice**: as SVG 2: every distance but 0 becomes infinite, so only the caps of the zero dash draw. Chromium draws a solid stroke.
- **Reason**: the specification.
- **Alternative**: a solid stroke, as Chromium.
- **Where**: `src/ImageSharp.Drawing/Svg/Resolve/SvgResolver.PathLength.cs`; `SVG_DESIGN.md` 17.4.
- **To revisit**: not analysed.
- **Status**: chosen by the assistant, not confirmed by the user; 26 November 2026.

#### D20. `pathLength` with an infinite dash offset

- **Question**: what draws?
- **Choice**: the pattern is ignored, as Chromium does.
- **Reason**: the result is undefined, so the rule of D1 applies.
- **Alternative**: not stated in the sources.
- **Where**: `src/ImageSharp.Drawing/Svg/Resolve/SvgResolver.PathLength.cs`; `SVG_DESIGN.md` 17.4.
- **To revisit**: not analysed.
- **Status**: chosen by the assistant, not confirmed by the user; 26 November 2026.

#### D21. `pathLength` that is not a number

- **Question**: what does an invalid `pathLength` do?
- **Choice**: nothing; an invalid attribute has no effect (SVG 2). Chromium treats it as zero.
- **Reason**: the specification.
- **Alternative**: treat it as zero, as Chromium.
- **Where**: the `pathLength` parsing in `src/ImageSharp.Drawing/Svg/Parsing/SvgReader.cs`; `SVG_DESIGN.md` 17.4.
- **To revisit**: not analysed.
- **Status**: chosen by the assistant, not confirmed by the user; 26 November 2026.

#### D22. `image-rendering="optimizeSpeed"`

- **Question**: how does an `image` with `optimizeSpeed` sample?
- **Choice**: nearest neighbor, as `crisp-edges` (CSS Images 3). Chromium samples smoothly.
- **Reason**: the specification.
- **Alternative**: smooth sampling, as Chromium.
- **Where**: `src/ImageSharp.Drawing/Svg/Css/SvgImageRendering.cs`, `src/ImageSharp.Drawing/Svg/Css/SvgPropertyParser.cs`, and the `image` paint; `SVG_DESIGN.md` 17.4.
- **To revisit**: not analysed.
- **Status**: chosen by the assistant, not confirmed by the user; 26 November 2026.

#### D23. Default reference box of a basic shape in `clip-path`

- **Question**: which box does a basic shape use when none is named?
- **Choice**: the stroke box (CSS Masking: `border-box`, which is the stroke box on SVG elements). Chromium uses the stroke box too. The phase 5 plan had named the object bounding box.
- **Reason**: the specification and Chromium agree.
- **Alternative**: the object bounding box, as the plan said.
- **Where**: `src/ImageSharp.Drawing/Svg/Resolve/SvgResolver.ClipShape.cs`, `src/ImageSharp.Drawing/Svg/Css/SvgGeometryBox.cs`; `SVG_DESIGN.md` 17.4.
- **To revisit**: not analysed.
- **Status**: chosen by the assistant, not confirmed by the user; 26 November 2026.

#### D24. A basic shape with `stroke-box` on a `clipPath` element

- **Question**: which element's box does `stroke-box` mean when the shape is set on a `clipPath` element?
- **Choice**: as Chromium: the fill box of the clipped element, also when it has a stroke.
- **Reason**: 17.4 gives the Chromium output; CSS Masking says the box of the element that the clip applies to (inference: the stroke box would follow from the specification, so this row follows Chromium against it; the sources do not give the reason).
- **Alternative**: the stroke box of the clipped element.
- **Where**: `src/ImageSharp.Drawing/Svg/Resolve/SvgResolver.ClipShape.cs`; `SVG_DESIGN.md` 17.4.
- **To revisit**: not analysed.
- **Status**: chosen by the assistant, not confirmed by the user; 26 November 2026.

#### D25. `light-dark()`

- **Question**: which color does `light-dark()` give?
- **Choice**: the first (light) color. The load options have no color scheme; the Chromium oracle renders an SVG document as an image and gives the light color.
- **Reason**: CSS Color 5 selects by the color scheme, and there is none.
- **Alternative**: a color scheme option on `SvgLoadOptions` (new public API).
- **Where**: `src/ImageSharp.Drawing/Svg/Parsing/SvgColorParser.Css4.cs`; `SVG_DESIGN.md` 17.4.
- **To revisit**: not analysed.
- **Status**: chosen by the assistant, not confirmed by the user; 26 November 2026.

#### D26. Math functions in text position lists

- **Question**: are `calc()` and the other math functions accepted in `x`, `y`, `dx`, `dy`, and `rotate` lists of text?
- **Choice**: no.
- **Reason**: CSS Values 4 does not cover SVG number lists. Chromium accepts a function without spaces (`calc(10px)`), not `calc(100px + 10px)` or `max(5px, 10px)`.
- **Alternative**: accept them in some form.
- **Where**: the position list parsing in `src/ImageSharp.Drawing/Svg/Parsing/SvgReader.cs`; `SVG_DESIGN.md` 17.4 and 17.7.
- **To revisit**: not analysed.
- **Status**: chosen by the assistant, not confirmed by the user; 26 November 2026.

### Shapes and reference images (phase 2)

#### D27. Two reference images replaced after the gradient change

- **Question**: may the reference images that change because of the unassociated gradient interpolation be replaced?
- **Choice**: `fluent-moose` and `fluent-soft-ice-cream` were replaced after a comparison with the Chromium oracle: 0.366% → 0.193% and 0.124% → 0.098% from the oracle. (`root-stretch` changed by the corner decision, which the user made.)
- **Reason**: the user ordered the gradient change, with a public option for it; the new images are closer to Chromium.
- **Alternative**: revert the two images; then the gradient change would fail those two tests.
- **Where**: `tests/Images/ReferenceOutput/Svg/SvgRenderTests/DrawSvg_Corpus_fluent-moose.png`, `DrawSvg_Corpus_fluent-soft-ice-cream.png`; `SVG_DESIGN.md` 14.
- **To revisit**: nothing to do unless the user wants the old images; the report said "say if you want those reverted".
- **Status**: chosen by the assistant, not confirmed by the user; 25 November 2026. The user's order of the gradient change implies the new images (inference), so this entry is unlikely to be reversed.

#### D28. Core rounded rectangles and path arcs stay unchanged

- **Question**: should the core `RoundedRectanglePolygon` and the arcs of SVG path data (`A` commands), which flatten once in their own space, be fixed in core code?
- **Choice**: no core change. SVG `rect` builds its corners from cubic curves; path data arcs still go through `ArcLineSegment` and can look polygonal when a small shape is scaled up.
- **Reason**: the report of 25 November 2026 said "that is a core change for you to decide". Later the defect was filed in the fork (Part C, issue 3), following the user's instruction to file upstream defects there.
- **Alternative**: convert arcs of path data to cubic curves in the SVG code, or fix `ArcLineSegment` in core.
- **Where**: `src/ImageSharp.Drawing/Svg/Resolve/SvgResolver.cs` (`CreateRect`); `SVG_DESIGN.md` 14.3.
- **To revisit**: a change of the arcs would change the reference images of documents with arcs; not analysed.
- **Status**: chosen by the assistant, not confirmed by the user; asked on 25 November 2026, no answer. The fork issue tracks the core part.

### Phase 6 and Upstream Sync 1

#### D29. The curve bounds trade-off of package Z2

- **Question**: may curve flattening change so that a render at scale 1 costs more, when every other scale and every load costs less?
- **Choice**: kept. The bounds of a cubic segment come from a flattening at scale 1 that keeps no array, unless the cached flattening is at scale 1. A render at another scale now flattens each curve once instead of twice; a render at scale 1 flattens twice where it flattened once.
- **Reason**: the load keeps no flattening per curve: load and render of the Tiger at 1000 pixels allocates 6.80 → 4.01 MB, Paris 428.7 → 364.0 MB (19.1). `DrawBeziers`, a non-SVG benchmark at scale 1, measured +2.4 ± 6.7%, not separated.
- **Alternative**: keep the flattening of the bounds pass in the cache: scale-1 renders flatten once again, and loads allocate as before.
- **Where**: `src/ImageSharp.Drawing/CubicBezierLineSegment.cs` (`Bounds`), `FlattenedPointBuilder`; `SVG_DESIGN.md` 19.1 item 4.
- **To revisit**: run `DrawBeziers` and the load and render benchmarks of Tiger and Paris before and after. No pixel changes either way (19.1).
- **Status**: chosen by the assistant, not confirmed by the user; reported on 27 November 2026 ("One trade-off in core code"); listed as unconfirmed on 28 November 2026.

#### D30. The clear in the render benchmark

- **Question**: should `RenderSvg` clear the target area of each document before it draws it?
- **Choice**: it clears, for ImageSharp.Drawing (`canvas.Clear` with a transparent brush) and for Svg.Skia (`SKCanvas.Clear`). The Icons entry has 40 documents, so one operation clears the canvas 40 times.
- **Reason**: both renderers do the same work, and a render must not draw over the previous one. Measured before the fast clear of Z3 (Icons, 1000 pixels): one thread 113.7 ms with the clear, 28.6 ms without; Svg.Skia 13.9 and 7.2 ms (19.1).
- **Alternative**: draw without the clear, or clear once per operation. Every `RenderSvg` cell of sections 19 to 21 would change; `LoadAndRenderSvg` draws into a new image and is not affected.
- **Where**: `tests/ImageSharp.Drawing.Benchmarks/Svg/RenderSvg.cs` (`DrawImageSharp` and the Svg.Skia method), `tests/ImageSharp.Drawing.Benchmarks/Svg/SvgInvocationCurve.cs`; `SVG_DESIGN.md` 19.1 ("The clear in the render benchmark") and 19.2 item 1.
- **To revisit**: change both renderer methods together, then measure the render cells again.
- **Status**: chosen by the assistant, not confirmed by the user. The finding was reported on 27 November 2026 without a question; no answer is recorded.

#### D31. `Fill(Pen, IPath)` only for transforms that do not enlarge

- **Question**: should the emitter use `DrawingCanvas.Fill(Pen, IPath)`, which the upstream owner added, for every stroke under a non-conformal transform?
- **Choice**: only when the largest scale of the transform is at most 1. An enlarging transform keeps the emitter's own outline, built in a copy of user space scaled by the largest scale. `vector-effect: non-scaling-stroke` keeps its outline in host space.
- **Reason**: under an enlarging transform `Fill(Pen, IPath)` shows its flattening: round caps and joins become polygonal (the probe of 20.3: up to 11,611 pixels and a channel difference of 255), and it fails the reference image `DrawSvg_Feature root-stretch` (0.0301%). Below scale 1 it differs by one level in 22 pixels. For non-scaling strokes the canvas form differed by one level in up to 117 pixels of a probe with curves.
- **Alternative**: `Fill(Pen, IPath)` for every case: simpler code, one reference image fails, visible polygons under enlargement. Fork issue 2 holds the reproduction for upstream.
- **Where**: `src/ImageSharp.Drawing/Svg/Rendering/SvgEmitter.cs` (the stroke branch with `GetMaxScale`); `SVG_DESIGN.md` 7 and 20.3.
- **To revisit**: when upstream fixes issue 2 (upstream issue https://github.com/SixLabors/ImageSharp.Drawing/issues/439), use `Fill(Pen, IPath)` for every case and check `DrawSvg_Feature root-stretch` and the probe of 20.3. A comment at the branch in `SvgEmitter.cs` names the issue and the lines to remove.
- **Status**: chosen by the assistant, not confirmed by the user; 27 November 2026. The user's rule to follow the requests of the maintainer asks to report trade-offs such as a loss of quality; this was reported, and the user confirmed the split on 29 November 2026.

#### D32. The side of an image whose size the document sets is limited to 65,535 pixels

- **Question**: how wide may an image be that `SvgDocument.Render` creates at the intrinsic size?
- **Choice**: at most 65,535 pixels on a side, in addition to `SvgLimits.MaxImagePixels`. The limit is an internal constant. A caller's own size (`Render(size)`, `DrawSvg` on a caller's canvas) is not limited.
- **Reason**: every rasterizer worker keeps scratch rows of the width of the canvas, about 128 bytes per pixel of width, so a document of 8,000,000 × 8 pixels, within the pixel limit, would make one worker allocate about 1 GB (the code comment; the phase 5 report gives a request of 1.2 GB). At 65,535 pixels a worker needs about 8 MB. Fork issue 6 is the core reason.
- **Alternative**: a public property of `SvgLimits` (new public API), or no limit once issue 6 is fixed in core.
- **Where**: `src/ImageSharp.Drawing/Svg/SvgDocument.Render.cs` (`MaxRenderSide`); `SvgDocumentRenderTests` (65,535 and 65,536 pixels wide); `SVG_DESIGN.md` 6 and 10.
- **To revisit**: change the constant and the two tests.
- **Status**: chosen by the assistant, not confirmed by the user; reported on 26 November 2026 ("The limit is an internal constant"), without a question. The user's decision to reuse `MaxImagePixels`, without a separate `MaxOutputPixels`, covers the pixel limit, not this side limit.

#### D33. Three changes to the cost of the local copy of the bidirectional algorithm

- **Question**: may the local copy of the SixLabors.Fonts bidirectional algorithm differ from its source?
- **Choice**: the copy changes three places that took quadratic time, without changing the results: rule W2, the joining of level runs into isolating run sequences, and the search for the run after an isolate (a binary search instead of a linear one). It gives the levels of all 91,707 cases of the Unicode `BidiCharacterTest.txt`.
- **Reason**: the user allowed the copy with a comment that names the source. The unchanged copy made 200,000 bidirectional control characters with 100,000 letters take about 6 s; now about 0.3 s (15.5).
- **Alternative**: an exact copy of the source, so that it can be compared with upstream line by line; the quadratic cost would return.
- **Where**: `src/ImageSharp.Drawing/Svg/Text/Bidi/BidiAlgorithm.cs` (comments at the changed places); `THIRD-PARTY-NOTICES`; `SvgTextDirectionTests`; `SVG_DESIGN.md` 15.4 and 15.5.
- **To revisit**: the copy is to be removed when SixLabors.Fonts exposes the levels (fork issue 9); then the cost depends on the upstream code.
- **Status**: chosen by the assistant, not confirmed by the user; 26 November 2026 (package T6).

#### D34. `SvgGenericFontFamilies` is `init`-only too

- **Question**: the upstream owner asked for `init` accessors on `SvgLoadOptions` and `SvgLimits`. Should `SvgGenericFontFamilies` change too?
- **Choice**: yes. Every property of `SvgGenericFontFamilies` is an `init` accessor.
- **Reason**: the options refer to it, so it would otherwise stay changeable after a load, and the purpose of the request is that the options of a loaded document cannot change.
- **Alternative**: setters on `SvgGenericFontFamilies`, as the owner named only the two option classes.
- **Where**: `src/ImageSharp.Drawing/Svg/SvgGenericFontFamilies.cs`; `SVG_DESIGN.md` 20.1 ("Options").
- **To revisit**: a public API change; the tests that build the families (`SvgDocumentTests`) would need setters again.
- **Status**: chosen by the assistant, not confirmed by the user; reported on 27 November 2026, no answer.

#### D35. Four assertions removed in the upstream sync

- **Question**: what happens to tests whose assertions no longer hold after the sync?
- **Choice**: two assertions on `WebGPUSceneEncoder.EvaluateGradientColor` were removed, because upstream changed what it returns (the sample in the representation of the brush; the ramp associates it later), and the upstream WebGPU tests compare the ramp output with the CPU. Two assertions that a failed setter keeps the previous value were removed, because an `init` accessor that throws leaves no object.
- **Reason**: 20.6.
- **Alternative**: rewrite the gradient assertions against the new return value. The WebGPU tests skip in the test container (no GPU).
- **Where**: `tests/ImageSharp.Drawing.Tests/Processing/ProcessWithDrawingCanvasTests.AssociatedAlpha.cs` (the gradient assertions, removed in commit `03b13e9`), `tests/ImageSharp.Drawing.Tests/Svg/SvgDocumentTests.cs` (`Options_RejectInvalidPhase2Values`); `SVG_DESIGN.md` 20.6.
- **To revisit**: write the replacement assertions; no output changes.
- **Status**: chosen by the assistant, not confirmed by the user; 27 November 2026.

#### D36. A timing test takes the best of three runs

- **Question**: how should `SvgTextHostileDocumentTests.TrefFanOut_StopsAtTheCharacterLimit` measure, after it failed two of six full runs on a loaded machine?
- **Choice**: each of its two cases takes the best of three runs (`SvgGrowth.MeasureBest`). The bound of the test is unchanged.
- **Reason**: alone it never failed in ten runs; four busy processes on the four cores stretched one run of the large case from 59 ms to 147 ms, which a single measurement cannot tell from growth (20.6).
- **Alternative**: one run per case, as before; or a looser bound.
- **Where**: `tests/ImageSharp.Drawing.Tests/Svg/SvgTextHostileDocumentTests.cs`, `tests/ImageSharp.Drawing.Tests/Svg/SvgGrowth.cs`; `SVG_DESIGN.md` 19.2 and 20.6.
- **To revisit**: the test runs three times longer than one run; no output changes.
- **Status**: chosen by the assistant, not confirmed by the user; 27 November 2026.

#### D37. Filter results stay pooled while a retained scene exists

- **Question**: may a filter result keep its pooled buffer until the canvas or the scene that draws it is disposed?
- **Choice**: yes (Z5). The result keeps its buffer from the allocator of the configuration; an internal virtual method `DrawingCanvas.TryTakeOwnership` hands it to the canvas, whose list of deferred resources changed from `List<Image<TPixel>>` to `List<IDisposable>`. `CreateScene` moves the resources to the scene. A retained scene therefore holds pooled memory until it is disposed, and with an `AccumulativeAllocationLimitBytes` on the allocator, its filter results count against that limit for that time.
- **Reason**: the copy of every result into a new array was 57% to 94% of the bytes of the filter documents; FilterBlur at 4000 pixels went from 46.90 MB to 1.14 MB per render (19.3).
- **Alternative**: copy each result into a managed array, as before.
- **Where**: `src/ImageSharp.Drawing/Svg/Filters/SvgFilterEngine.cs` (`TryRender`), `SvgFilterImage.MoveToTexture`, `SvgTexture`, `src/ImageSharp.Drawing/Processing/DrawingCanvas.cs` and `DrawingCanvas{TPixel}.cs` (`TryTakeOwnership`); `SvgPaintContentTests.DrawSvg_RetainedSceneMatchesDirectRender`; `SVG_DESIGN.md` 19.3 item 2.
- **To revisit**: the core canvas change runs for every canvas; the non-SVG benchmarks of 19.3 measured no separated slowdown.
- **Status**: chosen by the assistant, not confirmed by the user; 27 November 2026.

#### D38. Changes kept with a separated slowdown in one measurement

- **Question**: may a change be kept when one of its measurements showed a separated slowdown?
- **Choice**: these were kept:
  - Z5 attempt 2 (pooled result buffers): FilterBlur with the default threads at 1000 pixels +10.1 ± 3.2% in 2 rounds against the tree of attempt 1. The cause is not understood; the final measurement against the start commit shows the cell faster (19.3).
  - Z6 attempt 1 (pooled node list and transform table): Tiger `LoadSvg` +1.1 ± 0.7% (19.5).
  - Z6 attempt 2 (layer band buffers): Dashboard at 1000 pixels on one thread +3.0 ± 2.1% in the per-attempt rounds; the final measurement of the package gives −4.8 ± 3.6% (19.5).
  - Z6 on the nested image document: allocation 109.7 → 70.3 MB per load and draw, but the time did not improve (107.5 → 114.2 ms per iteration with the default threads, GC pause per iteration 24–43 → 45–55 ms) (19.5).
- **Reason**: the gains in allocation or time on the other documents, as reported in each section.
- **Alternative**: revert the attempt.
- **Where**: `SVG_DESIGN.md` 19.3 and 19.5, the per-attempt tables.
- **To revisit**: measure the named cell again with short alternating runs (`SVG_DESIGN.md` 21.1).
- **Status**: chosen by the assistant, not confirmed by the user; 27 and 28 November 2026. The CssFeatures load slowdown of Z6 is not here: the user decided it.

#### D39. No bound on the memory of the pattern tile cache

- **Question**: should the pattern tile cache of a document have a total bound?
- **Choice**: no bound is proposed. The cache holds at most 4 sizes per tile, each bounded by `SvgLimits.MaxPatternTilePixels` (4096 × 4096 by default, 64 MB), plus the smaller levels (a third more): about 340 MB per tile in theory. The document keeps the tiles; they are managed arrays and need no disposal.
- **Reason**: no measured document comes near the bound (60 tiles of 100 × 100 texels take 2.4 MB at 4000 pixels) (19.3).
- **Alternative**: a bound on the bytes of the cache per document, with eviction.
- **Where**: `src/ImageSharp.Drawing/Svg/Rendering/SvgPatternTile.cs` (`CacheSize`); `SVG_DESIGN.md` 14.3 and 19.3.
- **To revisit**: not analysed.
- **Status**: chosen by the assistant, not confirmed by the user; 27 November 2026.

#### D40. Damaged raster images keep drawing nothing

- **Question**: ImageSharp 5 changed the default of `DecoderOptions.SegmentIntegrityHandling` from `IgnoreAncillary` to `IgnoreImageData`, which returns a partly decoded image for damaged data. What should `image` elements do?
- **Choice**: they set `IgnoreAncillary`, so a broken raster image still draws nothing, as before the sync.
- **Reason**: keep the output of the branch equal across the sync (20.1, 20.4).
- **Alternative**: the new default: a partly decoded image draws.
- **Where**: `src/ImageSharp.Drawing/Svg/Resolve/SvgResolver.Image.cs`; `SVG_DESIGN.md` 20.1.
- **To revisit**: not analysed.
- **Status**: chosen by the assistant, not confirmed by the user; 27 November 2026.

#### D41. The severity scale of the fork issues

- **Question**: what do the severity labels of the fork issues mean?
- **Choice**: high: a potential for denial of service, or wrong output for common valid input with no workaround for the caller; medium: wrong output under specific conditions, a large performance cost, or an API gap that forces a workaround; low: extreme sizes only, or tests and tools.
- **Reason**: the user asked for a severity label and a target label on each issue and named no scale.
- **Alternative**: another scale; the labels of issues 1 to 14 would change.
- **Where**: the labels of the issues in the fork (no file in the repository).
- **To revisit**: relabel the issues.
- **Status**: chosen by the assistant, not confirmed by the user; 27 November 2026 ("the severity scale is my own choice; say so if you want a different one").

### Defaults of the options

#### D42. Default values of `SvgLimits` and `SvgLoadOptions`

- **Question**: which defaults do the public limits and options have?
- **Choice**: the table below. Only the default of `MaxLayerPixels` was decided by the user; no decision of the user is recorded for the others.
- **Reason**: the documentation of each property; where `SVG_DESIGN.md` gives a reason, it is in the table.
- **Alternative**: other values; each is a public default, so a change is visible to every caller.
- **Where**: `src/ImageSharp.Drawing/Svg/SvgLimits.cs`, `src/ImageSharp.Drawing/Svg/SvgLoadOptions.cs`, `src/ImageSharp.Drawing/Svg/SvgGenericFontFamilies.cs`; `SVG_DESIGN.md` 6, 10, 13 item 5.
- **To revisit**: the limit and hostile document tests (`SvgDocumentHostileInputTests`, `SvgFilterHostileDocumentTests`, `SvgTextHostileDocumentTests`, `SvgCrossFeatureHostileDocumentTests`, `SvgLayerLimitTests`) assert the current values or depend on them. Not analysed further.
- **Status**: chosen by the assistant, not confirmed by the user, except `MaxLayerPixels`.

| Property | Default | Note from the sources |
|---|---|---|
| `SvgLimits.MaxElements` | 1,000,000 | |
| `SvgLimits.MaxNodes` | 1,000,000 | `feImage` content counts against it (16.5) |
| `SvgLimits.MaxNestingDepth` | 512 | |
| `SvgLimits.MaxCharactersFromEntities` | 1,048,576 (2^20) | Internal entities stay enabled with this cap, because Illustrator exports use them (10) |
| `SvgLimits.MaxImagePixels` | 67,108,864 (64 × 1024 × 1024) | Also bounds `SvgDocument.Render` at the intrinsic size (decided by the user) |
| `SvgLimits.MaxPatternTilePixels` | 16,777,216 (4096 × 4096) | |
| `SvgLimits.MaxTextCharacters` | 1,000,000 | |
| `SvgLimits.MaxFilterPixels` | 16,777,216 (4096 × 4096) | Per buffer of a filter run (16.5) |
| `SvgLimits.MaxLayerPixels` | 268,435,456 (16 × 4096 × 4096) | Decided by the user |
| `SvgLoadOptions.Dpi` | 96 | |
| `SvgLoadOptions.CurrentColor` | `Color.Black` | |
| `SvgLoadOptions.Languages` | `en` | Not the culture of the machine (D7) |
| `SvgLoadOptions.FontCollection` | `null`: the system fonts, looked up only when the document has text | Decided in phase 3 as "the caller gives the fonts" (13 item 5); the default is not recorded as a user decision |
| `SvgLoadOptions.DefaultFontFamily` | `serif` | "as in browsers" |
| `SvgLoadOptions.FallbackFontFamilies` | empty | |
| `SvgLoadOptions.GenericFontFamilies` | serif: Times New Roman, Times, Noto Serif, DejaVu Serif, Liberation Serif; sans-serif: Arial, Helvetica, Noto Sans, DejaVu Sans, Liberation Sans; monospace: Courier New, Courier, Noto Mono, DejaVu Sans Mono, Liberation Mono; cursive: Comic Sans MS, Apple Chancery, URW Chancery L; fantasy: Impact, Papyrus, URW Bookman | |
| `SvgLoadOptions.UserStyleSheet` | `null` | |
| `SvgLoadOptions.ResourceBaseDirectory` | `null`: no file access, `data:` URIs only | The strict contract was kept by the user |

Internal limits that are not options (constants in the code; `SVG_DESIGN.md` 10, 16.5, 17.5): a filter list of 32 entries (D8), a kernel of 256 entries (D9), `numOctaves` 9, a filter buffer side of 16,384 pixels and a standard deviation of 8,192 filter pixels, a specular exponent of 1 to 128, pattern and filter nesting with the full budget for 3 levels (half per further level), image nesting of 4 levels, 64 MiB of inflated `svgz` data, a side of 65,535 pixels for a size that the document sets (D32), a `var()` substitution of 32,768 characters and 16,777,216 substituted characters per document, `var()` nesting of 32, math function nesting of 32 with 256 terms and 65,536 math functions that mix units per document, color function nesting of 16.

### Phase 7

#### D43. Policy, bounds, and default of the scene cache

- **Question**: when does a document keep the retained scene of a draw, how much may it keep, and is the cache on by default?
- **Choice**: on by default (`SvgLoadOptions.CacheScenes` is `true`). The first draw with a state only notes the state; the second records a scene and keeps it; later draws replay it. A document keeps at most 4 scenes and 64 MB, and drops the least recently used scene first. A scene above the bound is not kept, and its state is noted so that it is not recorded again. A kept scene holds managed memory only and is never disposed; the garbage collector frees it with the document. A draw inside a clip, a layer, or a region, on a backend other than the CPU backend, or with an allocator that has an accumulative limit or that ImageSharp does not provide, does not use the cache.
- **Reason**: the user named an option to turn the cache off, so the default is on (28 November 2026). The other values are the assistant's: "the second draw" so that a document drawn once pays nothing (measured: a draw without the cache and a single load and render are not separated from before); 4 scenes so that a document drawn at a few sizes keeps one for each; 64 MB because the largest measured scene of the documents that the cache is for holds 9 MB at 4000 pixels, and the filter documents 36 to 47 MB (`SVG_DESIGN.md` 22.1).
- **Alternative**: off by default; other bounds; a bound for all documents of a process together instead of one per document (many loaded documents, each drawn twice or more, keep up to 64 MB each); public members for the bound and for emptying the cache (proposed in 22.1, not built).
- **Where**: `src/ImageSharp.Drawing/Svg/Rendering/SvgSceneCache.cs` (`MaxScenes`, `MaxBytes`, `TryDraw`), `SvgSceneAllocator.cs`, `src/ImageSharp.Drawing/Svg/SvgLoadOptions.cs` (`CacheScenes`), `src/ImageSharp.Drawing/Processing/DrawingCanvas{TPixel}.cs` (`TryGetSceneTarget`, `RecordScene`); `tests/ImageSharp.Drawing.Tests/Svg/SvgSceneCacheTests.cs`; `SVG_DESIGN.md` 22.1.
- **To revisit**: change the constants or the default of the option; `SvgSceneCacheTests` covers the bounds and the option. Known weakness: the bytes of a scene are counted as the managed bytes that the whole process allocated while the scene was recorded, less the working buffers that the recording released. Allocations of other threads during a recording make the count larger, so under heavy concurrent load a scene can be refused or dropped although it would fit. The count is never too small. A count from the recording alone was not built.
- **Status**: chosen by the assistant, not confirmed by the user, except the default, which follows the user's words; 28 November 2026.

#### D44. The CPU backend renders retained scenes and other work of a batch as one scene

- **Question**: may the core change how a canvas renders a batch that mixes retained scenes (`RenderScene`) with other commands?
- **Choice**: yes, on the CPU backend. Such a batch renders as one backend scene; before, every retained scene outside a layer and every run of commands between two of them rendered as its own pass over the target. A batch whose only work is one retained scene renders it directly, as before. Other backends keep the separate passes.
- **Reason**: with one pass per scene, the 40 icon documents of the benchmark replayed in 43 ms where a direct draw takes 23 ms at 1000 pixels; in one scene they take 20 ms (22.1). Every pixel receives the same operations in the same order, and the images of the test suite are equal.
- **Alternative**: keep the separate passes; then the scene cache makes a canvas with many small documents slower, and the cache would have to be off for such draws.
- **Where**: `src/ImageSharp.Drawing/Processing/DrawingCanvas{TPixel}.cs` (`RenderCommandBatch`), `src/ImageSharp.Drawing/Processing/Backends/DrawingCommandBatch.cs` (`HasOnlyOneRootScene`); `src/ImageSharp.Drawing/Processing/DRAWING_CANVAS.md`.
- **To revisit**: this changes core behaviour for every user of `RenderScene`, not only for SVG. The WebGPU backend was not run (no GPU in the build environment) and keeps the old path. Not analysed further.
- **Status**: chosen by the assistant, not confirmed by the user; 28 November 2026.

#### D45. Small filtered elements run at the same time before the walk

- **Question**: which filtered elements of a draw run at the same time, and when?
- **Choice**: before the emitter walks the nodes, it plans every filter that the walk would run and runs at the same time those whose largest result has at most 131,072 pixels (`SvgFilterPrefetch.MaxElementPixels`), each on one thread, when at least two qualify, the degree of parallelism is not 1, and the allocator has no accumulative limit. Larger filters run in the walk as before, with the parallel bands of their primitives. The walk takes each result in document order; an exception of a run is thrown again when the walk reaches its node.
- **Reason**: the 96 shadows of FilterShadows ran one after the other with parallel loops that cost more than they saved (default threads slower than one thread). The limit was chosen from a stage profile of 0, 32K, 128K, and 512K pixels (22.2): 32K leaves the cards of FilterChain out; 128K and 512K are equal within the spread; the smaller limit keeps the working memory of the concurrent runs smaller (up to the degree of parallelism times a few images of 128K pixels).
- **Alternative**: run every filter in parallel (one large filter would lose its parallel bands); nested parallel loops; a limit per document size; no prefetch for an allocator with rules of its own.
- **Where**: `src/ImageSharp.Drawing/Svg/Filters/SvgFilterPrefetch.cs`, `SvgFilterEngine.cs` (`CreatePlan`, `Plan.TryRun`), `src/ImageSharp.Drawing/Svg/Rendering/SvgEmitter.cs` (`Draw`, `Walk`); `tests/ImageSharp.Drawing.Tests/Svg/SvgFilterParallelTests.cs`; `SVG_DESIGN.md` 22.2.
- **To revisit**: the limit, and the rule for allocators. The equality on any number of threads rests on the engine and the nested canvases giving the same pixels on one thread as on many, which the tests check for every filter feature document at two sizes.
- **Status**: chosen by the assistant, not confirmed by the user; 28 November 2026.

#### D46. Converted rows of filter results for replays

- **Question**: when does the renderer of a filter result keep its texels converted to the pixel format, and how much may it keep?
- **Choice**: a renderer of a result drawn on whole pixels keeps converted rows once it has filled more scanlines than the result has rows (from the second replay of a retained scene on), for a result of a draw (not an image or a pattern tile of the document) of at most 1,048,576 texels (`SvgTextureBrush.MaxConvertedTexels`), in pixel formats of at most 4 bytes. The rows are managed arrays that live as long as the renderer, which lives as long as its scene. The scene cache counts 4 bytes per texel of such results in the bytes of a kept scene.
- **Reason**: a replay converted the same texels every time (19.3); the rows are a function of the texel and the opacity, so the bytes stay equal. The texel limit keeps the large results of the filter documents at 4000 pixels (12 million texels for FilterBlur) out, so the kept scenes of the cache of 22.1 still fit its 64 MB bound; the format limit keeps the rows within the bytes of the result.
- **Alternative**: rows built on the first use (a single draw would pay); no limit; rows in a pooled buffer released with the scene; not counted in the cache bound.
- **Where**: `src/ImageSharp.Drawing/Svg/Rendering/SvgTextureBrush.cs` (`GetConvertedRow`, `GetConvertedRowBytes`), `SvgTexture.cs` (`IsDrawResult`), `SvgSceneCache.cs` (`Record`), `src/ImageSharp.Drawing/Processing/Backends/DrawingBackendScene.cs` (`OwnedResources`, internal); `tests/ImageSharp.Drawing.Tests/Svg/SvgTextureReplayTests.cs`; `SVG_DESIGN.md` 22.2.
- **To revisit**: the texel limit and the format limit; a scene that a caller retains with `CreateScene` (outside the cache) can grow by the converted rows of its results, at most the bytes of those results.
- **Status**: chosen by the assistant, not confirmed by the user; 28 November 2026.

#### D47. The image brush copies source pixels at full coverage under source composition

- **Question**: may the core image brush write source pixels directly instead of blending them?
- **Choice**: yes, for normal source composition at full opacity (the write-back of every apply barrier, and any image drawn with `Src`) into `Rgba32`, `Bgra32`, `Argb32`, `Abgr32`, `Rgb24`, and `Bgr24`: runs of coverage exactly 1 get the source pixel (the pixel of zeros for a transparent one), the rest blends in pieces that start at multiples of the vector width. A span inside the source region reads one run of the source row in every format and mode. Effects that can run on rows (the SVG mask effects) run on a pooled buffer without an image and a processor (`LayerEffect.ProcessesRows`, internal).
- **Reason**: the write-back of the Dashboard mask effects (22.2); the per-pixel proof is the proof of the clear of the solid brush (19.2), and the formats are its 8-bit formats. 16-bit formats need an alpha of 0 or 1 for the proof and are left out.
- **Alternative**: keep the blend; a copy for 16-bit formats where the alpha is 0 or the maximum.
- **Where**: `src/ImageSharp.Drawing/Processing/ImageBrush.cs`, `Processing/Backends/DefaultDrawingBackend.cs` (`ExecuteApplyItem`), `Processing/LayerEffect.cs`, `Processing/Backends/FlushScene*.cs` (`ApplySceneItem.Effect`), `src/ImageSharp.Drawing/Svg/Rendering/SvgMaskLayerEffect.cs`; `tests/ImageSharp.Drawing.Tests/Processing/ImageBrushRendererTests.cs`, `tests/ImageSharp.Drawing.Tests/Svg/SvgMaskLayerEffectTests.cs`; `Processing/Backends/DEFAULT_DRAWING_BACKEND.md`.
- **To revisit**: this changes core code for every user of `ImageBrush` and `Apply`; the WebGPU backend was not run.
- **Status**: chosen by the assistant, not confirmed by the user; 28 November 2026.

#### D48. The solid brush blends opaque colors over opaque and transparent `Rgba32` pixels itself

- **Question**: may the core solid brush blend partly covered pixels without the blender of ImageSharp, and for which inputs?
- **Choice**: yes, for an opaque color under normal source-over blending at full opacity into `Rgba32`, on a processor with fused multiply-add (`Fma.IsSupported`), for a piece of a row whose pixels all have alpha 0 or 255: one fused multiply-add per channel over an opaque pixel, the color with the alpha of the coverage over a transparent one. A piece with any other alpha, or with a positive coverage below 1e-30 over a transparent pixel, goes to the blender. No other pixel format, operator, or translucent color is admitted. An integer blend was not kept: none of three integer forms gave the bytes of the blender (the best, the exact area ratio, differs in 0.0003% of the cases by one level).
- **Reason**: the blender converts each short row to `Vector4` and back through scalar remainders, which were 7% to 11% of the samples of the one-thread renders; in the benchmark documents every blended pixel had an opaque color and 97% to 100% of them an alpha of 0 or 255 under them (`SVG_DESIGN.md` 22.3). The reduction is exact for those two backdrops in every loop of the blender, and an exhaustive comparison over all channel pairs and coverage steps found no differing byte. The FMA condition makes the fused multiply-add the operation of the coverage mix of the blender, which uses `MultiplyAddEstimate`.
- **Alternative**: the other 8-bit formats with a channel shuffle; translucent colors (they need the full equations); a 16-bit integer blend that changes 1,066 pixels by one level in 160 images of the test suite; leaving it to the blender work of ImageSharp itself.
- **Where**: `src/ImageSharp.Drawing/Processing/SolidBrush.cs` (`FullCoverageSolidBrushRenderer.TryBlendOpaqueRgba32`, `BlendPartial`); `tests/ImageSharp.Drawing.Tests/Processing/SolidBrushRendererTests.cs`; `Processing/Backends/DEFAULT_DRAWING_BACKEND.md`.
- **To revisit**: the proof is tied to the equations and the conversions of ImageSharp 5.0.0-alpha.0.38; a change of the blender of ImageSharp (a session works on it) must be checked against it again, with the comparison of 22.3. This changes core code for every user of `SolidBrush`.
- **Status**: chosen by the assistant, not confirmed by the user; 28 November 2026.

#### D49. Kept scenes store the coverage of their small fills

- **Question**: may a kept scene of the scene cache keep the coverage that the scan of its fills produces, and how much?
- **Choice**: yes. When the cache keeps a scene, it stores the scan output of every fill item whose bands hold at most 128 x 128 pixels (`FlushScene.MaxStoredCoverageItemPixels`), in the order of the items, at most 16 MB per scene (`SvgSceneCache.MaxStoredCoverageBytes`) and at most the bytes that the bound of the cache leaves after the scene; the bytes are counted exactly in the bytes of the scene. Replays hand the stored calls to the row handlers instead of scanning. A scene from `DrawingCanvas.CreateScene` stores nothing; a direct draw stores nothing.
- **Reason**: the scan of the glyphs was most of a replay of the text documents (22.3); a glyph at 1000 pixels stores about 500 bytes. The item limit keeps large items (a background rectangle: few lines, many pixels) out; the byte limits keep a scene that fits without the stored coverage in the cache.
- **Alternative**: store coverage in every retained scene (public behaviour of `CreateScene`; would need its own measurement); store on the first replay instead of when the scene is kept; another item limit; strokes as well; run-length coded values.
- **Where**: `src/ImageSharp.Drawing/Processing/Backends/FlushScene.StoredCoverage.cs`, `DefaultDrawingBackend.cs` (`ExecuteFillOperation`), `src/ImageSharp.Drawing/Svg/Rendering/SvgSceneCache.cs` (`RecordAndDraw`, `MaxStoredCoverageBytes`); `tests/ImageSharp.Drawing.Tests/Svg/SvgSceneCacheTests.cs`; `SVG_DESIGN.md` 22.3.
- **To revisit**: the limits; the second draw of a document (the one that records) also runs the scan of the small items once to store it. Measured in the review (`SVG_DESIGN.md` 22.3): about 2 to 4 ms for TextHeavy at 1000 pixels, so with the default threads its second draw was slower than before in two of three runs (by 2.4 and 3.0 ms), and the third draw gives back 5 to 6 ms; a document that is drawn exactly twice can pay this without a return. A document drawn at several sizes keeps more bytes per scene than before, so the bound of 64 MB can drop an older scene sooner.
- **Status**: chosen by the assistant, not confirmed by the user; 28 November 2026.

#### D50. The resolve keeps the styles that box queries compute, and a kept style charges the substitution budget

- **Question**: may the resolve reuse a computed style instead of computing it again, and what does a reused style cost under the limits of `var()` substitution?
- **Choice**: yes, inside one resolve of a document that has custom properties or `var()`. A box query (the object bounding box and the stroke box of the children of an element, for a clip, a mask, or a basic shape) keeps the style it computes for each descendant, with the key of the parent style; the other box queries and the walk of the resolve take it when the parent style has the same key. A key names one style value: every computed or reused style gets one, and the context of the content of a filter, of a clip path, or of a pattern has none. (Until D52 the content of a layer had an opaque copy of the style and no key; since D52 and D53 it holds the computed style and keeps the key.) A reused style charges the budget with the characters that its computation charged and adds again the math functions that its computation added to the table of substituted values; when the budget or the table does not cover that, the style is computed again, and then fails at the same substitution as before. A computation during which a charge or an addition could have failed is not kept. At most one style per element is kept (the last parent key wins); everything is released when the resolve returns. Since package R6 every document gives its styles keys and uses the cache: a document with custom properties or `var()` creates it at the start of the resolve, any other document when a box query first keeps a style (D54).
- **Reason**: the box queries computed the style of every descendant again, with its substitution and its parse, which was 26% of the samples of the CssFeatures load (`SVG_DESIGN.md` 22.4). The charge rule keeps every document that loads today loading with the same result and every document that fails at a limit failing at the same point (tests at the limit in `SvgCssHostileDocumentTests`).
- **Alternative**: compare parent styles by value instead of keys (needs an equality over every field of the computed style, which a new field could silently break); keep the styles of documents without custom properties too (a computation there is cheap, and the entries cost more); let a reused style charge nothing (more documents would stay within the budget, a change of behaviour).
- **Where**: `src/ImageSharp.Drawing/Svg/Resolve/SvgStyleCache.cs`, `SvgResolveContext.cs` (`StyleKey`), `SvgResolver.cs` (`ResolveElement`, `TryGetChildrenBoundingBox`), `SvgResolver.ClipShape.cs` (`TryGetChildrenStrokeBoundingBox`), `src/ImageSharp.Drawing/Svg/Css/SvgSubstitutionBudget.cs` (`TryChargeAll`), `src/ImageSharp.Drawing/Svg/Parsing/SvgCalcTable.cs` (`TryAddAgain`); tests `SvgCssHostileDocumentTests` (`SubstitutionBudget_EndsAtTheSameCharacter_WhenStylesAreComputedAgain`, `SubstitutionMathFunctions_EndAtTheSameExpression_WhenStylesAreComputedAgain`), `SvgCssVariableTests.Var_InBoxQueriesOfClipShapes_ResolvesAsLiteralValues`; `SVG_DESIGN.md` 22.4.
- **To revisit**: the bound of one style per element (a document whose `use` instances alternate between parents reuses less). (The rule that only documents with custom properties use the cache was revisited by R6, D54.) Styles computed by other queries (`use` targets and `switch` children inside box queries, `transform-box`, paint servers through `ComputeDocumentStyle`) are still computed each time.
- **Status**: chosen by the assistant, not confirmed by the user; 29 November 2026.

#### D51. Shapes with geometry from CSS and stroke boxes of shapes are kept per style key

- **Question**: may the resolve keep the path of a shape whose geometry comes from CSS, and the stroke box of a shape, for later queries of the same element?
- **Choice**: yes, under the key of D50. A shape whose geometry comes from CSS is kept with the key of its style, the viewport, and the font size, and a later request with the same three takes it, so the box queries and the render node share one path. The stroke box of a shape is kept per element with the key of its style and the viewport. A style without a key builds the path and the box as before. Both live in the style cache of D50: the keys of the shapes are an array of one `int` per element, created on the first such shape, and the stroke boxes a dictionary with at most one box per element; both are released with the resolver. Since R6 every style has a key, but a path or a stroke box is kept only once the document has a style cache (from the start with custom properties, otherwise from the first kept style of a box query, D54); before that, nothing would ask for it again. The boxes of groups are kept the same way (D55).
- **Reason**: the stroke box of a shape with a basic shape clip was computed twice (for its own clip and for the clip of its group), with the stroke outline each time, and the path of a shape with CSS geometry was built for each query (`SVG_DESIGN.md` 22.4). Measured alone: the CssFeatures load allocates 245 KB (4.4%) less in every round; its time is not separated (−3.4 ± 5.2%, and the load and render at 1000 pixels +3.5 ± 4.1% in 8 rounds).
- **Alternative**: not keeping them (the time gain alone was not separated); a stroke box without the stroke outline (needs a proof that a cheaper bound gives the same float values, 19.4).
- **Where**: `src/ImageSharp.Drawing/Svg/Resolve/SvgResolver.cs` (`GetShape`), `SvgResolver.ClipShape.cs` (`TryGetStrokeBoundingBox`), `SvgStyleCache.cs` (`GetShapeKey`, `SetShapeKey`, `TryGetStrokeBox`, `SetStrokeBox`); test `SvgCssVariableTests.Var_InBoxQueriesOfClipShapes_ResolvesAsLiteralValues`; `SVG_DESIGN.md` 22.4.
- **To revisit**: the decision rests on the allocation alone for documents with custom properties; a measurement with more rounds could show the time. In documents without custom properties (R6) the kept stroke boxes remove the stroke outline of every shape for every clipped ancestor, which was most of the cost of their box queries (`SVG_DESIGN.md` 22.6).
- **Status**: chosen by the assistant, not confirmed by the user; 29 November 2026.

#### D52. The opacity that a layer or a filter applies is carried beside the computed style

- **Question**: when a layer or a filter applies the opacity of an element, how does the resolve stop the element from applying it again without changing what its children inherit?
- **Choice**: the resolve context carries the opacity that the element still applies to its own rendering (`SvgResolveContext.Opacity`) beside the computed style. It is the computed opacity, and 1 when a layer (isolation, a mask, a blend mode, a clip that needs coverage) or a filter of the element applies the opacity. The group, the shape, the image, the text, the span, the `use`, the `switch`, the nested viewport, and the nested SVG image read it; the children compute their styles from the computed style, so `opacity: inherit` takes the computed opacity of the parent (CSS Cascading 4) and the opacity applies once. The style without markers of a marked shape keeps its opacity of 1 in the style: the shape has no children.
- **Reason**: before, the content of such an element had a copy of the style with opacity 1, so a child with `opacity: inherit` took 1 (`SVG_DESIGN.md` 22.4, "Found, not changed"; 22.5). Chromium draws the opacity of the parent (22.5).
- **Alternative**: keep the copy with opacity 1 for the element and pass the computed style to the children as a second style (a second copy of the large style struct in every context, and every site must choose the right one); recompute the style of the parent when a child has `opacity: inherit` (another computation of the style, with its `var()` substitutions and budget charges); a flag "opacity applied" instead of the value (the same size, and every reader must combine it with the style). The value was chosen because every reader of the old opaque style needed exactly that number.
- **Where**: `src/ImageSharp.Drawing/Svg/Resolve/SvgResolveContext.cs` (`Opacity`), `SvgResolver.Compositing.cs` (`BeginComposite`), `src/ImageSharp.Drawing/Svg/Filters/SvgResolver.Filter.cs` (`TryBeginFilter`), and the readers in `SvgResolver.cs`, `SvgResolver.Switch.cs`, `SvgResolver.Image.cs`, `SvgResolver.Text.cs`, `SvgResolver.Markers.cs`; tests `SvgCompositingTests.OpacityInherit_TakesTheComputedOpacityOfTheParent`, `SvgCssVariableTests.Var_UnderALayerWithOpacityInherit_ResolvesAsLiteralValues`; `SVG_DESIGN.md` 22.5.
- **To revisit**: a new kind of element that applies an opacity must read `SvgResolveContext.Opacity`, not the opacity of the style.
- **Status**: chosen by the assistant, not confirmed by the user; 29 November 2026.

#### D53. The content of a layer keeps the style key; the content of a filter does not

- **Question**: may the content of an element whose layer applies its opacity, and the content of a filtered element, use the style cache of D50?
- **Choice**: the content of a layer keeps the key of the computed style of the element, because its context now holds exactly that style (D52); its children are looked up and kept as in any other group. The content of a filter still has key 0, as before D52, so its styles are computed without the cache.
- **Reason**: the key rule of D50 allows a key on a context that holds the exact computed style. For the layer the old context was replaced by a copy of the same context, so dropping the key would have been an extra step; for the filter a new context is built anyway (in the user space of the element), and keeping the key there is a change of the cache that no measurement asked for.
- **Alternative**: key 0 for the layer too (the children of a layered element in a document with custom properties compute their styles again, as before); a key for the filter content (its children could take the styles of the box queries).
- **Where**: `src/ImageSharp.Drawing/Svg/Resolve/SvgResolver.Compositing.cs` (`BeginComposite`), `src/ImageSharp.Drawing/Svg/Filters/SvgResolver.Filter.cs` (`TryBeginFilter`); tests `SvgCssVariableTests.Var_UnderALayerWithOpacityInherit_ResolvesAsLiteralValues`, `Var_InBoxQueriesOfClipShapes_ResolvesAsLiteralValues`, the budget tests of `SvgCssHostileDocumentTests`; `SVG_DESIGN.md` 22.5.
- **To revisit**: a key for the filter content. Package R6 (the style cache for every document) did not change it: its measured documents have no filters, so no measurement asked for it.
- **Status**: chosen by the assistant, not confirmed by the user; 29 November 2026.

#### D54. Every document gives its styles keys; a document without custom properties creates the style cache at the first kept style

- **Question**: should documents without custom properties use the style cache of D50, and when should the cache be created?
- **Choice**: yes. Every style that the walk and the box queries compute gets a key from a counter of the resolver, in every document. A document with custom properties or `var()` creates the cache at the start of the resolve, as before. Any other document creates it when a box query first keeps a style (a box query of the children of an element whose style has a key); until then nothing is kept and nothing is looked up, and the paths of shapes with geometry from CSS and the stroke boxes of shapes are not kept either, because nothing would ask for them again. A cache created this way keeps only the key of a style (with the key of its parent), and only when its computation charged nothing to the substitution budget and added nothing to the table of math functions; a later request with the same parent key computes the style again and takes the kept key, which names the same value because such a computation is a function of the specified style and the parent style alone. The paths, the stroke boxes (D51), and the boxes of groups (D55) are kept under these keys.
- **Reason**: the box queries of nested clipped groups computed the style, the path, and the stroke outline of every descendant again for each group, so their cost grew with the shapes times the depth (`SVG_DESIGN.md` 22.4, "Found, not changed"). A cache created for every document cost about 100 bytes per load (R4); created at the first kept style, a document without box queries of children allocates nothing more (the counter is a field of the resolver).
- **Alternative**: create the cache for every document at the start (about 100 bytes per load in every document, R4); create it at the start only for documents with clips, masks, or basic shapes on containers (a pass over the styles in every document); also create it lazily in documents with custom properties (simpler, but a shape with CSS geometry and its own basic shape would build its path twice until the first box query of children); keep the computed styles in these documents too (tried: the Dashboard load allocated 366.82 → 438.74 KB, +72 KB per load, with no separated time gain, `SVG_DESIGN.md` 22.6).
- **Where**: `src/ImageSharp.Drawing/Svg/Resolve/SvgResolver.cs` (`ComputeStyle`, `lastStyleKey`, `GetShape`, the root key), `SvgResolver.ClipShape.cs` (`TryGetStrokeBoundingBox`), `SvgStyleCache.cs` (`NewKey`, `Compute`); tests `SvgResolverTests.BoxQueriesOfClipShapes_WithoutCustomProperties_ResolveAsTheDocumentWithoutClips`, `SvgSvg2HostileDocumentTests.BoxesOfNestedGroups_LoadInLinearTimeInTheDepth`; `SVG_DESIGN.md` 22.6.
- **To revisit**: the two ways of creating the cache (at the start with custom properties and keeping styles, at the first kept style otherwise and keeping keys) could become one. The keys are a dictionary, so their cost follows the number of kept descendants, not the size of the document.
- **Status**: chosen by the assistant, not confirmed by the user; 29 November 2026.

#### D55. The boxes of groups are kept per style key, viewport, and depth, and a kept box charges the substitution budget

- **Question**: may the resolve keep the object bounding box and the stroke box of a `g` or `a` element for the queries of its clipped or masked ancestors and its own query, and what does a kept box cost under the limits of `var()` substitution?
- **Choice**: yes, in the style cache of D50, at most one object bounding box and one stroke box per element, each with the style key of the group, the viewport, the depth of its context, and what its computation charged: the characters of the substitution budget and the range of expressions that it added to the table of math functions. A request with the same key, viewport, and depth takes the box when the budget and the table cover that charge, charges the budget with the sum, and adds the same expressions again, as a kept style does (D50); otherwise it computes the box again. A computation during which a charge or an addition could have failed is not kept. Nested viewports, `switch`, `use`, and text are not kept.
- **Reason**: with the styles, paths, and stroke boxes kept (D50, D51, D54), the box query of each group still visited every descendant to take their kept values, so nested clipped groups still cost the shapes times the depth; with the boxes of groups kept, each query visits the children of its group once (`SVG_DESIGN.md` 22.6). The charge keeps every document that loads today loading with the same result and every document at a limit failing at the same point (the budget and math function cases of `SvgCssHostileDocumentTests` with three clipped groups).
- **Alternative**: keep only boxes whose computation charged nothing (simpler, but documents with custom properties in nested clipped groups would still cost the shapes times the depth); keep boxes of every container kind (nested viewports and `use` too; no measured need); key by the reference chain as well (a key exists only in the contexts of one place of the walk, so the chain of references is the same at each request of a key; the depth is compared as a guard).
- **Where**: `src/ImageSharp.Drawing/Svg/Resolve/SvgResolver.cs` (`TryGetGroupBoundingBox`, called from `TryGetObjectBoundingBox`), `SvgResolver.ClipShape.cs` (`TryGetStrokeBoundingBox`), `SvgStyleCache.cs` (`TryGetGroupBox`, `SetGroupBox`); tests `SvgResolverTests.BoxQueriesOfClipShapes_WithoutCustomProperties_ResolveAsTheDocumentWithoutClips`, `SvgSvg2HostileDocumentTests.BoxesOfNestedGroups_LoadInLinearTimeInTheDepth`, `SvgCssHostileDocumentTests` (`SubstitutionBudget_EndsAtTheSameCharacter_WhenStylesAreComputedAgain` with depth 3, `SubstitutionMathFunctions_EndAtTheSameExpression_WhenStylesAreComputedAgain` with depth 3); `SVG_DESIGN.md` 22.6.
- **To revisit**: the argument that a key implies one reference chain is an inference from where keys are given (`SVG_DESIGN.md` 22.6); a new place that gives a key inside a `use` expansion or referenced content must keep it true.
- **Status**: chosen by the assistant, not confirmed by the user; 29 November 2026.

### Code review after phase 7 (`SVG_DESIGN.md` 22.8)

#### D56. Font-relative dash lengths compute at the declaring element; a math function with a percentage keeps its font-relative terms

- **Question**: when a shape inherits a `stroke-dasharray` with `em`, `ex`, or `ch`, which font do the lengths take, and what happens to a math function that mixes a percentage with a font-relative length?
- **Choice**: lengths in `em`, `ex`, `ch`, and math functions without a percentage become pixels at the element that declares the list, with its font size and, for `ch`, its font (CSS Values 4 computed values). A percentage, and a math function with a percentage, stay as they are: they refer to the viewport of the painted element, and the font-relative terms of such a function still resolve with the font size of the painted element, as for `stroke-width` and `stroke-dashoffset` before this change. The computed lists go to the dash table of the style context and are kept per list and per value that the conversion reads: the font size, the advance of "0" when a length uses `ch` or a math function, and the root font size and viewport size of the unit basis.
- **Reason**: the Chromium oracle draws 10-unit dashes for `<g font-size="10" stroke-dasharray="1em"><path font-size="40"/></g>` (and for `ex`, `ch`, `calc(1em + 2px)`, a style sheet, `var()`, `inherit`, and `use`); this renderer drew 40. Chromium also resolves `calc(1em + 0%)` at the declaring element (10, this renderer 40); that case is the open part.
- **Alternative**: rewrite a math function with a percentage into one whose font-relative terms are pixels (an expression copy per computation, in a table of the context); this would also fix `stroke-width` and `stroke-dashoffset` with `calc(1em + 1%)`, which have the same gap.
- **Where**: `src/ImageSharp.Drawing/Svg/Css/SvgDashArray.cs` (`IsFontRelative`, in the sign bit of the count, so the styles do not grow), `Css/SvgPropertyParser.cs` (the `stroke-dasharray` case), `Resolve/SvgStyleContext.cs` (`ToComputedDashArray`), `Resolve/SvgComputedStyle.cs` (`Compute`); test `SvgCssUnitTests.FontRelativeDashLengths_ComputeAtTheDeclaringElement`.
- **To revisit**: the math function case above. A document with font-relative dash lists keeps one table range per list and distinct set of those values. The package first keyed the ranges by the reference of the text style, which gave a range per computation of a style that declares a text property; the review changed the key.
- **Status**: chosen by the assistant, not confirmed by the user; 29 November 2026.

#### D57. A use child of a clipPath keeps the clip-path of the shape it references

- **Question**: does the `clip-path` of a shape that a `use` child of a `clipPath` references apply to the clip region, and how does it combine with a `clip-path` on the `use` element?
- **Choice**: yes. The clip of the shape applies in the user space of the shape (after the `x` and `y` of the `use` element), with the object bounding box of the shape for `objectBoundingBox` units and basic shapes; the clip of the `use` element applies in its own user space; both intersect the geometry of the child.
- **Reason**: the Chromium oracle draws exactly this (six probes: the shape's clip alone, both clips, a basic shape, a moved `use`, a union with a second child, `objectBoundingBox` units). A shape child already kept its own clip.
- **Alternative**: none found; the specification (CSS Masking 1) says the referenced content is the clip geometry, and the clip of the referenced element is part of how it renders.
- **Where**: `src/ImageSharp.Drawing/Svg/Resolve/SvgResolver.Clip.cs` (`TryGetClipChild`, `CreateChildClip`, `ClassifyChildClip`, `BeginChildClipScope`); test `SvgCompositingTests.ClipPath_UseChildKeepsTheClipOfItsShape`.
- **To revisit**: a `use` child whose target is a `use` element still adds nothing (unchanged).
- **Status**: chosen by the assistant, not confirmed by the user; 29 November 2026.

#### D58. A shape whose geometry attributes use ch or a math function is not shared between use instances

- **Question**: may the resolve share the path of a `rect`, `circle`, `ellipse`, or `line` whose attributes use `ch` between `use` instances with different fonts?
- **Choice**: no. The reader marks such an element (`SvgElement.HasFontGeometry`, a flag in the padding of the struct) when an attribute has the unit `ch` or is a math function with a `ch` value, and the shape cache builds its path for every instance. Shapes without such units keep the cache as before; a shape whose geometry comes from CSS is already keyed by its style, which names its font.
- **Reason**: two instances of `<rect width="10ch"/>` with Open Sans and Wendy One at 20px drew 114.36 twice; Chromium draws 110 and 130 (it rounds `ch`, D13).
- **Alternative**: key the cache by the font (a reference per element, or the advance of "0"); a math function that has no `ch` could be told apart by its expression. Both cost more code for a rare case.
- **Where**: `src/ImageSharp.Drawing/Svg/Parsing/SvgElement.cs`, `Parsing/SvgReader.cs` (`Tables.HasFontGeometry`), `Resolve/SvgResolver.cs` (`GetShape`); test `SvgCssUnitTests.Ch_InTheGeometryOfAUsedShape_RefersToTheFontOfEachInstance`.
- **To revisit**: a document with many instances of a shape with `ch` in an attribute builds its path per instance. Since the cleanup pass (`SVG_DESIGN.md` 22.8) a math function counts only when one of its values has the unit `ch` (`SvgCalcExpression.HasCh`); before, every math function did.
- **Status**: chosen by the assistant, not confirmed by the user; 29 November 2026.

#### D59. The text layout cache compares computed styles by value

- **Question**: when may a text element reuse a layout that was made for another computation of its style?
- **Choice**: when the viewport is equal and every member of the computed style is equal by value (`SvgComputedStyle.ValueEquals`): the members of the struct, and the text, filter, and geometry values member by member, with numbers compared by `float.Equals` (NaN marks `none` in text values). Values that every computation of one declaration shares by reference compare by reference: the font family list (by value if the references differ), the feature settings, the filter list, the path of `d`, the CSS transform, the basic shape of a reference, and the custom properties.
- **Reason**: `ValueType.Equals` boxed the struct and compared the shared parts by reference, so a text with its own `font-family` was laid out three times in a clipped group (two box queries and the draw), twice in a masked group, and once per `use` instance with equal values.
- **Alternative**: compare the style keys of D50/D54 (a key names one style value; cheaper, but a style without a kept key, such as each `use` instance, would still lay out again); compare only the inherited properties (the layout holds the styles of its spans, which inherit, and the draw reads their fill and stroke, so a missed property would draw the wrong paint).
- **Where**: `src/ImageSharp.Drawing/Svg/Resolve/SvgComputedStyle.Equality.cs`, `Resolve/SvgResolver.Text.cs` (`GetTextLayout`), `Text/SvgTextResolveState.cs` (`LayoutCount`), `Resolve/SvgResolver.cs` (`ResolveDocument` is internal for the test); test `SvgResolverTests.TextLayouts_AreSharedByStylesWithEqualValues`.
- **To revisit**: a new member of the computed style, of `SvgTextStyle`, `SvgFilterStyle`, or `SvgGeometryStyle` must be added to `ValueEquals`; a missing member makes two styles that differ in it share a layout. The test `SvgResolverTests.ValueEquals_SeesEveryMemberOfTheComputedStyle` changes every settable member in turn and fails for a member that the comparison does not see.
- **Status**: chosen by the assistant, not confirmed by the user; 29 November 2026.

#### D60. transform-box: fill-box on a nested svg or a symbol refers to the box of its content in content coordinates

- **Question**: which box does `transform-box: fill-box` (or `stroke-box`) of a nested `svg` or a `symbol` use, and does a referencing `use` element size it?
- **Choice**: the box of the content in the coordinate system of the content (inside the view box and the `x` and `y` of the viewport), with the viewport size that the `use` element gives; its numbers apply in the user space of the element. A group (`g`) with `fill-box` around a nested `svg` keeps the box in its own user space.
- **Reason**: the Chromium oracle draws this for every probe (symbol and nested svg through `use`, the transform attribute, a direct nested svg, a viewport with `x` and no view box, percentages in the content of a sized symbol, a view box with an offset origin). The specification does not say in which coordinate system the box of an element that establishes a new coordinate system is taken; D1 then takes Chromium. Before, the render walk took the box in the user space of the element without the size of the `use` element, and the box walks with it.
- **Alternative**: the box in the user space of the element (mapped through the view box), which is the object bounding box that the ancestors use; this renderer drew that before.
- **Where**: `src/ImageSharp.Drawing/Svg/Resolve/SvgResolver.Geometry.cs` (`TryGetStyledLocalTransform`, `TryGetViewportContentBox`), `Resolve/SvgResolver.cs` and `Resolve/SvgResolver.ClipShape.cs` (the callers pass the size of the `use` element); tests `SvgSvg2FeatureTests.FillBoxOfAViewport_IsTheBoxOfItsContent`, `FillBoxOfASymbol_TakesTheSizeOfTheUseElement`.
- **To revisit**: nested viewports with `fill-box` at every level still compute the box of their content once per level in the walk (their boxes are not kept, D55).
- **Status**: chosen by the assistant, not confirmed by the user; 29 November 2026.

#### D61. The walk asks for the box of transform-box with the style key and depth of the element

- **Question**: may the walk take the box of a group with `transform-box: fill-box` from the boxes that box queries of its ancestors kept (D55)?
- **Choice**: yes. The render walk and the stroke box walk ask for that box with the style key and the depth of the element, so a group takes the kept box; before, the context had no key and every level computed the box of its whole subtree again. The depth of the walk and of the box walks counts the same way, so the keys meet.
- **Reason**: nested groups with `fill-box` around 1,000 shapes loaded in 10 to 41, 28, and 125 ms at depths 20, 100, and 400 (quadratic); now 12, 13, and 16 ms (load, best of three runs on a shared machine).
- **Alternative**: pass the box down from the walk (the walk does not compute boxes before it needs them); a separate cache keyed by element.
- **Where**: `src/ImageSharp.Drawing/Svg/Resolve/SvgResolver.cs` (`ResolveElement`, the overload of `TryGetLocalTransform` with depth and key), `SvgResolver.ClipShape.cs` (`TryGetChildrenStrokeBoundingBox`), `SvgResolver.Geometry.cs`; test `SvgSvg2HostileDocumentTests.FillBoxTransformsOfNestedGroups_LoadInLinearTimeInTheDepth`.
- **To revisit**: the argument of D55 (a key implies one reference chain) now also covers these queries; a document with `fill-box` groups creates the style cache of D54 at its first such group.
- **Status**: chosen by the assistant, not confirmed by the user; 29 November 2026.

#### D62. Font chains share the fallback order after the family list

- **Question**: may chains with different `font-family` lists share the part of the fallback order that does not depend on the list?
- **Choice**: yes. A chain keeps the faces of its own list; the fallback families, the default family, and the collection are one `SvgFontFallback` per weight, style, stretch, and kind of list (a list that matched a face, or one that matched none, where the default family is the primary family). It caches its answers per code point and per sequence. The chain keeps no cache of its own.
- **Reason**: the selected face of a character is the first face of the order that has it, and a face of the shared order that is also in the list of the chain was tried before without success, so the answer does not change (the face dump of all 1,844 SVG files of the test inputs, with two font setups each, is equal). With 2,000 `tspan` elements with distinct family lists and one emoji each, the load allocated 10.3 MB more than with one shared list (system fonts) and 4.1 MB (test fonts); now 0.85 MB and 1.5 MB.
- **Alternative**: one cache of answers per code point for the whole load (the answer depends on the list, so the key would be the list); keep a per-chain cache for long lists (a list that matches many faces now tests each of them for every grapheme that the primary face lacks; each test is a cmap lookup).
- **Where**: `src/ImageSharp.Drawing/Svg/Text/SvgFontFallback.cs`, `Text/SvgFontChain.cs`, `Text/SvgFontMatcher.cs` (`GetFallback`, `CollectionScans`); test `SvgResolverTests.FallbackOrder_IsSharedByDistinctFamilyLists`.
- **To revisit**: the time of the 2,000-element document was not separated on the shared machine; the allocation was.
- **Status**: chosen by the assistant, not confirmed by the user; 29 November 2026.

#### D63. Media features take the values of the Chromium oracle for an SVG document rendered as an image

- **Question**: which media features are known, and what values do they have?
- **Choice**: the values that the Chromium oracle reports when it renders an SVG document as an image: `prefers-color-scheme: light`, `prefers-reduced-motion`, `prefers-contrast`, and `prefers-reduced-transparency: no-preference`, `color-gamut: srgb`, `dynamic-range: standard`, `hover`, `any-hover`, `pointer`, `any-pointer`: `none`, `scripting: none`, `update: fast`, `forced-colors: none`, `display-mode: browser`, `overflow-block` and `overflow-inline: scroll`, `device-posture: continuous`, `resolution: 1dppx` (also `dpi`, `dpcm`, `x`), `color`, `color-index`, `monochrome`, and `grid`: 0, and one viewport segment on each axis. `inverted-colors`, `prefers-reduced-data`, `video-dynamic-range`, and features that Chromium does not know stay unknown. Lengths, integers, and ratios take math functions. The media types were already as in Chromium.
- **Reason**: rules under such queries never applied; the case that counts is the image rendering of the oracle, where 277 of 284 probe queries now draw as in Chromium (before: 175, mostly the media types, the size queries, and queries that are false or unknown in both).
- **Alternative**: load options for the color scheme and the other preferences (new public API; D25 also has no color scheme); `color: 8` for a color screen (Chromium reports 0 in the image case).
- **Where**: `src/ImageSharp.Drawing/Svg/Css/SvgCssMediaQuery.cs`; test `SvgStyleSheetTests.Media_EvaluatesTheFeaturesOfAnImageAsChromium`.
- **To revisit**: not as in Chromium: `device-width`, `device-height`, `device-aspect-ratio` stay unknown (Chromium reports a device of size 0, and matches `(device-aspect-ratio: 1/1)`); a math function of a resolution is unknown (Chromium evaluates `calc(1dppx)`); an exact value compares exactly, as Media Queries 4 defines, where Chromium matches `(resolution: 37.7dpcm)` (it rounds a dpcm value to whole dpi) and `(width: 100.01px)`.
- **Status**: chosen by the assistant, not confirmed by the user; 29 November 2026.

#### D64. A number without a unit is a length in a style sheet only for the properties that SVG defines; a style attribute also takes it for the properties of the unitless length quirk

- **Question**: where may a length be a number without a unit?
- **Choice**: in a presentation attribute, for every property. In a style sheet, only for the properties that SVG defines (`stroke-width`, `stroke-dasharray`, `stroke-dashoffset`, `baseline-shift`, `kerning`, `x`, `y`, `cx`, `cy`, `r`, `rx`, `ry`); `font-size`, `letter-spacing`, `word-spacing`, `width`, and `height` need a unit there. A `style` attribute takes the number for these five properties too. `transform-origin` needs a unit in a style sheet and in a `style` attribute. Zero needs no unit anywhere. A value that `var()` substitutes is read as in a style sheet.
- **Reason**: the Chromium oracle draws exactly this (probes of the presentation attribute, the `style` attribute, and a style sheet for each property; `height` was not probed and is taken as `width`). For style sheets the specification says the same: SVG 1.1 makes the unit optional only for its own properties ("For properties defined in CSS2, a length unit identifier must be provided"; quoted from memory), and SVG 2 adds `<number>` to the grammar of the three stroke properties. For `style` attributes the specification says otherwise: CSS Style Attributes gives the attribute the grammar of a declaration block, so the number is invalid there. This entry does not follow the order of D1 for `style` attributes: the renderer took the number there before the review, Chromium draws it, and a declaration such as `style="font-size:12"` would stop applying (inference: documents with such declarations exist; none was counted).
- **Alternative**: need the unit in `style` attributes as well, as the specification says (the fix package built this first; it rejects declarations that loaded before and differs from Chromium); keep taking the number everywhere (the state before the review, which differs from Chromium and from the specification in style sheets).
- **Where**: `src/ImageSharp.Drawing/Svg/Css/SvgPropertyParser.cs` (`TryParsePresentationAttribute`, `ParseStyleAttribute`, the `SvgDeclarationOrigin` of the parser, `IsUnitlessInCss`, the `font-size` and `transform-origin` cases), `SvgPropertyParser.Text.cs` (spacing), `SvgPropertyParser.Geometry.cs` (`width`, `height`), `Parsing/SvgReader.cs`; tests `SvgStylePropertyTests.UnitlessLengths_NeedAUnitInAStyleSheet_ForPropertiesThatCssDefines`, `SvgPropertyParserTests.TryParsePresentationAttribute_ReadsTransformOriginWithoutUnits`.
- **To revisit**: the `style` attribute rule against D1; a number that `var()` substitutes in a `style` attribute (not probed in Chromium); the `font` shorthand, which this change does not touch; the SVG 1.1 sentence, which was quoted from memory.
- **Status**: chosen by the assistant, not confirmed by the user; 29 November 2026.

#### D65. A dash pattern that the walker cannot advance along leaves the path unsplit, and a cubic with a control point that is not finite keeps its end points

- **Question**: what does the core draw for a dashed stroke whose dash walk cannot advance (a split that rounds back to the current point because the coordinates are far from the origin, a contour with a point that is not finite, a pattern whose lengths overflow), and for a cubic curve with a control point that is not finite?
- **Choice**: the path stays unsplit, so the stroke is solid, which is what `SplitPathExtensions.GenerateDashes` already did for a pattern with too many dashes (fork issue 5). The cubic adds only its end points.
- **Reason**: before, the walk did not end, and the subdivision of the cubic ran to its depth limit (millions of points). Both are core code that the SVG renderer reaches with values from a document, so the cases need an end; a solid stroke is the fallback that the method already had.
- **Alternative**: throw for geometry that cannot be dashed or flattened; draw nothing for it. Neither was tried.
- **Where**: `src/ImageSharp.Drawing/SplitPathExtensions.cs` (`GenerateDashes`), `src/ImageSharp.Drawing/CubicBezierLineSegment.cs` (`Flatten`); tests `PathTests.GenerateDashes_ReturnsForAPatternItCannotWalk`, `BezierLineSegmentTests.NonFiniteControlPoint_KeepsOnlyTheEndPoints`, `SvgDocumentHostileInputTests.ExtremePathAndDashValues_RenderInBoundedTime`.
- **To revisit**: this is upstream code changed on the SVG branch; upstream may choose another fallback.
- **Status**: chosen by the assistant, not confirmed by the user; 29 November 2026.

#### D66. The anchor of a text chunk with mixed directions: the place follows the text element, start and end follow the element of the first character

- **Question**: where does `text-anchor` place a chunk whose first character belongs to an element with another `direction` than the `text` element?
- **Choice**: the chunk is placed along the inline direction of the `text` element, and `start` and `end` name the sides by the direction of the element of the first character of the chunk (SVG 2, 11.5.1).
- **Reason**: before, such a chunk was a full or half extent away from its anchor. The Chromium oracle draws the five cases of the test with the same ink columns, within one pixel.
- **Alternative**: take both from the `text` element (simpler; differs from the specification and from Chromium when a `tspan` changes the direction).
- **Where**: `src/ImageSharp.Drawing/Svg/Text/SvgTextAnchoring.cs`, `SvgTextAnchoring.Direction.cs`; test `SvgTextDirectionTests.TextAnchor_FollowsTheDirectionOfTheElementOfTheFirstCharacter`.
- **To revisit**: nothing known.
- **Status**: chosen by the assistant, not confirmed by the user; 29 November 2026.

#### D67. Blur and morphology process their output in chunks of columns; morphology no longer renders in bands of the engine

- **Question**: how are the working images of `feGaussianBlur` and `feMorphology` bounded, which have the width of the output and the rows of the input in reach?
- **Choice**: the output is processed in chunks of columns, so a working image has at most as many pixels as the larger of the input and the output. `feMorphology` splits its two passes itself and is not a banded primitive of the engine any more, because every band repeated the horizontal pass.
- **Reason**: the working images were outside `SvgLimits.MaxFilterPixels` (a wide output of a tall input allocated far above the limit). The stage profile of FilterBlur, FilterChain, and FilterShadows at 1000 pixels showed no change (3 alternating rounds).
- **Alternative**: count the working images against the pixel limit and lower the resolution of the filter (changes output for filters that run at full resolution today).
- **Where**: `src/ImageSharp.Drawing/Svg/Filters/SvgFeGaussianBlur.cs`, `SvgFeMorphology.cs`; tests `SvgFilterHostileDocumentTests.WideOutputOfATallInput_AllocatesNoBufferFarAboveThePixelLimit`, `MorphologyRadiusAboveTheImage_AllocatesNoMoreOnFourThreads`.
- **To revisit**: the working images are not counted by `MaxFilterTotalPixels` (D69); each is bounded by `MaxFilterPixels`.
- **Status**: chosen by the assistant, not confirmed by the user; 29 November 2026.

#### D68. A canvas of a region translates brushes and apply rectangles by its destination offset

- **Question**: should a draw on a canvas from `DrawingCanvas.CreateRegion` place brushes, layer effects, and `Apply` at the offset of the region, as it places geometry and clips, and what about a canvas created over a part of a buffer?
- **Choice**: yes, on the CPU backend, for every canvas whose destination offset is not zero. `DrawingCanvasBatcher<TPixel>.PrepareCommand` bakes the offset into the brush transform (a translation after the command transform) for fill, stroke, line, and polyline commands; the offset is a new internal `init` property `BrushOffset` of `CompositionCommand` and `StrokePathCommand`, which defaults to the destination offset and which a glyph sets to the offset of the state (the destination offset of a glyph also carries the whole-pixel glyph position); `FlushScene` moves the rectangle of an apply item by the offset, and `DefaultDrawingBackend.ExecuteApplyItem` subtracts the absolute origin of every target, the root target included. A draw on a region canvas now gives the pixels of the same draw on the root canvas at the offset of the region. A canvas over a whole image has a zero offset and draws as before; a root canvas over a part of a buffer (`Buffer2DRegion` with a non-zero origin) has a non-zero offset, so its gradients now follow its local coordinates too.
- **Reason**: the canvas documents its coordinates as local to the frame (`DrawingCanvas{TPixel}` constructor, `DRAWING_CANVAS.md`); the geometry already followed them, so the brushes and effects drew at the wrong place (25,600 of 40,000 pixels of a gradient, 19,192 of a blur layer, `issue-region-canvas-brushes-and-effects.md`).
- **Alternative**: translate by the offset relative to the root canvas only (keeps the old output of a root canvas over a part of a buffer, which places gradients in the coordinates of the buffer); fix `ExecuteApplyItem` only for layer targets (the root target keeps its local read, which is right only for a zero offset); leave the WebGPU apply encoding as it is (it computes the rectangle the same way; not changed in this package, because it cannot run here).
- **Where**: `src/ImageSharp.Drawing/Processing/DrawingCanvasBatcher{TPixel}.cs` (`GetBrushTransform`, `PrepareCommand`, the brush-transform flags of the `Add*` methods), `Processing/Backends/CompositionCommand.cs` and `StrokePathCommand.cs` (`BrushOffset`), `Processing/DrawingCanvas{TPixel}.cs` (`CreateTextCompositionCommand`), `Processing/Backends/FlushScene.cs` (apply item), `Processing/Backends/DefaultDrawingBackend.cs` (`ExecuteApplyItem`); tests `DrawingCanvasTests.CreateRegion_DrawEqualsDrawAtRegionOffset`, `SvgDocumentRenderTests.DrawSvg_OnRegion_EqualsDrawAtRegionOffset`; `DRAWING_CANVAS.md` ("What CreateRegion Really Means"), `DEFAULT_DRAWING_BACKEND.md` ("Apply Barriers").
- **To revisit**: `WebGPUSceneEncoder.TryAppendApplyCommand` needs the same change as `FlushScene` (read from the code, not run). A `PatternBrush` (hatch) tiles from the origin of the target, not of the region; it equals the draw at the offset before and after, which is the rule of this entry, but a hatch on a region canvas does not start at the corner of the region.
- **Status**: chosen by the assistant, not confirmed by the user; 29 November 2026.

#### D69. The images of one filter run have a total pixel limit, which lowers the resolution like the limit of one image

- **Question**: how is the memory of one filter run bounded when a primitive reads many named results that are all alive at once, and what happens at the bound?
- **Choice**: a new public limit `SvgLimits.MaxFilterTotalPixels` (default 268,435,456 = 16 × 4096², the default of `MaxLayerPixels`), halved like `MaxFilterPixels` for deeply nested filters. The plan of a run sums, along the order of `Execute`, the pixels of `SourceGraphic`, `SourceAlpha`, the results that later primitives still read, the output being computed, and a copy of each distinct input of a primitive that does not handle color spaces (counted even when no conversion is needed), plus the result of the previous filter of a chain. When the largest sum exceeds the limit, the plan lowers the scale of filter space, as it does for one image above `MaxFilterPixels`, and the result is drawn scaled up.
- **Reason**: the existing limit of one image degrades instead of failing, so a document with a filter at the limit still draws; the total does the same. 200 `feFlood` results read by one `feMerge` held (n + 2) × the area alive (202 MB at 512 × 512, about 12.8 GB at 4096 × 4096). The default follows the total layer limit of one draw; the largest sum over the SVG files of the input directories is 36,390,000 pixels (`tests/Images/Input/Svg` drawn at a long edge of 4000, the benchmark corpus at its largest size; the resvg suite at 500: 1,387,200), 7.4 times below the default, and no image of the suite changed.
- **Alternative**: throw `InvalidImageContentException` at the total, as `MaxLayerPixels` does (a document would stop rendering where the single-image limit lets it render); count the copies only for inputs in another color space (exact, but needs the color space of every result at plan time, which `feImage` and primitives that handle color spaces set themselves); a default of 4 × `MaxFilterPixels` (an ordinary filter at 4096 × 4096 with five results alive would already lower its resolution).
- **Where**: `src/ImageSharp.Drawing/Svg/SvgLimits.cs` (`MaxFilterTotalPixels`), `Svg/Filters/SvgFilterEngine.cs` (`CreatePlan`, `ComputeLivePixels`), `SvgFilterNode.cs` (`MaxTotalPixels`), `SvgResolver.Filter.cs`; test `SvgFilterHostileDocumentTests.ManyNamedResults_StayWithinTheTotalPixelLimit`, `SvgDocumentTests.Options_Phase2Defaults`, `Options_RejectInvalidPhase2Values`.
- **To revisit**: the name and the default of the public limit; the working buffers inside a primitive (the blur passes, the drop shadow images) are not counted; they are bounded by `MaxFilterPixels` each.
- **Status**: chosen by the assistant, not confirmed by the user; 29 November 2026.

#### D70. The kept renders of the pattern tiles of a document have a bound of 4096 × 4096 pixels in total, with least recently used eviction

- **Question**: how many pixels of pattern tile renders may a document keep for later draws, and does the bound belong to the scene cache?
- **Choice**: a bound of its own: an internal constant `SvgPatternTileStore.MaxPixels` = 16,777,216 pixels (64 MB) for all tiles of one document together, nested patterns included, with the least recently used render dropped first, of any tile. A tile still keeps at most 4 renders (now the least recently used of its own goes first; it was the oldest). A render larger than the bound (possible only when `MaxPatternTilePixels` is raised above it) is not kept and renders at each draw. Dropped renders are managed arrays, so commands that still sample them stay valid.
- **Reason**: the per-pattern cache bounded each pattern to 4 renders but not the number of patterns: 48 patterns with a 1024 × 1024 tile kept about 100 to 200 MB (measured with the garbage collector, noisy). The scene cache (D43) is off when `CacheScenes` is false and counts its bytes from the allocations of the whole process, so tiles counted there would be bounded only when the cache is on and would compete with scenes. 64 MB matches the bytes that the scene cache keeps at most and one tile at the default `MaxPatternTilePixels`.
- **Alternative**: count tile pixels against the scene cache bound; a bound proportional to `MaxPatternTilePixels`; render a tile again at each draw when the total is reached (instead of dropping the least recently used one); a public option.
- **Where**: `src/ImageSharp.Drawing/Svg/Rendering/SvgPatternTileStore.cs`, `SvgPatternTile.cs`, `Svg/Resolve/SvgResolver.Pattern.cs` (one store per resolve), `SvgDocument.Render.cs` (`PatternTiles`, read by the tests); test `SvgPaintContentTests.DrawSvg_KeptPatternTilesStayWithinTheBoundOfTheDocument`.
- **To revisit**: the bound is per document; many documents each keep up to 64 MB, as for the scene cache.
- **Status**: chosen by the assistant, not confirmed by the user; 29 November 2026.

#### D71. A pattern tile renders with the configuration of the draw that asks for it, into a managed array

- **Question**: with which configuration does a pattern tile render, and what does a kept tile hold when the next draw uses another configuration?
- **Choice**: the configuration of the draw that asks for the tile (its memory allocator and degree of parallelism; `SvgDeferredPaint.Resolve` takes it from the canvas). The pixels go into a managed array that belongs to no allocator, as before, so a kept render holds no memory of any allocator; a later draw with another configuration uses the kept render as it is, because the pixels do not depend on the configuration.
- **Reason**: `Configuration.Default` ignored the caller's allocator (an allocator with a limit, or a pooled allocator of another library) and degree of parallelism for the working buffers of the tile render. Rendering with the caller's configuration and keeping only the managed result is the "copy" option without a copy.
- **Alternative**: keep tiles per configuration (more renders kept, a reference to each configuration); render into a buffer of the allocator of the first draw (a kept tile would hold memory of that allocator across later draws with another one).
- **Where**: `src/ImageSharp.Drawing/Svg/Rendering/SvgPatternTile.cs` (`GetTexture`, `Render`), `SvgPatternPaint.cs`, `SvgDeferredPaint.cs`, `SvgImagePaint.cs`, `SvgEmitter.cs`; test `SvgPaintContentTests.DrawSvg_PatternTileRendersWithTheConfigurationOfTheDraw`.
- **To revisit**: the managed tile array is not counted by an allocator with an accumulative limit; it is bounded by `MaxPatternTilePixels` and the store bound.
- **Status**: chosen by the assistant, not confirmed by the user; 29 November 2026.

#### D72. The flatness tolerance of a cubic never goes below the rounding error of its test; no limit on the radii of arcs and no load limit on points

- **Question**: where is the number of points of flattened curves bounded: in the arc conversion (an arc with radii that single precision cannot place within the tolerance becomes a line), in a limit on the flattened points of a load, or in the flattening of a cubic?
- **Choice**: in `CubicBezierLineSegment`: the squared tolerance of a cubic is `max((1/64)², (m × 2^-21)²)` with `m` the largest absolute coordinate of its control points at the flattening scale, the rounding error of the flatness test in single precision. Nothing changes while `m` ≤ 32768; above that a cubic gives at most about 2^11 points. No change in `ArcLineSegment`, no new limit.
- **Reason**: the cost came from the flatness test failing on rounding noise at every depth for any cubic with large coordinates (an arc of radius 10^7 gave 547,143 points; a path of 1000 such arcs took 22 s to load and 22 GB of allocations in the SVG reader). With the bound: about 1,900 points per such arc and 115 ms for the 1000 arcs. A line for an arc with large radii would lose the long sides of the half ellipse that cross the image, which Chromium draws for radii from 10^3 to 10^10 and the renderer draws the same way up to 10^7 (`pkgF1/arc`); the arc renders of radii 20 to 3.4 × 10^37 are byte for byte the same before and after. A load limit on points would fail documents whose cost is now bounded per curve.
- **Alternative**: the line substitution of the brief, derived from `r × 2^-24 > 1/64` (r > 2^18 = 262,144); a limit `SvgLimits.MaxPathPoints` on the points of a load; both.
- **Where**: `src/ImageSharp.Drawing/CubicBezierLineSegment.cs` (`GetFlatnessSqrTolerance`, `SubdivideAndAppend`); tests `BezierLineSegmentTests.FarFromTheOrigin_FlattensToABoundedNumberOfPoints`, `ArcLineSegmentTest.ExtremeRadius_FlattensToABoundedNumberOfPoints`; private report `private-arc-flattening.md`.
- **To revisit**: a document still pays up to about 63 points per character of path data (an ordinary arc about 5); no limit bounds the points of a document. The renderer draws nothing for arcs of radius 10^10 and above, where Chromium draws the long sides (unchanged by this package).
- **Status**: chosen by the assistant, not confirmed by the user; 29 November 2026.

#### D73. Equal selector parts share one matcher table, and the tables of a load have a byte limit that fails the load

- **Question**: how is the memory of the memo and position tables of the selector matcher bounded without a quadratic match?
- **Choice**: tables are keyed by the structure of the part of the selector that they depend on (`SvgCssSelectorEquality`): the `of S` positions and the memo of a functional pseudo-class by the argument list, the memo of a subsequent-sibling scan by the compounds from the leftmost one to the scanned one. Parts written the same way share one table. The total bytes of all tables (2 bits per element per memo, 8 bytes per element per `of S` list, 20 bytes per element for the sibling positions) are charged against a new public limit `SvgLimits.MaxSelectorTableBytes` (default 64 MB); a load that exceeds it throws `InvalidImageContentException`.
- **Reason**: 500 rules `:nth-child(1 of rect){}` over 20,000 rectangles allocated 84 MB (one table per rule); with shared tables the load allocates 7 MB, and the result of every match is unchanged (the cascaded styles of all 1,848 SVG files of the test input directories are equal before and after). Different parts over many elements (500 different `of S` lists over 20,000 rectangles, 80 MB of tables) cannot be shared; the limit bounds them as the brief's fallback. 64 MB matches the scene cache bound; the largest total over the SVG files of the input directories is 1,356 bytes.
- **Alternative**: tables only for the parents that are asked (does not help when one parent holds all elements); a running position per selector for queries in document order (memory per selector constant, but out-of-order queries would rescan siblings, which can be quadratic); release tables after a rule set (all rules are in one sheet in the measured case); degrade to a scan without tables at the limit (quadratic).
- **Where**: `src/ImageSharp.Drawing/Svg/Css/SvgCssSelectorEquality.cs`, `SvgCssMatcher.cs` (`GetPrefixMemo`, `GetArgumentMemo`, `TryGetFilteredPosition`, `Charge`, `MaxTableBytes`), `Svg/SvgLimits.cs` (`MaxSelectorTableBytes`), `Svg/Parsing/SvgReaderOptions.cs`, `SvgReader.cs`, `SvgDocument.cs`; tests `SvgSelectorTests.Matching_ManyRulesWithTheSameOfList_AllocateOneTable`, `Matching_ManyRulesWithTheSamePart_ShareOneTable`, `Matching_TablesStayWithinTheSelectorTableLimit`.
- **To revisit**: the name and default of the public limit; equal parts written in another order (`.a.b` and `.b.a`) do not share.
- **Status**: chosen by the assistant, not confirmed by the user; 29 November 2026.

#### D74. A discrete transfer function is evaluated exactly on the input value, where Chromium rounds the input to an 8-bit level

- **Question**: on which value does `feFuncX type="discrete"` take its step: the exact input in the color space of the primitive, or the input rounded to an 8-bit level?
- **Choice**: the exact input (Filter Effects 1: "For a value C < 1 find k such that k/n ≤ C < (k + 1)/n; the result C' is vk; if C = 1 then C' = vn-1"), computed in single precision from the unpremultiplied 8-bit pixel and converted to the color space of the primitive. The function is evaluated per pixel; the other functions keep their 256-entry table.
- **Reason**: D1 puts the specification first. The table lookup with interpolation blended two steps for every input between two levels (fill rgb(156) in linearRGB with "0 0.5 1": 167, where the function gives 0). Chromium draws 187 there (it rounds the linear value 0.3324 to level 85, which is exactly 1/3); for translucent pixels and for sRGB inputs Chromium and the exact function agree up to the rounding of a premultiplied value (rgb(170) at opacity 0.5: both 128).
- **Alternative**: look the input up at the nearest 8-bit level (Chromium's output in linearRGB; steps move by up to half a level); keep the interpolation (matches neither).
- **Where**: `src/ImageSharp.Drawing/Svg/Filters/SvgFeComponentTransfer.cs` (`CreateDiscrete`, `Step`, `Apply`); test `SvgFilterTests.ComponentTransfer_DiscreteIsAStepFunctionOfTheExactInput`.
- **To revisit**: `table` and `gamma` also deviate from the exact function for inputs between levels (up to 3.4 levels for a table near a breakpoint that is not on a level, up to 102 levels for gamma with exponent 0.1 near 0, 4 levels at exponent 0.5; under 0.003 levels for exponents of 1 and above). Not changed: an exact gamma needs a power per channel per pixel.
- **Status**: chosen by the assistant, not confirmed by the user; 29 November 2026.

## Part B: Improvements Proposed and Not Built

Phase 7 (`SVG_DESIGN.md` 22) took up most of these; the third column names its package, and section 22 gives the outcome. "Not in phase 7" means that phase 7 did not take the item up.

| Proposal | Described in `SVG_DESIGN.md` | Phase 7 package |
|---|---|---|
| A cache of prepared scenes inside `SvgDocument`, with one option to turn it off | 19.4 ("A cache of prepared scenes in the document"), 19.5 | R1 |
| Mask effects that run on the layer rows in place, without a new `Image` and processor per mask band | 19.2, 19.5, 21.7 | R2 |
| Independent filtered elements rendered in parallel | 19.3, 21.7 | R2 |
| A pool for filter buffers above 4 MiB, beside the pool of ImageSharp | 19.5 ("Can our code avoid the boundary"), 21.7 | R2 |
| A cache of converted texture rows for the replay of filter results | 19.3 ("Gap to Svg.Skia after the work") | R2 |
| A write-back of a mask effect that copies the processed pixels where the coverage is 1 | 19.2 ("Gap that remains to Svg.Skia") | Not named; R2 covers the mask effects |
| A blend of a partly covered row without the round trip through `Vector4` | 19.1, 21.6, 21.7 | R3 |
| One fill per run of glyphs with equal paint | 19.4 ("What was not done, and why") | R3 |
| Prepared geometry or coverage of a glyph shared between its instances (a glyph cache) | 19.4, 21.7 | R3 |
| The computed style of an element reused by the box walks, and cached `var()` substitutions, charged to the substitution budget | 18.6, 19.4 | R4 |
| A cache of the parsed result of a substituted value, per property and text, charged to the table of math functions | 22.4 | Found by R4, not built |
| A scene render of shapes under nested clips that does not grow with the depth times the shapes (for example, nested clips with rectangular regions combined into one) | 22.6 ("What remains") | Found by R6, not built; where the cost comes from in the renderer is not known |
| A stroke box of `clip-path` basic shapes without the stroke outline | 18.6, 19.4 | Not in phase 7 |
| Bounds of curves from their control-point hull or extrema instead of a flattening | 18.6 | Not in phase 7 |
| A clear of a whole-pixel rectangle that skips the coverage | 19.2 | Not in phase 7 |
| A cheaper radial gradient position | 19.1 | Not in phase 7 |
| Drawing the nodes of an embedded SVG image from the nested document instead of copying them per instance | 19.4, 19.5 | Not in phase 7 |
| Pooling only the arrays without references in the load tables | 19.5 | Not in phase 7; the user decided to keep the pooled arrays |
| `currentColor` inside `color-mix()`, relative colors, and `light-dark()` | 17.7 | Not in phase 7 (a feature, not performance) |
| A fuzz target for `SvgDocument.Load` | 10 | Not in phase 7 |
| `@supports`, `@namespace` prefixes in selectors, CSS nesting, and the `all` property | 22.8 ("Open after the review") | Found by the code review, not built (features) |
| Exact `table` and `gamma` transfer functions for values between two 8-bit levels | 22.8, D74 | Found by the code review, not built; an exact `gamma` needs a power per channel and pixel |
| A limit on the flattened points of a document | 22.8, D72 | Found by the code review, not built |
| A math function that mixes a percentage with a font-relative length, computed at the declaring element (`stroke-dasharray`, `stroke-width`, `stroke-dashoffset`) | 22.8, D56 | Found by the code review, not built |
| The apply rectangle of the WebGPU backend on a region canvas | 22.8, D68 | Found by the code review, not changed: the backend cannot run on the machine of the review |

## Part C: Defects of Upstream Code Tracked as Issues in the Fork

Each issue has a reproduction against upstream `main` and a suggested fix. Every issue has a target label (`upstream: ImageSharp.Drawing` or `upstream: Fonts`) and a severity label; the severity scale is D41. "Fixed on the branch" means that a commit of the SVG branch changes the core code.

| Issue | Title | What the SVG code does around it |
|---|---|---|
| 1 | A region clip under a scale draws a row twice | Nothing. The double draw and the coverage restore of `ApplyCoverageRun` were checked and not changed; no image of the test suite depends on them (19.2). |
| 2 | `Fill(Pen, IPath)` flattens the stroke in local units (upstream issue 439) | A workaround: the emitter uses `Fill(Pen, IPath)` only when the transform does not enlarge and builds its own outline otherwise (D31, 20.3). |
| 3 | `ArcLineSegment` flattens once at construction | A workaround for `rect` only: the corners are cubic curves (`SvgResolver.CreateRect`). Arcs of path data still use `ArcLineSegment` (D28, 14.3). |
| 4 | Zero-length dashes are dropped | Nothing. `painting/stroke-dasharray/0-n-with-round-caps` and `0-n-with-square-caps` fail for this reason. |
| 5 | A dashed stroke becomes solid above 5,000 dashes | Nothing. |
| 6 | A canvas wider than 8,388,608 pixels fails | A workaround for document sizes: the side limit of 65,535 pixels (D32). A caller's own wide canvas still fails. |
| 7 | Test utilities do not truncate output images | A workaround in the method: the comparisons of phase 6 empty the output directory before each run (19.3, "Test output"). |
| 8 | Four benchmarks cannot run on Linux (`FillTiger`, `FillParis`, `DrawPolygon`, `FillPolygon`) | Nothing in the benchmarks; phase 6 measures the same fill and stroke code with the SVG Tiger and Paris documents (19.1). |
| 9 | Expose the bidirectional algorithm (Fonts) | A workaround: a temporary local copy in `Svg/Text/Bidi`, with three changes to its cost (D33, 15.4). |
| 10 | `TextShaper` cannot turn off default features (Fonts) | A partial workaround: for `letter-spacing`, `font-variant-ligatures: none`, and `"liga" 0` each grapheme is shaped again on its own. `calt`, `clig`, and feature values above 1 are not available (15.4, 17.6). |
| 11 | `ShapeRun` has no context text (Fonts) | Nothing. Arabic letters do not join across a `tspan` boundary; `SvgTextDirectionTests` records the case (15.5). |
| 12 | `TryParseSvgPath` rejects exponents | Fixed on the branch (commit `3596f37`): the path parser uses the number scanner of the SVG code. |
| 13 | `TryParseSvgPath` after `Z` | Fixed on the branch (commit `ae0c851`, in the `Z` case of the parser in `Path.cs`). |
| 14 | A path clip rasterizes a whole band per row | Fixed on the branch (commit `ad5c324`): `PathClipBand` keeps the rows of the last band per clip (19.2 item 2). |
| 16 | A retained scene follows later changes to the caller's `GraphicsOptions` object | Nothing. Found by package R2 (22.2). |
| 17 | Kerning in a right-to-left run changes the wrong gap (Fonts) | Nothing. `text/unicode-bidi/bidi-override` of the resvg suite fails for this reason. |
| 18 | A font with only colour bitmap glyphs (`CBDT`/`CBLC`) throws at its first use (Fonts) | Nothing. The emoji of the three emoji tests of the resvg suite draw monochrome from Noto Emoji or not at all; the SVG text code draws colour glyphs as monochrome outlines in any case. |
| 19 | A canvas from `CreateRegion` draws gradients, layer effects, and `Apply` at the wrong place | Fixed on the branch for the CPU backend (D68): the batcher bakes the offset of the canvas into the brush transform, and an apply item holds an absolute rectangle. `DrawSvg` on a region canvas placed gradients, patterns, filters, and masks wrongly before. The apply rectangle of the WebGPU backend is not changed. |
