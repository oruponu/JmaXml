using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml;

namespace JmaXml.Tests;

public class InputConsistencyTests
{
    private static readonly JsonSerializerOptions Options = new() { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };
    private const string Xsi = "xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance'";

    [Fact]
    public void Every_official_sample_reads_the_same_from_a_string_and_a_text_reader()
    {
        Parallel.ForEach(Directory.GetFiles(Fixtures.Samples, "*.xml"), path =>
        {
            var xml = File.ReadAllText(path);
            Assert.True(FromString(xml) == FromTextReader(xml), Path.GetFileName(path));
        });
    }

    [Fact]
    public void A_broken_telegram_gives_the_same_outcome_from_a_string_and_a_text_reader()
    {
        const string content = "<Earthquake><ArrivalTime>2026-01-01T09:00:00+09:00</ArrivalTime><jmx_eb:Magnitude type=\"Mj\" description='Ｍ５．９'>5.9</jmx_eb:Magnitude></Earthquake>"
            + "<Intensity><Observation><Pref><Name>東京都</Name><Code>13</Code></Pref><Pref><Name>北海道</Name><Code>01</Code></Pref></Observation></Intensity><Text>強い揺れに警戒してください。\r\n</Text>";
        string[] fragments =
        [
            "<", ">", "/", "'", "\"", "=", "&", "&amp;", "]]>", " ", "\r\n", "\ufeff", "\ud800", "\u0001",
            "<Text/>", "<Text>", "</Text>", "<Control/>", "<f:Extra xmlns:f='urn:x'/>", " xml:lang='ja'", " xmlns=''", " a='1'",
            "<!-- c -->", "<![CDATA[x]]>", "<?target?>", "<!DOCTYPE Report>",
        ];
        var xml = Skeleton.Report(Skeleton.SeisBody(content));
        string[] invalid =
        [
            xml.Replace("<Report ", "<Reports ").Replace("</Report>", "</Reports>"),
            xml.Replace("<Report ", "<Report xmlns:jmx='' "),
            xml.Replace("<Report ", "<Report xmlns:jmx_add='' "),
            xml.Replace("<Report ", "<Report xmlns:xsi='' "),
            xml.Replace("<Control>", "<Control><jmx_eb:Extra/>"),
        ];
        var random = new Random(20261228);
        var broken = Enumerable.Range(0, xml.Length).SelectMany(i => new[] { xml[..i], xml.Remove(i, 1) })
            .Concat(fragments.SelectMany(f => new[] { f + xml, xml + f }))
            .Concat(invalid)
            .Concat(Enumerable.Range(0, 4000).Select(_ => xml.Insert(random.Next(xml.Length + 1), fragments[random.Next(fragments.Length)])));
        Parallel.ForEach(broken, text => Assert.Equal(FromTextReader(text), FromString(text), StringComparer.Ordinal));
    }

    [Theory]
    [InlineData($"<TargetDateTime xsi:nil='true' {Xsi}/>")]
    [InlineData($"<TargetDateTime {Xsi} xsi:nil='true'>ignored</TargetDateTime>")]
    [InlineData($"<TargetDateTime {Xsi} xsi:nil='true'><f:Extra xmlns:f='urn:x'/></TargetDateTime>")]
    [InlineData($"<TargetDateTime {Xsi} xsi:nil='1'/>")]
    [InlineData($"<TargetDateTime {Xsi} xsi:nil='false'>2026-01-01T09:00:00+09:00</TargetDateTime>")]
    [InlineData($"<TargetDateTime {Xsi} xsi:nil='abc'/>")]
    [InlineData("<TargetDateTime xsi:nil='true'/>")]
    [InlineData($"<Unknown {Xsi}/><TargetDateTime xsi:nil='true'/>")]
    public void A_nil_date_gives_the_same_outcome_from_a_string_and_a_text_reader(string date)
    {
        var head = Skeleton.Head.Replace("<TargetDateTime>2026-01-01T09:00:00+09:00</TargetDateTime>", date);
        var xml = Skeleton.Report(Skeleton.SeisBody("<Text>本文</Text>"), head: head);
        Assert.Contains(date, xml, StringComparison.Ordinal);
        Assert.Equal(FromTextReader(xml), FromString(xml), StringComparer.Ordinal);
    }

    private static string FromString(string xml) => Outcome(() => Report.Parse(xml));

    private static string FromTextReader(string xml)
    {
        using var reader = new StringReader(xml);
        return Outcome(() => Report.Parse(reader));
    }

    private static string Outcome(Func<Report> parse)
    {
        try
        {
            var report = parse();
            return JsonSerializer.Serialize(new object[] { report.Control, report.Head, report.Body }, Options);
        }
        catch (JmaXmlException e)
        {
            return $"{e.GetType()} {e.Path} {e.LineNumber} {e.LinePosition} {e.Message} {e.InnerException?.GetType()}";
        }
        catch (XmlException e)
        {
            return $"{e.GetType()} {e.LineNumber} {e.LinePosition} {e.Message}";
        }
    }
}
