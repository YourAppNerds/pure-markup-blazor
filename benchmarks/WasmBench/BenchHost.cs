using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Baseline;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.JSInterop;

namespace Bench;

/// <summary>
/// Renders each implementation of each case through the WebAssembly renderer and times it with a Stopwatch.
/// A re-render (Toggle + StateHasChanged) runs synchronously: build, diff, and the batch applied to the DOM by
/// blazor.webassembly.js (layout and paint are not included). Rounds alternate the implementations and rotate which goes first.
/// Query: ?rounds=7&amp;warmup=10&amp;iterations=30&amp;case=Table1000,Page200. The result is JSON in #results.
/// </summary>
public sealed class BenchHost : ComponentBase
{
    [Inject] private IJSRuntime JS { get; set; } = default!;
    [Inject] private NavigationManager Nav { get; set; } = default!;

    /// <summary>One implementation: its type and a JS expression that returns the selected item, to check the DOM after the re-renders.</summary>
    private sealed record Impl(string Name, Type Type, string SelectedJs);

    /// <summary>A case: its implementations, the values the selected item alternates between, and an iteration multiplier for fast pages.</summary>
    private sealed record Case(string Name, Impl[] Impls, string Initial, string Toggled, int Scale);

    private const string RowJs = "document.querySelector('tr.{0}')?.dataset.id ?? ''";
    private const string SectionJs = "document.querySelector('.row.active')?.closest('section')?.id ?? ''";

