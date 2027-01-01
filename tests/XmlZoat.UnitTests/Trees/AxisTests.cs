using System;
using System.Collections.Generic;
using System.Linq;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Trees;
using XmlZoat.Core.Types;

namespace XmlZoat.UnitTests.Trees;

/// <summary>Axis property tests: every axis from every node of random trees, against brute-force definitions.</summary>
[TestFixture]
public class AxisTests
{
    private static int Name(string local) => NamePool.Shared.Allocate(string.Empty, local);

    [TestCase(0)]
    [TestCase(8)]
    [TestCase(9)]
    [TestCase(200)]
    public void Parent_LongSiblingLists_FindsTheParentOfEveryNode(int children)
    {
        // Arrange: a root with many children, each with that many children of its own.
        var b = new TreeBuilder();
        b.StartDocument(null);
        b.StartElement(Name("root"), "", TypeCodes.Untyped);
        var expected = new List<int> { -1, 0 };
        for (int i = 0; i < children; i++)
        {
            int child = expected.Count;
            b.StartElement(Name("child"), "", TypeCodes.Untyped);
            expected.Add(1);
            for (int j = 0; j < children; j++)
            {
                b.StartElement(Name("leaf"), "", TypeCodes.Untyped);
                b.EndElement();
                expected.Add(child);
            }

            b.EndElement();
        }

        b.EndElement();
        b.EndDocument();
        TinyTree tree = b.Build();

        // Act: ask twice, so that the answers are the same before and after the tree indexes itself.
        int[] first = Enumerable.Range(0, tree.Count).Select(tree.Parent).ToArray();
        int[] second = Enumerable.Range(0, tree.Count).Select(tree.Parent).ToArray();

        // Assert
        Assert.That(first, Is.EqualTo(expected));
        Assert.That(second, Is.EqualTo(expected));
    }

    /// <summary>A random tree and its parent array, recorded independently of the builder's links.</summary>
    private sealed class Generated
    {
        public TinyTree Tree = null!;
        public List<int> Parent = new();
    }

    private static Generated Generate(int seed, int maxNodes)
    {
        var rnd = new Random(seed);
        var g = new Generated();
        var b = new TreeBuilder();
        var open = new Stack<int>();
        b.StartDocument(null);
        g.Parent.Add(-1);
        open.Push(0);
        bool lastWasText = false;
        int created = 1;
        while (created < maxNodes)
        {
            int roll = rnd.Next(10);
            if (roll < 4 || open.Count == 1)
            {
                b.StartElement(Name("e" + rnd.Next(3)), "", TypeCodes.Untyped);
                if (rnd.Next(2) == 0)
                {
                    b.Attribute(Name("a"), "", "v", TypeCodes.UntypedAtomic);
                }

                g.Parent.Add(open.Peek());
                open.Push(g.Parent.Count - 1);
                lastWasText = false;
                created++;
            }
            else if (roll < 6 && open.Count > 1)
            {
                b.EndElement();
                open.Pop();
                lastWasText = false;
            }
            else if (roll < 8)
            {
                if (!lastWasText)
                {
                    b.Text("t".AsSpan());
                    g.Parent.Add(open.Peek());
                    created++;
                    lastWasText = true;
                }
            }
            else
            {
                b.Comment("c");
                g.Parent.Add(open.Peek());
                lastWasText = false;
                created++;
            }
        }

        while (open.Count > 1)
        {
            b.EndElement();
            open.Pop();
        }

        b.EndDocument();
        g.Tree = b.Build();
        return g;
    }

    private static List<int> Ancestors(Generated g, int n)
    {
        var list = new List<int>();
        for (int p = g.Parent[n]; p >= 0; p = g.Parent[p])
        {
            list.Add(p);
        }

        return list;
    }

