# Reflection in zero mode (experimental)

A program can choose a property, constructor, method or F# union case at
runtime. The SDK reads the compiled program and emits the code needed for
those choices before AOT compilation. C# and F# share the API in
[Reflect.cs](Reflect.cs). On .NET 11 it uses .NET reflection.

## Choose the types

In an executable project, put `<ZeroReflection>Automatic</ZeroReflection>`
in a property group and import `Zero.Reflection`.

- **None** is the default. The SDK leaves out the API and the IL pass.
- **Automatic** recognizes direct closed calls such as
  `Reflect.GetProperties<Order>()` and immediate `typeof` arguments such
  as `Reflect.GetProperties(typeof(Order))`. For a runtime query like
  `Reflect.GetProperties(order.GetType())`, the SDK generates a dispatch
  over these types and the types named by assembly attributes. Use
  `[assembly: ReflectAttribute(typeof(Invoice))]` to include a type defined
  in a referenced zero library without changing that library.
- **Full** also includes eligible non-generic classes and interfaces
  declared in the program and concrete generic application classes
  constructed directly in IL. It still generates only the requested
  categories of members. A runtime query can now retain many more methods.
  Register external and other closed generic types explicitly.

A direct generic call describes the specified type, even when the value
is a subclass. A runtime query uses exact type identity. If zero mode has
no candidates for a runtime query, the build fails with ZERO034. If there
are candidates but the actual type was omitted, the call throws
`NotSupportedException`. The compiler cannot prove coverage of all runtime
values. The .NET build can inspect additional types via the CLR.

## Use the descriptors

| Call | Result |
| --- | --- |
| `Reflect.GetTypeInfo<T>()` | Type identity, simple name, base type and implemented interfaces |
| `Reflect.GetProperties<T>()` | Public instance getters without index parameters. Check `CanWrite` before calling `SetValue`. Private and init-only setters are excluded. |
| `Reflect.GetMethods<T>()` | Public instance methods and declared public static methods. Select an overload by name, declaring type, parameter count and `GetParameterType(i)`. Call `Invoke(instance, args)`, passing null for a static method. |
| `Reflect.GetConstructors<T>()` | Public instance constructors for concrete classes. Call `Invoke(args)` to create a value. |
| `Reflect.GetUnionCases<T>()` | Public F# reference union cases in tag order, with names, tags, field types and `Create(fields)`. |

The first four calls also take a runtime `Type`. Access through an interface
uses the implementation on the supplied receiver, including explicit
implementations. Inspect the interface itself for those methods. An
interface query returns its own declarations.

Use the exact parameter types. Arguments are positional, value types are
boxed and a null argument supplies the type's default. A void call returns
null. The native implementation performs casts and unboxing without the
.NET binder's numeric widening or exception wrapping. Descriptors,
argument arrays, delegates and boxes allocate in the active scope. Keep
them and their receivers alive for as long as callers can reach them.

See the [C# calls](../test/fixtures/cscalls/Program.cs),
[F# records and unions](../test/fixtures/fscalls/Program.fs) and
[ZeroScript host](../test/fixtures/csruntime/Program.cs). The last example
reads a library's descriptors, checks their signatures and registers one
field and one method with explicit permissions. Enabling reflection grants
scripts no access by itself.

## Scope and build

The [IL pass](../ZeroCSharp.Bitcode/Reflection.cs) rewrites direct calls
in the executable. [Generated factories](../ZeroCSharp.Bitcode/ReflectionEmit.cs)
use normal typed calls. A request does not depend on a startup registry.
The pass can inspect public types from zero libraries. Calls to the
reflection API itself must be made in the executable.

This subset supports closed reference types. It omits generic methods,
special-name methods, methods inherited from `object`, unmanaged-only methods,
varargs, by-reference and pointer signatures, and signatures requiring
byref-like values after generic substitution. Unsupported
property results such as spans and open generic queries produce ZERO034.
It does not generate new generic specializations after linking.

Signed input assemblies, GPU projects and desktop C# programs with named
native exports are outside this prototype. In reflection-enabled projects
the SDK disables its separate native loop specialization pass, which would
otherwise replace the rewritten IL.

## Verify

Run `sdk/test/run.sh reflection` and `sdk/test/linux.sh reflection`. Where
.NET 11 is available the fixtures run on it too. The zero-mode negative
tests cover missing metadata, open types, spans and invalid calls.

Run `scripts/prove/check.sh` with each of `PublicInstanceGetter`,
`PublicInstanceSetter` and `CallableMethod` to verify the selection rules.
The executable tests cover the rewritten IL and dispatch.
