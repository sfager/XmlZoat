using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Linq;
using XmlZoat.Core.Types;

namespace XmlZoat.UnitTests.Schema;

/// <summary>The public schema API: compile a set, validate documents against it, share it between threads (design.md Sections 7 and 12).</summary>
[TestFixture]
public class SchemaSetTests
{
    private const string Schema = @"<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:t' xmlns:t='urn:t' elementFormDefault='qualified'>
  <xs:simpleType name='Percent'><xs:restriction base='xs:integer'><xs:minInclusive value='0'/><xs:maxInclusive value='100'/></xs:restriction></xs:simpleType>
  <xs:element name='order'><xs:complexType><xs:sequence><xs:element name='qty' type='t:Percent'/></xs:sequence></xs:complexType></xs:element>
</xs:schema>";

    private static string Order(string quantity) => "<order xmlns='urn:t'><qty>" + quantity + "</qty></order>";

    [Test]
    public void AValidDocument_IsValidAndCarriesItsTypes()
    {
        // Arrange
        SchemaSet set = SchemaSet.Parse(Schema);

        // Act
        SchemaValidationResult result = set.Validate(Order("40"));

        // Assert
        XdmNode root = result.Document!.Children.Single();
        XdmNode qty = root.Children.Single();
        Assert.Multiple(() =>
        {
            Assert.That(result.IsValid, Is.True);
            Assert.That(result.Validity, Is.EqualTo(SchemaValidity.Valid));
            Assert.That(result.Message, Is.Null);
            Assert.That(qty.Name!.LocalName, Is.EqualTo("qty"));
            Assert.That(qty.Node.Tree.Types!.Get(qty.Node.TypeCode).DisplayName, Is.EqualTo("{urn:t}Percent"));
        });
    }

