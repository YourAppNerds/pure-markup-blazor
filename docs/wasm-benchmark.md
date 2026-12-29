# WebAssembly benchmark

Back to the [README](../README.md). Server-side numbers (BenchmarkDotNet) are in [benchmarks/README.md](../benchmarks/README.md).

## What it measures
Two cases, each written as `.razor` (`benchmarks/Baseline/`) and in PureMarkup (`benchmarks/PureMarkup.Blazor.Benchmarks/`).
These are the same files the server benchmark uses.
- **Table1000**: 1,000 rows (4 cells per row, a keyed row with a click handler, a link per row). Variants: `Markup`,
  `MarkupRules` (build-time CSS rules instead of class strings) and `MarkupPresets` (rules plus 2,000 `.Use(preset)` per
  render), plus two diagnostics for the cost of presets: `PresetInline` (the same output as `MarkupPresets`, no presets) and
  `PresetFields` (the presets read from static fields instead of getters). `RazorCompact` (`benchmarks/WasmBench/Table1000Compact.razor`, browser only) is the Razor table with each row on
  one line: a diagnostic for the first render, see below.
- **Page200**: a ~200-line page with 9 sections and 9 child components. Variants: `Markup` and `MarkupStatic` (static
  subtrees in `Static(...)`).

The CSS build step does not run for the bench (no `.pm.css` file is linked): rule class names come from the source
generator, so the render work is the same, but the styles are not applied. Layout and paint are not measured anyway.

`benchmarks/WasmBench` is a standalone Blazor WebAssembly app. It renders each implementation through the real
WebAssembly renderer and times it with a `Stopwatch` inside the browser:
- **Re-render**: toggle the selected row (or active section), then `StateHasChanged`. This runs synchronously: build, diff,
  and the batch applied to the DOM by `blazor.webassembly.js`. The page checks that the DOM shows the new selection afterwards.
- **BuildRenderTree only**: build into a reused `RenderTreeBuilder`, no diff and no DOM.
- **First render**: mount the component (build, diff, create the DOM).
- Diagnostics: BuildRenderTree into a new builder, the first round's first render (cold), gen-0 GCs during first renders,
  and the DOM node count.

Rounds alternate the implementations and rotate which one goes first. Each round warms up 10 times and averages 30 runs
(Page200: 300); the result is the median of the rounds. First render and the new-builder build are single samples per
round and the browser's timer moves in 0.1 ms steps here, so treat them as rough at Page200 scale.

## Run it
```
node benchmarks/wasm-bench.mjs                 # Release publish (trimmed), 7 rounds, both cases
node benchmarks/wasm-bench.mjs --no-publish    # reuse the last publish
node benchmarks/wasm-bench.mjs --aot           # needs the wasm-tools workload
node benchmarks/wasm-bench.mjs --case Page200  # one case
```
Options: `--rounds`, `--warmup`, `--iterations`, `--case`. The script publishes to the temp folder, serves it from a small
static server, opens it in headless Chromium (Playwright from `samples/WebApp`) and prints JSON and Markdown tables.

## Results (2026-11-21)
Trimmed Release publish, .NET 10.0.15, Chromium 158, Ryzen 5 9600X, Windows 11, 7 rounds. Interpreter: three runs; AOT
(`RunAOTCompilation=true`): two runs. Cells show the range over the runs. The machine is noisy: averaged metrics move by
up to 10% between runs, single-sample ones more.

### Table1000, interpreter
| | Razor | Markup | MarkupRules | MarkupPresets | RazorCompact |
|---|--:|--:|--:|--:|--:|
| Re-render (build + diff + DOM) | 6.7-7.4 ms | 8.7-9.2 ms | 8.7-9.1 ms | 10.3-10.6 ms | 4.9-5.2 ms |
| ratio to Razor | 1 | **1.24-1.36x** | 1.24-1.30x | 1.44-1.54x | 0.71-0.72x |
| BuildRenderTree only | 2.7-2.9 ms | 4.8-5.0 ms | 4.9-5.0 ms | 6.2-6.3 ms | 2.0 ms |
| First render (+ DOM) | 26.7-27.9 ms | 17.7-19.9 ms | 13.7-17.5 ms | 18.7-20.0 ms | 14.1-14.6 ms |
| ratio to Razor | 1 | 0.64-0.71x | 0.50-0.63x | 0.70-0.73x | 0.51-0.55x |
| First render, first round | 43-46 ms | 21-23 ms | 14 ms | 21-24 ms | 11-15 ms |

