using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace PureMarkup.Blazor.Generators.Folding;

/// <summary>One intercepted call. <see cref="Body"/> is null for a call inside a folded subtree, which only has to do nothing.</summary>
internal sealed record FoldCall(string Attribute, string Signature, string? Body);

/// <summary>
/// Finds the largest constant subtrees in one member. One bottom-up pass: a chain reports its subtree when everything in it is
/// constant; when it is not, the constant subtrees among its children are committed as they are.
/// </summary>
internal sealed class Folder
{
    /// <summary>How a body that depends on a rule's class name starts that part.</summary>
    internal const string RuleClassCall = "global::PureMarkup.Blazor.Rendering.FoldRuntime.Class(";
    private static readonly SymbolDisplayFormat Fq = SymbolDisplayFormat.FullyQualifiedFormat;

    private static readonly Lazy<HtmlData> LazyHtml = new(() =>
    {
        using var s = typeof(Folder).Assembly.GetManifestResourceStream("PureMarkup.Blazor.Generators.html.data")!;
        return HtmlData.Parse(new StreamReader(s).ReadToEnd());
    });

    private static HtmlData Html => LazyHtml.Value;
    private static readonly Lazy<Dictionary<string, HtmlElement>> ByMethod = new(() => Html.Elements.ToDictionary(e => e.Method, StringComparer.Ordinal));
    private static readonly Lazy<Dictionary<string, HtmlElement>> ByTag = new(() => Html.Elements.ToDictionary(e => e.Tag, StringComparer.Ordinal));

    /// <summary>A run of HTML, or an expression for a rule whose class goes here.</summary>
    private readonly struct Part(string? html, string? rule)
    {
        public readonly string? Html = html;
        public readonly string? Rule = rule;
    }

    private sealed class Tree
    {
        public string? Tag; // null: text, a fragment or nothing
        public bool IsText;
        public InvocationExpressionSyntax? Root;
        public List<InvocationExpressionSyntax> Calls = new(); // this chain's own calls, Root last
        public List<Tree> Kids = new();
        public List<Part> Html = new();
        public int Frames; // what the subtree costs unfolded
        public HashSet<string> Tags = new(StringComparer.Ordinal); // this element's and everything below
    }

    /// <summary>One element's attributes in the order they are written; classes and styles merge as in <c>RenderArena.AddMerged</c>.</summary>
    private sealed class Attributes
    {
        /// <summary>A null value is a bare attribute.</summary>
        public readonly List<(string Name, List<Part>? Value)> List = new();
        private List<Part>? _class, _style;
        private bool _styleClosed;

        public void AddClass(Part value)
        {
            if (_class is null) List.Add(("class", _class = new List<Part>()));
            else _class.Add(new Part(" ", null));
            _class.Add(value);
        }

        public void AddStyle(string value)
        {
            if (_style is null) List.Add(("style", _style = new List<Part>()));
            else _style.Add(new Part(_styleClosed ? " " : "; ", null));
            _style.Add(Encoded(value));
            _styleClosed = value[value.Length - 1] == ';';
        }

        /// <summary>False when the attribute cannot be written as HTML; null and false write nothing.</summary>
        public bool Add(string name, object? value)
        {
            if (!ContentModel.IsAttributeName(name)) return false;
            switch (value)
            {
                case null or false: return true;
                case true: List.Add((name, null)); return true;
            }
            if (AsText(value) is not { } s || !HtmlText.IsSafe(s)) return false;
            List.Add((name, new List<Part> { Encoded(s) }));
            return true;
        }
    }

    private readonly SemanticModel _model;
    private readonly CancellationToken _ct;
    private readonly List<FoldCall> _calls = new();

    private Folder(SemanticModel model, CancellationToken ct) => (_model, _ct) = (model, ct);

    public static List<FoldCall> Run(SyntaxNode member, SemanticModel model, CancellationToken ct)
    {
        // Asking the model anything binds the whole member, which is nearly all this pass costs: skip members without markup.
        if (!member.DescendantNodes().Any(static n => n is InvocationExpressionSyntax { Parent: MemberAccessExpressionSyntax } c && Name(c) is { } name
            && (name == "El" || ByMethod.Value.ContainsKey(name)))) return new List<FoldCall>();
        var f = new Folder(model, ct);
        f.Walk(member);
        return f._calls;
    }

