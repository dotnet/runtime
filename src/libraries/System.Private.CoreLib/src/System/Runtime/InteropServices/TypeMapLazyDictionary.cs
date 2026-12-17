// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Buffers;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Reflection.Metadata;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Threading;

namespace System.Runtime.InteropServices
{
    [RequiresUnreferencedCode("Lazy TypeMap isn't supported for Trimmer scenarios")]
    internal static partial class TypeMapLazyDictionary
    {
        // See assemblynative.cpp for native version.
        private ref struct CallbackContext
        {
            private RuntimeAssembly? _currAssembly;
            private readonly RuntimeType _groupType;
            private LazyExternalTypeDictionary? _externalTypeMap;
            private LazyProxyTypeDictionary? _proxyTypeMap;
            private ExceptionDispatchInfo? _creationException;

            public CallbackContext(RuntimeType groupType)
            {
                _groupType = groupType;
            }

            public RuntimeAssembly CurrentAssembly
            {
                get
                {
                    // This field is set by native code.
                    Debug.Assert(_currAssembly != null);
                    return _currAssembly;
                }
            }

            public LazyExternalTypeDictionary ExternalTypeMap
            {
                [RequiresUnreferencedCode("Lazy TypeMap isn't supported for Trimmer scenarios")]
                get
                {
                    _externalTypeMap ??= new LazyExternalTypeDictionary(_groupType);
                    return _externalTypeMap;
                }
            }

            public LazyProxyTypeDictionary ProxyTypeMap
            {
                [RequiresUnreferencedCode("Lazy TypeMap isn't supported for Trimmer scenarios")]
                get
                {
                    _proxyTypeMap ??= new LazyProxyTypeDictionary(_groupType);
                    return _proxyTypeMap;
                }
            }

            public ExceptionDispatchInfo? CreationException
            {
                get => _creationException;
                set => _creationException = value;
            }
        }

        // See assemblynative.hpp for native version.
        public unsafe struct ProcessAttributesCallbackArg
        {
            /// <safety>Holds only a pointer value addressing a native UTF-8 string; reading or writing the field never dereferences it, so field access alone cannot read or write that memory (any dereference requires an unsafe context).</safety>
            public void* Utf8String1;
            /// <safety>Holds only a pointer value addressing a native UTF-8 string; reading or writing the field never dereferences it, so field access alone cannot read or write that memory (any dereference requires an unsafe context).</safety>
            public void* Utf8String2;
            public int StringLen1;
            public int StringLen2;
        }

#if CORECLR
        // See assemblynative.hpp for native version.
        private ref struct ValueCallbackContext
        {
            private RuntimeAssembly? _currAssembly;
            private object? _dictionary;
            private ExceptionDispatchInfo? _creationException;

            public ValueCallbackContext(object dictionary)
            {
                _dictionary = dictionary;
            }

            public RuntimeAssembly CurrentAssembly
            {
                get
                {
                    Debug.Assert(_currAssembly != null);
                    return _currAssembly;
                }
            }

            public object Dictionary
            {
                get
                {
                    Debug.Assert(_dictionary != null);
                    return _dictionary;
                }
            }

            public ExceptionDispatchInfo? CreationException
            {
                get => _creationException;
                set => _creationException = value;
            }
        }

        // See assemblynative.hpp for native version.
        public unsafe struct ValueProcessAttributesCallbackArg
        {
            /// <safety>Holds only a pointer value addressing a native UTF-8 string; reading or writing the field never dereferences it, so field access alone cannot read or write that memory (any dereference requires an unsafe context).</safety>
            public void* Utf8String;
            public IntPtr DeclaringTypeHandle;
            public IntPtr MethodHandle;
            public int StringLen;
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "TypeMapLazyDictionary_ProcessTypeTargetAttributes")]
        private static unsafe partial void ProcessTypeTargetAttributes(
            QCallTypeHandle rootType,
            QCallTypeHandle valueType,
            delegate* unmanaged<ValueCallbackContext*, ValueProcessAttributesCallbackArg*, Interop.BOOL> newExternalTypeEntry,
            delegate* unmanaged<ValueCallbackContext*, ValueProcessAttributesCallbackArg*, Interop.BOOL> newProxyTypeEntry,
            ValueCallbackContext* context);
#endif

#if CORECLR
        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
#endif
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "TypeMapLazyDictionary_ProcessAttributes")]
        private static unsafe partial void ProcessAttributes(
            QCallAssembly assembly,
            QCallTypeHandle groupType,
            delegate* unmanaged<CallbackContext*, ProcessAttributesCallbackArg*, Interop.BOOL> newExternalTypeEntry,
            delegate* unmanaged<CallbackContext*, ProcessAttributesCallbackArg*, Interop.BOOL> newProxyTypeEntry,
            delegate* unmanaged<CallbackContext*, Interop.BOOL> newPrecachedExternalTypeMap,
            delegate* unmanaged<CallbackContext*, Interop.BOOL> newPrecachedProxyTypeMap,
            CallbackContext* context);

