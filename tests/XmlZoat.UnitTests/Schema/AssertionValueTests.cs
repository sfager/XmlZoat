using System;
using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>$value in an assertion on simple content: the items of a list type, and the untyped text of xs:anySimpleType (IBM assert_035, d4_3_15v18, d4_3_15ii18).</summary>
[TestFixture]
public class AssertionValueTests
{
    private static string Validate(string baseType, string extraTypes, string test, string instance)
    {
        string schema = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>" + extraTypes
            + "<xs:element name='root' type='rootType'/><xs:complexType name='rootType'><xs:simpleContent><xs:extension base='" + baseType + "'><xs:attribute name='attr' type='xs:string'/>"
            + "<xs:assert test=\"" + test + "\"/></xs:extension></xs:simpleContent></xs:complexType></xs:schema>";
        SchemaCheckResult check = SchemaChecker.Check(XDocument.Parse(schema, LoadOptions.SetLineInfo), XsdVersion.Xsd11);
        Assert.That(check.Schema, Is.Not.Null, string.Join("; ", check.Errors));
        return InstanceValidator.Validate(check.Schema!, XDocument.Parse(instance), XsdVersion.Xsd11).Outcome.ToString();
    }

    private const string IntList = "<xs:simpleType name='ints'><xs:list itemType='xs:integer'/></xs:simpleType>";

    [TestCase("count($value) le 5", "<root>1 2 3</root>", "Valid")]
    [TestCase("count($value) le 5", "<root>1 2 3 4 5 6</root>", "Invalid")]
    [TestCase("every $x in $value satisfies $x mod 2 = 0", "<root>2 4 6</root>", "Valid")]
    [TestCase("every $x in $value satisfies $x mod 2 = 0", "<root>2 3</root>", "Invalid")]
    [TestCase("count($value) = 0", "<root/>", "Valid")]
    public void ForAListType_ValueIsTheSequenceOfItsItems(string test, string instance, string expected)
    {
        Assert.That(Validate("ints", IntList, test, instance), Is.EqualTo(expected));
    }

    [TestCase("@attr", "<root attr='x'>abc</root>", "Valid")]
    [TestCase("@attr", "<root>abc</root>", "Invalid")]
    [TestCase("$value eq 'abc'", "<root>abc</root>", "Valid")]
    [TestCase("$value eq 'abc'", "<root>abd</root>", "Invalid")]
    public void ForAnySimpleType_ValueIsTheUntypedText(string test, string instance, string expected)
    {
        Assert.That(Validate("xs:anySimpleType", string.Empty, test, instance), Is.EqualTo(expected));
    }
}
