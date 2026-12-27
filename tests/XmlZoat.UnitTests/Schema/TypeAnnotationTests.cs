using System;
using System.Xml.Linq;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Trees;
using XmlZoat.Core.Types;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>A validated document is a tree whose nodes carry the types of their schema, and the registry that resolves them (design.md Sections 5 and 7).</summary>
[TestFixture]
public class TypeAnnotationTests
{
    private const string Schema = @"<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:t' xmlns:t='urn:t' elementFormDefault='qualified'>
  <xs:simpleType name='Percent'><xs:restriction base='xs:integer'><xs:minInclusive value='0'/><xs:maxInclusive value='100'/></xs:restriction></xs:simpleType>
  <xs:simpleType name='Percents'><xs:list itemType='t:Percent'/></xs:simpleType>
  <xs:simpleType name='NumberOrWord'><xs:union memberTypes='xs:integer xs:token'/></xs:simpleType>
  <xs:complexType name='Order'><xs:sequence><xs:element name='qty' type='t:Percent'/><xs:element name='when' type='xs:date' minOccurs='0'/></xs:sequence><xs:attribute name='id' type='xs:ID'/><xs:attribute name='count' type='xs:int'/></xs:complexType>
  <xs:complexType name='Rush'><xs:complexContent><xs:extension base='t:Order'><xs:attribute name='level' type='t:Percent'/></xs:extension></xs:complexContent></xs:complexType>
  <xs:element name='order' type='t:Order'/>
  <xs:element name='rush' type='t:Rush'/>
  <xs:element name='percents' type='t:Percents'/>
  <xs:element name='choice' type='t:NumberOrWord'/>
  <xs:element name='maybe' type='xs:string' nillable='true'/>
  <xs:element name='open'><xs:complexType><xs:sequence><xs:any processContents='skip' minOccurs='0'/></xs:sequence><xs:anyAttribute processContents='skip'/></xs:complexType></xs:element>
</xs:schema>";

    private static AnnotatedValidation Validate(string instance, XsdVersion version = XsdVersion.Xsd11)
    {
        var schema = SchemaChecker.Check(XDocument.Parse(Schema, LoadOptions.SetLineInfo), version).Schema;
        Assert.That(schema, Is.Not.Null);
        return InstanceValidator.ValidateAnnotated(schema!, XDocument.Parse(instance), version);
    }

    private static int ElementIndex(TinyTree tree, string local)
    {
        for (int i = 0; i < tree.Count; i++)
        {
            if (tree.Kind(i) == NodeKind.Element && NamePool.Shared.GetLocalName(tree.NameCode(i)) == local)
            {
                return i;
            }
        }

        throw new InvalidOperationException("No element " + local + ".");
    }

    private static int AttributeCode(TinyTree tree, string local)
    {
        for (int a = 0; a < tree.AttributeCount; a++)
        {
            if (NamePool.Shared.GetLocalName(tree.AttName[a]) == local)
            {
                return tree.AttType[a];
            }
        }

        throw new InvalidOperationException("No attribute " + local + ".");
    }

    private static SchemaType TypeOf(TinyTree tree, string element) => tree.Types!.Get(tree.TypeCode(ElementIndex(tree, element)));