#if CORECLR
        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
#endif
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "TypeMapLazyDictionary_FindPrecachedExternalTypeMapEntry", StringMarshalling = StringMarshalling.Utf8)]
        private static unsafe partial IntPtr FindPrecachedExternalTypeMapEntry(QCallModule module, QCallTypeHandle groupType, string key);

#if CORECLR
        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
#endif
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "TypeMapLazyDictionary_FindPrecachedProxyTypeMapEntry")]
        private static unsafe partial IntPtr FindPrecachedProxyTypeMapEntry(QCallModule module, QCallTypeHandle groupType, QCallTypeHandle type);

        public ref struct Utf16SharedBuffer
        {
            private char[]? _backingArray;
            public Utf16SharedBuffer()
            {
                _backingArray = null;
                Buffer = default;
            }

            public Utf16SharedBuffer(char[] backingBuffer, int validLength)
            {
                _backingArray = backingBuffer;
                Buffer = new ReadOnlySpan<char>(backingBuffer, 0, validLength);
            }

            public ReadOnlySpan<char> Buffer { get; init; }

            public void Dispose()
            {
                if (_backingArray != null)
                {
                    ArrayPool<char>.Shared.Return(_backingArray);
                }
            }
        }

        private static void ConvertUtf8ToUtf16(ReadOnlySpan<byte> utf8TypeName, out Utf16SharedBuffer utf16Buffer)
        {
            // Use quick conservative estimate for small strings
            int needed = (utf8TypeName.Length < 1024)
                ? Encoding.UTF8.GetMaxCharCount(utf8TypeName.Length)
                : Encoding.UTF8.GetCharCount(utf8TypeName);

            char[] buffer = ArrayPool<char>.Shared.Rent(needed);
            int converted = Encoding.UTF8.GetChars(utf8TypeName, buffer);
            utf16Buffer = new Utf16SharedBuffer(buffer, converted);
        }

        [UnmanagedCallersOnly]
        private static unsafe Interop.BOOL NewPrecachedExternalTypeMap(CallbackContext* context)
        {
            Debug.Assert(context != null);

            try
            {
                context->ExternalTypeMap.AddPreCachedModule((RuntimeModule)context->CurrentAssembly.ManifestModule);
            }
            catch (Exception ex)
            {
                context->CreationException = ExceptionDispatchInfo.Capture(ex);
                return Interop.BOOL.FALSE; // Stop processing.
            }

            return Interop.BOOL.TRUE; // Continue processing.
        }

        [UnmanagedCallersOnly]
        private static unsafe Interop.BOOL NewPrecachedProxyTypeMap(CallbackContext* context)
        {
            Debug.Assert(context != null);

            try
            {
                context->ProxyTypeMap.AddPreCachedModule((RuntimeModule)context->CurrentAssembly.ManifestModule);
            }
            catch (Exception ex)
            {
                context->CreationException = ExceptionDispatchInfo.Capture(ex);
                return Interop.BOOL.FALSE; // Stop processing.
            }

            return Interop.BOOL.TRUE; // Continue processing.
        }

        [UnmanagedCallersOnly]
        private static unsafe Interop.BOOL NewExternalTypeEntry(CallbackContext* context, ProcessAttributesCallbackArg* arg)
        {
            Debug.Assert(context != null);
            Debug.Assert(arg != null);
            Debug.Assert(arg->Utf8String1 != null);
            Debug.Assert(arg->Utf8String2 != null);

            try
            {
                string externalTypeName = new((sbyte*)arg->Utf8String1, 0, arg->StringLen1, Encoding.UTF8);
                TypeNameUtf8 targetTypeName = new()
                {
                    Utf8TypeName = arg->Utf8String2,
                    Utf8TypeNameLen = arg->StringLen2
                };
                context->ExternalTypeMap.Add(externalTypeName, targetTypeName, context->CurrentAssembly);
            }
            catch (Exception ex)
            {
                context->CreationException = ExceptionDispatchInfo.Capture(ex);
                return Interop.BOOL.FALSE; // Stop processing.
            }

            return Interop.BOOL.TRUE; // Continue processing.
        }

        [UnmanagedCallersOnly]
        private static unsafe Interop.BOOL NewProxyTypeEntry(CallbackContext* context, ProcessAttributesCallbackArg* arg)
        {
            Debug.Assert(context != null);
            Debug.Assert(arg != null);
            Debug.Assert(arg->Utf8String1 != null);
            Debug.Assert(arg->Utf8String2 != null);

            Utf16SharedBuffer sourceTypeBuffer = new();
            try
            {
                ConvertUtf8ToUtf16(new ReadOnlySpan<byte>(arg->Utf8String1, arg->StringLen1), out sourceTypeBuffer);
                TypeName parsedSource = TypeNameParser.Parse(sourceTypeBuffer.Buffer, throwOnError: true)!;

                TypeNameUtf8 sourceTypeName = new()
                {
                    Utf8TypeName = arg->Utf8String1,
                    Utf8TypeNameLen = arg->StringLen1
                };
                TypeNameUtf8 proxyTypeName = new()
                {
                    Utf8TypeName = arg->Utf8String2,
                    Utf8TypeNameLen = arg->StringLen2
                };
                context->ProxyTypeMap.Add(parsedSource, sourceTypeName, proxyTypeName, context->CurrentAssembly);
            }
            catch (Exception ex)
            {
                context->CreationException = ExceptionDispatchInfo.Capture(ex);
                return Interop.BOOL.FALSE; // Stop processing.
            }
            finally
            {
                sourceTypeBuffer.Dispose();
            }

            return Interop.BOOL.TRUE; // Continue processing.
        }

        private static unsafe CallbackContext CreateMaps(
            RuntimeType groupType,
            delegate* unmanaged<CallbackContext*, ProcessAttributesCallbackArg*, Interop.BOOL> newExternalTypeEntry,
            delegate* unmanaged<CallbackContext*, ProcessAttributesCallbackArg*, Interop.BOOL> newProxyTypeEntry)
        {
            RuntimeAssembly? startingAssembly;
            if (AppContext.GetData("System.Runtime.InteropServices.TypeMappingEntryAssembly") is string entryAssemblyName)
            {
                startingAssembly = (RuntimeAssembly?)Assembly.Load(entryAssemblyName);
            }
            else
            {
                startingAssembly = (RuntimeAssembly?)Assembly.GetEntryAssembly();
            }

            if (startingAssembly is null)
            {
                throw new InvalidOperationException(SR.InvalidOperation_TypeMapMissingEntryAssembly);
            }

            CallbackContext context = new(groupType);
            ProcessAttributes(
                new QCallAssembly(ref startingAssembly),
                new QCallTypeHandle(ref groupType),
                newExternalTypeEntry,
                newProxyTypeEntry,
                &NewPrecachedExternalTypeMap,
                &NewPrecachedProxyTypeMap,
                &context);

            // If an exception was thrown during the processing of
            // the attributes, rethrow it.
            context.CreationException?.Throw();

            return context;
        }

        public static IReadOnlyDictionary<string, Type> CreateExternalTypeMap(RuntimeType groupType)
        {
            unsafe
            {
                return CreateMaps(
                    groupType,
                    &NewExternalTypeEntry,
                    null).ExternalTypeMap;
            }
        }

        public static IReadOnlyDictionary<Type, Type> CreateProxyTypeMap(RuntimeType groupType)
        {
            unsafe
            {
                return CreateMaps(
                    groupType,
                    null,
                    &NewProxyTypeEntry).ProxyTypeMap;
            }
        }

        public static IReadOnlyDictionary<string, TValue> CreateExternalTypeMap<TTypeMapTypeTarget, TValue>()
        {
#if CORECLR
            unsafe
            {
                RuntimeType rootType = (RuntimeType)typeof(TTypeMapTypeTarget);
                RuntimeType valueType = (RuntimeType)typeof(TValue);
                LazyExternalValueDictionary<TValue> dictionary = new();
                ValueCallbackContext context = new(dictionary);
                ProcessTypeTargetAttributes(
                    new QCallTypeHandle(ref rootType),
                    new QCallTypeHandle(ref valueType),
                    &NewValueExternalEntry,
                    null,
                    &context);
                context.CreationException?.Throw();
                return dictionary;
            }
#else
            throw new NotSupportedException();
#endif
        }

        public static IReadOnlyDictionary<Type, TValue> CreateProxyTypeMap<TTypeMapTypeTarget, TValue>()
        {
#if CORECLR
            unsafe
            {
                RuntimeType rootType = (RuntimeType)typeof(TTypeMapTypeTarget);
                RuntimeType valueType = (RuntimeType)typeof(TValue);
                LazyProxyValueDictionary<TValue> dictionary = new();
                ValueCallbackContext context = new(dictionary);
                ProcessTypeTargetAttributes(
                    new QCallTypeHandle(ref rootType),
                    new QCallTypeHandle(ref valueType),
                    null,
                    &NewValueProxyEntry,
                    &context);
                context.CreationException?.Throw();
                return dictionary;
            }
#else
            throw new NotSupportedException();
#endif
        }

