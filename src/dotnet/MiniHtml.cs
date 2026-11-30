using System.Net;
using System.Text.RegularExpressions;

namespace SecadorasBuscar;

// Parser HTML minimo y selector CSS (subconjunto) para no depender de NuGet.
// Soporta: etiqueta, .clase, #id, [attr], [attr=val], [attr*=val], [attr^=val],
// [attr$=val], listas por coma y descendencia por espacio.

public sealed partial class HtmlNode
{
    public string Tag { get; }
    public Dictionary<string, string> Attributes { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HtmlNode? Parent { get; }
    public List<HtmlNode> Children { get; } = new();
    public List<string> TextParts { get; } = new();

    public HtmlNode(string tag, HtmlNode? parent = null)
    {
        Tag = tag;
        Parent = parent;
    }

    public string Text()
    {
        var bits = new List<string>(TextParts);
        foreach (var child in Children)
        {
            string t = child.Text();
            if (t.Length > 0) bits.Add(t);
        }
        return SelectorEngine.CleanText(string.Join(" ", bits));
    }
}

public static partial class HtmlParserLite
{
    private static readonly HashSet<string> VoidTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "area", "base", "br", "col", "embed", "hr", "img", "input", "link",
        "meta", "param", "source", "track", "wbr"
    };

    private static readonly HashSet<string> SkipTags = new(StringComparer.OrdinalIgnoreCase)
    { "script", "style", "noscript", "svg" };

