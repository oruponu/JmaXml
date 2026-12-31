using System.Buffers;
using System.Xml;
using System.Xml.Schema;

namespace JmaXml;

// Reads the string passed to Report.Parse directly. Anything it might read differently from XmlReader is left to XmlReader.
internal sealed class ReportCursor(string xml) : IDisposable
{
    private const int MaxDepth = 16;
    private const int MaxSharedLength = 64;
    private const int NameSlots = 1024;

    private static readonly SearchValues<char> Special = SearchValues.Create(
        "\0\u0001\u0002\u0003\u0004\u0005\u0006\u0007\u0008\u000b\u000c\u000e\u000f" +
        "\u0010\u0011\u0012\u0013\u0014\u0015\u0016\u0017\u0018\u0019\u001a\u001b\u001c\u001d\u001e\u001f&]");
    private static readonly SearchValues<char> AttributeSpecial = SearchValues.Create("<\t\r\n");

    // Shared by all calls to avoid allocating element names. Concurrent writes only replace a slot, and a name is compared before it is returned.
    private static readonly string?[] Names = new string?[NameSlots];

    private readonly Attribute[] _attributes = new Attribute[8];
    private readonly string?[] _values = new string?[xml.Length switch { < 8192 => 32, < 32768 => 128, _ => 512 }];
    private readonly Frame[] _parents = new Frame[MaxDepth];
    private XmlReader? _resumed;
    private Element _current;
    private int _depth;
    private int _attributeCount;
    private int _at;
    private int _name;
    private int _nameLength;

    public int Depth => _depth;

    public string NamespaceUri { get; private set; } = "";

    public string SharedLocalName
    {
        get
        {
            var name = LocalName;
            var hash = 2166136261u;
            foreach (var c in name) hash = (hash ^ c) * 16777619;
            ref var slot = ref Names[(hash ^ (hash >> 15)) & (NameSlots - 1)];
            var existing = slot;
            if (existing is not null && name.SequenceEqual(existing)) return existing;
            var text = name.ToString();
            if (text.Length <= MaxSharedLength) slot = text;
            return text;
        }
    }

    private ReadOnlySpan<char> LocalName => xml.AsSpan(_name, _nameLength);

    // References, any "]" (it may belong to "]]>"), comments, CDATA sections, DTDs, surrogates and characters that XML does not allow are left to XmlReader.
    public static bool CanRead(ReadOnlySpan<char> text) =>
        !text.ContainsAny(Special) && !text.ContainsAnyInRange('\ud800', '\udfff') &&
        !text.ContainsAny('\ufffe', '\uffff') && text.IndexOf("<!") < 0;

    public bool Start()
    {
        if (xml.StartsWith("<?xml", StringComparison.Ordinal))
        {
            var end = xml.IndexOf("?>", StringComparison.Ordinal);
            if (end < 0) return false;
            _at = end + 2;
            if (xml.AsSpan(0, _at) is not ("<?xml version=\"1.0\"?>" or
                "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" or
                "<?xml version=\"1.0\" encoding=\"UTF-8\" ?>" or
                "<?xml version=\"1.0\" encoding=\"utf-8\"?>" or
                "<?xml version=\"1.0\" encoding=\"utf-8\" ?>" or
                "<?xml version='1.0' encoding='UTF-8'?>" or
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"no\"?>")) return false;
        }
        SkipWhitespace();
        if (!xml.AsSpan(_at).StartsWith("<Report")) return false;
        ReadStart("", false, false);
        return LocalName is "Report" && NamespaceUri == XmlNamespaces.Jmx;
    }

    public void Finish()
    {
        if (_resumed is null)
        {
            SkipWhitespace();
            if (_at == xml.Length) return;
            // Let XmlReader check what follows the root element.
            _resumed = OpenReader();
            _resumed.MoveToContent();
            _resumed.Skip();
        }
        while (_resumed.Read())
        {
        }
    }

    public int Enter()
    {
        if (_depth == MaxDepth) throw new UseXmlReaderException();
        _parents[_depth] = new Frame(_current);
        return _depth++;
    }

    public void Exit() => _depth--;

    public bool NextChild()
    {
        ref var frame = ref _parents[_depth - 1];
        if (!NextChild(in frame.Parent)) return false;
        frame.Children++;
        return true;
    }

