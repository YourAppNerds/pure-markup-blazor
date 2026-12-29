# Folding constant markup

Razor writes HTML that never changes as one block instead of element by element. PureMarkup does the same: in an optimized
(Release) build, a source generator replaces every constant subtree with its finished HTML.

```csharp
Div().Children(
    Ul().Class("links").Children(Li().Children(A().Href("/a").Text("Link A"))), // one block of HTML
    P().Text(Name))                                                            // built on every render
```

You write nothing for it, and `Static(static () => ...)` is only still useful for content the generator cannot see through,
such as a loop over fixed data.

Debug builds do not fold, so Hot Reload and breakpoints work on the code as written. To turn folding off in Release too:

```xml
<PropertyGroup>
  <PureMarkupFold>false</PureMarkupFold>
</PropertyGroup>
```

## What folds
An element folds with everything in it when all of this is constant:
- text and attribute values: literals, `const` members and expressions of them, enum values, booleans, and `int`s that are not
  negative (the minus sign depends on the culture);
- classes: strings, and `.Class(SomeCss.Rule)` for a `static readonly` field or get-only property with an initializer in a
  `[Stylesheet]` class that the project can access;
- children: elements that fold themselves, text and `Fragment(...)`.

When something in an element is not constant, its constant children still fold on their own.

## What does not
- Events, components, `.Key`, `.Ref`, `.Use`, `.Bind`, `.Style(s => ...)`, `.Set` and `.Html`/`Markup`.
- The element a keyed `ForEach` body returns, because it carries the key. Its constant children do. An item that
  a helper method builds does fold, and then has no key; its content is constant, so the output is the same.
- `html`, `head`, `body`, `title`, `base`, `link`, `meta`, `style`, `script`, `noscript`, `iframe`, `template`, `slot`, `form`,
  `select`, `option`, `optgroup`, `datalist`, `textarea` and `pre`.
- Nesting that HTML does not allow, such as a `div` in a `p`, or a `tr` directly in a `table`. The browser would repair it while
  parsing the block, and Release would then not match Debug.

A folded void element is written as `<br>`, where an element frame is written as `<br />` in static HTML, as with Razor.

## Cost
The generator has to analyze the same code the compiler does, so a Release build takes longer. Measured on 100 dense pages
(12,700 lines), cold compile, one laptop:

| | Folding off | Folding on |
|---|--:|--:|
| Build | 11 s | 23 s (5.2 s of it in the generator) |
| DLL, gzipped | 102 KB | 145 KB |

What it buys on a ~200-line page in the browser: re-render drops from about 2.5x to 1.5x of Razor's time
([wasm-benchmark.md](wasm-benchmark.md#page200-with-folding)).
