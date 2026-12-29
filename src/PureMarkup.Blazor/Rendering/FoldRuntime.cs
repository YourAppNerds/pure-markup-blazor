using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Encodings.Web;
using PureMarkup.Blazor.Styling;

namespace PureMarkup.Blazor.Rendering;

/// <summary>Called by the code <c>FoldGenerator</c> emits for constant subtrees. Not for direct use.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class FoldRuntime
{
    /// <summary>True while a preset records: rules are then written under their preset class name.</summary>
    public static bool Recording => RenderArena.Current.Recording;

    /// <summary>
    /// A markup node typed as the element it stands for. The generator only folds a call whose result is converted to
    /// <see cref="Node"/> at once, so no attribute method ever sees the handle.
    /// </summary>
    public static T Element<T>(string html) where T : struct, IElement
    {
        var node = RenderArena.Current.NewNode(NodeKind.Markup, html);
        return Unsafe.As<Node, T>(ref node);
    }

    /// <summary>The class <c>.Class(rule)</c> writes. Pass <see cref="Recording"/>, so a preset also learns that it uses the rule.</summary>
    public static string Class(Rule rule, bool recording)
    {
        if (!recording) return HtmlEncoder.Default.Encode(rule.ClassName);
        (RenderArena.Current.RecordedRules ??= []).Add(rule);
        return HtmlEncoder.Default.Encode(rule.PresetClassName);
    }
}
