using System.Globalization;
using System.Text;

namespace PureMarkup.Blazor.Generators.Folding;

/// <summary>Encodes as <c>HtmlEncoder.Default</c> does (not available to a generator), so folded HTML matches the framework's.</summary>
internal static class HtmlText
{
    /// <summary>
    /// False for text that does not survive a round trip through an HTML parser: a character reference to NUL, a C1 control or
    /// a lone surrogate gives another character. An element frame would keep it.
    /// </summary>
    public static bool IsSafe(string s)
    {
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (c == '\0' || c is >= '\u0080' and <= '\u009F') return false;
            if (!char.IsSurrogate(c)) continue;
            if (!char.IsHighSurrogate(c) || i + 1 == s.Length || !char.IsLowSurrogate(s[i + 1])) return false;
            i++;
        }
        return true;
    }

    public static void Encode(StringBuilder sb, string s)
    {
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            switch (c)
            {
                case '<': sb.Append("&lt;"); break;
                case '>': sb.Append("&gt;"); break;
                case '&': sb.Append("&amp;"); break;
                case '"': sb.Append("&quot;"); break;
                case >= ' ' and <= '~' when c is not ('\'' or '+'): sb.Append(c); break;
                default:
                    var code = (int)c;
                    if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) code = char.ConvertToUtf32(c, s[++i]);
                    sb.Append("&#x").Append(code.ToString("X", CultureInfo.InvariantCulture)).Append(';');
                    break;
            }
        }
    }
}
