// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Internal.TypeSystem;

namespace Internal.Runtime.TypeLoader
{
    /// <summary>
    /// Computes interfaces of single dimensional arrays from the interface map shared by all arrays.
    /// Generic interfaces in the shared map are definitions that get instantiated over the element type.
    /// </summary>
    internal sealed class ArrayRuntimeInterfacesAlgorithm : RuntimeInterfacesAlgorithm
    {
        public override unsafe DefType[] ComputeRuntimeInterfaces(TypeDesc type)
        {
            TypeSystemContext context = type.Context;
            Instantiation elementInstantiation = new Instantiation(((ArrayType)type).ElementType);

            MethodTable* pArrayType = typeof(object[]).TypeHandle.ToEETypePtr();
            MethodTable** interfaceMap = pArrayType->InterfaceMap;
            DefType[] interfaces = new DefType[pArrayType->NumInterfaces];
            for (int i = 0; i < interfaces.Length; i++)
            {
                MethodTable* pInterface = interfaceMap[i];
                DefType interfaceType = (DefType)context.ResolveRuntimeTypeHandle(pInterface->ToRuntimeTypeHandle());
                if (pInterface->IsGenericTypeDefinition)
                    interfaceType = context.ResolveGenericInstantiation(interfaceType, elementInstantiation);

                interfaces[i] = interfaceType;
            }

            return interfaces;
        }
    }
}
