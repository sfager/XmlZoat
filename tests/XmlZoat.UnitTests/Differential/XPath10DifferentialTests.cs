using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.XPath;
using XmlZoat.Core.Items;
using XmlZoat.Core.Trees;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Parsing;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Xml.Parsing;

namespace XmlZoat.UnitTests.Differential;

/// <summary>
/// Differential suite for the XPath 1.0 dialect (docs/design.md Section 14, "XPath 1.0"; Section 15, Phase 3).
/// Every expression runs through <c>System.Xml.XPath</c> and through XmlZoat at <see cref="LanguageLevel.XPath10"/>;
/// the results must be identical, or both must fail. The expressions are grouped by the XPath 1.0 section they
/// exercise. Known disagreements are listed in <see cref="KnownDifferences"/> with a reason, and are recorded in
/// docs/compatibility.md. The suite runs on net8.0 and net48 because System.Xml can differ between them.
/// </summary>
[TestFixture]
[Category("Differential")]
public class XPath10DifferentialTests
{
    private const string Source =
        "<?xml version=\"1.0\"?>" +
        "<!-- top comment -->" +
        "<?target data?>" +
        "<lib xmlns:p=\"urn:p\" xml:lang=\"en-GB\">" +
        "<book id=\"b1\" year=\"1999\" p:flag=\"y\"><title>Alpha</title><price>10.50</price><tag>x</tag><tag>y</tag></book>" +
        "<book id=\"b2\" year=\"2005\"><title lang=\"fr\">Beta</title><price>7</price><tag>y</tag></book>" +
        "<book id=\"b3\" year=\"2010\"><title>Gamma</title><price>abc</price></book>" +
        "<p:note>mixed <b>bold</b> text<!-- c --><?pi body?></p:note>" +
        "<empty/>" +
        "<ws>  spaced \t out  </ws>" +
        "</lib>";

    /// <summary>
    /// Expressions on which System.Xml departs from XPath 1.0. XmlZoat follows the specification, so the row asserts the
    /// specified result instead of System.Xml's, with the reason; each is recorded in docs/compatibility.md.
    /// </summary>
    private static readonly Dictionary<string, (string Expected, string Reason)> KnownDifferences = new()
    {
        ["string(100000000000000000000)"] = ("string:100000000000000000000", "§4.2: a number is never written with an exponent; System.Xml gives 1E+20."),
        ["string(0.000001)"] = ("string:0.000001", "§4.2: a number is never written with an exponent; System.Xml gives 1E-06."),
        ["string(number('Infinity'))"] = ("string:NaN", "§4.4: only digits, a decimal point and a minus sign are a Number, so 'Infinity' is NaN; System.Xml parses it as infinity."),
        ["string(-0.0000001)"] = ("string:-0.0000001", "§4.2: a number is never written with an exponent; System.Xml gives -1E-07."),
        ["string(0 * -1)"] = ("string:0", "§4.2: positive and negative zero are both '0'; System.Xml gives -0."),
        ["lang('')"] = ("boolean:false", "§4.3: lang is true only if the context node has an xml:lang; the root node has none, but System.Xml returns true for an empty argument."),
        ["lang(//nothing)"] = ("boolean:false", "§4.3: an empty node-set converts to the empty string, so the same as lang('')."),
        ["string(1 div 3)"] = ("string:0.3333333333333333", "§4.2: the shortest decimal that identifies the double; System.Xml on .NET Framework writes 17 digits (0.33333333333333331)."),
        ["string(-0)"] = ("string:0", "§4.2: positive and negative zero are both '0'; System.Xml gives -0."),
        ["string(round(-0.4))"] = ("string:0", "§4.2: positive and negative zero are both '0'; System.Xml gives -0."),
        ["string(ceiling(-0.5))"] = ("string:0", "§4.2: positive and negative zero are both '0'; System.Xml gives -0."),
        ["string-length('\U0001D11E')"] = ("number:3FF0000000000000", "§4.2: string-length counts characters (code points); System.Xml counts UTF-16 units and gives 2."),
        ["substring('a\U0001D11Eb', 2, 1)"] = ("string:\U0001D11E", "§4.2: substring positions count characters (code points); System.Xml splits the surrogate pair."),
    };

