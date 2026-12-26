using System;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>A clash in a model with huge occurrence bounds is still found (MS particlesZ033_c).</summary>
[TestFixture]
public class LargeBoundAmbiguityTests
{
    private static bool Compiles(string type, string version)
    {
        string schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'><xs:complexType name='t'>" + type + "</xs:complexType></xs:schema>";
        return SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), (XsdVersion)Enum.Parse(typeof(XsdVersion), version)).Schema is not null;
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void ARepeatedElementFollowedByItself_IsAmbiguous_WhateverTheBounds(string version)
    {
        // Arrange: e1 may be repeated up to 5 times, and a further e1 follows, so the fifth e1 can be either.
        const string small = "<xs:sequence><xs:element name='e1' maxOccurs='5'/><xs:element name='e1'/></xs:sequence>";
        const string large = "<xs:sequence minOccurs='557' maxOccurs='6000'><xs:sequence minOccurs='56' maxOccurs='100'>"
            + "<xs:element name='e1' minOccurs='7922' maxOccurs='10000'/><xs:element name='e2'/></xs:sequence><xs:element name='e2'/>"
            + "<xs:sequence><xs:element name='e1' maxOccurs='5'/><xs:element name='e1'/></xs:sequence></xs:sequence>";

        // Act
        bool smallCompiles = Compiles(small, version);
        bool largeCompiles = Compiles(large, version);

        // Assert
        Assert.That(smallCompiles, Is.False);
        Assert.That(largeCompiles, Is.False);
    }

    [TestCase("Xsd10")]
    [TestCase("Xsd11")]
    public void AModelWithHugeBoundsAndNoClash_Compiles(string version)
    {
        // Arrange
        const string large = "<xs:sequence minOccurs='557' maxOccurs='6000'><xs:sequence minOccurs='56' maxOccurs='100'>"
            + "<xs:element name='e1' minOccurs='7922' maxOccurs='10000'/><xs:element name='e2'/></xs:sequence><xs:element name='e3' maxOccurs='5'/>"
            + "<xs:element name='e4' minOccurs='3' maxOccurs='9000'/></xs:sequence>";

        // Act
        bool compiles = Compiles(large, version);

        // Assert
        Assert.That(compiles, Is.True);
    }
}