    private void Walk(SyntaxNode n)
    {
        _ct.ThrowIfCancellationRequested();
        if (n is ExpressionSyntax e) Commit(Eval(e));
        else WalkChildren(n);
    }

    private void WalkChildren(SyntaxNode n)
    {
        foreach (var c in n.ChildNodes()) Walk(c);
    }

    /// <summary>
    /// The constant subtree <paramref name="e"/> builds, or null after committing what is constant inside it.
    /// <paramref name="isChild"/>: it is a child node, so a string is text.
    /// </summary>
    private Tree? Eval(ExpressionSyntax e, bool isChild = false)
    {
        while (e is ParenthesizedExpressionSyntax p) e = p.Expression;
        if (e is InvocationExpressionSyntax inv) return Chain(inv);
        // The string's conversion to Node still runs, but nothing uses the result.
        if (isChild && e is (LiteralExpressionSyntax or IdentifierNameSyntax or MemberAccessExpressionSyntax or BinaryExpressionSyntax or InterpolatedStringExpressionSyntax)
            && IsNode(_model.GetTypeInfo(e, _ct).ConvertedType) && _model.GetConstantValue(e, _ct) is { HasValue: true, Value: string text })
            return TextTree(text);
        WalkChildren(e);
        return null;
    }

    private static Tree? TextTree(string text)
    {
        if (!HtmlText.IsSafe(text)) return null;
        var sb = new StringBuilder();
        HtmlText.Encode(sb, text);
        return new Tree { IsText = true, Frames = 1, Html = { new Part(sb.ToString(), null) } };
    }

    private Tree? Chain(InvocationExpressionSyntax outer)
    {
        // a().b().c() as [a, b, c].
        var calls = new List<InvocationExpressionSyntax>();
        for (var e = outer; ;)
        {
            calls.Add(e);
            if (e.Expression is MemberAccessExpressionSyntax { Expression: InvocationExpressionSyntax inner }) e = inner;
            else break;
        }
        calls.Reverse();

        var first = calls[0];
        var factory = Factory(first, out var tag);
        if (factory == FactoryKind.Static) return null; // rendered once anyway
        if (factory == FactoryKind.None) WalkChildren(first.Expression);
        if (factory == FactoryKind.Text)
        {
            var text = calls.Count == 1 && Constant(first, 0, out var v) && AsText(v) is { } s ? TextTree(s) : null;
            if (text is null) WalkArguments(calls);
            else { text.Root = first; text.Calls = calls; }
            return text;
        }

        var tree = new Tree { Tag = tag, Root = outer, Calls = calls };
        var ok = factory is FactoryKind.Element or FactoryKind.Fragment;
        var attrs = new Attributes();
        for (var i = 0; i < calls.Count; i++)
        {
            var call = calls[i];
            var args = call.ArgumentList.Arguments;
            var isChildren = i == 0 ? factory == FactoryKind.Fragment : Name(call) == "Children";
            if (isChildren)
            {
                if (ok && i > 0) ok = Extension(call) is { Name: "Children", ContainingType.Name: "ElementExtensions" };
                foreach (var a in args)
                {
                    // Also when this chain is not constant: its constant children are still worth folding.
                    var kid = a.NameColon is null ? Eval(a.Expression, isChild: true) : null;
                    if (kid is not null) tree.Kids.Add(kid);
                    else
                    {
                        ok = false;
                        if (a.NameColon is not null) Walk(a.Expression);
                    }
                }
                continue;
            }
            if (i == 0 && ok) continue;
            if (ok && Attribute(call, tag, tree, attrs)) continue;
            ok = false;
            foreach (var a in args) Walk(a.Expression);
        }

        if (ok) ok = factory == FactoryKind.Fragment ? calls.Count == 1 : Build(tree, attrs);
        if (ok && factory == FactoryKind.Fragment)
        {
            foreach (var k in tree.Kids) { tree.Html.AddRange(k.Html); tree.Tags.UnionWith(k.Tags); tree.Frames += k.Frames; }
            tree.Frames++;
        }
        if (ok) return tree;
        foreach (var k in tree.Kids) Commit(k);
        return null;
    }

    private void WalkArguments(List<InvocationExpressionSyntax> calls)
    {
        foreach (var c in calls)
            foreach (var a in c.ArgumentList.Arguments) Walk(a.Expression);
    }

