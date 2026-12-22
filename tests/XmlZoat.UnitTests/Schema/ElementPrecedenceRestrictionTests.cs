using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>Restricting a base model in which an element and a wildcard both accept a name: the element takes the name first (XSD 1.1 Part 1 §3.4.6 clause 5).</summary>
[TestFixture]
public class ElementPrecedenceRestrictionTests
{
    private const string Name = "<xs:element name='name' type='xs:string'/>";

    private const string OptionalName = "<xs:element name='name' type='xs:string' minOccurs='0'/>";

    private const string AnyLocal = "<xs:any namespace='##local' notQName='a b' minOccurs='0' maxOccurs='2' processContents='skip'/>";

    private const string Other = "<xs:any namespace='##local' notQName='a b c' minOccurs='1' maxOccurs='1' processContents='skip'/>";

    private static string Check(string baseModel, string derivedModel)
    {
        string schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>"
            + "<xs:complexType name='b'>" + baseModel + "</xs:complexType>"
            + "<xs:complexType name='d'><xs:complexContent><xs:restriction base='b'>" + derivedModel + "</xs:restriction></xs:complexContent></xs:complexType></xs:schema>";
        return SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), XsdVersion.Xsd11).Outcome.ToString();
    }

    [Test]
    public void AWildcardMayRestrictABaseWildcard_WhenAnElementOfTheBaseAcceptsTheSameNames()
    {
        // The wildcard of the derived type accepts "name" too, but the base takes the second "name" with its wildcard.
        string result = Check("<xs:all>" + Name + AnyLocal + "</xs:all>", "<xs:sequence>" + Name + Other + "</xs:sequence>");

        Assert.That(result, Is.EqualTo("Valid"));
    }

    [Test]
    public void AWildcardMayNotStandForABaseElement_WhenNoWildcardOfTheBaseIsLeftToTakeTheName()
    {
        // Base: name, then at most one wildcard. A derived wildcard that takes the place of "name" has no base wildcard to stand for.
        const string baseModel = "<xs:sequence>" + Name + "</xs:sequence>";
        const string derived = "<xs:sequence><xs:any namespace='##local' processContents='skip'/></xs:sequence>";

        Assert.That(Check(baseModel, derived), Is.EqualTo("Invalid"));
    }

    [Test]
    public void AWildcardMayNotReplaceABaseElement_ThatTheBaseWildcardWouldAlsoAccept()
    {
        // The base element comes first for the name "name", so the derived wildcard would validate it differently.
        string result = Check("<xs:all>" + OptionalName + AnyLocal + "</xs:all>", "<xs:all>" + Other + "</xs:all>");

        Assert.That(result, Is.EqualTo("Invalid"));
    }
}
