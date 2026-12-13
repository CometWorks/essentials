using System;
using System.IO;
using System.Xml.Serialization;
using Shared.Tools;
using Xunit;

namespace Essentials.Tests;

public sealed class SafeXmlTests
{
    public sealed class Sample
    {
        public string? Motd { get; set; }
        public string? Name { get; set; }
    }

    private static Sample Read(string xml) =>
        (Sample)SafeXml.Deserialize(new XmlSerializer(typeof(Sample)), new StringReader(xml));

    [Fact]
    public void A_value_made_only_of_spaces_is_kept_as_written()
    {
        Sample sample = Read("<Sample><Motd>   </Motd><Name> padded </Name></Sample>");

        Assert.Equal("   ", sample.Motd);
        Assert.Equal(" padded ", sample.Name);
    }

    [Fact]
    public void Line_breaks_inside_a_value_are_kept()
    {
        Sample sample = Read("<Sample><Motd>one\n\ntwo</Motd></Sample>");

        Assert.Equal("one\n\ntwo", sample.Motd);
    }

    [Fact]
    public void A_document_with_a_DTD_is_refused()
    {
        string xml = "<!DOCTYPE Sample [<!ENTITY x \"value\">]><Sample><Name>&x;</Name></Sample>";

        Assert.ThrowsAny<Exception>(() => Read(xml));
    }
}
