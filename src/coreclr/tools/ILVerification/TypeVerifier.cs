// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using ILVerify;
using Internal.TypeSystem;
using Internal.TypeSystem.Ecma;

namespace Internal.TypeVerifier
{
    internal sealed class TypeVerifier
    {
        private readonly EcmaModule _module;
        private readonly TypeDefinitionHandle _typeDefinitionHandle;
        private readonly ILVerifyTypeSystemContext _typeSystemContext;
        private readonly VerifierOptions _verifierOptions;

        public Action<VerifierError, object[]> ReportVerificationError
        {
            private get;
            set;
        }

        private void Invalid(VerifierError error, params object[] args)
        {
            ReportVerificationError(error, args);
        }

        public TypeVerifier(EcmaModule module, TypeDefinitionHandle typeDefinitionHandle, ILVerifyTypeSystemContext typeSystemContext, VerifierOptions verifierOptions)
        {
            _module = module;
            _typeDefinitionHandle = typeDefinitionHandle;
            _typeSystemContext = typeSystemContext;
            _verifierOptions = verifierOptions;
        }

        public void Verify()
        {
            VerifyBaseType();

            HashSet<MethodDesc> invalidMethodImplDeclarations = VerifyMethodImpls();
            VerifyInterfaces(invalidMethodImplDeclarations);
        }

        private void VerifyBaseType()
        {
            TypeDefinition typeDefinition = _module.MetadataReader.GetTypeDefinition(_typeDefinitionHandle);
            EcmaType type = _module.GetType(_typeDefinitionHandle);
            EntityHandle baseType = typeDefinition.BaseType;
            if (baseType.IsNil)
            {
                if (!type.IsObject && !type.IsModuleType && !type.IsInterface)
                {
                    Invalid(VerifierError.InvalidBaseType, Format(type), Format(baseType));
                    return;
                }
            }
            else
            {
                TypeDesc resolvedBaseType = _module.GetType(baseType);

                if (resolvedBaseType.IsValueType ||
                    resolvedBaseType.IsInterface ||
                    !resolvedBaseType.IsDefType)
                {
                    Invalid(VerifierError.InvalidBaseType, Format(type), Format(baseType));
                }
            }
        }

        private HashSet<MethodDesc> VerifyMethodImpls()
        {
            MetadataReader reader = _module.MetadataReader;
            TypeDefinition typeDefinition = reader.GetTypeDefinition(_typeDefinitionHandle);
            HashSet<MethodDesc> invalidDeclarations = null;

            foreach (MethodImplementationHandle handle in typeDefinition.GetMethodImplementations())
            {
                MethodImplementation methodImpl = reader.GetMethodImplementation(handle);
                MethodDesc declaration = _module.GetMethod(methodImpl.MethodDeclaration);
                MethodDesc body = _module.GetMethod(methodImpl.MethodBody);

                if (!VerifyMethodImpl(declaration, body))
                {
                    invalidDeclarations ??= new HashSet<MethodDesc>();
                    invalidDeclarations.Add(declaration);
                }
            }

            return invalidDeclarations;
        }

        private void VerifyInterfaces(HashSet<MethodDesc> invalidMethodImplDeclarations)
        {
            TypeDefinition typeDefinition = _module.MetadataReader.GetTypeDefinition(_typeDefinitionHandle);
            EcmaType type = _module.GetType(_typeDefinitionHandle);

            // Read the metadata bit directly to avoid resolving an invalid base type.
            if ((typeDefinition.Attributes & System.Reflection.TypeAttributes.Interface) != 0)
            {
                return;
            }

            InterfaceImplementationHandleCollection interfaceHandles = typeDefinition.GetInterfaceImplementations();
            int count = interfaceHandles.Count;
            if (count == 0)
            {
                return;
            }

            // Look for duplicates and prepare distinct list of implemented interfaces to avoid
            // subsequent error duplication
            List<InterfaceMetadataObjects> implementedInterfaces = new List<InterfaceMetadataObjects>();
            foreach (InterfaceImplementationHandle interfaceHandle in interfaceHandles)
            {
                InterfaceImplementation interfaceImplementation = _module.MetadataReader.GetInterfaceImplementation(interfaceHandle);
                TypeDesc interfaceTypeDesc = _module.GetType(interfaceImplementation.Interface) as TypeDesc;
                if (interfaceTypeDesc == null)
                {
                    ThrowHelper.ThrowTypeLoadException(ExceptionStringID.ClassLoadBadFormat, type);
                }

                InterfaceMetadataObjects imo = new InterfaceMetadataObjects
                {
                    InterfaceType = interfaceTypeDesc,
                    InterfaceImplementation = interfaceImplementation
                };

                if (!implementedInterfaces.Contains(imo))
                {
                    implementedInterfaces.Add(imo);
                }
                else
                {
                    Invalid(VerifierError.InterfaceImplHasDuplicate, Format(type), Format(imo.InterfaceType, _module, imo.InterfaceImplementation));
                }
            }

            foreach (InterfaceMetadataObjects implementedInterface in implementedInterfaces)
            {
                if (!type.IsAbstract)
                {
                    // Look for missing method implementation
                    foreach (MethodDesc method in implementedInterface.InterfaceType.GetAllMethods())
                    {
                        if (!method.IsAbstract)
                        {
                            continue;
                        }

                        if (invalidMethodImplDeclarations is not null && invalidMethodImplDeclarations.Contains(method))
                        {
                            continue;
                        }

                        MethodDesc resolvedMethod = method.Signature.IsStatic ?
                            type.ResolveInterfaceMethodToStaticVirtualMethodOnType(method) :
                            type.ResolveInterfaceMethodTarget(method);

                        if (resolvedMethod is null)
                        {
                            type.ResolveInterfaceMethodToDefaultImplementationOnType(method, out resolvedMethod);
                        }

                        if (resolvedMethod is null)
                        {
                            Invalid(VerifierError.InterfaceMethodNotImplemented, Format(type), Format(implementedInterface.InterfaceType, _module, implementedInterface.InterfaceImplementation), Format(method));
                        }
                        else
                        {
                            VerifyMethodImpl(method, resolvedMethod);
                        }
                    }
                }
            }
        }

