using System;
using System.Collections.Generic;
using System.Threading;

namespace XmlZoat.Core.Types;

/// <summary>
/// Maps type codes to schema types (design.md Section 5, "Type system"). Built-in types have the
/// fixed codes in <see cref="TypeCodes"/>; user-defined types are given codes from
/// <see cref="TypeCodes.FirstUserCode"/> when a schema is compiled.
/// </summary>
/// <remarks>
/// Lookups are lock-free. Registration is rare (schema compilation), so the user-type table is
/// copy-on-write.
/// </remarks>
internal sealed class TypeRegistry
{
    private readonly object _registrationLock = new();
    private SchemaType[] _userTypes = Array.Empty<SchemaType>();
    private Dictionary<int, SchemaType> _byNameCode;

    /// <summary>Creates a registry that contains the built-in types.</summary>
    public TypeRegistry()
    {
        _byNameCode = new Dictionary<int, SchemaType>();
        foreach (SchemaType type in BuiltInTypes.All)
        {
            _byNameCode.Add(type.NameCode, type);
        }
    }

    /// <summary>Returns the type with <paramref name="code"/>.</summary>
    public SchemaType Get(int code)
    {
        if ((uint)code < TypeCodes.BuiltInCount)
        {
            return BuiltInTypes.Get(code);
        }

        SchemaType[] user = Volatile.Read(ref _userTypes);
        int index = code - TypeCodes.FirstUserCode;
        if ((uint)index >= (uint)user.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(code), code, "No type is registered with this code.");
        }

        return user[index];
    }

    /// <summary>Looks up a named type by its <see cref="Names.NamePool.Shared"/> name code.</summary>
    public bool TryGetByName(int nameCode, out SchemaType type) =>
        Volatile.Read(ref _byNameCode).TryGetValue(nameCode, out type!);

    /// <summary>
    /// Registers a user-defined type. <paramref name="factory"/> receives the new code and must
    /// return a type with that code.
    /// </summary>
    public SchemaType Register(Func<int, SchemaType> factory)
    {
        lock (_registrationLock)
        {
            int code = TypeCodes.FirstUserCode + _userTypes.Length;
            SchemaType type = factory(code);
            if (type.Code != code)
            {
                throw new InvalidOperationException("The factory must use the code it is given.");
            }

            var byName = _byNameCode;
            if (type.NameCode >= 0)
            {
                // A built-in name cannot be taken over; a user type of the same name is replaced by the later one, which is how a redefinition
                // takes the place of the type it redefines.
                if (byName.TryGetValue(type.NameCode, out SchemaType? existing) && existing.Code < TypeCodes.BuiltInCount)
                {
                    throw new InvalidOperationException("A type named " + type.DisplayName + " is already registered.");
                }

                byName = new Dictionary<int, SchemaType>(byName) { [type.NameCode] = type };
            }

            var grown = new SchemaType[_userTypes.Length + 1];
            Array.Copy(_userTypes, grown, _userTypes.Length);
            grown[grown.Length - 1] = type;
            Volatile.Write(ref _userTypes, grown);
            Volatile.Write(ref _byNameCode, byName);
            return type;
        }
    }
}
