// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics;

using Internal.Runtime.Augments;
using Internal.TypeSystem;

namespace Internal.Runtime.TypeLoader
{
    /// <summary>
    /// Gets interface information from a runtime type handle without consulting metadata.
    /// </summary>
    internal class NoMetadataRuntimeInterfacesAlgorithm : RuntimeInterfacesAlgorithm
    {
        public override DefType[] ComputeRuntimeInterfaces(TypeDesc type)
        {
            ArrayType arrayType = type as ArrayType;
            Debug.Assert(arrayType is null || (arrayType.IsSzArray && !arrayType.ElementType.IsPointer && !arrayType.ElementType.IsFunctionPointer));

            // Read the full shared map from object[]; its generic entries are definitions.
            RuntimeTypeHandle mapType = arrayType is null ? type.RuntimeTypeHandle : typeof(object[]).TypeHandle;
            Instantiation elementInstantiation = arrayType is null ? default : new Instantiation(arrayType.ElementType);
            TypeSystemContext context = type.Context;
            int numInterfaces = RuntimeAugments.GetInterfaceCount(mapType);
            DefType[] interfaces = new DefType[numInterfaces];
            for (int i = 0; i < numInterfaces; i++)
            {
                RuntimeTypeHandle interfaceHandle = RuntimeAugments.GetInterface(mapType, i);
                DefType interfaceType = (DefType)context.ResolveRuntimeTypeHandle(interfaceHandle);
                if (arrayType is not null && RuntimeAugments.IsGenericTypeDefinition(interfaceHandle))
                    interfaceType = context.ResolveGenericInstantiation(interfaceType, elementInstantiation);

                interfaces[i] = interfaceType;
            }

            return interfaces;
        }
    }
}
