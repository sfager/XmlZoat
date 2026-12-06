using System.Collections.Generic;
using XmlZoat.Core.Items;
using XmlZoat.Core.Types;
using XmlZoat.Core.Types.Casting;

namespace XmlZoat.UnitTests;

internal static class TestHelpers
{
    /// <summary>Returns the built-in atomic type <c>xs:{localName}</c>.</summary>
    public static AtomicType Xs(string localName)
    {
        Assert.That(BuiltInTypes.TryGetByLocalName(localName, out SchemaType type), Is.True, "xs:" + localName);
        return (AtomicType)type;
    }

    /// <summary>Casts a string literal to <c>xs:{localName}</c>.</summary>
    public static AtomicValue Value(string lexical, string localName, XsdVersion version = XsdVersion.Xsd11) =>
        AtomicCaster.CastString(lexical, Xs(localName), new CastContext(version, null));
}

/// <summary>A namespace resolver backed by a dictionary.</summary>
internal sealed class DictionaryNamespaceResolver : INamespaceResolver
{
    private readonly Dictionary<string, string> _bindings;

    public DictionaryNamespaceResolver(Dictionary<string, string> bindings) => _bindings = bindings;

    public string? LookupNamespace(string prefix) =>
        _bindings.TryGetValue(prefix, out string? uri) ? uri : prefix.Length == 0 ? string.Empty : null;
}
