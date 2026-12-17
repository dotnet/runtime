// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text;

using Internal.NativeFormat;
using Internal.Reflection.Core.Execution;
using Internal.Runtime;
using Internal.Runtime.Augments;
using Internal.Runtime.CompilerServices;
using Internal.Runtime.TypeLoader;

namespace System.Runtime.InteropServices
{
    internal static class TypeMapLazyDictionary
    {
        public static IReadOnlyDictionary<string, Type> CreateExternalTypeMap(RuntimeType typeMapGroup)
        {
            RuntimeTypeHandle typeMapGroupHandle = typeMapGroup.TypeHandle;
            foreach (TypeManagerHandle module in RuntimeAugments.GetLoadedModules())
            {
                if (!TryGetNativeReaderForBlob(module, ReadyToRunSectionType.ExternalTypeMaps, out NativeReader externalTypeMapReader))
                {
                    continue;
                }
                NativeParser externalTypeMapParser = new NativeParser(externalTypeMapReader, 0);
                NativeHashtable externalTypeMapTable = new NativeHashtable(externalTypeMapParser);

                ExternalReferencesTable externalReferences = default;
                externalReferences.InitializeCommonFixupsTable(module);

                var lookup = externalTypeMapTable.Lookup(typeMapGroupHandle.GetHashCode());
                NativeParser entryParser;
                while (!(entryParser = lookup.GetNext()).IsNull)
                {
                    RuntimeTypeHandle foundTypeMapGroup = externalReferences.GetRuntimeTypeHandleFromIndex(entryParser.GetUnsigned());
                    if (!foundTypeMapGroup.Equals(typeMapGroupHandle))
                    {
                        continue;
                    }
                    bool isValid = entryParser.GetUnsigned() == 1;
                    if (!isValid)
                    {
                        unsafe
                        {
                            delegate*<void> exceptionStub = (delegate*<void>)externalReferences.GetFunctionPointerFromIndex(entryParser.GetUnsigned());
                            exceptionStub();
                            Debug.Fail("Expected exception stub to throw an exception.");
                            return null; // Should never reach here, as the exception stub should throw an exception.
                        }
                    }

                    return new ExternalTypeMapDictionary(new NativeHashtable(entryParser), externalReferences);
                }
            }

            throw ReflectionCoreExecution.ExecutionEnvironment.CreateMissingMetadataException(typeMapGroup);
        }

        public static IReadOnlyDictionary<Type, Type> CreateProxyTypeMap(RuntimeType typeMapGroup)
        {
            RuntimeTypeHandle typeMapGroupHandle = typeMapGroup.TypeHandle;
            foreach (TypeManagerHandle module in RuntimeAugments.GetLoadedModules())
            {
                if (!TryGetNativeReaderForBlob(module, ReadyToRunSectionType.ProxyTypeMaps, out NativeReader externalTypeMapReader))
                {
                    continue;
                }
                NativeParser externalTypeMapParser = new NativeParser(externalTypeMapReader, 0);
                NativeHashtable externalTypeMapTable = new NativeHashtable(externalTypeMapParser);

                ExternalReferencesTable externalReferences = default;
                externalReferences.InitializeCommonFixupsTable(module);

                var lookup = externalTypeMapTable.Lookup(typeMapGroupHandle.GetHashCode());
                NativeParser entryParser;
                while (!(entryParser = lookup.GetNext()).IsNull)
                {
                    RuntimeTypeHandle foundTypeMapGroup = externalReferences.GetRuntimeTypeHandleFromIndex(entryParser.GetUnsigned());
                    if (!foundTypeMapGroup.Equals(typeMapGroupHandle))
                    {
                        continue;
                    }
                    bool isValid = entryParser.GetUnsigned() == 1;
                    if (!isValid)
                    {
                        unsafe
                        {
                            delegate*<void> exceptionStub = (delegate*<void>)externalReferences.GetFunctionPointerFromIndex(entryParser.GetUnsigned());
                            exceptionStub();
                            Debug.Fail("Expected exception stub to throw an exception.");
                            return null; // Should never reach here, as the exception stub should throw an exception.
                        }
                    }

                    return new AssociatedTypeMapDictionary(new NativeHashtable(entryParser), externalReferences);
                }
            }

            throw ReflectionCoreExecution.ExecutionEnvironment.CreateMissingMetadataException(typeMapGroup);
        }

