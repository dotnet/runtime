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

* A **hidden type** is a type that is not public, or is nested in a type that is not public.
* A **hidden member** is a member that is not public, in every type, including public types. A property or event is visible if one of its accessors is public.

Reflection over a hidden type:

* The type has no members, nested types or custom attributes.
* `Name`, `FullName` and `ToString()` return a placeholder (`<PrivateType 0x...>`). `GUID` and `AssemblyQualifiedName` throw `NotSupportedException`.
* `Type.GetType(string)` and `Assembly.GetType(string)` do not find it, and `GetTypes()` does not list it.
* `Activator.CreateInstance(Type)` fails.

Reflection over a hidden member:

* `GetMethods`, `GetFields`, `GetProperties`, `GetEvents`, `GetConstructors`, `GetMember`, `GetMembers` and `GetNestedTypes` do not return it, even with `BindingFlags.NonPublic`, and it is not found by name.
* A handle to it (`ldtoken`) cannot be converted with `MethodBase.GetMethodFromHandle` or `FieldInfo.GetFieldFromHandle`, and `Delegate.Method` of a delegate to it throws `NotSupportedException`.

Custom attributes:

* An attribute whose class is hidden is not returned.
* The attributes of a visible type or member are returned even if they mention a hidden type (for example as a `typeof` argument or a generic argument). The hidden type is surfaced as a hidden type.

What does not change:

* Hidden types and members work for the program: instances, casts, `GetType()`, `typeof`, calls, delegates, virtual and interface dispatch, generic arguments, type maps, and `[UnsafeAccessor]`.
* Diagnostics (stack traces, the debugger) are meant to show the real names. See the limitations below for where this is not the case yet.

## Impact on existing code

Code that reflects over non public types or members of an annotated assembly stops working: serializers, dependency injection, `EventSource` with non public members, `ResourceManager(Type)`, test frameworks that use `InternalsVisibleTo`, and so on. The types and members that must stay reflectable have to be public.

Assemblies that already carry the attribute (it was ignored since .NET Core 2.1) get this behavior, which is a breaking change for them.

## Current limitations

The implementation does not fully match the rule above yet. These are gaps to close, not part of the design.

* **Some non public types stay visible**, because the runtime still needs their metadata: enums, delegates, top-level attribute classes, generic types (except those nested in a hidden type), types that declare generic virtual methods, and types that contain one of these. Their non public members are still hidden, except all the members of enums and delegates and the constructors, fields and properties of attribute classes.
* **Native AOT and CoreCLR differ.** `Type.Assembly`, `Module` and `MetadataToken` of a hidden type throw on Native AOT and work on CoreCLR. Messages that the Native AOT runtime formats itself, `Exception.ToString()` and `object.ToString()` of an instance of a hidden type use the placeholder name on Native AOT.
* **Diagnostics are not fully preserved.** `StackFrame.GetMethod()` and `Exception.TargetSite` are `null` for a hidden method. On Native AOT the debugger display of `Timer` and `Task` throws for a hidden callback, and stack traces keep the real names only if `StackTraceSupport` is on.
* **Cost on CoreCLR.** Assemblies without the attribute pay a module flag read on some reflection paths: `MakeGenericType` about +4%, `CustomAttributeData` about +5%, `Type.GetType(string)` about +5%, `GetBaseDefinition` about +5%, `IsDefined` and `Assembly.GetType` about +2.5% (x64 Release, median of 4 interleaved runs).
* **Other APIs that fail on a hidden member or type:** `Delegate.Method` of a lambda, expression trees that capture a local, `MethodBase.GetCurrentMethod()` inside a hidden method, and `Assembly.EntryPoint` when the entry point is not public (it is `null`).
* **Not covered:** Mono (the attribute has no effect there), `Reflection.Emit` assemblies on CoreCLR. There is no `AppContext` switch to turn the feature off, and the trimming analysis does not warn when a reflection request targets a hidden type or member.
* **Not a security boundary.** On CoreCLR the metadata stays in the assembly file and can be read by tools such as `MetadataLoadContext`.

## Implementation overview

Both runtimes match the attribute by namespace and name, so a library that targets frameworks where it does not exist can declare its own copy.

**Native AOT (ILC)**

* `DisablePrivateReflectionMetadataBlockingPolicy` decides which types and members are hidden and strips their metadata. Code, vtables and GC layout are kept.
* A hidden type that a custom attribute mentions is referenced by a placeholder name that contains the hash code of the type. The runtime uses it to find the MethodTable through the type map, and represents the type with `RuntimeBlockedTypeInfo`.
* Generic methods and generic virtual methods that the type loader needs to identify get a small separate metadata record (name, signature, generic parameters) that is not part of the type, so reflection never returns it.
* The abstract and sealed bits of a hidden type are kept in the MethodTable, so `IsAbstract` and `IsSealed` stay exact. Other `Type.Attributes` of a hidden type (nested visibility, layout, `IsSerializable`) are not kept.
* With `StackTraceSupport` on, the stack trace data keeps the real names of hidden types and methods, in records that are separate from the placeholder references.

**CoreCLR**

* `Module::IsPrivateReflectionDisabled` reads the attribute once per module and `RuntimeModule` caches it.
* `RuntimeTypeHandle_GetReflectionVisibility` applies the rules to a type and `IsMethodHiddenFromReflection` to a method. They must match the ILC policy.
* `RuntimeTypeCache`, the member and nested type lists, custom attributes, `Type.GetType`, `Activator`, handle conversion and `Delegate.CreateDelegate` apply the result.
* Diagnostics use `*ForDiagnostics` paths that do not go through the reflection caches.

## Tests

`src/tests/nativeaot/SmokeTests/TrimmingBehaviors` and `src/tests/reflection/DisablePrivateReflection` run the same cases (`DisablePrivateReflectionLibrary.cs`, plus a consumer in another assembly) on Native AOT and CoreCLR.
