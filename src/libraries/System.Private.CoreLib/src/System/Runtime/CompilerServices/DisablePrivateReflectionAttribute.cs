// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace System.Runtime.CompilerServices
{
    /// <summary>
    /// Indicates that the types of the assembly that are not public, and the members of its types that are not public, are not available to reflection.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A type is public if it and all the types that contain it are public, or if it is the global <c>&lt;Module&gt;</c> type or a type that the
    /// compiler embeds in the assembly (marked with <c>Microsoft.CodeAnalysis.EmbeddedAttribute</c>). Reflection does not provide the members,
    /// the nested types, the custom attributes or the name of a type that is not public, and does not find it by name. The members that are not public are not
    /// available for any type, including public types, and are not found by name. A property or event is available if one of its accessors is public.
    /// </para>
    /// <para>
    /// These types and members still work normally for the program: instances can be created and cast, and <see cref="object.GetType" />,
    /// <see langword="typeof" />, calls, delegates and <see cref="UnsafeAccessorAttribute" /> are not affected. The attribute does not affect
    /// diagnostics: stack traces and the debugger show the real names. <see cref="System.Diagnostics.StackFrame.GetMethod" /> and
    /// <see cref="Exception.TargetSite" /> are <see langword="null" /> for a method that is not available.
    /// </para>
    /// <para>
    /// Use this attribute when nothing needs to reflect over the implementation details of an assembly, so that a compiler that
    /// compiles an application ahead of time can remove their metadata.
    /// </para>
    /// </remarks>
    [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = false, Inherited = false)]
    public sealed class DisablePrivateReflectionAttribute : Attribute
    {
        public DisablePrivateReflectionAttribute() { }
    }
}