#if CORECLR
        private interface IValueExternalTypeDictionary
        {
            void Add(string key, IntPtr declaringTypeHandle, IntPtr methodHandle);
        }

        private interface IValueProxyTypeDictionary
        {
            void Add(TypeName parsedSourceTypeName, TypeNameUtf8 sourceTypeName, RuntimeAssembly fallbackAssembly, IntPtr declaringTypeHandle, IntPtr methodHandle);
        }

        [UnmanagedCallersOnly]
        private static unsafe Interop.BOOL NewValueExternalEntry(ValueCallbackContext* context, ValueProcessAttributesCallbackArg* arg)
        {
            Debug.Assert(context != null);
            Debug.Assert(arg != null);
            Debug.Assert(arg->Utf8String != null);

            try
            {
                string key = new((sbyte*)arg->Utf8String, 0, arg->StringLen, Encoding.UTF8);
                ((IValueExternalTypeDictionary)context->Dictionary).Add(key, arg->DeclaringTypeHandle, arg->MethodHandle);
            }
            catch (Exception ex)
            {
                context->CreationException = ExceptionDispatchInfo.Capture(ex);
                return Interop.BOOL.FALSE;
            }

            return Interop.BOOL.TRUE;
        }

        [UnmanagedCallersOnly]
        private static unsafe Interop.BOOL NewValueProxyEntry(ValueCallbackContext* context, ValueProcessAttributesCallbackArg* arg)
        {
            Debug.Assert(context != null);
            Debug.Assert(arg != null);
            Debug.Assert(arg->Utf8String != null);

            Utf16SharedBuffer sourceTypeBuffer = new();
            try
            {
                ConvertUtf8ToUtf16(new ReadOnlySpan<byte>(arg->Utf8String, arg->StringLen), out sourceTypeBuffer);
                if (sourceTypeBuffer.Buffer.IsEmpty)
                {
                    throw new TypeLoadException(SR.Arg_TypeLoadNullStr);
                }

                TypeName parsedSource = TypeNameParser.Parse(sourceTypeBuffer.Buffer, throwOnError: true)!;
                TypeNameUtf8 sourceTypeName = new()
                {
                    Utf8TypeName = arg->Utf8String,
                    Utf8TypeNameLen = arg->StringLen
                };
                ((IValueProxyTypeDictionary)context->Dictionary).Add(
                    parsedSource,
                    sourceTypeName,
                    context->CurrentAssembly,
                    arg->DeclaringTypeHandle,
                    arg->MethodHandle);
            }
            catch (Exception ex)
            {
                context->CreationException = ExceptionDispatchInfo.Capture(ex);
                return Interop.BOOL.FALSE;
            }
            finally
            {
                sourceTypeBuffer.Dispose();
            }

            return Interop.BOOL.TRUE;
        }