    private enum FactoryKind { None, Element, Text, Fragment, Static }

    private FactoryKind Factory(InvocationExpressionSyntax call, out string? tag)
    {
        tag = null;
        var name = Name(call);
        var known = name is "El" or "Text" or "Fragment" or "Static" || (name is not null && ByMethod.Value.ContainsKey(name));
        if (!known || _model.GetSymbolInfo(call, _ct).Symbol is not IMethodSymbol { IsStatic: true, ReducedFrom: null } m || !Is(m.ContainingType, "H")) return FactoryKind.None;
        switch (name)
        {
            case "Text": return FactoryKind.Text;
            case "Fragment": return FactoryKind.Fragment;
            case "Static": return FactoryKind.Static;
            case "El":
                if (!Constant(call, 0, out var v) || v is not string s) return FactoryKind.None;
                tag = s;
                break;
            default:
                tag = ByMethod.Value[name!].Tag;
                break;
        }
        return ContentModel.CanFold(tag, Html) ? FactoryKind.Element : FactoryKind.None;
    }

    /// <summary>Records what an attribute or text call writes. False when it is not a constant call this generator knows.</summary>
    private bool Attribute(InvocationExpressionSyntax call, string? tag, Tree tree, Attributes attrs)
    {
        if (tag is null || Extension(call) is not { } m) return false;
        var type = m.ContainingType.Name;
        if (type == "StyleExtensions")
        {
            if (m.Name != "Class" || m.Parameters.Length != 1 || call.ArgumentList.Arguments[0].NameColon is not null
                || RuleExpression(call.ArgumentList.Arguments[0].Expression) is not { } rule) return false;
            attrs.AddClass(new Part(null, rule));
            return true;
        }
        object? value;
        if (call.ArgumentList.Arguments.Count == 0)
        {
            // Only .Disabled() and the like: a boolean attribute with its default.
            if (type != "HtmlAttributes" || m.Parameters.Length != 1 || !m.Parameters[0].HasExplicitDefaultValue) return false;
            value = m.Parameters[0].ExplicitDefaultValue;
        }
        else if (!Constant(call, call.ArgumentList.Arguments.Count - 1, out value)) return false;

        if (type == "ElementExtensions")
        {
            if (m.Name == "Text")
            {
                if (AsText(value) is not { } s || TextTree(s) is not { } text) return false;
                tree.Kids.Add(text);
                return true;
            }
            if (m.Name is not ("Attr" or "Data" or "Aria") || !Constant(call, 0, out var n) || n is not string name) return false;
            return attrs.Add(m.Name switch { "Data" => "data-" + name, "Aria" => "aria-" + name, _ => name }, value);
        }
        if (type != "HtmlAttributes") return false;

        ByTag.Value.TryGetValue(tag, out var el);
        var attr = el?.Attrs.FirstOrDefault(a => a.Cs == m.Name) ?? Html.Globals.FirstOrDefault(a => a.Cs == m.Name);
        if (attr is null) return false;
        var pt = m.Parameters[0].Type;
        if (pt.SpecialType == SpecialType.System_String)
        {
            if (attr.Html is not ("class" or "style")) return attrs.Add(attr.Html, value);
            if (value is not string { Length: > 0 } s) return true; // adds nothing
            if (!HtmlText.IsSafe(s)) return false;
            if (attr.Html == "class") attrs.AddClass(Encoded(s));
            else attrs.AddStyle(s);
            return true;
        }
        if (pt.SpecialType == SpecialType.System_Boolean)
        {
            var on = value is true;
            return attr.Kind switch
            {
                "bool" => attrs.Add(attr.Html, on),
                "tf" => attrs.Add(attr.Html, on ? "true" : "false"),
                "yn" => attrs.Add(attr.Html, on ? "yes" : "no"),
                _ => false,
            };
        }
        if (pt.TypeKind != TypeKind.Enum || value is not int index || Html.Enums.FirstOrDefault(x => x.Name == pt.Name) is not { } en
            || index < 0 || index >= en.Members.Count) return false;
        return attrs.Add(attr.Html, en.Members[index].Html);
    }

    private static Part Encoded(string s)
    {
        var sb = new StringBuilder();
        HtmlText.Encode(sb, s);
        return new Part(sb.ToString(), null);
    }