    private static readonly string[] Section2PathsAndAxes =
    {
        "/", "/lib", "/lib/book", "lib/book", "/lib/book[1]", "/lib/book[last()]", "/lib/book[position() > 1]",
        "/lib/book/@id", "/lib/book/@*", "//@id", "//title", "//book//tag", "/lib/*", "/lib/node()", "//text()",
        "//comment()", "//processing-instruction()", "//processing-instruction('pi')", "/descendant::tag",
        "/lib/book[2]/preceding-sibling::book", "/lib/book[2]/following-sibling::book",
        "/lib/book[2]/preceding::*", "/lib/book[2]/following::*", "//tag/ancestor::*", "//tag/ancestor-or-self::*",
        "/lib/book/descendant-or-self::*", "//title/parent::book", "//title/..", "//book/self::book", "//book/.",
        "//book[@id='b2']", "//book[tag]", "//book[tag='y']", "//book[not(tag)]", "//book[price > 8]",
        "//book[@year < 2006][1]", "(//tag)[2]", "//book/tag[1]", "//book[1]/tag[last()]", "//book[2]/title/@lang",
        "/lib/p:note", "/lib/*[local-name()='note']", "//@p:flag", "//namespace::*", "/lib/namespace::p",
        "/lib/@xml:lang", "//b/text()", "/lib/book/title | /lib/book/price", "//price | //title",
        "/lib/book[1]/title/following::tag", "/lib/ws", "id('b2')", "id('b1 b3')/title",
    };

    private static readonly string[] Section3Expressions =
    {
        "1 + 2", "10 div 4", "10 mod 3", "-7 mod 3", "7 mod -3", "5 div 0", "-5 div 0", "0 div 0", "1 - -1", "--1",
        "2 * 3 + 4", "2 + 3 * 4", "(2 + 3) * 4", "1 div 3", "0.1 + 0.2", "1.", "-1", "- -1", "child::*", "/lib/@*", "//p:*", "/lib/book/@*[1]", "/lib/*[2] * 3", "2 * 3 * 4", "*", "/lib/*[1]/..", "//.", "/lib/./book", "1 = 1", "1 != 1", "1 < 2", "2 <= 2", "3 > 4",
        "3 >= 3", "'a' < 'b'", "'a' = 'a'", "'a' != 'b'", "'10' < '9'", "'abc' < 1", "true() = 1", "'1' = 1", "'0' = false()",
        "'' = false()", "1 and 0", "1 or 0", "0 or 0", "not(1) or 1", "//price = 7", "//price = '7'", "//price != 7",
        "//price > 8", "//price < 8", "//tag = //title", "//tag = 'y'", "//tag != 'y'", "//book/@year = 2005", "//nothing = 1",
        "//nothing != 1", "not(//nothing = 1)", "//book = true()", "//nothing = false()", "//price = //price",
        "//book[1]/price + 1", "//price + 1", "//book[3]/price + 1", "//nothing + 1", "-//book[1]/price", "//@year * 2",
        "1 div //book[3]/price", "5 = 5.0", "'5' = 5.0", "number('  12  ') = 12", "1 = 1 = 1", "2 > 1 > 0", "1 < 2 < 3",
        "3 - 2 - 1", "8 div 4 div 2", "1 or 0 and 0", "(1 or 0) and 0", "1 = 1 and 2 = 2", "'a' = 'a' or 1 div 0",
        "//book[position() = 2]/@id", "//book[position() = last()]/@id", "//book[last() - 1]/@id", "(1 | 2)",
        "(//book)[1]", "(//book)[position() < 3]/@id", "//book[1] | //book[2]/title", "count(//book | //book)", "$x",
    };

