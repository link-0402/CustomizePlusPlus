using System.Linq.Expressions;
using System.Reflection;

namespace CustomizePlusPlus.Bridge;

/// <summary> Result of <see cref="CplusBinder.Bind"/>: the bound set, or every problem found (never a partial binding). </summary>
internal sealed record CplusBindResult(CplusBinding? Binding, IReadOnlyList<string> Problems)
{
    public bool Success
        => Binding != null;
}

/// <summary>
/// Resolves a member table against the loaded Customize+ and compiles each entry once into object-typed delegates
/// (expression trees, so internal and private members work too). Fails closed: one missing or changed member and no binding is
/// returned, only the full problem list. Binding runs no Customize+ code.
/// </summary>
internal static class CplusBinder
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static
      | BindingFlags.DeclaredOnly;

    private static readonly MethodInfo ToEnumMethod = typeof(CplusBinder).GetMethod(nameof(ToEnum), BindingFlags.NonPublic | BindingFlags.Static)!;

    /// <param name="resolveType"> (assembly simple name, type full name) -> the type in Customize+'s load context, or null. </param>
    public static CplusBindResult Bind(IEnumerable<CplusMember> members, Func<string, string, Type?> resolveType)
    {
        var bound    = new Dictionary<string, CplusBoundMember>();
        var problems = new List<string>();
        foreach (var member in members)
        {
            if (bound.ContainsKey(member.Key))
            {
                problems.Add($"{member.Key}: listed twice.");
                continue;
            }

            try
            {
                var result = BindOne(member, resolveType, out var problem);
                if (result != null)
                    bound.Add(member.Key, result);
                else
                    problems.Add($"{member.Key}: {problem}");
            }
            catch (Exception ex)
            {
                problems.Add($"{member.Key}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        return problems.Count == 0 ? new CplusBindResult(new CplusBinding(bound), []) : new CplusBindResult(null, problems);
    }

    /// <summary> The name a table entry uses for a type: full name, '+' for nesting, <c>Name&lt;Args&gt;</c> for generics, '&amp;' for by-ref. </summary>
    public static string FormatType(Type type)
    {
        if (type.IsByRef)
            return FormatType(type.GetElementType()!) + "&";
        if (type.IsArray)
            return FormatType(type.GetElementType()!) + "[]";
        if (type.IsGenericType && !type.IsGenericTypeDefinition)
        {
            var name = type.GetGenericTypeDefinition().FullName!;
            return $"{name[..name.IndexOf('`')]}<{string.Join(",", type.GetGenericArguments().Select(FormatType))}>";
        }

        return type.FullName ?? type.Name;
    }

    private static CplusBoundMember? BindOne(CplusMember member, Func<string, string, Type?> resolveType, out string problem)
    {
        var type = resolveType(member.Assembly, member.TypeName);
        if (type == null)
        {
            problem = $"type {member.TypeName} not found in {member.Assembly}.";
            return null;
        }

        switch (member.Kind)
        {
            case CplusMemberKind.Type:
                problem = string.Empty;
                return new CplusBoundMember { Type = type };
            case CplusMemberKind.Field:       return BindField(member, type, out problem);
            case CplusMemberKind.Property:    return BindProperty(member, type, out problem);
            case CplusMemberKind.Method:      return BindMethod(member, type, out problem);
            case CplusMemberKind.Constructor: return BindConstructor(member, type, out problem);
            default:
                problem = $"unknown kind {member.Kind}.";
                return null;
        }
    }

    private static CplusBoundMember? BindField(CplusMember member, Type type, out string problem)
    {
        var field = Hierarchy(type).SelectMany(t => t.GetFields(All)).FirstOrDefault(f => f.Name == member.Name);
        if (field == null)
        {
            problem = $"field {member.Name} not found.";
            return null;
        }

        if (!CheckShape(member, field.IsStatic, FormatType(field.FieldType), out problem))
            return null;

        if (member.Writable && (field.IsInitOnly || field.IsLiteral || type.IsValueType))
        {
            problem = "field is not writable.";
            return null;
        }

        return new CplusBoundMember
        {
            Type   = type,
            Member = field,
            Getter = CompileGetter(type, field, field.IsStatic),
            Setter = member.Writable ? CompileSetter(type, field, field.IsStatic) : null,
        };
    }

    private static CplusBoundMember? BindProperty(CplusMember member, Type type, out string problem)
    {
        var property = Hierarchy(type).SelectMany(t => t.GetProperties(All))
            .FirstOrDefault(p => p.Name == member.Name && p.GetIndexParameters().Length == 0);
        if (property?.GetMethod == null)
        {
            problem = property == null ? $"property {member.Name} not found." : $"property {member.Name} has no getter.";
            return null;
        }

        if (!CheckShape(member, property.GetMethod.IsStatic, FormatType(property.PropertyType), out problem))
            return null;

        if (member.Writable && (property.SetMethod == null || type.IsValueType))
        {
            problem = "property is not writable.";
            return null;
        }

        return new CplusBoundMember
        {
            Type   = type,
            Member = property,
            Getter = CompileGetter(type, property, property.GetMethod.IsStatic),
            Setter = member.Writable ? CompileSetter(type, property, property.GetMethod.IsStatic) : null,
        };
    }

    private static CplusBoundMember? BindMethod(CplusMember member, Type type, out string problem)
    {
        var candidates = Hierarchy(type).SelectMany(t => t.GetMethods(All)).Where(m => m.Name == member.Name && !m.IsGenericMethodDefinition)
            .ToList();
        var method = candidates.FirstOrDefault(m => SameParameters(m, member));
        if (method == null)
        {
            problem = candidates.Count == 0
                ? $"method {member.Name} not found."
                : $"no overload ({string.Join(", ", member.ParameterTypes)}); found {string.Join("; ", candidates.Select(Signature))}.";
            return null;
        }

        if (!CheckShape(member, method.IsStatic, FormatType(method.ReturnType), out problem))
            return null;

        if (method.GetParameters().Any(p => p.ParameterType.IsByRef))
        {
            problem = "by-ref parameters are not supported.";
            return null;
        }

        return new CplusBoundMember { Type = type, Member = method, Invoker = CompileInvoker(type, method) };
    }

    private static CplusBoundMember? BindConstructor(CplusMember member, Type type, out string problem)
    {
        var constructor = type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .FirstOrDefault(c => SameParameters(c, member));
        if (constructor == null || type.IsAbstract)
        {
            problem = $"no constructor ({string.Join(", ", member.ParameterTypes)}).";
            return null;
        }

        if (constructor.GetParameters().Any(p => p.ParameterType.IsByRef))
        {
            problem = "by-ref parameters are not supported.";
            return null;
        }

        problem = string.Empty;
        var arguments = Expression.Parameter(typeof(object?[]), "arguments");
        var create = Expression.New(constructor, Arguments(constructor, arguments));
        return new CplusBoundMember
        {
            Type        = type,
            Member      = constructor,
            Constructor = Expression.Lambda<Func<object?[], object?>>(Expression.Convert(create, typeof(object)), arguments).Compile(),
        };
    }

    private static bool CheckShape(CplusMember member, bool isStatic, string valueType, out string problem)
    {
        if (isStatic != member.IsStatic)
        {
            problem = isStatic ? "is static, expected instance." : "is instance, expected static.";
            return false;
        }

        if (member.ValueType != null && member.ValueType != valueType)
        {
            problem = $"type is {valueType}, expected {member.ValueType}.";
            return false;
        }

        problem = string.Empty;
        return true;
    }

    private static bool SameParameters(MethodBase method, CplusMember member)
    {
        var parameters = method.GetParameters();
        if (parameters.Length != member.ParameterTypes.Count)
            return false;

        for (var i = 0; i < parameters.Length; ++i)
        {
            if (FormatType(parameters[i].ParameterType) != member.ParameterTypes[i])
                return false;
        }

        return true;
    }

    private static string Signature(MethodInfo method)
        => $"{FormatType(method.ReturnType)} {method.Name}({string.Join(", ", method.GetParameters().Select(p => FormatType(p.ParameterType)))})";

    //base classes for classes, the interface and the interfaces it extends for interfaces
    private static IEnumerable<Type> Hierarchy(Type type)
    {
        if (type.IsInterface)
        {
            yield return type;
            foreach (var parent in type.GetInterfaces())
                yield return parent;

            yield break;
        }

        for (var current = type; current != null; current = current.BaseType)
            yield return current;
    }

    private static Func<object?, object?> CompileGetter(Type type, MemberInfo member, bool isStatic)
    {
        var instance = Expression.Parameter(typeof(object), "instance");
        var access   = Expression.MakeMemberAccess(isStatic ? null : Expression.Convert(instance, type), member);
        return Expression.Lambda<Func<object?, object?>>(Expression.Convert(access, typeof(object)), instance).Compile();
    }

    private static Action<object?, object?> CompileSetter(Type type, MemberInfo member, bool isStatic)
    {
        var instance  = Expression.Parameter(typeof(object), "instance");
        var value     = Expression.Parameter(typeof(object), "value");
        var access    = Expression.MakeMemberAccess(isStatic ? null : Expression.Convert(instance, type), member);
        var valueType = member is FieldInfo field ? field.FieldType : ((PropertyInfo)member).PropertyType;
        var assign    = Expression.Assign(access, Argument(value, valueType));
        return Expression.Lambda<Action<object?, object?>>(assign, instance, value).Compile();
    }

    private static Func<object?, object?[], object?> CompileInvoker(Type type, MethodInfo method)
    {
        var instance  = Expression.Parameter(typeof(object), "instance");
        var arguments = Expression.Parameter(typeof(object?[]), "arguments");
        var call      = Expression.Call(method.IsStatic ? null : Expression.Convert(instance, type), method, Arguments(method, arguments));
        Expression body = method.ReturnType == typeof(void)
            ? Expression.Block(call, Expression.Constant(null, typeof(object)))
            : Expression.Convert(call, typeof(object));
        return Expression.Lambda<Func<object?, object?[], object?>>(body, instance, arguments).Compile();
    }

    private static IEnumerable<Expression> Arguments(MethodBase method, ParameterExpression arguments)
        => method.GetParameters().Select((p, i) => Argument(Expression.ArrayIndex(arguments, Expression.Constant(i)), p.ParameterType));

    //object -> parameter type: unbox or cast, enums through ToEnum so plain integers work too
    private static Expression Argument(Expression value, Type type)
        => type.IsEnum
            ? Expression.Convert(Expression.Call(ToEnumMethod, Expression.Constant(type), value), type)
            : Expression.Convert(value, type);

    private static object ToEnum(Type type, object? value)
        => value == null || value.GetType() == type ? value! : Enum.ToObject(type, value);
}
