using System;
using System.Xml.Linq;
using XmlZoat.Core.Names;
using XmlZoat.Core.Trees;
using XmlZoat.Core.Types;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Components;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>The validating stage takes events, validates the document they make and passes a valid one on with its types (design.md Section 6).</summary>
[TestFixture]
public class ValidatingSinkTests
{
    private const string Schema = @"<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:t' xmlns:t='urn:t' elementFormDefault='qualified'>
  <xs:simpleType name='Percent'><xs:restriction base='xs:integer'><xs:minInclusive value='0'/><xs:maxInclusive value='100'/></xs:restriction></xs:simpleType>
  <xs:element name='order'><xs:complexType><xs:sequence><xs:element name='qty' type='t:Percent'/></xs:sequence><xs:attribute name='level' type='t:Percent'/></xs:complexType></xs:element>
</xs:schema>";

    private static CompiledSchema Compile() => SchemaChecker.Check(XDocument.Parse(Schema, LoadOptions.SetLineInfo), XsdVersion.Xsd11).Schema!;

    private static void Order(ValidatingSink sink, string quantity, string? level = null)
    {
        NamePool pool = NamePool.Shared;
        sink.StartDocument(null);
        sink.StartElement(pool.Allocate("urn:t", "order"), "t", TypeCodes.Untyped);
        sink.Namespace("t", "urn:t");
        if (level is not null)
        {
            sink.Attribute(pool.Allocate("", "level"), "", level, TypeCodes.UntypedAtomic);
        }

        sink.Comment("kept");
        sink.StartElement(pool.Allocate("urn:t", "qty"), "t", TypeCodes.Untyped);
        sink.Text(quantity.AsSpan());
        sink.EndElement();
        sink.EndElement();
        sink.EndDocument();
    }

    [Test]
    public void AValidDocument_ReachesTheNextStageWithItsTypes()
    {
        // Arrange
        var builder = new TreeBuilder(fragment: false, baseUri: null);
        var sink = new ValidatingSink(Compile(), XsdVersion.Xsd11, builder);

        // Act
        Order(sink, "40", "7");
        TinyTree tree = builder.Build();

        // Assert
        int qty = -1;
        for (int i = 0; i < tree.Count; i++)
        {
            if (tree.Kind(i) == NodeKind.Element && NamePool.Shared.GetLocalName(tree.NameCode(i)) == "qty")
            {
                qty = i;
            }
        }

        Assert.Multiple(() =>
        {
            Assert.That(sink.Result!.Value.Outcome, Is.EqualTo(ValidationOutcome.Valid));
            Assert.That(tree.Types, Is.Not.Null);
            Assert.That(tree.Types!.Get(tree.TypeCode(qty)).DisplayName, Is.EqualTo("{urn:t}Percent"));
            Assert.That(tree.Types.Get(tree.AttType[0]).DisplayName, Is.EqualTo("{urn:t}Percent"));
        });
    }

    [Test]
    public void AnInvalidDocument_IsReportedAndNotPassedOn()
    {
        // Arrange
        var builder = new TreeBuilder(fragment: false, baseUri: null);
        var sink = new ValidatingSink(Compile(), XsdVersion.Xsd11, builder);

        // Act
        Order(sink, "400");
        TinyTree tree = builder.Build();

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(sink.Result!.Value.Outcome, Is.EqualTo(ValidationOutcome.Invalid));
            Assert.That(tree.Count, Is.LessThanOrEqualTo(1));
        });
    }

    [Test]
    public void TheVerdict_IsNotAvailableBeforeTheDocumentEnds()
    {
        // Arrange
        var sink = new ValidatingSink(Compile(), XsdVersion.Xsd11, new TreeBuilder(fragment: false, baseUri: null));

        // Act
        sink.StartDocument(null);

        // Assert
        Assert.That(sink.Result, Is.Null);
    }

    [Test]
    public void AnAttributeAfterContent_IsRefused()
    {
        // Arrange
        NamePool pool = NamePool.Shared;
        var sink = new ValidatingSink(Compile(), XsdVersion.Xsd11, new TreeBuilder(fragment: false, baseUri: null));
        sink.StartDocument(null);
        sink.StartElement(pool.Allocate("urn:t", "order"), "", TypeCodes.Untyped);
        sink.Text("x".AsSpan());

        // Act
        TestDelegate act = () => sink.Attribute(pool.Allocate("", "level"), "", "1", TypeCodes.UntypedAtomic);

        // Assert
        Assert.Throws<InvalidOperationException>(act);
    }

    [Test]
    public void ASecondDocument_IsRefused()
    {
        // Arrange
        var sink = new ValidatingSink(Compile(), XsdVersion.Xsd11, new TreeBuilder(fragment: false, baseUri: null));
        sink.StartDocument(null);

        // Act
        TestDelegate act = () => sink.StartDocument(null);

        // Assert
        Assert.Throws<InvalidOperationException>(act);
    }
}