    private static readonly string[] Section4Functions =
    {
        "last()", "position()", "count(//book)", "count(//nothing)", "count()", "id('b2')/@year", "id('')", "id(//book/@id)",
        "local-name(/lib/p:note)", "local-name()", "local-name(//nothing)", "namespace-uri(/lib/p:note)", "name(/lib/p:note)",
        "name(//@p:flag)", "name(/lib)", "name(//processing-instruction())", "local-name(//@id)", "name(//nothing)",
        "string(1)", "string(1.5)", "string(-1.5)", "string(1 div 3)", "string(0.1 + 0.2)", "string(100000000000000000000)",
        "string(1e0)", "string(0.000001)", "string(-0)", "string(0 div 0)", "string(1 div 0)", "string(-1 div 0)", "string(true())",
        "string(false())", "string(/lib/book[1]/title)", "string(//book)", "string(//nothing)", "string(/lib/ws)", "string(/)",
        "string(/lib/p:note)", "string(//@id)", "string(//comment())", "string(//processing-instruction())",
        "concat('a', 'b')", "concat('a', 'b', 'c', 'd')", "concat('a')", "concat(1, 2)", "concat(//title, '!')",
        "starts-with('abc', 'ab')", "starts-with('abc', '')", "starts-with('abc', 'bc')", "contains('abc', 'bc')",
        "contains('abc', '')", "contains('', 'a')", "substring-before('1999/04/01', '/')", "substring-after('1999/04/01', '/')",
        "substring-before('abc', 'x')", "substring-after('abc', 'x')", "substring-after('abc', '')", "substring('12345', 2, 3)",
        "substring('12345', 2)", "substring('12345', 1.5, 2.6)", "substring('12345', 0)", "substring('12345', 0, 3)",
        "substring('12345', -42, 1 div 0)", "substring('12345', 0 div 0)", "substring('12345', 1, 0 div 0)",
        "substring('12345', -1 div 0, 1 div 0)", "substring('12345', 6)", "substring('12345', 5, 10)", "substring('', 1)",
        "string-length('abc')", "string-length('')", "string-length(//title)", "string-length()", "normalize-space('  a   b  ')",
        "normalize-space('')", "normalize-space(/lib/ws)", "normalize-space()", "translate('bar', 'abc', 'ABC')",
        "translate('--aaa--', 'abc-', 'ABC')", "translate('abc', 'aa', 'xy')", "translate('abc', '', 'x')",
        "boolean(1)", "boolean(0)", "boolean('')", "boolean('a')", "boolean(0 div 0)", "boolean(//book)", "boolean(//nothing)",
        "boolean(/)", "boolean('false')", "not(true())", "not(//nothing)", "true()", "false()", "lang('en')", "lang('EN')",
        "lang('en-GB')", "lang('fr')", "lang('e')", "//title[lang('fr')]", "//title[lang('en')]", "number('12')", "number(' 12 ')",
        "number('1e3')", "number('+1')", "number('1.')", "number('.5')", "number('-.5')", "number('abc')", "number('')", "number(true())",
        "number(false())", "number(//book[1]/price)", "number(//nothing)", "number()", "sum(//price)", "sum(//book/@year)",
        "sum(//nothing)", "sum(//tag)", "floor(2.5)", "floor(-2.5)", "floor(0 div 0)", "ceiling(2.5)", "ceiling(-2.5)", "ceiling(-0.5)",
        "round(2.5)", "round(-2.5)", "round(2.4)", "round(-0.5)", "round(0.49999999999999994)", "round(1 div 0)", "round(0 div 0)",
        "round('x')", "round(//book[1]/price)", "string(round(-0.4))", "string(ceiling(-0.5))", "format-number(1, '0')", "current()",
        "count(1)", "count('a')", "sum(1)", "unknown-function()", "string(1, 2)", "contains('a')", "not()", "boolean()",
        "substring-before('a')", "id()", "lang()", "name(1)", "local-name('a')", "string-length(1)", "string-length(//book)",
        "string-length('\U0001D11E')", "substring('a\U0001D11Eb', 2, 1)", "translate('a\U0001D11Eb', '\U0001D11E', 'x')",
    };

