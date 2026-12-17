#nullable enable
using System;
#if NET
using System.Reflection;
#endif

namespace Zero.Reflection;

/// <summary>Include a type for queries that take a Type at runtime.</summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class ReflectAttribute(Type type) : Attribute
{
    public Type Type { get; } = type;
}

public sealed class TypeDescriptor(Type type, string name, Type? baseType, Type[] interfaces)
{
    public Type Type { get; } = type;
    public string Name { get; } = name;
    public Type? BaseType { get; } = baseType;
    public Type[] Interfaces { get; } = interfaces;
}

/// <summary>A public instance property with a public, parameterless getter.</summary>
public sealed class Property(string name, Type propertyType, Func<object, object?> read,
                             Action<object, object?>? write)
{
    public string Name { get; } = name;
    public Type PropertyType { get; } = propertyType;
    public bool CanWrite => write != null;

    public object? GetValue(object instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return read(instance);
    }

    public void SetValue(object instance, object? value)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (write == null) throw new InvalidOperationException("No public setter.");
        write(instance, value);
    }
}

/// <summary>Arguments are positional. Value types cross this boundary boxed.</summary>
public abstract class Callable
{
    readonly Type[] _parameters;
    readonly Func<object?, object?[]?, object?> _call;

    protected Callable(Type[] parameters, Func<object?, object?[]?, object?> call)
    {
        _parameters = parameters;
        _call = call;
    }

    public int ParameterCount => _parameters.Length;
    public Type GetParameterType(int index) => _parameters[index];

    protected object? Call(object? receiver, object?[]? arguments)
    {
        if ((arguments?.Length ?? 0) != ParameterCount)
            throw new ArgumentException("Wrong argument count.");
        return _call(receiver, arguments);
    }
}

public sealed class Method(string name, Type declaringType, Type returnType, bool isStatic,
                           Type[] parameters, Func<object?, object?[]?, object?> call)
    : Callable(parameters, call)
{
    public string Name { get; } = name;
    public Type DeclaringType { get; } = declaringType;
    public Type ReturnType { get; } = returnType;
    public bool IsStatic { get; } = isStatic;

    public object? Invoke(object? instance, params object?[]? arguments)
    {
        if (!IsStatic) ArgumentNullException.ThrowIfNull(instance);
        return Call(instance, arguments);
    }
}

public sealed class Constructor(Type[] parameters, Func<object?, object?[]?, object?> call)
    : Callable(parameters, call)
{
    public object Invoke(params object?[]? arguments) => Call(null, arguments)!;
}

public sealed class UnionCase(string name, int tag, Type[] parameters,
                              Func<object?, object?[]?, object?> call)
    : Callable(parameters, call)
{
    public string Name { get; } = name;
    public int Tag { get; } = tag;
    public object? Create(params object?[]? fields) => Call(null, fields);
}

public static class Reflect
{
#if NET
    public static TypeDescriptor GetTypeInfo<T>() where T : class => GetTypeInfo(typeof(T));
    public static TypeDescriptor GetTypeInfo(Type type) =>
        new(type, type.Name, type.BaseType, type.GetInterfaces());

    public static Property[] GetProperties<T>() where T : class => GetProperties(typeof(T));
    public static Method[] GetMethods<T>() where T : class => GetMethods(typeof(T));
    public static Constructor[] GetConstructors<T>() where T : class => GetConstructors(typeof(T));

    public static Property[] GetProperties(Type type)
    {
        var properties = type.GetProperties(BindingFlags.Public | BindingFlags.Instance);
        var readable = Array.FindAll(properties, p =>
            p.GetMethod is { IsPublic: true } && p.GetIndexParameters().Length == 0);
        return Array.ConvertAll(readable, p =>
        {
            var setter = p.SetMethod;
            bool writable = setter is { IsPublic: true } &&
                Array.IndexOf(setter.ReturnParameter.GetRequiredCustomModifiers(),
                              typeof(System.Runtime.CompilerServices.IsExternalInit)) < 0;
            return new Property(p.Name, p.PropertyType, p.GetValue, writable ? p.SetValue : null);
        });
    }