### Table1000, AOT
| | Razor | Markup | MarkupRules | MarkupPresets | RazorCompact |
|---|--:|--:|--:|--:|--:|
| Re-render (build + diff + DOM) | 1.51-1.69 ms | 1.68-1.88 ms | 1.74-1.81 ms | 2.14-2.33 ms | 0.85-0.89 ms |
| ratio to Razor | 1 | **1.11-1.12x** | 1.07-1.15x | 1.38-1.42x | 0.53-0.56x |
| BuildRenderTree only | 0.63-0.73 ms | 0.78-0.79 ms | 0.83-0.86 ms | 1.29-1.31 ms | 0.43-0.45 ms |
| First render (+ DOM) | 20.4-24.2 ms | 11.3-12.3 ms | 10.5 ms | 11.6-13.4 ms | 9.4 ms |
| ratio to Razor | 1 | 0.51-0.55x | 0.43-0.51x | 0.55-0.57x | 0.39-0.46x |
| First render, first round | 32-34 ms | 13-14 ms | 11 ms | 17-21 ms | 10 ms |

### Page200
| | Razor | Markup | MarkupStatic |
|---|--:|--:|--:|
| Re-render, interpreter | 94-108 us | 246-270 us (**2.46-2.61x**) | 158-161 us (1.49-1.68x) |
| BuildRenderTree only, interpreter | 40-41 us | 151-157 us (3.80-3.85x) | 94-95 us (2.31-2.39x) |
| First render, interpreter | 1.2-1.3 ms | 1.1-1.3 ms | 1.1 ms |
| Re-render, AOT | 23-26 us | 49-57 us (**2.12-2.22x**) | 34-35 us (1.35-1.47x) |
| BuildRenderTree only, AOT | 12 us | 30-35 us (2.44-2.87x) | 21-22 us (1.68-1.79x) |
| First render, AOT | 1.0-1.1 ms | 0.7-0.8 ms | 0.8 ms |

### Page200 with folding
Measured 2026-12-28 on the same PC, .NET 10.0.15, two runs each. The table above predates [folding](folding.md), which is now on by
default in Release builds. "Off" is `PureMarkupFold=false`. Razor is the range over all four runs of a mode; ratios are taken
within a run.

| | Razor | Markup, off | Markup, folded | MarkupStatic, folded |
|---|--:|--:|--:|--:|
| Re-render, interpreter | 74-77 us | 187-189 us (2.43-2.51x) | 109-111 us (**1.45-1.47x**) | 107-108 us (1.41-1.45x) |
| BuildRenderTree only, interpreter | 29-30 us | 110 us (3.68-3.75x) | 61 us (2.05-2.09x) | 62 us (2.09-2.11x) |
| First render, interpreter | 1.0-1.1 ms | 1.1-1.3 ms | 0.8-0.9 ms | 0.8 ms |
| Re-render, AOT | 18 us | 38-41 us (2.11-2.24x) | 22 us (**1.22-1.24x**) | 23-24 us (1.30x) |
| BuildRenderTree only, AOT | 8-9 us | 24-25 us (2.89-3.05x) | 13-14 us (1.53-1.57x) | 13-14 us (1.53-1.57x) |
| First render, AOT | 0.7 ms | 0.6-0.7 ms | 0.6 ms | 0.5-0.6 ms |