    /// <summary>XPath 1.0 syntax that XPath 2.0 added. Each must be a syntax error under 1.0.</summary>
    private static readonly string[] SyntaxNotInXPath10 =
    {
        "(: comment :) 1", "1 (: c :) + 1", "for $i in 1 return $i", "if (1) then 2 else 3", "some $i in 1 satisfies $i", "every $i in 1 satisfies $i",
        "1 eq 1", "1 ne 1", "1 lt 2", "1 le 2", "1 gt 0", "1 ge 0", "1 to 3", "//book intersect //book", "//book except //book[1]",
        "()", "(1, 2)", "1, 2", "1e3", "1E3", "1.5e2", ".5e1", "'a' instance of xs:string", "1 cast as xs:string", "1 castable as xs:integer",
        "1 treat as xs:integer", "//book is //book", "//book << //tag", "//book >> //tag", "//book/(title)", "//*:book", "//*:*",
        "item()", "//element()", "//element(book)", "//attribute()", "//document-node()", "//schema-element(book)", "//text() union //comment()",
        "'a''b'", "\"a\"\"b\"", "xs:integer(1)", "1 div 2 idiv 1", "1 idiv 2", "+1", "1 + + 1", 
         "$x/title", "//book[", "//book]", "1 +", "* 2", "//", "/ /", "a/", "a//", "@", "::",
        "//book/following::", "child::", "1 2", "'a", "\"a", "1 = ", "1 ! 2", "||", "'a' || 'b'", "1 ! 2",
    };

    /// <summary>One operand of each XPath 1.0 type and the awkward values of each (XPath 1.0 §3.1, §3.4, §4).</summary>
    private static readonly string[] Operands =
    {
        "1", "0", "-1", "0.5", "'1'", "'a'", "''", "' 2 '", "true()", "false()", "0 div 0", "1 div 0", "-1 div 0",
        "//price", "//nothing", "/lib/book[1]/@year", "//title", "//tag", "/lib/ws", "//@id",
    };

    private static readonly string[] BinaryOperators = { "=", "!=", "<", "<=", ">", ">=", "+", "-", "*", "div", "mod", "and", "or", "|" };

    private static readonly string[] Conversions =
    {
        "string({0})", "number({0})", "boolean({0})", "not({0})", "floor({0})", "ceiling({0})", "round({0})", "string-length({0})",
        "normalize-space({0})", "count({0})", "sum({0})", "name({0})", "local-name({0})", "namespace-uri({0})", "lang({0})", "id({0})",
        "-({0})", "concat({0}, {0})", "starts-with({0}, {0})", "contains({0}, '1')", "substring({0}, 2)", "substring('12345', {0})",
        "substring-before({0}, 'a')", "translate({0}, '1', 'x')", "{0}[1]", "{0}[. = 1]", "({0})[last()]",
    };

