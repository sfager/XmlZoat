using System;
using System.Collections.Generic;
using System.Xml.Linq;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Trees;
using XmlZoat.Core.Types;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Schema.Compilation;
using XmlZoat.Schema.Validation;

namespace XmlZoat.UnitTests.Schema;

/// <summary>A validated node atomizes to the typed value its schema type gives it (XDM 1.0 §5.15).</summary>
[TestFixture]
public class TypedValueTests
{
    private const string Schema = @"<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='urn:t' xmlns:t='urn:t' elementFormDefault='qualified'>
  <xs:simpleType name='Percent'><xs:restriction base='xs:integer'><xs:minInclusive value='0'/><xs:maxInclusive value='100'/></xs:restriction></xs:simpleType>
  <xs:simpleType name='Percents'><xs:list itemType='t:Percent'/></xs:simpleType>
  <xs:simpleType name='NumberOrWord'><xs:union memberTypes='xs:integer xs:token'/></xs:simpleType>
  <xs:complexType name='Amount'><xs:simpleContent><xs:extension base='t:Percent'><xs:attribute name='unit' type='xs:token'/></xs:extension></xs:simpleContent></xs:complexType>
  <xs:complexType name='Note' mixed='true'><xs:sequence><xs:element name='b' type='xs:string' minOccurs='0'/></xs:sequence></xs:complexType>
  <xs:complexType name='Blank'/>
  <xs:complexType name='Order'><xs:sequence><xs:element name='qty' type='t:Percent'/></xs:sequence><xs:attribute name='level' type='t:Percent'/><xs:attribute name='marks' type='t:Percents'/></xs:complexType>
  <xs:element name='order' type='t:Order'/>
  <xs:element name='percents' type='t:Percents'/>
  <xs:element name='choice' type='t:NumberOrWord'/>
  <xs:element name='amount' type='t:Amount'/>
  <xs:element name='note' type='t:Note'/>
  <xs:element name='blank' type='t:Blank'/>
  <xs:element name='maybe' type='xs:string' nillable='true'/>
  <xs:element name='text' type='xs:anySimpleType'/>
</xs:schema>";

    private static NodeItem Validate(string instance)
    {
        var schema = SchemaChecker.Check(XDocument.Parse(Schema, LoadOptions.SetLineInfo), XsdVersion.Xsd11).Schema;
        AnnotatedValidation validation = InstanceValidator.ValidateAnnotated(schema!, XDocument.Parse(instance), XsdVersion.Xsd11);
        Assert.That(validation.Result.Outcome, Is.EqualTo(ValidationOutcome.Valid), validation.Result.Message);
        return validation.Document!;
    }

    private static NodeItem Element(NodeItem document, string local) => Element(document.Tree, local);

    private static NodeItem Element(TinyTree tree, string local)
    {
        for (int i = 0; i < tree.Count; i++)
        {
            if (tree.Kind(i) == NodeKind.Element && NamePool.Shared.GetLocalName(tree.NameCode(i)) == local)
            {
                return NodeItem.ForTreeNode(tree, i);
            }
        }

        throw new InvalidOperationException("No element " + local + ".");
    }

    private static NodeItem Attribute(NodeItem document, string local)
    {
        TinyTree tree = document.Tree;
        for (int a = 0; a < tree.AttributeCount; a++)
        {
            if (NamePool.Shared.GetLocalName(tree.AttName[a]) == local)
            {
                return NodeItem.ForAttribute(tree, a);
            }
        }

        throw new InvalidOperationException("No attribute " + local + ".");
    }

    private static List<AtomicValue> Atoms(NodeItem node)
    {
        var list = new List<AtomicValue>();
        SequenceIterator it = Sequences.Atomize(SequenceIterator.Of(new Item[] { node }));
        while (it.MoveNext())
        {
            list.Add((AtomicValue)it.Current);
        }

        return list;
    }

    private static string TypeName(AtomicValue value) => value.Type.DisplayName;

