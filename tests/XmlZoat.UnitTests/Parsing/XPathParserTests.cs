using System;
using XmlZoat.Expressions.Parsing;

namespace XmlZoat.UnitTests.Parsing;

[TestFixture]
public class XPathParserTests
{
    private static string Parse(string source, LanguageLevel level = LanguageLevel.XPath20) =>
        AstDump.Of(XPathParser.Parse(source, new ParserOptions { Level = level }));

    private static void AssertSyntaxError(string source, LanguageLevel level = LanguageLevel.XPath20)
    {
        var ex = Assert.Throws<XmlZoatStaticException>(() => XPathParser.Parse(source, new ParserOptions { Level = level }), "'" + source + "'");

        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo("XPST0003"), "'" + source + "'");
    }

    [TestCase("1", "int(1)")]
    [TestCase("1.5", "dec(1.5)")]
    [TestCase(".5", "dec(0.5)")]
    [TestCase("1.", "dec(1)")]
    [TestCase("1e3", "dbl(1000)")]
    [TestCase("1.5E-2", "dbl(0.015)")]
    [TestCase("'a''b'", "str(a'b)")]
    [TestCase("\"say \"\"hi\"\"\"", "str(say \"hi\")")]
    [TestCase("''", "str()")]
    [TestCase("$x", "$x")]
    [TestCase("$p:x", "$p:x")]
    [TestCase("$ x", "$x")]
    [TestCase(".", ".")]
    [TestCase("()", "(seq)")]
    [TestCase("(1)", "int(1)")]
    [TestCase("1, 2, 3", "(seq int(1) int(2) int(3))")]
    [TestCase("f(1, 'a')", "(call f int(1) str(a))")]
    [TestCase("fn:f()", "(call fn:f)")]
    [TestCase("f(1, (2, 3))", "(call f int(1) (seq int(2) int(3)))")]
    public void Primary(string source, string expected) => Assert.That(Parse(source), Is.EqualTo(expected));

    [TestCase("1 + 2 * 3", "(+ int(1) (* int(2) int(3)))")]
    [TestCase("1 - 2 - 3", "(- (- int(1) int(2)) int(3))")]
    [TestCase("(1 + 2) * 3", "(* (+ int(1) int(2)) int(3))")]
    [TestCase("a or b and c", "(or child::a (and child::b child::c))")]
    [TestCase("a and b and c", "(and (and child::a child::b) child::c)")]
    [TestCase("a = b", "(= child::a child::b)")]
    [TestCase("a != b", "(!= child::a child::b)")]
    [TestCase("a < b", "(< child::a child::b)")]
    [TestCase("a <= b", "(<= child::a child::b)")]
    [TestCase("a > b", "(> child::a child::b)")]
    [TestCase("a >= b", "(>= child::a child::b)")]
    [TestCase("a eq b", "(eq child::a child::b)")]
    [TestCase("a ne b", "(ne child::a child::b)")]
    [TestCase("a lt b", "(lt child::a child::b)")]
    [TestCase("a le b", "(le child::a child::b)")]
    [TestCase("a gt b", "(gt child::a child::b)")]
    [TestCase("a ge b", "(ge child::a child::b)")]
    [TestCase("a is b", "(is child::a child::b)")]
    [TestCase("a << b", "(<< child::a child::b)")]
    [TestCase("a >> b", "(>> child::a child::b)")]
    [TestCase("1 to 3", "(to int(1) int(3))")]
    [TestCase("1 + 1 to 3", "(to (+ int(1) int(1)) int(3))")]
    [TestCase("a div b idiv c mod d", "(mod (idiv (div child::a child::b) child::c) child::d)")]
    [TestCase("a * b", "(* child::a child::b)")]
    [TestCase("a | b union c", "(union (union child::a child::b) child::c)")]
    [TestCase("a intersect b except c", "(except (intersect child::a child::b) child::c)")]
    [TestCase("a union b intersect c", "(union child::a (intersect child::b child::c))")]
    [TestCase("1 = 2 or 3 = 4", "(or (= int(1) int(2)) (= int(3) int(4)))")]
    [TestCase("a-b", "child::a-b")]
    [TestCase("a - b", "(- child::a child::b)")]
    [TestCase("-1", "(neg int(1))")]
    [TestCase("+1", "(pos int(1))")]
    [TestCase("--1", "(pos int(1))")]
    [TestCase("- - -1", "(neg int(1))")]
    [TestCase("1 - -1", "(- int(1) (neg int(1)))")]
    public void Operators(string source, string expected) => Assert.That(Parse(source), Is.EqualTo(expected));

    [TestCase("$x instance of xs:integer", "(instance-of $x xs:integer)")]
    [TestCase("$x instance of xs:integer?", "(instance-of $x xs:integer?)")]
    [TestCase("$x instance of item()*", "(instance-of $x item()*)")]
    [TestCase("$x instance of node()+", "(instance-of $x node()+)")]
    [TestCase("$x instance of empty-sequence()", "(instance-of $x empty-sequence())")]
    [TestCase("$x instance of element(a, t?)", "(instance-of $x element(a,t?))")]
    [TestCase("$x instance of document-node(element(a))?", "(instance-of $x document-node(element(a))?)")]
    [TestCase("$x treat as item()*", "(treat-as $x item()*)")]
    [TestCase("$x castable as xs:integer?", "(castable-as $x xs:integer?)")]
    [TestCase("$x cast as xs:string", "(cast-as $x xs:string)")]
    [TestCase("-$a cast as xs:integer", "(cast-as (neg $a) xs:integer)")]
    [TestCase("1 + 2 instance of xs:integer", "(+ int(1) (instance-of int(2) xs:integer))")]
    [TestCase("$a cast as xs:integer + 1", "(+ (cast-as $a xs:integer) int(1))")]
    public void TypeOperators(string source, string expected) => Assert.That(Parse(source), Is.EqualTo(expected));

    [TestCase("a", "child::a")]
    [TestCase("a/b", "(/ child::a child::b)")]
    [TestCase("a/b/c", "(/ (/ child::a child::b) child::c)")]
    [TestCase("/", "/")]
    [TestCase("/a", "(/ / child::a)")]
    [TestCase("//a", "(/ (/ / descendant-or-self::node()) child::a)")]
    [TestCase("a//b", "(/ (/ child::a descendant-or-self::node()) child::b)")]
    [TestCase("/a/b", "(/ (/ / child::a) child::b)")]
    [TestCase("@x", "attribute::x")]
    [TestCase("a/@x", "(/ child::a attribute::x)")]
    [TestCase("..", "parent::node()")]
    [TestCase("../a", "(/ parent::node() child::a)")]
    [TestCase("./a", "(/ . child::a)")]
    [TestCase("a/.", "(/ child::a .)")]
    [TestCase("*", "child::*")]
    [TestCase("a:*", "child::a:*")]
    [TestCase("*:b", "child::*:b")]
    [TestCase("a:b", "child::a:b")]
    [TestCase("@*", "attribute::*")]
    [TestCase("@a:*", "attribute::a:*")]
    [TestCase("child::a", "child::a")]
    [TestCase("descendant::a", "descendant::a")]
    [TestCase("attribute::a", "attribute::a")]
    [TestCase("self::a", "self::a")]
    [TestCase("descendant-or-self::node()", "descendant-or-self::node()")]
    [TestCase("following-sibling::a", "following-sibling::a")]
    [TestCase("following::a", "following::a")]
    [TestCase("parent::a", "parent::a")]
    [TestCase("ancestor::*", "ancestor::*")]
    [TestCase("preceding-sibling::a", "preceding-sibling::a")]
    [TestCase("preceding::a", "preceding::a")]
    [TestCase("ancestor-or-self::a", "ancestor-or-self::a")]
    [TestCase("namespace::p", "namespace::p")]
    [TestCase("child :: a", "child::a")]
    [TestCase("a[1]", "child::a[int(1)]")]
    [TestCase("a[1][2]", "child::a[int(1)][int(2)]")]
    [TestCase("a[b = 'x']/c", "(/ child::a[(= child::b str(x))] child::c)")]
    [TestCase("a[1, 2]", "child::a[(seq int(1) int(2))]")]
    [TestCase("(a, b)[1]", "(filter (seq child::a child::b) [int(1)])")]
    [TestCase("$x[1]", "(filter $x [int(1)])")]
    [TestCase("f()[1]", "(filter (call f) [int(1)])")]
    [TestCase("'s'[1]", "(filter str(s) [int(1)])")]
    [TestCase("a/(b | c)", "(/ child::a (union child::b child::c))")]
    [TestCase("/(a)", "(/ / child::a)")]
    [TestCase("a/f(.)", "(/ child::a (call f .))")]
    [TestCase("a/$x", "(/ child::a $x)")]
    [TestCase("..[1]", "parent::node()[int(1)]")]
    public void Paths(string source, string expected) => Assert.That(Parse(source), Is.EqualTo(expected));

    [TestCase("text()", "child::text()")]
    [TestCase("node()", "child::node()")]
    [TestCase("comment()", "child::comment()")]
    [TestCase("processing-instruction()", "child::processing-instruction()")]
    [TestCase("processing-instruction(x)", "child::processing-instruction(x)")]
    [TestCase("processing-instruction('x')", "child::processing-instruction(x)")]
    [TestCase("processing-instruction(' x ')", "child::processing-instruction(x)")]
    [TestCase("element()", "child::element()")]
    [TestCase("element(*)", "child::element()")]
    [TestCase("element(a)", "child::element(a)")]
    [TestCase("element(p:a)", "child::element(p:a)")]
    [TestCase("element(*, t)", "child::element(*,t)")]
    [TestCase("element(a, xs:integer?)", "child::element(a,xs:integer?)")]
    [TestCase("attribute()", "attribute::attribute()")]
    [TestCase("attribute(a)", "attribute::attribute(a)")]
    [TestCase("attribute(a, t)", "attribute::attribute(a,t)")]
    [TestCase("schema-element(a)", "child::schema-element(a)")]
    [TestCase("schema-attribute(a)", "attribute::schema-attribute(a)")]
    [TestCase("document-node()", "child::document-node()")]
    [TestCase("document-node(element(a))", "child::document-node(element(a))")]
    [TestCase("document-node(schema-element(a))", "child::document-node(schema-element(a))")]
    [TestCase("descendant::text()", "descendant::text()")]
    [TestCase("attribute::element()", "attribute::element()")]
    [TestCase("a/text()", "(/ child::a child::text())")]
    public void KindTests(string source, string expected) => Assert.That(Parse(source), Is.EqualTo(expected));

    [TestCase("for", "child::for")]
    [TestCase("if", "child::if")]
    [TestCase("div", "child::div")]
    [TestCase("div div div", "(div child::div child::div)")]
    [TestCase("and and and", "(and child::and child::and)")]
    [TestCase("or or or", "(or child::or child::or)")]
    [TestCase("a/for", "(/ child::a child::for)")]
    [TestCase("some/every", "(/ child::some child::every)")]
    [TestCase("for/a", "(/ child::for child::a)")]
    [TestCase("union | union", "(union child::union child::union)")]
    [TestCase("element", "child::element")]
    [TestCase("to to to", "(to child::to child::to)")]
    [TestCase("count(a)", "(call count child::a)")]
    [TestCase("a/div", "(/ child::a child::div)")]
    [TestCase("a eq eq", "(eq child::a child::eq)")]
    public void KeywordsAreNamesWhereANameIsExpected(string source, string expected) => Assert.That(Parse(source), Is.EqualTo(expected));

    [TestCase("for $x in a return $x", "(for [$x in child::a] return $x)")]
    [TestCase("for $x in a, $y in b return ($x, $y)", "(for [$x in child::a] [$y in child::b] return (seq $x $y))")]
    [TestCase("some $x in a satisfies $x", "(some [$x in child::a] satisfies $x)")]
    [TestCase("every $x in a, $y in b satisfies $x = $y", "(every [$x in child::a] [$y in child::b] satisfies (= $x $y))")]
    [TestCase("if (a) then b else c", "(if child::a then child::b else child::c)")]
    [TestCase("if (a, b) then 1 else 2", "(if (seq child::a child::b) then int(1) else int(2))")]
    [TestCase("if (a) then if (b) then 1 else 2 else 3", "(if child::a then (if child::b then int(1) else int(2)) else int(3))")]
    [TestCase("for $x in 1 to 3 return $x * 2", "(for [$x in (to int(1) int(3))] return (* $x int(2)))")]
    [TestCase("for $x in (for $y in a return $y) return $x", "(for [$x in (for [$y in child::a] return $y)] return $x)")]
    [TestCase("1 + (if (a) then 2 else 3)", "(+ int(1) (if child::a then int(2) else int(3)))")]
    public void ControlFlow(string source, string expected) => Assert.That(Parse(source), Is.EqualTo(expected));

    [TestCase("1 (: comment :) + 2", "(+ int(1) int(2))")]
    [TestCase("1 (: a (: nested :) b :) + 2", "(+ int(1) int(2))")]
    [TestCase("(: leading :) 1", "int(1)")]
    [TestCase("1 (: trailing :)", "int(1)")]
    [TestCase("a (: x :) / (: y :) b", "(/ child::a child::b)")]
    [TestCase("  \t\r\n 1 \r\n ", "int(1)")]
    [TestCase("f (1)", "(call f int(1))")]
    [TestCase("(: a ( b :) 1", "int(1)")]
    public void WhitespaceAndComments(string source, string expected) => Assert.That(Parse(source), Is.EqualTo(expected));

    [TestCase("")]
    [TestCase("   ")]
    [TestCase("(: only a comment :)")]
    [TestCase("1 +")]
    [TestCase("+")]
    [TestCase("(1")]
    [TestCase("1)")]
    [TestCase("a b")]
    [TestCase("'abc")]
    [TestCase("\"abc")]
    [TestCase("(: unterminated")]
    [TestCase("1 = = 2")]
    [TestCase("a = b = c")]
    [TestCase("a < b < c")]
    [TestCase("1 to 2 to 3")]
    [TestCase("a is b is c")]
    [TestCase("for $x in a")]
    [TestCase("for $x in a return")]
    [TestCase("for x in a return x")]
    [TestCase("some $x in a")]
    [TestCase("if (a) then b")]
    [TestCase("if (a) b else c")]
    [TestCase("if a then b else c")]
    [TestCase("$")]
    [TestCase("$ 1")]
    [TestCase("a[")]
    [TestCase("a[1")]
    [TestCase("a[]")]
    [TestCase("a/")]
    [TestCase("//")]
    [TestCase("a//")]
    [TestCase("a/ /b")]
    [TestCase("1e")]
    [TestCase("1x")]
    [TestCase("1 div")]
    [TestCase("xs:")]
    [TestCase("foo::a")]
    [TestCase("child::")]
    [TestCase("f(")]
    [TestCase("f(1,)")]
    [TestCase("f(,1)")]
    [TestCase("f(1 2)")]
    [TestCase("1 instance of")]
    [TestCase("1 instance xs:integer")]
    [TestCase("1 cast as")]
    [TestCase("1 castable as xs:integer*")]
    [TestCase("1 treat as")]
    [TestCase("element(a, )")]
    [TestCase("element(a, t, u)")]
    [TestCase("element(")]
    [TestCase("document-node(a)")]
    [TestCase("document-node(text())")]
    [TestCase("schema-element()")]
    [TestCase("processing-instruction(1)")]
    [TestCase("@")]
    [TestCase("@@a")]
    [TestCase("...")]
    [TestCase("a ... b")]
    [TestCase("?")]
    [TestCase("#")]
    [TestCase("{")]
    [TestCase("1 2")]
    [TestCase("a ,")]
    [TestCase(", a")]
    public void SyntaxErrors(string source) => AssertSyntaxError(source);

    [TestCase("item()")]
    [TestCase("empty-sequence()")]
    [TestCase("typeswitch(1)")]
    [TestCase("if(1)")]
    [TestCase("a/item()")]
    [TestCase("a/empty-sequence()")]
    [TestCase("a/if(1)")]
    [TestCase("1 instance of foo()")]
    public void ReservedFunctionNames_AreRejected(string source) => AssertSyntaxError(source);

    [TestCase("a || b")]
    [TestCase("a ! b")]
    [TestCase("a!b")]
    [TestCase("a => b")]
    [TestCase("function($x) { $x }")]
    [TestCase("let $x := 1 return $x")]
    [TestCase("map { 'a': 1 }")]
    [TestCase("a ?b")]
    [TestCase("Q{urn:x}a")]
    [TestCase("a -> b")]
    [TestCase("1 otherwise 2")]
    [TestCase("switch (1) case 1 return 2 default return 3")]
    [TestCase("a/(b, c)!d")]
    [TestCase("%a")]
    [TestCase("a [1] ! b")]
    public void Xpath30Syntax_IsRejectedAtLevel20(string source) => AssertSyntaxError(source);

    [TestCase("a/b[1] | c", "(union (/ child::a child::b[int(1)]) child::c)")]
    [TestCase("child::a = 'x'", "(= child::a str(x))")]
    [TestCase("count(a) > 1", "(> (call count child::a) int(1))")]
    [TestCase("-a", "(neg child::a)")]
    [TestCase("a and b or c", "(or (and child::a child::b) child::c)")]
    [TestCase("@a", "attribute::a")]
    [TestCase("..", "parent::node()")]
    [TestCase("text()", "child::text()")]
    [TestCase("node()", "child::node()")]
    [TestCase("processing-instruction('x')", "child::processing-instruction(x)")]
    [TestCase("a:*", "child::a:*")]
    [TestCase("a div b mod c", "(mod (div child::a child::b) child::c)")]
    [TestCase("a | b | c", "(union (union child::a child::b) child::c)")]
    [TestCase("1.5", "dec(1.5)")]
    [TestCase("//a", "(/ (/ / descendant-or-self::node()) child::a)")]
    public void XPath10_AcceptsItsOwnGrammar(string source, string expected) =>
        Assert.That(Parse(source, LanguageLevel.XPath10), Is.EqualTo(expected));

    [TestCase("for $x in a return $x")]
    [TestCase("some $x in a satisfies $x")]
    [TestCase("if (a) then b else c")]
    [TestCase("1, 2")]
    [TestCase("()")]
    [TestCase("a eq b")]
    [TestCase("a is b")]
    [TestCase("a << b")]
    [TestCase("1 to 2")]
    [TestCase("a idiv b")]
    [TestCase("a union b")]
    [TestCase("a intersect b")]
    [TestCase("a except b")]
    [TestCase("1 instance of xs:integer")]
    [TestCase("1 treat as xs:integer")]
    [TestCase("1 castable as xs:integer")]
    [TestCase("1 cast as xs:integer")]
    [TestCase("1e3")]
    [TestCase("*:a")]
    [TestCase("element(a)")]
    [TestCase("schema-element(a)")]
    [TestCase("document-node()")]
    [TestCase("f(1, 2")]
    public void XPath10_RejectsXPath20Constructs(string source) => AssertSyntaxError(source, LanguageLevel.XPath10);

    [Test]
    public void Xslt20Level_UsesTheXPath20Grammar() =>
        Assert.That(Parse("for $x in a return $x", LanguageLevel.Xslt20), Is.EqualTo("(for [$x in child::a] return $x)"));

    [Test]
    public void XQuery10Level_UsesTheXPath20Grammar() =>
        Assert.That(Parse("for $x in a return $x", LanguageLevel.XQuery10), Is.EqualTo("(flwor [for $x in child::a] return $x)"));

    [Test]
    public void XQuery10Level_ParsesFlwor() =>
        Assert.That(Parse("for $x at $i in a let $y := $x where $y order by $y descending return $i", LanguageLevel.XQuery10), Is.EqualTo("(flwor [for $x at $i in child::a] [let $y := $x] [where $y] [order by $y descending] return $i)"));

    [TestCase("namespace::p")]
    [TestCase("a/namespace::*")]
    public void XQuery10Level_HasNoNamespaceAxis(string source) => AssertSyntaxError(source, LanguageLevel.XQuery10);

    [Test]
    public void Error_ReportsLineAndColumn()
    {
        var ex = Assert.Throws<XmlZoatStaticException>(() =>
            XPathParser.Parse("1 +\n  )", new ParserOptions { ModuleUri = "urn:q" }));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.Location!.LineNumber, Is.EqualTo(2));
            Assert.That(ex.Location.ColumnNumber, Is.EqualTo(3));
            Assert.That(ex.Location.ModuleUri, Is.EqualTo("urn:q"));
        });
    }

    [Test]
    public void Error_UnterminatedCommentPointsAtItsStart()
    {
        var ex = Assert.Throws<XmlZoatStaticException>(() => XPathParser.Parse("1 + (: oops"));

        Assert.That(ex!.Location!.ColumnNumber, Is.EqualTo(5));
    }

    [Test]
    public void Nodes_RecordTheirSourcePosition()
    {
        AstNode root = XPathParser.Parse("a +\n  b");

        var plus = (BinaryNode)root;
        Assert.Multiple(() =>
        {
            Assert.That(plus.Line, Is.EqualTo(1));
            Assert.That(plus.Column, Is.EqualTo(1));
            Assert.That(plus.Right.Line, Is.EqualTo(2));
            Assert.That(plus.Right.Column, Is.EqualTo(3));
        });
    }

    [Test]
    public void Nesting_WithinTheLimitParses_BeyondItIsASyntaxError()
    {
        string ok = new string('(', 100) + "1" + new string(')', 100);
        string tooDeep = new string('(', 300) + "1" + new string(')', 300);

        Assert.Multiple(() =>
        {
            Assert.That(Parse(ok), Is.EqualTo("int(1)"));
            Assert.That(() => XPathParser.Parse(tooDeep), Throws.InstanceOf<XmlZoatStaticException>());
        });
    }

    [Test]
    public void DeeplyNestedPredicatesAndCalls_AreAlsoGuarded()
    {
        string predicates = "a" + string.Concat(System.Linq.Enumerable.Repeat("[a", 300)) + string.Concat(System.Linq.Enumerable.Repeat("]", 300));
        string calls = string.Concat(System.Linq.Enumerable.Repeat("f(", 300)) + "1" + new string(')', 300);

        Assert.Multiple(() =>
        {
            Assert.That(() => XPathParser.Parse(predicates), Throws.InstanceOf<XmlZoatStaticException>());
            Assert.That(() => XPathParser.Parse(calls), Throws.InstanceOf<XmlZoatStaticException>());
        });
    }

    [Test]
    public void LongFlatChains_DoNotOverflowTheParser()
    {
        string sum = string.Join(" + ", System.Linq.Enumerable.Repeat("1", 5000));

        AstNode node = XPathParser.Parse(sum);

        Assert.That(node, Is.InstanceOf<BinaryNode>());
    }

    [Test]
    public void IntegerLiteral_BeyondInt64_IsStillAnInteger() =>
        Assert.That(Parse("123456789012345678901234567890"), Is.EqualTo("int(123456789012345678901234567890)"));

    [Test]
    public void NullSource_IsRejected() =>
        Assert.That(() => XPathParser.Parse(null!), Throws.ArgumentNullException);

    [Test]
    public void UnicodeNames_AreAccepted() =>
        Assert.That(Parse("élément/\U00010000x"), Is.EqualTo("(/ child::élément child::\U00010000x)"));
}
