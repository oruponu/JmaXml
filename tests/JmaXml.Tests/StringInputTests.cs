using System.Xml;

namespace JmaXml.Tests;

public class StringInputTests
{
    [Theory]
    [InlineData("<Text> \tあ\r\nい\rう\u0085\u2028 </Text>", " \tあ\nい\nう\u0085\u2028 ")]
    [InlineData("<Text label='a>b' other=\"'\">本文</Text>", "本文")]
    [InlineData("<Text>あ&amp;い&#xD;う</Text>", "あ&い\rう")]
    [InlineData("<Text><![CDATA[<x>]]>𠮷<!-- c -->あ<?target data?>い</Text>", "<x>𠮷あい")]
    [InlineData("<Text xmlns='urn:x'>ignored</Text><Text>本文</Text>", "本文")]
    [InlineData("<Unknown><Text>ignored</Text></Unknown><Text>本文</Text>", "本文")]
    [InlineData("<f:Extra xmlns:f='urn:x'/><Text>本文</Text>", "本文")]
    [InlineData("<Text a='1' b='2' c='3' d='4' e='5' f='6' g='7' h='8' i='9'>本文</Text>", "本文")]
    [InlineData("<Text xml:space='preserve'>  本文  </Text>", "  本文  ")]
    [InlineData("<Unknown/><?target data?><Text>本文</Text>", "本文")]
    [InlineData("<Unknown><f:Extra xmlns:f='urn:x'/></Unknown><Text>本文</Text>", "本文")]
    [InlineData("<Text>あ<?target data?>い</Text>", "あい")]
    [InlineData("<Text\n lang='ja'>本文</Text>", "本文")]
    [InlineData("<Text>前</Text><f:Extra xmlns:f='urn:x'/>", "前")]
    [InlineData("<f:Text xmlns:f='http://xml.kishou.go.jp/jmaxml1/body/seismology1/'>本文</f:Text>", "本文")]
    public void Text_preserves_xml_semantics(string content, string expected)
    {
        var report = Report.Parse(Skeleton.Report(Skeleton.SeisBody(content)));
        Assert.Equal(expected, ((Seismology.Body)report.Body).Text, StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("xmlns:f='urn:x'")]
    [InlineData("xml:lang='ja'")]
    [InlineData("a='1' b='2' c='3' d='4' e='5' f='6' g='7' h='8' i='9'")]
    public void Root_attributes_unknown_to_the_schema_are_accepted(string attributes)
    {
        var xml = Skeleton.Report(Skeleton.SeisBody("<Text>本文</Text>")).Replace("<Report ", $"<Report {attributes} ");
        Assert.Equal("本文", ((Seismology.Body)Report.Parse(xml).Body).Text, StringComparer.Ordinal);
    }

    [Theory]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(100)]
    public void Deeply_nested_unknown_elements_are_skipped(int depth)
    {
        var nested = string.Concat(Enumerable.Repeat("<Unknown>", depth)) + string.Concat(Enumerable.Repeat("</Unknown>", depth));
        var report = Report.Parse(Skeleton.Report(Skeleton.SeisBody(nested + "<Text>本文</Text>")));
        Assert.Equal("本文", ((Seismology.Body)report.Body).Text, StringComparer.Ordinal);
    }

    [Fact]
    public void Known_elements_are_found_after_many_distinct_element_names()
    {
        var unknown = string.Concat(Enumerable.Range(0, 5000).Select(i => $"<Unknown{i}/>")) + $"<{new string('a', 65)}/>";
        var report = Report.Parse(Skeleton.Report(Skeleton.SeisBody(unknown + "<Text>本文</Text>")));
        Assert.Equal("本文", ((Seismology.Body)report.Body).Text, StringComparer.Ordinal);
    }

    [Fact]
    public void A_known_child_with_an_inherited_prefix_is_not_skipped()
    {
        var xml = Skeleton.Report(Skeleton.SeisBody("<Text>本文</Text>"), Skeleton.Control.Replace("<Title>", "<jmx:Title>").Replace("</Title>", "</jmx:Title>"))
            .Replace("<Report ", "<Report xmlns:jmx='http://xml.kishou.go.jp/jmaxml1/' ");
        Assert.Equal("震度速報", Report.Parse(xml).Control.Title, StringComparer.Ordinal);
    }

    [Fact]
    public void Values_with_the_same_length_and_first_middle_and_last_characters_remain_distinct()
    {
        const string items = "<Pref><Name>a1b1c</Name><Code>01</Code></Pref><Pref><Name>a2b2c</Name><Code>02</Code></Pref>";
        var report = Report.Parse(Skeleton.Report(Skeleton.SeisBody($"<Intensity><Observation>{items}</Observation></Intensity>")));
        var prefs = ((Seismology.Body)report.Body).Intensity!.Observation!.Pref;
        Assert.Equal(["a1b1c", "a2b2c"], prefs.Select(p => p.Name));
    }

