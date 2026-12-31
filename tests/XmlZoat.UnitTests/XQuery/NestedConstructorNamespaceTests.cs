using System.Collections.Generic;
using NUnit.Framework;
using XmlZoat.XQuery;

namespace XmlZoat.Tests.XQuery;

/// <summary>The namespaces in scope on a direct constructor written inside another (XQuery 1.0 §3.7.1.3, §3.7.4).</summary>
[TestFixture]
public class NestedConstructorNamespaceTests
{
    private const string Prolog = "declare namespace p = 'urn:p'; declare namespace q = 'urn:q'; declare namespace v = 'urn:v'; ";

    private static string Run(string query)
    {
        var options = new XQueryOptions();
        return XQueryExecutable.Compile(Prolog + query, options).CreateEvaluator()
            .SerializeToString(new Dictionary<string, string> { ["omit-xml-declaration"] = "yes" });
    }

    [TestCase("exists(index-of(in-scope-prefixes(<p:a><q:b/></p:a>/*), 'p'))", "false")]
    [TestCase("exists(index-of(in-scope-prefixes(<p:a><q:b><q:c/></q:b></p:a>/*/*), 'p'))", "false")]
    [TestCase("exists(index-of(in-scope-prefixes(<p:a><p:b><q:c/></p:b></p:a>/*/*), 'p'))", "false")]
    [TestCase("exists(index-of(in-scope-prefixes(<p:a><p:b/></p:a>/*), 'p'))", "true")]
    [TestCase("exists(index-of(in-scope-prefixes(<p:a><b p:x='1'/></p:a>/*), 'p'))", "true")]
    [TestCase("exists(index-of(in-scope-prefixes(<p:a><b>{ attribute p:x { 1 } }</b></p:a>/*), 'p'))", "true")]
    [TestCase("exists(index-of(in-scope-prefixes(<a p:x='1'><b/></a>/*), 'p'))", "false")]
    [TestCase("exists(index-of(in-scope-prefixes(<a xmlns:r='urn:r'><b/></a>/*), 'r'))", "true")]
    [TestCase("exists(index-of(in-scope-prefixes(<p:a xmlns:p='urn:p'><q:b/></p:a>/*), 'p'))", "true")]
    [TestCase("exists(index-of(in-scope-prefixes(<p:a>{ <q:b/> }</p:a>/*), 'p'))", "true")]
    [TestCase("exists(index-of(in-scope-prefixes(<p:a>{ <q:b><v:c/></q:b> }</p:a>/*/*), 'p'))", "true")]
    [TestCase("exists(index-of(in-scope-prefixes(<p:a>{ <q:b><v:c/></q:b> }</p:a>/*/*), 'q'))", "false")]
    [TestCase("exists(index-of(in-scope-prefixes(<p:a><q:b/></p:a>/*), 'q'))", "true")]
    [TestCase("exists(index-of(in-scope-prefixes((validate lax { <p:a><q:b/></p:a> })/*), 'p'))", "false")]
    public void ANestedElement_HasOnlyDeclaredAndUsedBindings(string query, string expected)
    {
        // Act
        string result = Run(query);

        // Assert
        Assert.That(result, Is.EqualTo(expected));
    }

    [TestCase("<p:a><q:b/></p:a>", "<p:a xmlns:p=\"urn:p\"><q:b xmlns:q=\"urn:q\"/></p:a>")]
    [TestCase("declare default element namespace 'urn:x'; <a><p:b/></a>", "<a xmlns=\"urn:x\"><p:b xmlns:p=\"urn:p\" xmlns=\"\"/></a>")]
    public void TheSerializedResult_HasNoPrefixUndeclaration(string query, string expected)
    {
        // Act
        string result = Run(query);

        // Assert
        Assert.That(result, Is.EqualTo(expected));
    }
}