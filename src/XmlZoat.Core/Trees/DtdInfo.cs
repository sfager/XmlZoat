using System;
using System.Collections.Generic;

namespace XmlZoat.Core.Trees;

/// <summary>An unparsed entity declared in a document's DTD (XDM 1.0 §6.1.1, "unparsed-entities"; XML 1.0 §4.2.2).</summary>
internal sealed class UnparsedEntityInfo : IEquatable<UnparsedEntityInfo>
{
    public UnparsedEntityInfo(string name, string? systemId, string? publicId, string notation, string? declaredSystemId = null)
    {
        DeclaredSystemId = declaredSystemId ?? systemId;
        Name = name;
        SystemId = systemId;
        PublicId = publicId;
        Notation = notation;
    }

    public string Name { get; }

    /// <summary>The system identifier, resolved against the base URI of the declaring document when that is known.</summary>
    public string? SystemId { get; }

    /// <summary>The system identifier as written in the declaration. Two declarations are the same if this, the public identifier and the notation match, wherever each was declared (XInclude 1.0 §4.5.7).</summary>
    public string? DeclaredSystemId { get; }

    public string? PublicId { get; }

    /// <summary>The name of the notation (<c>NDATA</c>).</summary>
    public string Notation { get; }

    public bool Equals(UnparsedEntityInfo? other) =>
        other is not null && Name == other.Name && DeclaredSystemId == other.DeclaredSystemId && PublicId == other.PublicId && Notation == other.Notation;

    public override bool Equals(object? obj) => Equals(obj as UnparsedEntityInfo);

    public override int GetHashCode() => Name.GetHashCode();
}

/// <summary>A notation declared in a document's DTD (XML 1.0 §4.7).</summary>
internal sealed class NotationInfo : IEquatable<NotationInfo>
{
    public NotationInfo(string name, string? systemId, string? publicId, string? declaredSystemId = null)
    {
        DeclaredSystemId = declaredSystemId ?? systemId;
        Name = name;
        SystemId = systemId;
        PublicId = publicId;
    }

    public string Name { get; }

    public string? SystemId { get; }

    /// <summary>The system identifier as written in the declaration; see <see cref="UnparsedEntityInfo.DeclaredSystemId"/>.</summary>
    public string? DeclaredSystemId { get; }

    public string? PublicId { get; }

    public bool Equals(NotationInfo? other) =>
        other is not null && Name == other.Name && DeclaredSystemId == other.DeclaredSystemId && PublicId == other.PublicId;

    public override bool Equals(object? obj) => Equals(obj as NotationInfo);

    public override int GetHashCode() => Name.GetHashCode();
}

/// <summary>What a document's DTD declares that the data model keeps: unparsed entities and notations. Immutable.</summary>
internal sealed class DtdInfo
{
    public DtdInfo(IReadOnlyDictionary<string, UnparsedEntityInfo> unparsedEntities, IReadOnlyDictionary<string, NotationInfo> notations)
    {
        UnparsedEntities = unparsedEntities;
        Notations = notations;
    }

    public IReadOnlyDictionary<string, UnparsedEntityInfo> UnparsedEntities { get; }

    public IReadOnlyDictionary<string, NotationInfo> Notations { get; }
}