    [Theory]
    [InlineData("<Text x='a' x='b'/>")]
    [InlineData("<Text xmlns='http://www.w3.org/XML/1998/namespace'/>")]
    [InlineData("<Text xmlns='http://www.w3.org/2000/xmlns/'/>")]
    [InlineData("<Unknown><Nested></Unknown></Nested>")]
    [InlineData("<Unknown><p:Extra/></Unknown>")]
    [InlineData("<Unknown><1Bad/></Unknown>")]
    [InlineData("<Text xmlns:a='urn:a' xmlns:b='urn:a' a:x='a' b:x='b'/>")]
    [InlineData("<Text a='<'/>")]
    [InlineData("<Text>]]></Text>")]
    [InlineData("<Text>\u0001</Text>")]
    [InlineData("<Text>\ufffe</Text>")]
    [InlineData("<Text>x</text>")]
    [InlineData("<b:Text/>")]
    [InlineData("<Text>x</Text><Unknown/>extra<")]
    [InlineData("<Text>前</Text><f:Extra xmlns:f='urn:x'/><Unknown></Body>")]
    public void Xml_errors_keep_the_reader_position(string content)
    {
        var xml = Skeleton.Report(Skeleton.SeisBody(content));
        using var reader = new StringReader(xml);
        var expected = Assert.Throws<XmlException>(() => Report.Parse(reader));
        var actual = Assert.Throws<XmlException>(() => Report.Parse(xml));
        Assert.Equal((expected.LineNumber, expected.LinePosition), (actual.LineNumber, actual.LinePosition));
        Assert.Equal(expected.Message, actual.Message, StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("<Text>前</Text><Text>後</Text>", "Report/Body/Text[2]")]
    [InlineData("<Text xmlns='urn:x'/><Text/><Text/>", "Report/Body/Text[3]")]
    [InlineData("<Text xmlns=''><Unknown><Text/></Unknown></Text><Text/><Text/>", "Report/Body/Text[3]")]
    [InlineData("<Text>前</Text><f:Extra xmlns:f='urn:x'/><Text>後</Text>", "Report/Body/Text[2]")]
    [InlineData("<Text>前</Text><Text\n lang='ja'>後</Text>", "Report/Body/Text[2]")]
    [InlineData("<Text>前</Text><Text\t/>", "Report/Body/Text[2]")]
    [InlineData("<Text>前</Text><f:Text xmlns:f='urn:x'/><Text>後</Text>", "Report/Body/Text[3]")]
    [InlineData("<Text>前</Text><Earthquake><f:Extra xmlns:f='urn:x'/></Earthquake><Text/>", "Report/Body/Earthquake/ArrivalTime")]
    [InlineData("<Text>前</Text><Earthquake><ArrivalTime>2026-01-01T09:00:00+09:00</ArrivalTime><jmx_eb:Magnitude type='Mj'>5.0</jmx_eb:Magnitude><f:Extra xmlns:f='urn:x'/></Earthquake><Text/>", "Report/Body/Text[2]")]
    [InlineData("<Intensity><Observation><Pref><Name>東京都</Name><Code>13</Code></Pref><Pref><Code>01</Code><f:Extra xmlns:f='urn:x'/></Pref></Observation></Intensity>", "Report/Body/Intensity/Observation/Pref[2]/Name")]
    [InlineData("<Earthquake><ArrivalTime>abc</ArrivalTime></Earthquake>", "Report/Body/Earthquake/ArrivalTime")]
    [InlineData("<Earthquake><ArrivalTime xml:lang='ja'>abc</ArrivalTime></Earthquake>", "Report/Body/Earthquake/ArrivalTime")]
    [InlineData("<Earthquake><ArrivalTime>あ<?target data?>い</ArrivalTime></Earthquake>", "Report/Body/Earthquake/ArrivalTime")]
    [InlineData("<Text>前<?target data?>後</Text><Text/>", "Report/Body/Text[2]")]
    [InlineData("<Text/><Unknown><f:Extra xmlns:f='urn:x'/></Unknown><Text/>", "Report/Body/Text[2]")]
    [InlineData("<Intensity><Observation><Pref><Name>東京都</Name><Code>13</Code></Pref>\r\n  <Pref><Code>01</Code></Pref></Observation></Intensity>", "Report/Body/Intensity/Observation/Pref[2]/Name")]
    [InlineData("<Earthquake><ArrivalTime>2026-01-01T09:00:00+09:00</ArrivalTime><jmx_eb:Magnitude>5.0</jmx_eb:Magnitude></Earthquake>", "Report/Body/Earthquake/Magnitude/@type")]
    public void Schema_errors_keep_the_reader_path_and_position(string content, string path)
    {
        var xml = Skeleton.Report(Skeleton.SeisBody(content));
        using var reader = new StringReader(xml);
        var expected = Assert.Throws<JmaXmlException>(() => Report.Parse(reader));
        var actual = Assert.Throws<JmaXmlException>(() => Report.Parse(xml));
        Assert.Equal(path, actual.Path, StringComparer.Ordinal);
        Assert.Equal((expected.LineNumber, expected.LinePosition), (actual.LineNumber, actual.LinePosition));
        Assert.Equal(expected.InnerException?.GetType(), actual.InnerException?.GetType());
        Assert.Equal(expected.Message, actual.Message, StringComparer.Ordinal);
    }
}