    static Type[] Parameters(MethodBase method) =>
        Array.ConvertAll(method.GetParameters(), p => p.ParameterType);

    static bool Supported(Type t) =>
        !t.IsPointer && !t.IsFunctionPointer && !t.IsByRef && !t.IsByRefLike;

    static bool Supported(MethodBase m) =>
        !m.ContainsGenericParameters && (m.CallingConvention & CallingConventions.VarArgs) == 0 &&
        !Array.Exists(m.GetParameters(), p => !Supported(p.ParameterType));

    static object? Call(MethodInfo m, object? receiver, object?[]? args) =>
        m.Invoke(receiver, BindingFlags.DoNotWrapExceptions, null, args, null);

    public static Method[] GetMethods(Type type)
    {
        var methods = Array.FindAll(type.GetMethods(), m =>
            m.DeclaringType != typeof(object) && !m.IsSpecialName && Supported(m) &&
            Supported(m.ReturnType) && !(m.IsStatic && m.IsAbstract) &&
            !m.IsDefined(typeof(System.Runtime.InteropServices.UnmanagedCallersOnlyAttribute), false));
        return Array.ConvertAll(methods, m =>
            new Method(m.Name, m.DeclaringType!, m.ReturnType, m.IsStatic, Parameters(m),
                       (receiver, args) => Call(m, receiver, args)));
    }

    public static Constructor[] GetConstructors(Type type)
    {
        if (type.IsAbstract) return [];
        return Array.ConvertAll(Array.FindAll(type.GetConstructors(), Supported), c =>
            new Constructor(Parameters(c), (_, args) =>
                c.Invoke(BindingFlags.DoNotWrapExceptions, null, args, null)));
    }

    public static UnionCase[] GetUnionCases<T>() where T : class
    {
        var cases = new System.Collections.Generic.List<UnionCase>();
        foreach (var m in typeof(T).GetMethods(BindingFlags.Public | BindingFlags.Static))
        foreach (var attr in m.CustomAttributes)
        {
            if (attr.AttributeType.FullName != "Microsoft.FSharp.Core.CompilationMappingAttribute" ||
                attr.ConstructorArguments.Count != 2 || (int)attr.ConstructorArguments[0].Value! != 8)
                continue;
            int tag = (int)attr.ConstructorArguments[1].Value!;
            string name = m.Name[(m.Name.StartsWith("get_", StringComparison.Ordinal) ? 4 : 3)..];
            cases.Add(new UnionCase(name, tag, Parameters(m), (_, args) => Call(m, null, args)));
        }
        cases.Sort((a, b) => a.Tag.CompareTo(b.Tag));
        return cases.ToArray();
    }
#else
    // The SDK replaces each direct call with a factory or a type dispatch.
    static NotSupportedException Missing() => new NotSupportedException("Missing reflection metadata.");
    public static TypeDescriptor GetTypeInfo<T>() where T : class => throw Missing();
    public static TypeDescriptor GetTypeInfo(Type type) => throw Missing();
    public static Property[] GetProperties<T>() where T : class => throw Missing();
    public static Method[] GetMethods<T>() where T : class => throw Missing();
    public static Constructor[] GetConstructors<T>() where T : class => throw Missing();
    public static UnionCase[] GetUnionCases<T>() where T : class => throw Missing();
    public static Property[] GetProperties(Type type) => throw Missing();
    public static Method[] GetMethods(Type type) => throw Missing();
    public static Constructor[] GetConstructors(Type type) => throw Missing();

    // Helpers called by the generated IL. A null value argument supplies
    // default(T), as MethodInfo.Invoke does for a value parameter.
    public static T Argument<T>(object? value) => value is null ? default! : (T)value;
    public static T? NullableArgument<T>(object? value) where T : struct =>
        value is null ? default(T?) : new Nullable<T>((T)value);
    public static object? NullableResult<T>(T? value) where T : struct =>
        value.HasValue ? (object)value.GetValueOrDefault() : null;
    public static NotSupportedException UnknownType() =>
        new NotSupportedException("Register this type with ReflectAttribute.");
#endif
}