    private static List<int> Run(TinyTree tree, Axis axis, int node)
    {
        var result = new List<int>();
        var e = new AxisEnumerator(tree, axis, node);
        while (e.MoveNext())
        {
            result.Add(e.Current);
        }

        return result;
    }

    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    [TestCase(4)]
    [TestCase(5)]
    [TestCase(6)]
    [TestCase(7)]
    [TestCase(8)]
    public void EveryAxis_MatchesBruteForce(int seed)
    {
        Generated g = Generate(seed, 120);
        TinyTree t = g.Tree;
        int count = t.Count;
        Assert.That(g.Parent, Has.Count.EqualTo(count), "generator and builder disagree on node count");

        for (int n = 0; n < count; n++)
        {
            List<int> ancestors = Ancestors(g, n);
            IEnumerable<int> all = Enumerable.Range(0, count);
            bool IsDescendant(int m) => Ancestors(g, m).Contains(n);

            Assert.Multiple(() =>
            {
                Assert.That(t.Parent(n), Is.EqualTo(g.Parent[n]), "parent of " + n);
                Assert.That(Run(t, Axis.Self, n), Is.EqualTo(new[] { n }));
                Assert.That(Run(t, Axis.Parent, n), Is.EqualTo(g.Parent[n] < 0 ? Array.Empty<int>() : new[] { g.Parent[n] }), "parent axis " + n);
                Assert.That(Run(t, Axis.Child, n), Is.EqualTo(all.Where(m => g.Parent[m] == n)), "child " + n);
                Assert.That(Run(t, Axis.Descendant, n), Is.EqualTo(all.Where(IsDescendant)), "descendant " + n);
                Assert.That(Run(t, Axis.DescendantOrSelf, n), Is.EqualTo(all.Where(m => m == n || IsDescendant(m))), "descendant-or-self " + n);
                Assert.That(Run(t, Axis.Ancestor, n), Is.EqualTo(ancestors), "ancestor " + n);
                Assert.That(Run(t, Axis.AncestorOrSelf, n), Is.EqualTo(new[] { n }.Concat(ancestors)), "ancestor-or-self " + n);
                Assert.That(Run(t, Axis.FollowingSibling, n), Is.EqualTo(all.Where(m => m > n && g.Parent[m] == g.Parent[n] && g.Parent[n] >= 0)), "following-sibling " + n);
                Assert.That(Run(t, Axis.PrecedingSibling, n), Is.EqualTo(all.Where(m => m < n && g.Parent[m] == g.Parent[n] && g.Parent[n] >= 0).Reverse()), "preceding-sibling " + n);
                Assert.That(Run(t, Axis.Following, n), Is.EqualTo(all.Where(m => m > n && !IsDescendant(m))), "following " + n);
                Assert.That(Run(t, Axis.Preceding, n), Is.EqualTo(all.Where(m => m < n && !ancestors.Contains(m)).Reverse()), "preceding " + n);
            });
        }
    }

    [TestCase(11)]
    [TestCase(12)]
    [TestCase(13)]
    public void Axes_PartitionTheTree(int seed)
    {
        // XPath 2.0 §3.2.1.1: ancestor, descendant, following, preceding and self partition the document.
        Generated g = Generate(seed, 200);
        TinyTree t = g.Tree;
        for (int n = 0; n < t.Count; n++)
        {
            var union = new[] { Axis.Ancestor, Axis.Descendant, Axis.Following, Axis.Preceding, Axis.Self }
                .SelectMany(a => Run(t, a, n))
                .OrderBy(x => x)
                .ToList();

            Assert.That(union, Is.EqualTo(Enumerable.Range(0, t.Count)), "node " + n);
        }
    }

    [TestCase(21)]
    [TestCase(22)]
    public void ForwardAxes_AreInDocumentOrder_AndReverseAxesAreReversed(int seed)
    {
        Generated g = Generate(seed, 150);
        TinyTree t = g.Tree;
        for (int n = 0; n < t.Count; n++)
        {
            foreach (Axis forward in new[] { Axis.Child, Axis.Descendant, Axis.FollowingSibling, Axis.Following })
            {
                List<int> r = Run(t, forward, n);
                Assert.That(r, Is.Ordered.Ascending, forward + " " + n);
            }

            foreach (Axis reverse in new[] { Axis.Ancestor, Axis.PrecedingSibling, Axis.Preceding })
            {
                List<int> r = Run(t, reverse, n);
                Assert.That(r, Is.Ordered.Descending, reverse + " " + n);
            }
        }
    }

    [Test]
    public void SubtreeEnd_EqualsLastDescendantPlusOne()
    {
        Generated g = Generate(31, 150);
        for (int n = 0; n < g.Tree.Count; n++)
        {
            List<int> d = Run(g.Tree, Axis.Descendant, n);
            Assert.That(g.Tree.SubtreeEnd(n), Is.EqualTo(d.Count == 0 ? n + 1 : d[d.Count - 1] + 1));
        }
    }

    /// <summary>&lt;r xmlns:p="urn:p"&gt;&lt;a x="1" y="2" xmlns="urn:d" xmlns:q="urn:q"&gt;t&lt;b xmlns:p="urn:p2"/&gt;&lt;/a&gt;&lt;/r&gt;</summary>
    private static TinyTree NamespaceSample()
    {
        var b = new TreeBuilder();
        b.StartElement(Name("r"), "", TypeCodes.Untyped);
        b.Namespace("p", "urn:p");
        b.StartElement(NamePool.Shared.Allocate("urn:d", "a"), "", TypeCodes.Untyped);
        b.Namespace("", "urn:d");
        b.Namespace("q", "urn:q");
        b.Attribute(Name("x"), "", "1", TypeCodes.UntypedAtomic);
        b.Attribute(Name("y"), "", "2", TypeCodes.UntypedAtomic);
        b.Text("t".AsSpan());
        b.StartElement(NamePool.Shared.Allocate("urn:d", "b"), "", TypeCodes.Untyped);
        b.Namespace("p", "urn:p2");
        b.EndElement();
        b.EndElement();
        b.EndElement();
        return b.Build();
    }