    [GeneratedRegex(@"<!--.*?-->|<!DOCTYPE[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex JunkRegex();

    [GeneratedRegex(@"<(/?)([A-Za-z][\w-]*)([^>]*?)(/?)>", RegexOptions.Singleline)]
    private static partial Regex TagRegex();

    [GeneratedRegex(@"([\w:-]+)(?:\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s""'=<>`]+)))?")]
    private static partial Regex AttrRegex();

    public static HtmlNode Parse(string html, int maxNodes = 60000)
    {
        string clean = JunkRegex().Replace(html, "");
        var root = new HtmlNode("#root");
        var stack = new List<HtmlNode> { root };
        int nodes = 0;
        int last = 0;

        foreach (Match m in TagRegex().Matches(clean))
        {
            if (m.Index > last)
            {
                string text = WebUtility.HtmlDecode(clean[last..m.Index]);
                AddText(stack, text);
            }
            last = m.Index + m.Length;

            string tag = m.Groups[2].Value.ToLowerInvariant();
            bool closing = m.Groups[1].Value == "/";
            bool selfClosing = m.Groups[4].Value == "/" || VoidTags.Contains(tag);

            if (closing)
            {
                for (int i = stack.Count - 1; i > 0; i--)
                {
                    if (stack[i].Tag == tag)
                    {
                        stack.RemoveRange(i, stack.Count - i);
                        break;
                    }
                }
                continue;
            }

            nodes++;
            if (nodes > maxNodes) throw new InvalidDataException("HTML demasiado grande para analizar (max_nodes)");

            var node = new HtmlNode(tag, stack[^1]);
            foreach (Match a in AttrRegex().Matches(m.Groups[3].Value))
            {
                string key = a.Groups[1].Value.ToLowerInvariant();
                string value = a.Groups[2].Success ? a.Groups[2].Value
                    : a.Groups[3].Success ? a.Groups[3].Value
                    : a.Groups[4].Success ? a.Groups[4].Value : "";
                node.Attributes[key] = WebUtility.HtmlDecode(value);
            }
            stack[^1].Children.Add(node);
            if (!selfClosing) stack.Add(node);
        }

        if (last < clean.Length) AddText(stack, WebUtility.HtmlDecode(clean[last..]));
        return root;
    }

    private static void AddText(List<HtmlNode> stack, string text)
    {
        string trimmed = text.Trim();
        if (trimmed.Length == 0) return;
        if (stack.Skip(1).Any(n => SkipTags.Contains(n.Tag))) return;
        stack[^1].TextParts.Add(trimmed);
    }
}

public static partial class SelectorEngine
{
    [GeneratedRegex(@"([A-Za-z][\w-]*)|(\.[\w-]+)|(#[\w-]+)|(\[[^\]]+\])")]
    private static partial Regex PartRegex();

    [GeneratedRegex(@"^([\w:-]+)(?:\s*([*^$]?=)\s*(.+))?$")]
    private static partial Regex AttrPartRegex();

    public static string CleanText(string value) => Regex.Replace(value ?? "", @"\s+", " ").Trim();

    public static List<HtmlNode> Select(HtmlNode root, string selector)
    {
        var found = new List<HtmlNode>();
        var seen = new HashSet<HtmlNode>();
        foreach (string group in selector.Split(','))
        {
            string[] chain = group.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (chain.Length == 0) continue;
            var current = new List<HtmlNode> { root };
            foreach (string compound in chain)
            {
                var parts = ParseCompound(compound);
                var next = new List<HtmlNode>();
                var local = new HashSet<HtmlNode>();
                foreach (var baseNode in current)
                {
                    foreach (var desc in Descendants(baseNode))
                    {
                        if (!local.Add(desc)) continue;
                        if (Matches(desc, parts)) next.Add(desc);
                    }
                }
                current = next;
                if (current.Count == 0) break;
            }
            foreach (var node in current)
            {
                if (seen.Add(node)) found.Add(node);
            }
        }
        return found;
    }

    public static HtmlNode? First(HtmlNode root, string selector)
    {
        var nodes = Select(root, selector);
        return nodes.Count == 0 ? null : nodes[0];
    }

    private static IEnumerable<HtmlNode> Descendants(HtmlNode node)
    {
        foreach (var child in node.Children)
        {
            yield return child;
            foreach (var d in Descendants(child)) yield return d;
        }
    }

    private sealed record SelectorParts(
        string Tag,
        List<string> Classes,
        List<string> Ids,
        List<(string Name, string Op, string Value)> Attributes);

    private static SelectorParts ParseCompound(string selector)
    {
        string tag = "";
        var classes = new List<string>();
        var ids = new List<string>();
        var attrs = new List<(string, string, string)>();
        int pos = 0;
        foreach (Match m in PartRegex().Matches(selector))
        {
            if (m.Index != pos) throw new FormatException("Selector CSS no soportado: " + selector);
            pos = m.Index + m.Length;
            if (m.Groups[1].Success) tag = m.Groups[1].Value.ToLowerInvariant();
            else if (m.Groups[2].Success) classes.Add(m.Groups[2].Value[1..]);
            else if (m.Groups[3].Success) ids.Add(m.Groups[3].Value[1..]);
            else
            {
                string inner = m.Groups[4].Value[1..^1].Trim();
                Match am = AttrPartRegex().Match(inner);
                if (!am.Success) throw new FormatException("Atributo no soportado: " + m.Groups[4].Value);
                string name = am.Groups[1].Value.ToLowerInvariant();
                string op = am.Groups[2].Success ? am.Groups[2].Value : "";
                string raw = am.Groups[3].Success ? am.Groups[3].Value.Trim() : "";
                if (raw.Length >= 2 && (raw[0] == '"' || raw[0] == '\'') && raw[^1] == raw[0])
                    raw = raw[1..^1];
                attrs.Add((name, op, raw));
            }
        }
        if (pos != selector.Length) throw new FormatException("Selector CSS no soportado: " + selector);
        return new SelectorParts(tag, classes, ids, attrs);
    }

    private static bool Matches(HtmlNode node, SelectorParts parts)
    {
        if (node.Tag == "#root") return false;
        if (parts.Tag.Length > 0 && node.Tag != parts.Tag) return false;
        var classes = node.Attributes.GetValueOrDefault("class", "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Classes.Any(c => !classes.Contains(c))) return false;
        if (parts.Ids.Any(i => node.Attributes.GetValueOrDefault("id") != i)) return false;
        foreach (var (name, op, value) in parts.Attributes)
        {
            if (!node.Attributes.TryGetValue(name, out string? actual)) return false;
            if (op.Length == 0) continue;
            if (op == "=" && actual != value) return false;
            if (op == "*=" && !actual.Contains(value, StringComparison.Ordinal)) return false;
            if (op == "^=" && !actual.StartsWith(value, StringComparison.Ordinal)) return false;
            if (op == "$=" && !actual.EndsWith(value, StringComparison.Ordinal)) return false;
        }
        return true;
    }
}
