using System.Reflection;
using CustomizePlusPlus.Bridge;
using Xunit;

namespace CustomizePlusPlus.Tests.Bridge;

/// <summary> The binder against small fake types: what binds, what it compiles, and that one bad entry fails the whole table. </summary>
public class CplusBinderTests
{
    private const string Assembly = "Fake";
    private static readonly string Manager = typeof(FakeManager).FullName!;
    private static readonly string Id = typeof(FakeId).FullName!;
    private static readonly string Mode = typeof(FakeMode).FullName!;

    private static readonly CplusMember Items = new(Assembly, Manager, CplusMemberKind.Property, "Items", "System.Collections.Generic.IReadOnlyList<System.String>");
    private static readonly CplusMember Count = new(Assembly, Manager, CplusMemberKind.Property, "Count", "System.Int32");
    private static readonly CplusMember Version = new(Assembly, Manager, CplusMemberKind.Field, "Version", "System.String", IsStatic: true);
    private static readonly CplusMember Current = new(Assembly, Manager, CplusMemberKind.Field, "Current", Mode, Writable: true);
    private static readonly CplusMember Label = new(Assembly, Manager, CplusMemberKind.Method, "Label", "System.String", ["System.String", "System.Int32"]);
    private static readonly CplusMember SetMode = new(Assembly, Manager, CplusMemberKind.Method, "SetMode", "System.Void", [Mode]);
    private static readonly CplusMember Flag = new(Assembly, Manager, CplusMemberKind.Method, "Flag", "System.Boolean", ["System.Nullable<System.Boolean>"]);
    private static readonly CplusMember New = new(Assembly, Id, CplusMemberKind.Constructor, Parameters: ["System.UInt16"]);
    private static readonly CplusMember Value = new(Assembly, Id, CplusMemberKind.Field, "Value", "System.UInt16");

    private static readonly CplusMember[] Good = [Items, Count, Version, Current, Label, SetMode, Flag, New, Value];

    [Fact]
    public void Bind_GoodTable_CompilesWorkingDelegatesForNonPublicMembersToo()
    {
        var result = CplusBinder.Bind(Good, Resolve);

        Assert.True(result.Success, string.Join("\n", result.Problems));
        var binding = result.Binding!;
        var manager = new FakeManager();
        Assert.Equal(new[] { "a", "b" }, (IReadOnlyList<string>)binding.Get(Items, manager)!);
        Assert.Equal(2, binding.Get(Count, manager));
        Assert.Equal("1.0", binding.Get(Version, null));
        Assert.Equal("x3", binding.Call(Label, manager, "x", 3));
        Assert.True((bool)binding.Call(Flag, manager, new object?[] { null })!);

        binding.Call(SetMode, manager, 1); //an integer for an enum parameter
        Assert.Equal(FakeMode.On, manager.Current);
        binding.Call(SetMode, manager, FakeMode.Off);
        Assert.Equal(FakeMode.Off, manager.Current);
        binding.Set(Current, manager, FakeMode.On);
        Assert.Equal(FakeMode.On, manager.Current);

        var id = binding.New(New, (ushort)7);
        Assert.Equal((ushort)7, binding.Get(Value, id));
        Assert.Equal(typeof(FakeManager), binding.TypeOf(Items));
    }

    [Fact]
    public void Bind_BadEntries_FailClosedAndListEveryProblem()
    {
        CplusMember[] bad =
        [
            new(Assembly, Manager, CplusMemberKind.Method, "Vanished", "System.Void"),
            new(Assembly, Manager, CplusMemberKind.Method, "Label", "System.String", ["System.String"]),
            new(Assembly, Manager, CplusMemberKind.Property, "Count", "System.Int64"),
            new(Assembly, Manager, CplusMemberKind.Field, "Version", "System.String"),
            new(Assembly, "Fake.Nowhere", CplusMemberKind.Type),
            new("Missing", Manager, CplusMemberKind.Type),
        ];

        //good entries around them still bind, but no binding comes back
        var result = CplusBinder.Bind([Items, Label, .. bad, New], Resolve);

        Assert.False(result.Success);
        Assert.Null(result.Binding);
        Assert.Equal(6, result.Problems.Count);
        Assert.Contains(result.Problems, p => p.StartsWith("FakeManager.Vanished(): method Vanished not found"));
        Assert.Contains(result.Problems, p => p.StartsWith("FakeManager.Label(String): no overload") && p.Contains("Label(System.String, System.Int32)"));
        Assert.Contains(result.Problems, p => p == "FakeManager.Count: type is System.Int32, expected System.Int64.");
        Assert.Contains(result.Problems, p => p == "FakeManager.Version: is static, expected instance.");
        Assert.Contains(result.Problems, p => p.StartsWith("Nowhere: type Fake.Nowhere not found"));
        Assert.Contains(result.Problems, p => p.Contains("not found in Missing"));
    }

    [Fact]
    public void Bind_ReadOnlyMemberMarkedWritable_Fails()
    {
        var writable = new CplusMember(Assembly, Manager, CplusMemberKind.Field, "Fixed", "System.Int32", Writable: true);

        var result = CplusBinder.Bind([writable], Resolve);

        Assert.Equal(new[] { "FakeManager.Fixed: field is not writable." }, result.Problems);
    }

    [Fact]
    public void Bind_SameEntryTwice_Fails()
    {
        var result = CplusBinder.Bind([Items, Items], Resolve);

        Assert.Equal(new[] { "FakeManager.Items: listed twice." }, result.Problems);
    }

    [Fact]
    public void FormatType_WritesGenericsNestingNullablesAndByRef()
    {
        Assert.Equal("System.Collections.Generic.Dictionary<System.String,System.Int32>", CplusBinder.FormatType(typeof(Dictionary<string, int>)));
        Assert.Equal("System.Nullable<System.Boolean>", CplusBinder.FormatType(typeof(bool?)));
        Assert.Equal("CustomizePlusPlus.Tests.Bridge.CplusBinderTests+Nested", CplusBinder.FormatType(typeof(Nested)));
        Assert.Equal("System.Int32&", CplusBinder.FormatType(typeof(int).MakeByRefType()));
    }

    [Fact]
    public void Members_TableHoldsEveryEntryOnceWithUniqueKeys()
    {
        var declared = typeof(CplusMembers).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.FieldType == typeof(CplusMember))
            .Select(f => (CplusMember)f.GetValue(null)!)
            .ToList();

        Assert.Equal(declared.Count, CplusMembers.All.Count);
        Assert.All(declared, m => Assert.Contains(m, CplusMembers.All));
        Assert.Equal(CplusMembers.All.Count, CplusMembers.All.Select(m => m.Key).Distinct().Count());
    }

    private static Type? Resolve(string assembly, string type)
        => assembly == Assembly ? typeof(CplusBinderTests).Assembly.GetType(type, false) : null;

    private sealed class Nested;
}

internal enum FakeMode
{
    Off,
    On,
}

internal struct FakeId(ushort value)
{
    public ushort Value = value;
}

internal sealed class FakeManager
{
    public static string Version = "1.0";

    public readonly int Fixed = 5;

    public FakeMode Current;

    private readonly List<string> _items = ["a", "b"];

    public IReadOnlyList<string> Items
        => _items;

    internal int Count
        => _items.Count;

    internal void SetMode(FakeMode mode)
        => Current = mode;

    private string Label(string prefix, int number)
        => prefix + number;

    private bool Flag(bool? value)
        => value == null;
}
