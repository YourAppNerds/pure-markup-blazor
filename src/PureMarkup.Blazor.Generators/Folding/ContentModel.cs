using System;
using System.Collections.Generic;
using System.Linq;

namespace PureMarkup.Blazor.Generators.Folding;

/// <summary>
/// Which elements may be folded. A folded subtree is written as HTML and parsed by the browser, while element frames are created
/// one by one. The parser repairs nesting it does not accept (a <c>div</c> in a <c>p</c>, a <c>tr</c> right under a <c>table</c>),
/// so such subtrees are not folded: a Release build must give the same DOM as a Debug build.
/// </summary>
internal static class ContentModel
{
    private static HashSet<string> Set(string s) => new(s.Split(' '), StringComparer.Ordinal);

    // Document structure, raw text content, form state the framework handles itself (select, option, form), and head elements.
    private static readonly HashSet<string> Never = Set(
        "html head body title base link meta style script noscript iframe template slot textarea pre select option optgroup datalist form");

    private static readonly HashSet<string> Svg = Set(
        "svg g path circle ellipse rect line polyline polygon text tspan textPath defs use symbol clipPath mask linearGradient radialGradient stop pattern marker image");

    // A start tag of one of these closes an open <p>.
    private static readonly HashSet<string> ClosesP = Set(
        "address article aside blockquote details dialog div dl fieldset figcaption figure footer header hgroup main menu nav ol p search section summary ul h1 h2 h3 h4 h5 h6 hr li dd dt table");

    private static readonly HashSet<string> Headings = Set("h1 h2 h3 h4 h5 h6");

    // Elements the parser only accepts (or only keeps in place) under these parents.
    private static readonly Dictionary<string, HashSet<string>> Parents = new(StringComparer.Ordinal)
    {
        ["caption"] = Set("table"), ["colgroup"] = Set("table"), ["thead"] = Set("table"), ["tbody"] = Set("table"), ["tfoot"] = Set("table"),
        ["col"] = Set("colgroup"), ["tr"] = Set("thead tbody tfoot"), ["td"] = Set("tr"), ["th"] = Set("tr"),
        ["li"] = Set("ul ol menu"), ["dt"] = Set("dl div"), ["dd"] = Set("dl div"), ["rt"] = Set("ruby"), ["rp"] = Set("ruby"),
    };

    // Elements that accept nothing but the listed children (no text either).
    private static readonly Dictionary<string, HashSet<string>> Children = new(StringComparer.Ordinal)
    {
        ["table"] = Set("caption colgroup thead tbody tfoot"), ["thead"] = Set("tr"), ["tbody"] = Set("tr"), ["tfoot"] = Set("tr"),
        ["tr"] = Set("td th"), ["colgroup"] = Set("col"),
    };

    public static bool IsSvg(string tag) => Svg.Contains(tag);

    /// <summary>A known tag, or a custom element's.</summary>
    public static bool CanFold(string tag, HtmlData html)
    {
        if (Never.Contains(tag)) return false;
        if (Svg.Contains(tag) || html.Elements.Any(e => e.Tag == tag)) return true;
        return tag.Contains("-") && tag[0] is >= 'a' and <= 'z' && tag.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');
    }

    /// <summary>The HTML parser reads a bare &lt;image&gt; as &lt;img&gt;, and only its parent tells which one is meant.</summary>
    public static bool CanBeRoot(string tag) => tag != "image";

    /// <param name="tag">The parent.</param>
    /// <param name="children">Tags of its children, fragments flattened.</param>
    /// <param name="descendants">Tags of everything below it.</param>
    /// <param name="hasText">It has a text child.</param>
    public static bool Accepts(string tag, IEnumerable<string> children, HashSet<string> descendants, bool hasText)
    {
        if (Children.TryGetValue(tag, out var only) && (hasText || children.Any(c => !only.Contains(c)))) return false;
        foreach (var c in children)
        {
            if (Parents.TryGetValue(c, out var parents) && !parents.Contains(tag)) return false;
            // SVG elements belong in SVG and nothing else does; <svg> itself goes anywhere.
            if (Svg.Contains(tag) ? !Svg.Contains(c) : Svg.Contains(c) && c != "svg") return false;
        }
        return tag switch
        {
            "p" => !descendants.Overlaps(ClosesP),
            "a" or "button" => !descendants.Contains(tag),
            "dt" or "dd" => !descendants.Contains("dt") && !descendants.Contains("dd"),
            _ => !Headings.Contains(tag) || !descendants.Overlaps(Headings),
        };
    }

    public static bool IsAttributeName(string name) =>
        name.Length > 0 && (char.IsLetter(name[0]) || name[0] == '_') && name.All(c => c < 128 && (char.IsLetterOrDigit(c) || c is '-' or '_' or '.' or ':'));
}