    [Test]
    public void AnInvalidDocument_IsReportedWithAReasonAndNoTree()
    {
        // Arrange
        SchemaSet set = SchemaSet.Parse(Schema);

        // Act
        SchemaValidationResult result = set.Validate(Order("400"));

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(result.IsValid, Is.False);
            Assert.That(result.Validity, Is.EqualTo(SchemaValidity.Invalid));
            Assert.That(result.Message, Is.Not.Null.And.Not.Empty);
            Assert.That(result.Document, Is.Null);
        });
    }

    [Test]
    public void AnXDocument_CanBeValidated()
    {
        // Arrange
        SchemaSet set = SchemaSet.Parse(Schema);

        // Act
        SchemaValidationResult result = set.Validate(XDocument.Parse(Order("5")));

        // Assert
        Assert.That(result.IsValid, Is.True);
    }

    [Test]
    public void ADocumentThatIsNotWellFormed_RaisesADynamicError()
    {
        // Arrange
        SchemaSet set = SchemaSet.Parse(Schema);

        // Act
        TestDelegate act = () => set.Validate("<order");

        // Assert
        Assert.Throws<XmlZoatDynamicException>(act);
    }

    [Test]
    public void ASchemaThatBreaksAConstraint_RaisesAStaticErrorNamingTheConstraint()
    {
        // Arrange
        const string broken = @"<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'><xs:element name='a' type='missing'/></xs:schema>";

        // Act
        XmlZoatStaticException? error = Assert.Throws<XmlZoatStaticException>(() => SchemaSet.Parse(broken));

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(error!.ErrorCode.NamespaceUri, Is.EqualTo("http://www.w3.org/2001/XMLSchema"));
            Assert.That(error.ErrorCode.LocalName, Is.Not.Empty);
            Assert.That(error.Message, Is.Not.Empty);
        });
    }

    [Test]
    public void ASchemaThatIsNotWellFormed_RaisesAStaticError()
    {
        // Arrange and Act
        TestDelegate act = () => SchemaSet.Parse("<xs:schema");

        // Assert
        Assert.Throws<XmlZoatStaticException>(act);
    }

    [Test]
    public void Compile_ReadsSchemaDocumentsAndTheirIncludesOnlyThroughTheResolver()
    {
        // Arrange
        string directory = Path.Combine(Path.GetTempPath(), "xmlzoat-schemaset-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(
                Path.Combine(directory, "main.xsd"),
                @"<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'><xs:include schemaLocation='types.xsd'/><xs:element name='n' type='Count'/></xs:schema>");
            File.WriteAllText(
                Path.Combine(directory, "types.xsd"),
                @"<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'><xs:simpleType name='Count'><xs:restriction base='xs:int'><xs:maxInclusive value='9'/></xs:restriction></xs:simpleType></xs:schema>");
            string main = Path.Combine(directory, "main.xsd");

            // Act
            SchemaSet set = SchemaSet.Compile(new[] { main }, new FileSystemResourceResolver(directory), SchemaVersion.Xsd10);
            TestDelegate denied = () => SchemaSet.Compile(new[] { main }, new FileSystemResourceResolver(Path.GetTempPath() + "elsewhere"));

            // Assert
            Assert.Multiple(() =>
            {
                Assert.That(set.Version, Is.EqualTo(SchemaVersion.Xsd10));
                Assert.That(set.Validate("<n>5</n>").IsValid, Is.True);
                Assert.That(set.Validate("<n>50</n>").IsValid, Is.False);
                Assert.Throws<XmlZoatStaticException>(denied);
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void AnArgumentThatIsNull_IsRefused()
    {
        // Arrange
        SchemaSet set = SchemaSet.Parse(Schema);

        // Act and Assert
        Assert.Multiple(() =>
        {
            Assert.Throws<ArgumentNullException>(() => SchemaSet.Parse(null!));
            Assert.Throws<ArgumentNullException>(() => SchemaSet.Compile(null!, new FileSystemResourceResolver()));
            Assert.Throws<ArgumentNullException>(() => SchemaSet.Compile(new[] { "a.xsd" }, null!));
            Assert.Throws<ArgumentNullException>(() => set.Validate((string)null!));
            Assert.Throws<ArgumentNullException>(() => set.Validate((XDocument)null!));
        });
    }

    [Test]
    public void ASetShared_GivesTheSameVerdictOnEveryThread()
    {
        // Arrange
        SchemaSet set = SchemaSet.Parse(Schema);
        var wrong = new System.Collections.Concurrent.ConcurrentBag<string>();

        // Act
        Parallel.For(0, 400, i =>
        {
            bool valid = i % 3 != 0;
            SchemaValidationResult result = set.Validate(Order(valid ? (i % 100).ToString() : "1" + (i + 100)));
            if (result.IsValid != valid || (valid && result.Document is null))
            {
                wrong.Add("document " + i);
            }
        });

        // Assert
        Assert.That(wrong, Is.Empty);
    }

    private static string StringRestriction(string facets) =>
        "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'><xs:element name='e'><xs:simpleType><xs:restriction base='xs:string'>" + facets + "</xs:restriction></xs:simpleType></xs:element></xs:schema>";

    [TestCase(SchemaVersion.Xsd10, "<xs:length value='5'/><xs:minLength value='1'/>")]
    [TestCase(SchemaVersion.Xsd11, "<xs:length value='5'/><xs:minLength value='1'/>")]
    [TestCase(SchemaVersion.Xsd11, "<xs:length value='5'/><xs:maxLength value='10'/>")]
    public void LengthBesideMinLengthOrMaxLength_IsASchemaError(SchemaVersion version, string facets)
    {
        // Act
        TestDelegate act = () => SchemaSet.Parse(StringRestriction(facets), version);

        // Assert
        Assert.That(act, Throws.InstanceOf<XmlZoatException>());
    }

    [TestCase("\\p{IsNoSuchBlock}", SchemaVersion.Xsd11, true)]
    [TestCase("\\p{IsNoSuchBlock}", SchemaVersion.Xsd10, false)]
    [TestCase("\\p{Is}", SchemaVersion.Xsd11, false)]
    public void UnknownBlockName_IsAcceptedOnlyByXsd11(string pattern, SchemaVersion version, bool accepted)
    {
        // Arrange
        string schema = StringRestriction("<xs:pattern value='" + pattern + "'/>");

        // Act
        bool compiled;
        try
        {
            SchemaSet.Parse(schema, version);
            compiled = true;
        }
        catch (XmlZoatException)
        {
            compiled = false;
        }

        // Assert
        Assert.That(compiled, Is.EqualTo(accepted));
    }

    [TestCase("\\p{IsNoSuchBlock}")]
    [TestCase("\\P{IsNoSuchBlock}")]
    public void UnknownBlockEscapeInXsd11_MatchesEveryCharacter(string pattern)
    {
        // Arrange
        SchemaSet set = SchemaSet.Parse(StringRestriction("<xs:pattern value='" + pattern + "'/>"), SchemaVersion.Xsd11);

        // Act
        SchemaValidationResult result = set.Validate("<e>a</e>");

        // Assert
        Assert.That(result.IsValid, Is.True);
    }
}