using XmlZoat.Core.Errors;
using XmlZoat.Expressions.Regex;

namespace XmlZoat.UnitTests.Schema;

/// <summary>The pattern facet dialect (XSD 1.1 Part 2 Appendix G), which differs from the XPath dialect.</summary>
[TestFixture]
public class SchemaPatternDialectTests
{
    [TestCase("a^b", "a^b", true)]
    [TestCase("a$", "a$", true)]
    [TestCase("a|ab", "ab", true)]
    [TestCase("a", "ab", false)]
    [TestCase("[a-z-[aeiou]]+", "bcd", true)]
    [TestCase("[a-z-[aeiou]]+", "bad", false)]
    public void Pattern_MatchesTheWholeString(string pattern, string text, bool expected)
    {
        bool actual = XsdRegex.GetSchema(pattern, xsd11: true).Regex.IsMatch(text);

        Assert.That(actual, Is.EqualTo(expected));
    }

    [TestCase(@"(a)\1")]
    [TestCase("a*?")]
    [TestCase("(?:a)")]
    public void Pattern_RejectsXPathOnlyFeatures(string pattern)
    {
        Assert.That(() => XsdRegex.GetSchema(pattern, xsd11: true), Throws.InstanceOf<XmlZoatException>());
    }

    [TestCase("[a-c-1-4]", false)]
    [TestCase("[a-c-1-4]", true)]
    public void Hyphen_InAClassAfterARange_IsAnErrorOnlyInXsd10(string pattern, bool xsd11)
    {
        if (xsd11)
        {
            Assert.DoesNotThrow(() => XsdRegex.GetSchema(pattern, xsd11: true));
        }
        else
        {
            Assert.That(() => XsdRegex.GetSchema(pattern, xsd11: false), Throws.InstanceOf<XmlZoatException>());
        }
    }
}
