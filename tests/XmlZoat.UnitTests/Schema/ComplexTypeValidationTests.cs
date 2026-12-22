using System.Xml.Linq;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>Complex types, content models and attributes (XSD 1.1 Part 1 §3.4, §3.8, §3.2; UPA §3.8.6).</summary>
[TestFixture]
public class ComplexTypeValidationTests
{
    private const string Header = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>";

    private static string Validate(string schemaBody, string instance, XsdVersion version = XsdVersion.Xsd11)
    {
        SchemaCheckResult checkedSchema = SchemaChecker.Check(XDocument.Parse(Header + schemaBody + "</xs:schema>", LoadOptions.SetLineInfo), version);
        Assert.That(checkedSchema.Schema, Is.Not.Null, string.Join("; ", checkedSchema.Errors));
        return InstanceValidator.Validate(checkedSchema.Schema!, XDocument.Parse(instance), version).Outcome.ToString();
    }

    private static SchemaCheckOutcome Check(string schemaBody, XsdVersion version = XsdVersion.Xsd11) =>
        SchemaChecker.Check(XDocument.Parse(Header + schemaBody + "</xs:schema>", LoadOptions.SetLineInfo), version).Outcome;

    private const string Sequence =
        "<xs:element name='r'><xs:complexType><xs:sequence>"
        + "<xs:element name='a' type='xs:int'/><xs:element name='b' type='xs:string' minOccurs='0' maxOccurs='3'/>"
        + "</xs:sequence></xs:complexType></xs:element>";

    [TestCase("<r><a>1</a></r>", "Valid")]
    [TestCase("<r><a>1</a><b>x</b><b>y</b></r>", "Valid")]
    [TestCase("<r><a>1</a><b/><b/><b/><b/></r>", "Invalid")]
    [TestCase("<r><b>x</b></r>", "Invalid")]
    [TestCase("<r><a>x</a></r>", "Invalid")]
    [TestCase("<r/>", "Invalid")]
    [TestCase("<r>text<a>1</a></r>", "Invalid")]
    [TestCase("<r> <a>1</a>\n</r>", "Valid")]
    public void Sequence_IsMatchedInOrder(string instance, string expected)
    {
        Assert.That(Validate(Sequence, instance), Is.EqualTo(expected));
    }

    [TestCase("<r><x/><y/></r>", "Valid")]
    [TestCase("<r><y/><x/></r>", "Valid")]
    [TestCase("<r><x/></r>", "Invalid")]
    [TestCase("<r><x/><x/><y/></r>", "Invalid")]
    public void All_AcceptsAnyOrder(string instance, string expected)
    {
        const string schema = "<xs:element name='r'><xs:complexType><xs:all><xs:element name='x' type='xs:string'/><xs:element name='y' type='xs:string'/></xs:all></xs:complexType></xs:element>";

        Assert.That(Validate(schema, instance), Is.EqualTo(expected));
    }

    [TestCase("<r><x/><x/><x/></r>", "Valid")]
    [TestCase("<r><x/><y/><x/></r>", "Valid")]
    [TestCase("<r/>", "Invalid")]
    [TestCase("<r><y/><y/></r>", "Invalid")]
    public void CountedChoice_IsFollowedWithoutExpandingTheCount(string instance, string expected)
    {
        const string schema =
            "<xs:element name='r'><xs:complexType><xs:choice minOccurs='3' maxOccurs='100000'>"
            + "<xs:element name='x' type='xs:string'/><xs:element name='y' type='xs:string'/></xs:choice></xs:complexType></xs:element>";

        Assert.That(Validate(schema, instance), Is.EqualTo(expected));
    }

    [TestCase("<r k='1'>5</r>", "Valid")]
    [TestCase("<r>5</r>", "Invalid")]
    [TestCase("<r k='1'>x</r>", "Invalid")]
    [TestCase("<r k='1' z='2'>5</r>", "Invalid")]
    [TestCase("<r k='1'><c/></r>", "Invalid")]
    public void SimpleContent_ExtendsASimpleTypeWithAttributes(string instance, string expected)
    {
        const string schema =
            "<xs:element name='r'><xs:complexType><xs:simpleContent><xs:extension base='xs:int'>"
            + "<xs:attribute name='k' type='xs:int' use='required'/></xs:extension></xs:simpleContent></xs:complexType></xs:element>";

        Assert.That(Validate(schema, instance), Is.EqualTo(expected));
    }

    [TestCase("<r><a/><b/></r>", "Valid")]
    [TestCase("<r><b/></r>", "Invalid")]
    public void ComplexContentExtension_AppendsToTheBaseModel(string instance, string expected)
    {
        const string schema =
            "<xs:complexType name='base'><xs:sequence><xs:element name='a' type='xs:string'/></xs:sequence></xs:complexType>"
            + "<xs:element name='r'><xs:complexType><xs:complexContent><xs:extension base='base'>"
            + "<xs:sequence><xs:element name='b' type='xs:string'/></xs:sequence></xs:extension></xs:complexContent></xs:complexType></xs:element>";

        Assert.That(Validate(schema, instance), Is.EqualTo(expected));
    }