    private static readonly string[] MorePaths =
    {
        "/lib/book[position() = last()]", "/lib/book[last() - 1]", "//book[@year > 2000][1]", "//book[@year > 2000][last()]",
        "(//book)[2]", "(//book)[last()]/title", "//book[title = 'Beta']/@id", "//book[tag = 'y']", "//book[not(tag)]/@id",
        "//book[count(tag) = 2]", "//book[price > 8 and price < 11]", "//book[price > 8 or @year = 2010]", "//*[@id][2]",
        "//*[self::title or self::price]", "//title/../@id", "//title/parent::*/@year", "//tag/ancestor::book/@id",
        "//tag/ancestor-or-self::*[1]", "//price/preceding-sibling::*", "//price/following-sibling::*", "//price/preceding::title",
        "//title/following::tag", "//book/descendant::text()", "//book/descendant-or-self::node()[self::tag]", "//@*",
        "//@*[. = 'y']", "//*[namespace-uri() = 'urn:p']", "//*[local-name() = 'note']", "//p:note/b/preceding::*",
        "//b/ancestor::*", "//b/following::node()", "//comment()/preceding::node()", "/lib/node()[1]", "/lib/node()[last()]",
        "/lib/text()", "//text()[. = 'y']", "//text()[normalize-space() = '']", "//book[1]/following-sibling::book[1]/@id",
        "//book[2]/preceding-sibling::book[1]/@id", "/lib/book[2]/../book[3]/@id", "//book/title | //book/price | //tag",
        "//tag | //title", "(//tag | //title)[2]", "//book[@id = 'b1' or @id = 'b3']", "//book[@id != 'b1']", "//book[@year = '2005']",
        "//book[@year = 2005.0]", "//book[@year = //book[1]/@year]", "//book[@year > //book[1]/@year]", "//book[title = //tag]",
        "//book[tag = //title]", "//*[. = 'y']", "//*[. = 7]", "//book[price = 7]", "//book[price != 7]", "//book[price < 8]",
        "//book[price]", "//book[title[@lang]]", "//book[title/@lang = 'fr']", "//book[title/@lang]/@id", "//title[@lang = 'fr']/..",
        "/lib/@xml:lang", "//@xml:lang", "//*[@xml:lang]", "namespace::*", "/lib/namespace::*", "/lib/namespace::p", "//namespace::p",
        "/lib/p:*", "/lib/*[namespace-uri() = '']", "//@p:*", "//@p:flag", "//p:note//text()", "/descendant::p:note/b",
        "child::lib/child::book/attribute::id", "/child::lib/descendant::title", "/self::node()", "/lib/self::lib", "/lib/self::book",
        "/lib/book[1]/parent::lib", "/lib/book[1]/ancestor::node()", "//book[1]/ancestor-or-self::node()", ".//title", "./book", "../*",
        "//book/@id[. = 'b2']", "//book[@id = 'b2']/title/text()", "/lib/book[2]/title/@lang", "string(//book[2]/title/@lang)",
        "//book[1]/*[2]", "//book[1]/*[last()]", "//book/*[position() = 1]", "//book/*[1][self::title]", "//*[position() = 2]",
        "//*[last()]", "/lib/*[position() mod 2 = 0]", "//book[position() mod 2 = 1]/@id", "//book[position() = 1 or position() = 3]/@id",
        "//book[position() > 1][1]/@id", "//book[1 = 1]/@id", "//book[0]", "//book[1.5]", "//book[-1]", "//book[1 div 0]", "//book[0 div 0]",
        "//book['x']", "//book['']/@id", "//book[true()]/@id", "//book[false()]", "//book[2 > 1]/@id", "//book[(1)]/@id",
    };