    [Test]
    public void ADerivedAtomicType_IsRegisteredWithItsBaseChain()
    {
        // Arrange
        AnnotatedValidation validation = Validate("<order xmlns='urn:t'><qty>40</qty></order>");

        // Act
        TinyTree tree = validation.Document!.Tree;
        SchemaType qty = TypeOf(tree, "qty");

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(validation.Result.Outcome, Is.EqualTo(ValidationOutcome.Valid));
            Assert.That(qty.DisplayName, Is.EqualTo("{urn:t}Percent"));
            Assert.That(qty.Code, Is.GreaterThanOrEqualTo(TypeCodes.FirstUserCode));
            Assert.That(qty.IsSameOrDerivedFrom(BuiltInTypes.Integer), Is.True);
            Assert.That(((AtomicType)qty).PrimitiveType, Is.SameAs(BuiltInTypes.Decimal));
            Assert.That(((AtomicType)qty).CastPrimitive, Is.SameAs(BuiltInTypes.Integer));
        });
    }

    [Test]
    public void ABuiltInType_KeepsItsFixedCode()
    {
        // Arrange
        AnnotatedValidation validation = Validate("<order xmlns='urn:t' count='3'><qty>1</qty><when>2024-05-01</when></order>");

        // Act
        TinyTree tree = validation.Document!.Tree;

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(tree.TypeCode(ElementIndex(tree, "when")), Is.EqualTo(TypeCodes.Date));
            Assert.That(AttributeCode(tree, "count"), Is.EqualTo(TypeCodes.Int));
        });
    }

    [Test]
    public void AnElementOfAComplexType_CarriesTheComplexType_AndItsBase()
    {
        // Arrange
        AnnotatedValidation validation = Validate("<rush xmlns='urn:t' level='5'><qty>2</qty></rush>");

        // Act
        TinyTree tree = validation.Document!.Tree;
        SchemaType rush = TypeOf(tree, "rush");

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(rush, Is.TypeOf<ComplexSchemaType>());
            Assert.That(rush.DisplayName, Is.EqualTo("{urn:t}Rush"));
            Assert.That(rush.BaseType!.DisplayName, Is.EqualTo("{urn:t}Order"));
            Assert.That(rush.BaseType!.BaseType, Is.SameAs(BuiltInTypes.AnyType));
            Assert.That(tree.Types!.Get(AttributeCode(tree, "level")).DisplayName, Is.EqualTo("{urn:t}Percent"));
        });
    }

    [Test]
    public void AnIdAttribute_CarriesTheIdTypeCode()
    {
        // Arrange
        AnnotatedValidation validation = Validate("<order xmlns='urn:t' id='a1'><qty>1</qty></order>");

        // Act
        int code = AttributeCode(validation.Document!.Tree, "id");

        // Assert
        Assert.That(code, Is.EqualTo(TypeCodes.ID));
    }

    [Test]
    public void AListType_KeepsItsItemType()
    {
        // Arrange
        AnnotatedValidation validation = Validate("<percents xmlns='urn:t'>1 2 3</percents>");

        // Act
        SchemaType list = TypeOf(validation.Document!.Tree, "percents");

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(list, Is.TypeOf<ListSchemaType>());
            Assert.That(list.Variety, Is.EqualTo(TypeVariety.List));
            Assert.That(((ListSchemaType)list).ItemType.DisplayName, Is.EqualTo("{urn:t}Percent"));
        });
    }

    [Test]
    public void AUnionType_IsRegisteredAsAUnion()
    {
        // Arrange
        AnnotatedValidation validation = Validate("<choice xmlns='urn:t'>seven</choice>");

        // Act
        SchemaType union = TypeOf(validation.Document!.Tree, "choice");

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(union.Variety, Is.EqualTo(TypeVariety.Union));
            Assert.That(union.DisplayName, Is.EqualTo("{urn:t}NumberOrWord"));
        });
    }

    [Test]
    public void ANilledElement_IsNilled_AndANormalOneIsNot()
    {
        // Arrange
        AnnotatedValidation nilled = Validate("<maybe xmlns='urn:t' xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance' xsi:nil='true'/>");
        AnnotatedValidation plain = Validate("<maybe xmlns='urn:t'>x</maybe>");

        // Act
        TinyTree nilledTree = nilled.Document!.Tree;
        TinyTree plainTree = plain.Document!.Tree;

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(nilledTree.IsNilled(ElementIndex(nilledTree, "maybe")), Is.True);
            Assert.That(plainTree.IsNilled(ElementIndex(plainTree, "maybe")), Is.False);
            Assert.That(nilledTree.TypeCode(ElementIndex(nilledTree, "maybe")), Is.EqualTo(TypeCodes.String));
        });
    }

    [Test]
    public void ASkippedWildcardContent_IsAnnotatedAsNotValidated()
    {
        // Arrange
        AnnotatedValidation validation = Validate("<open xmlns='urn:t' extra='1'><anything><deep/></anything></open>");

        // Act
        TinyTree tree = validation.Document!.Tree;

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(tree.TypeCode(ElementIndex(tree, "anything")), Is.EqualTo(TypeCodes.AnyType));
            Assert.That(tree.TypeCode(ElementIndex(tree, "deep")), Is.EqualTo(TypeCodes.AnyType));
            Assert.That(AttributeCode(tree, "extra"), Is.EqualTo(TypeCodes.UntypedAtomic));
        });
    }

    [Test]
    public void AnInvalidDocument_HasNoTree()
    {
        // Arrange
        string instance = "<order xmlns='urn:t'><qty>500</qty></order>";

        // Act
        AnnotatedValidation validation = Validate(instance);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(validation.Result.Outcome, Is.EqualTo(ValidationOutcome.Invalid));
            Assert.That(validation.Document, Is.Null);
        });
    }

    [Test]
    public void ReplayingAnAnnotatedTree_KeepsTypesAndNilled()
    {
        // Arrange
        AnnotatedValidation validation = Validate("<maybe xmlns='urn:t' xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance' xsi:nil='true'/>");
        var copy = new TreeBuilder();

        // Act
        TreeReplay.Replay(validation.Document!, copy);
        TinyTree tree = copy.Build();

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(tree.Types, Is.SameAs(validation.Document!.Tree.Types));
            Assert.That(tree.IsNilled(ElementIndex(tree, "maybe")), Is.True);
        });
    }

    [Test]
    public void ATreeThatWasNotValidated_HasNoRegistryAndNothingNilled()
    {
        // Arrange
        var builder = new TreeBuilder();
        builder.StartDocument(null);
        builder.StartElement(NamePool.Shared.Allocate(string.Empty, "a"), string.Empty, TypeCodes.Untyped);
        builder.EndElement();
        builder.EndDocument();

        // Act
        TinyTree tree = builder.Build();

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(tree.Types, Is.Null);
            Assert.That(tree.IsNilled(1), Is.False);
        });
    }

    [Test]
    public void Nilled_AfterContentHasStarted_IsRejected()
    {
        // Arrange
        var builder = new TreeBuilder();
        builder.StartDocument(null);
        builder.StartElement(NamePool.Shared.Allocate(string.Empty, "a"), string.Empty, TypeCodes.AnyType);
        builder.Text("x".AsSpan());

        // Act
        TestDelegate act = () => builder.Nilled();

        // Assert
        Assert.That(act, Throws.InvalidOperationException);
    }
}
