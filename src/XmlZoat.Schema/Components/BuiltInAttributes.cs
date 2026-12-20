using System.Collections.Generic;
using XmlZoat.Core.Types.Casting;

namespace XmlZoat.Schema.Components;

/// <summary>
/// The attribute declarations a processor supplies for the <c>xml</c> and <c>xsi</c> namespaces, so a schema may refer to
/// <c>xml:lang</c> or <c>xsi:nil</c> without importing a document that declares them (XSD 1.1 Part 1 §3.2.7 and §4.3,
/// "Schema Representation Constraint: xsi:" attributes). When a schema does import the XML namespace document, its own
/// declaration is used instead.
/// </summary>
internal static class BuiltInAttributes
{
    private const string XmlNamespace = "http://www.w3.org/XML/1998/namespace";
    private const string XsiNamespace = "http://www.w3.org/2001/XMLSchema-instance";

    private static readonly object Gate = new();
    private static readonly Dictionary<string, AttributeDeclaration> Cache = new(System.StringComparer.Ordinal);

    /// <summary>Finds the built-in declaration of <paramref name="local"/> in <paramref name="ns"/>, if there is one.</summary>
    public static bool TryGet(string ns, string local, out AttributeDeclaration? declaration)
    {
        declaration = null;
        string? typeName = ns == XmlNamespace ? XmlTypeOf(local) : ns == XsiNamespace ? XsiTypeOf(local) : null;        if (typeName is null)
        {
            return false;
        }

        string key = "{" + ns + "}" + local;
        lock (Gate)
        {
            if (!Cache.TryGetValue(key, out declaration))
            {
                if (!BuiltInSimpleTypes.TryGet(typeName, XsdVersion.Xsd11, out SimpleTypeDefinition? type) || type is null)
                {
                    return false;
                }

                Cache[key] = declaration = new AttributeDeclaration(local, ns, type);
            }
        }

        return true;
    }

    private static string? XmlTypeOf(string local) => local switch
    {
        "lang" => "language",
        "space" => "NCName",
        "base" => "anyURI",
        "id" => "ID",
        _ => null,
    };

    private static string? XsiTypeOf(string local) => local switch
    {
        "type" => "QName",
        "nil" => "boolean",
        "noNamespaceSchemaLocation" => "anyURI",
        "schemaLocation" => "anySimpleType",
        _ => null,
    };
}