    // The generated code matched no name, so check here that the names are valid.
    public void Skip(int depth = 0)
    {
        if (depth == MaxDepth || !IsSimpleName(LocalName)) throw new UseXmlReaderException();
        var parent = _current;
        if (parent.Empty) return;
        while (true)
        {
            var length = xml.AsSpan(_at).IndexOf('<');
            if (length < 0) throw new UseXmlReaderException();
            _at += length;
            if (!NextChild(in parent)) return;
            Skip(depth + 1);
        }
    }

    public string? AttributeValue(string name)
    {
        for (var i = 0; i < _attributeCount; i++)
        {
            ref readonly var attribute = ref _attributes[i];
            if (xml.AsSpan(attribute.Name, attribute.NameLength).SequenceEqual(name))
            {
                return SharedValue(xml.AsSpan(attribute.Start, attribute.Length));
            }
        }
        return null;
    }

    public string ReadContent()
    {
        if (_current.Empty) return "";
        var rest = xml.AsSpan(_at);
        var length = rest.IndexOf('<');
        if (length < 0) throw new UseXmlReaderException();
        _at += length;
        ReadEnd(in _current);
        var text = rest[..length];
        return text.Contains('\r') ? text.ToString().Replace("\r\n", "\n").Replace('\r', '\n') : SharedValue(text);
    }

    public XmlReader OpenReader() => Report.CreateReader(xml);

    public XmlReader Resume() => _resumed = OpenReader();

    // Moves the reader to the current element and fills scopes with the state of each open element.
    // next also moves past the last child, which has already been read.
    public void Seek<TInput>(JmaXmlReader<TInput> reader, Scope[]? scopes = null, bool next = false) where TInput : struct, IInput
    {
        reader.MoveToElement("Report", XmlNamespaces.Jmx);
        for (var i = 0; i < _depth; i++)
        {
            var scope = reader.Enter();
            for (var j = 0; j < _parents[i].Children; j++)
            {
                if (j != 0) reader.Skip();
                if (!reader.NextChild(ref scope)) throw new UseXmlReaderException();
            }
            if (scopes is not null) scopes[i] = scope;
        }
        if (next && _parents[_depth - 1].Children > 0) reader.Skip();
    }

    public void Dispose() => _resumed?.Dispose();

    private void SkipWhitespace()
    {
        while (_at < xml.Length && xml[_at] is ' ' or '\n' or '\t' or '\r') _at++;
    }

    private bool NextChild(in Element parent)
    {
        if (parent.Empty) return false;
        SkipWhitespace();
        if (xml.Length - _at < 3 || xml[_at] != '<' || xml[_at + 1] == '?') throw new UseXmlReaderException();
        if (xml[_at + 1] == '/')
        {
            ReadEnd(in parent);
            return false;
        }
        ReadStart(parent.DefaultNamespace, parent.HasElementBasis, parent.HasSchemaInstance);
        return true;
    }

    // Does not check the element name. It is valid if the generated code matches it, and Skip checks the others.
    private void ReadStart(string ns, bool hasElementBasis, bool hasSchemaInstance)
    {
        var start = ++_at;
        var length = xml.AsSpan(start).IndexOfAny('>', ' ', '/');
        if (length <= 0) throw new UseXmlReaderException();
        _at += length;
        _attributeCount = 0;
        if (xml[_at] == ' ') ReadAttributes(ref ns, ref hasElementBasis, ref hasSchemaInstance);

        var empty = xml[_at] == '/';
        if (empty) _at++;
        if (_at == xml.Length || xml[_at++] != '>') throw new UseXmlReaderException();
        _current = new Element(start, length, ns, hasElementBasis, hasSchemaInstance, empty);
        _name = start;
        _nameLength = length;
        NamespaceUri = ns;
        if (xml.AsSpan(start, length).StartsWith("jmx_eb:"))
        {
            if (!hasElementBasis) throw new UseXmlReaderException();
            _name += "jmx_eb:".Length;
            _nameLength -= "jmx_eb:".Length;
            NamespaceUri = XmlNamespaces.ElementBasis;
        }
    }