    /// <summary>Text the value gives in every culture, else null. A negative number uses the culture's sign.</summary>
    private static string? AsText(object? value) => value switch
    {
        null => "",
        string s => s,
        int and >= 0 => ((int)value).ToString(CultureInfo.InvariantCulture),
        _ => null,
    };

    private static bool Build(Tree t, Attributes attributes)
    {
        var tag = t.Tag!;
        var attrs = attributes.List;
        // The parser keeps the first of two equal attributes, an element frame the last.
        if (attrs.Select(a => a.Name.ToLowerInvariant()).Distinct().Count() != attrs.Count) return false;
        var svg = ContentModel.IsSvg(tag);
        if (svg && attrs.Any(a => a.Name.Contains(":"))) return false; // namespaced
        var isVoid = !svg && ByTag.Value.TryGetValue(tag, out var el) && el.Void;
        if (isVoid && t.Kids.Count > 0) return false;

        var children = new List<string>();
        var hasText = false;
        void Flatten(List<Tree> kids)
        {
            foreach (var k in kids)
            {
                if (k.Tag is not null) children.Add(k.Tag);
                else if (k.IsText) hasText = true;
                else Flatten(k.Kids);
                t.Tags.UnionWith(k.Tags);
            }
        }
        Flatten(t.Kids);
        if (!ContentModel.Accepts(tag, children, t.Tags, hasText)) return false;
        t.Tags.Add(tag);

        t.Html.Add(new Part("<" + tag, null));
        foreach (var (name, value) in attrs)
        {
            t.Html.Add(new Part(" " + name, null));
            if (value is null) continue;
            t.Html.Add(new Part("=\"", null));
            t.Html.AddRange(value);
            t.Html.Add(new Part("\"", null));
        }
        t.Html.Add(new Part(">", null));
        t.Frames = 1 + attrs.Count;
        foreach (var k in t.Kids)
        {
            t.Html.AddRange(k.Html);
            t.Frames += k.Frames;
        }
        if (!isVoid) t.Html.Add(new Part("</" + tag + ">", null));
        return true;
    }

    // ---- committing ----

    private void Commit(Tree? t)
    {
        if (t is null || t.Tags.Count == 0) return; // text alone is one frame already
        if (t.Tag is null || !ContentModel.CanBeRoot(t.Tag) || !IsNode(_model.GetTypeInfo(t.Root!, _ct).ConvertedType) || IsKeyedItem(t.Root!))
        {
            foreach (var k in t.Kids) Commit(k);
            return;
        }
        if (t.Frames < 2) return; // a bare element: a markup frame would cost as much

        var calls = new List<FoldCall>();
        if (!Stubs(t, t.Root!, calls)) return;
        var root = Signature(t.Root!);
        var location = _model.GetInterceptableLocation(t.Root!, _ct);
        if (root is null || location is null) return;
        _calls.AddRange(calls);
        _calls.Add(new FoldCall(location.GetInterceptsLocationAttributeSyntax(), root, HtmlExpression(t.Html)));
    }

    private bool Stubs(Tree t, InvocationExpressionSyntax root, List<FoldCall> into)
    {
        foreach (var c in t.Calls)
        {
            if (c == root) continue;
            var sig = Signature(c);
            var location = _model.GetInterceptableLocation(c, _ct);
            if (sig is null || location is null) return false;
            into.Add(new FoldCall(location.GetInterceptsLocationAttributeSyntax(), sig, null));
        }
        return t.Kids.All(k => Stubs(k, root, into));
    }

    /// <summary>Return type, a <c>{N}</c> for the method's name, and parameters, as the interceptor must declare them.</summary>
    private string? Signature(InvocationExpressionSyntax call)
    {
        if (_model.GetSymbolInfo(call, _ct).Symbol is not IMethodSymbol m) return null;
        var ps = m.Parameters.Select((p, i) => (p.IsParams ? "params " : "") + p.Type.ToDisplayString(Fq) + " p" + i.ToString(CultureInfo.InvariantCulture)).ToList();
        if (m.ReducedFrom is not null) ps.Insert(0, "this " + m.ReceiverType!.ToDisplayString(Fq) + " el");
        return m.ReturnType.ToDisplayString(Fq) + " {N}(" + string.Join(", ", ps) + ")";
    }

