# DisablePrivateReflectionAttribute

`[assembly: DisablePrivateReflection]` hides the implementation details of an assembly from reflection. In an annotated assembly, reflection does not see the types that are not public, or the members that are not public. The hidden types and members still work normally for the program.

## Why

A library knows which of its types and members are implementation details that nothing should reflect over. With Native AOT, the compiler keeps the metadata of a type (names, members, attributes) for many reasons the program cannot influence, such as the type being constructed or being a type argument of a reflectable generic instantiation, and the library has no way to say that this metadata is not needed. CsWinRT 3.0 generates thousands of internal helper types, and most of their metadata ends up in the binary.

With the attribute, the library says it once: what is not public is not reflectable. The same rule applies on CoreCLR, so code behaves the same in both runtimes, and Native AOT can remove the metadata of the hidden types and members.

## What the attribute did before

The attribute exists in .NET Framework, where it never hid anything from reflection. In a full trust test on .NET Framework 4.8, private members of a public type were still returned, and `FieldInfo.GetValue`, `FieldInfo.SetValue` and `MethodInfo.Invoke` worked on them. Only `Activator.CreateInstance` on a non public type and `Delegate.CreateDelegate` on a private method threw `MethodAccessException`. On .NET Core 2.0, `FieldInfo.GetValue` on a private field also threw `FieldAccessException`. The access checks were removed in .NET Core 2.1 and the attribute was marked obsolete in .NET 6 (`SYSLIB0015`). See [#11811](https://github.com/dotnet/runtime/issues/11811).

This feature gives the attribute a new meaning: the types and members are not visible to reflection at all, instead of failing when used.

## What it does

In an assembly that has the attribute:

* A **hidden type** is a type that is not public, or is nested in a type that is not public. The global `<Module>` type and the types marked with `Microsoft.CodeAnalysis.EmbeddedAttribute` (the compiler embeds some attributes in every assembly to describe the public surface, like `NullableAttribute`) are not hidden.
* A **hidden member** is a member that is not public, in every type, including public types. A property or event is visible if one of its accessors is public.

Reflection over a hidden type:

* The type has no members, nested types or custom attributes.
* `Name`, `FullName`, `ToString()` and `AssemblyQualifiedName` return a placeholder (`<PrivateType 0x...>`, where the number is the version resilient hash code of the type name, so it is the same on every runtime). The placeholder replaces only the hidden type in the types that contain it: a `List<Hidden>` is `List`1[[<PrivateType 0x...>]]`, and the array of a hidden type is `<PrivateType 0x...>[]`. The placeholder has no assembly part, so the attributes that take the name of a type (`DebuggerTypeProxyAttribute(Type)`, `TypeConverterAttribute(Type)`, ...) work with a hidden type. The messages that the runtime formats from a type (a failed cast, the default message of an exception, `object.ToString()`) use the same name.
* `Assembly`, `Module` and `GUID` throw `NotSupportedException`, and `MetadataToken` throws `InvalidOperationException`. `Namespace`, `DeclaringType` and `StructLayoutAttribute` are `null`.
* `Type.GetType(string)` and `Assembly.GetType(string)` do not find it, and `GetTypes()` does not list it.
* `Activator.CreateInstance(Type)` fails.
* What the runtime knows without metadata is still answered, the same on both runtimes: `BaseType`, `GetInterfaces`, the kind of type (`IsValueType`, `IsEnum`, `IsInterface`, ...), `IsAbstract` and `IsSealed`, the generic arguments of an instance and its generic type definition, and assignability. `Attributes` only has the kind, abstract, sealed and not public. The custom attributes that an instance inherits from a visible base class are returned.
* A hidden generic type definition has no metadata on Native AOT, so on both runtimes it has no base type or interfaces, it is only assignable from itself, and `GetGenericArguments` and `MakeGenericType` throw `NotSupportedException`.
Reflection over a hidden member:

* `GetMethods`, `GetFields`, `GetProperties`, `GetEvents`, `GetConstructors`, `GetMember`, `GetMembers` and `GetNestedTypes` do not return it, even with `BindingFlags.NonPublic`, and it is not found by name.
* A handle to it (`ldtoken`) cannot be converted with `MethodBase.GetMethodFromHandle` or `FieldInfo.GetFieldFromHandle`, and `Delegate.Method` of a delegate to it throws `NotSupportedException`.

Custom attributes:

* An attribute whose class or constructor is hidden, or that sets a hidden member, is not returned.
* The attributes of a visible type or member are returned even if they mention a hidden type (for example as a `typeof` argument or a generic argument). The hidden type is surfaced as a hidden type.

What does not change:

* Hidden types and members work for the program: instances, casts, `GetType()`, `typeof`, calls, delegates, virtual and interface dispatch, generic arguments, type maps, and `[UnsafeAccessor]`.
* Diagnostics (stack traces, the debugger) are meant to show the real names. See the limitations below for where this is not the case yet.

## Impact on existing code

Code that reflects over non public types or members of an annotated assembly stops working: serializers, dependency injection, `EventSource` with non public members, `ResourceManager(Type)`, test frameworks that use `InternalsVisibleTo`, and so on. The types and members that must stay reflectable have to be public.

Assemblies that already carry the attribute (it was ignored since .NET Core 2.1) get this behavior, which is a breaking change for them.

## Current limitations

The implementation does not fully match the rule above yet. These are gaps to close, not part of the design.

* **Native AOT keeps some metadata of hidden types**, because the runtime still needs it: enums, delegates, generic types (except those nested in a hidden type), types that declare generic virtual methods, and types that contain one of these. It stays in the binary but reflection does not see it, and `Enum.ToString()`, `Enum.Parse`, `Enum.GetNames` and `Delegate.DynamicInvoke` work as always.
* **Diagnostics are not fully preserved.** The stack traces and the debugger keep the real names of types and methods, but the name of the exception type in `Exception.ToString()` and the default `Exception.Message` is the placeholder, the same as `GetType().ToString()`. `StackFrame.GetMethod()` and `Exception.TargetSite` are `null` for a hidden method. On Native AOT the debugger display of `Timer` and `Task` throws for a hidden callback, and stack traces keep the real names only if `StackTraceSupport` is on.
* **Cost on CoreCLR.** Assemblies without the attribute pay a module flag read on some reflection paths: `MakeGenericType` about +4%, `CustomAttributeData` about +5%, `Type.GetType(string)` about +5%, `GetBaseDefinition` about +5%, `IsDefined` and `Assembly.GetType` about +2.5% (x64 Release, median of 4 interleaved runs).
* **Other APIs that fail on a hidden member or type:** `Delegate.Method` of a lambda, expression trees that capture a local, `MethodBase.GetCurrentMethod()` inside a hidden method, and `Assembly.EntryPoint` when the entry point is not public (it is `null`).
* **Not covered:** `Reflection.Emit` assemblies on CoreCLR. There is no `AppContext` switch to turn the feature off, and the trimming analysis does not warn when a reflection request targets a hidden type or member.
* **Not a security boundary.** On CoreCLR the metadata stays in the assembly file and can be read by tools such as `MetadataLoadContext`.

## Tests

`src/tests/nativeaot/SmokeTests/TrimmingBehaviors` and `src/tests/reflection/DisablePrivateReflection` run the same cases (`DisablePrivateReflectionLibrary.cs`, plus a consumer in another assembly) on Native AOT and CoreCLR.