    private static readonly string[] MoreFunctions =
    {
        "string(//book[position() > 1])", "string(/lib/book/@year)", "concat(//title, '-', //price)", "concat('a', //nothing, 'b')",
        "string-length(//book[2])", "normalize-space(//p:note)", "translate(//p:note, ' ', '_')", "substring(//title, 2, 3)",
        "substring('hello', 2)", "substring('hello', -1)", "substring('hello', 1.5)", "substring('hello', 0.5, 1.5)", "substring('hello', 2, -1)",
        "substring('hello', 5, 1)", "substring('hello', 6, 1)", "substring-before('a=b', '=')", "substring-after('a=b=c', '=')",
        "contains('abc', //nothing)", "starts-with(//title, 'A')", "string(number('  -12.50  '))", "string(number('1.2.3'))", "string(number('-'))",
        "string(number('.'))", "string(number('-.5'))", "string(number('5.'))", "string(number('0x10'))", "string(number('Infinity'))",
        "string(number('NaN'))", "string(1 div 3 * 3)", "string(1000000 * 1000000)", "string(0.1 * 3)", "string(1e0)", "string(123456789.123456789)",
        "string(-0.0000001)", "string(5 mod 3)", "string(-5 mod 3)", "string(5 mod -3)", "string(5.5 mod 2)", "string(-5.5 mod 2)", "string(1 div -0)",
        "string(0 * -1)", "round(1.5)", "round(-1.5)", "round(0.5)", "round(-0.5)", "round(2.4999)", "round(1e20)", "floor(-0)", "ceiling(0.1)",
        "ceiling(-0.1)", "floor(1 div 0)", "ceiling(-1 div 0)", "sum(//price) + 1", "sum(//book/@year) div count(//book)", "sum(//title)",
        "count(//book | //book)", "count(//*)", "count(//@*)", "count(//node())", "count(//text())", "count(/descendant-or-self::node())",
        "count(//namespace::*)", "count(/lib/namespace::*)", "count(//book/namespace::*)", "name(/lib/namespace::p)", "local-name(/lib/@xml:lang)",
        "namespace-uri(/lib/@xml:lang)", "name(/lib/@xml:lang)", "name(//@p:flag)", "namespace-uri(//@p:flag)", "namespace-uri(//p:note)",
        "name(//comment())", "name(/)", "local-name(//text())", "name(//book/@id)", "string(//b)", "string(//p:note)", "string(/lib/p:note/comment())",
        "boolean(//text())", "boolean('')", "boolean(' ')", "boolean(-1)", "boolean(0 div 0)", "boolean(-0)", "boolean(//@id)", "boolean(/lib/ws)",
        "lang('en')", "lang('en-gb')", "lang('')", "/lib[lang('en')]", "//book[lang('en')]/@id", "//title[lang('fr')]", "//b[lang('EN')]",
        "id('b1')/title", "id('b1 b2')/@id", "id(//book/@id)/title", "count(id('b1 b2 b3'))", "id('nothing')",
        "true() = 1", "false() = 0", "true() = 'a'", "true() != false()", "1 = true()", "'' = false()", "'0' = false()", "//nothing = false()",
        "//nothing = true()", "//book = true()", "//book = 'x'", "//nothing = ''", "//nothing != ''", "//price = 7", "//price = '7'", "//price != 7",
        "//price > 10", "//price < 8", "//price >= 10.5", "//price <= 7", "//price > //price", "//price < //price", "//title = //title",
        "//title != //title", "//title = //tag", "//@year = 2005", "//@year > 2005", "//@year < 2000", "//@year != //@year", "//@id = 'b2'",
        "1 < 2 < 3", "3 > 2 > 1", "1 = 1 = 1", "2 = 2 = 1", "1 + 2 * 3 - 4 div 2 mod 3", "-1 - -1", "2 * -3", "- - 2", "1 - 1 - 1", "8 div 2 div 2",
        "7 mod 4 mod 2", "1 or 0 and 0", "(1 or 0) and 0", "0 and 1 or 1", "not(1 and 0)", "1 = 1 and 2 = 2", "1 < 2 and 2 < 3 or 0",
        "'a' = 'a' and 'b' != 'c'", "//book and //nothing", "//book or //nothing", "//nothing and //book", "not(//nothing or //book)",
    };

    private static IEnumerable<TestCaseData> Cases(string group, string[] expressions)
    {
        int n = 0;
        foreach (string expression in expressions)
        {
            n++;
            yield return new TestCaseData(group + "-" + n.ToString("D3", CultureInfo.InvariantCulture), expression).SetArgDisplayNames(group + " " + expression);
        }
    }

    private static IEnumerable<TestCaseData> PathCases() => Cases("s2", Section2PathsAndAxes);

    private static IEnumerable<TestCaseData> ExpressionCases() => Cases("s3", Section3Expressions);

    private static IEnumerable<TestCaseData> FunctionCases() => Cases("s4", Section4Functions);

    private static IEnumerable<TestCaseData> SyntaxCases() => Cases("syn", SyntaxNotInXPath10);

    private static IEnumerable<TestCaseData> MorePathCases() => Cases("s2b", MorePaths);

    private static IEnumerable<TestCaseData> MoreFunctionCases() => Cases("s4b", MoreFunctions);

    private static IEnumerable<TestCaseData> OperatorCases()
    {
        int n = 0;
        foreach (string op in BinaryOperators)
        {
            foreach (string left in Operands)
            {
                foreach (string right in Operands)
                {
                    n++;
                    string expression = "(" + left + ") " + op + " (" + right + ")";
                    yield return new TestCaseData("op-" + n.ToString("D4", CultureInfo.InvariantCulture), expression).SetArgDisplayNames("op " + expression);
                }
            }
        }
    }