#endif

        private abstract class LazyTypeLoadDictionary<TKey> : IReadOnlyDictionary<TKey, Type> where TKey : notnull
        {
            protected RuntimeType _groupType;
            protected readonly List<RuntimeModule> _preCachedModules = [];

            protected abstract bool TryGetOrLoadType(TKey key, [NotNullWhen(true)] out Type? type);

            protected abstract bool TryGetOrLoadTypeFromPreCachedDictionary(RuntimeModule module, TKey key, [NotNullWhen(true)] out Type? type);

            public Type this[TKey key]
            {
                get
                {
                    foreach (RuntimeModule module in _preCachedModules)
                    {
                        if (TryGetOrLoadTypeFromPreCachedDictionary(module, key, out Type? precachedType))
                        {
                            return precachedType;
                        }
                    }

                    if (!TryGetOrLoadType(key, out Type? type))
                    {
                        ThrowHelper.ThrowKeyNotFoundException(key);
                    }

                    return type;
                }
            }

            protected LazyTypeLoadDictionary(RuntimeType groupType)
            {
                _groupType = groupType;
            }

            public void AddPreCachedModule(RuntimeModule module)
            {
                _preCachedModules.Add(module);
            }

            public bool TryGetValue(TKey key, [MaybeNullWhen(false)] out Type value)
            {
                foreach (RuntimeModule module in _preCachedModules)
                {
                    if (TryGetOrLoadTypeFromPreCachedDictionary(module, key, out value))
                    {
                        return true;
                    }
                }
                return TryGetOrLoadType(key, out value);
            }

            // Not supported to avoid exposing TypeMap entries in a manner that
            // would violate invariants the Trimmer is attempting to enforce.
            public IEnumerable<TKey> Keys => throw new NotSupportedException();
            public IEnumerable<Type> Values => throw new NotSupportedException();
            public int Count => throw new NotSupportedException();
            public bool ContainsKey(TKey key) => throw new NotSupportedException();
            public IEnumerator<KeyValuePair<TKey, Type>> GetEnumerator() => throw new NotSupportedException();
            IEnumerator IEnumerable.GetEnumerator() => throw new NotSupportedException();
        }

        private unsafe struct TypeNameUtf8
        {
            /// <safety>Reads or stores only a pointer value addressing a native UTF-8 type name; it never dereferences the pointed-to memory, so accessing the property cannot itself read or write that memory (any dereference requires an unsafe context).</safety>
            public required void* Utf8TypeName { get; init; }
            public required int Utf8TypeNameLen { get; init; }
        }

        [RequiresUnreferencedCode("Lazy TypeMap isn't supported for Trimmer scenarios")]
        private sealed class DelayedType
        {
            private TypeNameUtf8 _typeNameUtf8;
            private RuntimeAssembly _fallbackAssembly;

            private Type? _type;

            public DelayedType(TypeNameUtf8 typeNameUtf8, RuntimeAssembly fallbackAssembly)
            {
                _typeNameUtf8 = typeNameUtf8;
                _fallbackAssembly = fallbackAssembly;
                _type = null;
            }

            public unsafe Type GetOrLoadType()
            {
                if (_type is null)
                {
                    Utf16SharedBuffer typeNameBuffer = new();
                    try
                    {
                        ConvertUtf8ToUtf16(new ReadOnlySpan<byte>(_typeNameUtf8.Utf8TypeName, _typeNameUtf8.Utf8TypeNameLen), out typeNameBuffer);
                        _type = TypeNameResolver.GetTypeHelper(
                            typeNameBuffer.Buffer,
                            _fallbackAssembly,
                            throwOnError: true,
                            requireAssemblyQualifiedName: false)!;
                    }
                    finally
                    {
                        typeNameBuffer.Dispose();
                    }
                }
                return _type;
            }
        }

        [RequiresUnreferencedCode("Lazy TypeMap isn't supported for Trimmer scenarios")]
        private sealed class LazyExternalTypeDictionary : LazyTypeLoadDictionary<string>
        {
            private readonly Dictionary<string, DelayedType> _lazyData = [];

            protected override bool TryGetOrLoadTypeFromPreCachedDictionary(RuntimeModule module, string key, [NotNullWhen(true)] out Type? type)
            {
                IntPtr handle = FindPrecachedExternalTypeMapEntry(new QCallModule(ref module), new QCallTypeHandle(ref _groupType), key);
                if (handle == IntPtr.Zero)
                {
                    type = null;
                    return false;
                }

                type = RuntimeTypeHandle.GetRuntimeTypeFromHandle(handle);
                return true;
            }

            protected override bool TryGetOrLoadType(string key, [NotNullWhen(true)] out Type? type)
            {
                if (!_lazyData.TryGetValue(key, out DelayedType? value))
                {
                    type = null;
                    return false;
                }

                type = value.GetOrLoadType();
                return true;
            }

            public LazyExternalTypeDictionary(RuntimeType groupType) : base(groupType)
            {
            }

            public void Add(string key, TypeNameUtf8 targetType, RuntimeAssembly fallbackAssembly)
            {
                if (_lazyData.ContainsKey(key))
                {
                    ThrowHelper.ThrowAddingDuplicateWithKeyArgumentException(key);
                }

                // Check if any of the pre-cached dictionaries have an entry for this key.
                // We can go down the path that would load the type as we will only load the type in the
                // error case (duplicate key).
                foreach (RuntimeModule module in _preCachedModules)
                {
                    if (TryGetOrLoadTypeFromPreCachedDictionary(module, key, out Type? _))
                    {
                        ThrowHelper.ThrowAddingDuplicateWithKeyArgumentException(key);
                    }
                }

                _lazyData.Add(key, new DelayedType(targetType, fallbackAssembly));
            }
        }

        [RequiresUnreferencedCode("Lazy TypeMap isn't supported for Trimmer scenarios")]
        private sealed class LazyProxyTypeDictionary : LazyTypeLoadDictionary<Type>
        {
            private static int ComputeHashCode(RuntimeType key)
                => Internal.VersionResilientHashCode.TypeHashCode(key);

            private static int ComputeHashCode(TypeName key)
                => Internal.VersionResilientHashCode.TypeHashCode(key);

            private struct SourceProxyPair
            {
                public required DelayedType Source { get; init; }
                public required DelayedType Proxy { get; init; }
            }

            private sealed class DelayedTypeCollection
            {
                public required SourceProxyPair First { get; init; }
                public List<SourceProxyPair>? Others { get; private set; }

                public void Add(SourceProxyPair newEntryMaybe)
                {
                    Others ??= new List<SourceProxyPair>();
                    Others.Add(newEntryMaybe);
                }
            }

            private readonly Dictionary<int, DelayedTypeCollection> _lazyData = new();

            protected override bool TryGetOrLoadTypeFromPreCachedDictionary(RuntimeModule module, Type key, [NotNullWhen(true)] out Type? type)
            {
                RuntimeType rtKey = (RuntimeType)key;
                IntPtr handle = FindPrecachedProxyTypeMapEntry(new QCallModule(ref module), new QCallTypeHandle(ref _groupType), new QCallTypeHandle(ref rtKey));
                if (handle == IntPtr.Zero)
                {
                    type = null;
                    return false;
                }
                type = RuntimeTypeHandle.GetRuntimeTypeFromHandle(handle);
                return true;
            }

            protected override bool TryGetOrLoadType(Type key, [NotNullWhen(true)] out Type? type)
            {
                if (key is not RuntimeType rtType)
                {
                    throw new ArgumentException(SR.Argument_MustBeRuntimeType, nameof(key));
                }

                int hash = ComputeHashCode(rtType);

                if (_lazyData.TryGetValue(hash, out DelayedTypeCollection? value))
                {
                    // The common case, no duplicate mappings.
                    if (value.First.Source.GetOrLoadType() == key)
                    {
                        type = value.First.Proxy.GetOrLoadType();
                        return true;
                    }
                    else if (value.Others != null)
                    {
                        // Common case failed, look at alternate mappings.
                        foreach (SourceProxyPair entry in value.Others)
                        {
                            if (entry.Source.GetOrLoadType() == key)
                            {
                                type = entry.Proxy.GetOrLoadType();
                                return true;
                            }
                        }
                    }
                }
                type = null;
                return false;
            }

            public LazyProxyTypeDictionary(RuntimeType groupType) : base(groupType)
            {
            }

            public void Add(
                TypeName parsedSourceTypeName,
                TypeNameUtf8 sourceTypeName,
                TypeNameUtf8 proxyTypeName,
                RuntimeAssembly fallbackAssembly)
            {
                int hash = ComputeHashCode(parsedSourceTypeName);

                SourceProxyPair newEntryMaybe = new()
                {
                    Source = new DelayedType(sourceTypeName, fallbackAssembly),
                    Proxy = new DelayedType(proxyTypeName, fallbackAssembly)
                };

                if (!_lazyData.TryGetValue(hash, out DelayedTypeCollection? types))
                {
                    types = new DelayedTypeCollection() { First = newEntryMaybe };
                    _lazyData.Add(hash, types);
                }
                else
                {
                    types.Add(newEntryMaybe);
                }
            }
        }