Findings:
- Table re-render: about 1.25-1.35x Razor under the interpreter and 1.11x under AOT, close to the server (1.13x).
  Absolute times are lower than in the first version of this page (11.3 ms Razor re-render): the harness changed (rotated
  order, a wrapper element, .NET 10.0.15), so compare ratios, not times, across dates.
- `MarkupRules` costs the same as `Markup`, as on the server.
- `MarkupPresets` was +1.2 to 1.4 ms per re-render over `MarkupRules` in these runs (+0.4 ms under AOT). Explained and
  mostly fixed since, see [What a preset costs](#what-a-preset-costs).
- Page200 was the weak case, as on the server (2.5x): Razor folds static HTML into markup frames, PureMarkup wrote every
  element. Release builds now fold constant subtrees too, which brings a re-render to about 1.45x (interpreter) and 1.23x (AOT),
  the same as writing `Static(...)` by hand.
- Presets record on first use: the first round's `MarkupPresets` first render is a few ms above its median.

## What a preset costs
Measured 2026-12-28, interpreter only, same PC, .NET 10.0.14 build, two runs each before and after the fix. Compare
`MarkupPresets` with `PresetInline`, not with `MarkupRules`: the mail preset adds a `rel` attribute to 1,000 links.

| Table1000, interpreter | MarkupRules | PresetInline | PresetFields | MarkupPresets before | MarkupPresets after |
|---|--:|--:|--:|--:|--:|
| Re-render (build + diff + DOM) | 6.2-6.3 ms | 6.3-6.4 ms | 6.5-6.7 ms | 7.2-7.4 ms | 6.7-6.8 ms |
| BuildRenderTree only | 3.5 ms | 3.6 ms | 3.7-3.9 ms | 4.4-4.5 ms | 3.9-4.0 ms |

Most of the cost was not in applying the preset. A preset getter calls `Preset.Once` on every use, which looked the preset up
by hashing and comparing the delegate: 0.6 to 0.7 ms per 2,000 uses. The lookup now goes by delegate instance first, which
costs about 0.2 ms. `.Use` and the merge in `MarkupRenderer.WriteElementAttrs` take another 0.2 ms. In all, a preset costs
about 0.2 us per use in BuildRenderTree, down from 0.4 us. AOT was not measured again.

## Why the table's first render is lower than Razor's
Explained: it is not PureMarkup being fast, it is the Razor baseline doing more DOM work. `Table1000.razor` has the cells
of a row on separate lines, so Razor emits the whitespace between them as 3 markup frames per row (3,001 in all; the
server benchmark's frame count, 17,005 vs 14,015, shows the same). In the browser each markup frame is inserted by parsing
HTML and becomes a text node plus a comment node that Blazor uses to track it: the Razor table has 16,015 DOM nodes
(7,005 text, 3,002 comments), PureMarkup's 10,013. PureMarkup emits no whitespace between elements.

`RazorCompact`, the same table with each row on one line (10,015 nodes), confirms it: its first render is 0.51-0.55x of
`Table1000.razor`'s (0.39-0.46x under AOT), below PureMarkup's. Against that baseline PureMarkup's first render is about
1.25-1.35x (interpreter) and 1.2-1.3x (AOT), in line with its tree-building cost. The whitespace frames cost Razor on every
render too: `RazorCompact` re-renders in 0.71x (interpreter) and 0.55x (AOT) of `Table1000.razor`'s time, because the
builder and the diff still handle them.

Ruled out: GC (at most one gen-0 collection during a first render over 7 rounds), and first-use costs (arena, static init,
preset recording, interpreter warm-up), which show only in the first round and are excluded by the median. Nothing to fix
in the library. `Table1000.razor` stays as written, since it is the server benchmark's baseline and ordinary Razor style;
read the table's ratios against `RazorCompact` for the tighter comparison.

The server's 0.28x first render has no DOM, so this explains only part of it (3,000 extra frames). A quick probe there
measured the Razor table's build into a new builder at 0.4 to 1.9 ms between runs (GC and tiered JIT), so it stays
noise, as the server README says.