    /// <summary>A C# expression for the HTML: one literal, or literals and rule classes joined (<c>recording</c> is in scope).</summary>
    private static string HtmlExpression(List<Part> parts)
    {
        var terms = new List<string>();
        var run = new StringBuilder();
        void Flush()
        {
            if (run.Length > 0) terms.Add(SymbolDisplay.FormatLiteral(run.ToString(), quote: true));
            run.Clear();
        }
        foreach (var p in parts)
        {
            if (p.Rule is null) { run.Append(p.Html); continue; }
            Flush();
            terms.Add(RuleClassCall + p.Rule + ", recording)");
        }
        Flush();
        return string.Join(" + ", terms);
    }

    /// <summary>The item a keyed <c>ForEach</c> body returns carries the key, which a markup frame cannot.</summary>
    private static bool IsKeyedItem(SyntaxNode n)
    {
        for (var p = n.Parent; p is not null; p = p.Parent)
        {
            if (p is AnonymousFunctionExpressionSyntax)
                return p.Parent is ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax { ArgumentList.Arguments.Count: 3 } call } && Name(call) == "ForEach";
            if (p is InvocationExpressionSyntax or MemberDeclarationSyntax or LocalFunctionStatementSyntax) return false;
        }
        return false;
    }

    // ---- symbols ----

    private static string? Name(InvocationExpressionSyntax call) => call.Expression switch
    {
        MemberAccessExpressionSyntax m => m.Name.Identifier.ValueText,
        SimpleNameSyntax s => s.Identifier.ValueText,
        _ => null,
    };

    private IMethodSymbol? Extension(InvocationExpressionSyntax call) =>
        _model.GetSymbolInfo(call, _ct).Symbol is IMethodSymbol { ReducedFrom: not null } m && IsLibrary(m.ContainingType) ? m : null;

    private static bool IsLibrary(INamedTypeSymbol? t) =>
        t is { ContainingType: null, ContainingNamespace: { Name: "Blazor", ContainingNamespace: { Name: "PureMarkup", ContainingNamespace.IsGlobalNamespace: true } } };

    private static bool Is(INamedTypeSymbol? t, string name) => t?.Name == name && IsLibrary(t);

    private static bool IsNode(ITypeSymbol? t) => Is(t as INamedTypeSymbol, "Node");

    private bool Constant(InvocationExpressionSyntax call, int index, out object? value)
    {
        value = null;
        var args = call.ArgumentList.Arguments;
        if (index >= args.Count || args.Any(a => a.NameColon is not null)) return false;
        var c = _model.GetConstantValue(args[index].Expression, _ct);
        value = c.Value;
        // An enum's constant is its number; passed as object it is written as its name.
        var t = _model.GetTypeInfo(args[index].Expression, _ct);
        return c.HasValue && (t.Type?.TypeKind != TypeKind.Enum || t.ConvertedType?.TypeKind == TypeKind.Enum);
    }

    /// <summary>
    /// A static member of a <c>[Stylesheet]</c> class that always holds the same rule and that generated code can name, else null.
    /// </summary>
    private string? RuleExpression(ExpressionSyntax e)
    {
        var s = _model.GetSymbolInfo(e, _ct).Symbol;
        var ok = s switch
        {
            IFieldSymbol f => f is { IsStatic: true, IsReadOnly: true },
            IPropertySymbol p => p is { IsStatic: true, SetMethod: null, GetMethod: not null } && IsAuto(p),
            _ => false,
        };
        if (!ok || s!.ContainingType is not { IsGenericType: false } type) return null;
        if (!type.GetAttributes().Any(a => a.AttributeClass is { Name: "StylesheetAttribute", ContainingNamespace.Name: "Styling" })) return null;
        for (var t = type; t is not null; t = t.ContainingType)
            if (t.IsGenericType) return null;
        if (!_model.Compilation.IsSymbolAccessibleWithin(s, _model.Compilation.Assembly)) return null;
        return type.ToDisplayString(Fq) + ".@" + s.Name;
    }

    private bool IsAuto(IPropertySymbol p)
    {
        if (p.DeclaringSyntaxReferences.Length == 0)
            return p.GetMethod!.GetAttributes().Any(a => a.AttributeClass?.Name == "CompilerGeneratedAttribute");
        return p.DeclaringSyntaxReferences.All(r => r.GetSyntax(_ct) is PropertyDeclarationSyntax { ExpressionBody: null, AccessorList: { } list }
            && list.Accessors.All(a => a.Body is null && a.ExpressionBody is null));
    }
}