    private void ReadAttributes(ref string ns, ref bool hasElementBasis, ref bool hasSchemaInstance)
    {
        do
        {
            SkipWhitespace();
            if (_at == xml.Length) throw new UseXmlReaderException();
            if (xml[_at] is '>' or '/') return;
            if (_attributeCount == _attributes.Length) throw new UseXmlReaderException();
            var start = _at;
            var length = xml.AsSpan(start).IndexOf('=');
            if (length is <= 0 or > 64 || xml.Length - start - length < 3) throw new UseXmlReaderException();
            var name = xml.AsSpan(start, length);
            for (var i = 0; i < _attributeCount; i++)
            {
                ref readonly var previous = ref _attributes[i];
                if (name.SequenceEqual(xml.AsSpan(previous.Name, previous.NameLength))) throw new UseXmlReaderException();
            }
            _at += length + 1;
            var quote = xml[_at++];
            if (quote is not ('"' or '\'')) throw new UseXmlReaderException();
            var valueLength = xml.AsSpan(_at).IndexOf(quote);
            if (valueLength < 0) throw new UseXmlReaderException();
            var value = xml.AsSpan(_at, valueLength);
            if (value.ContainsAny(AttributeSpecial)) throw new UseXmlReaderException();
            _attributes[_attributeCount++] = new Attribute(start, length, _at, valueLength);
            _at += valueLength + 1;
            if (_at == xml.Length) throw new UseXmlReaderException();
            switch (name)
            {
                case "xmlns":
                    ns = value switch
                    {
                        XmlNamespaces.Jmx => XmlNamespaces.Jmx,
                        XmlNamespaces.InformationBasis => XmlNamespaces.InformationBasis,
                        XmlNamespaces.Meteorology => XmlNamespaces.Meteorology,
                        XmlNamespaces.Seismology => XmlNamespaces.Seismology,
                        XmlNamespaces.Volcanology => XmlNamespaces.Volcanology,
                        "http://www.w3.org/XML/1998/namespace" or "http://www.w3.org/2000/xmlns/" => throw new UseXmlReaderException(),
                        _ => value.ToString(),
                    };
                    break;
                case "xmlns:jmx_eb" when value is XmlNamespaces.ElementBasis:
                    hasElementBasis = true;
                    break;
                case "xmlns:xsi" when value is XmlSchema.InstanceNamespace:
                    hasSchemaInstance = true;
                    break;
                case "xsi:nil" when hasSchemaInstance && value is "true":
                case "xmlns:jmx" when value is XmlNamespaces.Jmx:
                case "xmlns:jmx_add" when value is "http://xml.kishou.go.jp/jmaxml1/addition1/":
                    break;
                default:
                    if (!IsSimpleName(name)) throw new UseXmlReaderException();
                    break;
            }
        } while (xml[_at] is ' ' or '\r' or '\n' or '\t');
    }

    private void ReadEnd(in Element element)
    {
        var rest = xml.AsSpan(_at);
        if (rest.Length - 3 < element.Length || rest[0] != '<' || rest[1] != '/' || rest[element.Length + 2] != '>' ||
            !rest.Slice(2, element.Length).SequenceEqual(xml.AsSpan(element.Start, element.Length)))
        {
            throw new UseXmlReaderException();
        }
        _at += element.Length + 3;
    }

    private string SharedValue(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty) return "";
        if (text.Length > MaxSharedLength) return text.ToString();
        var slot = (text[0] * 997 + text[^1] * 31 + text[text.Length >> 1] * 13 + text.Length * 7) & (_values.Length - 1);
        ref var existing = ref _values[slot];
        if (existing is not null && text.SequenceEqual(existing)) return existing;
        return existing = text.ToString();
    }

    private static bool IsSimpleName(ReadOnlySpan<char> name)
    {
        if (name.IsEmpty || !char.IsAsciiLetter(name[0])) return false;
        foreach (var c in name)
        {
            if (!char.IsAsciiLetterOrDigit(c)) return false;
        }
        return true;
    }

    public sealed class UseXmlReaderException : Exception;

    private readonly record struct Attribute(int Name, int NameLength, int Start, int Length);

    private readonly record struct Element(int Start, int Length, string DefaultNamespace, bool HasElementBasis, bool HasSchemaInstance, bool Empty);

    private struct Frame(Element parent)
    {
        public readonly Element Parent = parent;
        public int Children;
    }
}
