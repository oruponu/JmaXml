using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Xml;
using System.Xml.Schema;

namespace JmaXml;

internal sealed partial class JmaXmlReader<TInput>
{
    private static readonly char[] XmlWhitespace = [' ', '\t', '\r', '\n'];

    public string ReadString() => ReadContent();

    public string ReadToken() => Collapse(ReadContent());

    public ImmutableArray<string> ReadList() => SplitList(ReadContent());

    public float ReadFloat() => ConvertContent(XmlConvert.ToSingle);

    public float? ReadNullableFloat() => ConvertNullableContent(XmlConvert.ToSingle);

    public int ReadInt() => ConvertContent(XmlConvert.ToInt32);

    public int? ReadNullableInt() => ConvertNullableContent(XmlConvert.ToInt32);

    public byte ReadByte() => ConvertContent(XmlConvert.ToByte);

    public bool ReadBool() => ConvertContent(XmlConvert.ToBoolean);

    public DateTimeOffset ReadDateTimeOffset() => ConvertContent(ToDateTimeOffset);

    public DateTimeOffset? ReadNullableDateTimeOffset()
    {
        if (IsNil())
        {
            if (Cursor is null || !TryReadCursorContent(out _)) _reader!.Skip();
            return null;
        }
        return ReadDateTimeOffset();
    }

    public TimeSpan ReadDuration() => ConvertContent(XmlConvert.ToTimeSpan);

    public string? AttributeString(string name) => Cursor is { } cursor ? cursor.AttributeValue(name) : _reader!.GetAttribute(name);

    public string RequiredAttributeString(string name) => AttributeString(name) ?? throw MissingAttribute(name);

    public string? AttributeToken(string name) => AttributeString(name) is { } s ? Collapse(s) : null;

    public string RequiredAttributeToken(string name) => Collapse(RequiredAttributeString(name));

    public ImmutableArray<string> RequiredAttributeList(string name) => SplitList(RequiredAttributeString(name));

    public float? AttributeFloat(string name) => ConvertAttribute(name, XmlConvert.ToSingle);

    public float RequiredAttributeFloat(string name) => ConvertRequiredAttribute(name, XmlConvert.ToSingle);

    public int? AttributeInt(string name) => ConvertAttribute(name, XmlConvert.ToInt32);

    public int RequiredAttributeInt(string name) => ConvertRequiredAttribute(name, XmlConvert.ToInt32);

    public byte? AttributeByte(string name) => ConvertAttribute(name, XmlConvert.ToByte);

    public byte RequiredAttributeByte(string name) => ConvertRequiredAttribute(name, XmlConvert.ToByte);

    public bool? AttributeBool(string name) => ConvertAttribute(name, XmlConvert.ToBoolean);

    public bool RequiredAttributeBool(string name) => ConvertRequiredAttribute(name, XmlConvert.ToBoolean);

    private string ReadContent() => ReadContent(out _);

    private string ReadContent(out (int Line, int Position) start)
    {
        if (Cursor is not null && TryReadCursorContent(out var text))
        {
            start = default;
            return text;
        }
        start = Position();
        return ReadXmlContent(start);
    }

    private bool TryReadCursorContent([NotNullWhen(true)] out string? text)
    {
        var cursor = _cursor!;
        try
        {
            text = cursor.ReadContent();
            return true;
        }
        catch (ReportCursor.UseXmlReaderException)
        {
            Resume(cursor, next: false);
            text = null;
            return false;
        }
    }

    private string ReadXmlContent((int Line, int Position) start)
    {
        try
        {
            return _reader!.ReadElementContentAsString();
        }
        catch (XmlException e) when (_reader!.ReadState != ReadState.Error)
        {
            throw new JmaXmlException("Element content could not be read as text", Path, start.Line, start.Position, e);
        }
    }

    private T ConvertContent<T>(Func<string, T> convert)
    {
        var text = ReadContent(out var start);
        return ConvertValue(text, convert, null, start.Line, start.Position);
    }

    private T? ConvertNullableContent<T>(Func<string, T> convert) where T : struct
    {
        var text = ReadContent(out var start);
        return text.Length == 0 ? null : ConvertValue(text, convert, null, start.Line, start.Position);
    }

    private T? ConvertAttribute<T>(string name, Func<string, T> convert) where T : struct
    {
        var text = AttributeString(name);
        if (text is null) return null;
        var (line, position) = Position();
        return ConvertValue(text, convert, name, line, position);
    }

    private T ConvertRequiredAttribute<T>(string name, Func<string, T> convert)
    {
        var text = AttributeString(name) ?? throw MissingAttribute(name);
        var (line, position) = Position();
        return ConvertValue(text, convert, name, line, position);
    }

    private T ConvertValue<T>(string text, Func<string, T> convert, string? attribute, int line, int position)
    {
        try
        {
            return convert(text);
        }
        catch (Exception e) when (e is FormatException or OverflowException or ArgumentException)
        {
            var message = $"Value '{text}' could not be converted";
            var suffix = attribute is null ? "" : "/@" + attribute;
            if (Cursor is not null) throw CursorError(message, suffix, consumed: attribute is null, inner: e);
            throw new JmaXmlException(message, Path + suffix, line, position, e);
        }
    }

    private bool IsNil()
    {
        // ReportCursor leaves values other than "true" to XmlReader.
        if (Cursor is { } cursor) return cursor.AttributeValue("xsi:nil") is not null;
        var text = _reader!.GetAttribute("nil", XmlSchema.InstanceNamespace);
        if (text is null) return false;
        var (line, position) = Position();
        return ConvertValue(text, XmlConvert.ToBoolean, "nil", line, position);
    }

    private static DateTimeOffset ToDateTimeOffset(string text)
    {
        var value = text.Trim(XmlWhitespace);
        if (!HasOffset(value)) throw new FormatException("The dateTime value has no time zone offset");
        return XmlConvert.ToDateTimeOffset(value);
    }

    private static bool HasOffset(string s) =>
        s.EndsWith('Z') || (s.Length >= 6 && (s[^6] == '+' || s[^6] == '-') && s[^3] == ':');

    private static string Collapse(string s) => string.Join(' ', s.Split(XmlWhitespace, StringSplitOptions.RemoveEmptyEntries));

    private static ImmutableArray<string> SplitList(string s) => [.. s.Split(XmlWhitespace, StringSplitOptions.RemoveEmptyEntries)];
}
