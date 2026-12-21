using System.Linq;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>An ambiguous content model is followed through every state it can be in (XSD 1.1 Part 1 §3.4.4, §3.8.4).</summary>
[TestFixture]
public class AmbiguousContentModelTests
{
    // (a+){1,100} b (a+){1,100}: after n elements a the model can be in about min(n, 100) different states.
    private const string Schema =
        "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>"
        + "<xs:element name='doc'><xs:complexType><xs:sequence>"
        + "<xs:sequence maxOccurs='100'><xs:element name='a' maxOccurs='unbounded'/></xs:sequence>"
        + "<xs:element name='b'/>"
        + "<xs:sequence maxOccurs='100'><xs:element name='a' maxOccurs='unbounded'/></xs:sequence>"
        + "</xs:sequence></xs:complexType></xs:element></xs:schema>";

    private static string Validate(string instance)
    {
        SchemaCheckResult checkedSchema = SchemaChecker.Check(XDocument.Parse(Schema, LoadOptions.SetLineInfo), XsdVersion.Xsd11);
        Assert.That(checkedSchema.Schema, Is.Not.Null, string.Join("; ", checkedSchema.Errors));
        return InstanceValidator.Validate(checkedSchema.Schema!, XDocument.Parse(instance), XsdVersion.Xsd11).Outcome.ToString();
    }

    private static string Doc(int before, bool b, int after) =>
        "<doc>" + string.Concat(Enumerable.Repeat("<a/>", before)) + (b ? "<b/>" : string.Empty) + string.Concat(Enumerable.Repeat("<a/>", after)) + "</doc>";

    [TestCase(1, true, 1, "Valid")]
    [TestCase(150, true, 0, "Invalid")]
    [TestCase(150, true, 7, "Valid")]
    [TestCase(300, true, 300, "Valid")]
    [TestCase(150, false, 0, "Invalid")]
    [TestCase(0, true, 3, "Invalid")]
    public void RepeatedUnboundedGroups_AreFollowedAcrossManyStates(int before, bool b, int after, string expected)
    {
        Assert.That(Validate(Doc(before, b, after)), Is.EqualTo(expected));
    }
}
