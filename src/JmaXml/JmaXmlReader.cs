using System.Runtime.CompilerServices;
using System.Xml;

namespace JmaXml;

// JmaXmlReader<TextOrXml> can read from a string or an XmlReader. In JmaXmlReader<XmlOnly>, the code for strings is removed at compile time.
internal interface IInput;

internal readonly struct XmlOnly : IInput;

internal readonly struct TextOrXml : IInput;

internal sealed partial class JmaXmlReader<TInput> : BufferPool where TInput : struct, IInput
{
    private const int LinearSiblingLimit = 16;

    private XmlReader? _reader;
    private IXmlLineInfo? _lineInfo;
    private ReportCursor? _cursor;
    private Scope[]? _restoredScopes;
    private Segment[] _path = [];
    private int _pathCount;
    private Sibling[] _siblings = [];
    private int _siblingCount;

    public JmaXmlReader(XmlReader reader) => Attach(reader);

    public JmaXmlReader(ReportCursor cursor) => _cursor = cursor;

    public static JmaXmlReader<TInput> Open(XmlReader reader, string name, string ns)
    {
        var r = new JmaXmlReader<TInput>(reader);
        r.MoveToElement(name, ns);
        return r;
    }

    public string LocalName => Cursor is { } cursor ? cursor.SharedLocalName : _reader!.LocalName;

    public string NamespaceUri => Cursor is { } cursor ? cursor.NamespaceUri : _reader!.NamespaceURI;

    public bool InNamespace(string ns) => NamespaceUri == ns;

    public string Path => ScopePath(int.MaxValue);