    [Test]
    public void MixedContent_AllowsText()
    {
        const string schema = "<xs:element name='r'><xs:complexType mixed='true'><xs:sequence><xs:element name='a' type='xs:string' minOccurs='0'/></xs:sequence></xs:complexType></xs:element>";

        Assert.That(Validate(schema, "<r>hello <a/> world</r>"), Is.EqualTo("Valid"));
    }

    [TestCase("<r><i id='a'/><i id='b'/></r>", "Valid")]
    [TestCase("<r><i id='a'/><i id='a'/></r>", "Invalid")]
    public void Id_MustBeUniqueInTheDocument(string instance, string expected)
    {
        const string schema =
            "<xs:element name='r'><xs:complexType><xs:sequence><xs:element name='i' maxOccurs='unbounded'><xs:complexType>"
            + "<xs:attribute name='id' type='xs:ID'/></xs:complexType></xs:element></xs:sequence></xs:complexType></xs:element>";

        Assert.That(Validate(schema, instance), Is.EqualTo(expected));
    }

    [TestCase("Xsd10", "Invalid")]
    [TestCase("Xsd11", "Invalid")]
    public void Idref_MustMatchAnId_InBothVersions(string versionName, string expected)
    {
        const string schema =
            "<xs:element name='r'><xs:complexType><xs:attribute name='ref' type='xs:IDREF'/></xs:complexType></xs:element>";

        Assert.That(Validate(schema, "<r ref='nothing'/>", versionName == "Xsd10" ? XsdVersion.Xsd10 : XsdVersion.Xsd11), Is.EqualTo(expected));
    }

    [Test]
    public void RecursiveGroupThroughAnElement_IsValid()
    {
        const string schema =
            "<xs:group name='g'><xs:sequence><xs:element name='x'><xs:complexType><xs:sequence>"
            + "<xs:group ref='g' minOccurs='0'/></xs:sequence></xs:complexType></xs:element></xs:sequence></xs:group>"
            + "<xs:element name='r'><xs:complexType><xs:group ref='g'/></xs:complexType></xs:element>";

        Assert.That(Validate(schema, "<r><x><x/></x></r>"), Is.EqualTo("Valid"));
    }

    [Test]
    public void DeepNesting_DoesNotOverflowTheStack()
    {
        const string schema =
            "<xs:element name='n'><xs:complexType><xs:sequence><xs:element ref='n' minOccurs='0'/></xs:sequence></xs:complexType></xs:element>";
        SchemaCheckResult checkedSchema = SchemaChecker.Check(XDocument.Parse(Header + schema + "</xs:schema>"), XsdVersion.Xsd11);
        var document = new XDocument();
        XElement current = new("n");
        document.Add(current);
        for (int i = 1; i < 20000; i++)
        {
            var child = new XElement("n");
            current.Add(child);
            current = child;
        }

        Assert.That(InstanceValidator.Validate(checkedSchema.Schema!, document, XsdVersion.Xsd11).Outcome, Is.EqualTo(ValidationOutcome.Valid));
    }

    [TestCase("<xs:complexType name='t'><xs:sequence><xs:element name='a' type='xs:string'/><xs:element name='a' type='xs:int'/></xs:sequence></xs:complexType>", "Invalid")]
    [TestCase("<xs:complexType name='t'><xs:choice><xs:element name='a' type='xs:string'/><xs:sequence><xs:element name='a' type='xs:string'/></xs:sequence></xs:choice></xs:complexType>", "Invalid")]
    [TestCase("<xs:complexType name='t'><xs:sequence><xs:element name='a' type='xs:string' minOccurs='0'/><xs:element name='a' type='xs:string'/></xs:sequence></xs:complexType>", "Invalid")]
    [TestCase("<xs:complexType name='t'><xs:sequence><xs:element name='a' type='xs:string'/><xs:element name='b' type='xs:string'/></xs:sequence></xs:complexType>", "Valid")]
    [TestCase("<xs:complexType name='t'><xs:attribute name='x'/><xs:attribute name='x'/></xs:complexType>", "Invalid")]
    [TestCase("<xs:complexType name='t'><xs:complexContent><xs:extension base='t'/></xs:complexContent></xs:complexType>", "Invalid")]
    [TestCase("<xs:group name='g'><xs:sequence><xs:group ref='g'/></xs:sequence></xs:group>", "Invalid")]
    [TestCase("<xs:complexType name='t'><xs:sequence minOccurs='3' maxOccurs='2'><xs:element name='a' type='xs:string'/></xs:sequence></xs:complexType>", "Invalid")]
    [TestCase("<xs:complexType name='t'><xs:sequence><xs:element ref='missing'/></xs:sequence></xs:complexType>", "Invalid")]
    public void SchemaChecks_ComplexTypeConstraints(string schema, string expected)
    {
        SchemaCheckOutcome outcome = Check(schema, XsdVersion.Xsd10);

        Assert.That(outcome == SchemaCheckOutcome.Valid ? "Valid" : "Invalid", Is.EqualTo(expected));
    }
}