    private static IEnumerable<TestCaseData> ConversionCases()
    {
        int n = 0;
        foreach (string template in Conversions)
        {
            foreach (string operand in Operands)
            {
                n++;
                string expression = template.Replace("{0}", operand);
                yield return new TestCaseData("conv-" + n.ToString("D4", CultureInfo.InvariantCulture), expression).SetArgDisplayNames("conv " + expression);
            }
        }
    }

    [TestCaseSource(nameof(MorePathCases))]
    public void LocationPaths_More(string id, string expression) => AssertAgrees(id, expression);

    [TestCaseSource(nameof(MoreFunctionCases))]
    public void CoreFunctions_More(string id, string expression) => AssertAgrees(id, expression);

    [TestCaseSource(nameof(OperatorCases))]
    public void Operators_EveryOperandPair(string id, string expression) => AssertAgrees(id, expression);

    [TestCaseSource(nameof(ConversionCases))]
    public void Conversions_EveryOperand(string id, string expression) => AssertAgrees(id, expression);

    [TestCaseSource(nameof(PathCases))]
    public void LocationPaths(string id, string expression) => AssertAgrees(id, expression);

    [TestCaseSource(nameof(ExpressionCases))]
    public void Expressions(string id, string expression) => AssertAgrees(id, expression);

    [TestCaseSource(nameof(FunctionCases))]
    public void CoreFunctions(string id, string expression) => AssertAgrees(id, expression);

    [TestCaseSource(nameof(SyntaxCases))]
    public void SyntaxAddedInXPath20_IsRejected(string id, string expression)
    {
        Outcome reference = Reference(expression);
        Outcome actual = XmlZoatResult(expression);
        // System.Xml is not the oracle for every row (it accepts a few things that are not XPath 1.0), so the
        // assertion is on the specification: none of these are XPath 1.0 expressions.
        Assert.That(actual.IsError, Is.True, "XPath 1.0 must reject '" + expression + "' but XmlZoat returned " + actual + " (System.Xml: " + reference + ")");
    }

    private static void AssertAgrees(string id, string expression)
    {
        Outcome actual = XmlZoatResult(expression);
        if (KnownDifferences.TryGetValue(expression, out (string Expected, string Reason) known))
        {
            Assert.That(actual.ToString(), Is.EqualTo(known.Expected), "'" + expression + "' (System.Xml differs: " + known.Reason + ")");
            return;
        }

        Outcome reference = Reference(expression);

        Assert.That(actual.ToString(), Is.EqualTo(reference.ToString()), "'" + expression + "'");
    }

