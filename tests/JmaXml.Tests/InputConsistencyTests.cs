using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml;

namespace JmaXml.Tests;

public class InputConsistencyTests
{
    private static readonly JsonSerializerOptions Options = new() { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };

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
        var random = new Random(20261228);
        var broken = Enumerable.Range(0, xml.Length).SelectMany(i => new[] { xml[..i], xml.Remove(i, 1) })
            .Concat(fragments.SelectMany(f => new[] { f + xml, xml + f }))
            .Concat(Enumerable.Range(0, 4000).Select(_ => xml.Insert(random.Next(xml.Length + 1), fragments[random.Next(fragments.Length)])));
        Parallel.ForEach(broken, text => Assert.Equal(FromTextReader(text), FromString(text), StringComparer.Ordinal));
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
