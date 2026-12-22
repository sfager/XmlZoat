using System.Collections.Generic;
using System.Xml.Linq;
using XmlZoat.Schema.Components;

namespace XmlZoat.Schema.Compilation;

/// <summary><c>xs:alternative</c>: conditional type assignment (XSD 1.1 Part 1 §3.12).</summary>
internal sealed partial class SchemaDocumentChecker
{
    private void ParseAlternatives(ElementDeclaration decl, XElement element, List<XElement> alternatives)
    {
        for (int i = 0; i < alternatives.Count; i++)
        {
            XElement alternative = alternatives[i];
            CheckAttributes(alternative, "id", "test", "type", "xpathDefaultNamespace");
            CheckId(alternative);
            string? test = (string?)alternative.Attribute("test");
            if (test is null && i != alternatives.Count - 1)
            {
                Error(alternative, "src-element.4", "Only the last xs:alternative may omit test.");
            }

            XElement? inline = null;
            bool first = true;
            foreach (XElement child in alternative.Elements())
            {
                if (child.Name == XsNs + "annotation" && first)
                {
                    CheckAnnotation(child);
                }
                else if ((child.Name == XsNs + "simpleType" || child.Name == XsNs + "complexType") && inline is null)
                {
                    inline = child;
                }
                else
                {
                    Error(child, "s4s-elt-invalid-content", "Unexpected " + child.Name.LocalName + " in xs:alternative.");
                }

                first = false;
            }

            string? typeText = (string?)alternative.Attribute("type");
            SimpleTypeDefinition? simple = null;
            ComplexTypeDefinition? complex = null;
            if (typeText is not null && inline is not null)
            {
                Error(alternative, "src-element.3", "An xs:alternative has a type attribute and a type child.");
            }

            bool resolved = true;
            if (typeText is not null)
            {
                Resolution r = Resolve(alternative, typeText, out simple, out complex, allowMissing: false);
                resolved = r == Resolution.Found || r == Resolution.Complex;
            }
            else if (inline is not null)
            {
                if (inline.Name == XsNs + "simpleType")
                {
                    simple = BuildLocalSimpleType(inline);
                }
                else
                {
                    complex = BuildComplexType(inline, isTopLevel: false);
                }

                resolved = simple is not null || complex is not null;
            }
            else
            {
                // Without a type the alternative takes the declared type (XSD 1.1 Part 1 §3.12.2).
                simple = decl.SimpleType;
                complex = decl.ComplexType;
            }

            SchemaXPath? compiled = null;
            if (test is not null)
            {
                string defaultNamespace = XPathDefaultNamespace(alternative);
                compiled = SchemaXPath.Compile(test, alternative, defaultNamespace, declareValue: false, Ctx(alternative).BaseUri, out string? xpathError, out bool gap);
                if (compiled is null)
                {
                    if (gap)
                    {
                        NotSupported("xs:alternative test the XPath engine cannot compile (" + xpathError + ")");
                    }
                    else
                    {
                        Error(alternative, "src-element.4", "The test '" + test + "' is not valid XPath: " + xpathError);
                    }

                    decl.IsSupported = false;
                }
            }

            if (!resolved || (simple is null && complex is null))
            {
                decl.IsSupported = false;
                continue;
            }

            XElement at = alternative;
            SimpleTypeDefinition? declaredSimple = decl.SimpleType;
            ComplexTypeDefinition? declaredComplex = decl.ComplexType;
            SimpleTypeDefinition? altSimple = simple;
            ComplexTypeDefinition? altComplex = complex;
            bool isError = altSimple is not null && ReferenceEquals(altSimple.BuiltIn, XmlZoat.Core.Types.BuiltInTypes.Error);
            _deferred.Add(() =>
            {
                // xs:error is a member of no value space and derives from every type (XSD 1.1 Part 2 §3.16.7.4).
                string? reason = isError ? null : TypeDerivation.Check(declaredSimple, declaredComplex, altSimple, altComplex, null, useTypeBlock: false);
                if (reason is not null)
                {
                    Error(at, "cos-element-consistent.4", "The type of an alternative must derive from the declared type: " + reason);
                }
            });

            var entry = new TypeAlternative(compiled, simple, complex);
            if (test is null)
            {
                decl.DefaultAlternative = entry;
            }
            else
            {
                decl.Alternatives.Add(entry);
            }
        }
    }

    /// <summary>Parses an <c>xs:assert</c> child of a complex type (XSD 1.1 Part 1 §3.13.2); its test sees the element as context.</summary>
    private void ParseTypeAssertion(ComplexTypeDefinition type, XElement assert)
    {
        CheckAttributes(assert, "id", "test", "xpathDefaultNamespace");
        CheckId(assert);
        CheckAnnotationOnly(assert);

        if (CompileAssertionTest(assert, declareValue: true) is { } compiled)
        {
            type.Assertions.Add(compiled);
            Schema.HasAssertions = true;
        }
    }

    /// <summary>
    /// Compiles the <c>test</c> of an <c>xs:assertion</c> facet or <c>xs:assert</c> with <c>$value</c> declared when <paramref name="declareValue"/>
    /// (XSD 1.1 Part 1 §3.13.2). A missing or invalid test is an error; an expression the engine cannot compile is "not implemented".
    /// </summary>
    private SchemaXPath? CompileAssertionTest(XElement assertion, bool declareValue)
    {
        string? test = (string?)assertion.Attribute("test");
        if (test is null)
        {
            Error(assertion, "s4s-att-must-appear", "xs:" + assertion.Name.LocalName + " needs a test.");
            return null;
        }

        SchemaXPath? compiled = SchemaXPath.Compile(test, assertion, XPathDefaultNamespace(assertion), declareValue, Ctx(assertion).BaseUri, out string? xpathError, out bool gap);
        if (compiled is null)
        {
            if (gap)
            {
                NotSupported("xs:" + assertion.Name.LocalName + " test the XPath engine cannot compile (" + xpathError + ")");
            }
            else
            {
                Error(assertion, "cos-assertion", "The test '" + test + "' is not valid XPath: " + xpathError);
            }
        }

        return compiled;
    }

    /// <summary>The default namespace of the unprefixed names of an XPath in <paramref name="holder"/> (<c>xpathDefaultNamespace</c>).</summary>
    private string XPathDefaultNamespace(XElement holder)
    {
        string? setting = ((string?)holder.Attribute("xpathDefaultNamespace") ?? (string?)Ctx(holder).Root.Attribute("xpathDefaultNamespace"))?.Trim();
        return setting switch
        {
            null => string.Empty,
            "##local" => string.Empty,
            "##targetNamespace" => Tns(holder),
            "##defaultNamespace" => holder.GetDefaultNamespace().NamespaceName,
            _ => setting,
        };
    }
}
