using System;

namespace XmlZoat;

/// <summary>
/// An expanded QName: a namespace URI and a local name, plus an optional prefix that is kept for
/// display but ignored by equality (XDM 1.0 §3.3.3; F&amp;O 1.0 §11.1.1 <c>op:QName-equal</c>).
/// </summary>
public sealed class XdmQName : IEquatable<XdmQName>
{
    /// <summary>Creates a QName with no prefix.</summary>
    /// <param name="namespaceUri">The namespace URI; empty for no namespace.</param>
    /// <param name="localName">The local name; must not be empty.</param>
    public XdmQName(string namespaceUri, string localName)
        : this(string.Empty, namespaceUri, localName)
    {
    }

    /// <summary>Creates a QName with a prefix.</summary>
    /// <param name="prefix">The prefix; empty for none.</param>
    /// <param name="namespaceUri">The namespace URI; empty for no namespace.</param>
    /// <param name="localName">The local name; must not be empty.</param>
    public XdmQName(string prefix, string namespaceUri, string localName)
    {
        if (prefix is null)
        {
            throw new ArgumentNullException(nameof(prefix));
        }

        if (namespaceUri is null)
        {
            throw new ArgumentNullException(nameof(namespaceUri));
        }

        if (string.IsNullOrEmpty(localName))
        {
            throw new ArgumentException("A QName must have a local name.", nameof(localName));
        }

        if (prefix.Length > 0 && namespaceUri.Length == 0)
        {
            throw new ArgumentException("A prefixed QName must have a namespace URI.", nameof(prefix));
        }

        Prefix = prefix;
        NamespaceUri = namespaceUri;
        LocalName = localName;
    }

    /// <summary>The prefix, or an empty string.</summary>
    public string Prefix { get; }

    /// <summary>The namespace URI, or an empty string for no namespace.</summary>
    public string NamespaceUri { get; }

    /// <summary>The local part of the name.</summary>
    public string LocalName { get; }

    /// <summary>The name in Clark notation, <c>{uri}local</c>, or just the local name when there is no namespace.</summary>
    public string ClarkName => NamespaceUri.Length == 0 ? LocalName : "{" + NamespaceUri + "}" + LocalName;

    /// <summary>Compares namespace URI and local name; the prefix is ignored.</summary>
    public bool Equals(XdmQName? other) =>
        other is not null &&
        string.Equals(LocalName, other.LocalName, StringComparison.Ordinal) &&
        string.Equals(NamespaceUri, other.NamespaceUri, StringComparison.Ordinal);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as XdmQName);

    /// <inheritdoc />
    public override int GetHashCode() =>
        unchecked((StringComparer.Ordinal.GetHashCode(NamespaceUri) * 31) + StringComparer.Ordinal.GetHashCode(LocalName));

    /// <summary>Returns the lexical form, <c>prefix:local</c> or <c>local</c>.</summary>
    public override string ToString() => Prefix.Length == 0 ? LocalName : Prefix + ":" + LocalName;
}
