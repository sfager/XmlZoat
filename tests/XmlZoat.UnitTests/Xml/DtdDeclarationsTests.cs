using System.Collections.Generic;
using System.Linq;
using XmlZoat.Core.Items;
using XmlZoat.Core.Trees;
using XmlZoat.Xml.Parsing;

namespace XmlZoat.UnitTests.Xml;

/// <summary>The unparsed entities and notations the parser keeps in the tree (XDM 1.0 §6.1.1; XML 1.0 §4.2.2, §4.7).</summary>
[TestFixture]
public class DtdDeclarationsTests
{
    private static DtdInfo? DtdOf(string xml, string? baseUri = null) =>
        ((NodeItem)XdmDocument.Parse(xml, baseUri).Node).Tree.Dtd;

    [Test]
    public void SystemEntity_IsKeptWithAnAbsoluteSystemId()
    {
        DtdInfo? dtd = DtdOf("<!DOCTYPE d [<!NOTATION jpg SYSTEM 'viewer'><!ENTITY pic SYSTEM 'img/a.jpg' NDATA jpg>]><d/>", "file:///dir/doc.xml");

        UnparsedEntityInfo pic = dtd!.UnparsedEntities["pic"];
        Assert.Multiple(() =>
        {
            Assert.That(pic.SystemId, Is.EqualTo("file:///dir/img/a.jpg"));
            Assert.That(pic.DeclaredSystemId, Is.EqualTo("img/a.jpg"));
            Assert.That(pic.PublicId, Is.Null);
            Assert.That(pic.Notation, Is.EqualTo("jpg"));
            Assert.That(dtd.Notations["jpg"].DeclaredSystemId, Is.EqualTo("viewer"));
        });
    }

    [Test]
    public void PublicEntity_KeepsANormalizedPublicId()
    {
        DtdInfo? dtd = DtdOf("<!DOCTYPE d [<!ENTITY pic PUBLIC '-//X   Y//EN' 'a.gif' NDATA gif>]><d/>");

        Assert.That(dtd!.UnparsedEntities["pic"].PublicId, Is.EqualTo("-//X Y//EN"));
    }

    [Test]
    public void ParsedAndParameterEntities_AreNotUnparsedEntities()
    {
        DtdInfo? dtd = DtdOf("<!DOCTYPE d [<!ENTITY a 'text'><!ENTITY b SYSTEM 'b.xml'><!ENTITY % p 'x'>]><d/>");

        Assert.That(dtd, Is.Null);
    }

    [Test]
    public void RepeatedDeclaration_KeepsTheFirst()
    {
        DtdInfo? dtd = DtdOf("<!DOCTYPE d [<!ENTITY e SYSTEM 'one' NDATA n><!ENTITY e SYSTEM 'two' NDATA n>]><d/>");

        Assert.That(dtd!.UnparsedEntities["e"].DeclaredSystemId, Is.EqualTo("one"));
    }

    [Test]
    public void CommentedOutDeclaration_IsIgnored()
    {
        DtdInfo? dtd = DtdOf("<!DOCTYPE d [<!-- <!ENTITY e SYSTEM 'x' NDATA n> --><!ENTITY f SYSTEM 'y' NDATA n>]><d/>");

        Assert.That(dtd!.UnparsedEntities.Keys.ToArray(), Is.EqualTo(new[] { "f" }));
    }

    [Test]
    public void DocumentWithoutADtd_HasNone() =>
        Assert.That(DtdOf("<d/>"), Is.Null);

    [Test]
    public void CopyingTheDocument_KeepsTheDeclarations()
    {
        var node = (NodeItem)XdmDocument.Parse("<!DOCTYPE d [<!ENTITY e SYSTEM 'x' NDATA n>]><d/>").Node;
        var builder = new TreeBuilder();
        TreeReplay.Replay(node, builder);

        Assert.That(builder.Build().Dtd!.UnparsedEntities.ContainsKey("e"), Is.True);
    }
}
