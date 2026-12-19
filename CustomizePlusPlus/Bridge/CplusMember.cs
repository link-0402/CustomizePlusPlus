namespace CustomizePlusPlus.Bridge;

internal enum CplusMemberKind
{
    /// <summary> Only the type itself (a service type, for example). </summary>
    Type,
    Field,
    Property,
    Method,
    Constructor,
}

/// <summary>
/// One type or member of Customize+ (or a library it ships) the bridge uses, matched by name and signature against the loaded
/// Customize+ by <see cref="CplusBinder"/>. Type names are full names with '+' for nested types; generic types are written
/// <c>Namespace.Name&lt;Arg1,Arg2&gt;</c> (see <see cref="CplusBinder.FormatType"/>).
/// </summary>
/// <param name="Assembly"> Simple name of the assembly that declares <paramref name="TypeName"/>, inside Customize+'s load context. </param>
/// <param name="ValueType"> Field or property type, or a method's return type (<c>System.Void</c> for none); null for types and constructors. </param>
/// <param name="Parameters"> Parameter types of a method or constructor, in order. </param>
/// <param name="Writable"> Fields and properties only: also compile a setter, and require one. </param>
internal sealed record CplusMember(
    string Assembly,
    string TypeName,
    CplusMemberKind Kind,
    string Name = "",
    string? ValueType = null,
    IReadOnlyList<string>? Parameters = null,
    bool IsStatic = false,
    bool Writable = false)
{
    /// <summary> Unique, readable id of the entry, used in binding problems and as the key of the bound set. </summary>
    public string Key { get; } = MakeKey(TypeName, Kind, Name, Parameters);

    public IReadOnlyList<string> ParameterTypes
        => Parameters ?? [];

    private static string MakeKey(string typeName, CplusMemberKind kind, string name, IReadOnlyList<string>? parameters)
        => kind switch
        {
            CplusMemberKind.Type        => Short(typeName),
            CplusMemberKind.Method      => $"{Short(typeName)}.{name}({string.Join(",", (parameters ?? []).Select(Short))})",
            CplusMemberKind.Constructor => $"{Short(typeName)}.ctor({string.Join(",", (parameters ?? []).Select(Short))})",
            _                           => $"{Short(typeName)}.{name}",
        };

    //"System.Collections.Generic.Dictionary<System.String,X>" -> "Dictionary", "A.B+C" -> "B+C"
    private static string Short(string typeName)
    {
        var generic = typeName.IndexOf('<');
        if (generic >= 0)
            typeName = typeName[..generic];
        return typeName[(typeName.LastIndexOf('.') + 1)..];
    }
}