    private static Outcome Reference(string expression)
    {
        try
        {
            using var reader = XmlReader.Create(new StringReader(Source), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
            var navigator = new XPathDocument(reader).CreateNavigator();
            var manager = new XmlNamespaceManager(navigator.NameTable);
            manager.AddNamespace("p", "urn:p");
            XPathExpression compiled = navigator.Compile(expression);
            compiled.SetContext(manager);
            return Describe(navigator.Evaluate(compiled));
        }
        catch (Exception e) when (e is XPathException || e is ArgumentException || e is InvalidOperationException || e is NotSupportedException || e is XmlException)
        {
            return Outcome.Error;
        }
    }

    private static Outcome XmlZoatResult(string expression)
    {
        try
        {
            var context = new StaticContext { Level = LanguageLevel.XPath10 };
            context.DeclareNamespace("p", "urn:p");
            CompiledExpression compiled = XPathCompiler.Compile(expression, context);
            DynamicContext dynamic = compiled.CreateDynamicContext();
            TinyTree tree = XmlReaderParser.Load("<?xml version=\"1.0\"?>" + Source.Substring(Source.IndexOf("<!--", StringComparison.Ordinal)), null);
            dynamic.SetFocus(NodeItem.Root(tree), 1, 1);
            return Describe(compiled.Evaluate(dynamic));
        }
        catch (XmlZoatException)
        {
            return Outcome.Error;
        }
    }

    private static Outcome Describe(object? result) => result switch
    {
        double d => Outcome.Of("number", NumberKey(d)),
        string s => Outcome.Of("string", s),
        bool b => Outcome.Of("boolean", b ? "true" : "false"),
        XPathNodeIterator nodes => DescribeNodes(nodes),
        _ => Outcome.Of("other", Convert.ToString(result, CultureInfo.InvariantCulture) ?? string.Empty),
    };

    private static Outcome DescribeNodes(XPathNodeIterator nodes)
    {
        var entries = new List<string>();
        foreach (XPathNavigator node in nodes)
        {
            entries.Add(NodeLetter(node.NodeType) + "{" + node.NamespaceURI + "}" + node.LocalName + "=" + node.Value + ";");
        }

        return JoinNodes(entries);
    }

    private static Outcome Describe(Item[] items)
    {
        if (items.Length == 1 && items[0] is DoubleValue d)
        {
            return Outcome.Of("number", NumberKey(d.Value));
        }

        if (items.Length == 1 && items[0] is StringValue s)
        {
            return Outcome.Of("string", s.GetStringValue());
        }

        if (items.Length == 1 && items[0] is BooleanValue b)
        {
            return Outcome.Of("boolean", b.Value ? "true" : "false");
        }

        var entries = new List<string>();
        foreach (Item item in items)
        {
            if (item is not NodeItem node)
            {
                return Outcome.Of("other", string.Join("|", Array.ConvertAll(items, i => i.GetStringValue())));
            }

            entries.Add(NodeLetter(node.NodeKind) + "{" + node.NamespaceUri + "}" + node.LocalName + "=" + node.GetStringValue() + ";");
        }

        return JoinNodes(entries);
    }

    /// <summary>
    /// Joins node descriptions. The order of the namespace nodes of one element is implementation-dependent
    /// (XPath 1.0 §5), so each run of consecutive namespace nodes is sorted before comparing.
    /// </summary>
    private static Outcome JoinNodes(List<string> entries)
    {
        int i = 0;
        while (i < entries.Count)
        {
            if (entries[i][0] != 'N')
            {
                i++;
                continue;
            }

            int j = i;
            while (j < entries.Count && entries[j][0] == 'N')
            {
                j++;
            }

            entries.Sort(i, j - i, StringComparer.Ordinal);
            i = j;
        }

        return Outcome.Of("nodes", string.Concat(entries));
    }

    /// <summary>A bit pattern, so that NaN, -0 and the last digit of a double are all compared.</summary>
    private static string NumberKey(double d) =>
        double.IsNaN(d) ? "NaN" : BitConverter.DoubleToInt64Bits(d).ToString("X16", CultureInfo.InvariantCulture);

    private static char NodeLetter(XPathNodeType type) => type switch
    {
        XPathNodeType.Root => 'D',
        XPathNodeType.Element => 'E',
        XPathNodeType.Attribute => 'A',
        XPathNodeType.Text or XPathNodeType.Whitespace or XPathNodeType.SignificantWhitespace => 'T',
        XPathNodeType.Comment => 'C',
        XPathNodeType.ProcessingInstruction => 'P',
        XPathNodeType.Namespace => 'N',
        _ => '?',
    };

    private static char NodeLetter(XmlZoat.Core.Trees.NodeKind kind) => kind switch
    {
        XmlZoat.Core.Trees.NodeKind.Document => 'D',
        XmlZoat.Core.Trees.NodeKind.Element => 'E',
        XmlZoat.Core.Trees.NodeKind.Attribute => 'A',
        XmlZoat.Core.Trees.NodeKind.Text => 'T',
        XmlZoat.Core.Trees.NodeKind.Comment => 'C',
        XmlZoat.Core.Trees.NodeKind.ProcessingInstruction => 'P',
        XmlZoat.Core.Trees.NodeKind.Namespace => 'N',
        _ => '?',
    };

    private readonly struct Outcome
    {
        public static readonly Outcome Error = new("error", string.Empty);

        private readonly string _kind;
        private readonly string _value;

        private Outcome(string kind, string value)
        {
            _kind = kind;
            _value = value;
        }

        public bool IsError => _kind == "error";

        public static Outcome Of(string kind, string value) => new(kind, value);

        public override string ToString() => _kind + ":" + _value;
    }
}