    [Test]
    public void AnElementOfADerivedAtomicType_AtomizesToAValueOfThatType()
    {
        // Arrange
        NodeItem tree = Validate("<order xmlns='urn:t'><qty> 40 </qty></order>");

        // Act
        List<AtomicValue> atoms = Atoms(Element(tree, "qty"));

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(atoms, Has.Count.EqualTo(1));
            Assert.That(TypeName(atoms[0]), Is.EqualTo("{urn:t}Percent"));
            Assert.That(atoms[0].Type.IsSameOrDerivedFrom(BuiltInTypes.Integer), Is.True);
            Assert.That(atoms[0].GetStringValue(), Is.EqualTo("40"));
            Assert.That(Sequences.Atomize(Element(tree, "qty")), Is.SameAs(atoms[0]).Or.EqualTo(atoms[0]));
        });
    }

    [Test]
    public void AnAttributeOfADerivedAtomicType_AtomizesToAValueOfThatType()
    {
        // Arrange
        NodeItem tree = Validate("<order xmlns='urn:t' level='7'><qty>1</qty></order>");

        // Act
        List<AtomicValue> atoms = Atoms(Attribute(tree, "level"));

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(atoms, Has.Count.EqualTo(1));
            Assert.That(TypeName(atoms[0]), Is.EqualTo("{urn:t}Percent"));
            Assert.That(atoms[0].GetStringValue(), Is.EqualTo("7"));
        });
    }

    [Test]
    public void AListElement_AtomizesToOneValuePerItem()
    {
        // Arrange
        NodeItem tree = Validate("<percents xmlns='urn:t'>10  20 30</percents>");

        // Act
        List<AtomicValue> atoms = Atoms(Element(tree, "percents"));

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(atoms.ConvertAll(a => a.GetStringValue()), Is.EqualTo(new[] { "10", "20", "30" }));
            Assert.That(atoms.ConvertAll(TypeName), Is.All.EqualTo("{urn:t}Percent"));
        });
    }

    [Test]
    public void AListAttribute_AtomizesToOneValuePerItem()
    {
        // Arrange
        NodeItem tree = Validate("<order xmlns='urn:t' marks='1 2'><qty>1</qty></order>");

        // Act
        List<AtomicValue> atoms = Atoms(Attribute(tree, "marks"));

        // Assert
        Assert.That(atoms.ConvertAll(a => a.GetStringValue()), Is.EqualTo(new[] { "1", "2" }));
    }

    [Test]
    public void AnItemThatAtomizesToSeveralValues_CannotBeUsedWhereOneIsNeeded()
    {
        // Arrange
        NodeItem tree = Validate("<percents xmlns='urn:t'>10 20</percents>");
        NodeItem list = Element(tree, "percents");

        // Act
        XmlZoatException? error = Assert.Catch<XmlZoatException>(() => Sequences.Atomize(list));

        // Assert
        Assert.That(error!.ErrorCode.LocalName, Is.EqualTo("XPTY0004"));
    }

    [TestCase("7", "xs:integer")]
    [TestCase("seven", "xs:token")]
    public void AUnionElement_AtomizesToAValueOfTheMemberTypeThatMatched(string text, string member)
    {
        // Arrange
        NodeItem tree = Validate("<choice xmlns='urn:t'>" + text + "</choice>");

        // Act
        List<AtomicValue> atoms = Atoms(Element(tree, "choice"));

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(atoms, Has.Count.EqualTo(1));
            Assert.That(TypeName(atoms[0]), Is.EqualTo(member));
        });
    }

    [Test]
    public void AnElementWithSimpleContent_AtomizesToTheValueOfItsContentType()
    {
        // Arrange
        NodeItem tree = Validate("<amount xmlns='urn:t' unit='eur'>25</amount>");

        // Act
        List<AtomicValue> atoms = Atoms(Element(tree, "amount"));

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(atoms, Has.Count.EqualTo(1));
            Assert.That(TypeName(atoms[0]), Is.EqualTo("{urn:t}Percent"));
        });
    }

    [Test]
    public void AMixedElement_AtomizesToItsStringValueUntyped()
    {
        // Arrange
        NodeItem tree = Validate("<note xmlns='urn:t'>a <b>b</b> c</note>");

        // Act
        List<AtomicValue> atoms = Atoms(Element(tree, "note"));

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(atoms, Has.Count.EqualTo(1));
            Assert.That(atoms[0].Type, Is.SameAs(BuiltInTypes.UntypedAtomic));
            Assert.That(atoms[0].GetStringValue(), Is.EqualTo("a b c"));
        });
    }

    [Test]
    public void AnElementWithElementOnlyContent_HasNoTypedValue()
    {
        // Arrange
        NodeItem tree = Validate("<order xmlns='urn:t'><qty>1</qty></order>");
        NodeItem order = Element(tree, "order");

        // Act
        XmlZoatException? error = Assert.Catch<XmlZoatException>(() => Atoms(order));

        // Assert
        Assert.That(error!.ErrorCode.LocalName, Is.EqualTo("FOTY0012"));
    }

    [Test]
    public void AnElementWithEmptyContent_AtomizesToNothing()
    {
        // Arrange
        NodeItem tree = Validate("<blank xmlns='urn:t'/>");

        // Act
        List<AtomicValue> atoms = Atoms(Element(tree, "blank"));

        // Assert
        Assert.That(atoms, Is.Empty);
    }

    [Test]
    public void ANilledElement_AtomizesToNothing()
    {
        // Arrange
        NodeItem tree = Validate("<maybe xmlns='urn:t' xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance' xsi:nil='true'/>");

        // Act
        List<AtomicValue> atoms = Atoms(Element(tree, "maybe"));

        // Assert
        Assert.That(atoms, Is.Empty);
    }

    [Test]
    public void AnAnySimpleTypeElement_AtomizesToUntypedText()
    {
        // Arrange
        NodeItem tree = Validate("<text xmlns='urn:t'>free</text>");

        // Act
        List<AtomicValue> atoms = Atoms(Element(tree, "text"));

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(atoms, Has.Count.EqualTo(1));
            Assert.That(atoms[0].Type, Is.SameAs(BuiltInTypes.UntypedAtomic));
        });
    }

    [Test]
    public void ACopyOfAValidatedTree_KeepsTypedValues()
    {
        // Arrange
        NodeItem tree = Validate("<order xmlns='urn:t' marks='1 2'><qty>40</qty></order>");
        var builder = new TreeBuilder(fragment: false, baseUri: null);

        // Act
        TreeReplay.Replay(tree, builder);
        NodeItem copy = NodeItem.Root(builder.Build());

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(TypeName(Atoms(Element(copy, "qty"))[0]), Is.EqualTo("{urn:t}Percent"));
            Assert.That(Atoms(Attribute(copy, "marks")), Has.Count.EqualTo(2));
            Assert.That(Assert.Catch<XmlZoatException>(() => Atoms(Element(copy, "order")))!.ErrorCode.LocalName, Is.EqualTo("FOTY0012"));
        });
    }
}
