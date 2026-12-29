extern alias gen;

using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using gen::PureMarkup.Blazor.Generators;
using gen::PureMarkup.Blazor.Generators.Folding;

namespace PureMarkup.Blazor.Tests;

/// <summary>Constant subtrees become one markup frame in optimized builds, with the HTML an unfolded build writes.</summary>
public class FoldTests
{
    private static readonly MetadataReference[] Refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
        .Append(typeof(ComponentNode<>).Assembly.Location)
        .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToArray();

    private static readonly CSharpParseOptions Parse = new CSharpParseOptions(LanguageVersion.Preview)
        .WithFeatures([new("InterceptorsNamespaces", "PureMarkup.Blazor.Generated")]);

    private const string Usings = """
        global using System;
        global using PureMarkup.Blazor;
        global using PureMarkup.Blazor.Styling;
        global using static PureMarkup.Blazor.H;
        """;

    private static (Compilation Output, string? Interceptors) Generate(string source, OptimizationLevel level, string? property = null)
    {
        var trees = new[] { ("Usings.cs", Usings), ("App.cs", source) }.Select(f => CSharpSyntaxTree.ParseText(f.Item2, Parse, f.Item1, Encoding.UTF8));
        var c = CSharpCompilation.Create("FoldApp", trees, Refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: level, nullableContextOptions: NullableContextOptions.Enable));
        var result = CSharpGeneratorDriver.Create([new FoldGenerator().AsSourceGenerator(), new StylesheetGenerator().AsSourceGenerator()],
                parseOptions: Parse, optionsProvider: new Options(property))
            .RunGeneratorsAndUpdateCompilation(c, out var output, out _).GetRunResult();
        Assert.All(result.Results, r => Assert.Null(r.Exception));
        Assert.Empty(output.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning).Select(d => d.ToString()));
        return (output, result.GeneratedTrees.FirstOrDefault(t => t.FilePath.EndsWith("FoldInterceptors.g.cs"))?.ToString());
    }

    private sealed class Options(string? fold) : Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptionsProvider
    {
        private sealed class Values(string? fold) : Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions
        {
            public override bool TryGetValue(string key, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? value) =>
                (value = key == "build_property.PureMarkupFold" ? fold : null) is not null;
        }

        public override Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions GlobalOptions { get; } = new Values(fold);
        public override Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions GetOptions(SyntaxTree tree) => GlobalOptions;
        public override Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions GetOptions(AdditionalText textFile) => GlobalOptions;
    }

    /// <summary>The page's HTML and the content of its markup frames.</summary>
    private static async Task<(string Html, List<string> Markup)> Render(Compilation c)
    {
        using var ms = new MemoryStream();
        var emit = c.Emit(ms);
        Assert.True(emit.Success, string.Join("\n", emit.Diagnostics));
        ms.Position = 0;
        var type = new AssemblyLoadContext(null, isCollectible: true).LoadFromStream(ms).GetType("Page")!;
        // One attribute per folded call would more than double an app's download.
        Assert.DoesNotContain(type.Assembly.GetTypes().Where(t => t.Name.Contains("FoldInterceptors")).SelectMany(t => t.GetMethods()),
            m => m.GetCustomAttributesData().Any(d => d.AttributeType.Name.Contains("InterceptsLocation")));

        await using var html = new HtmlRenderer(new ServiceCollection().AddLogging().BuildServiceProvider(), NullLoggerFactory.Instance);
        var text = await html.Dispatcher.InvokeAsync(async () => (await html.RenderComponentAsync(type, ParameterView.Empty)).ToHtmlString());
        var r = new TestRenderer();
        var frames = r.Frames(r.Render((IComponent)Activator.CreateInstance(type)!));
        var markup = frames.Array.Take(frames.Count).Where(f => f.FrameType == RenderTreeFrameType.Markup).Select(f => f.MarkupContent).ToList();
        return (text.Replace(" />", ">"), markup);
    }

    /// <summary>Renders <paramref name="source"/> folded and not, checks that the HTML is the same, and returns the folded markup frames.</summary>
    private static async Task<List<string>> Fold(string source)
    {
        // Both are Release, so rule names are the same.
        var plain = await Render(Generate(source, OptimizationLevel.Release, "false").Output);
        var folded = await Render(Generate(source, OptimizationLevel.Release).Output);
        Assert.Equal(plain.Html, folded.Html);
        return folded.Markup;
    }

    private static Task<List<string>> FoldNode(string node, string members = "") => Fold($$"""
        public sealed class Page : MarkupComponent
        {
            public string Name => "Kyle";
            {{members}}
            protected override Node Render() => {{node}};
        }
        """);

    // ---- what folds ----

    [Fact]
    public async Task ConstantElement_IsOneMarkupFrame() =>
        Assert.Equal(["<p class=\"lead\">Hi <b>there</b>.</p>"],
            await FoldNode("""P().Class("lead").Children("Hi ", B().Text("there"), Text("."))"""));

    [Fact]
    public async Task ConstantChildren_OfADynamicParent_FoldSeparately() =>
        Assert.Equal(["<h1 id=\"t\">Title</h1>", "<p>End</p>"],
            await FoldNode("""Div().Children(H1().Id("t").Text("Title"), P().Text(Name), P().Text("End"))"""));

    [Fact]
    public async Task InsideLambdasAndLocals()
    {
        Assert.Equal(["<p>a</p>", "<p>b</p>", "<i>c</i>", "<i>c</i>"], await FoldNode("""Build()""", """
            Node Build()
            {
                Node first = P().Text("a");
                return Fragment(first, If(Name.Length > 0, () => P().Text("b"), () => P().Text("no")),
                    ForEach(new[] { 1, 2 }, _ => I().Text("c")));
            }
            """));
    }

    [Theory]
    [InlineData("""A().Href("/x?a=1&b=2").Target(Target.Blank).Text("x")""", """<a href="/x?a=1&amp;b=2" target="_blank">x</a>""")]
    [InlineData("""Button().Type(ButtonType.Button).Disabled().Text("x")""", """<button type="button" disabled>x</button>""")]
    [InlineData("""Button().Disabled(false).Title(null).Text("x")""", "<button>x</button>")]
    [InlineData("""Div().Draggable(true).Hidden(true).TabIndex("0")""", null)]
    [InlineData("""Img().Src("a.png").Alt("")""", """<img src="a.png" alt="">""")]
    [InlineData("""Div().Class("a").Id("i").Class("b").Class("")""", """<div class="a b" id="i"></div>""")]
    [InlineData("""Div().Style("color: red").Children(P().Style("top: 0;").Text("x")).Style("left: 0;").Style("right: 0")""",
        """<div style="color: red; left: 0; right: 0"><p style="top: 0;">x</p></div>""")]
    [InlineData("""Div().Data("count", 5).Data("on", true).Data("off", false).Aria("label", "L").Attr("x", "y").Text(7)""",
        """<div data-count="5" data-on aria-label="L" x="y">7</div>""")]
    [InlineData("""El("my-tag").Attr("a", "b").Text("x")""", """<my-tag a="b">x</my-tag>""")]
    [InlineData("""Div().Children(Fragment(Text("a"), B().Text("b")))""", "<div>a<b>b</b></div>")]
    [InlineData("""Table().Children(Tbody().Children(Tr().Children(Td().Text("1"))))""", "<table><tbody><tr><td>1</td></tr></tbody></table>")]
    [InlineData("""El("svg").Attr("viewBox", "0 0 1 1").Children(El("path").Attr("d", "M0 0"))""", """<svg viewBox="0 0 1 1"><path d="M0 0"></path></svg>""")]
    public async Task Attributes_AndTags(string node, string? expected)
    {
        var markup = Assert.Single(await FoldNode(node));
        if (expected is not null) Assert.Equal(expected, markup);
    }

    [Fact]
    public async Task Text_IsEncoded() =>
        Assert.Equal(["<p title=\"&quot;&#x27;\">&lt;a&gt; &amp; &#x2B;&#xE9;&#xA;&#x1F600;</p>"],
            await FoldNode("""P().Title("\"'").Text("<a> & +\u00e9\n\U0001F600")"""));

    [Fact]
    public async Task Constants_AreEvaluated() =>
        Assert.Equal(["<p class=\"a-b\">x1</p>"], await FoldNode("""P().Class($"{A}-b").Text("x" + "1")""", """const string A = "a";"""));

    // ---- rules ----

    private const string Css = """
        [Stylesheet]
        public static class PageCss
        {
            public static Rule Card { get; } = Css.Rule(r => r.Color("red"));
            public static readonly Rule Title = Css.Rule(r => r.Color("blue"));
        }

        """;

    [Fact]
    public async Task Rules_Fold_WithTheirClassName()
    {
        var markup = Assert.Single(await Fold(Css + """
            public sealed class Page : MarkupComponent
            {
                protected override Node Render() => Div().Class(PageCss.Card).Class("x").Children(P().Class(PageCss.Title).Text("t"));
            }
            """));
        Assert.Matches("^<div class=\"pm-[^ \"]+ x\"><p class=\"pm-[^ \"]+\">t</p></div>$", markup);
    }

    [Fact]
    public async Task Rules_InAPreset_UseThePresetClass_AlsoWhenSharedWithARender()
    {
        var markup = await Fold(Css + """
            public sealed class Page : MarkupComponent
            {
                static Node Icon() => I().Class(PageCss.Title).Text("i");
                static Preset<DivElement> Box => Preset.Once<DivElement>(static p => p.Class("box").Children(Icon()));
                protected override Node Render() => Fragment(Icon(), Div().Use(Box), Icon());
            }
            """);
        Assert.Equal(3, markup.Count);
        Assert.Equal(markup[0], markup[2]);
        Assert.Equal(markup[0].Replace("\">", "-p\">"), markup[1]);
    }

    [Fact]
    public async Task Rules_ThatMayChange_DoNotFold() => Assert.Empty(await Fold("""
        [Stylesheet]
        public static class PageCss
        {
            static readonly Rule A = Css.Rule(r => r.Color("red"));
            public static readonly Rule B = Css.Rule(r => r.Color("blue"));
            public static Rule Computed => DateTime.Now.Year > 1 ? A : B;
        }
        public sealed class Page : MarkupComponent
        {
            protected override Node Render() => Div().Class(PageCss.Computed).Text("x");
        }
        """));

    // ---- what does not fold ----

    [Theory]
    [InlineData("""Div().OnClick(() => { }).Text("x")""")]
    [InlineData("""Div().Key(1).Text("x")""")]
    [InlineData("""Div().Ref(_ => { }).Text("x")""")]
    [InlineData("""Div().Text(-1)""")] // the sign depends on the culture
    [InlineData("""Div().Text((object)ButtonType.Button)""")] // written as its name
    [InlineData("""Div().Data("t", ButtonType.Submit)""")]
    [InlineData("""Div().Attr("a", "1").Attr("A", "2")""")] // a parser keeps the first, an element the last
    [InlineData("""Div().Text("\0")""")]
    [InlineData("""Div()""")] // one frame either way
    [InlineData("""Text("only text")""")]
    [InlineData("""Div().Html("<b>")""")] // may be unbalanced
    [InlineData("""Select().Children(Option().Value("1").Text("x"))""")]
    [InlineData("""Textarea().Rows("2")""")]
    [InlineData("""ForEach(new[] { 1 }, i => i, _ => Li().Text("x"))""")] // the key goes on the li
    [InlineData("""ForEach(new[] { 1 }, i => i, _ => { return Li().Text("x"); })""")]
    public async Task NotConstant_OrNotSafe(string node) =>
        Assert.DoesNotContain(await FoldNode(node), m => m != "<b>");

    /// <summary>A parser repairs this nesting and element frames do not: only the parts that are safe fold.</summary>
    [Theory]
    [InlineData("""P().Children(Div().Text("x"))""", "<div>x</div>")]
    [InlineData("""P().Children(Span().Children(Ul().Id("x")))""", "<span><ul id=\"x\"></ul></span>")]
    [InlineData("""Table().Children(Tr().Children(Td().Text("x")))""", "<tr><td>x</td></tr>")]
    [InlineData("""Table().Children(Text("x"), Tbody().Id("b"))""", "<tbody id=\"b\"></tbody>")]
    [InlineData("""A().Href("/").Children(Span().Children(A().Href("/b")))""", "<span><a href=\"/b\"></a></span>")]
    [InlineData("""Div().Children(Li().Text("x"))""", "<li>x</li>")]
    public async Task NestingAParserRepairs(string node, string expected) => Assert.Equal([expected], await FoldNode(node));

    [Fact]
    public async Task ElementUsedAsAnElement_StaysOne() =>
        Assert.Empty(await FoldNode("""Build()""", """Node Build() { var p = P().Class("a"); return p.Class(Name); }"""));

    [Fact]
    public async Task Static_IsLeftAlone() =>
        Assert.Null(Generate("""
            public sealed class Page : MarkupComponent
            {
                protected override Node Render() => Static(static () => P().Text("x"));
            }
            """, OptimizationLevel.Release).Interceptors);

    // ---- switches ----

    private const string Simple = """
        public sealed class Page : MarkupComponent { protected override Node Render() => P().Text("x"); }
        """;

    [Fact]
    public void OnlyInOptimizedBuilds_AndCanBeTurnedOff()
    {
        Assert.NotNull(Generate(Simple, OptimizationLevel.Release).Interceptors);
        Assert.Null(Generate(Simple, OptimizationLevel.Debug).Interceptors);
        Assert.Null(Generate(Simple, OptimizationLevel.Release, "false").Interceptors);
    }

    // ---- encoder ----

    [Fact]
    public void Encoder_MatchesHtmlEncoderDefault()
    {
        for (var c = 0; c <= 0x10FFFF; c = c == 0xD7FF ? 0xE000 : c + (c < 0x10000 ? 1 : 257))
        {
            var s = char.ConvertFromUtf32(c);
            if (!HtmlText.IsSafe(s)) continue;
            var sb = new StringBuilder();
            HtmlText.Encode(sb, s);
            if (sb.ToString() != HtmlEncoder.Default.Encode(s)) Assert.Fail($"U+{c:X}: {sb} instead of {HtmlEncoder.Default.Encode(s)}");
        }
        Assert.False(HtmlText.IsSafe("a\uD83D"));
        Assert.False(HtmlText.IsSafe("\uDE00a"));
    }
}