    // Without AggressiveInlining, Native AOT calls IsText every time, which makes Stream input 3-9% slower.
    private static bool IsText
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => typeof(TInput) == typeof(TextOrXml);
    }

    private ReportCursor? Cursor
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => IsText ? _cursor : null;
    }

    public void MoveToElement(string name, string ns)
    {
        var reader = _reader!;
        while (reader.NodeType != XmlNodeType.Element)
        {
            if (!reader.Read()) throw Error($"Element '{name}' not found");
        }
        if (reader.LocalName != name || reader.NamespaceURI != ns)
        {
            throw Error($"Expected element '{name}' in namespace '{ns}' but found '{reader.LocalName}' in namespace '{reader.NamespaceURI}'");
        }
        _path[0] = new Segment(name, 1, reader.Depth);
        _pathCount = 1;
    }

    public Scope Enter()
    {
        if (Cursor is { } cursor) return new Scope(cursor.Enter(), false, 0, 0, 0) { FromCursor = true };
        var reader = _reader!;
        var (line, position) = Position();
        return new Scope(reader.Depth, reader.IsEmptyElement, line, position, _siblingCount);
    }

    public void Exit(in Scope scope)
    {
        if (Cursor is { } cursor) cursor.Exit();
        else _siblingCount = scope.SiblingStart;
    }

    public bool NextChild(ref Scope scope)
    {
        if (Cursor is not null && TryNextCursorChild(out var found)) return found;
        if (IsText && scope.FromCursor)
        {
            scope = _restoredScopes![scope.Depth];
            // Seek has already moved to this child and counted it.
            if (scope.RevisitChild) return true;
        }
        var reader = _reader!;
        if (!scope.Entered)
        {
            scope.Entered = true;
            reader.Read();
            if (scope.Empty) return false;
        }
        while (true)
        {
            switch (reader.NodeType)
            {
                case XmlNodeType.Element:
                    PushSegment(ref scope);
                    return true;
                case XmlNodeType.EndElement when reader.Depth == scope.Depth:
                    reader.Read();
                    return false;
                case XmlNodeType.None:
                    throw Error("Unexpected end of document");
                default:
                    reader.Read();
                    break;
            }
        }
    }

    public void Skip()
    {
        if (Cursor is not null) SkipCursorChild();
        else _reader!.Skip();
    }

    public void Once(ref bool seen, string name)
    {
        if (seen) throw Duplicate(name);
        seen = true;
    }

    public JmaXmlException Missing(in Scope scope, string name)
    {
        var message = $"Required element '{name}' is missing";
        return Cursor is null
            ? new JmaXmlException(message, ScopePath(scope.Depth) + "/" + name, scope.Line, scope.Position)
            : CursorError(message, "/" + name, consumed: true);
    }

    public JmaXmlException MissingAttribute(string name)
    {
        var message = $"Required attribute '{name}' is missing";
        return Cursor is null ? Error(message, Path + "/@" + name) : CursorError(message, "/@" + name);
    }

    public JmaXmlException Duplicate(string name) => Error($"Element '{name}' occurs more than once");

    public JmaXmlException Error(string message, Exception? inner = null) =>
        Cursor is null ? Error(message, Path, inner) : CursorError(message, "", inner: inner);

    private JmaXmlException Error(string message, string path, Exception? inner = null)
    {
        var (line, position) = Position();
        return new JmaXmlException(message, path, line, position, inner);
    }

    private JmaXmlException CursorError(string message, string suffix, bool consumed = false, Exception? inner = null)
    {
        using var reader = _cursor!.OpenReader();
        var diagnostic = new JmaXmlReader<TextOrXml>(reader);
        _cursor.Seek(diagnostic);
        var exception = diagnostic.Error(message, diagnostic.Path + suffix, inner);
        // With XmlReader, this error comes after reading past the element, so an XML error in the next node takes precedence.
        if (consumed) reader.Skip();
        return exception;
    }

    private (int Line, int Position) Position() =>
        _lineInfo is { } info && info.HasLineInfo() ? (info.LineNumber, info.LinePosition) : (0, 0);

    private string ScopePath(int depth)
    {
        return string.Join("/", _path.Take(_pathCount).Where(s => s.Depth <= depth).Select(s => s.Ordinal >= 2 ? $"{s.Name}[{s.Ordinal}]" : s.Name));
    }

    private void Attach(XmlReader reader)
    {
        _path = new Segment[16];
        _siblings = new Sibling[32];
        _reader = reader;
        _lineInfo = reader as IXmlLineInfo;
        if (reader.NameTable is not { } names) return;
        names.Add(XmlNamespaces.Jmx);
        names.Add(XmlNamespaces.InformationBasis);
        names.Add(XmlNamespaces.ElementBasis);
        names.Add(XmlNamespaces.Meteorology);
        names.Add(XmlNamespaces.Seismology);
        names.Add(XmlNamespaces.Volcanology);
    }

    // The generated code keeps the values it has already read; only the reader changes.
    private void Resume(ReportCursor cursor, bool next)
    {
        _cursor = null;
        Attach(cursor.Resume());
        _restoredScopes = new Scope[cursor.Depth];
        cursor.Seek(this, _restoredScopes, next);
    }

    // The JIT does not inline methods with try/catch, so those blocks are kept out of NextChild, Skip and ReadContent.
    private bool TryNextCursorChild(out bool found)
    {
        var cursor = _cursor!;
        try
        {
            found = cursor.NextChild();
            return true;
        }
        catch (ReportCursor.UseXmlReaderException)
        {
            Resume(cursor, next: true);
            found = false;
            return false;
        }
    }

    private void SkipCursorChild()
    {
        var cursor = _cursor!;
        try
        {
            cursor.Skip();
        }
        catch (ReportCursor.UseXmlReaderException)
        {
            // The element may be a known one with an unexpected prefix, so NextChild returns it again under the name from XmlReader.
            Resume(cursor, next: false);
            _restoredScopes![^1].RevisitChild = true;
        }
    }

    private void PushSegment(ref Scope scope)
    {
        var depth = _reader!.Depth;
        var name = _reader.LocalName;
        var ordinal = scope.Siblings is { } siblings ? CountInDictionary(siblings, name) : CountInList(ref scope, name);
        var count = _pathCount;
        var path = _path;
        while (count > 0 && path[count - 1].Depth >= depth) count--;
        if (count == path.Length)
        {
            Array.Resize(ref _path, count * 2);
            path = _path;
        }
        path[count] = new Segment(name, ordinal, depth);
        _pathCount = count + 1;
    }

    private int CountInList(ref Scope scope, string name)
    {
        var siblings = _siblings;
        var end = _siblingCount;
        for (var i = scope.SiblingStart; i < end; i++)
        {
            ref var sibling = ref siblings[i];
            if (SameName(sibling.Name, name)) return ++sibling.Count;
        }
        if (end - scope.SiblingStart < LinearSiblingLimit)
        {
            if (end == siblings.Length) Array.Resize(ref _siblings, end * 2);
            _siblings[end] = new Sibling(name, 1);
            _siblingCount = end + 1;
            return 1;
        }
        var dictionary = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = scope.SiblingStart; i < end; i++) dictionary[siblings[i].Name] = siblings[i].Count;
        _siblingCount = scope.SiblingStart;
        scope.Siblings = dictionary;
        return CountInDictionary(dictionary, name);
    }

    private static bool SameName(string a, string b) => (object)a == b || (a.Length == b.Length && a[0] == b[0] && a == b);

    private static int CountInDictionary(Dictionary<string, int> siblings, string name)
    {
        var ordinal = siblings.GetValueOrDefault(name) + 1;
        siblings[name] = ordinal;
        return ordinal;
    }

    private struct Sibling(string name, int count)
    {
        public readonly string Name = name;
        public int Count = count;
    }

    private readonly record struct Segment(string Name, int Ordinal, int Depth);
}