    private static readonly Case[] Cases =
    [
        new("Table1000",
        [
            new("Razor", typeof(Table1000), string.Format(RowJs, "selected")),
            new("Markup", typeof(MarkupTable1000), string.Format(RowJs, "selected")),
            new("MarkupRules", typeof(MarkupTable1000Rules), string.Format(RowJs, BenchCss.Selected.ClassName)),
            new("MarkupPresets", typeof(MarkupTable1000Presets), string.Format(RowJs, BenchCss.Selected.ClassName)),
            // Diagnostics: the presets' output written inline, and the presets read from static fields.
            new("PresetInline", typeof(MarkupTable1000PresetInline), string.Format(RowJs, BenchCss.Selected.ClassName)),
            new("PresetFields", typeof(MarkupTable1000PresetFields), string.Format(RowJs, BenchCss.Selected.ClassName)),
            // Diagnostic: Razor without the whitespace text between cells (see Table1000Compact.razor).
            new("RazorCompact", typeof(Table1000Compact), string.Format(RowJs, "selected")),
        ], "10", "20", 1),
        new("Page200",
        [
            new("Razor", typeof(Page200), SectionJs),
            new("Markup", typeof(MarkupPage200), SectionJs),
            new("MarkupStatic", typeof(MarkupPage200Static), SectionJs),
        ], "s1", "s2", 10),
    ];

    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)]
    private Type? current;
    private IBenchTarget? target;
    private string results = "running";

    protected override void BuildRenderTree(RenderTreeBuilder b)
    {
        b.OpenElement(0, "pre");
        b.AddAttribute(1, "id", "results");
        b.AddContent(2, results);
        b.CloseElement();
        if (current is not null)
        {
            b.OpenElement(3, "div");
            b.AddAttribute(4, "id", "target");
            b.OpenComponent(5, current);
            b.AddComponentReferenceCapture(6, r => target = (IBenchTarget)r);
            b.CloseComponent();
            b.CloseElement();
        }
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender) return;
        await Task.Yield();
        try
        {
            results = JsonSerializer.Serialize(Run(), new JsonSerializerOptions { WriteIndented = true });
        }
        catch (Exception e)
        {
            results = "error: " + e;
        }
        Show(null);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "Every implementation is referenced by typeof in Cases.")]
    private void Show(Type? type)
    {
        current = type;
        target = null;
        StateHasChanged();
    }

    private Dictionary<string, object> Run()
    {
        var query = new Uri(Nav.Uri).Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=')).ToDictionary(p => p[0], p => p[1]);
        int Int(string name, int def) => query.TryGetValue(name, out var v) ? int.Parse(v) : def;
        int rounds = Int("rounds", 7), warmup = Int("warmup", 10), iterations = Int("iterations", 30);
        var only = query.TryGetValue("case", out var c) ? c.Split(',') : null;
        var js = (IJSInProcessRuntime)JS;

        var result = new Dictionary<string, object>
        {
            ["runtime"] = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
            ["rounds"] = rounds, ["warmup"] = warmup, ["iterations"] = iterations,
        };
        foreach (var bc in Cases.Where(x => only is null || only.Contains(x.Name)))
            result[bc.Name] = RunCase(bc, rounds, warmup, iterations * bc.Scale, js);
        return result;
    }

    private Dictionary<string, object> RunCase(Case bc, int rounds, int warmup, int iterations, IJSInProcessRuntime js)
    {
        var names = bc.Impls.Select(i => i.Name).ToArray();
        Dictionary<string, List<double>> Series() => names.ToDictionary(n => n, _ => new List<double>());
        var rerender = Series();
        var build = Series();
        var first = Series();
        var firstBuild = Series();
        var gcs = names.ToDictionary(n => n, _ => 0);
        var domNodes = new Dictionary<string, string>();
        var cold = new Dictionary<string, double>();

        for (var round = 0; round < rounds; round++)
        {
            for (var n = 0; n < bc.Impls.Length; n++)
            {
                var impl = bc.Impls[(n + round) % bc.Impls.Length]; // rotate which implementation goes first
                var name = impl.Name;
                var gc0 = GC.CollectionCount(0);
                var sw = Stopwatch.StartNew();
                Show(impl.Type); // the host renders and the new component renders inside the same synchronous batch
                var elapsed = sw.Elapsed.TotalMicroseconds;
                gcs[name] += GC.CollectionCount(0) - gc0;
                first[name].Add(elapsed);
                if (round == 0) cold[name] = Math.Round(elapsed, 1);
                var t = target ?? throw new InvalidOperationException($"{bc.Name} {name} did not render synchronously");
                if (round == 0)
                    domNodes[name] = js.Invoke<string>("eval",
                        "(() => { const w = document.createTreeWalker(document.getElementById('target')); const c = [0, 0, 0];" +
                        " while (w.nextNode()) c[w.currentNode.nodeType === 1 ? 0 : w.currentNode.nodeType === 3 ? 1 : 2]++;" +
                        " return `${c[0]} elements, ${c[1]} text, ${c[2]} other`; })()");

                // BuildRenderTree into a new builder, as the component's first render does (its builders start empty).
                var fresh = new RenderTreeBuilder();
                sw.Restart();
                t.BuildPublic(fresh);
                firstBuild[name].Add(sw.Elapsed.TotalMicroseconds);
                fresh.Dispose();

                for (var i = 0; i < warmup; i++) { t.Toggle(); t.Rerender(); }
                sw.Restart();
                for (var i = 0; i < iterations; i++) { t.Toggle(); t.Rerender(); }
                rerender[name].Add(sw.Elapsed.TotalMicroseconds / iterations);

                // The DOM already shows the last toggle: the re-render, batch and DOM update ran inside Rerender().
                var selected = js.Invoke<string>("eval", impl.SelectedJs);
                var expected = (warmup + iterations) % 2 == 0 ? bc.Initial : bc.Toggled;
                if (selected != expected) throw new InvalidOperationException($"{bc.Name} {name}: DOM shows {selected}, expected {expected}");

                var builder = new RenderTreeBuilder();
                for (var i = 0; i < warmup; i++) { t.BuildPublic(builder); builder.Clear(); }
                sw.Restart();
                for (var i = 0; i < iterations; i++) { t.BuildPublic(builder); builder.Clear(); }
                build[name].Add(sw.Elapsed.TotalMicroseconds / iterations);
                builder.Dispose();

                Show(null);
            }
        }

        static double Median(List<double> v) { var s = v.Order().ToArray(); return Math.Round(s.Length % 2 == 1 ? s[s.Length / 2] : (s[s.Length / 2 - 1] + s[s.Length / 2]) / 2, 1); }
        Dictionary<string, double> Medians(Dictionary<string, List<double>> d) => d.ToDictionary(p => p.Key, p => Median(p.Value));
        return new()
        {
            ["iterations"] = iterations,
            ["firstRenderUs"] = Medians(first),
            ["rerenderUs"] = Medians(rerender),
            ["buildRenderTreeUs"] = Medians(build),
            ["firstBuildUs"] = Medians(firstBuild),
            ["firstRenderColdUs"] = cold,
            ["firstRenderGen0"] = gcs,
            ["domNodes"] = domNodes,
        };
    }
}
