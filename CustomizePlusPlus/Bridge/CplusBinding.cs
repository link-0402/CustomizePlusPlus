using System.Reflection;

namespace CustomizePlusPlus.Bridge;

/// <summary> One bound <see cref="CplusMember"/>: the resolved reflection objects and the delegates compiled for it. </summary>
internal sealed class CplusBoundMember
{
    /// <summary> The entry's type (Type entries) or the member's declaring type as named in the table. </summary>
    public Type? Type { get; init; }

    public MemberInfo? Member { get; init; }

    /// <summary> Fields and properties: instance (ignored for statics) -> boxed value. </summary>
    public Func<object?, object?>? Getter { get; init; }

    /// <summary> Writable fields and properties: (instance, value). </summary>
    public Action<object?, object?>? Setter { get; init; }

    /// <summary> Methods: (instance, arguments) -> boxed result, null for void. </summary>
    public Func<object?, object?[], object?>? Invoker { get; init; }

    /// <summary> Constructors: arguments -> new object. </summary>
    public Func<object?[], object?>? Constructor { get; init; }
}

/// <summary>
/// The bound member table: every <see cref="CplusMembers"/> entry resolved against the loaded Customize+, as object-typed delegates.
/// Values cross as Customize+'s own objects (boxed for structs); never cast them to Customize++ types, they are different types.
/// Arguments are unboxed to the parameter type, so pass exactly that type (a boxed ushort for UInt16); enum parameters also take
/// any integer. Built only by <see cref="CplusBinder"/>, or by tests with hand-made members.
/// </summary>
internal sealed class CplusBinding
{
    private readonly IReadOnlyDictionary<string, CplusBoundMember> _members;

    internal CplusBinding(IReadOnlyDictionary<string, CplusBoundMember> members)
        => _members = members;

    public CplusBoundMember this[CplusMember member]
        => _members.TryGetValue(member.Key, out var bound)
            ? bound
            : throw new KeyNotFoundException($"{member.Key} is not part of this binding.");

    public Type TypeOf(CplusMember member)
        => this[member].Type ?? throw new InvalidOperationException($"{member.Key} has no resolved type.");

    public MemberInfo MemberOf(CplusMember member)
        => this[member].Member ?? throw new InvalidOperationException($"{member.Key} has no resolved member.");

    public object? Get(CplusMember member, object? instance)
        => (this[member].Getter ?? throw new InvalidOperationException($"{member.Key} cannot be read."))(instance);

    public void Set(CplusMember member, object? instance, object? value)
        => (this[member].Setter ?? throw new InvalidOperationException($"{member.Key} cannot be written."))(instance, value);

    /// <summary> Call a bound method. Pass a single null argument as <c>new object?[] { null }</c>, a bare null is the array. </summary>
    public object? Call(CplusMember member, object? instance, params object?[] arguments)
    {
        var invoker = this[member].Invoker ?? throw new InvalidOperationException($"{member.Key} cannot be called.");
        CheckCount(member, arguments);
        return invoker(instance, arguments);
    }

    public object New(CplusMember member, params object?[] arguments)
    {
        var constructor = this[member].Constructor ?? throw new InvalidOperationException($"{member.Key} is not a constructor.");
        CheckCount(member, arguments);
        return constructor(arguments)!;
    }

    private static void CheckCount(CplusMember member, object?[] arguments)
    {
        if (arguments.Length != member.ParameterTypes.Count)
            throw new ArgumentException($"{member.Key} takes {member.ParameterTypes.Count} arguments, got {arguments.Length}.");
    }
}
