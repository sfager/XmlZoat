using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>The XSD 1.0 lexical space of <c>xs:anyURI</c> (XSD 1.0 Part 2 §3.2.17.1).</summary>
[TestFixture]
public class Xsd10AnyUriTests
{
    [TestCase("", true)]
    [TestCase("a/b:c", true)]
    [TestCase("http://example.com/a%20b#f", true)]
    [TestCase("urn:isbn:1", true)]
    [TestCase("C:\\a b", true)]
    [TestCase("\\a\\b", true)]
    [TestCase("%", false)]
    [TestCase("a%2", false)]
    [TestCase("a%zz", false)]
    [TestCase("a#b#c", false)]
    [TestCase(":a", false)]
    [TestCase("b:", false)]
    [TestCase("b:#f", false)]
    [TestCase("1a:b", false)]
    public void IsValid_FollowsTheUriReferenceSyntax(string value, bool expected)
    {
        // Act
        bool valid = Xsd10AnyUri.IsValid(value);

        // Assert
        Assert.That(valid, Is.EqualTo(expected));
    }

    [TestCase(SchemaVersion.Xsd10, false)]
    [TestCase(SchemaVersion.Xsd11, true)]
    public void AnInstanceValue_IsRestrictedOnlyByXsd10(SchemaVersion version, bool expected)
    {
        // Arrange
        SchemaSet set = SchemaSet.Parse("<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'><xs:element name='e' type='xs:anyURI'/></xs:schema>", version);

        // Act
        SchemaValidationResult result = set.Validate("<e>:a</e>");

        // Assert
        Assert.That(result.IsValid, Is.EqualTo(expected));
    }
}