    [Test]
    public void NamespaceAxis_ReturnsNearestBindingsPlusXml()
    {
        TinyTree t = NamespaceSample(); // 0 doc, 1 r, 2 a, 3 "t", 4 b
        NodeItem b = NodeItem.ForTreeNode(t, 4);

        var bindings = NodeAxes.Select(b, Axis.Namespace).ToDictionary(n => n.LocalName, n => n.GetStringValue());

        Assert.That(bindings, Is.EquivalentTo(new Dictionary<string, string>
        {
            ["p"] = "urn:p2",
            ["q"] = "urn:q",
            ["xml"] = "http://www.w3.org/XML/1998/namespace",
            [""] = "urn:d",
        }));
    }

    [Test]
    public void NamespaceAxis_DropsUndeclaredDefaultNamespace()
    {
        var b = new TreeBuilder();
        b.StartElement(Name("r"), "", TypeCodes.Untyped);
        b.Namespace("", "urn:d");
        b.StartElement(Name("c"), "", TypeCodes.Untyped);
        b.Namespace("", string.Empty);
        b.EndElement();
        b.EndElement();
        TinyTree t = b.Build();

        var prefixes = NodeAxes.Select(NodeItem.ForTreeNode(t, 2), Axis.Namespace).Select(n => n.LocalName).ToList();

        Assert.That(prefixes, Is.EqualTo(new[] { "xml" }));
    }

    [Test]
    public void AttributeAndNamespaceContext_FollowTheSpecialRules()
    {
        TinyTree t = NamespaceSample();
        NodeItem y = NodeAxes.Select(NodeItem.ForTreeNode(t, 2), Axis.Attribute).Last();

        Assert.Multiple(() =>
        {
            Assert.That(y.LocalName, Is.EqualTo("y"));
            Assert.That(NodeAxes.Select(y, Axis.Parent).Select(n => n.Index), Is.EqualTo(new[] { 2 }));
            Assert.That(NodeAxes.Select(y, Axis.Ancestor).Select(n => n.Index), Is.EqualTo(new[] { 2, 1, 0 }));
            Assert.That(NodeAxes.Select(y, Axis.Following).Select(n => n.Index), Is.EqualTo(new[] { 3, 4 }), "children of the owner follow its attributes");
            Assert.That(NodeAxes.Select(y, Axis.Preceding).Select(n => n.Index), Is.Empty, "the owner's ancestors do not precede");
            Assert.That(NodeAxes.Select(y, Axis.Child), Is.Empty);
            Assert.That(NodeAxes.Select(y, Axis.FollowingSibling), Is.Empty);
            Assert.That(NodeAxes.Select(y, Axis.Attribute), Is.Empty);
            Assert.That(NodeAxes.Select(y, Axis.Self), Is.EqualTo(new[] { y }));
        });
    }

    [Test]
    public void DocumentOrder_PlacesNamespacesThenAttributesBetweenElementAndChildren()
    {
        TinyTree t = NamespaceSample();
        NodeItem a = NodeItem.ForTreeNode(t, 2);
        NodeItem[] expected = new[] { NodeItem.ForTreeNode(t, 1), a }
            .Concat(NodeAxes.Select(a, Axis.Namespace).OrderBy(n => n.Index))
            .Concat(NodeAxes.Select(a, Axis.Attribute))
            .Concat(new[] { NodeItem.ForTreeNode(t, 3), NodeItem.ForTreeNode(t, 4) })
            .ToArray();

        NodeItem[] shuffled = expected.OrderBy(n => n.GetHashCode()).ToArray();
        NodeItem[] sorted = shuffled.OrderBy(n => n, Comparer<NodeItem>.Create(NodeOrder.Compare)).ToArray();

        Assert.That(sorted, Is.EqualTo(expected));
    }

    [Test]
    public void DocumentOrder_AcrossTreesIsStable()
    {
        NodeItem first = NodeItem.Root(NamespaceSample());
        NodeItem second = NodeItem.Root(NamespaceSample());

        Assert.Multiple(() =>
        {
            Assert.That(NodeOrder.Compare(first, second), Is.LessThan(0));
            Assert.That(NodeOrder.Compare(second, first), Is.GreaterThan(0));
            Assert.That(NodeOrder.Compare(first, first), Is.EqualTo(0));
        });
    }

    [Test]
    public void IsAncestor_AgreesWithAncestorAxis()
    {
        Generated g = Generate(41, 80);
        TinyTree t = g.Tree;
        for (int n = 0; n < t.Count; n++)
        {
            HashSet<int> ancestors = Ancestors(g, n).ToHashSet();
            for (int m = 0; m < t.Count; m++)
            {
                Assert.That(NodeOrder.IsAncestor(NodeItem.ForTreeNode(t, m), NodeItem.ForTreeNode(t, n)), Is.EqualTo(ancestors.Contains(m)));
            }
        }
    }
}