#if CORECLR
        private abstract class LazyValueDictionaryBase<TKey, TValue> : IReadOnlyDictionary<TKey, TValue> where TKey : notnull
        {
            public TValue this[TKey key]
            {
                get
                {
                    if (!TryGetValue(key, out TValue? value))
                    {
                        ThrowHelper.ThrowKeyNotFoundException(key);
                    }

                    return value;
                }
            }

            public abstract bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TValue value);

            public IEnumerable<TKey> Keys => throw new NotSupportedException();
            public IEnumerable<TValue> Values => throw new NotSupportedException();
            public int Count => throw new NotSupportedException();
            public bool ContainsKey(TKey key) => throw new NotSupportedException();
            public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator() => throw new NotSupportedException();
            IEnumerator IEnumerable.GetEnumerator() => throw new NotSupportedException();
        }

        private sealed class DelayedMethod<TValue>(IntPtr declaringTypeHandle, IntPtr methodHandle)
        {
            private Func<TValue>? _invoker;

            public IntPtr DeclaringTypeHandle => declaringTypeHandle;
            public IntPtr MethodHandle => methodHandle;

            public TValue Invoke()
            {
                Func<TValue>? invoker = Volatile.Read(ref _invoker);
                if (invoker is null)
                {
                    RuntimeType declaringType = RuntimeTypeHandle.GetRuntimeTypeFromHandle(declaringTypeHandle);
                    MethodInfo methodInfo = (MethodInfo)RuntimeType.GetMethodBase(declaringType, new RuntimeMethodHandleInternal(methodHandle))!;
                    invoker = methodInfo.CreateDelegate<Func<TValue>>();
                    Volatile.Write(ref _invoker, invoker);
                }

                return invoker();
            }
        }

        [RequiresUnreferencedCode("Lazy TypeMap isn't supported for Trimmer scenarios")]
        private sealed class DelayedOptionalType(TypeNameUtf8 typeNameUtf8, RuntimeAssembly fallbackAssembly)
        {
            private Type? _type;
            private bool _resolved;

            public unsafe Type? GetOrLoadType()
            {
                if (!Volatile.Read(ref _resolved))
                {
                    Utf16SharedBuffer typeNameBuffer = new();
                    Type? loaded;
                    try
                    {
                        ConvertUtf8ToUtf16(new ReadOnlySpan<byte>(typeNameUtf8.Utf8TypeName, typeNameUtf8.Utf8TypeNameLen), out typeNameBuffer);
                        loaded = TypeNameResolver.GetTypeHelper(
                            typeNameBuffer.Buffer,
                            fallbackAssembly,
                            throwOnError: false,
                            requireAssemblyQualifiedName: false);
                    }
                    finally
                    {
                        typeNameBuffer.Dispose();
                    }

                    Volatile.Write(ref _type, loaded);
                    Volatile.Write(ref _resolved, true);
                    return loaded;
                }

                return Volatile.Read(ref _type);
            }
        }

        [RequiresUnreferencedCode("Lazy TypeMap isn't supported for Trimmer scenarios")]
        private sealed class LazyExternalValueDictionary<TValue> : LazyValueDictionaryBase<string, TValue>, IValueExternalTypeDictionary
        {
            private readonly Dictionary<string, DelayedMethod<TValue>> _entries = [];

            public override bool TryGetValue(string key, [MaybeNullWhen(false)] out TValue value)
            {
                ArgumentNullException.ThrowIfNull(key);

                if (!_entries.TryGetValue(key, out DelayedMethod<TValue>? method))
                {
                    value = default;
                    return false;
                }

                value = method.Invoke();
                return true;
            }

            public void Add(string key, IntPtr declaringTypeHandle, IntPtr methodHandle)
            {
                if (_entries.TryGetValue(key, out DelayedMethod<TValue>? existing))
                {
                    // Multiple [TypeMap] attributes with the same key on the same method express OR across trimTargets.
                    if (existing.MethodHandle == methodHandle && existing.DeclaringTypeHandle == declaringTypeHandle)
                    {
                        return;
                    }

                    ThrowHelper.ThrowAddingDuplicateWithKeyArgumentException(key);
                }

                _entries.Add(key, new DelayedMethod<TValue>(declaringTypeHandle, methodHandle));
            }
        }

        [RequiresUnreferencedCode("Lazy TypeMap isn't supported for Trimmer scenarios")]
        private sealed class LazyProxyValueDictionary<TValue> : LazyValueDictionaryBase<Type, TValue>, IValueProxyTypeDictionary
        {
            private static int ComputeHashCode(RuntimeType key)
                => Internal.VersionResilientHashCode.TypeHashCode(key);

            private static int ComputeHashCode(TypeName key)
                => Internal.VersionResilientHashCode.TypeHashCode(key);

            private readonly struct SourceMethodPair
            {
                public required DelayedOptionalType Source { get; init; }
                public required DelayedMethod<TValue> Method { get; init; }
            }

            private sealed class DelayedEntryCollection
            {
                public required SourceMethodPair First { get; init; }
                public List<SourceMethodPair>? Others { get; private set; }

                public void Add(SourceMethodPair entry)
                {
                    Others ??= [];
                    Others.Add(entry);
                }
            }

            private readonly Dictionary<int, DelayedEntryCollection> _entries = [];

            public override bool TryGetValue(Type key, [MaybeNullWhen(false)] out TValue value)
            {
                ArgumentNullException.ThrowIfNull(key);

                if (key is not RuntimeType rtType)
                {
                    throw new ArgumentException(SR.Argument_MustBeRuntimeType, nameof(key));
                }

                int hash = ComputeHashCode(rtType);
                if (_entries.TryGetValue(hash, out DelayedEntryCollection? bucket))
                {
                    DelayedMethod<TValue>? matched = null;
                    if (bucket.First.Source.GetOrLoadType() == key)
                    {
                        matched = bucket.First.Method;
                    }

                    if (bucket.Others is not null)
                    {
                        foreach (SourceMethodPair entry in bucket.Others)
                        {
                            if (entry.Source.GetOrLoadType() == key)
                            {
                                if (matched is null)
                                {
                                    matched = entry.Method;
                                }
                                else if (matched.MethodHandle != entry.Method.MethodHandle || matched.DeclaringTypeHandle != entry.Method.DeclaringTypeHandle)
                                {
                                    ThrowHelper.ThrowAddingDuplicateWithKeyArgumentException(key);
                                }
                            }
                        }
                    }

                    if (matched is not null)
                    {
                        value = matched.Invoke();
                        return true;
                    }
                }

                value = default;
                return false;
            }

            public void Add(
                TypeName parsedSourceTypeName,
                TypeNameUtf8 sourceTypeName,
                RuntimeAssembly fallbackAssembly,
                IntPtr declaringTypeHandle,
                IntPtr methodHandle)
            {
                int hash = ComputeHashCode(parsedSourceTypeName);
                SourceMethodPair pair = new()
                {
                    Source = new DelayedOptionalType(sourceTypeName, fallbackAssembly),
                    Method = new DelayedMethod<TValue>(declaringTypeHandle, methodHandle)
                };

                if (!_entries.TryGetValue(hash, out DelayedEntryCollection? bucket))
                {
                    _entries.Add(hash, new DelayedEntryCollection { First = pair });
                }
                else
                {
                    bucket.Add(pair);
                }
            }
        }
#endif
    }
}
