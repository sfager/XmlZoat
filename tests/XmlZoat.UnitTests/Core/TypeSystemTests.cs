using XmlZoat.Core.Names;
using XmlZoat.Core.Types;
using static XmlZoat.UnitTests.TestHelpers;

namespace XmlZoat.UnitTests.Core;

[TestFixture]
public class TypeSystemTests
{
    [Test]
    public void BuiltInTypes_HaveTheirFixedCodes()
    {
        for (int code = 0; code < TypeCodes.BuiltInCount; code++)
        {
            Assert.That(BuiltInTypes.Get(code).Code, Is.EqualTo(code));
        }
    }

    [TestCase("byte", "short")]
    [TestCase("byte", "integer")]
    [TestCase("byte", "decimal")]
    [TestCase("ID", "NCName")]
    [TestCase("ID", "string")]
    [TestCase("dayTimeDuration", "duration")]
    [TestCase("dateTimeStamp", "dateTime")]
    [TestCase("string", "anyAtomicType")]
    public void IsSameOrDerivedFrom_AncestorType_IsTrue(string derived, string ancestor)
    {
        Assert.That(Xs(derived).IsSameOrDerivedFrom(Xs(ancestor)), Is.True);
    }

    [TestCase("integer", "byte")]
    [TestCase("unsignedByte", "short")]
    [TestCase("yearMonthDuration", "dayTimeDuration")]
    public void IsSameOrDerivedFrom_UnrelatedType_IsFalse(string type, string other)
    {
        Assert.That(Xs(type).IsSameOrDerivedFrom(Xs(other)), Is.False);
    }

    [TestCase("unsignedShort", "decimal", "integer")]
    [TestCase("token", "string", "string")]
    [TestCase("yearMonthDuration", "duration", "yearMonthDuration")]
    [TestCase("untypedAtomic", "untypedAtomic", "untypedAtomic")]
    [TestCase("dateTimeStamp", "dateTime", "dateTime")]
    public void PrimitiveAndCastPrimitive_FollowF_O_17_1(string type, string primitive, string castPrimitive)
    {
        AtomicType t = Xs(type);

        Assert.Multiple(() =>
        {
            Assert.That(t.PrimitiveType, Is.SameAs(Xs(primitive)));
            Assert.That(t.CastPrimitive, Is.SameAs(Xs(castPrimitive)));
        });
    }

    [Test]
    public void Registry_FindsBuiltInTypesByName()
    {
        var registry = new TypeRegistry();
        int nameCode = NamePool.Shared.Allocate(NamespaceUris.Xs, "gYearMonth");

        bool found = registry.TryGetByName(nameCode, out SchemaType type);

        Assert.That(found && ReferenceEquals(type, BuiltInTypes.GYearMonth), Is.True);
    }

    [Test]
    public void Registry_Register_AssignsUserCodes()
    {
        // Arrange
        var registry = new TypeRegistry();
        int nameCode = NamePool.Shared.Allocate("urn:test:types", "Percent");

        // Act
        SchemaType registered = registry.Register(code => new AtomicType(
            code, nameCode, BuiltInTypes.Integer, isPrimitive: false, isCastPrimitive: false, WhitespaceFacet.Collapse,
            constraint: BuiltInConstraint.IntegerRange, minInclusive: 0, maxInclusive: 100));

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(registered.Code, Is.EqualTo(TypeCodes.FirstUserCode));
            Assert.That(registry.Get(TypeCodes.FirstUserCode), Is.SameAs(registered));
            Assert.That(registry.TryGetByName(nameCode, out SchemaType byName) && ReferenceEquals(byName, registered), Is.True);
            Assert.That(((AtomicType)registered).CastPrimitive, Is.SameAs(BuiltInTypes.Integer));
        });
    }

    [Test]
    public void Registry_Register_ALaterTypeOfTheSameNameTakesTheNameOver()
    {
        // Arrange
        var registry = new TypeRegistry();
        int nameCode = NamePool.Shared.Allocate("urn:test:types", "Redefined");
        SchemaType original = registry.Register(code => new SimpleSchemaType(code, nameCode, BuiltInTypes.AnySimpleType, TypeVariety.Union));

        // Act
        SchemaType redefinition = registry.Register(code => new SimpleSchemaType(code, nameCode, original, TypeVariety.Union));

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(registry.TryGetByName(nameCode, out SchemaType byName) && ReferenceEquals(byName, redefinition), Is.True);
            Assert.That(registry.Get(original.Code), Is.SameAs(original));
        });
    }

    [Test]
    public void Registry_Register_ABuiltInNameCannotBeTakenOver()
    {
        // Arrange
        var registry = new TypeRegistry();
        int nameCode = NamePool.Shared.Allocate(NamespaceUris.Xs, "integer");

        // Act
        TestDelegate act = () => registry.Register(code => new SimpleSchemaType(code, nameCode, BuiltInTypes.AnySimpleType, TypeVariety.Union));

        // Assert
        Assert.That(act, Throws.InvalidOperationException);
    }

    [TestCase("abc", true)]
    [TestCase("_a-b.c", true)]
    [TestCase("a:b", false)]
    [TestCase("1abc", false)]
    [TestCase("", false)]
    [TestCase("Àbc", true)]
    [TestCase("\U00010000x", true)]
    [TestCase("a×", false)]
    public void XmlChars_IsNCName(string value, bool expected)
    {
        Assert.That(XmlChars.IsNCName(value), Is.EqualTo(expected));
    }

    [TestCase("123", true)]
    [TestCase("-.x", true)]
    [TestCase("a b", false)]
    public void XmlChars_IsNmtoken(string value, bool expected)
    {
        Assert.That(XmlChars.IsNmtoken(value), Is.EqualTo(expected));
    }

    [TestCase("  a \t b\n", "Collapse", "a b")]
    [TestCase("a\tb\r\n", "Replace", "a b  ")]
    [TestCase(" a ", "Preserve", " a ")]
    [TestCase("a b", "Collapse", "a b")]
    public void Whitespace_Normalize(string input, string facet, string expected)
    {
        Assert.That(Whitespace.Normalize(input, (WhitespaceFacet)System.Enum.Parse(typeof(WhitespaceFacet), facet)), Is.EqualTo(expected));
    }
}