        // NoInlining keeps MethodTable.Of<...> inside Create*TypeMap so ILCompiler lowers the lookup as NecessaryTypeHandle
        // without constructing reflection metadata for TTypeMapTypeTarget.
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static unsafe IReadOnlyDictionary<string, TValue> CreateExternalTypeMap<TTypeMapTypeTarget, TValue>()
        {
            RuntimeTypeHandle targetHandle = new RuntimeTypeHandle(MethodTable.Of<TTypeMapTypeTarget>());
            RuntimeTypeHandle valueHandle = new RuntimeTypeHandle(MethodTable.Of<TValue>());
            NativeHashtable table = FindValueTypeMapTable(
                ReadyToRunSectionType.ValueExternalTypeMaps,
                targetHandle,
                valueHandle,
                out ExternalReferencesTable externalReferences,
                out IntPtr dataTable);
            return new ValueExternalTypeMapDictionary<TValue>(table, externalReferences, dataTable);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static unsafe IReadOnlyDictionary<Type, TValue> CreateProxyTypeMap<TTypeMapTypeTarget, TValue>()
        {
            RuntimeTypeHandle targetHandle = new RuntimeTypeHandle(MethodTable.Of<TTypeMapTypeTarget>());
            RuntimeTypeHandle valueHandle = new RuntimeTypeHandle(MethodTable.Of<TValue>());
            NativeHashtable table = FindValueTypeMapTable(
                ReadyToRunSectionType.ValueProxyTypeMaps,
                targetHandle,
                valueHandle,
                out ExternalReferencesTable externalReferences,
                out IntPtr dataTable);
            return new ValueAssociatedTypeMapDictionary<TValue>(table, externalReferences, dataTable);
        }

        private static int ComputeValueMapHashCode(RuntimeTypeHandle targetHandle, RuntimeTypeHandle valueHandle)
            => unchecked((targetHandle.GetHashCode() * 31) ^ valueHandle.GetHashCode());

        private static NativeHashtable FindValueTypeMapTable(
            ReadyToRunSectionType sectionType,
            RuntimeTypeHandle targetHandle,
            RuntimeTypeHandle valueHandle,
            out ExternalReferencesTable externalReferences,
            out IntPtr dataTable)
        {
            int lookupHash = ComputeValueMapHashCode(targetHandle, valueHandle);
            foreach (TypeManagerHandle module in RuntimeAugments.GetLoadedModules())
            {
                if (!TryGetNativeReaderForBlob(module, sectionType, out NativeReader reader))
                {
                    continue;
                }

                NativeParser mapParser = new NativeParser(reader, 0);
                NativeHashtable mapTable = new NativeHashtable(mapParser);

                externalReferences = default;
                externalReferences.InitializeCommonFixupsTable(module);

                var lookup = mapTable.Lookup(lookupHash);
                NativeParser entryParser;
                while (!(entryParser = lookup.GetNext()).IsNull)
                {
                    RuntimeTypeHandle foundTarget = externalReferences.GetRuntimeTypeHandleFromIndex(entryParser.GetUnsigned());
                    RuntimeTypeHandle foundValue = externalReferences.GetRuntimeTypeHandleFromIndex(entryParser.GetUnsigned());
                    if (!foundTarget.Equals(targetHandle) || !foundValue.Equals(valueHandle))
                    {
                        continue;
                    }

                    bool isValid = entryParser.GetUnsigned() == 1;
                    if (!isValid)
                    {
                        unsafe
                        {
                            delegate*<void> exceptionStub = (delegate*<void>)externalReferences.GetFunctionPointerFromIndex(entryParser.GetUnsigned());
                            exceptionStub();
                            Debug.Fail("Expected exception stub to throw an exception.");
                        }
                    }

                    uint dataTableIndexPlusOne = entryParser.GetUnsigned();
                    dataTable = dataTableIndexPlusOne == 0 ? IntPtr.Zero : externalReferences.GetIntPtrFromIndex(dataTableIndexPlusOne - 1);
                    return new NativeHashtable(entryParser);
                }
            }

            throw ReflectionCoreExecution.ExecutionEnvironment.CreateMissingMetadataException(Type.GetTypeFromHandle(targetHandle)!);
        }

        private static unsafe bool TryGetNativeReaderForBlob(TypeManagerHandle module, ReadyToRunSectionType sectionType, out NativeReader reader)
        {
            byte* pBlob = (byte*)RuntimeImports.RhGetModuleSection(module, sectionType, out int length);

            if (pBlob != null)
            {
                reader = new NativeReader(pBlob, (uint)length);
                return true;
            }

            reader = default;
            return false;
        }

        private abstract class TypeMapDictionaryBase<TKey> : IReadOnlyDictionary<TKey, Type>
        {
            public abstract Type this[TKey key] { get; }
            public abstract bool TryGetValue(TKey key, [MaybeNullWhen(false)] out Type value);
            // Not supported to avoid exposing TypeMap entries in a manner that
            // would violate invariants the Trimmer is attempting to enforce.
            public IEnumerable<TKey> Keys => throw new NotSupportedException();
            public IEnumerable<Type> Values => throw new NotSupportedException();
            public int Count => throw new NotSupportedException();
            public bool ContainsKey(TKey key) => throw new NotSupportedException();
            public IEnumerator<KeyValuePair<TKey, Type>> GetEnumerator() => throw new NotSupportedException();
            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }

        private sealed class ExternalTypeMapDictionary(NativeHashtable table, ExternalReferencesTable externalReferences) : TypeMapDictionaryBase<string>
        {
            public override Type this[string key]
            {
                get
                {
                    if (!TryGetValue(key, out Type? value))
                    {
                        ThrowHelper.ThrowKeyNotFoundException(key);
                    }
                    return value;
                }
            }

            public override  bool TryGetValue(string key, [MaybeNullWhen(false)] out Type value)
            {
                var lookup = table.Lookup(TypeHashingAlgorithms.ComputeNameHashCode(key));
                NativeParser entryParser;
                while (!(entryParser = lookup.GetNext()).IsNull)
                {
                    if (entryParser.StringEquals(key))
                    {
                        entryParser.SkipString();
                        RuntimeTypeHandle typeHandle = externalReferences.GetRuntimeTypeHandleFromIndex(entryParser.GetUnsigned());
                        value = Type.GetTypeFromHandle(typeHandle)!;
                        return true;
                    }
                }
                value = null;
                return false;
            }
        }

        private sealed class AssociatedTypeMapDictionary(NativeHashtable table, ExternalReferencesTable externalReferences) : TypeMapDictionaryBase<Type>
        {
            public override Type this[Type key]
            {
                get
                {
                    if (!TryGetValue(key, out Type? value))
                    {
                        ThrowHelper.ThrowKeyNotFoundException(key);
                    }
                    return value;
                }
            }

            public override bool TryGetValue(Type key, [MaybeNullWhen(false)] out Type value)
            {
                RuntimeTypeHandle handle = key.TypeHandle;
                if (handle.IsNull)
                {
                    value = null;
                    return false;
                }

                var lookup = table.Lookup(handle.GetHashCode());
                NativeParser entryParser;
                while (!(entryParser = lookup.GetNext()).IsNull)
                {
                    RuntimeTypeHandle foundHandle = externalReferences.GetRuntimeTypeHandleFromIndex(entryParser.GetUnsigned());
                    if (foundHandle.Equals(handle))
                    {
                        RuntimeTypeHandle targetHandle = externalReferences.GetRuntimeTypeHandleFromIndex(entryParser.GetUnsigned());
                        value = Type.GetTypeFromHandle(targetHandle)!;
                        return true;
                    }
                }
                value = null;
                return false;
            }
        }

        private abstract class ValueTypeMapDictionaryBase<TKey, TValue>(ExternalReferencesTable externalReferences, IntPtr dataTable)
            : IReadOnlyDictionary<TKey, TValue>
        {
            private const uint ValueKindMask = 1;
            private const uint ValueKindData = 0;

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

            protected unsafe void ReadEntryValue(uint encodedData, out TValue value)
            {
                if ((encodedData & ValueKindMask) == ValueKindData)
                {
                    value = Unsafe.ReadUnaligned<TValue>((byte*)dataTable + (nuint)(encodedData >> 1) * (nuint)Unsafe.SizeOf<TValue>());
                    return;
                }

                IntPtr fnPtr = externalReferences.GetFunctionPointerFromIndex(encodedData >> 1);
                value = ((delegate*<TValue>)fnPtr)();
            }

            public IEnumerable<TKey> Keys => throw new NotSupportedException();
            public IEnumerable<TValue> Values => throw new NotSupportedException();
            public int Count => throw new NotSupportedException();
            public bool ContainsKey(TKey key) => throw new NotSupportedException();
            public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator() => throw new NotSupportedException();
            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }

        private sealed class ValueExternalTypeMapDictionary<TValue>(NativeHashtable table, ExternalReferencesTable externalReferences, IntPtr dataTable)
            : ValueTypeMapDictionaryBase<string, TValue>(externalReferences, dataTable)
        {
            public override bool TryGetValue(string key, [MaybeNullWhen(false)] out TValue value)
            {
                ArgumentNullException.ThrowIfNull(key);

                var lookup = table.Lookup(TypeHashingAlgorithms.ComputeNameHashCode(key));
                NativeParser entryParser;
                while (!(entryParser = lookup.GetNext()).IsNull)
                {
                    if (entryParser.StringEquals(key))
                    {
                        entryParser.SkipString();
                        ReadEntryValue(entryParser.GetUnsigned(), out value);
                        return true;
                    }
                }

                value = default;
                return false;
            }
        }

        private sealed class ValueAssociatedTypeMapDictionary<TValue>(NativeHashtable table, ExternalReferencesTable externalReferences, IntPtr dataTable)
            : ValueTypeMapDictionaryBase<Type, TValue>(externalReferences, dataTable)
        {
            private readonly ExternalReferencesTable _externalReferences = externalReferences;

            public override bool TryGetValue(Type key, [MaybeNullWhen(false)] out TValue value)
            {
                ArgumentNullException.ThrowIfNull(key);

                RuntimeTypeHandle handle = key.TypeHandle;
                if (!handle.IsNull)
                {
                    var lookup = table.Lookup(handle.GetHashCode());
                    NativeParser entryParser;
                    while (!(entryParser = lookup.GetNext()).IsNull)
                    {
                        RuntimeTypeHandle foundHandle = _externalReferences.GetRuntimeTypeHandleFromIndex(entryParser.GetUnsigned());
                        if (foundHandle.Equals(handle))
                        {
                            ReadEntryValue(entryParser.GetUnsigned(), out value);
                            return true;
                        }
                    }
                }

                value = default;
                return false;
            }
        }
    }
}