        private bool VerifyMethodImpl(MethodDesc declaration, MethodDesc body)
        {
            VerifierError error;
            if (body.Signature.IsStatic != declaration.Signature.IsStatic)
            {
                error = VerifierError.MethodImplStaticMismatch;
            }
            else if (!declaration.Signature.IsStatic && !body.IsVirtual)
            {
                error = VerifierError.MethodImplBodyNotVirtual;
            }
            else
            {
                return true;
            }

            Invalid(error, Format(body), Format(declaration));
            return false;
        }

        private string Format(TypeDesc type)
        {
            TypeDesc typeDefinition = type.GetTypeDefinition();
            if (_verifierOptions.IncludeMetadataTokensInErrorMessages && typeDefinition is EcmaType ecmaType)
            {
                EcmaModule module = (EcmaModule)ecmaType.Module;
                return string.Format("{0}([{1}]0x{2:X8})", type, module, module.MetadataReader.GetToken(ecmaType.Handle));
            }

            return type.ToString();
        }

        private string Format(EntityHandle handle)
        {
            if (handle.IsNil)
            {
                return "nil";
            }

            // Resolving invalid metadata can fail. Fall back to the handle kind and token
            // so the original verification error can still be reported.
            try
            {
                return Format(_module.GetType(handle));
            }
            catch (BadImageFormatException)
            {
            }
            catch (TypeSystemException)
            {
            }

            return _verifierOptions.IncludeMetadataTokensInErrorMessages ?
                string.Format("{0}([{1}]0x{2:X8})", handle.Kind, _module, _module.MetadataReader.GetToken(handle)) :
                handle.Kind.ToString();
        }

        private string Format(TypeDesc interfaceTypeDesc, EcmaModule module, InterfaceImplementation interfaceImplementation)
        {
            if (_verifierOptions.IncludeMetadataTokensInErrorMessages)
            {
                return string.Format("{0}([{1}]0x{2:X8})", interfaceTypeDesc, module, module.MetadataReader.GetToken(interfaceImplementation.Interface));
            }
            else
            {
                return interfaceTypeDesc.ToString();
            }
        }

        private string Format(MethodDesc methodDesc)
        {
            if (_verifierOptions.IncludeMetadataTokensInErrorMessages)
            {
                TypeDesc typeDesc = methodDesc.OwningType.GetTypeDefinition();
                EcmaModule module = (EcmaModule)((MetadataType)typeDesc).Module;

                return string.Format("{0}([{1}]0x{2:X8})", methodDesc, module, module.MetadataReader.GetToken(((EcmaMethod)methodDesc.GetTypicalMethodDefinition()).Handle));
            }
            else
            {
                return methodDesc.ToString();
            }
        }

        private sealed class InterfaceMetadataObjects : IEquatable<InterfaceMetadataObjects>
        {
            public TypeDesc InterfaceType { get; set; }
            public InterfaceImplementation InterfaceImplementation { get; set; }
            public bool Equals(InterfaceMetadataObjects other) => other is not null && other.InterfaceType == InterfaceType;

            public override bool Equals(object obj) => obj is InterfaceMetadataObjects other && Equals(other);

            public override int GetHashCode() => InterfaceType.GetHashCode();
        }
    }
}
