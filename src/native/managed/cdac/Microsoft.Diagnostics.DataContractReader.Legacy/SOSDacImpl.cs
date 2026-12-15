// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices.Marshalling;
using System.Text;

using Microsoft.Diagnostics.DataContractReader;
using Microsoft.Diagnostics.DataContractReader.Contracts;
using Microsoft.Diagnostics.DataContractReader.Contracts.Extensions;
using Microsoft.Diagnostics.DataContractReader.Contracts.StackWalkHelpers;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Threading;

namespace Microsoft.Diagnostics.DataContractReader.Legacy;

/// <summary>
/// Implementation of ISOSDacInterface* interfaces intended to be passed out to consumers
/// interacting with the DAC via those COM interfaces.
/// </summary>
/// <remarks>
/// Functions on <see cref="ISOSDacInterface"/> are defined with PreserveSig. Target and Contracts
/// throw on errors. Implementations in this class should wrap logic in a try-catch and return the
/// corresponding error code.
/// </remarks>
[GeneratedComClass]
public sealed unsafe partial class SOSDacImpl
    : ISOSDacInterface, ISOSDacInterface2, ISOSDacInterface3, ISOSDacInterface4, ISOSDacInterface5,
      ISOSDacInterface6, ISOSDacInterface7, ISOSDacInterface8, ISOSDacInterface9, ISOSDacInterface10,
      ISOSDacInterface11, ISOSDacInterface12, ISOSDacInterface13, ISOSDacInterface14, ISOSDacInterface15,
      ISOSDacInterface16, ISOSDacInterface17, ISOSDacInterface18, ISOSDacInterface19
{
    private const uint DefaultAppDomainId = 1;

    private readonly Lock _apiLock;
    private readonly Target _target;

    private readonly ulong _rcwMask = 1UL;

    // The native DAC owns the cDAC host and passes itself here. Keep the wrapper rooted for
    // the lifetime of this object even when release builds do not use it for comparisons.
#pragma warning disable CS0414 // Assigned to keep the legacy DAC wrapper rooted for lifetime management.
    private readonly object? _legacyLifetime;
#pragma warning restore CS0414

    private readonly ISOSDacInterface? _legacyImpl;
    private readonly ISOSDacInterface13? _legacyImpl13;
    private readonly IXCLRDataProcess? _legacyProcess;

#if DEBUG
    private readonly ISOSDacInterface2? _legacyImpl2;
    private readonly ISOSDacInterface3? _legacyImpl3;
    private readonly ISOSDacInterface4? _legacyImpl4;
    private readonly ISOSDacInterface5? _legacyImpl5;
    private readonly ISOSDacInterface6? _legacyImpl6;
    private readonly ISOSDacInterface7? _legacyImpl7;
    private readonly ISOSDacInterface8? _legacyImpl8;
    private readonly ISOSDacInterface9? _legacyImpl9;
    private readonly ISOSDacInterface10? _legacyImpl10;
    private readonly ISOSDacInterface11? _legacyImpl11;
    private readonly ISOSDacInterface12? _legacyImpl12;
    private readonly ISOSDacInterface14? _legacyImpl14;
    private readonly ISOSDacInterface15? _legacyImpl15;
    private readonly ISOSDacInterface16? _legacyImpl16;
    private readonly IXCLRDataProcess2? _legacyProcess2;
#endif

    public SOSDacImpl(Target target, object? legacyObj, Lock apiLock)
    {
        _apiLock = apiLock;
        _target = target;
        _legacyLifetime = legacyObj;

#if DEBUG
        // Get all the interfaces used to compare cDAC behavior with the legacy DAC.
        _legacyImpl = legacyObj as ISOSDacInterface;
        _legacyImpl2 = legacyObj as ISOSDacInterface2;
        _legacyImpl3 = legacyObj as ISOSDacInterface3;
        _legacyImpl4 = legacyObj as ISOSDacInterface4;
        _legacyImpl5 = legacyObj as ISOSDacInterface5;
        _legacyImpl6 = legacyObj as ISOSDacInterface6;
        _legacyImpl7 = legacyObj as ISOSDacInterface7;
        _legacyImpl8 = legacyObj as ISOSDacInterface8;
        _legacyImpl9 = legacyObj as ISOSDacInterface9;
        _legacyImpl10 = legacyObj as ISOSDacInterface10;
        _legacyImpl11 = legacyObj as ISOSDacInterface11;
        _legacyImpl12 = legacyObj as ISOSDacInterface12;
        _legacyImpl13 = legacyObj as ISOSDacInterface13;
        _legacyImpl14 = legacyObj as ISOSDacInterface14;
        _legacyImpl15 = legacyObj as ISOSDacInterface15;
        _legacyImpl16 = legacyObj as ISOSDacInterface16;

        _legacyProcess = legacyObj as IXCLRDataProcess;
        _legacyProcess2 = legacyObj as IXCLRDataProcess2;
#else
        _legacyImpl = null;
        _legacyImpl13 = null;
        _legacyProcess = null;
#endif
    }

    #region ISOSDacInterface
    int ISOSDacInterface.GetAppDomainConfigFile(ClrDataAddress appDomain, int count, Span<char> configFile, DacNullableByRef<uint> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        // Method is not supported on CoreCLR
        int hr = HResults.E_FAIL;

#if DEBUG
        if (_legacyImpl is not null)
        {
            int hrLocal = _legacyImpl.GetAppDomainConfigFile(appDomain, count, configFile, pNeeded);
            Debug.ValidateHResult(hr, hrLocal);
        }
#endif

        return hr;
    }

    // addr is ignored, only one AppDomain exists in CoreCLR.
    int ISOSDacInterface.GetAppDomainData(ClrDataAddress addr, DacNullableByRef<DacpAppDomainData> data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            ref DacpAppDomainData d = ref data.Value;
            d = default;
            Contracts.ILoader loader = _target.Contracts.Loader;
            TargetPointer appDomain = loader.GetAppDomain();
            if (appDomain == TargetPointer.Null)
                throw new InvalidOperationException();

            d.AppDomainPtr = appDomain.ToClrDataAddress(_target);
            TargetPointer globalLoaderAllocator = loader.GetGlobalLoaderAllocator();
            d.pHighFrequencyHeap = loader.GetHighFrequencyHeap(globalLoaderAllocator).ToClrDataAddress(_target);
            d.pLowFrequencyHeap = loader.GetLowFrequencyHeap(globalLoaderAllocator).ToClrDataAddress(_target);
            d.appDomainStage = DacpAppDomainDataStage.STAGE_OPEN;

            d.dwId = DefaultAppDomainId;

            IEnumerable<Contracts.ModuleHandle> modules = loader.GetModuleHandles(
                appDomain,
                AssemblyIterationFlags.IncludeLoading |
                AssemblyIterationFlags.IncludeLoaded |
                AssemblyIterationFlags.IncludeExecution);

            foreach (Contracts.ModuleHandle module in modules)
            {
                if (loader.IsAssemblyLoaded(module))
                {
                    d.AssemblyCount++;
                }
            }

            IEnumerable<Contracts.ModuleHandle> failedModules = loader.GetModuleHandles(
                appDomain,
                AssemblyIterationFlags.IncludeFailedToLoad);
            d.FailedAssemblyCount = failedModules.Count();
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl is not null)
        {
            DacpAppDomainData dataLocal = default;
            int hrLocal = _legacyImpl.GetAppDomainData(addr, new(ref dataLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                ref DacpAppDomainData d = ref data.Value;
                Debug.Assert(d.AppDomainPtr == dataLocal.AppDomainPtr);
                Debug.Assert(d.pHighFrequencyHeap == dataLocal.pHighFrequencyHeap);
                Debug.Assert(d.pLowFrequencyHeap == dataLocal.pLowFrequencyHeap);
                Debug.Assert(d.pStubHeap == dataLocal.pStubHeap);
                Debug.Assert(d.DomainLocalBlock == dataLocal.DomainLocalBlock);
                Debug.Assert(d.pDomainLocalModules == dataLocal.pDomainLocalModules);
                Debug.Assert(d.dwId == dataLocal.dwId);
                Debug.Assert(d.appDomainStage == dataLocal.appDomainStage);
                Debug.Assert(d.AssemblyCount == dataLocal.AssemblyCount);
                Debug.Assert(d.FailedAssemblyCount == dataLocal.FailedAssemblyCount);
            }
        }
#endif
        return hr;

    }
    int ISOSDacInterface.GetAppDomainList(uint count, [In, MarshalUsing(CountElementName = "count"), Out] ClrDataAddress[] values, DacNullableByRef<uint> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            uint i = 0;
            TargetPointer appDomain = _target.Contracts.Loader.GetAppDomain();

            if (appDomain != TargetPointer.Null && values.Length > 0)
            {
                values[0] = appDomain.ToClrDataAddress(_target);
                i = 1;
            }

            pNeeded.TrySet(i);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl is not null)
        {
            ClrDataAddress[] valuesLocal = new ClrDataAddress[count];
            uint neededLocal = 0;
            int hrLocal = _legacyImpl.GetAppDomainList(count, valuesLocal, new(ref neededLocal));
            Debug.ValidateHResult(hr, hrLocal);
            Debug.Assert(pNeeded.IsNullRef || pNeeded.Value == neededLocal);
            if (values is not null && values.Length > 0 && valuesLocal.Length > 0)
            {
                Debug.Assert(values[0] == valuesLocal[0], $"cDAC: {values[0]:x}, DAC: {valuesLocal[0]:x}");
            }
        }
#endif
        return hr;
    }
    // addr is ignored -- only one AppDomain exists in CoreCLR.
    int ISOSDacInterface.GetAppDomainName(ClrDataAddress addr, uint count, Span<char> name, DacNullableByRef<uint> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            ILoader loader = _target.Contracts.Loader;

            string? friendlyName = null;
            try
            {
                friendlyName = loader.GetAppDomainFriendlyName();
            }
            catch (VirtualReadException)
            {
                // The FriendlyName field is a PTR_CWSTR (pointer to wide char string).
                // ReadUtf16String throws VirtualReadException when the pointer targets
                // unreadable memory (e.g. the name is not yet set during early init).
                // The native DAC handles this via PTR_AppDomain->m_friendlyName.IsValid()
                // and falls through to return an empty string. Match that behavior here.
            }

            if (friendlyName is null || friendlyName.Length == 0)
            {
                pNeeded.TrySet(1);
                if (!name.IsNull() && count > 0)
                {
                    name[0] = '\0';
                }
            }
            else
            {
                pNeeded.TrySet((uint)(friendlyName.Length + 1));

                if (!name.IsNull() && count > 0)
                {
                    OutputBufferHelpers.CopyStringToBuffer(name, pNeeded, friendlyName);
                }
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl is not null)
        {
            uint neededLocal = 0;
            char[] nameLocal = new char[count];
            int hrLocal = _legacyImpl.GetAppDomainName(addr, count, nameLocal, new(ref neededLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pNeeded.IsNullRef || pNeeded.Value == neededLocal);
                Debug.Assert(name.IsNull() || new ReadOnlySpan<char>(nameLocal, 0, (int)neededLocal - 1).SequenceEqual(name.Slice(0, name.IndexOf('\0'))));
            }
        }
#endif
        return hr;
    }
    int ISOSDacInterface.GetAppDomainStoreData(DacNullableByRef<DacpAppDomainStoreData> data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            ref DacpAppDomainStoreData appDomainStoreData = ref data.Value;
            appDomainStoreData.sharedDomain = 0;
            appDomainStoreData.systemDomain = 0;
            TargetPointer defaultAppDomain = _target.Contracts.Loader.GetAppDomain();
            appDomainStoreData.DomainCount = defaultAppDomain != TargetPointer.Null ? 1 : 0;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        {
            if (_legacyImpl is not null)
            {
                DacpAppDomainStoreData dataLocal = default;
                int hrLocal = _legacyImpl.GetAppDomainStoreData(new(ref dataLocal));
                Debug.ValidateHResult(hr, hrLocal);
                if (hr == HResults.S_OK)
                {
                    ref DacpAppDomainStoreData appDomainStoreData = ref data.Value;
                    Debug.Assert(appDomainStoreData.sharedDomain == dataLocal.sharedDomain, $"cDAC: {appDomainStoreData.sharedDomain:x}, DAC: {dataLocal.sharedDomain:x}");
                    Debug.Assert(appDomainStoreData.systemDomain == dataLocal.systemDomain, $"cDAC: {appDomainStoreData.systemDomain:x}, DAC: {dataLocal.systemDomain:x}");
                    Debug.Assert(appDomainStoreData.DomainCount == dataLocal.DomainCount, $"cDAC: {appDomainStoreData.DomainCount}, DAC: {dataLocal.DomainCount}");
                }
            }
        }
#endif
        return hr;
    }
    int ISOSDacInterface.GetApplicationBase(ClrDataAddress appDomain, int count, Span<char> appBase, DacNullableByRef<uint> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        // Method is not supported on CoreCLR
        int hr = HResults.E_FAIL;

#if DEBUG
        if (_legacyImpl is not null)
        {
            int hrLocal = _legacyImpl.GetApplicationBase(appDomain, count, appBase, pNeeded);
            Debug.ValidateHResult(hr, hrLocal);
        }
#endif

        return hr;
    }

    int ISOSDacInterface.GetAssemblyData(ClrDataAddress domain, ClrDataAddress assembly, DacNullableByRef<DacpAssemblyData> data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;

        try
        {
            if (assembly == 0 && domain == 0)
                throw new ArgumentException();

            // Zero out data structure
            ref DacpAssemblyData d = ref data.Value;
            d = default;

            d.AssemblyPtr = assembly;
            d.DomainPtr = domain;

            TargetPointer defaultAppDomain = _target.Contracts.Loader.GetAppDomain();
            d.ParentDomain = defaultAppDomain.ToClrDataAddress(_target);

            ILoader loader = _target.Contracts.Loader;
            Contracts.ModuleHandle moduleHandle = loader.GetModuleHandleFromAssemblyPtr(assembly.ToTargetPointer(_target));
            d.isDynamic = loader.IsDynamic(moduleHandle) ? 1 : 0;

            // The DAC increments ModuleCount to 1 if assembly->GetModule() is valid,
            // the cDAC assumes that all assemblies will have a module and the above logic relies on that.
            // Therefore we always set ModuleCount to 1.
            d.ModuleCount = 1;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            DacpAssemblyData dataLocal = default;
            int hrLocal = _legacyImpl.GetAssemblyData(domain, assembly, new(ref dataLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                ref DacpAssemblyData d = ref data.Value;
                Debug.Assert(d.AssemblyPtr == dataLocal.AssemblyPtr, $"cDAC: {d.AssemblyPtr:x}, DAC: {dataLocal.AssemblyPtr:x}");
                Debug.Assert(d.ClassLoader == dataLocal.ClassLoader, $"cDAC: {d.ClassLoader:x}, DAC: {dataLocal.ClassLoader:x}");
                Debug.Assert(d.ParentDomain == dataLocal.ParentDomain, $"cDAC: {d.ParentDomain:x}, DAC: {dataLocal.ParentDomain:x}");
                Debug.Assert(d.DomainPtr == dataLocal.DomainPtr, $"cDAC: {d.DomainPtr:x}, DAC: {dataLocal.DomainPtr:x}");
                Debug.Assert(d.AssemblySecDesc == dataLocal.AssemblySecDesc, $"cDAC: {d.AssemblySecDesc:x}, DAC: {dataLocal.AssemblySecDesc:x}");
                Debug.Assert(d.isDynamic == dataLocal.isDynamic, $"cDAC: {d.isDynamic}, DAC: {dataLocal.isDynamic}");
                Debug.Assert(d.ModuleCount == dataLocal.ModuleCount, $"cDAC: {d.ModuleCount}, DAC: {dataLocal.ModuleCount}");
                Debug.Assert(d.LoadContext == dataLocal.LoadContext, $"cDAC: {d.LoadContext:x}, DAC: {dataLocal.LoadContext:x}");
                Debug.Assert(d.isDomainNeutral == dataLocal.isDomainNeutral, $"cDAC: {d.isDomainNeutral}, DAC: {dataLocal.isDomainNeutral}");
                Debug.Assert(d.dwLocationFlags == dataLocal.dwLocationFlags, $"cDAC: {d.dwLocationFlags:x}, DAC: {dataLocal.dwLocationFlags:x}");
            }
        }
#endif

        return hr;
    }

    // addr is ignored, only one AppDomain exists in CoreCLR.
    int ISOSDacInterface.GetAssemblyList(ClrDataAddress addr, int count, [In, MarshalUsing(CountElementName = "count"), Out] ClrDataAddress[]? values, DacNullableByRef<int> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;

        try
        {
            ILoader loader = _target.Contracts.Loader;
            TargetPointer appDomain = loader.GetAppDomain();
            if (appDomain == TargetPointer.Null)
                throw new InvalidOperationException();

            List<Contracts.ModuleHandle> modules = loader.GetModuleHandles(
                appDomain,
                AssemblyIterationFlags.IncludeLoading |
                AssemblyIterationFlags.IncludeLoaded |
                AssemblyIterationFlags.IncludeExecution).ToList();

            int n = 0; // number of Assemblies that will be returned
            if (values is not null)
            {
                for (int i = 0; i < modules.Count && n < count; i++)
                {
                    Contracts.ModuleHandle module = modules[i];
                    if (loader.IsAssemblyLoaded(module))
                    {
                        values[n++] = loader.GetAssembly(module).ToClrDataAddress(_target);
                    }
                }
            }
            else
            {
                for (int i = 0; i < modules.Count; i++)
                {
                    Contracts.ModuleHandle module = modules[i];
                    if (loader.IsAssemblyLoaded(module))
                    {
                        n++;
                    }
                }
            }

            pNeeded.TrySet(n);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            ClrDataAddress[]? valuesLocal = values != null ? new ClrDataAddress[count] : null;
            int neededLocal = 0;
            int hrLocal = _legacyImpl.GetAssemblyList(addr, count, valuesLocal, new(ref neededLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pNeeded.IsNullRef || pNeeded.Value == neededLocal);
                if (values is not null)
                {
                    // in theory, these don't need to be in the same order, but for consistency it is
                    // easiest for consumers and verification if the DAC and cDAC return the same order
                    for (int i = 0; i < neededLocal; i++)
                    {
                        Debug.Assert(values[i] == valuesLocal![i], $"cDAC: {values[i]:x}, DAC: {valuesLocal[i]:x}");
                    }
                }
            }
        }
#endif

        return hr;
    }
    int ISOSDacInterface.GetAssemblyLocation(ClrDataAddress assembly, int count, Span<char> location, DacNullableByRef<uint> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }
    int ISOSDacInterface.GetAssemblyModuleList(ClrDataAddress assembly, uint count, [In, MarshalUsing(CountElementName = "count"), Out] ClrDataAddress[]? modules, DacNullableByRef<uint> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (assembly == 0)
                throw new ArgumentException();
            if (modules is not null && modules.Length > 0 && count > 0)
            {
                TargetPointer addr = assembly.ToTargetPointer(_target);
                Contracts.ILoader loader = _target.Contracts.Loader;
                Contracts.ModuleHandle handle = loader.GetModuleHandleFromAssemblyPtr(addr);
                TargetPointer modulePointer = loader.GetModule(handle);
                modules[0] = modulePointer.ToClrDataAddress(_target);
            }

            pNeeded.TrySet(1);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            ClrDataAddress[] modulesLocal = new ClrDataAddress[count];
            uint neededLocal = 0;
            int hrLocal = _legacyImpl.GetAssemblyModuleList(assembly, count, modulesLocal, new(ref neededLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pNeeded.IsNullRef || pNeeded.Value == neededLocal);
                if (modules is not null && modules.Length > 0)
                {
                    Debug.Assert(modules[0] == modulesLocal[0], $"cDAC: {modules[0]:x}, DAC: {modulesLocal[0]:x}");
                }
            }
        }
#endif
        return hr;

    }
    int ISOSDacInterface.GetAssemblyName(ClrDataAddress assembly, uint count, Span<char> name, DacNullableByRef<uint> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (!name.IsNull() && count > 0)
                name[0] = '\0';
            Contracts.ILoader contract = _target.Contracts.Loader;
            Contracts.ModuleHandle handle = contract.GetModuleHandleFromAssemblyPtr(assembly.ToTargetPointer(_target));
            string path = contract.GetPath(handle);

            // Return not implemented for empty paths for non-reflection emit assemblies (for example, loaded from memory)
            if (string.IsNullOrEmpty(path))
            {
                Contracts.ModuleFlags flags = contract.GetFlags(handle);
                if (!flags.HasFlag(Contracts.ModuleFlags.ReflectionEmit))
                    hr = HResults.E_NOTIMPL;
                else
                    hr = HResults.E_FAIL;
            }

            OutputBufferHelpers.CopyStringToBuffer(name, pNeeded, path);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            char[] fileNameLocal = new char[count];
            uint neededLocal = 0;
            int hrLocal = _legacyImpl.GetAssemblyName(assembly, count, fileNameLocal, new(ref neededLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pNeeded.IsNullRef || pNeeded.Value == neededLocal);
                Debug.Assert(name.IsNull() || new ReadOnlySpan<char>(fileNameLocal, 0, (int)neededLocal - 1).SequenceEqual(name.Slice(0, name.IndexOf('\0'))));
            }
        }
#endif
        return hr;
    }
    int ISOSDacInterface.GetCCWData(ClrDataAddress ccw, DacNullableByRef<DacpCCWData> data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (ccw == 0 || data.IsNullRef)
                throw new ArgumentException();

            ref DacpCCWData d = ref data.Value;
            d = default;
            Contracts.IBuiltInCOM contract = _target.Contracts.BuiltInCOM;
            // Try to resolve as a COM interface pointer; if not recognised, treat as a direct CCW pointer.
            TargetPointer ccwPtr = contract.GetCCWFromInterfacePointer(ccw.ToTargetPointer(_target));
            if (ccwPtr == TargetPointer.Null)
                ccwPtr = ccw.ToTargetPointer(_target);

            // Navigate to the start wrapper, mirroring DACGetCCWFromAddress.
            ccwPtr = contract.GetStartWrapper(ccwPtr);

            SimpleComCallWrapperData sccwData = contract.GetSimpleComCallWrapperData(ccwPtr);
            int refCount = (int)sccwData.RefCount;

            d.outerIUnknown = sccwData.OuterIUnknown.ToClrDataAddress(_target);
            TargetPointer handle = contract.GetObjectHandle(ccwPtr);
            d.handle = handle.ToClrDataAddress(_target);
            if (handle != TargetPointer.Null)
            {
                d.managedObject = _target.ReadPointer(handle).ToClrDataAddress(_target);
            }
            d.ccwAddress = ccwPtr.ToClrDataAddress(_target);
            d.refCount = refCount;
            d.interfaceCount = contract.GetCCWInterfaces(ccwPtr).Count();
            d.isNeutered = sccwData.IsNeutered ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
            d.jupiterRefCount = 0;
            d.isPegged = Interop.BOOL.FALSE;
            d.isGlobalPegged = Interop.BOOL.FALSE;
            d.hasStrongRef = (refCount > 0) && !sccwData.IsHandleWeak ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
            d.isExtendsCOMObject = sccwData.IsExtendsCOMObject ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
            d.isAggregated = sccwData.IsAggregated ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl is not null)
        {
            DacpCCWData dataLocal = default;
            int hrLocal = _legacyImpl.GetCCWData(ccw, new(ref dataLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                ref DacpCCWData d = ref data.Value;
                Debug.Assert(d.outerIUnknown == dataLocal.outerIUnknown, $"cDAC outerIUnknown: {d.outerIUnknown:x}, DAC: {dataLocal.outerIUnknown:x}");
                Debug.Assert(d.managedObject == dataLocal.managedObject, $"cDAC managedObject: {d.managedObject:x}, DAC: {dataLocal.managedObject:x}");
                Debug.Assert(d.handle == dataLocal.handle, $"cDAC handle: {d.handle:x}, DAC: {dataLocal.handle:x}");
                Debug.Assert(d.ccwAddress == dataLocal.ccwAddress, $"cDAC ccwAddress: {d.ccwAddress:x}, DAC: {dataLocal.ccwAddress:x}");
                Debug.Assert(d.refCount == dataLocal.refCount, $"cDAC refCount: {d.refCount}, DAC: {dataLocal.refCount}");
                Debug.Assert(d.interfaceCount == dataLocal.interfaceCount, $"cDAC interfaceCount: {d.interfaceCount}, DAC: {dataLocal.interfaceCount}");
                Debug.Assert(d.isNeutered == dataLocal.isNeutered, $"cDAC isNeutered: {d.isNeutered}, DAC: {dataLocal.isNeutered}");
                Debug.Assert(d.jupiterRefCount == dataLocal.jupiterRefCount, $"cDAC jupiterRefCount: {d.jupiterRefCount}, DAC: {dataLocal.jupiterRefCount}");
                Debug.Assert(d.isPegged == dataLocal.isPegged, $"cDAC isPegged: {d.isPegged}, DAC: {dataLocal.isPegged}");
                Debug.Assert(d.isGlobalPegged == dataLocal.isGlobalPegged, $"cDAC isGlobalPegged: {d.isGlobalPegged}, DAC: {dataLocal.isGlobalPegged}");
                Debug.Assert(d.hasStrongRef == dataLocal.hasStrongRef, $"cDAC hasStrongRef: {d.hasStrongRef}, DAC: {dataLocal.hasStrongRef}");
                Debug.Assert(d.isExtendsCOMObject == dataLocal.isExtendsCOMObject, $"cDAC isExtendsCOMObject: {d.isExtendsCOMObject}, DAC: {dataLocal.isExtendsCOMObject}");
                Debug.Assert(d.isAggregated == dataLocal.isAggregated, $"cDAC isAggregated: {d.isAggregated}, DAC: {dataLocal.isAggregated}");
            }
        }
#endif
        return hr;
    }
    int ISOSDacInterface.GetCCWInterfaces(ClrDataAddress ccw, uint count, [In, MarshalUsing(CountElementName = nameof(count)), Out] DacpCOMInterfacePointerData[]? interfaces, DacNullableByRef<uint> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
#if DEBUG
        int numWritten = 0;
#endif
        try
        {
            if (ccw == 0 || (interfaces == null && pNeeded.IsNullRef))
                throw new ArgumentException();

            Contracts.IBuiltInCOM builtInCOMContract = _target.Contracts.BuiltInCOM; // E_NOTIMPL if contract is not present
            // Try to resolve as a COM interface pointer; if not recognised, treat as a direct CCW pointer.
            // GetCCWInterfaces navigates to the start of the chain in both cases.
            TargetPointer startCCW = builtInCOMContract.GetCCWFromInterfacePointer(ccw.ToTargetPointer(_target));
            if (startCCW == TargetPointer.Null)
                startCCW = ccw.ToTargetPointer(_target);
            IEnumerable<Contracts.COMInterfacePointerData> result =
                builtInCOMContract.GetCCWInterfaces(startCCW);

            if (interfaces == null)
            {
                uint c = (uint)result.Count();
#if DEBUG
                numWritten = (int)c;
#endif
                pNeeded.TrySet(c);
            }
            else
            {
                uint itemIndex = 0;
                foreach (Contracts.COMInterfacePointerData item in result)
                {
                    if (itemIndex >= count)
                    {
#if DEBUG
                        numWritten = (int)itemIndex;
#endif
                        throw new ArgumentException();
                    }
                    interfaces[itemIndex].methodTable = item.MethodTable.ToClrDataAddress(_target);
                    interfaces[itemIndex].interfacePtr = item.InterfacePointerAddress.ToClrDataAddress(_target);
                    interfaces[itemIndex].comContext = 0;
                    itemIndex++;
                }
#if DEBUG
                numWritten = (int)itemIndex;
#endif
                pNeeded.TrySet(itemIndex);
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl is not null)
        {
            DacpCOMInterfacePointerData[]? interfacesLocal = interfaces != null ? new DacpCOMInterfacePointerData[(int)count] : null;
            uint pNeededLocal = 0;
            int hrLocal = _legacyImpl.GetCCWInterfaces(ccw, count, interfacesLocal, pNeeded.IsNullRef && interfacesLocal == null ? default : new(ref pNeededLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pNeeded.IsNullRef || pNeeded.Value == pNeededLocal, $"cDAC count: {(pNeeded.IsNullRef ? "null" : pNeeded.Value.ToString())}, DAC count: {pNeededLocal}");
                if (interfaces != null && interfacesLocal != null)
                {
                    for (uint i = 0; i < (int)pNeededLocal; i++)
                    {
                        Debug.Assert(interfaces[i].methodTable == interfacesLocal![i].methodTable, $"cDAC methodTable[{i}]: {interfaces[i].methodTable:x}, DAC: {interfacesLocal[i].methodTable:x}");
                        Debug.Assert(interfaces[i].interfacePtr == interfacesLocal![i].interfacePtr, $"cDAC interfacePtr[{i}]: {interfaces[i].interfacePtr:x}, DAC: {interfacesLocal[i].interfacePtr:x}");
                        Debug.Assert(interfaces[i].comContext == interfacesLocal![i].comContext, $"cDAC comContext[{i}]: {interfaces[i].comContext:x}, DAC: {interfacesLocal[i].comContext:x}");
                    }
                }
            }
        }
#endif
        return hr;
    }
    int ISOSDacInterface.GetClrWatsonBuckets(ClrDataAddress thread, nint pGenericModeBlock)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        byte[] buckets = Array.Empty<byte>();
        try
        {
            if (_target.Contracts.RuntimeInfo.GetTargetOperatingSystem() != RuntimeInfoOperatingSystem.Windows)
                throw Marshal.GetExceptionForHR(HResults.E_FAIL)!;

            if (thread == 0 || pGenericModeBlock == 0)
                throw new ArgumentException();

            buckets = _target.Contracts.WindowsErrorReporting.GetWatsonBuckets(thread.ToTargetPointer(_target));
            if (buckets.Length != 0)
            {
                var dest = new Span<byte>((void*)pGenericModeBlock, buckets.Length);
                buckets.AsSpan().CopyTo(dest);
            }
            else
            {
                hr = HResults.S_FALSE; // No Watson buckets found
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl is not null)
        {
            int hrLocal;
            int sizeOfGenericModeBlock = (int)_target.ReadGlobal<uint>(Constants.Globals.SizeOfGenericModeBlock);
            byte[] genericModeBlockLocal = new byte[sizeOfGenericModeBlock];
            fixed (byte* ptr = genericModeBlockLocal)
            {
                hrLocal = _legacyImpl.GetClrWatsonBuckets(thread, (nint)ptr);
            }

            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(new ReadOnlySpan<byte>(genericModeBlockLocal, 0, sizeOfGenericModeBlock).SequenceEqual(new Span<byte>((void*)pGenericModeBlock, sizeOfGenericModeBlock)));
            }
        }
#endif
        return hr;
    }
    int ISOSDacInterface.GetCodeHeaderData(ClrDataAddress ip, DacNullableByRef<DacpCodeHeaderData> data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (ip == 0 || data.IsNullRef)
                throw new ArgumentException();

            ref DacpCodeHeaderData d = ref data.Value;
            IExecutionManager eman = _target.Contracts.ExecutionManager;
            IGCInfo gcInfo = _target.Contracts.GCInfo;

            TargetCodePointer targetCodePointer = ip.ToTargetCodePointer(_target);
            if (eman.GetCodeBlockHandle(targetCodePointer) is not CodeBlockHandle cbh)
            {
                TargetPointer methodDesc = eman.NonVirtualEntry2MethodDesc(targetCodePointer);
                if (methodDesc == TargetPointer.Null)
                    throw new ArgumentException();
                d.MethodDescPtr = methodDesc.ToClrDataAddress(_target);
                d.JITType = JitTypes.TYPE_UNKNOWN;
                d.GCInfo = 0;
                d.MethodStart = 0;
                d.MethodSize = 0;
                d.HotRegionSize = 0;
                d.ColdRegionSize = 0;
                d.ColdRegionStart = 0;
            }
            else
            {
                d.MethodDescPtr = eman.GetMethodDesc(cbh).ToClrDataAddress(_target);

                Contracts.CodeKind codeKind = eman.GetCodeKind(targetCodePointer);
                d.JITType = codeKind switch
                {
                    Contracts.CodeKind.Jitted => JitTypes.TYPE_JIT,
                    Contracts.CodeKind.ReadyToRun => JitTypes.TYPE_PJIT,
                    Contracts.CodeKind.Interpreter => JitTypes.TYPE_INTERPRETER,
                    _ => JitTypes.TYPE_UNKNOWN,
                };

                eman.GetGCInfo(cbh, out TargetPointer pGcInfo, out uint gcVersion);
                d.GCInfo = pGcInfo.ToClrDataAddress(_target);

                d.MethodStart = eman.GetStartAddress(cbh).Value;

                // Mirrors native ClrDataAccess::GetCodeHeaderData which routes through
                // EECodeInfo::GetCodeManager()->GetFunctionSize: interpreter code uses the
                // interpreter-specific GC info encoding, all other code uses the platform
                // GC info encoding.
                IGCInfoHandle gcInfoHandle = codeKind == Contracts.CodeKind.Interpreter
                    ? gcInfo.DecodeInterpreterGCInfo(pGcInfo, gcVersion)
                    : gcInfo.DecodePlatformSpecificGCInfo(pGcInfo, gcVersion);
                d.MethodSize = gcInfo.GetCodeLength(gcInfoHandle);

                eman.GetMethodRegionInfo(cbh, out uint hotRegionSize, out TargetPointer coldRegionStart, out uint coldRegionSize);
                d.HotRegionSize = hotRegionSize;
                d.ColdRegionSize = coldRegionSize;
                d.ColdRegionStart = coldRegionStart.ToClrDataAddress(_target);
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl is not null)
        {
            DacpCodeHeaderData dataLocal = default;
            int hrLocal = _legacyImpl.GetCodeHeaderData(ip, new(ref dataLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                ref DacpCodeHeaderData d = ref data.Value;
                Debug.Assert(d.MethodDescPtr == dataLocal.MethodDescPtr, $"cDAC: {d.MethodDescPtr:x}, DAC: {dataLocal.MethodDescPtr:x}");
                Debug.Assert(d.JITType == dataLocal.JITType, $"cDAC: {d.JITType}, DAC: {dataLocal.JITType}");
                Debug.Assert(d.GCInfo == dataLocal.GCInfo, $"cDAC: {d.GCInfo:x}, DAC: {dataLocal.GCInfo:x}");
                Debug.Assert(d.MethodStart == dataLocal.MethodStart, $"cDAC: {d.MethodStart:x}, DAC: {dataLocal.MethodStart:x}");
                Debug.Assert(d.MethodSize == dataLocal.MethodSize, $"cDAC: {d.MethodSize}, DAC: {dataLocal.MethodSize}");
                Debug.Assert(d.HotRegionSize == dataLocal.HotRegionSize, $"cDAC: {d.HotRegionSize}, DAC: {dataLocal.HotRegionSize}");
                Debug.Assert(d.ColdRegionStart == dataLocal.ColdRegionStart, $"cDAC: {d.ColdRegionStart:x}, DAC: {dataLocal.ColdRegionStart:x}");
                Debug.Assert(d.ColdRegionSize == dataLocal.ColdRegionSize, $"cDAC: {d.ColdRegionSize}, DAC: {dataLocal.ColdRegionSize}");
            }
        }
#endif
        return hr;
    }
    int ISOSDacInterface.GetCodeHeapList(ClrDataAddress jitManager, uint count, [In, MarshalUsing(CountElementName = nameof(count)), Out] DacpJitCodeHeapInfo[]? codeHeaps, DacNullableByRef<uint> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        // returns the code heap list from the single global EEJitManager.
        int hr = HResults.S_OK;
        try
        {
            if (jitManager == 0 || (codeHeaps == null && pNeeded.IsNullRef))
                throw new ArgumentException();

            IExecutionManager em = _target.Contracts.ExecutionManager;
#if DEBUG
            Contracts.JitManagerInfo jitManagerInfo = em.GetJitManagerInfo(JitManagerKind.EE)!.Value;
            Debug.Assert(jitManager.ToTargetPointer(_target) == jitManagerInfo.ManagerAddress);
#endif

            List<ICodeHeapInfo> heapInfos = em.GetCodeHeapInfos(JitManagerKind.EE).ToList();
            int i = 0;
            if (codeHeaps is not null)
            {
                for (; i < heapInfos.Count && i < count; i++)
                {
                    codeHeaps[i] = default;
                    switch (heapInfos[i])
                    {
                        case Contracts.LoaderCodeHeapInfo loader:
                            codeHeaps[i].codeHeapType = DacpJitCodeHeapInfo.CodeHeapType.CODEHEAP_LOADER;
                            codeHeaps[i].LoaderHeap = loader.LoaderHeapAddress.ToClrDataAddress(_target);
                            break;
                        case Contracts.HostCodeHeapInfo host:
                            codeHeaps[i].codeHeapType = DacpJitCodeHeapInfo.CodeHeapType.CODEHEAP_HOST;
                            codeHeaps[i].baseAddr    = host.BaseAddress.ToClrDataAddress(_target);
                            codeHeaps[i].currentAddr = host.CurrentAddress.ToClrDataAddress(_target);
                            break;
                        default:
                            codeHeaps[i].codeHeapType = DacpJitCodeHeapInfo.CodeHeapType.CODEHEAP_UNKNOWN;
                            break;
                    }
                }
            }

            pNeeded.TrySet(codeHeaps is not null ? (uint)i : (uint)heapInfos.Count);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl is not null)
        {
            uint neededLocal = 0;
            DacpJitCodeHeapInfo[]? legacyHeaps = codeHeaps is not null ? new DacpJitCodeHeapInfo[(int)count] : null;
            int hrLocal = _legacyImpl.GetCodeHeapList(jitManager, count, legacyHeaps, codeHeaps is null && pNeeded.IsNullRef ? default : new(ref neededLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                if (!pNeeded.IsNullRef)
                {
                    Debug.Assert(pNeeded.Value == neededLocal, $"cDAC count: {pNeeded.Value:x}, DAC count: {neededLocal:x}");
                }
                if (codeHeaps != null && legacyHeaps != null)
                {
                    for (uint i = 0; i < neededLocal && i < count; i++)
                    {
                        Debug.Assert(codeHeaps[i].codeHeapType == legacyHeaps![i].codeHeapType,
                            $"cDAC heap[{i}] type: {codeHeaps[i].codeHeapType}, DAC: {legacyHeaps[i].codeHeapType}");
                        if (codeHeaps[i].codeHeapType == DacpJitCodeHeapInfo.CodeHeapType.CODEHEAP_LOADER)
                            Debug.Assert(codeHeaps[i].LoaderHeap == legacyHeaps[i].LoaderHeap,
                                $"cDAC heap[{i}] LoaderHeap: {codeHeaps[i].LoaderHeap:x}, DAC: {legacyHeaps[i].LoaderHeap:x}");
                        else if (codeHeaps[i].codeHeapType == DacpJitCodeHeapInfo.CodeHeapType.CODEHEAP_HOST)
                        {
                            Debug.Assert(codeHeaps[i].baseAddr == legacyHeaps[i].baseAddr,
                                $"cDAC heap[{i}] baseAddr: {codeHeaps[i].baseAddr:x}, DAC: {legacyHeaps[i].baseAddr:x}");
                            Debug.Assert(codeHeaps[i].currentAddr == legacyHeaps[i].currentAddr,
                                $"cDAC heap[{i}] currentAddr: {codeHeaps[i].currentAddr:x}, DAC: {legacyHeaps[i].currentAddr:x}");
                        }
                    }
                }
            }
        }
#endif
        return hr;
    }
    int ISOSDacInterface.GetDacModuleHandle(nint phModule)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }
    int ISOSDacInterface.GetDomainFromContext(ClrDataAddress context, DacNullableByRef<ClrDataAddress> domain)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (context == 0 || domain.IsNullRef)
                throw new ArgumentException();
            domain.Value = context;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl is not null)
        {
            ClrDataAddress domainLocal = 0;
            int hrLocal = _legacyImpl.GetDomainFromContext(context, new(ref domainLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(domainLocal == context, $"cDAC: {context:x}, DAC: {domainLocal:x}");
            }
        }
#endif
        return hr;
    }
    int ISOSDacInterface.GetDomainLocalModuleData(ClrDataAddress addr, nint data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        // CoreCLR does not use domain local modules anymore
        int hr = HResults.E_NOTIMPL;

#if DEBUG
        if (_legacyImpl is not null)
        {
            int hrLocal = _legacyImpl.GetDomainLocalModuleData(addr, data);
            Debug.ValidateHResult(hr, hrLocal);
        }
#endif

        return hr;
    }

    int ISOSDacInterface.GetDomainLocalModuleDataFromAppDomain(ClrDataAddress appDomainAddr, int moduleID, nint data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        // CoreCLR does not support multi-appdomain shared assembly loading. Thus, a non-pointer sized moduleID cannot exist.
        int hr = HResults.E_INVALIDARG;

#if DEBUG
        if (_legacyImpl is not null)
        {
            int hrLocal = _legacyImpl.GetDomainLocalModuleDataFromAppDomain(appDomainAddr, moduleID, data);
            Debug.ValidateHResult(hr, hrLocal);
        }
#endif

        return hr;
    }
    int ISOSDacInterface.GetDomainLocalModuleDataFromModule(ClrDataAddress moduleAddr, nint data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        // CoreCLR does not use domain local modules anymore
        int hr = HResults.E_NOTIMPL;

#if DEBUG
        if (_legacyImpl is not null)
        {
            int hrLocal = _legacyImpl.GetDomainLocalModuleDataFromModule(moduleAddr, data);
            Debug.ValidateHResult(hr, hrLocal);
        }
#endif

        return hr;
    }
    int ISOSDacInterface.GetFailedAssemblyData(ClrDataAddress assembly, DacNullableByRef<uint> pContext, DacNullableByRef<int> pResult)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }
    int ISOSDacInterface.GetFailedAssemblyDisplayName(ClrDataAddress assembly, uint count, Span<char> name, DacNullableByRef<uint> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }
    int ISOSDacInterface.GetFailedAssemblyList(ClrDataAddress appDomain, int count, [In, MarshalUsing(CountElementName = "count"), Out] ClrDataAddress[] values, DacNullableByRef<uint> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }
    int ISOSDacInterface.GetFailedAssemblyLocation(ClrDataAddress assembly, uint count, Span<char> location, DacNullableByRef<uint> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (assembly == 0 || (location.IsNull() && pNeeded.IsNullRef) || (!location.IsNull() && count == 0))
                throw new ArgumentException();

            pNeeded.TrySet(1);
            if (!location.IsNull())
                location[0] = '\0';
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            char[] locationLocal = new char[count];
            uint neededLocal = 0;
            int hrLocal = _legacyImpl.GetFailedAssemblyLocation(assembly, count, locationLocal, new(ref neededLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pNeeded.IsNullRef || pNeeded.Value == neededLocal);
                Debug.Assert(location.IsNull() || new ReadOnlySpan<char>(locationLocal, 0, (int)neededLocal - 1).SequenceEqual(location.Slice(0, location.IndexOf('\0'))));
            }
        }
#endif
        return hr;
    }
    int ISOSDacInterface.GetFieldDescData(ClrDataAddress fieldDesc, DacNullableByRef<DacpFieldDescData> data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (fieldDesc == 0 || data.IsNullRef)
                throw new ArgumentException();

            ref DacpFieldDescData d = ref data.Value;
            IRuntimeTypeSystem rtsContract = _target.Contracts.RuntimeTypeSystem;
            IEcmaMetadata ecmaMetadataContract = _target.Contracts.EcmaMetadata;

            TargetPointer fieldDescTargetPtr = fieldDesc.ToTargetPointer(_target);
            CorElementType fieldDescType = rtsContract.GetFieldDescType(fieldDescTargetPtr);
            d.Type = fieldDescType;
            d.sigType = fieldDescType;

            uint token = rtsContract.GetFieldDescMemberDef(fieldDescTargetPtr);
            FieldDefinitionHandle fieldHandle = (FieldDefinitionHandle)MetadataTokens.Handle((int)token);

            TargetPointer enclosingMT = rtsContract.GetMTOfEnclosingClass(fieldDescTargetPtr);
            ITypeHandle ctx = rtsContract.GetTypeHandle(enclosingMT);
            TargetPointer modulePtr = rtsContract.GetModule(ctx);
            Contracts.ModuleHandle moduleHandle = _target.Contracts.Loader.GetModuleHandleFromModulePtr(modulePtr);
            MetadataReader mdReader = ecmaMetadataContract.GetMetadata(moduleHandle)!;
            FieldDefinition fieldDef = mdReader.GetFieldDefinition(fieldHandle);

            ITypeHandle? foundTypeHandle = rtsContract.GetFieldDescApproxTypeHandle(fieldDescTargetPtr);
            try
            {
                // get the MT of the type
                // This is an implementation detail of the DAC that we replicate here to get method tables for non-MT types
                // that we can return to SOS for pretty-printing.
                // In the future we may want to return an ITypeHandle instead of a MethodTable, and modify SOS to do more complete pretty-printing.
                // DAC equivalent: src/coreclr/vm/typehandle.inl TypeHandle::GetMethodTable
                if (foundTypeHandle is null)
                    // if we can't find the MT (e.g in a minidump)
                    d.MTOfType = 0;
                else if (rtsContract.IsFunctionPointer(foundTypeHandle, out _, out _) || rtsContract.IsPointer(foundTypeHandle))
                    d.MTOfType = rtsContract.GetPrimitiveType(CorElementType.U).Address.ToClrDataAddress(_target);
                // array MTs
                else if (rtsContract.IsArray(foundTypeHandle, out _))
                    d.MTOfType = foundTypeHandle.Address.ToClrDataAddress(_target);
                else if (rtsContract.HasTypeParam(foundTypeHandle))
                {
                    // value typedescs
                    ITypeHandle paramTypeHandle = rtsContract.GetTypeParam(foundTypeHandle);
                    d.MTOfType = paramTypeHandle.Address.ToClrDataAddress(_target);
                }
                else
                    d.MTOfType = foundTypeHandle.Address.ToClrDataAddress(_target);
            }
            catch (VirtualReadException)
            {
                // if we can't find the MT (e.g in a minidump)
                d.MTOfType = 0;
            }

            // partial decoding of signature
            BlobReader blobReader = mdReader.GetBlobReader(fieldDef.Signature);
            SignatureHeader header = blobReader.ReadSignatureHeader();
            // read the header byte and check for correctness
            if (header.Kind != SignatureKind.Field)
                throw new BadImageFormatException();
            // read the top-level type
            CorElementType typeCode;
            EntityHandle entityHandle;
            // in a loop, read custom modifiers until we get to the underlying type
            do
            {
                typeCode = (CorElementType)blobReader.ReadByte();
                entityHandle = blobReader.ReadTypeHandle(); // consume the type
            } while (typeCode is CorElementType.CModReqd or CorElementType.CModOpt); // eat custom modifiers

            if (typeCode is CorElementType.Class or CorElementType.ValueType)
            {
                // if the typecode is class or value, we have been able to read the token that follows in the sig
                d.TokenOfType = (uint)MetadataTokens.GetToken(entityHandle);
            }
            else
            {
                // otherwise we have not found the token here, but we can encode the underlying type in sigType
                d.TokenOfType = (uint)EcmaMetadataUtils.TokenType.mdtTypeDef;
                if (d.MTOfType == 0)
                    d.sigType = typeCode;
            }

            d.ModuleOfType = modulePtr.ToClrDataAddress(_target);
            d.mb = token;
            d.MTOfEnclosingClass = ctx.Address.ToClrDataAddress(_target);
            d.dwOffset = rtsContract.GetFieldDescOffset(fieldDescTargetPtr, fieldDef);
            d.bIsThreadLocal = rtsContract.IsFieldDescThreadStatic(fieldDescTargetPtr) ? 1 : 0;
            d.bIsContextLocal = 0;
            d.bIsStatic = rtsContract.IsFieldDescStatic(fieldDescTargetPtr) ? 1 : 0;
            d.NextField = rtsContract.TryGetFieldDescNext(fieldDescTargetPtr, out TargetPointer nextFieldDesc)
                ? nextFieldDesc.ToClrDataAddress(_target)
                : 0;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl is not null)
        {
            DacpFieldDescData dataLocal = default;
            int hrLocal = _legacyImpl.GetFieldDescData(fieldDesc, new(ref dataLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                ref DacpFieldDescData d = ref data.Value;
                Debug.Assert(d.Type == dataLocal.Type, $"cDAC: {d.Type}, DAC: {dataLocal.Type}");
                Debug.Assert(d.sigType == dataLocal.sigType, $"cDAC: {d.sigType}, DAC: {dataLocal.sigType}");
                Debug.Assert(d.TokenOfType == dataLocal.TokenOfType, $"cDAC: {d.TokenOfType:x}, DAC: {dataLocal.TokenOfType:x}");
                Debug.Assert(d.MTOfType == dataLocal.MTOfType, $"cDAC: {d.MTOfType:x}, DAC: {dataLocal.MTOfType:x}");
                Debug.Assert(d.ModuleOfType == dataLocal.ModuleOfType, $"cDAC: {d.ModuleOfType:x}, DAC: {dataLocal.ModuleOfType:x}");
                Debug.Assert(d.mb == dataLocal.mb, $"cDAC: {d.mb:x}, DAC: {dataLocal.mb:x}");
                Debug.Assert(d.MTOfEnclosingClass == dataLocal.MTOfEnclosingClass, $"cDAC: {d.MTOfEnclosingClass:x}, DAC: {dataLocal.MTOfEnclosingClass:x}");
                Debug.Assert(d.dwOffset == dataLocal.dwOffset, $"cDAC: {d.dwOffset:x}, DAC: {dataLocal.dwOffset:x}");
                Debug.Assert(d.bIsThreadLocal == dataLocal.bIsThreadLocal, $"cDAC: {d.bIsThreadLocal}, DAC: {dataLocal.bIsThreadLocal}");
                Debug.Assert(d.bIsContextLocal == dataLocal.bIsContextLocal, $"cDAC: {d.bIsContextLocal}, DAC: {dataLocal.bIsContextLocal}");
                Debug.Assert(d.bIsStatic == dataLocal.bIsStatic, $"cDAC: {d.bIsStatic}, DAC: {dataLocal.bIsStatic}");
                // For the last field in a type, the legacy DAC returns a pointer one element past the end of
                // the FieldDesc array (not a valid FieldDesc), whereas the cDAC's TryGetFieldDescNext reports
                // no next field, which we surface as 0. Tolerate that intentional difference.
                Debug.Assert(d.NextField == dataLocal.NextField || d.NextField == 0, $"cDAC: {d.NextField:x}, DAC: {dataLocal.NextField:x}");
            }
        }
#endif
        return hr;
    }

    int ISOSDacInterface.GetFrameName(ClrDataAddress vtableAddress, uint count, Span<char> frameName, DacNullableByRef<uint> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (vtableAddress == 0)
                throw new ArgumentException();
            IStackWalk stackWalk = _target.Contracts.StackWalk;
            string name = stackWalk.GetFrameName(new(vtableAddress));

            if (string.IsNullOrEmpty(name))
                throw new ArgumentException();

            OutputBufferHelpers.CopyStringToBuffer(frameName, pNeeded, name);

            if (!frameName.IsNull() && !pNeeded.IsNullRef)
            {
                // the DAC version of this API does not count the trailing null terminator
                // if a buffer is provided
                pNeeded.Value--;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            char[] nameLocal = new char[count];
            uint neededLocal = 0;
            int hrLocal = _legacyImpl.GetFrameName(vtableAddress, count, nameLocal, new(ref neededLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pNeeded.IsNullRef || pNeeded.Value == neededLocal);
                Debug.Assert(frameName.IsNull() || new ReadOnlySpan<char>(nameLocal, 0, (int)neededLocal).SequenceEqual(frameName.Slice(0, frameName.IndexOf('\0'))),
                    $"cDAC: {new string(frameName.Slice(0, frameName.IndexOf('\0')))}, DAC: {new string(nameLocal, 0, (int)neededLocal)}");
            }
        }
#endif

        return hr;
    }
    int ISOSDacInterface.GetGCHeapData(DacNullableByRef<DacpGcHeapData> data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;

        try
        {
            if (data.IsNullRef)
                throw new ArgumentException();
            IGC gc = _target.Contracts.GC;
            string[] heapType = gc.GetGCIdentifiers();
            if (!heapType.Contains(GCIdentifiers.Workstation) && !heapType.Contains(GCIdentifiers.Server))
            {
                // If the GC type is not recognized, we cannot provide heap data
                hr = HResults.E_FAIL;
            }
            else
            {
                ref DacpGcHeapData d = ref data.Value;
                d.g_max_generation = gc.GetMaxGeneration();
                d.bServerMode = heapType.Contains(GCIdentifiers.Server) ? 1 : 0;
                d.bGcStructuresValid = gc.GetGCStructuresValid() ? 1 : 0;
                d.HeapCount = gc.GetGCHeapCount();
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            DacpGcHeapData dataLocal = default;
            int hrLocal = _legacyImpl.GetGCHeapData(new(ref dataLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                ref DacpGcHeapData d = ref data.Value;
                Debug.Assert(d.bServerMode == dataLocal.bServerMode, $"cDAC: {d.bServerMode}, DAC: {dataLocal.bServerMode}");
                Debug.Assert(d.bGcStructuresValid == dataLocal.bGcStructuresValid, $"cDAC: {d.bGcStructuresValid}, DAC: {dataLocal.bGcStructuresValid}");
                Debug.Assert(d.HeapCount == dataLocal.HeapCount, $"cDAC: {d.HeapCount}, DAC: {dataLocal.HeapCount}");
                Debug.Assert(d.g_max_generation == dataLocal.g_max_generation, $"cDAC: {d.g_max_generation}, DAC: {dataLocal.g_max_generation}");
            }
        }
#endif

        return hr;
    }
    int ISOSDacInterface.GetGCHeapList(uint count, [In, MarshalUsing(CountElementName = "count"), Out] ClrDataAddress[] heaps, DacNullableByRef<uint> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;

        try
        {
            IGC gc = _target.Contracts.GC;
            string[] heapType = gc.GetGCIdentifiers();
            if (!heapType.Contains(GCIdentifiers.Server))
            {
                // If GC type is not server, this API is not supported
                hr = HResults.E_FAIL;
            }
            else
            {
                uint heapCount = gc.GetGCHeapCount();
                pNeeded.TrySet(heapCount);

                if (heaps.Length == heapCount)
                {
                    List<TargetPointer> gcHeaps = gc.GetGCHeaps().ToList();
                    Debug.Assert(gcHeaps.Count == heapCount, "Expected the number of GC heaps to match the count returned by GetGCHeapCount");
                    for (uint i = 0; i < heapCount; i++)
                    {
                        heaps[i] = gcHeaps[(int)i].ToClrDataAddress(_target);
                    }
                }
                else if (heaps.Length != 0)
                {
                    hr = HResults.E_INVALIDARG;
                }
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            ClrDataAddress[] heapsLocal = new ClrDataAddress[count];
            uint neededLocal = 0;
            int hrLocal = _legacyImpl.GetGCHeapList(count, heapsLocal, new(ref neededLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pNeeded.IsNullRef || pNeeded.Value == neededLocal);
                // in theory, these don't need to be in the same order, but for consistency it is
                // easiest for consumers and verification if the DAC and cDAC return the same order
                for (int i = 0; i < neededLocal; i++)
                {
                    Debug.Assert(heaps[i] == heapsLocal[i], $"cDAC: {heaps[i]:x}, DAC: {heapsLocal[i]:x}");
                }
            }
        }
#endif
        return hr;
    }
    int ISOSDacInterface.GetGCHeapDetails(ClrDataAddress heap, DacNullableByRef<DacpGcHeapDetails> details)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;

        try
        {
            if (heap == 0 || details.IsNullRef)
                throw new ArgumentException();

            ref DacpGcHeapDetails d = ref details.Value;
            IGC gc = _target.Contracts.GC;
            string[] gcIdentifiers = gc.GetGCIdentifiers();

            // doesn't make sense to call this on WKS mode
            if (!gcIdentifiers.Contains(GCIdentifiers.Server))
                throw new ArgumentException();

            GCHeapData heapData = gc.GetHeapData(heap.ToTargetPointer(_target));

            d.heapAddr = heap;

            gc.GetGCBounds(out TargetPointer minAddress, out TargetPointer maxAddress);
            d.lowest_address = minAddress.ToClrDataAddress(_target);
            d.highest_address = maxAddress.ToClrDataAddress(_target);

            if (gcIdentifiers.Contains(GCIdentifiers.Background))
            {
                d.current_c_gc_state = gc.GetCurrentGCState();
                d.mark_array = heapData.MarkArray.ToClrDataAddress(_target);
                d.next_sweep_obj = heapData.NextSweepObject.ToClrDataAddress(_target);
                d.background_saved_lowest_address = heapData.BackGroundSavedMinAddress.ToClrDataAddress(_target);
                d.background_saved_highest_address = heapData.BackGroundSavedMaxAddress.ToClrDataAddress(_target);
            }
            else
            {
                d.current_c_gc_state = 0;
                d.mark_array = unchecked((ulong)-1);
                d.next_sweep_obj = 0;
                d.background_saved_lowest_address = 0;
                d.background_saved_highest_address = 0;
            }

            // now get information specific to this heap (server mode gives us several heaps; we're getting
            // information about only one of them.
            d.alloc_allocated = heapData.AllocAllocated.ToClrDataAddress(_target);
            d.ephemeral_heap_segment = heapData.EphemeralHeapSegment.ToClrDataAddress(_target);
            d.card_table = heapData.CardTable.ToClrDataAddress(_target);

            if (gcIdentifiers.Contains(GCIdentifiers.Regions))
            {
                // with regions, we don't have these variables anymore
                // use special value -1 in saved_sweep_ephemeral_seg to signal the region case
                d.saved_sweep_ephemeral_seg = unchecked((ulong)-1);
                d.saved_sweep_ephemeral_start = 0;
            }
            else
            {
                if (gcIdentifiers.Contains(GCIdentifiers.Background))
                {
                    d.saved_sweep_ephemeral_seg = heapData.SavedSweepEphemeralSegment.ToClrDataAddress(_target);
                    d.saved_sweep_ephemeral_start = heapData.SavedSweepEphemeralStart.ToClrDataAddress(_target);
                }
                else
                {
                    d.saved_sweep_ephemeral_seg = 0;
                    d.saved_sweep_ephemeral_start = 0;
                }
            }

            // get bounds for the different generations
            for (int i = 0; i < GCConstants.DAC_NUMBERGENERATIONS && i < heapData.GenerationTable.Count; i++)
            {
                GCGenerationData genData = heapData.GenerationTable[i];
                d.generation_table[i].start_segment = genData.StartSegment.ToClrDataAddress(_target);
                d.generation_table[i].allocation_start = genData.AllocationStart.ToClrDataAddress(_target);
                d.generation_table[i].allocContextPtr = genData.AllocationContextPointer.ToClrDataAddress(_target);
                d.generation_table[i].allocContextLimit = genData.AllocationContextLimit.ToClrDataAddress(_target);
            }

            for (int i = 0; i < GCConstants.DAC_NUMBERGENERATIONS + 3 && i < heapData.FillPointers.Count; i++)
            {
                d.finalization_fill_pointers[i] = heapData.FillPointers[i].ToClrDataAddress(_target);
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            DacpGcHeapDetails detailsLocal = default;
            int hrLocal = _legacyImpl.GetGCHeapDetails(heap, new(ref detailsLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                ref DacpGcHeapDetails d = ref details.Value;
                Debug.Assert(d.heapAddr == detailsLocal.heapAddr, $"cDAC: {d.heapAddr:x}, DAC: {detailsLocal.heapAddr:x}");
                Debug.Assert(d.alloc_allocated == detailsLocal.alloc_allocated, $"cDAC: {d.alloc_allocated:x}, DAC: {detailsLocal.alloc_allocated:x}");
                Debug.Assert(d.mark_array == detailsLocal.mark_array, $"cDAC: {d.mark_array:x}, DAC: {detailsLocal.mark_array:x}");
                Debug.Assert(d.current_c_gc_state == detailsLocal.current_c_gc_state, $"cDAC: {d.current_c_gc_state:x}, DAC: {detailsLocal.current_c_gc_state:x}");
                Debug.Assert(d.next_sweep_obj == detailsLocal.next_sweep_obj, $"cDAC: {d.next_sweep_obj:x}, DAC: {detailsLocal.next_sweep_obj:x}");
                Debug.Assert(d.saved_sweep_ephemeral_seg == detailsLocal.saved_sweep_ephemeral_seg, $"cDAC: {d.saved_sweep_ephemeral_seg:x}, DAC: {detailsLocal.saved_sweep_ephemeral_seg:x}");
                Debug.Assert(d.saved_sweep_ephemeral_start == detailsLocal.saved_sweep_ephemeral_start, $"cDAC: {d.saved_sweep_ephemeral_start:x}, DAC: {detailsLocal.saved_sweep_ephemeral_start:x}");
                Debug.Assert(d.background_saved_lowest_address == detailsLocal.background_saved_lowest_address, $"cDAC: {d.background_saved_lowest_address:x}, DAC: {detailsLocal.background_saved_lowest_address:x}");
                Debug.Assert(d.background_saved_highest_address == detailsLocal.background_saved_highest_address, $"cDAC: {d.background_saved_highest_address:x}, DAC: {detailsLocal.background_saved_highest_address:x}");

                // Verify generation table data
                for (int i = 0; i < GCConstants.DAC_NUMBERGENERATIONS; i++)
                {
                    Debug.Assert(d.generation_table[i].start_segment == detailsLocal.generation_table[i].start_segment, $"cDAC gen[{i}].start_segment: {d.generation_table[i].start_segment:x}, DAC: {detailsLocal.generation_table[i].start_segment:x}");
                    Debug.Assert(d.generation_table[i].allocation_start == detailsLocal.generation_table[i].allocation_start, $"cDAC gen[{i}].allocation_start: {d.generation_table[i].allocation_start:x}, DAC: {detailsLocal.generation_table[i].allocation_start:x}");
                    Debug.Assert(d.generation_table[i].allocContextPtr == detailsLocal.generation_table[i].allocContextPtr, $"cDAC gen[{i}].allocContextPtr: {d.generation_table[i].allocContextPtr:x}, DAC: {detailsLocal.generation_table[i].allocContextPtr:x}");
                    Debug.Assert(d.generation_table[i].allocContextLimit == detailsLocal.generation_table[i].allocContextLimit, $"cDAC gen[{i}].allocContextLimit: {d.generation_table[i].allocContextLimit:x}, DAC: {detailsLocal.generation_table[i].allocContextLimit:x}");
                }

                Debug.Assert(d.ephemeral_heap_segment == detailsLocal.ephemeral_heap_segment, $"cDAC: {d.ephemeral_heap_segment:x}, DAC: {detailsLocal.ephemeral_heap_segment:x}");

                // Verify finalization fill pointers
                for (int i = 0; i < GCConstants.DAC_NUMBERGENERATIONS + 3; i++)
                {
                    Debug.Assert(d.finalization_fill_pointers[i] == detailsLocal.finalization_fill_pointers[i], $"cDAC finalization_fill_pointers[{i}]: {d.finalization_fill_pointers[i]:x}, DAC: {detailsLocal.finalization_fill_pointers[i]:x}");
                }

                Debug.Assert(d.lowest_address == detailsLocal.lowest_address, $"cDAC: {d.lowest_address:x}, DAC: {detailsLocal.lowest_address:x}");
                Debug.Assert(d.highest_address == detailsLocal.highest_address, $"cDAC: {d.highest_address:x}, DAC: {detailsLocal.highest_address:x}");
                Debug.Assert(d.card_table == detailsLocal.card_table, $"cDAC: {d.card_table:x}, DAC: {detailsLocal.card_table:x}");
            }
        }
#endif

        return hr;
    }

    int ISOSDacInterface.GetGCHeapStaticData(DacNullableByRef<DacpGcHeapDetails> details)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;

        try
        {
            if (details.IsNullRef)
                throw new ArgumentException();

            ref DacpGcHeapDetails d = ref details.Value;
            IGC gc = _target.Contracts.GC;
            string[] gcIdentifiers = gc.GetGCIdentifiers();

            // doesn't make sense to call this on SVR mode
            if (!gcIdentifiers.Contains(GCIdentifiers.Workstation))
                throw new ArgumentException();

            GCHeapData heapData = gc.GetHeapData();

            d.heapAddr = 0;

            gc.GetGCBounds(out TargetPointer minAddress, out TargetPointer maxAddress);
            d.lowest_address = minAddress.ToClrDataAddress(_target);
            d.highest_address = maxAddress.ToClrDataAddress(_target);

            if (gcIdentifiers.Contains(GCIdentifiers.Background))
            {
                d.current_c_gc_state = gc.GetCurrentGCState();
                d.mark_array = heapData.MarkArray.ToClrDataAddress(_target);
                d.next_sweep_obj = heapData.NextSweepObject.ToClrDataAddress(_target);
                d.background_saved_lowest_address = heapData.BackGroundSavedMinAddress.ToClrDataAddress(_target);
                d.background_saved_highest_address = heapData.BackGroundSavedMaxAddress.ToClrDataAddress(_target);
            }
            else
            {
                d.current_c_gc_state = 0;
                d.mark_array = unchecked((ulong)-1);
                d.next_sweep_obj = 0;
                d.background_saved_lowest_address = 0;
                d.background_saved_highest_address = 0;
            }

            // now get information specific to this heap (server mode gives us several heaps; we're getting
            // information about only one of them.
            d.alloc_allocated = heapData.AllocAllocated.ToClrDataAddress(_target);
            d.ephemeral_heap_segment = heapData.EphemeralHeapSegment.ToClrDataAddress(_target);
            d.card_table = heapData.CardTable.ToClrDataAddress(_target);

            if (gcIdentifiers.Contains(GCIdentifiers.Regions))
            {
                // with regions, we don't have these variables anymore
                // use special value -1 in saved_sweep_ephemeral_seg to signal the region case
                d.saved_sweep_ephemeral_seg = unchecked((ulong)-1);
                d.saved_sweep_ephemeral_start = 0;
            }
            else
            {
                if (gcIdentifiers.Contains(GCIdentifiers.Background))
                {
                    d.saved_sweep_ephemeral_seg = heapData.SavedSweepEphemeralSegment.ToClrDataAddress(_target);
                    d.saved_sweep_ephemeral_start = heapData.SavedSweepEphemeralStart.ToClrDataAddress(_target);
                }
                else
                {
                    d.saved_sweep_ephemeral_seg = 0;
                    d.saved_sweep_ephemeral_start = 0;
                }
            }

            // get bounds for the different generations
            for (int i = 0; i < GCConstants.DAC_NUMBERGENERATIONS && i < heapData.GenerationTable.Count; i++)
            {
                GCGenerationData genData = heapData.GenerationTable[i];
                d.generation_table[i].start_segment = genData.StartSegment.ToClrDataAddress(_target);
                d.generation_table[i].allocation_start = genData.AllocationStart.ToClrDataAddress(_target);
                d.generation_table[i].allocContextPtr = genData.AllocationContextPointer.ToClrDataAddress(_target);
                d.generation_table[i].allocContextLimit = genData.AllocationContextLimit.ToClrDataAddress(_target);
            }

            for (int i = 0; i < GCConstants.DAC_NUMBERGENERATIONS + 3 && i < heapData.FillPointers.Count; i++)
            {
                d.finalization_fill_pointers[i] = heapData.FillPointers[i].ToClrDataAddress(_target);
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            DacpGcHeapDetails detailsLocal = default;
            int hrLocal = _legacyImpl.GetGCHeapStaticData(new(ref detailsLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                ref DacpGcHeapDetails d = ref details.Value;
                Debug.Assert(d.heapAddr == detailsLocal.heapAddr, $"cDAC: {d.heapAddr:x}, DAC: {detailsLocal.heapAddr:x}");
                Debug.Assert(d.alloc_allocated == detailsLocal.alloc_allocated, $"cDAC: {d.alloc_allocated:x}, DAC: {detailsLocal.alloc_allocated:x}");
                Debug.Assert(d.mark_array == detailsLocal.mark_array, $"cDAC: {d.mark_array:x}, DAC: {detailsLocal.mark_array:x}");
                Debug.Assert(d.current_c_gc_state == detailsLocal.current_c_gc_state, $"cDAC: {d.current_c_gc_state:x}, DAC: {detailsLocal.current_c_gc_state:x}");
                Debug.Assert(d.next_sweep_obj == detailsLocal.next_sweep_obj, $"cDAC: {d.next_sweep_obj:x}, DAC: {detailsLocal.next_sweep_obj:x}");
                Debug.Assert(d.saved_sweep_ephemeral_seg == detailsLocal.saved_sweep_ephemeral_seg, $"cDAC: {d.saved_sweep_ephemeral_seg:x}, DAC: {detailsLocal.saved_sweep_ephemeral_seg:x}");
                Debug.Assert(d.saved_sweep_ephemeral_start == detailsLocal.saved_sweep_ephemeral_start, $"cDAC: {d.saved_sweep_ephemeral_start:x}, DAC: {detailsLocal.saved_sweep_ephemeral_start:x}");
                Debug.Assert(d.background_saved_lowest_address == detailsLocal.background_saved_lowest_address, $"cDAC: {d.background_saved_lowest_address:x}, DAC: {detailsLocal.background_saved_lowest_address:x}");
                Debug.Assert(d.background_saved_highest_address == detailsLocal.background_saved_highest_address, $"cDAC: {d.background_saved_highest_address:x}, DAC: {detailsLocal.background_saved_highest_address:x}");

                // Verify generation table data
                for (int i = 0; i < GCConstants.DAC_NUMBERGENERATIONS; i++)
                {
                    Debug.Assert(d.generation_table[i].start_segment == detailsLocal.generation_table[i].start_segment, $"cDAC gen[{i}].start_segment: {d.generation_table[i].start_segment:x}, DAC: {detailsLocal.generation_table[i].start_segment:x}");
                    Debug.Assert(d.generation_table[i].allocation_start == detailsLocal.generation_table[i].allocation_start, $"cDAC gen[{i}].allocation_start: {d.generation_table[i].allocation_start:x}, DAC: {detailsLocal.generation_table[i].allocation_start:x}");
                    Debug.Assert(d.generation_table[i].allocContextPtr == detailsLocal.generation_table[i].allocContextPtr, $"cDAC gen[{i}].allocContextPtr: {d.generation_table[i].allocContextPtr:x}, DAC: {detailsLocal.generation_table[i].allocContextPtr:x}");
                    Debug.Assert(d.generation_table[i].allocContextLimit == detailsLocal.generation_table[i].allocContextLimit, $"cDAC gen[{i}].allocContextLimit: {d.generation_table[i].allocContextLimit:x}, DAC: {detailsLocal.generation_table[i].allocContextLimit:x}");
                }

                Debug.Assert(d.ephemeral_heap_segment == detailsLocal.ephemeral_heap_segment, $"cDAC: {d.ephemeral_heap_segment:x}, DAC: {detailsLocal.ephemeral_heap_segment:x}");

                // Verify finalization fill pointers
                for (int i = 0; i < GCConstants.DAC_NUMBERGENERATIONS + 3; i++)
                {
                    Debug.Assert(d.finalization_fill_pointers[i] == detailsLocal.finalization_fill_pointers[i], $"cDAC finalization_fill_pointers[{i}]: {d.finalization_fill_pointers[i]:x}, DAC: {detailsLocal.finalization_fill_pointers[i]:x}");
                }

                Debug.Assert(d.lowest_address == detailsLocal.lowest_address, $"cDAC: {d.lowest_address:x}, DAC: {detailsLocal.lowest_address:x}");
                Debug.Assert(d.highest_address == detailsLocal.highest_address, $"cDAC: {d.highest_address:x}, DAC: {detailsLocal.highest_address:x}");
                Debug.Assert(d.card_table == detailsLocal.card_table, $"cDAC: {d.card_table:x}, DAC: {detailsLocal.card_table:x}");
            }
        }
#endif

        return hr;
    }

    [GeneratedComClass]
    internal sealed partial class SOSHandleEnum : ISOSHandleEnum
    {
        private readonly Lock _apiLock;
        private readonly Target _target;
        private readonly SOSHandleData[] _handles;
        private readonly ISOSHandleEnum? _legacyHandleEnum;
        private uint _index;

        public SOSHandleEnum(Target target, HandleType[] types, ISOSHandleEnum? legacyHandleEnum, Lock apiLock)
        {
            _apiLock = apiLock;
            _target = target;
            _legacyHandleEnum = legacyHandleEnum;
            _handles = GetHandles(types);
        }

        private SOSHandleData[] GetHandles(HandleType[] types)
        {
            IGC gc = _target.Contracts.GC;
            List<HandleData> handles = gc.GetHandles(types);

            TargetPointer appDomain = _target.Contracts.Loader.GetAppDomain();
            ClrDataAddress appDomainClrAddress = appDomain.ToClrDataAddress(_target);

            SOSHandleData[] sosHandles = new SOSHandleData[handles.Count];
            for (int i = 0; i < handles.Count; i++)
            {
                HandleData h = handles[i];
                sosHandles[i] = new SOSHandleData
                {
                    AppDomain = appDomainClrAddress,
                    Handle = h.Handle.ToClrDataAddress(_target),
                    Secondary = h.Secondary.ToClrDataAddress(_target),
                    Type = h.Type,
                    StrongReference = h.StrongReference ? 1 : 0,
                    RefCount = h.RefCount,
                    JupiterRefCount = 0,
                    IsPegged = 0,
                };
            }

            return sosHandles;
        }

        int ISOSHandleEnum.Next(uint count, SOSHandleData[] handles, DacNullableByRef<uint> pNeeded)
        {
            using Lock.Scope scope = _apiLock.EnterScope();
            int hr = HResults.S_OK;
            try
            {
                if (pNeeded.IsNullRef || handles is null)
                    throw new NullReferenceException();

                uint written = 0;
                while (written < count && _index < _handles.Length)
                    handles[written++] = _handles[(int)_index++];

                pNeeded.Value = written;
                hr = _index < _handles.Length ? HResults.S_FALSE : HResults.S_OK;
            }
            catch (System.Exception ex)
            {
                hr = ex.HResult;
            }
#if DEBUG
            if (_legacyHandleEnum is not null)
            {
                SOSHandleData[] handlesLocal = new SOSHandleData[count];
                uint neededLocal = 0;
                int hrLocal = _legacyHandleEnum.Next(count, handlesLocal, new(ref neededLocal));
                Debug.ValidateHResult(hr, hrLocal);
                if (hr == HResults.S_OK || hr == HResults.S_FALSE)
                {
                    Debug.Assert(pNeeded.Value == neededLocal, $"cDAC: {pNeeded.Value}, DAC: {neededLocal}");
                    for (int i = 0; i < neededLocal; i++)
                    {
                        Debug.Assert(handles[i].AppDomain == handlesLocal[i].AppDomain, $"cDAC: {handles[i].AppDomain:x}, DAC: {handlesLocal[i].AppDomain:x}");
                        Debug.Assert(handles[i].Handle == handlesLocal[i].Handle, $"cDAC: {handles[i].Handle:x}, DAC: {handlesLocal[i].Handle:x}");
                        Debug.Assert(handles[i].Secondary == handlesLocal[i].Secondary, $"cDAC: {handles[i].Secondary:x}, DAC: {handlesLocal[i].Secondary:x}");
                        Debug.Assert(handles[i].Type == handlesLocal[i].Type, $"cDAC: {handles[i].Type}, DAC: {handlesLocal[i].Type}");
                        Debug.Assert(handles[i].StrongReference == handlesLocal[i].StrongReference, $"cDAC: {handles[i].StrongReference}, DAC: {handlesLocal[i].StrongReference}");
                        Debug.Assert(handles[i].RefCount == handlesLocal[i].RefCount, $"cDAC: {handles[i].RefCount}, DAC: {handlesLocal[i].RefCount}");
                        Debug.Assert(handles[i].JupiterRefCount == handlesLocal[i].JupiterRefCount, $"cDAC: {handles[i].JupiterRefCount}, DAC: {handlesLocal[i].JupiterRefCount}");
                        Debug.Assert(handles[i].IsPegged == handlesLocal[i].IsPegged, $"cDAC: {handles[i].IsPegged}, DAC: {handlesLocal[i].IsPegged}");
                    }
                }
            }
#endif
            return hr;
        }

        int ISOSEnum.Skip(uint count)
        {
            using Lock.Scope scope = _apiLock.EnterScope();
            _index += count;
#if DEBUG
            _legacyHandleEnum?.Skip(count);
#endif
            return HResults.S_OK;
        }
        int ISOSEnum.Reset()
        {
            using Lock.Scope scope = _apiLock.EnterScope();
            _index = 0;
#if DEBUG
            _legacyHandleEnum?.Reset();
#endif
            return HResults.S_OK;
        }
        int ISOSEnum.GetCount(DacNullableByRef<uint> pCount)
        {
            using Lock.Scope scope = _apiLock.EnterScope();
            if (pCount.IsNullRef) return HResults.E_POINTER;
            pCount.Value = (uint)_handles.Length;
#if DEBUG
            if (_legacyHandleEnum is not null)
            {
                uint countLocal = 0;
                _legacyHandleEnum.GetCount(new(ref countLocal));
                Debug.Assert(countLocal == (uint)_handles.Length);
            }
#endif
            return HResults.S_OK;
        }
    }

    [GeneratedComClass]
    internal sealed partial class SOSMemoryEnum : ISOSMemoryEnum
    {
        private readonly Lock _apiLock;
        private readonly SOSMemoryRegion[] _regions;
        private readonly ISOSMemoryEnum? _legacyMemoryEnum;
        private uint _index;

        public SOSMemoryEnum(Target target, IReadOnlyList<GCMemoryRegionData> regions, ISOSMemoryEnum? legacyMemoryEnum, Lock apiLock)
        {
            _apiLock = apiLock;
            _legacyMemoryEnum = legacyMemoryEnum;
            _regions = new SOSMemoryRegion[regions.Count];
            for (int i = 0; i < regions.Count; i++)
            {
                _regions[i] = new SOSMemoryRegion
                {
                    Start = regions[i].Start.ToClrDataAddress(target),
                    Size = (ClrDataAddress)regions[i].Size,
                    ExtraData = (ClrDataAddress)regions[i].ExtraData,
                    Heap = regions[i].Heap,
                };
            }
        }

        public SOSMemoryEnum(SOSMemoryRegion[] regions, ISOSMemoryEnum? legacyMemoryEnum, Lock apiLock)
        {
            _apiLock = apiLock;
            _regions = regions;
            _legacyMemoryEnum = legacyMemoryEnum;
        }

        int ISOSMemoryEnum.Next(uint count, SOSMemoryRegion[] memRegions, DacNullableByRef<uint> pNeeded)
        {
            using Lock.Scope scope = _apiLock.EnterScope();
            int hr = HResults.S_OK;
            try
            {
                if (pNeeded.IsNullRef || memRegions is null)
                    throw new NullReferenceException();

                uint written = 0;
                while (written < count && _index < _regions.Length)
                    memRegions[written++] = _regions[(int)_index++];

                pNeeded.Value = written;
                hr = written < count ? HResults.S_FALSE : HResults.S_OK;
            }
            catch (System.Exception ex)
            {
                hr = ex.HResult;
            }
#if DEBUG
            if (_legacyMemoryEnum is not null)
            {
                SOSMemoryRegion[] regionsLocal = new SOSMemoryRegion[count];
                uint neededLocal = 0;
                int hrLocal = _legacyMemoryEnum.Next(count, regionsLocal, new(ref neededLocal));
                Debug.ValidateHResult(hr, hrLocal);
                if (hr == HResults.S_OK || hr == HResults.S_FALSE)
                {
                    Debug.Assert(pNeeded.Value == neededLocal, $"cDAC: {pNeeded.Value}, DAC: {neededLocal}");
                    for (int i = 0; i < neededLocal; i++)
                    {
                        Debug.Assert(memRegions[i].Start == regionsLocal[i].Start, $"cDAC: {memRegions[i].Start:x}, DAC: {regionsLocal[i].Start:x}");
                        Debug.Assert(memRegions[i].Size == regionsLocal[i].Size, $"cDAC: {memRegions[i].Size:x}, DAC: {regionsLocal[i].Size:x}");
                        Debug.Assert(memRegions[i].ExtraData == regionsLocal[i].ExtraData, $"cDAC: {memRegions[i].ExtraData:x}, DAC: {regionsLocal[i].ExtraData:x}");
                        Debug.Assert(memRegions[i].Heap == regionsLocal[i].Heap, $"cDAC: {memRegions[i].Heap}, DAC: {regionsLocal[i].Heap}");
                    }
                }
            }
#endif
            return hr;
        }

        int ISOSEnum.Skip(uint count)
        {
            using Lock.Scope scope = _apiLock.EnterScope();
            _index += count;
#if DEBUG
            _legacyMemoryEnum?.Skip(count);
#endif
            return HResults.S_OK;
        }

        int ISOSEnum.Reset()
        {
            using Lock.Scope scope = _apiLock.EnterScope();
            _index = 0;
#if DEBUG
            _legacyMemoryEnum?.Reset();
#endif
            return HResults.S_OK;
        }

        int ISOSEnum.GetCount(DacNullableByRef<uint> pCount)
        {
            using Lock.Scope scope = _apiLock.EnterScope();
            if (pCount.IsNullRef)
                return HResults.E_POINTER;
            pCount.Value = (uint)_regions.Length;
#if DEBUG
            if (_legacyMemoryEnum is not null)
            {
                uint countLocal = 0;
                _legacyMemoryEnum.GetCount(new(ref countLocal));
                Debug.Assert(countLocal == (uint)_regions.Length);
            }
#endif
            return HResults.S_OK;
        }
    }

    int ISOSDacInterface.GetHandleEnum(DacComNullableByRef<ISOSHandleEnum> ppHandleEnum)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            IGC gc = _target.Contracts.GC;
            HandleType[] supportedHandleTypes = gc.GetSupportedHandleTypes();
            ISOSHandleEnum? legacyHandleEnum = null;
#if DEBUG
            if (_legacyImpl is not null)
            {
                DacComNullableByRef<ISOSHandleEnum> legacyOut = new(isNullRef: false);
                int hrLocal = _legacyImpl.GetHandleEnum(legacyOut);
                Debug.ValidateHResult(hr, hrLocal);
                legacyHandleEnum = legacyOut.Interface;
            }
#endif
            ppHandleEnum.Interface = new SOSHandleEnum(_target, supportedHandleTypes, legacyHandleEnum, _apiLock);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
        return hr;
    }
    int ISOSDacInterface.GetHandleEnumForGC(uint gen, DacComNullableByRef<ISOSHandleEnum> ppHandleEnum)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }
    int ISOSDacInterface.GetHandleEnumForTypes([In, MarshalUsing(CountElementName = "count")] uint[] types, uint count, DacComNullableByRef<ISOSHandleEnum> ppHandleEnum)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            ISOSHandleEnum? legacyHandleEnum = null;
#if DEBUG
            if (_legacyImpl is not null)
            {
                DacComNullableByRef<ISOSHandleEnum> legacyOut = new(isNullRef: false);
                int hrLocal = _legacyImpl.GetHandleEnumForTypes(types, count, legacyOut);
                Debug.ValidateHResult(hr, hrLocal);
                legacyHandleEnum = legacyOut.Interface;
            }
#endif
            IGC gc = _target.Contracts.GC;
            HandleType[] handleTypes = gc.GetHandleTypes(types);
            ppHandleEnum.Interface = new SOSHandleEnum(_target, handleTypes, legacyHandleEnum, _apiLock);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
        return hr;
    }
    int ISOSDacInterface.GetHeapAllocData(uint count, nint data, DacNullableByRef<uint> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }
    int ISOSDacInterface.GetHeapAnalyzeData(ClrDataAddress addr, DacNullableByRef<DacpGcHeapAnalyzeData> data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (addr == 0 || data.IsNullRef)
                throw new ArgumentException();

            IGC gc = _target.Contracts.GC;
            string[] gcIdentifiers = gc.GetGCIdentifiers();

            // doesn't make sense to call this on WKS mode
            if (!gcIdentifiers.Contains(GCIdentifiers.Server))
                throw Marshal.GetExceptionForHR(HResults.E_FAIL)!;

            GCHeapData heapData = gc.GetHeapData(addr.ToTargetPointer(_target));

            ref DacpGcHeapAnalyzeData d = ref data.Value;
            d.heapAddr = addr;
            d.internal_root_array = (heapData.InternalRootArray ?? TargetPointer.Null).ToClrDataAddress(_target);
            d.internal_root_array_index = (heapData.InternalRootArrayIndex ?? default).Value;
            d.heap_analyze_success = (heapData.HeapAnalyzeSuccess ?? false) ? (int)Interop.BOOL.TRUE : (int)Interop.BOOL.FALSE;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            DacpGcHeapAnalyzeData dataLocal = default;
            int hrLocal = _legacyImpl.GetHeapAnalyzeData(addr, new(ref dataLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                ref DacpGcHeapAnalyzeData d = ref data.Value;
                Debug.Assert(d.heapAddr == dataLocal.heapAddr, $"cDAC: {d.heapAddr:x}, DAC: {dataLocal.heapAddr:x}");
                Debug.Assert(d.internal_root_array == dataLocal.internal_root_array, $"cDAC: {d.internal_root_array:x}, DAC: {dataLocal.internal_root_array:x}");
                Debug.Assert(d.internal_root_array_index == dataLocal.internal_root_array_index, $"cDAC: {d.internal_root_array_index}, DAC: {dataLocal.internal_root_array_index}");
                Debug.Assert(d.heap_analyze_success == dataLocal.heap_analyze_success, $"cDAC: {d.heap_analyze_success}, DAC: {dataLocal.heap_analyze_success}");
            }
        }
#endif

        return hr;
    }
    int ISOSDacInterface.GetHeapAnalyzeStaticData(DacNullableByRef<DacpGcHeapAnalyzeData> data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (data.IsNullRef)
                throw new ArgumentException();

            IGC gc = _target.Contracts.GC;
            string[] gcIdentifiers = gc.GetGCIdentifiers();

            // doesn't make sense to call this on SVR mode
            if (!gcIdentifiers.Contains(GCIdentifiers.Workstation))
                throw Marshal.GetExceptionForHR(HResults.E_FAIL)!;

            // For workstation GC, use GetHeapData()
            GCHeapData heapData = gc.GetHeapData();

            ref DacpGcHeapAnalyzeData d = ref data.Value;
            d.heapAddr = 0; // Not applicable for static data
            d.internal_root_array = (heapData.InternalRootArray ?? TargetPointer.Null).ToClrDataAddress(_target);
            d.internal_root_array_index = (heapData.InternalRootArrayIndex ?? default).Value;
            d.heap_analyze_success = (heapData.HeapAnalyzeSuccess ?? false) ? (int)Interop.BOOL.TRUE : (int)Interop.BOOL.FALSE;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            DacpGcHeapAnalyzeData dataLocal = default;
            int hrLocal = _legacyImpl.GetHeapAnalyzeStaticData(new(ref dataLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                ref DacpGcHeapAnalyzeData d = ref data.Value;
                Debug.Assert(d.heapAddr == dataLocal.heapAddr, $"cDAC: {d.heapAddr:x}, DAC: {dataLocal.heapAddr:x}");
                Debug.Assert(d.internal_root_array == dataLocal.internal_root_array, $"cDAC: {d.internal_root_array:x}, DAC: {dataLocal.internal_root_array:x}");
                Debug.Assert(d.internal_root_array_index == dataLocal.internal_root_array_index, $"cDAC: {d.internal_root_array_index}, DAC: {dataLocal.internal_root_array_index}");
                Debug.Assert(d.heap_analyze_success == dataLocal.heap_analyze_success, $"cDAC: {d.heap_analyze_success}, DAC: {dataLocal.heap_analyze_success}");
            }
        }
#endif

        return hr;
    }
    int ISOSDacInterface.GetHeapSegmentData(ClrDataAddress seg, DacNullableByRef<DacpHeapSegmentData> data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (seg == 0 || data.IsNullRef)
                throw new ArgumentException();

            IGC gc = _target.Contracts.GC;
            string[] gcIdentifiers = gc.GetGCIdentifiers();
            GCHeapSegmentData segmentData = gc.GetHeapSegmentData(seg.ToTargetPointer(_target));

            ref DacpHeapSegmentData d = ref data.Value;
            d.segmentAddr = seg;
            d.allocated = segmentData.Allocated.ToClrDataAddress(_target);
            d.committed = segmentData.Committed.ToClrDataAddress(_target);
            d.reserved = segmentData.Reserved.ToClrDataAddress(_target);
            d.used = segmentData.Used.ToClrDataAddress(_target);
            d.mem = segmentData.Mem.ToClrDataAddress(_target);
            d.next = segmentData.Next.ToClrDataAddress(_target);
            d.gc_heap = segmentData.Heap.ToClrDataAddress(_target);
            d.flags = (nuint)segmentData.Flags.Value;
            d.background_allocated = segmentData.BackgroundAllocated.ToClrDataAddress(_target);

            // TODO: Compute highAllocMark - need to determine if this is the ephemeral segment
            // and get the allocation mark from the appropriate heap data
            // For now, use allocated as a fallback (similar to non-ephemeral segments in legacy code)
            d.highAllocMark = d.allocated;

            GCHeapData heapData = gcIdentifiers.Contains(GCIdentifiers.Server) ? gc.GetHeapData(segmentData.Heap) : gc.GetHeapData();
            if (seg.ToTargetPointer(_target) == heapData.EphemeralHeapSegment)
            {
                d.highAllocMark = heapData.AllocAllocated.ToClrDataAddress(_target);
            }
            else
            {
                d.highAllocMark = d.allocated;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            DacpHeapSegmentData dataLocal = default;
            int hrLocal = _legacyImpl.GetHeapSegmentData(seg, new(ref dataLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                ref DacpHeapSegmentData d = ref data.Value;
                Debug.Assert(d.segmentAddr == dataLocal.segmentAddr, $"segmentAddr - cDAC: {d.segmentAddr:x}, DAC: {dataLocal.segmentAddr:x}");
                Debug.Assert(d.allocated == dataLocal.allocated, $"allocated - cDAC: {d.allocated:x}, DAC: {dataLocal.allocated:x}");
                Debug.Assert(d.committed == dataLocal.committed, $"committed - cDAC: {d.committed:x}, DAC: {dataLocal.committed:x}");
                Debug.Assert(d.reserved == dataLocal.reserved, $"reserved - cDAC: {d.reserved:x}, DAC: {dataLocal.reserved:x}");
                Debug.Assert(d.used == dataLocal.used, $"used - cDAC: {d.used:x}, DAC: {dataLocal.used:x}");
                Debug.Assert(d.mem == dataLocal.mem, $"mem - cDAC: {d.mem:x}, DAC: {dataLocal.mem:x}");
                Debug.Assert(d.next == dataLocal.next, $"next - cDAC: {d.next:x}, DAC: {dataLocal.next:x}");
                Debug.Assert(d.gc_heap == dataLocal.gc_heap, $"gc_heap - cDAC: {d.gc_heap:x}, DAC: {dataLocal.gc_heap:x}");
                Debug.Assert(d.highAllocMark == dataLocal.highAllocMark, $"highAllocMark - cDAC: {d.highAllocMark:x}, DAC: {dataLocal.highAllocMark:x}");
                Debug.Assert(d.flags == dataLocal.flags, $"flags - cDAC: {d.flags:x}, DAC: {dataLocal.flags:x}");
                Debug.Assert(d.background_allocated == dataLocal.background_allocated, $"background_allocated - cDAC: {d.background_allocated:x}, DAC: {dataLocal.background_allocated:x}");
            }
        }
#endif

        return hr;
    }

    int ISOSDacInterface.GetHillClimbingLogEntry(ClrDataAddress addr, nint data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        // This API is not implemented by the legacy DAC
        int hr = HResults.E_NOTIMPL;

#if DEBUG
        if (_legacyImpl is not null)
        {
            int hrLocal = _legacyImpl.GetHillClimbingLogEntry(addr, data);
            Debug.ValidateHResult(hr, hrLocal);
        }
#endif

        return hr;
    }
    int ISOSDacInterface.GetILForModule(ClrDataAddress moduleAddr, int rva, DacNullableByRef<ClrDataAddress> il)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (moduleAddr == 0 || il.IsNullRef)
                throw new ArgumentException();

            Contracts.ILoader loader = _target.Contracts.Loader;
            TargetPointer module = moduleAddr.ToTargetPointer(_target);
            Contracts.ModuleHandle moduleHandle = loader.GetModuleHandleFromModulePtr(module);
            TargetPointer peAssemblyPtr = loader.GetPEAssembly(moduleHandle);
            il.Value = loader.GetILAddr(peAssemblyPtr, rva).ToClrDataAddress(_target);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl is not null)
        {
            ClrDataAddress ilLocal = 0;
            int hrLocal = _legacyImpl.GetILForModule(moduleAddr, rva, new(ref ilLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(il.Value == ilLocal, $"cDAC: {il.Value:x}, DAC: {ilLocal:x}");
            }
        }
#endif
        return hr;
    }
    int ISOSDacInterface.GetJitHelperFunctionName(ClrDataAddress ip, uint count, Span<byte> name, DacNullableByRef<uint> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (!_target.Contracts.AuxiliarySymbols.TryGetAuxiliarySymbolName(ip.ToTargetPointer(_target), out string? symbolName))
                throw new ArgumentException();

            uint needed = 0;
            OutputBufferHelpers.CopyUtf8StringToBuffer(name, new(ref needed), symbolName);
            if (needed > count && !name.IsNull())
                throw Marshal.GetExceptionForHR(HResults.E_FAIL)!;
            pNeeded.TrySet(needed);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl is not null)
        {
            byte[]? nameLocal = !name.IsNull() && count > 0 ? new byte[count] : null;
            uint neededLocal = 0;
            int hrLocal = _legacyImpl.GetJitHelperFunctionName(ip, count, nameLocal, new(ref neededLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pNeeded.IsNullRef || pNeeded.Value == neededLocal);
                Debug.Assert(name.IsNull() || name.Slice(0, (int)neededLocal).SequenceEqual(nameLocal!.AsSpan(0, (int)neededLocal)));
            }
        }
#endif

        return hr;
    }
    int ISOSDacInterface.GetJitManagerList(uint count, Span<DacpJitManagerInfo> managers, DacNullableByRef<uint> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (!managers.IsNull())
            {
                if (count >= 1)
                {
                    managers[0] = default;
                    Contracts.JitManagerInfo jitManagerInfo = _target.Contracts.ExecutionManager.GetJitManagerInfo(JitManagerKind.EE)!.Value;
                    managers[0].managerAddr = jitManagerInfo.ManagerAddress.ToClrDataAddress(_target);
                    managers[0].codeType = jitManagerInfo.CodeType;
                    managers[0].ptrHeapList = jitManagerInfo.HeapListAddress.ToClrDataAddress(_target);
                }
            }
            else
            {
                pNeeded.TrySet(1);
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl is not null)
        {
            if (!managers.IsNull())
            {
                DacpJitManagerInfo managerLocal = default;
                int hrLocal = _legacyImpl.GetJitManagerList(count, MemoryMarshal.CreateSpan(ref managerLocal, 1), default);
                Debug.ValidateHResult(hr, hrLocal);
                if (hr == HResults.S_OK && count >= 1)
                {
                    Debug.Assert(managers[0].managerAddr == managerLocal.managerAddr);
                    Debug.Assert(managers[0].codeType == managerLocal.codeType);
                    Debug.Assert(managers[0].ptrHeapList == managerLocal.ptrHeapList);
                }
            }
            else
            {
                uint neededLocal = 0;
                int hrLocal = _legacyImpl.GetJitManagerList(0, default, new(ref neededLocal));
                Debug.ValidateHResult(hr, hrLocal);
                if (hr == HResults.S_OK && !pNeeded.IsNullRef)
                {
                    Debug.Assert(pNeeded.Value == neededLocal);
                }
            }
        }
#endif
        return hr;
    }

    private bool IsJumpAbs64(TargetPointer pThunk)
        => 0xD5 == _target.Read<byte>(pThunk) &&
           0x00 == _target.Read<byte>(pThunk + 1) &&
           0xA1 == _target.Read<byte>(pThunk + 2);

    private bool IsJumpMovRax64(TargetPointer pThunk)
        => 0x48 == _target.Read<byte>(pThunk) &&
           0xB8 == _target.Read<byte>(pThunk + 1) &&
           0xFF == _target.Read<byte>(pThunk + 10) &&
           0xE0 == _target.Read<byte>(pThunk + 11);

    private bool IsJumpRel64(TargetPointer pThunk)
        => IsJumpAbs64(pThunk) || IsJumpMovRax64(pThunk);

    private TargetPointer DecodeJump64(TargetPointer pThunk)
    {
        Debug.Assert(IsJumpRel64(pThunk), "Expected a jump thunk");

        // The immediate follows the 3-byte jmpabs opcode or the 2-byte mov rax opcode.
        return IsJumpAbs64(pThunk)
            ? _target.ReadPointer(pThunk + 3)
            : _target.ReadPointer(pThunk + 2);
    }

    int ISOSDacInterface.GetJumpThunkTarget(nint ctx, DacNullableByRef<ClrDataAddress> targetIP, DacNullableByRef<ClrDataAddress> targetMD)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (ctx == 0 || targetIP.IsNullRef || targetMD.IsNullRef)
                throw new ArgumentException();
            // API is implemented for x64 only
            if (_target.Contracts.RuntimeInfo.GetTargetArchitecture() != RuntimeInfoArchitecture.X64)
                throw Marshal.GetExceptionForHR(HResults.E_FAIL)!;

            IPlatformAgnosticContext context = IPlatformAgnosticContext.GetContextForPlatform(_target);

            // Context is not stored in the target, but in our own process
            context.FillFromBuffer(new Span<byte>((void*)ctx, (int)context.Size));
            TargetPointer pThunk = context.InstructionPointer.AsTargetPointer;

            if (IsJumpRel64(pThunk))
            {
                targetMD.Value = 0;
                targetIP.Value = DecodeJump64(pThunk).ToClrDataAddress(_target);
            }
            else
            {
                hr = HResults.E_FAIL;
            }

        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            ClrDataAddress targetIPLocal = 0;
            ClrDataAddress targetMDLocal = 0;
            int hrLocal = _legacyImpl.GetJumpThunkTarget(ctx, new(ref targetIPLocal), new(ref targetMDLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(targetIP.Value == targetIPLocal, $"cDAC: {targetIP.Value:x}, DAC: {targetIPLocal:x}");
                Debug.Assert(targetMD.Value == targetMDLocal, $"cDAC: {targetMD.Value:x}, DAC: {targetMDLocal:x}");
            }
        }
#endif

        return hr;
    }
    int ISOSDacInterface.GetMethodDescData(ClrDataAddress addr, ClrDataAddress ip, DacNullableByRef<DacpMethodDescData> data, uint cRevertedRejitVersions, Span<DacpReJitData> rgRevertedRejitData, DacNullableByRef<uint> pcNeededRevertedRejitData)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (addr == 0)
                throw new ArgumentException();
            if (cRevertedRejitVersions != 0 && rgRevertedRejitData.IsNull())
                throw new ArgumentException();
            if (!rgRevertedRejitData.IsNull() && pcNeededRevertedRejitData.IsNullRef)
                // If you're asking for reverted rejit data, you'd better ask for the number of
                // elements we return
                throw new ArgumentException();
            Contracts.IRuntimeTypeSystem rtsContract = _target.Contracts.RuntimeTypeSystem;

            TargetPointer methodDesc = addr.ToTargetPointer(_target);
            Contracts.MethodDescHandle methodDescHandle = GetValidatedMethodDescHandle(rtsContract, methodDesc);
            Contracts.ICodeVersions nativeCodeContract = _target.Contracts.CodeVersions;
            Contracts.IReJIT rejitContract = _target.Contracts.ReJIT;

            if (!rgRevertedRejitData.IsNull())
            {
                rgRevertedRejitData.Clear();
            }
            pcNeededRevertedRejitData.TrySet(0);

            NativeCodeVersionHandle requestedNativeCodeVersion;
            NativeCodeVersionHandle? activeNativeCodeVersion = null;
            if (ip != 0)
            {
                requestedNativeCodeVersion = nativeCodeContract.GetNativeCodeVersionForIP(ip.ToTargetCodePointer(_target));
            }
            else
            {
                requestedNativeCodeVersion = nativeCodeContract.GetActiveNativeCodeVersion(new TargetPointer(methodDesc));
                activeNativeCodeVersion = requestedNativeCodeVersion;
            }

            ref DacpMethodDescData d = ref data.Value;
            d.requestedIP = ip;
            d.bIsDynamic = rtsContract.IsDynamicMethod(methodDescHandle) ? 1 : 0;
            d.wSlotNumber = rtsContract.GetSlotNumber(methodDescHandle);
            TargetCodePointer nativeCodeAddr = TargetCodePointer.Null;
            if (requestedNativeCodeVersion.Valid)
            {
                nativeCodeAddr = nativeCodeContract.GetNativeCode(requestedNativeCodeVersion);
            }
            if (nativeCodeAddr != TargetCodePointer.Null)
            {
                d.bHasNativeCode = 1;
                d.NativeCodeAddr = _target.Contracts.ExecutionManager.GetDiagnosticCodeStartFromEntryPoint(nativeCodeAddr).ToAddress(_target).ToClrDataAddress(_target);
            }
            else
            {
                d.bHasNativeCode = 0;
                d.NativeCodeAddr = 0xffffffff_fffffffful;
            }
            if (rtsContract.HasNativeCodeSlot(methodDescHandle))
            {
                d.AddressOfNativeCodeSlot = rtsContract.GetAddressOfNativeCodeSlot(methodDescHandle).ToClrDataAddress(_target);
            }
            else
            {
                d.AddressOfNativeCodeSlot = 0;
            }
            d.MDToken = rtsContract.GetMethodToken(methodDescHandle);
            d.MethodDescPtr = addr;
            TargetPointer methodTableAddr = rtsContract.GetMethodTable(methodDescHandle);
            d.MethodTablePtr = methodTableAddr.ToClrDataAddress(_target);
            ITypeHandle typeHandle = rtsContract.GetTypeHandle(methodTableAddr);
            d.ModulePtr = rtsContract.GetModule(typeHandle).ToClrDataAddress(_target);

            // If rejit info is appropriate, get the following:
            //     * ReJitInfo for the current, active version of the method
            //     * ReJitInfo for the requested IP (for !ip2md and !u)
            //     * ReJitInfos for all reverted versions of the method (up to
            //         cRevertedRejitVersions)
            //
            // Minidumps will not have all this rejit info, and failure to get rejit info
            // should not be fatal.  So enclose all rejit stuff in a try.
            try
            {
                if (activeNativeCodeVersion is null || !activeNativeCodeVersion.Value.Valid)
                {
                    activeNativeCodeVersion = nativeCodeContract.GetActiveNativeCodeVersion(new TargetPointer(methodDesc));
                }

                if (activeNativeCodeVersion is null || !activeNativeCodeVersion.Value.Valid)
                {
                    throw new InvalidOperationException("No active native code version found");
                }

                // Active ReJitInfo
                CopyNativeCodeVersionToReJitData(
                    activeNativeCodeVersion.Value,
                    activeNativeCodeVersion.Value,
                    ref d.rejitDataCurrent);

                // Requested ReJitInfo
                Debug.Assert(d.rejitDataRequested.rejitID == 0);
                if (ip != 0 && requestedNativeCodeVersion.Valid)
                {
                    CopyNativeCodeVersionToReJitData(
                        requestedNativeCodeVersion,
                        activeNativeCodeVersion.Value,
                        ref d.rejitDataRequested);
                }

                // Total number of jitted rejit versions
                int cJittedRejitVersions = rejitContract.GetRejitIds(_target, methodDescHandle.Address).Count();
                d.cJittedRejitVersions = (uint)cJittedRejitVersions;

                // Reverted ReJitInfos
                if (rgRevertedRejitData.IsNull())
                {
                    // No reverted rejit versions will be returned, but maybe caller wants a
                    // count of all versions
                    pcNeededRevertedRejitData.TrySet(d.cJittedRejitVersions);
                }
                else
                {
                    // Caller wants some reverted rejit versions.  Gather reverted rejit version data to return

                    // Returns all available rejitids, including the rejitid for the one non-reverted
                    // current version.
                    List<TargetNUInt> reJitIds = rejitContract.GetRejitIds(_target, methodDescHandle.Address).ToList();

                    // Go through rejitids.  For each reverted one, populate a entry in rgRevertedRejitData
                    uint iRejitDataReverted = 0;
                    ILCodeVersionHandle activeVersion = nativeCodeContract.GetActiveILCodeVersion(methodDesc);
                    TargetNUInt activeVersionId = rejitContract.GetRejitId(activeVersion);
                    for (int i = 0; (i < reJitIds.Count) && (iRejitDataReverted < cRevertedRejitVersions); i++)
                    {
                        ILCodeVersionHandle ilCodeVersion = nativeCodeContract.GetILCodeVersions(methodDesc)
                            .FirstOrDefault(ilcode => rejitContract.GetRejitId(ilcode) == reJitIds[i],
                                ILCodeVersionHandle.Invalid);

                        if (!ilCodeVersion.IsValid || rejitContract.GetRejitId(ilCodeVersion) == activeVersionId)
                        {
                            continue;
                        }

                        NativeCodeVersionHandle activeRejitChild = nativeCodeContract.GetActiveNativeCodeVersionForILCodeVersion(methodDesc, ilCodeVersion);
                        CopyNativeCodeVersionToReJitData(
                            activeRejitChild,
                            activeNativeCodeVersion.Value,
                            ref rgRevertedRejitData[(int)iRejitDataReverted]);

                        iRejitDataReverted++;
                    }
                    // We already checked that pcNeededRevertedRejitData != NULL because rgRevertedRejitData != NULL
                    pcNeededRevertedRejitData.Value = iRejitDataReverted;
                }
            }
            catch (global::System.Exception)
            {
                pcNeededRevertedRejitData.TrySet(0);
            }

            // HAVE_GCCOVER
            if (requestedNativeCodeVersion.Valid)
            {
                // TargetPointer.Null if GCCover information is not available.
                // In certain minidumps, we won't save the GCCover information.
                // (it would be unwise to do so, it is heavy and not a customer scenario).
                d.GCStressCodeCopy = nativeCodeContract.GetGCStressCodeCopy(requestedNativeCodeVersion).ToClrDataAddress(_target);
            }

            // Unlike the legacy implementation, the cDAC does not currently populate
            // data->managedDynamicMethodObject. This field is unused in both SOS and CLRMD
            // and would require accessing CorLib bound managed fields which the cDAC does not
            // currently support. However, it must remain in the return type for compatibility.
            d.managedDynamicMethodObject = 0;
        }
        catch (global::System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            DacpMethodDescData dataLocal = default;
            DacpReJitData[]? rgRevertedRejitDataLocal = null;
            if (!rgRevertedRejitData.IsNull())
            {
                rgRevertedRejitDataLocal = new DacpReJitData[cRevertedRejitVersions];
            }
            uint cNeededRevertedRejitDataLocal = 0;
            int hrLocal = _legacyImpl.GetMethodDescData(
                addr,
                ip,
                new(ref dataLocal),
                cRevertedRejitVersions,
                rgRevertedRejitDataLocal,
                pcNeededRevertedRejitData.IsNullRef ? default : new(ref cNeededRevertedRejitDataLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                ref DacpMethodDescData d = ref data.Value;
                Debug.Assert(d.bHasNativeCode == dataLocal.bHasNativeCode, $"cDAC: {d.bHasNativeCode}, DAC: {dataLocal.bHasNativeCode}");
                Debug.Assert(d.bIsDynamic == dataLocal.bIsDynamic, $"cDAC: {d.bIsDynamic}, DAC: {dataLocal.bIsDynamic}");
                Debug.Assert(d.wSlotNumber == dataLocal.wSlotNumber, $"cDAC: {d.wSlotNumber}, DAC: {dataLocal.wSlotNumber}");
                Debug.Assert(d.NativeCodeAddr == dataLocal.NativeCodeAddr, $"cDAC: {d.NativeCodeAddr:x}, DAC: {dataLocal.NativeCodeAddr:x}");
                Debug.Assert(d.AddressOfNativeCodeSlot == dataLocal.AddressOfNativeCodeSlot, $"cDAC: {d.AddressOfNativeCodeSlot:x}, DAC: {dataLocal.AddressOfNativeCodeSlot:x}");
                Debug.Assert(d.MethodDescPtr == dataLocal.MethodDescPtr, $"cDAC: {d.MethodDescPtr:x}, DAC: {dataLocal.MethodDescPtr:x}");
                Debug.Assert(d.MethodTablePtr == dataLocal.MethodTablePtr, $"cDAC: {d.MethodTablePtr:x}, DAC: {dataLocal.MethodTablePtr:x}");
                Debug.Assert(d.ModulePtr == dataLocal.ModulePtr, $"cDAC: {d.ModulePtr:x}, DAC: {dataLocal.ModulePtr:x}");
                Debug.Assert(d.MDToken == dataLocal.MDToken, $"cDAC: {d.MDToken:x}, DAC: {dataLocal.MDToken:x}");
                Debug.Assert(d.GCInfo == dataLocal.GCInfo, $"cDAC: {d.GCInfo:x}, DAC: {dataLocal.GCInfo:x}");
                Debug.Assert(d.GCStressCodeCopy == dataLocal.GCStressCodeCopy, $"cDAC: {d.GCStressCodeCopy:x}, DAC: {dataLocal.GCStressCodeCopy:x}");
                // managedDynamicMethodObject is not currently populated by the cDAC API and may differ from legacyImpl.
                Debug.Assert(d.managedDynamicMethodObject == 0);
                Debug.Assert(d.requestedIP == dataLocal.requestedIP, $"cDAC: {d.requestedIP:x}, DAC: {dataLocal.requestedIP:x}");
                Debug.Assert(d.cJittedRejitVersions == dataLocal.cJittedRejitVersions, $"cDAC: {d.cJittedRejitVersions}, DAC: {dataLocal.cJittedRejitVersions}");

                // rejitDataCurrent
                Debug.Assert(d.rejitDataCurrent.rejitID == dataLocal.rejitDataCurrent.rejitID, $"cDAC: {d.rejitDataCurrent.rejitID}, DAC: {dataLocal.rejitDataCurrent.rejitID}");
                Debug.Assert(d.rejitDataCurrent.NativeCodeAddr == dataLocal.rejitDataCurrent.NativeCodeAddr, $"cDAC: {d.rejitDataCurrent.NativeCodeAddr:x}, DAC: {dataLocal.rejitDataCurrent.NativeCodeAddr:x}");
                Debug.Assert(d.rejitDataCurrent.flags == dataLocal.rejitDataCurrent.flags, $"cDAC: {d.rejitDataCurrent.flags}, DAC: {dataLocal.rejitDataCurrent.flags}");

                // rejitDataRequested
                Debug.Assert(d.rejitDataRequested.rejitID == dataLocal.rejitDataRequested.rejitID, $"cDAC: {d.rejitDataRequested.rejitID}, DAC: {dataLocal.rejitDataRequested.rejitID}");
                Debug.Assert(d.rejitDataRequested.NativeCodeAddr == dataLocal.rejitDataRequested.NativeCodeAddr, $"cDAC: {d.rejitDataRequested.NativeCodeAddr:x}, DAC: {dataLocal.rejitDataRequested.NativeCodeAddr:x}");
                Debug.Assert(d.rejitDataRequested.flags == dataLocal.rejitDataRequested.flags, $"cDAC: {d.rejitDataRequested.flags}, DAC: {dataLocal.rejitDataRequested.flags}");

                // rgRevertedRejitData
                if (!rgRevertedRejitData.IsNull() && rgRevertedRejitDataLocal != null)
                {
                    Debug.Assert(cNeededRevertedRejitDataLocal == pcNeededRevertedRejitData.Value, $"cDAC: {pcNeededRevertedRejitData.Value}, DAC: {cNeededRevertedRejitDataLocal}");
                    for (int i = 0; i < (int)cNeededRevertedRejitDataLocal; i++)
                    {
                        Debug.Assert(rgRevertedRejitData[i].rejitID == rgRevertedRejitDataLocal[i].rejitID, $"cDAC: {rgRevertedRejitData[i].rejitID}, DAC: {rgRevertedRejitDataLocal[i].rejitID}");
                        Debug.Assert(rgRevertedRejitData[i].NativeCodeAddr == rgRevertedRejitDataLocal[i].NativeCodeAddr, $"cDAC: {rgRevertedRejitData[i].NativeCodeAddr:x}, DAC: {rgRevertedRejitDataLocal[i].NativeCodeAddr:x}");
                        Debug.Assert(rgRevertedRejitData[i].flags == rgRevertedRejitDataLocal[i].flags, $"cDAC: {rgRevertedRejitData[i].flags}, DAC: {rgRevertedRejitDataLocal[i].flags}");
                    }
                }
            }
        }
#endif
        return hr;
    }

    private void CopyNativeCodeVersionToReJitData(
        NativeCodeVersionHandle nativeCodeVersion,
        NativeCodeVersionHandle activeNativeCodeVersion,
        ref DacpReJitData reJitData)
    {
        ICodeVersions cv = _target.Contracts.CodeVersions;
        IReJIT rejit = _target.Contracts.ReJIT;

        ILCodeVersionHandle ilCodeVersion = cv.GetILCodeVersion(nativeCodeVersion);

        TargetCodePointer nativeCode = cv.GetNativeCode(nativeCodeVersion);
        reJitData.NativeCodeAddr = _target.Contracts.ExecutionManager.GetDiagnosticCodeStartFromEntryPoint(nativeCode).Value;
        if (cv.GetSource(ilCodeVersion) != CodeVersionSource.ReJIT)
        {
            reJitData.rejitID = 0;
            reJitData.flags = DacpReJitData.Flags.kActive;
            return;
        }

        reJitData.rejitID = rejit.GetRejitId(ilCodeVersion).Value;

        if (nativeCodeVersion.CodeVersionNodeAddress != activeNativeCodeVersion.CodeVersionNodeAddress ||
            nativeCodeVersion.MethodDescAddress != activeNativeCodeVersion.MethodDescAddress)
        {
            reJitData.flags = DacpReJitData.Flags.kReverted;
        }
        else
        {
            DacpReJitData.Flags flags = DacpReJitData.Flags.kUnknown;
            switch (rejit.GetRejitState(ilCodeVersion))
            {
                // kStateRequested
                case RejitState.Requested:
                    flags = DacpReJitData.Flags.kRequested;
                    break;
                // kStateActive
                case RejitState.Active:
                    flags = DacpReJitData.Flags.kActive;
                    break;
                case RejitState.Unknown:
                    break;
                default:
                    Debug.Fail("Unknown RejitState. cDAC should be updated to understand this new state.");
                    break;
            }
            reJitData.flags = flags;
        }
    }

    int ISOSDacInterface.GetMethodDescFromToken(ClrDataAddress moduleAddr, uint token, DacNullableByRef<ClrDataAddress> methodDesc)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (moduleAddr == 0 || methodDesc.IsNullRef)
                throw new ArgumentException();

            Contracts.ILoader loader = _target.Contracts.Loader;
            TargetPointer module = moduleAddr.ToTargetPointer(_target);
            Contracts.ModuleHandle moduleHandle = loader.GetModuleHandleFromModulePtr(module);
            switch ((EcmaMetadataUtils.TokenType)(token & EcmaMetadataUtils.TokenTypeMask))
            {
                case EcmaMetadataUtils.TokenType.mdtFieldDef:
                    methodDesc.Value = loader.GetModuleLookupMapElement(moduleHandle, ModuleLookupMapKind.FieldDefToDesc, token, out var _).ToClrDataAddress(_target);
                    break;
                case EcmaMetadataUtils.TokenType.mdtMethodDef:
                    methodDesc.Value = loader.GetModuleLookupMapElement(moduleHandle, ModuleLookupMapKind.MethodDefToDesc, token, out var _).ToClrDataAddress(_target);
                    break;
                case EcmaMetadataUtils.TokenType.mdtTypeDef:
                    methodDesc.Value = loader.GetModuleLookupMapElement(moduleHandle, ModuleLookupMapKind.TypeDefToMethodTable, token, out var _).ToClrDataAddress(_target);
                    break;
                case EcmaMetadataUtils.TokenType.mdtTypeRef:
                    methodDesc.Value = loader.GetModuleLookupMapElement(moduleHandle, ModuleLookupMapKind.TypeRefToMethodTable, token, out var _).ToClrDataAddress(_target);
                    break;
                default:
                    throw new ArgumentException();
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl is not null)
        {
            ClrDataAddress methodDescLocal = 0;
            int hrLocal = _legacyImpl.GetMethodDescFromToken(moduleAddr, token, new(ref methodDescLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(methodDesc.Value == methodDescLocal, $"cDAC: {methodDesc.Value:x}, DAC: {methodDescLocal:x}");
            }
        }
#endif
        return hr;
    }
    int ISOSDacInterface.GetMethodDescName(ClrDataAddress addr, uint count, Span<char> name, DacNullableByRef<uint> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        pNeeded.TrySet(0);
        try
        {
            if (addr == 0)
                throw new ArgumentException();
            TargetPointer methodDesc = addr.ToTargetPointer(_target);
            StringBuilder stringBuilder = new StringBuilder();
            Contracts.IRuntimeTypeSystem rtsContract = _target.Contracts.RuntimeTypeSystem;
            Contracts.MethodDescHandle methodDescHandle = rtsContract.GetMethodDescHandle(methodDesc);
            try
            {
                TypeNameBuilder.AppendMethodInternal(_target, stringBuilder, methodDescHandle, TypeNameFormat.FormatSignature | TypeNameFormat.FormatNamespace | TypeNameFormat.FormatFullInst);
            }
            catch
            {
                hr = HResults.E_FAIL;
                if (rtsContract.IsNoMetadataMethod(methodDescHandle, out _))
                {
                    // In heap dumps, trying to format the signature can fail
                    // in certain cases.
                    stringBuilder.Clear();
                    TypeNameBuilder.AppendMethodInternal(_target, stringBuilder, methodDescHandle, TypeNameFormat.FormatNamespace | TypeNameFormat.FormatFullInst);
                    hr = HResults.S_OK;
                }
                else
                {
                    string? fallbackNameString = _target.Contracts.DacStreams.StringFromEEAddress(methodDesc);
                    if (!string.IsNullOrEmpty(fallbackNameString))
                    {
                        stringBuilder.Clear();
                        stringBuilder.Append(fallbackNameString);
                        hr = HResults.S_OK;
                    }
                    else
                    {
                        TargetPointer modulePtr = rtsContract.GetModule(rtsContract.GetTypeHandle(rtsContract.GetMethodTable(methodDescHandle)));
                        Contracts.ModuleHandle module = _target.Contracts.Loader.GetModuleHandleFromModulePtr(modulePtr);
                        string modulePath = _target.Contracts.Loader.GetPath(module);
                        ReadOnlySpan<char> moduleSpan = modulePath.AsSpan();
                        char directorySeparator = (char)_target.ReadGlobal<byte>(Constants.Globals.DirectorySeparator);

                        int pathNameSpanIndex = moduleSpan.LastIndexOf(directorySeparator);
                        if (pathNameSpanIndex != -1)
                        {
                            moduleSpan = moduleSpan.Slice(pathNameSpanIndex + 1);
                        }
                        stringBuilder.Clear();
                        stringBuilder.Append(moduleSpan);
                        stringBuilder.Append("!Unknown");
                        hr = HResults.S_OK;
                    }
                }
            }

            if (hr == HResults.S_OK)
            {
                OutputBufferHelpers.CopyStringToBuffer(name, pNeeded, stringBuilder.ToString());
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            char[] nameLocal = new char[count];
            uint neededLocal = 0;
            int hrLocal = _legacyImpl.GetMethodDescName(addr, count, nameLocal, new(ref neededLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pNeeded.IsNullRef || pNeeded.Value == neededLocal);
                Debug.Assert(name.IsNull() || new ReadOnlySpan<char>(nameLocal, 0, (int)neededLocal - 1).SequenceEqual(name.Slice(0, name.IndexOf('\0'))), $"cDAC: {new string(name.Slice(0, name.IndexOf('\0')))}, DAC: {new string(nameLocal, 0, (int)neededLocal - 1)}");
            }
        }
#endif
        return hr;
    }

    int ISOSDacInterface.GetMethodDescPtrFromFrame(ClrDataAddress frameAddr, DacNullableByRef<ClrDataAddress> ppMD)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (frameAddr == 0 || ppMD.IsNullRef)
                throw new ArgumentException();

            Contracts.IStackWalk stackWalkContract = _target.Contracts.StackWalk;
            TargetPointer methodDescPtr = stackWalkContract.GetMethodDescPtr(frameAddr.ToTargetPointer(_target));
            if (methodDescPtr == TargetPointer.Null)
                throw new ArgumentException();

            GetValidatedMethodDescHandle(_target.Contracts.RuntimeTypeSystem, methodDescPtr); // validation
            ppMD.Value = methodDescPtr.ToClrDataAddress(_target);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl is not null)
        {
            ClrDataAddress ppMDLocal = 0;
            int hrLocal = _legacyImpl.GetMethodDescPtrFromFrame(frameAddr, new(ref ppMDLocal));

            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(ppMD.Value == ppMDLocal);
            }
        }
#endif
        return hr;
    }
    int ISOSDacInterface.GetMethodDescPtrFromIP(ClrDataAddress ip, DacNullableByRef<ClrDataAddress> ppMD)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.E_NOTIMPL;

        try
        {
            if (ip == 0 || ppMD.IsNullRef)
                throw new ArgumentException();
            IExecutionManager executionManager = _target.Contracts.ExecutionManager;
            IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;

            CodeBlockHandle? handle = executionManager.GetCodeBlockHandle(ip.ToTargetCodePointer(_target));
            if (handle is not CodeBlockHandle codeHandle)
                throw Marshal.GetExceptionForHR(HResults.E_FAIL)!;

            TargetPointer methodDescAddr = executionManager.GetMethodDesc(codeHandle);

            try
            {
                // Runs validation of MethodDesc
                // if validation fails, should return E_INVALIDARG
                rts.GetMethodDescHandle(methodDescAddr);

                ppMD.Value = methodDescAddr.ToClrDataAddress(_target);
                hr = HResults.S_OK;
            }
            catch (System.Exception)
            {
                hr = HResults.E_INVALIDARG;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            ClrDataAddress ppMDLocal = 0;
            int hrLocal = _legacyImpl.GetMethodDescPtrFromIP(ip, new(ref ppMDLocal));

            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(ppMD.Value == ppMDLocal);
            }
        }
#endif
        return hr;
    }

    int ISOSDacInterface.GetMethodDescTransparencyData(ClrDataAddress methodDesc, DacNullableByRef<DacpMethodDescTransparencyData> data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (methodDesc == 0 || data.IsNullRef)
                throw new ArgumentException();

            // Called for validation
            GetValidatedMethodDescHandle(_target.Contracts.RuntimeTypeSystem, methodDesc.ToTargetPointer(_target));

            // Zero memory
            data.Value = default;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

        return hr;
    }

    int ISOSDacInterface.GetMethodTableData(ClrDataAddress mt, DacNullableByRef<DacpMethodTableData> data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (mt == 0 || data.IsNullRef)
                throw new ArgumentException();
            Contracts.IRuntimeTypeSystem contract = _target.Contracts.RuntimeTypeSystem;
            ITypeHandle methodTable = GetValidatedTypeHandle(contract, mt.ToTargetPointer(_target));

            DacpMethodTableData result = default;
            result.baseSize = contract.GetBaseSize(methodTable);
            // [compat] SOS DAC APIs added this base size adjustment for strings
            // due to: "2008/09/25 Title: New implementation of StringBuilder and improvements in String class"
            // which changed StringBuilder not to use a String as an internal buffer and in the process
            // changed the String internals so that StringObject::GetBaseSize() now includes the nul terminator character,
            // which is apparently not expected by SOS.
            if (contract.IsString(methodTable))
                result.baseSize -= sizeof(char);

            result.componentSize = contract.GetComponentSize(methodTable);
            bool isFreeObjectMT = contract.IsFreeObjectMethodTable(methodTable);
            result.bIsFree = isFreeObjectMT ? 1 : 0;
            if (!isFreeObjectMT)
            {
                result.module = contract.GetModule(methodTable).ToClrDataAddress(_target);
                // Note: really the canonical method table, not the EEClass, which we don't expose
                result.klass = contract.GetCanonicalMethodTable(methodTable).ToClrDataAddress(_target);
                result.parentMethodTable = contract.GetParentMethodTable(methodTable).ToClrDataAddress(_target);
                result.wNumInterfaces = contract.GetNumInterfaces(methodTable);
                result.wNumMethods = contract.GetNumMethods(methodTable);
                result.wNumVtableSlots = 0; // always return 0 since .NET 9
                result.wNumVirtuals = 0; // always return 0 since .NET 9
                result.cl = contract.GetTypeDefToken(methodTable);
                result.dwAttrClass = contract.GetTypeDefTypeAttributes(methodTable);
                result.bContainsGCPointers = contract.ContainsGCPointers(methodTable) ? 1 : 0;
                result.bIsShared = 0;
                result.bIsDynamic = contract.IsDynamicStatics(methodTable) ? 1 : 0;
            }
            data.Value = result;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            DacpMethodTableData dataLocal = default;
            int hrLocal = _legacyImpl.GetMethodTableData(mt, new(ref dataLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                ref DacpMethodTableData d = ref data.Value;
                Debug.Assert(d.module == dataLocal.module);
                Debug.Assert(d.klass == dataLocal.klass);
                Debug.Assert(d.parentMethodTable == dataLocal.parentMethodTable);
                Debug.Assert(d.wNumInterfaces == dataLocal.wNumInterfaces);
                Debug.Assert(d.wNumMethods == dataLocal.wNumMethods);
                Debug.Assert(d.wNumVtableSlots == dataLocal.wNumVtableSlots);
                Debug.Assert(d.wNumVirtuals == dataLocal.wNumVirtuals);
                Debug.Assert(d.cl == dataLocal.cl);
                Debug.Assert(d.dwAttrClass == dataLocal.dwAttrClass);
                Debug.Assert(d.bContainsGCPointers == dataLocal.bContainsGCPointers);
                Debug.Assert(d.bIsShared == dataLocal.bIsShared);
                Debug.Assert(d.bIsDynamic == dataLocal.bIsDynamic);
            }
        }
#endif
        return hr;
    }
    int ISOSDacInterface.GetMethodTableFieldData(ClrDataAddress mt, DacNullableByRef<DacpMethodTableFieldData> data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (mt == 0 || data.IsNullRef)
                throw new ArgumentException();

            TargetPointer mtAddress = mt.ToTargetPointer(_target);
            Contracts.IRuntimeTypeSystem rtsContract = _target.Contracts.RuntimeTypeSystem;
            ITypeHandle typeHandle = GetValidatedTypeHandle(rtsContract, mtAddress);
            ref DacpMethodTableFieldData d = ref data.Value;
            d.FirstField = rtsContract.GetFieldDescList(typeHandle).FirstOrDefault().ToClrDataAddress(_target);
            d.wNumInstanceFields = rtsContract.GetNumInstanceFields(typeHandle);
            d.wNumStaticFields = rtsContract.GetNumStaticFields(typeHandle);
            d.wNumThreadStaticFields = rtsContract.GetNumThreadStaticFields(typeHandle);
            d.wContextStaticsSize = 0;
            d.wContextStaticOffset = 0;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        {
            if (_legacyImpl is not null)
            {
                DacpMethodTableFieldData mtFieldDataLocal = default;
                int hrLocal = _legacyImpl.GetMethodTableFieldData(mt, new(ref mtFieldDataLocal));
                Debug.ValidateHResult(hr, hrLocal);
                if (hr == HResults.S_OK)
                {
                    ref DacpMethodTableFieldData d = ref data.Value;
                    Debug.Assert(d.wNumInstanceFields == mtFieldDataLocal.wNumInstanceFields);
                    Debug.Assert(d.wNumStaticFields == mtFieldDataLocal.wNumStaticFields);
                    Debug.Assert(d.wNumThreadStaticFields == mtFieldDataLocal.wNumThreadStaticFields);
                    Debug.Assert(d.wContextStaticOffset == mtFieldDataLocal.wContextStaticOffset);
                    Debug.Assert(d.wContextStaticsSize == mtFieldDataLocal.wContextStaticsSize);
                }
            }
        }
#endif
        return hr;
    }
    int ISOSDacInterface.GetMethodTableForEEClass(ClrDataAddress eeClassReallyCanonMT, DacNullableByRef<ClrDataAddress> value)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (eeClassReallyCanonMT == 0 || value.IsNullRef)
                throw new ArgumentException();
            Contracts.IRuntimeTypeSystem contract = _target.Contracts.RuntimeTypeSystem;
            ITypeHandle methodTableHandle = GetValidatedTypeHandle(contract, eeClassReallyCanonMT.ToTargetPointer(_target));
            value.Value = methodTableHandle.Address.ToClrDataAddress(_target);
        }
        catch (global::System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            ClrDataAddress valueLocal = 0;
            int hrLocal = _legacyImpl.GetMethodTableForEEClass(eeClassReallyCanonMT, new(ref valueLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(value.Value == valueLocal);
        }
#endif
        return hr;
    }

    int ISOSDacInterface.GetMethodTableName(ClrDataAddress mt, uint count, Span<char> mtName, DacNullableByRef<uint> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (mt == 0)
                throw new ArgumentException();
            Contracts.IRuntimeTypeSystem typeSystemContract = _target.Contracts.RuntimeTypeSystem;
            Contracts.ILoader loader = _target.Contracts.Loader;
            ITypeHandle methodTableHandle = GetValidatedTypeHandle(typeSystemContract, mt.ToTargetPointer(_target, overrideCheck: true));
            if (typeSystemContract.IsFreeObjectMethodTable(methodTableHandle))
            {
                OutputBufferHelpers.CopyStringToBuffer(mtName, pNeeded, "Free");
            }
            else
            {
                TargetPointer modulePointer = typeSystemContract.GetModule(methodTableHandle);
                Contracts.ModuleHandle moduleHandle = loader.GetModuleHandleFromModulePtr(modulePointer);
                if (!loader.TryGetLoadedImageContents(moduleHandle, out _, out _, out _))
                {
                    OutputBufferHelpers.CopyStringToBuffer(mtName, pNeeded, "<Unloaded Type>");
                }
                else
                {
                    System.Text.StringBuilder methodTableName = new();
                    try
                    {
                        TypeNameBuilder.AppendType(_target, methodTableName, methodTableHandle, TypeNameFormat.FormatNamespace | TypeNameFormat.FormatFullInst);
                    }
                    catch
                    {
                        string? fallbackName = _target.Contracts.DacStreams.StringFromEEAddress(mt.ToTargetPointer(_target));
                        if (fallbackName != null)
                        {
                            methodTableName.Clear();
                            methodTableName.Append(fallbackName);
                        }
                    }
                    OutputBufferHelpers.CopyStringToBuffer(mtName, pNeeded, methodTableName.ToString());
                }
            }

        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            char[] mtNameLocal = new char[count];
            uint neededLocal = 0;
            int hrLocal = _legacyImpl.GetMethodTableName(mt, count, mtNameLocal, new(ref neededLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pNeeded.IsNullRef || pNeeded.Value == neededLocal);
                Debug.Assert(mtName.IsNull() || new ReadOnlySpan<char>(mtNameLocal, 0, (int)neededLocal - 1).SequenceEqual(mtName.Slice(0, mtName.IndexOf('\0'))));
            }
        }
#endif
        return hr;
    }

    int ISOSDacInterface.GetMethodTableSlot(ClrDataAddress mt, uint slot, DacNullableByRef<ClrDataAddress> value)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;

        IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;

        try
        {
            if (mt == 0 || value.IsNullRef)
                throw new ArgumentException();

            TargetPointer methodTable = mt.ToTargetPointer(_target);
            ITypeHandle methodTableHandle = GetValidatedTypeHandle(rts, methodTable); // validate MT

            ushort vtableSlots = rts.GetNumVtableSlots(methodTableHandle);

            if (slot < vtableSlots)
            {
                value.Value = rts.GetSlot(methodTableHandle, slot).ToClrDataAddress(_target);
                if (value.Value == 0)
                {
                    hr = HResults.S_FALSE;
                }
            }
            else
            {
                hr = HResults.E_INVALIDARG;
                foreach (TargetPointer mdAddr in rts.GetIntroducedMethodDescs(methodTableHandle))
                {
                    MethodDescHandle mdHandle = rts.GetMethodDescHandle(mdAddr);
                    if (rts.GetSlotNumber(mdHandle) == slot)
                    {
                        value.Value = rts.GetMethodEntryPointIfExists(mdHandle).ToClrDataAddress(_target);
                        if (value.Value == 0)
                        {
                            hr = HResults.S_FALSE;
                        }
                        else
                        {
                            hr = HResults.S_OK;
                        }
                        break;
                    }
                }
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            ClrDataAddress valueLocal = 0;
            int hrLocal = _legacyImpl.GetMethodTableSlot(mt, slot, new(ref valueLocal));

            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK || hr == HResults.S_FALSE)
            {
                Debug.Assert(value.Value == valueLocal, $"cDAC: {value.Value:x}, DAC: {valueLocal:x}");
            }
        }
#endif

        return hr;
    }

    int ISOSDacInterface.GetMethodTableTransparencyData(ClrDataAddress mt, DacNullableByRef<DacpMethodTableTransparencyData> data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (mt == 0 || data.IsNullRef)
                throw new ArgumentException();

            // Called for validation
            GetValidatedTypeHandle(_target.Contracts.RuntimeTypeSystem, mt.ToTargetPointer(_target));

            // Zero memory
            data.Value = default;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

        return hr;
    }

    int ISOSDacInterface.GetModule(ClrDataAddress addr, DacComNullableByRef<IXCLRDataModule> mod)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        if (addr == 0 || mod.IsNullRef)
            return HResults.E_INVALIDARG;

        int hrLocal = HResults.S_OK;
        IXCLRDataModule? legacyModule = null;
        if (_legacyImpl is not null)
        {
            DacComNullableByRef<IXCLRDataModule> legacyOut = new(isNullRef: false);
            hrLocal = _legacyImpl.GetModule(addr, legacyOut);
            if (hrLocal >= 0)
                legacyModule = legacyOut.Interface;
        }

        mod.Interface = new ClrDataModule(addr.ToTargetPointer(_target), _target, legacyModule, _apiLock);

        if (_legacyImpl is not null)
            Debug.ValidateHResult(HResults.S_OK, hrLocal);

        return HResults.S_OK;
    }

    int ISOSDacInterface.GetModuleData(ClrDataAddress moduleAddr, DacNullableByRef<DacpModuleData> data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (moduleAddr == 0 || data.IsNullRef)
                throw new ArgumentException();
            Contracts.ILoader contract = _target.Contracts.Loader;
            Contracts.ModuleHandle handle = contract.GetModuleHandleFromModulePtr(moduleAddr.ToTargetPointer(_target));

            ref DacpModuleData d = ref data.Value;
            d.Address = moduleAddr;
            d.PEAssembly = moduleAddr; // Module address in .NET 9+ - correspondingly, SOS-DAC APIs for PE assemblies expect a module address
            d.Assembly = contract.GetAssembly(handle).ToClrDataAddress(_target);

            Contracts.ModuleFlags flags = contract.GetFlags(handle);
            bool isReflectionEmit = flags.HasFlag(Contracts.ModuleFlags.ReflectionEmit);
            d.isReflection = (uint)(isReflectionEmit ? 1 : 0);
            d.isPEFile = (uint)(isReflectionEmit ? 0 : 1);      // ReflectionEmit module means it is not a PE file
            d.dwTransientFlags = (uint)(flags & Contracts.ModuleFlags.EditAndContinue) != 0 ? (uint)DacpModuleData.TransientFlags.IsEditAndContinue : 0;

            d.ilBase = contract.GetILBase(handle).ToClrDataAddress(_target);

            try
            {
                TargetSpan readOnlyMetadata = _target.Contracts.EcmaMetadata.GetReadOnlyMetadataAddress(handle);
                d.metadataStart = readOnlyMetadata.Address.Value;
                d.metadataSize = readOnlyMetadata.Size;
            }
            catch (System.Exception)
            {
                // if we are unable to read the metadata, to match the DAC behavior
                // set metadataStart and metadataSize to 0
                d.metadataStart = 0;
                d.metadataSize = 0;
            }

            d.LoaderAllocator = contract.GetLoaderAllocator(handle).ToClrDataAddress(_target);

            d.FieldDefToDescMap = contract.GetModuleLookupMapBase(handle, ModuleLookupMapKind.FieldDefToDesc).ToClrDataAddress(_target);
            d.ManifestModuleReferencesMap = contract.GetModuleLookupMapBase(handle, ModuleLookupMapKind.ManifestModuleReferences).ToClrDataAddress(_target);
            d.MemberRefToDescMap = contract.GetModuleLookupMapBase(handle, ModuleLookupMapKind.MemberRefToDesc).ToClrDataAddress(_target);
            d.MethodDefToDescMap = contract.GetModuleLookupMapBase(handle, ModuleLookupMapKind.MethodDefToDesc).ToClrDataAddress(_target);
            d.TypeDefToMethodTableMap = contract.GetModuleLookupMapBase(handle, ModuleLookupMapKind.TypeDefToMethodTable).ToClrDataAddress(_target);
            d.TypeRefToMethodTableMap = contract.GetModuleLookupMapBase(handle, ModuleLookupMapKind.TypeRefToMethodTable).ToClrDataAddress(_target);

            // Always 0 - .NET no longer has these concepts
            d.dwModuleID = 0;
            d.dwBaseClassIndex = 0;
            d.dwModuleIndex = 0;
            d.ThunkHeap = 0;
        }
        catch (global::System.Exception e)
        {
            hr = e.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            DacpModuleData dataLocal = default;
            int hrLocal = _legacyImpl.GetModuleData(moduleAddr, new(ref dataLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                ref DacpModuleData d = ref data.Value;
                Debug.Assert(d.Address == dataLocal.Address);
                Debug.Assert(d.PEAssembly == dataLocal.PEAssembly);
                Debug.Assert(d.Assembly == dataLocal.Assembly);
                Debug.Assert(d.isReflection == dataLocal.isReflection);
                Debug.Assert(d.isPEFile == dataLocal.isPEFile);
                Debug.Assert(d.dwTransientFlags == dataLocal.dwTransientFlags);
                Debug.Assert(d.ilBase == dataLocal.ilBase);
                Debug.Assert(d.metadataStart == dataLocal.metadataStart);
                Debug.Assert(d.metadataSize == dataLocal.metadataSize);
                Debug.Assert(d.LoaderAllocator == dataLocal.LoaderAllocator);
                Debug.Assert(d.ThunkHeap == dataLocal.ThunkHeap);
                Debug.Assert(d.FieldDefToDescMap == dataLocal.FieldDefToDescMap);
                Debug.Assert(d.ManifestModuleReferencesMap == dataLocal.ManifestModuleReferencesMap);
                Debug.Assert(d.MemberRefToDescMap == dataLocal.MemberRefToDescMap);
                Debug.Assert(d.MethodDefToDescMap == dataLocal.MethodDefToDescMap);
                Debug.Assert(d.TypeDefToMethodTableMap == dataLocal.TypeDefToMethodTableMap);
                Debug.Assert(d.TypeRefToMethodTableMap == dataLocal.TypeRefToMethodTableMap);
                Debug.Assert(d.dwModuleID == dataLocal.dwModuleID);
                Debug.Assert(d.dwBaseClassIndex == dataLocal.dwBaseClassIndex);
                Debug.Assert(d.dwModuleIndex == dataLocal.dwModuleIndex);
            }
        }
#endif
        return hr;
    }

    int ISOSDacInterface.GetNestedExceptionData(ClrDataAddress exception, DacNullableByRef<ClrDataAddress> exceptionObject, DacNullableByRef<ClrDataAddress> nextNestedException)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (exception == 0 || exceptionObject.IsNullRef || nextNestedException.IsNullRef)
                throw new ArgumentException();
            Contracts.IException contract = _target.Contracts.Exception;
            TargetPointer exceptionObjectLocal = contract.GetNestedExceptionInfo(
                exception.ToTargetPointer(_target),
                out TargetPointer nextNestedExceptionLocal,
                out _);
            exceptionObject.Value = exceptionObjectLocal.ToClrDataAddress(_target);
            nextNestedException.Value = nextNestedExceptionLocal.Value;
        }
        catch (global::System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            ClrDataAddress exceptionObjectLocal = 0;
            ClrDataAddress nextNestedExceptionLocal = 0;
            int hrLocal = _legacyImpl.GetNestedExceptionData(exception, new(ref exceptionObjectLocal), new(ref nextNestedExceptionLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(exceptionObject.Value == exceptionObjectLocal);
                Debug.Assert(nextNestedException.Value == nextNestedExceptionLocal);
            }
        }
#endif
        return hr;
    }

    int ISOSDacInterface.GetObjectClassName(ClrDataAddress obj, uint count, Span<char> className, DacNullableByRef<uint> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (obj == 0)
                throw new ArgumentException();

            Contracts.IObject objectContract = _target.Contracts.Object;
            Contracts.IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
            Contracts.ILoader loader = _target.Contracts.Loader;

            TargetPointer mt = objectContract.GetMethodTableAddress(obj.ToTargetPointer(_target));
            ITypeHandle typeHandle = GetValidatedTypeHandle(rts, mt);

            TargetPointer modulePointer = rts.GetModule(typeHandle);
            if (modulePointer == TargetPointer.Null)
            {
                OutputBufferHelpers.CopyStringToBuffer(className, pNeeded, "<Unloaded Type>");
            }
            else
            {
                Contracts.ModuleHandle moduleHandle = loader.GetModuleHandleFromModulePtr(modulePointer);
                if (!loader.TryGetLoadedImageContents(moduleHandle, out _, out _, out _))
                {
                    OutputBufferHelpers.CopyStringToBuffer(className, pNeeded, "<Unloaded Type>");
                }
                else
                {
                    StringBuilder classNameBuilder = new();
                    try
                    {
                        TypeNameBuilder.AppendType(_target, classNameBuilder, typeHandle, TypeNameFormat.FormatNamespace | TypeNameFormat.FormatFullInst);
                    }
                    catch
                    {
                        string? fallbackName = _target.Contracts.DacStreams.StringFromEEAddress(mt);
                        if (fallbackName != null)
                        {
                            classNameBuilder.Clear();
                            classNameBuilder.Append(fallbackName);
                        }
                    }
                    OutputBufferHelpers.CopyStringToBuffer(className, pNeeded, classNameBuilder.ToString());
                }
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            char[] classNameLocal = new char[count];
            uint neededLocal = 0;
            int hrLocal = _legacyImpl.GetObjectClassName(obj, count, classNameLocal, new(ref neededLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pNeeded.IsNullRef || pNeeded.Value == neededLocal);
                Debug.Assert(className.IsNull() || new ReadOnlySpan<char>(classNameLocal, 0, (int)neededLocal - 1).SequenceEqual(className.Slice(0, className.IndexOf('\0'))));
            }
        }
#endif
        return hr;
    }

    int ISOSDacInterface.GetObjectData(ClrDataAddress objAddr, DacNullableByRef<DacpObjectData> data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (objAddr == 0 || data.IsNullRef)
                throw new ArgumentException();
            Contracts.IObject objectContract = _target.Contracts.Object;
            Contracts.IRuntimeTypeSystem runtimeTypeSystemContract = _target.Contracts.RuntimeTypeSystem;

            TargetPointer objPtr = objAddr.ToTargetPointer(_target);
            TargetPointer mt = objectContract.GetMethodTableAddress(objPtr);
            ITypeHandle handle = GetValidatedTypeHandle(runtimeTypeSystemContract, mt);

            ref DacpObjectData d = ref data.Value;
            d.MethodTable = mt.ToClrDataAddress(_target);
            d.Size = runtimeTypeSystemContract.GetBaseSize(handle);
            d.dwComponentSize = runtimeTypeSystemContract.GetComponentSize(handle);

            if (runtimeTypeSystemContract.IsFreeObjectMethodTable(handle))
            {
                d.ObjectType = DacpObjectType.OBJ_FREE;

                // Free objects have their component count explicitly set at the same offset as that for arrays
                // Update the size to include those components
                Target.TypeInfo arrayTypeInfo = _target.GetTypeInfo(DataType.Array);
                ulong numComponentsOffset = (ulong)arrayTypeInfo.Fields[Constants.FieldNames.Array.NumComponents].Offset;
                d.Size += _target.Read<uint>(objAddr + numComponentsOffset) * d.dwComponentSize;
            }
            else if (mt == runtimeTypeSystemContract.GetWellKnownMethodTable(Contracts.WellKnownMethodTable.String))
            {
                d.ObjectType = DacpObjectType.OBJ_STRING;

                // Update the size to include the string character components
                d.Size += (uint)objectContract.GetStringValue(objPtr).Length * d.dwComponentSize;
            }
            else if (mt == runtimeTypeSystemContract.GetWellKnownMethodTable(Contracts.WellKnownMethodTable.Object))
            {
                d.ObjectType = DacpObjectType.OBJ_OBJECT;
            }
            else if (runtimeTypeSystemContract.IsArray(handle, out uint rank))
            {
                d.ObjectType = DacpObjectType.OBJ_ARRAY;
                d.dwRank = rank;

                TargetPointer arrayData = objectContract.GetArrayData(objPtr, out uint numComponents, out TargetPointer boundsStart, out TargetPointer lowerBounds, out _, out _);
                d.ArrayDataPtr = arrayData.ToClrDataAddress(_target);
                d.dwNumComponents = numComponents;
                d.ArrayBoundsPtr = boundsStart.ToClrDataAddress(_target);
                d.ArrayLowerBoundsPtr = lowerBounds.ToClrDataAddress(_target);

                // Update the size to include the array components
                d.Size += numComponents * d.dwComponentSize;

                // Get the type of the array elements
                ITypeHandle element = GetValidatedTypeParam(runtimeTypeSystemContract, handle);
                d.ElementTypeHandle = element.Address.Value;
                d.ElementType = (uint)runtimeTypeSystemContract.GetSignatureCorElementType(element);

                // Validate the element type handles for arrays of arrays
                while (runtimeTypeSystemContract.IsArray(element, out _))
                {
                    element = GetValidatedTypeParam(runtimeTypeSystemContract, element);
                }
            }
            else
            {
                d.ObjectType = DacpObjectType.OBJ_OTHER;
            }

            // Populate COM data if this is a COM object
            if (_target.Contracts.FeatureFlags.IsEnabled(Contracts.RuntimeFeature.COMInterop)
                && objectContract.GetBuiltInComData(objPtr, out TargetPointer rcw, out TargetPointer ccw, out _))
            {
                d.RCW = rcw & ~(_rcwMask);
                d.CCW = ccw;
            }

        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            DacpObjectData dataLocal = default;
            int hrLocal = _legacyImpl.GetObjectData(objAddr, new(ref dataLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                ref DacpObjectData d = ref data.Value;
                Debug.Assert(d.MethodTable == dataLocal.MethodTable);
                Debug.Assert(d.ObjectType == dataLocal.ObjectType);
                Debug.Assert(d.Size == dataLocal.Size);
                Debug.Assert(d.ElementTypeHandle == dataLocal.ElementTypeHandle);
                Debug.Assert(d.ElementType == dataLocal.ElementType);
                Debug.Assert(d.dwRank == dataLocal.dwRank);
                Debug.Assert(d.dwNumComponents == dataLocal.dwNumComponents);
                Debug.Assert(d.dwComponentSize == dataLocal.dwComponentSize);
                Debug.Assert(d.ArrayDataPtr == dataLocal.ArrayDataPtr);
                Debug.Assert(d.ArrayBoundsPtr == dataLocal.ArrayBoundsPtr);
                Debug.Assert(d.ArrayLowerBoundsPtr == dataLocal.ArrayLowerBoundsPtr);
                Debug.Assert(d.RCW == dataLocal.RCW);
                Debug.Assert(d.CCW == dataLocal.CCW);
            }
        }
#endif
        return hr;
    }

    int ISOSDacInterface.GetObjectStringData(ClrDataAddress obj, uint count, Span<char> stringData, DacNullableByRef<uint> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (obj == 0 || (stringData.IsNull() && pNeeded.IsNullRef) || (!stringData.IsNull() && count <= 0))
                throw new ArgumentException();
            Contracts.IObject contract = _target.Contracts.Object;
            string str = contract.GetStringValue(obj.ToTargetPointer(_target));
            OutputBufferHelpers.CopyStringToBuffer(stringData, pNeeded, str);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            char[]? stringDataLocal = stringData.IsNull() ? null : new char[count];
            uint neededLocal = 0;
            // Invoke the legacy DAC under the same argument contract the caller gave the cDAC:
            // only pass an output buffer when the caller did, and only request the size-out when
            // the caller did. This keeps the HRESULT comparison apples-to-apples.
            int hrLocal = _legacyImpl.GetObjectStringData(obj, count, stringDataLocal, pNeeded.IsNullRef ? default : new(ref neededLocal));

            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pNeeded.IsNullRef || pNeeded.Value == neededLocal);
                // Compare against the legacy buffer using the cDAC string length: neededLocal is only
                // populated when a size-out was requested from the legacy DAC (mirroring the caller).
                if (!stringData.IsNull())
                {
                    int len = stringData.IndexOf('\0');
                    if (len < 0) len = stringData.Length;
                    Debug.Assert(new ReadOnlySpan<char>(stringDataLocal, 0, len).SequenceEqual(stringData.Slice(0, len)));
                }
            }
        }
#endif

        return hr;
    }

    int ISOSDacInterface.GetOOMData(ClrDataAddress oomAddr, DacNullableByRef<DacpOomData> data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (oomAddr == 0 || data.IsNullRef)
                throw new ArgumentException();

            IGC gc = _target.Contracts.GC;
            string[] gcIdentifiers = gc.GetGCIdentifiers();

            // This method is only valid for server GC mode
            if (!gcIdentifiers.Contains(GCIdentifiers.Server))
                throw Marshal.GetExceptionForHR(HResults.E_FAIL)!;

            GCOomData oomData = gc.GetOomData(oomAddr.ToTargetPointer(_target));

            ref DacpOomData d = ref data.Value;
            d.reason = oomData.Reason;
            d.alloc_size = oomData.AllocSize.Value;
            d.available_pagefile_mb = oomData.AvailablePagefileMB.Value;
            d.gc_index = oomData.GCIndex.Value;
            d.fgm = oomData.Fgm;
            d.size = oomData.Size.Value;
            d.loh_p = oomData.LohP ? (int)Interop.BOOL.TRUE : (int)Interop.BOOL.FALSE;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            DacpOomData dataLocal = default;
            int hrLocal = _legacyImpl.GetOOMData(oomAddr, new(ref dataLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                ref DacpOomData d = ref data.Value;
                Debug.Assert(d.reason == dataLocal.reason, $"cDAC: {d.reason}, DAC: {dataLocal.reason}");
                Debug.Assert(d.alloc_size == dataLocal.alloc_size, $"cDAC: {d.alloc_size}, DAC: {dataLocal.alloc_size}");
                Debug.Assert(d.available_pagefile_mb == dataLocal.available_pagefile_mb, $"cDAC: {d.available_pagefile_mb}, DAC: {dataLocal.available_pagefile_mb}");
                Debug.Assert(d.gc_index == dataLocal.gc_index, $"cDAC: {d.gc_index}, DAC: {dataLocal.gc_index}");
                Debug.Assert(d.fgm == dataLocal.fgm, $"cDAC: {d.fgm}, DAC: {dataLocal.fgm}");
                Debug.Assert(d.size == dataLocal.size, $"cDAC: {d.size}, DAC: {dataLocal.size}");
                Debug.Assert(d.loh_p == dataLocal.loh_p, $"cDAC: {d.loh_p}, DAC: {dataLocal.loh_p}");
            }
        }
#endif
        return hr;
    }

    int ISOSDacInterface.GetOOMStaticData(DacNullableByRef<DacpOomData> data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (data.IsNullRef)
                throw new ArgumentException();

            IGC gc = _target.Contracts.GC;
            string[] gcIdentifiers = gc.GetGCIdentifiers();

            // This method is only valid for workstation GC mode
            if (!gcIdentifiers.Contains(GCIdentifiers.Workstation))
                throw Marshal.GetExceptionForHR(HResults.E_FAIL)!;
            GCOomData oomData = gc.GetOomData();

            ref DacpOomData d = ref data.Value;
            d.reason = oomData.Reason;
            d.alloc_size = oomData.AllocSize.Value;
            d.available_pagefile_mb = oomData.AvailablePagefileMB.Value;
            d.gc_index = oomData.GCIndex.Value;
            d.fgm = oomData.Fgm;
            d.size = oomData.Size.Value;
            d.loh_p = oomData.LohP ? (int)Interop.BOOL.TRUE : (int)Interop.BOOL.FALSE;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            DacpOomData dataLocal = default;
            int hrLocal = _legacyImpl.GetOOMStaticData(new(ref dataLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                ref DacpOomData d = ref data.Value;
                Debug.Assert(d.reason == dataLocal.reason, $"cDAC: {d.reason}, DAC: {dataLocal.reason}");
                Debug.Assert(d.alloc_size == dataLocal.alloc_size, $"cDAC: {d.alloc_size}, DAC: {dataLocal.alloc_size}");
                Debug.Assert(d.available_pagefile_mb == dataLocal.available_pagefile_mb, $"cDAC: {d.available_pagefile_mb}, DAC: {dataLocal.available_pagefile_mb}");
                Debug.Assert(d.gc_index == dataLocal.gc_index, $"cDAC: {d.gc_index}, DAC: {dataLocal.gc_index}");
                Debug.Assert(d.fgm == dataLocal.fgm, $"cDAC: {d.fgm}, DAC: {dataLocal.fgm}");
                Debug.Assert(d.size == dataLocal.size, $"cDAC: {d.size}, DAC: {dataLocal.size}");
                Debug.Assert(d.loh_p == dataLocal.loh_p, $"cDAC: {d.loh_p}, DAC: {dataLocal.loh_p}");
            }
        }
#endif
        return hr;
    }

    int ISOSDacInterface.GetPEFileBase(ClrDataAddress addr, DacNullableByRef<ClrDataAddress> peBase)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (addr == 0 || peBase.IsNullRef)
                throw new ArgumentException();
            Contracts.ILoader contract = _target.Contracts.Loader;
            Contracts.ModuleHandle handle = contract.GetModuleHandleFromModulePtr(addr.ToTargetPointer(_target));
            Contracts.ModuleFlags flags = contract.GetFlags(handle);

            if (!flags.HasFlag(Contracts.ModuleFlags.ReflectionEmit))
            {
                peBase.Value = contract.GetILBase(handle).ToClrDataAddress(_target);
            }
            else
            {
                peBase.Value = 0;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            ClrDataAddress peBaseLocal = 0;
            int hrLocal = _legacyImpl.GetPEFileBase(addr, new(ref peBaseLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
                Debug.Assert(peBase.Value == peBaseLocal);
        }
#endif
        return hr;
    }

    int ISOSDacInterface.GetPEFileName(ClrDataAddress addr, uint count, Span<char> fileName, DacNullableByRef<uint> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (addr == 0 || (fileName.IsNull() && pNeeded.IsNullRef) || (!fileName.IsNull() && count <= 0))
                throw new ArgumentException();

            Contracts.ILoader contract = _target.Contracts.Loader;
            Contracts.ModuleHandle handle = contract.GetModuleHandleFromModulePtr(addr.ToTargetPointer(_target));
            string path = contract.GetPath(handle);

            // Return not implemented for empty paths for non-reflection emit assemblies (for example, loaded from memory)
            if (string.IsNullOrEmpty(path))
            {
                Contracts.ModuleFlags flags = contract.GetFlags(handle);
                if (!flags.HasFlag(Contracts.ModuleFlags.ReflectionEmit))
                    throw new NotImplementedException();
            }

            OutputBufferHelpers.CopyStringToBuffer(fileName, pNeeded, path);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            char[] fileNameLocal = new char[count];
            uint neededLocal = 0;
            int hrLocal = _legacyImpl.GetPEFileName(addr, count, fileNameLocal, new(ref neededLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pNeeded.IsNullRef || pNeeded.Value == neededLocal);
                Debug.Assert(fileName.IsNull() || new ReadOnlySpan<char>(fileNameLocal, 0, (int)neededLocal - 1).SequenceEqual(fileName.Slice(0, fileName.IndexOf('\0'))));
            }
        }
#endif
        return hr;
    }

    int ISOSDacInterface.GetPrivateBinPaths(ClrDataAddress appDomain, int count, Span<char> paths, DacNullableByRef<uint> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        // Method is not supported on CoreCLR
        int hr = HResults.E_NOTIMPL;

#if DEBUG
        if (_legacyImpl is not null)
        {
            int hrLocal = _legacyImpl.GetPrivateBinPaths(appDomain, count, paths, pNeeded);
            Debug.ValidateHResult(hr, hrLocal);
        }
#endif

        return hr;
    }
    int ISOSDacInterface.GetRCWData(ClrDataAddress addr, DacNullableByRef<DacpRCWData> data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (addr == 0 || data.IsNullRef)
                throw new ArgumentException();

            IBuiltInCOM builtInCom = _target.Contracts.BuiltInCOM; // E_NOTIMPL if not defined (non-Windows)
            ref DacpRCWData d = ref data.Value;
            d = default;
            TargetPointer rcwPtr = addr.ToTargetPointer(_target);
            Contracts.RCWData rcwData = builtInCom.GetRCWData(rcwPtr);

            d.identityPointer = rcwData.IdentityPointer.ToClrDataAddress(_target);
            d.unknownPointer = rcwData.UnknownPointer.ToClrDataAddress(_target);
            d.managedObject = rcwData.ManagedObject.ToClrDataAddress(_target);
            d.vtablePtr = rcwData.VTablePtr.ToClrDataAddress(_target);
            d.creatorThread = rcwData.CreatorThread.ToClrDataAddress(_target);
            d.ctxCookie = rcwData.CtxCookie.ToClrDataAddress(_target);
            d.refCount = (int)rcwData.RefCount;
            d.interfaceCount = builtInCom.GetRCWInterfaces(rcwPtr).Count();
            d.isAggregated = rcwData.IsAggregated ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
            d.isContained = rcwData.IsContained ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
            d.isFreeThreaded = rcwData.IsFreeThreaded ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
            d.isDisconnected = rcwData.IsDisconnected ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            DacpRCWData dataLocal = default;
            int hrLocal = _legacyImpl.GetRCWData(addr, new(ref dataLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                ref DacpRCWData d = ref data.Value;
                Debug.Assert(d.identityPointer == dataLocal.identityPointer, $"cDAC: {d.identityPointer:x}, DAC: {dataLocal.identityPointer:x}");
                Debug.Assert(d.unknownPointer == dataLocal.unknownPointer, $"cDAC: {d.unknownPointer:x}, DAC: {dataLocal.unknownPointer:x}");
                Debug.Assert(d.managedObject == dataLocal.managedObject, $"cDAC: {d.managedObject:x}, DAC: {dataLocal.managedObject:x}");
                Debug.Assert(d.vtablePtr == dataLocal.vtablePtr, $"cDAC: {d.vtablePtr:x}, DAC: {dataLocal.vtablePtr:x}");
                Debug.Assert(d.creatorThread == dataLocal.creatorThread, $"cDAC: {d.creatorThread:x}, DAC: {dataLocal.creatorThread:x}");
                Debug.Assert(d.ctxCookie == dataLocal.ctxCookie, $"cDAC: {d.ctxCookie:x}, DAC: {dataLocal.ctxCookie:x}");
                Debug.Assert(d.refCount == dataLocal.refCount, $"cDAC: {d.refCount}, DAC: {dataLocal.refCount}");
                Debug.Assert(d.interfaceCount == dataLocal.interfaceCount, $"cDAC: {d.interfaceCount}, DAC: {dataLocal.interfaceCount}");
                Debug.Assert(d.isAggregated == dataLocal.isAggregated, $"cDAC: {d.isAggregated}, DAC: {dataLocal.isAggregated}");
                Debug.Assert(d.isContained == dataLocal.isContained, $"cDAC: {d.isContained}, DAC: {dataLocal.isContained}");
                Debug.Assert(d.isFreeThreaded == dataLocal.isFreeThreaded, $"cDAC: {d.isFreeThreaded}, DAC: {dataLocal.isFreeThreaded}");
                Debug.Assert(d.isDisconnected == dataLocal.isDisconnected, $"cDAC: {d.isDisconnected}, DAC: {dataLocal.isDisconnected}");
            }
        }
#endif

        return hr;
    }
    int ISOSDacInterface.GetRCWInterfaces(ClrDataAddress rcw, uint count, [In, MarshalUsing(CountElementName = nameof(count)), Out] DacpCOMInterfacePointerData[]? interfaces, DacNullableByRef<uint> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
#if DEBUG
        int numWritten = 0;
#endif
        try
        {
            if (rcw == 0)
                throw new ArgumentException();

            TargetPointer rcwPtr = rcw.ToTargetPointer(_target);
            IBuiltInCOM builtInCom = _target.Contracts.BuiltInCOM; // E_NOTIMPL if not defined (non-Windows)
            IEnumerable<(TargetPointer MethodTable, TargetPointer Unknown)> entries = builtInCom.GetRCWInterfaces(rcwPtr);

            if (interfaces == null)
            {
                if (pNeeded.IsNullRef)
                {
                    throw new ArgumentException();
                }
                else
                {
                    pNeeded.Value = (uint)entries.Count();
#if DEBUG
                    numWritten = (int)pNeeded.Value;
#endif
                }
            }
            else
            {
                TargetPointer ctxCookie = builtInCom.GetRCWContext(rcwPtr);
                uint itemIndex = 0;
                foreach (var (methodTable, unknown) in entries)
                {
                    if (itemIndex >= count)
                    {
#if DEBUG
                        numWritten = (int)itemIndex;
#endif
                        throw new ArgumentException();
                    }

                    interfaces[itemIndex].methodTable = methodTable.ToClrDataAddress(_target);
                    interfaces[itemIndex].interfacePtr = unknown.ToClrDataAddress(_target);
                    interfaces[itemIndex].comContext = ctxCookie.ToClrDataAddress(_target);
                    itemIndex++;
                }

                pNeeded.TrySet(itemIndex);
#if DEBUG
                numWritten = (int)itemIndex;
#endif
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            uint pNeededLocal = 0;
            DacpCOMInterfacePointerData[]? interfacesLocal = interfaces != null ? new DacpCOMInterfacePointerData[count] : null;
            int hrLocal = _legacyImpl.GetRCWInterfaces(rcw, count, interfacesLocal, pNeeded.IsNullRef && interfacesLocal == null ? default : new(ref pNeededLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(numWritten == pNeededLocal, $"cDAC: {numWritten}, DAC: {pNeededLocal}");
                if (interfacesLocal is not null && interfaces is not null)
                {
                    for (int i = 0; i < (int)pNeededLocal; i++)
                    {
                        Debug.Assert(interfaces[i].methodTable == interfacesLocal![i].methodTable, $"cDAC: {interfaces[i].methodTable:x}, DAC: {interfacesLocal[i].methodTable:x}");
                        Debug.Assert(interfaces[i].interfacePtr == interfacesLocal![i].interfacePtr, $"cDAC: {interfaces[i].interfacePtr:x}, DAC: {interfacesLocal[i].interfacePtr:x}");
                        Debug.Assert(interfaces[i].comContext == interfacesLocal![i].comContext, $"cDAC: {interfaces[i].comContext:x}, DAC: {interfacesLocal[i].comContext:x}");
                    }
                }
            }
        }
#endif

        return hr;
    }
    int ISOSDacInterface.GetRegisterName(int regName, uint count, Span<char> buffer, DacNullableByRef<uint> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (buffer.IsNull() && pNeeded.IsNullRef)
                throw new NullReferenceException();

            string[] regs = _target.Contracts.RuntimeInfo.GetTargetArchitecture() switch
            {
                RuntimeInfoArchitecture.X64 => s_amd64Registers,
                RuntimeInfoArchitecture.Arm => s_armRegisters,
                RuntimeInfoArchitecture.Arm64 => s_arm64Registers,
                RuntimeInfoArchitecture.X86 => s_x86Registers,
                RuntimeInfoArchitecture.LoongArch64 => s_loongArch64Registers,
                RuntimeInfoArchitecture.RiscV64 => s_riscV64Registers,
                _ => throw new InvalidOperationException(),
            };

            // Caller frame registers are encoded as "-(reg+1)".
            bool callerFrame = regName < 0;
            int regIndex = callerFrame ? -regName - 1 : regName;

            if ((uint)regIndex >= (uint)regs.Length)
                return CorDbgHResults.E_UNEXPECTED;

            string name = callerFrame ? $"caller.{regs[regIndex]}" : regs[regIndex];

            uint needed = (uint)(name.Length + 1);
            pNeeded.TrySet(needed);

            if (!buffer.IsNull())
            {
                OutputBufferHelpers.CopyStringToBuffer(buffer, DacNullableByRef<uint>.Null, name);

                if (count < needed)
                    hr = HResults.S_FALSE;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            char[] bufferLocal = new char[count];
            uint neededLocal = 0;
            int hrLocal = _legacyImpl.GetRegisterName(regName, count, bufferLocal, new(ref neededLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK || hr == HResults.S_FALSE)
            {
                Debug.Assert(pNeeded.IsNullRef || pNeeded.Value == neededLocal);
                Debug.Assert(buffer.IsNull() || new ReadOnlySpan<char>(bufferLocal, 0, (int)Math.Min(count, neededLocal)).SequenceEqual(buffer.Slice(0, (int)Math.Min(count, neededLocal))));
            }
        }
#endif

        return hr;
    }

    private static readonly string[] s_amd64Registers =
    [
        "rax", "rcx", "rdx", "rbx", "rsp", "rbp", "rsi", "rdi",
        "r8", "r9", "r10", "r11", "r12", "r13", "r14", "r15",
    ];

    private static readonly string[] s_armRegisters =
    [
        "r0", "r1", "r2", "r3", "r4", "r5", "r6", "r7",
        "r8", "r9", "r10", "r11", "r12", "sp", "lr",
    ];

    private static readonly string[] s_arm64Registers =
    [
        "X0", "X1", "X2", "X3", "X4", "X5", "X6", "X7",
        "X8", "X9", "X10", "X11", "X12", "X13", "X14", "X15", "X16", "X17",
        "X18", "X19", "X20", "X21", "X22", "X23", "X24", "X25", "X26", "X27",
        "X28", "Fp", "Lr", "Sp",
    ];

    private static readonly string[] s_x86Registers =
    [
        "eax", "ecx", "edx", "ebx", "esp", "ebp", "esi", "edi",
    ];

    private static readonly string[] s_loongArch64Registers =
    [
        "R0", "RA", "TP", "SP",
        "A0", "A1", "A2", "A3",
        "A4", "A5", "A6", "A7",
        "T0", "T1", "T2", "T3",
        "T4", "T5", "T6", "T7",
        "T8", "R21", "FP", "S0",
        "S1", "S2", "S3", "S4",
        "S5", "S6", "S7", "S8",
    ];

    private static readonly string[] s_riscV64Registers =
    [
        "zero", "RA", "SP", "GP",
        "TP", "T0", "T1", "T2",
        "FP", "S1", "A0", "A1",
        "A2", "A3", "A4", "A5",
        "A6", "A7", "S2", "S3",
        "S4", "S5", "S6", "S7",
        "S8", "S9", "S10", "S11",
        "T3", "T4", "T5", "T6",
    ];

    int ISOSDacInterface.GetStackLimits(ClrDataAddress threadPtr, DacNullableByRef<ClrDataAddress> lower, DacNullableByRef<ClrDataAddress> upper, DacNullableByRef<ClrDataAddress> fp)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (threadPtr == 0 || (lower.IsNullRef && upper.IsNullRef && fp.IsNullRef))
                throw new ArgumentException();

            Contracts.IThread contract = _target.Contracts.Thread;
            TargetPointer stackBase, stackLimit, frameAddress;
            contract.GetStackLimitData(threadPtr.ToTargetPointer(_target), out stackBase, out stackLimit, out frameAddress);

            lower.TrySet(stackBase.ToClrDataAddress(_target));
            upper.TrySet(stackLimit.ToClrDataAddress(_target));
            fp.TrySet(frameAddress.ToClrDataAddress(_target));
        }
        catch (global::System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            ClrDataAddress lowerLocal = 0, upperLocal = 0, fpLocal = 0;
            int hrLocal = _legacyImpl.GetStackLimits(threadPtr, new(ref lowerLocal), new(ref upperLocal), new(ref fpLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(lower.IsNullRef || lower.Value == lowerLocal, $"cDAC: {lower.Value:x}, DAC: {lowerLocal:x}");
                Debug.Assert(upper.IsNullRef || upper.Value == upperLocal, $"cDAC: {upper.Value:x}, DAC: {upperLocal:x}");
                Debug.Assert(fp.IsNullRef || fp.Value == fpLocal, $"cDAC: {fp.Value:x}, DAC: {fpLocal:x}");
            }
        }
#endif
        return hr;
    }

    [GeneratedComClass]
    internal sealed partial class SOSStackRefEnum : ISOSStackRefEnum
    {
        private readonly Lock _apiLock;
        private readonly SOSStackRefData[] _refs;
        private uint _index;

        public SOSStackRefEnum(SOSStackRefData[] refs, Lock apiLock)
        {
            _apiLock = apiLock;
            _refs = refs;
        }

        int ISOSStackRefEnum.Next(uint count, SOSStackRefData[] refs, DacNullableByRef<uint> pFetched)
        {
            using Lock.Scope scope = _apiLock.EnterScope();
            int hr = HResults.S_OK;
            try
            {
                if (pFetched.IsNullRef || refs is null)
                    throw new NullReferenceException();

                count = Math.Min(count, (uint)refs.Length);
                uint written = 0;
                while (written < count && _index < _refs.Length)
                    refs[written++] = _refs[(int)_index++];

                pFetched.Value = written;
                // COMPAT: S_FALSE means more items remain, S_OK means enumeration is complete.
                // This is the inverse of the standard COM IEnumXxx convention, but matches
                // the legacy DAC behavior (see SOSHandleEnum.Next).
                hr = _index < _refs.Length ? HResults.S_FALSE : HResults.S_OK;
            }
            catch (System.Exception ex)
            {
                hr = ex.HResult;
            }

            return hr;
        }

        int ISOSStackRefEnum.EnumerateErrors(DacComNullableByRef<ISOSStackRefErrorEnum> ppEnum)
        {
            using Lock.Scope scope = _apiLock.EnterScope();
            return HResults.E_NOTIMPL;
        }

        int ISOSEnum.Skip(uint count)
        {
            using Lock.Scope scope = _apiLock.EnterScope();
            _index = Math.Min(_index + count, (uint)_refs.Length);
            return HResults.S_OK;
        }

        int ISOSEnum.Reset()
        {
            using Lock.Scope scope = _apiLock.EnterScope();
            _index = 0;
            return HResults.S_OK;
        }

        int ISOSEnum.GetCount(DacNullableByRef<uint> pCount)
        {
            using Lock.Scope scope = _apiLock.EnterScope();
            if (pCount.IsNullRef) return HResults.E_POINTER;
            pCount.Value = (uint)_refs.Length;
            return HResults.S_OK;
        }
    }

    int ISOSDacInterface.GetStackReferences(int osThreadID, DacComNullableByRef<ISOSStackRefEnum> ppEnum)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            IThread threadContract = _target.Contracts.Thread;
            IStackWalk stackWalkContract = _target.Contracts.StackWalk;
            ThreadData? matchingThread = null;

            ThreadStoreData threadStore = threadContract.GetThreadStoreData();
            TargetPointer threadAddr = threadStore.FirstThread;
            while (threadAddr != TargetPointer.Null)
            {
                ThreadData td = threadContract.GetThreadData(threadAddr);
                if (td.OSId.Value == (ulong)osThreadID)
                {
                    matchingThread = td;
                    break;
                }
                threadAddr = td.NextThread;
            }

            if (matchingThread is null)
            {
                throw new ArgumentException($"No thread with OS ID {osThreadID} was found.");
            }

            IReadOnlyList<StackReferenceData> refs = stackWalkContract.WalkStackReferences(matchingThread.Value, false);

            SOSStackRefData[] sosRefs = new SOSStackRefData[refs.Count];
            for (int i = 0; i < refs.Count; i++)
            {
                sosRefs[i] = new SOSStackRefData
                {
                    HasRegisterInformation = refs[i].HasRegisterInformation ? 1 : 0,
                    Register = refs[i].Register,
                    Offset = refs[i].Offset,
                    Address = refs[i].Address.Value,
                    Object = refs[i].Object.Value,
                    Flags = refs[i].Flags,
                    Source = refs[i].Source.Value,
                    SourceType = refs[i].SourceType switch
                    {
                        StackSourceType.InstructionPointer => SOSStackSourceType.SOS_StackSourceIP,
                        StackSourceType.Frame => SOSStackSourceType.SOS_StackSourceFrame,
                        StackSourceType.Other => SOSStackSourceType.SOS_StackSourceOther,
                        _ => throw new UnreachableException($"Unexpected {nameof(StackSourceType)}: {refs[i].SourceType}"),
                    },
                    StackPointer = refs[i].StackPointer.Value,
                };
            }

            ppEnum.Interface = new SOSStackRefEnum(sosRefs, _apiLock);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl is not null)
        {
            // Validate that the legacy DAC produces the same HResult.
            // We pass isNullRef: false to request actual enumeration, but we don't
            // compare individual refs — that's done by cdacstress.cpp at runtime.
            int hrLocal = _legacyImpl.GetStackReferences(osThreadID, new DacComNullableByRef<ISOSStackRefEnum>(isNullRef: false));
            Debug.ValidateHResult(hr, hrLocal);
        }
#endif
        return hr;
    }

    int ISOSDacInterface.GetStressLogAddress(DacNullableByRef<ClrDataAddress> stressLog)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        ulong stressLogAddress = _target.ReadGlobalPointer(Constants.Globals.StressLog);

#if DEBUG
        if (_legacyImpl is not null)
        {
            ClrDataAddress legacyStressLog = 0;
            Debug.Assert(HResults.S_OK == _legacyImpl.GetStressLogAddress(new(ref legacyStressLog)));
            Debug.Assert(legacyStressLog == stressLogAddress);
        }
#endif
        stressLog.Value = stressLogAddress;
        return HResults.S_OK;
    }

    int ISOSDacInterface.GetSyncBlockCleanupData(ClrDataAddress addr, DacNullableByRef<DacpSyncBlockCleanupData> data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (data.IsNullRef)
                throw new ArgumentException();
            ref DacpSyncBlockCleanupData d = ref data.Value;
            d = default;

            ISyncBlock syncBlockContract = _target.Contracts.SyncBlock;
            TargetPointer syncBlockPtr;
            if (addr == 0)
            {
                syncBlockPtr = syncBlockContract.GetSyncBlockFromCleanupList();
            }
            else
            {
                syncBlockPtr = addr.ToTargetPointer(_target);
            }

            if (syncBlockPtr != TargetPointer.Null)
            {
                d.SyncBlockPointer = syncBlockPtr.ToClrDataAddress(_target);
                d.nextSyncBlock = syncBlockContract.GetNextSyncBlock(syncBlockPtr).ToClrDataAddress(_target);
                if (syncBlockContract.GetBuiltInComData(syncBlockPtr, out TargetPointer rcw, out TargetPointer ccw, out TargetPointer ccf))
                {
                    d.blockRCW = rcw.ToClrDataAddress(_target);
                    d.blockClassFactory = ccf.ToClrDataAddress(_target);
                    d.blockCCW = ccw.ToClrDataAddress(_target);
                }
            }

            // Maintain backwards compatibility with old versions of CLRMD. They will not properly iterate, but at least it will not infinite loop.
            if (addr == 0)
                throw new ArgumentException();

        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl is not null)
        {
            DacpSyncBlockCleanupData dataLocal = default;
            int hrLocal = _legacyImpl.GetSyncBlockCleanupData(addr, new(ref dataLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                ref DacpSyncBlockCleanupData d = ref data.Value;
                Debug.Assert(d.SyncBlockPointer == dataLocal.SyncBlockPointer, $"cDAC: {d.SyncBlockPointer:x}, DAC: {dataLocal.SyncBlockPointer:x}");
                Debug.Assert(d.nextSyncBlock == dataLocal.nextSyncBlock, $"cDAC: {d.nextSyncBlock:x}, DAC: {dataLocal.nextSyncBlock:x}");
                Debug.Assert(d.blockRCW == dataLocal.blockRCW, $"cDAC: {d.blockRCW:x}, DAC: {dataLocal.blockRCW:x}");
                Debug.Assert(d.blockClassFactory == dataLocal.blockClassFactory, $"cDAC: {d.blockClassFactory:x}, DAC: {dataLocal.blockClassFactory:x}");
                Debug.Assert(d.blockCCW == dataLocal.blockCCW, $"cDAC: {d.blockCCW:x}, DAC: {dataLocal.blockCCW:x}");
            }
        }
#endif
        return hr;
    }

    int ISOSDacInterface.GetSyncBlockData(uint number, DacNullableByRef<DacpSyncBlockData> data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (data.IsNullRef)
                throw new ArgumentException();
            ref DacpSyncBlockData d = ref data.Value;
            d = default;
            d.bFree = Interop.BOOL.TRUE;

            ISyncBlock syncBlock = _target.Contracts.SyncBlock;
            uint syncBlockCount = syncBlock.GetSyncBlockCount();
            d.SyncBlockCount = syncBlockCount;
            if (syncBlockCount > 0 && number <= syncBlockCount)
            {
                d.bFree = syncBlock.IsSyncBlockFree(number) ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
                if (d.bFree == Interop.BOOL.FALSE)
                {
                    TargetPointer obj = syncBlock.GetSyncBlockObject(number);
                    d.Object = obj.ToClrDataAddress(_target);
                    if (syncBlock.GetSyncBlock(number) is TargetPointer syncBlockAddr && syncBlockAddr != TargetPointer.Null)
                    {
                        d.SyncBlockPointer = syncBlockAddr.ToClrDataAddress(_target);
                        if (syncBlock.GetBuiltInComData(syncBlockAddr, out TargetPointer rcw, out TargetPointer ccw, out TargetPointer ccf))
                        {
                            d.COMFlags = (rcw & ~(_rcwMask)) != TargetPointer.Null ? (uint)DacpSyncBlockData.COMFlagsEnum.HasRCW : 0;
                            d.COMFlags |= ccw != TargetPointer.Null ? (uint)DacpSyncBlockData.COMFlagsEnum.HasCCW : 0;
                            d.COMFlags |= ccf != TargetPointer.Null ? (uint)DacpSyncBlockData.COMFlagsEnum.HasCCF : 0;
                        }
                        bool monitorHeld = syncBlock.TryGetLockInfo(syncBlockAddr, out uint owningThreadId, out uint recursion);
                        d.MonitorHeld = monitorHeld ? (uint)1 : 0;
                        if (monitorHeld)
                        {
                            d.Recursion = recursion + 1;
                            IThread thread = _target.Contracts.Thread;
                            TargetPointer threadPtr = thread.IdToThread(owningThreadId);
                            d.HoldingThread = threadPtr.ToClrDataAddress(_target);
                        }

                        TargetPointer appDomain = _target.Contracts.Loader.GetAppDomain();
                        d.appDomainPtr = appDomain.ToClrDataAddress(_target);

                        d.AdditionalThreadCount = syncBlock.GetAdditionalThreadCount(syncBlockAddr);

                    }
                }
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl is not null)
        {
            DacpSyncBlockData dataLocal = default;
            int hrLocal = _legacyImpl.GetSyncBlockData(number, new(ref dataLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                ref DacpSyncBlockData d = ref data.Value;
                Debug.Assert(d.Object == dataLocal.Object, $"cDAC: {d.Object:x}, DAC: {dataLocal.Object:x}");
                Debug.Assert(d.bFree == dataLocal.bFree, $"cDAC: {d.bFree}, DAC: {dataLocal.bFree}");
                Debug.Assert(d.SyncBlockPointer == dataLocal.SyncBlockPointer, $"cDAC: {d.SyncBlockPointer:x}, DAC: {dataLocal.SyncBlockPointer:x}");
                Debug.Assert(d.COMFlags == dataLocal.COMFlags, $"cDAC: {d.COMFlags}, DAC: {dataLocal.COMFlags}");
                Debug.Assert(d.MonitorHeld == dataLocal.MonitorHeld, $"cDAC: {d.MonitorHeld}, DAC: {dataLocal.MonitorHeld}");
                if (d.MonitorHeld != 0)
                {
                    Debug.Assert(d.Recursion == dataLocal.Recursion, $"cDAC: {d.Recursion}, DAC: {dataLocal.Recursion}");
                    Debug.Assert(d.HoldingThread == dataLocal.HoldingThread, $"cDAC: {d.HoldingThread:x}, DAC: {dataLocal.HoldingThread:x}");
                }
                Debug.Assert(d.AdditionalThreadCount == dataLocal.AdditionalThreadCount, $"cDAC: {d.AdditionalThreadCount}, DAC: {dataLocal.AdditionalThreadCount}");
                Debug.Assert(d.appDomainPtr == dataLocal.appDomainPtr, $"cDAC: {d.appDomainPtr:x}, DAC: {dataLocal.appDomainPtr:x}");
                Debug.Assert(d.SyncBlockCount == dataLocal.SyncBlockCount, $"cDAC: {d.SyncBlockCount}, DAC: {dataLocal.SyncBlockCount}");
            }
        }
#endif
        return hr;
    }

    int ISOSDacInterface.GetThreadAllocData(ClrDataAddress thread, DacNullableByRef<DacpAllocData> data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (thread == 0)
                throw new ArgumentException();
            if (data.IsNullRef)
                throw new NullReferenceException();

            Contracts.IThread contract = _target.Contracts.Thread;
            contract.GetThreadAllocContext(thread.ToTargetPointer(_target), out long allocBytes, out long allocBytesLoh);
            data.Value.allocBytes = (ClrDataAddress)(ulong)allocBytes;
            data.Value.allocBytesLoh = (ClrDataAddress)(ulong)allocBytesLoh;
        }
        catch (global::System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            DacpAllocData dataLocal = default;
            int hrLocal = _legacyImpl.GetThreadAllocData(thread, new(ref dataLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(data.Value.allocBytes == dataLocal.allocBytes, $"cDAC: {data.Value.allocBytes:x}, DAC: {dataLocal.allocBytes:x}");
                Debug.Assert(data.Value.allocBytesLoh == dataLocal.allocBytesLoh, $"cDAC: {data.Value.allocBytesLoh:x}, DAC: {dataLocal.allocBytesLoh:x}");
            }
        }
#endif
        return hr;
    }

    int ISOSDacInterface.GetThreadData(ClrDataAddress thread, DacNullableByRef<DacpThreadData> data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (thread == 0 || data.IsNullRef)
                throw new ArgumentException();
            Contracts.IThread contract = _target.Contracts.Thread;
            Contracts.ThreadData threadData = contract.GetThreadData(thread.ToTargetPointer(_target));
            ref DacpThreadData d = ref data.Value;
            d.corThreadId = (int)threadData.Id;
            d.osThreadId = (int)threadData.OSId.Value;
            d.state = (int)threadData.State;
            d.preemptiveGCDisabled = (uint)(threadData.PreemptiveGCDisabled ? 1 : 0);
            d.allocContextPtr = threadData.AllocContextPointer.ToClrDataAddress(_target);
            d.allocContextLimit = threadData.AllocContextLimit.ToClrDataAddress(_target);
            d.fiberData = 0;    // Always set to 0 - fibers are no longer supported

            TargetPointer appDomain = _target.Contracts.Loader.GetAppDomain();
            d.context = appDomain.ToClrDataAddress(_target);
            d.domain = appDomain.ToClrDataAddress(_target);

            d.lockCount = -1;   // Always set to -1 - lock count was .NET Framework and no longer needed
            d.pFrame = threadData.Frame.ToClrDataAddress(_target);
            d.firstNestedException = threadData.FirstNestedException.ToClrDataAddress(_target);
            d.teb = 0;    // TEB is no longer provided by the DAC - consumers should look it up from the OS thread ID
            d.lastThrownObjectHandle = threadData.LastThrownObjectHandle.ToClrDataAddress(_target);
            d.nextThread = threadData.NextThread.ToClrDataAddress(_target);
        }
        catch (global::System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            DacpThreadData dataLocal = default;
            int hrLocal = _legacyImpl.GetThreadData(thread, new(ref dataLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                ref DacpThreadData d = ref data.Value;
                Debug.Assert(d.corThreadId == dataLocal.corThreadId, $"cDAC: {d.corThreadId}, DAC: {dataLocal.corThreadId}");
                Debug.Assert(d.osThreadId == dataLocal.osThreadId, $"cDAC: {d.osThreadId}, DAC: {dataLocal.osThreadId}");
                // The cDAC exposes only the subset of Thread::m_State bits wrapped by the
                // ThreadState contract enum; mask the legacy raw state the same way before comparing.
                int wrappedStateMask = 0;
                foreach (Contracts.ThreadState stateFlag in Enum.GetValues<Contracts.ThreadState>())
                    wrappedStateMask |= (int)stateFlag;
                Debug.Assert(d.state == (dataLocal.state & wrappedStateMask), $"cDAC: {d.state}, DAC: {dataLocal.state & wrappedStateMask}");
                Debug.Assert(d.preemptiveGCDisabled == dataLocal.preemptiveGCDisabled, $"cDAC: {d.preemptiveGCDisabled}, DAC: {dataLocal.preemptiveGCDisabled}");
                Debug.Assert(d.allocContextPtr == dataLocal.allocContextPtr, $"cDAC: {d.allocContextPtr:x}, DAC: {dataLocal.allocContextPtr:x}");
                Debug.Assert(d.allocContextLimit == dataLocal.allocContextLimit, $"cDAC: {d.allocContextLimit:x}, DAC: {dataLocal.allocContextLimit:x}");
                Debug.Assert(d.fiberData == dataLocal.fiberData, $"cDAC: {d.fiberData:x}, DAC: {dataLocal.fiberData:x}");
                Debug.Assert(d.context == dataLocal.context, $"cDAC: {d.context:x}, DAC: {dataLocal.context:x}");
                Debug.Assert(d.domain == dataLocal.domain, $"cDAC: {d.domain:x}, DAC: {dataLocal.domain:x}");
                Debug.Assert(d.lockCount == dataLocal.lockCount, $"cDAC: {d.lockCount}, DAC: {dataLocal.lockCount}");
                Debug.Assert(d.pFrame == dataLocal.pFrame, $"cDAC: {d.pFrame:x}, DAC: {dataLocal.pFrame:x}");
                Debug.Assert(d.firstNestedException == dataLocal.firstNestedException, $"cDAC: {d.firstNestedException:x}, DAC: {dataLocal.firstNestedException:x}");
                Debug.Assert(d.lastThrownObjectHandle == dataLocal.lastThrownObjectHandle, $"cDAC: {d.lastThrownObjectHandle:x}, DAC: {dataLocal.lastThrownObjectHandle:x}");
                Debug.Assert(d.nextThread == dataLocal.nextThread, $"cDAC: {d.nextThread:x}, DAC: {dataLocal.nextThread:x}");
            }
        }
#endif
        return hr;
    }
    int ISOSDacInterface.GetThreadFromThinlockID(uint thinLockId, DacNullableByRef<ClrDataAddress> pThread)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (pThread.IsNullRef)
                throw new ArgumentException();
            TargetPointer threadPtr = _target.Contracts.Thread.IdToThread(thinLockId);
            pThread.Value = threadPtr.ToClrDataAddress(_target);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl is not null)
        {
            ClrDataAddress pThreadLocal = 0;
            int hrLocal = _legacyImpl.GetThreadFromThinlockID(thinLockId, new(ref pThreadLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pThread.Value == pThreadLocal);
            }
        }
#endif
        return hr;
    }
    int ISOSDacInterface.GetThreadLocalModuleData(ClrDataAddress thread, uint index, nint data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        // CoreCLR does not use thread local modules anymore
        int hr = HResults.E_NOTIMPL;

#if DEBUG
        if (_legacyImpl is not null)
        {
            int hrLocal = _legacyImpl.GetThreadLocalModuleData(thread, index, data);
            Debug.ValidateHResult(hr, hrLocal);
        }
#endif

        return hr;
    }

    int ISOSDacInterface.GetThreadpoolData(nint data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        // This API is not implemented by the legacy DAC
        int hr = HResults.E_NOTIMPL;

#if DEBUG
        if (_legacyImpl is not null)
        {
            int hrLocal = _legacyImpl.GetThreadpoolData(data);
            Debug.ValidateHResult(hr, hrLocal);
        }
#endif

        return hr;
    }

    int ISOSDacInterface.GetThreadStoreData(DacNullableByRef<DacpThreadStoreData> data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (data.IsNullRef)
                throw new ArgumentException();
            Contracts.IThread thread = _target.Contracts.Thread;
            Contracts.ThreadStoreData threadStoreData = thread.GetThreadStoreData();
            ref DacpThreadStoreData d = ref data.Value;
            d.threadCount = threadStoreData.ThreadCount;
            d.firstThread = threadStoreData.FirstThread.ToClrDataAddress(_target);
            d.finalizerThread = threadStoreData.FinalizerThread.ToClrDataAddress(_target);
            d.gcThread = threadStoreData.GCThread.ToClrDataAddress(_target);

            Contracts.ThreadStoreCounts threadCounts = thread.GetThreadCounts();
            d.unstartedThreadCount = threadCounts.UnstartedThreadCount;
            d.backgroundThreadCount = threadCounts.BackgroundThreadCount;
            d.pendingThreadCount = threadCounts.PendingThreadCount;
            d.deadThreadCount = threadCounts.DeadThreadCount;

            d.fHostConfig = 0; // Always 0 for non-Framework
        }
        catch (global::System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            DacpThreadStoreData dataLocal = default;
            int hrLocal = _legacyImpl.GetThreadStoreData(new(ref dataLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                ref DacpThreadStoreData d = ref data.Value;
                Debug.Assert(d.threadCount == dataLocal.threadCount);
                Debug.Assert(d.firstThread == dataLocal.firstThread);
                Debug.Assert(d.finalizerThread == dataLocal.finalizerThread);
                Debug.Assert(d.gcThread == dataLocal.gcThread);
                Debug.Assert(d.unstartedThreadCount == dataLocal.unstartedThreadCount);
                Debug.Assert(d.backgroundThreadCount == dataLocal.backgroundThreadCount);
                Debug.Assert(d.pendingThreadCount == dataLocal.pendingThreadCount);
                Debug.Assert(d.deadThreadCount == dataLocal.deadThreadCount);
                Debug.Assert(d.fHostConfig == dataLocal.fHostConfig);
            }
        }
#endif
        return hr;
    }

    int ISOSDacInterface.GetTLSIndex(DacNullableByRef<uint> pIndex)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (pIndex.IsNullRef)
                throw new ArgumentException();
            uint TlsIndexBase = _target.Read<uint>(_target.ReadGlobalPointer(Constants.Globals.TlsIndexBase));
            uint OffsetOfCurrentThreadInfo = _target.Read<uint>(_target.ReadGlobalPointer(Constants.Globals.OffsetOfCurrentThreadInfo));
            uint CombinedTlsIndex = TlsIndexBase + (OffsetOfCurrentThreadInfo << 16) + 0x80000000;
            pIndex.Value = CombinedTlsIndex;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl is not null)
        {
            uint indexLocal = 0;
            int hrLocal = _legacyImpl.GetTLSIndex(new(ref indexLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK || hr == HResults.S_FALSE)
            {
                Debug.Assert(pIndex.Value == indexLocal);
            }
        }
#endif
        return hr;
    }
    int ISOSDacInterface.GetUsefulGlobals(DacNullableByRef<DacpUsefulGlobalsData> data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (data.IsNullRef)
                throw new ArgumentException();
            ref DacpUsefulGlobalsData d = ref data.Value;
            Contracts.IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
            d.ArrayMethodTable = rts.GetWellKnownMethodTable(Contracts.WellKnownMethodTable.Array).ToClrDataAddress(_target);
            d.StringMethodTable = rts.GetWellKnownMethodTable(Contracts.WellKnownMethodTable.String).ToClrDataAddress(_target);
            d.ObjectMethodTable = rts.GetWellKnownMethodTable(Contracts.WellKnownMethodTable.Object).ToClrDataAddress(_target);
            d.ExceptionMethodTable = rts.GetWellKnownMethodTable(Contracts.WellKnownMethodTable.Exception).ToClrDataAddress(_target);
            d.FreeMethodTable = rts.GetWellKnownMethodTable(Contracts.WellKnownMethodTable.Free).ToClrDataAddress(_target);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;

            // There are some scenarios where SOS can call GetUsefulGlobals before the globals are initialized,
            // in these cases set the method table pointers to 0 and assert that the legacy DAC returns the same
            // uninitialized values.
            if (!data.IsNullRef)
                data.Value = default;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            DacpUsefulGlobalsData dataLocal = default;
            int hrLocal = _legacyImpl.GetUsefulGlobals(new(ref dataLocal));
            // SOS can call GetUsefulGlobals before the global pointers are initialized.
            // In the DAC, this behavior depends on the compiler.
            // MSVC builds: the DAC global table is a compile time constant and the DAC will return successfully.
            // Clang builds: the DAC global table is constructed at runtime and the DAC will fail.
            // Because of this variation, we cannot match the DAC behavior exactly.
            // As long as the returned data matches, it should be fine.
            if (hr == HResults.S_OK || hrLocal == HResults.S_OK)
            {
                ref DacpUsefulGlobalsData d = ref data.Value;
                Debug.Assert(d.ArrayMethodTable == dataLocal.ArrayMethodTable);
                Debug.Assert(d.StringMethodTable == dataLocal.StringMethodTable);
                Debug.Assert(d.ObjectMethodTable == dataLocal.ObjectMethodTable);
                Debug.Assert(d.ExceptionMethodTable == dataLocal.ExceptionMethodTable);
                Debug.Assert(d.FreeMethodTable == dataLocal.FreeMethodTable);
            }
        }
#endif
        return hr;
    }

    int ISOSDacInterface.GetWorkRequestData(ClrDataAddress addrWorkRequest, nint data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        // This API is not implemented by the legacy DAC
        int hr = HResults.E_NOTIMPL;

#if DEBUG
        if (_legacyImpl is not null)
        {
            int hrLocal = _legacyImpl.GetWorkRequestData(addrWorkRequest, data);
            Debug.ValidateHResult(hr, hrLocal);
        }
#endif

        return hr;
    }

#if DEBUG
    internal sealed class TraverseEhInfoExpected
    {
        public TraverseEhInfoExpected(List<DACEHInfo> elements, bool expectAbort, uint? abortIndex = null)
        {
            Elements = elements;
            ExpectAbort = expectAbort;
            AbortIndex = abortIndex;
        }

        public List<DACEHInfo> Elements { get; }
        public bool ExpectAbort { get; }
        public uint? AbortIndex { get; }
        public int CallbackCount { get; set; }
    }

    [UnmanagedCallersOnly]
    private static int TraverseEHInfoCallback(uint clauseIndex, uint totalClauses, DACEHInfo* pEHInfo, void* expectedEhInfo)
    {
        var expected = (TraverseEhInfoExpected)GCHandle.FromIntPtr((nint)expectedEhInfo).Target!;
        Debug.Assert(clauseIndex < totalClauses, $"Invalid clause index {clauseIndex} of {totalClauses}");
        if (clauseIndex < expected.Elements.Count)
        {
            DACEHInfo expectedEhClause = expected.Elements[(int)clauseIndex];
            Debug.Assert(pEHInfo->clauseType == expectedEhClause.clauseType, $"cDAC: {expectedEhClause.clauseType}, DAC: {pEHInfo->clauseType}");
            Debug.Assert(pEHInfo->tryStartOffset == expectedEhClause.tryStartOffset, $"cDAC: {expectedEhClause.tryStartOffset:x}, DAC: {pEHInfo->tryStartOffset:x}");
            Debug.Assert(pEHInfo->tryEndOffset == expectedEhClause.tryEndOffset, $"cDAC: {expectedEhClause.tryEndOffset:x}, DAC: {pEHInfo->tryEndOffset:x}");
            Debug.Assert(pEHInfo->handlerStartOffset == expectedEhClause.handlerStartOffset, $"cDAC: {expectedEhClause.handlerStartOffset:x}, DAC: {pEHInfo->handlerStartOffset:x}");
            Debug.Assert(pEHInfo->handlerEndOffset == expectedEhClause.handlerEndOffset, $"cDAC: {expectedEhClause.handlerEndOffset:x}, DAC: {pEHInfo->handlerEndOffset:x}");
            Debug.Assert(pEHInfo->isDuplicateClause == expectedEhClause.isDuplicateClause, $"cDAC: {expectedEhClause.isDuplicateClause}, DAC: {pEHInfo->isDuplicateClause}");
            Debug.Assert(pEHInfo->filterOffset == expectedEhClause.filterOffset, $"cDAC: {expectedEhClause.filterOffset:x}, DAC: {pEHInfo->filterOffset:x}");
            Debug.Assert(pEHInfo->isCatchAllHandler == expectedEhClause.isCatchAllHandler, $"cDAC: {expectedEhClause.isCatchAllHandler}, DAC: {pEHInfo->isCatchAllHandler}");
            Debug.Assert(pEHInfo->moduleAddr == expectedEhClause.moduleAddr, $"cDAC: {expectedEhClause.moduleAddr:x}, DAC: {pEHInfo->moduleAddr:x}");
            Debug.Assert(pEHInfo->mtCatch == expectedEhClause.mtCatch, $"cDAC: {expectedEhClause.mtCatch:x}, DAC: {pEHInfo->mtCatch:x}");
            Debug.Assert(pEHInfo->tokCatch == expectedEhClause.tokCatch, $"cDAC: {expectedEhClause.tokCatch:x}, DAC: {pEHInfo->tokCatch:x}");
        }
        else
        {
            Debug.Fail($"Received unexpected clause index {clauseIndex} of {totalClauses}");
        }

        expected.CallbackCount++;

        if (expected.ExpectAbort && expected.AbortIndex == clauseIndex)
        {
            return 0; // Return 0 to trigger E_ABORT and stop enumeration
        }
        return 1; // Return non-zero to continue enumeration
    }
#endif
    int ISOSDacInterface.TraverseEHInfo(ClrDataAddress ip, nint pCallback, nint token)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
#if DEBUG
        List<DACEHInfo> clausesLocal = new();
#endif
        int E_ABORT = unchecked((int)0x80004004);
        uint lastIndex = 0;

        try
        {
            if (ip == 0 || pCallback == 0)
            {
                throw new ArgumentException();
            }

            IExecutionManager executionManager = _target.Contracts.ExecutionManager;

            CodeBlockHandle? handle = executionManager.GetCodeBlockHandle(ip.ToTargetCodePointer(_target));
            if (handle is not CodeBlockHandle codeBlockHandle)
            {
                throw new ArgumentException();
            }

            delegate* unmanaged<uint, uint, DACEHInfo*, void*, int> callback = (delegate* unmanaged<uint, uint, DACEHInfo*, void*, int>)pCallback;
            List<ExceptionClauseInfo> exceptionClauses = executionManager.GetExceptionClauses(codeBlockHandle);
            uint numClauses = (uint)exceptionClauses.Count;
            for (uint i = 0; i < numClauses; i++)
            {
                ExceptionClauseInfo clause = exceptionClauses[(int)i];
                DACEHInfo ehInfo = default;
                ehInfo.clauseType = clause.ClauseType switch
                {
                    ExceptionClauseInfo.ExceptionClauseFlags.Fault => DACEHInfo.EHClauseType.EHFault,
                    ExceptionClauseInfo.ExceptionClauseFlags.Finally => DACEHInfo.EHClauseType.EHFinally,
                    ExceptionClauseInfo.ExceptionClauseFlags.Filter => DACEHInfo.EHClauseType.EHFilter,
                    ExceptionClauseInfo.ExceptionClauseFlags.Typed => DACEHInfo.EHClauseType.EHTyped,
                    _ => DACEHInfo.EHClauseType.EHUnknown,
                };

                ehInfo.filterOffset = clause.FilterOffset is uint filterOffset ? (ulong)filterOffset : 0;
                ehInfo.isCatchAllHandler = clause.IsCatchAllHandler is true ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
                ehInfo.tokCatch = clause.ClassToken is uint classToken ? classToken : 0;
                ehInfo.moduleAddr = clause.ModuleAddr is TargetPointer moduleAddr ? moduleAddr.ToClrDataAddress(_target) : 0;
                ehInfo.mtCatch = clause.TypeHandle is TargetNUInt th ? new TargetPointer(th.Value).ToClrDataAddress(_target) : 0;

                ehInfo.tryStartOffset = (ulong)clause.TryStartPC;
                ehInfo.tryEndOffset = (ulong)clause.TryEndPC;
                ehInfo.handlerStartOffset = (ulong)clause.HandlerStartPC;
                ehInfo.handlerEndOffset = (ulong)clause.HandlerEndPC;
#if DEBUG
                clausesLocal.Add(ehInfo);
#endif
                if (callback(i, numClauses, &ehInfo, (void*)token) == 0)
                {
                    lastIndex = i;
                    throw Marshal.GetExceptionForHR(E_ABORT)!;
                }
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            TraverseEhInfoExpected expected = new(clausesLocal, hr == E_ABORT, hr == E_ABORT ? lastIndex : null);
            GCHandle expectedHandle = GCHandle.Alloc(expected);
            try
            {
                nint tokenDebug = GCHandle.ToIntPtr(expectedHandle);
                delegate* unmanaged<uint, uint, DACEHInfo*, void*, int> callbackDebugPtr = &TraverseEHInfoCallback;

                int hrLocal = _legacyImpl.TraverseEHInfo(ip, (nint)callbackDebugPtr, tokenDebug);
                Debug.ValidateHResult(hr, hrLocal, HResultValidationMode.Exact);
            }
            finally
            {
                expectedHandle.Free();
            }
        }
#endif
        return hr;
    }

#if DEBUG
    [ThreadStatic]
    private static List<(ulong VirtualAddress, nuint VirtualSize)>? _debugTraverseLoaderHeapBlocks;
    [ThreadStatic]
    private static uint _debugTraverseLoaderDebugCount;

    private static List<(ulong VirtualAddress, nuint VirtualSize)> DebugTraverseLoaderHeapBlocks
        => _debugTraverseLoaderHeapBlocks ??= new();

    [UnmanagedCallersOnly]
    private static void TraverseLoaderHeapDebugCallback(ulong virtualAddress, nuint virtualSize, Interop.BOOL _)
    {
        List<(ulong VirtualAddress, nuint VirtualSize)> expected = DebugTraverseLoaderHeapBlocks;
        bool found = expected.Remove((virtualAddress, virtualSize));
        _debugTraverseLoaderDebugCount++;
        Debug.Assert(found, $"Unexpected loader heap block: address={virtualAddress:x}, size={virtualSize:x}");
    }
#endif

    private int TraverseLoaderHeapCore(TargetPointer loaderHeapAddr, delegate* unmanaged<ulong, nuint, Interop.BOOL, void> pCallback)
    {
        int hr = HResults.S_OK;
#if DEBUG
        DebugTraverseLoaderHeapBlocks.Clear();
        _debugTraverseLoaderDebugCount = 0;
#endif
        try
        {
            if (loaderHeapAddr == TargetPointer.Null || pCallback is null)
                throw new ArgumentException();
            int iterationMax = 8192;

            Contracts.ILoader loader = _target.Contracts.Loader;
            using IEnumerator<Contracts.LoaderHeapBlock> blocks = loader.EnumerateLoaderHeapBlocks(loaderHeapAddr).GetEnumerator();
            int i = 0;
            try
            {
                while (i < iterationMax && blocks.MoveNext())
                {
                    i++;
                    Contracts.LoaderHeapBlock block = blocks.Current;
                    pCallback(block.Address.Value, (nuint)block.Size.Value, i == 1 ? Interop.BOOL.TRUE : Interop.BOOL.FALSE);
#if DEBUG
                    DebugTraverseLoaderHeapBlocks.Add((block.Address.Value, (nuint)block.Size.Value));
#endif
                }
            }
            catch (VirtualReadException)
            {
                throw new NullReferenceException();
            }
            catch (InvalidOperationException)
            {
                throw new NullReferenceException();
            }
            if (i >= iterationMax)
                hr = HResults.S_FALSE;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
        return hr;
    }

    int ISOSDacInterface.TraverseLoaderHeap(ClrDataAddress loaderHeapAddr, nint pCallback)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = TraverseLoaderHeapCore(loaderHeapAddr.ToTargetPointer(_target), (delegate* unmanaged<ulong, nuint, Interop.BOOL, void>)pCallback);
#if DEBUG
        if (_legacyImpl is not null)
        {
            int cdacCount = DebugTraverseLoaderHeapBlocks.Count;
            delegate* unmanaged<ulong, nuint, Interop.BOOL, void> debugCallbackPtr = &TraverseLoaderHeapDebugCallback;
            int hrLocal = _legacyImpl.TraverseLoaderHeap(loaderHeapAddr, (nint)debugCallbackPtr);
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK || hr == HResults.S_FALSE)
            {
                Debug.Assert(DebugTraverseLoaderHeapBlocks.Count == 0,
                    $"cDAC found {cdacCount} blocks, DAC matched {_debugTraverseLoaderDebugCount}, {DebugTraverseLoaderHeapBlocks.Count} unmatched");
                Debug.Assert(_debugTraverseLoaderDebugCount == (uint)cdacCount,
                    $"cDAC: {cdacCount} blocks, DAC: {_debugTraverseLoaderDebugCount} blocks");
            }
        }
#endif
        return hr;
    }

#if DEBUG
    [UnmanagedCallersOnly]
    private static void TraverseModuleMapCallback(uint index, ulong moduleAddr, void* expectedElements)
    {
        var expectedElementsDict = (Dictionary<ulong, uint>)GCHandle.FromIntPtr((nint)expectedElements).Target!;
        if (expectedElementsDict.TryGetValue(moduleAddr, out uint expectedIndex) && expectedIndex == index)
        {
            expectedElementsDict[default]++; // Increment the count for verification
        }
        else
        {
            Debug.Assert(false, $"Unexpected module address {moduleAddr:x} at index {index}");
        }
    }
#endif
    int ISOSDacInterface.TraverseModuleMap(ModuleMapType mmt, ClrDataAddress moduleAddr, nint pCallback, nint token)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        IEnumerable<(TargetPointer Address, uint Index)> elements = Enumerable.Empty<(TargetPointer, uint)>();
        try
        {
            if (moduleAddr == 0)
                throw new ArgumentException();

            Contracts.ILoader loader = _target.Contracts.Loader;
            TargetPointer moduleAddrPtr = moduleAddr.ToTargetPointer(_target);
            Contracts.ModuleHandle moduleHandle = loader.GetModuleHandleFromModulePtr(moduleAddrPtr);
            switch (mmt)
            {
                case ModuleMapType.TYPEDEFTOMETHODTABLE:
                    elements = loader.EnumerateModuleLookupMap(moduleHandle, ModuleLookupMapKind.TypeDefToMethodTable);
                    break;
                case ModuleMapType.TYPEREFTOMETHODTABLE:
                    elements = loader.EnumerateModuleLookupMap(moduleHandle, ModuleLookupMapKind.TypeRefToMethodTable);
                    break;
                default:
                    throw new ArgumentException();
            }
            delegate* unmanaged<uint, ulong, void*, void> callback = (delegate* unmanaged<uint, ulong, void*, void>)pCallback;
            foreach ((TargetPointer element, uint metadataToken) in elements)
            {
                // Call the callback with each element
                callback(EcmaMetadataUtils.GetRowId(metadataToken), element.ToClrDataAddress(_target).Value, (void*)token);
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl is not null)
        {
            Dictionary<ulong, uint> expectedElements = elements.ToDictionary(tuple => tuple.Address.ToClrDataAddress(_target).Value, tuple => EcmaMetadataUtils.GetRowId(tuple.Index));
            expectedElements.Add(default, 0);
            nint tokenDebug = GCHandle.ToIntPtr(GCHandle.Alloc(expectedElements));
            delegate* unmanaged<uint, ulong, void*, void> callbackDebugPtr = &TraverseModuleMapCallback;

            int hrLocal = _legacyImpl.TraverseModuleMap(mmt, moduleAddr, (nint)callbackDebugPtr, tokenDebug);
            Debug.ValidateHResult(hr, hrLocal);
            Debug.Assert(expectedElements[default] == elements.Count(), $"cDAC: {elements.Count()} elements, DAC: {expectedElements[default]} elements");
            GCHandle.FromIntPtr(tokenDebug).Free();
        }
#endif
        return hr;
    }
#if DEBUG
    [UnmanagedCallersOnly]
    private static Interop.BOOL TraverseRCWCleanupListCallback(ulong rcwAddr, ulong ctx, ulong staThread, Interop.BOOL isFreeThreaded, void* expectedElements)
    {
        var expectedElementsDict = (Dictionary<ulong, ulong>)GCHandle.FromIntPtr((nint)expectedElements).Target!;
        if (expectedElementsDict.TryGetValue(rcwAddr, out ulong expectedCtx) && expectedCtx == ctx)
        {
            expectedElementsDict[default]++; // Increment the count for verification
        }
        else
        {
            Debug.Fail($"Unexpected RCW address {rcwAddr:x} or context {ctx:x}");
        }
        return Interop.BOOL.TRUE;
    }
#endif
    int ISOSDacInterface.TraverseRCWCleanupList(ClrDataAddress cleanupListPtr, nint pCallback, nint token)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        IEnumerable<Contracts.RCWCleanupInfo> cleanupInfos = Enumerable.Empty<Contracts.RCWCleanupInfo>();
        try
        {
            if (pCallback == 0)
                throw new ArgumentException();

            Contracts.IBuiltInCOM contract = _target.Contracts.BuiltInCOM; // E_NOTIMPL if not defined (non-Windows)
            TargetPointer listPtr = cleanupListPtr.ToTargetPointer(_target);

            delegate* unmanaged<ulong, ulong, ulong, Interop.BOOL, void*, Interop.BOOL> callback = (delegate* unmanaged<ulong, ulong, ulong, Interop.BOOL, void*, Interop.BOOL>)pCallback;
            cleanupInfos = contract.GetRCWCleanupList(listPtr);
            foreach (Contracts.RCWCleanupInfo info in cleanupInfos)
            {
                callback(
                    info.RCW.ToClrDataAddress(_target).Value,
                    info.Context.ToClrDataAddress(_target).Value,
                    info.STAThread.ToClrDataAddress(_target).Value,
                    info.IsFreeThreaded ? Interop.BOOL.TRUE : Interop.BOOL.FALSE,
                    (void*)token);
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl is not null)
        {
            Dictionary<ulong, ulong> expectedElements = cleanupInfos.ToDictionary(info => info.RCW.ToClrDataAddress(_target).Value, info => info.Context.ToClrDataAddress(_target).Value);
            expectedElements.Add(default, 0);
            GCHandle expectedElementsHandle = GCHandle.Alloc(expectedElements);
            nint tokenDebug = GCHandle.ToIntPtr(expectedElementsHandle);
            delegate* unmanaged<ulong, ulong, ulong, Interop.BOOL, void*, Interop.BOOL> callbackDebugPtr = &TraverseRCWCleanupListCallback;

            int hrLocal = _legacyImpl.TraverseRCWCleanupList(cleanupListPtr, (nint)callbackDebugPtr, tokenDebug);
            Debug.ValidateHResult(hr, hrLocal);
            Debug.Assert(expectedElements[default] == (ulong)cleanupInfos.Count(), $"cDAC: {cleanupInfos.Count()} elements, DAC: {expectedElements[default]} elements");
            expectedElementsHandle.Free();
        }
#endif
        return hr;
    }
    int ISOSDacInterface.TraverseVirtCallStubHeap(ClrDataAddress pAppDomain, VCSHeapType heaptype, nint pCallback)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            // Native DAC only validates pAppDomain here; traversal always uses the global loader allocator.
            if (pAppDomain == 0 || pCallback == 0)
                throw new ArgumentException();

            Contracts.ILoader loader = _target.Contracts.Loader;
            TargetPointer globalLoaderAllocator = loader.GetGlobalLoaderAllocator();
            IReadOnlyDictionary<Contracts.LoaderAllocatorHeapType, TargetPointer> heaps = loader.GetLoaderAllocatorHeaps(globalLoaderAllocator);

            if (!heaps.ContainsKey(Contracts.LoaderAllocatorHeapType.IndcellHeap))
                throw new NullReferenceException();

            Contracts.LoaderAllocatorHeapType heapKey = heaptype switch
            {
                VCSHeapType.IndcellHeap => Contracts.LoaderAllocatorHeapType.IndcellHeap,
                VCSHeapType.CacheEntryHeap => Contracts.LoaderAllocatorHeapType.CacheEntryHeap,
                _ => throw new ArgumentException(),
            };

            if (heaps.TryGetValue(heapKey, out TargetPointer heap) && heap != TargetPointer.Null)
            {
                hr = TraverseLoaderHeapCore(heap, (delegate* unmanaged<ulong, nuint, Interop.BOOL, void>)pCallback);
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            int cdacCount = DebugTraverseLoaderHeapBlocks.Count;
            delegate* unmanaged<ulong, nuint, Interop.BOOL, void> debugCallbackPtr = &TraverseLoaderHeapDebugCallback;
            int hrLocal = _legacyImpl.TraverseVirtCallStubHeap(pAppDomain, heaptype, (nint)debugCallbackPtr);
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK || hr == HResults.S_FALSE)
            {
                Debug.Assert(DebugTraverseLoaderHeapBlocks.Count == 0,
                    $"cDAC found {cdacCount} blocks, DAC matched {_debugTraverseLoaderDebugCount}, {DebugTraverseLoaderHeapBlocks.Count} unmatched");
                Debug.Assert(_debugTraverseLoaderDebugCount == (uint)cdacCount,
                    $"cDAC: {cdacCount} blocks, DAC: {_debugTraverseLoaderDebugCount} blocks");
            }
        }
#endif
        return hr;
    }
#endregion ISOSDacInterface

    #region ISOSDacInterface2
    int ISOSDacInterface2.GetObjectExceptionData(ClrDataAddress objectAddress, DacNullableByRef<DacpExceptionObjectData> data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        try
        {
            Contracts.IException contract = _target.Contracts.Exception;
            Contracts.ExceptionData exceptionData = contract.GetExceptionData(objectAddress.ToTargetPointer(_target));
            ref DacpExceptionObjectData d = ref data.Value;
            d.Message = exceptionData.Message.ToClrDataAddress(_target);
            d.InnerException = exceptionData.InnerException.ToClrDataAddress(_target);
            d.StackTrace = exceptionData.StackTrace.ToClrDataAddress(_target);
            d.WatsonBuckets = exceptionData.WatsonBuckets.ToClrDataAddress(_target);
            d.StackTraceString = exceptionData.StackTraceString.ToClrDataAddress(_target);
            d.RemoteStackTraceString = exceptionData.RemoteStackTraceString.ToClrDataAddress(_target);
            d.HResult = exceptionData.HResult;
            d.XCode = exceptionData.XCode;
        }
        catch (System.Exception ex)
        {
            return ex.HResult;
        }

        return HResults.S_OK;
    }

    int ISOSDacInterface2.IsRCWDCOMProxy(ClrDataAddress rcwAddress, DacNullableByRef<int> inDCOMProxy)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (inDCOMProxy.IsNullRef)
                throw new NullReferenceException(); // HResults.E_POINTER;

            inDCOMProxy.Value = (int)Interop.BOOL.FALSE;

            if (!_target.Contracts.FeatureFlags.IsEnabled(Contracts.RuntimeFeature.COMInterop))
            {
                hr = HResults.E_NOTIMPL;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl2 is not null)
        {
            int inDCOMProxyLocal = 0;
            int hrLocal = _legacyImpl2.IsRCWDCOMProxy(rcwAddress, new(ref inDCOMProxyLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(inDCOMProxy.Value == inDCOMProxyLocal);
            }
        }
#endif
        return hr;
    }
    #endregion ISOSDacInterface2

    #region ISOSDacInterface3
    int ISOSDacInterface3.GetGCInterestingInfoData(ClrDataAddress interestingInfoAddr, DacNullableByRef<DacpGCInterestingInfoData> data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;

        try
        {
            if (interestingInfoAddr == 0 || data.IsNullRef)
                throw new ArgumentException();

            IGC gc = _target.Contracts.GC;
            string[] gcIdentifiers = gc.GetGCIdentifiers();

            // doesn't make sense to call this on WKS mode
            if (!gcIdentifiers.Contains(GCIdentifiers.Server))
                throw Marshal.GetExceptionForHR(HResults.E_FAIL)!;

            // For server GC, use GetHeapData(TargetPointer heap)
            GCHeapData heapData = gc.GetHeapData(interestingInfoAddr.ToTargetPointer(_target));

            PopulateGCInterestingInfoData(heapData, ref data.Value);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl3 is not null)
        {
            DacpGCInterestingInfoData dataLocal = default;
            int hrLocal = _legacyImpl3.GetGCInterestingInfoData(interestingInfoAddr, new(ref dataLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                VerifyGCInterestingInfoData(ref data.Value, ref dataLocal);
            }
        }
#endif

        return hr;
    }

    int ISOSDacInterface3.GetGCInterestingInfoStaticData(DacNullableByRef<DacpGCInterestingInfoData> data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;

        try
        {
            if (data.IsNullRef)
                throw new ArgumentException();

            IGC gc = _target.Contracts.GC;
            string[] gcIdentifiers = gc.GetGCIdentifiers();

            // doesn't make sense to call this on SVR mode
            if (!gcIdentifiers.Contains(GCIdentifiers.Workstation))
                throw Marshal.GetExceptionForHR(HResults.E_FAIL)!;

            // For workstation GC, use GetHeapData()
            GCHeapData heapData = gc.GetHeapData();

            PopulateGCInterestingInfoData(heapData, ref data.Value);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl3 is not null)
        {
            DacpGCInterestingInfoData dataLocal = default;
            int hrLocal = _legacyImpl3.GetGCInterestingInfoStaticData(new(ref dataLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                VerifyGCInterestingInfoData(ref data.Value, ref dataLocal);
            }
        }
#endif

        return hr;
    }

    private static void PopulateGCInterestingInfoData(GCHeapData heapData, ref DacpGCInterestingInfoData data)
    {
        data = default;

        // The DacpGCInterestingInfoData struct hardcodes platform sized ints.
        // This is problematic for new cross-bit scenarios.
        // If the target platform is 64-bits but the cDAC/SOS is 32-bits, the values will be truncated.

        // Copy interesting data points
        for (int i = 0; i < Math.Min(GCConstants.DAC_NUM_GC_DATA_POINTS, heapData.InterestingData.Count); i++)
            data.interestingDataPoints[i] = (nuint)heapData.InterestingData[i].Value;

        // Copy compact reasons
        for (int i = 0; i < Math.Min(GCConstants.DAC_MAX_COMPACT_REASONS_COUNT, heapData.CompactReasons.Count); i++)
            data.compactReasons[i] = (nuint)heapData.CompactReasons[i].Value;

        // Copy expand mechanisms
        for (int i = 0; i < Math.Min(GCConstants.DAC_MAX_EXPAND_MECHANISMS_COUNT, heapData.ExpandMechanisms.Count); i++)
            data.expandMechanisms[i] = (nuint)heapData.ExpandMechanisms[i].Value;

        // Copy interesting mechanism bits
        for (int i = 0; i < Math.Min(GCConstants.DAC_MAX_GC_MECHANISM_BITS_COUNT, heapData.InterestingMechanismBits.Count); i++)
            data.bitMechanisms[i] = (nuint)heapData.InterestingMechanismBits[i].Value;
    }

#if DEBUG
    private static void VerifyGCInterestingInfoData(ref DacpGCInterestingInfoData cdacData, ref DacpGCInterestingInfoData legacyData)
    {
        // Compare interesting data points array
        for (int i = 0; i < GCConstants.DAC_NUM_GC_DATA_POINTS; i++)
        {
            Debug.Assert(cdacData.interestingDataPoints[i] == legacyData.interestingDataPoints[i],
                $"interestingDataPoints[{i}] - cDAC: {cdacData.interestingDataPoints[i]}, DAC: {legacyData.interestingDataPoints[i]}");
        }

        // Compare compact reasons array
        for (int i = 0; i < GCConstants.DAC_MAX_COMPACT_REASONS_COUNT; i++)
        {
            Debug.Assert(cdacData.compactReasons[i] == legacyData.compactReasons[i],
                $"compactReasons[{i}] - cDAC: {cdacData.compactReasons[i]}, DAC: {legacyData.compactReasons[i]}");
        }

        // Compare expand mechanisms array
        for (int i = 0; i < GCConstants.DAC_MAX_EXPAND_MECHANISMS_COUNT; i++)
        {
            Debug.Assert(cdacData.expandMechanisms[i] == legacyData.expandMechanisms[i],
                $"expandMechanisms[{i}] - cDAC: {cdacData.expandMechanisms[i]}, DAC: {legacyData.expandMechanisms[i]}");
        }

        // Compare bit mechanisms array
        for (int i = 0; i < GCConstants.DAC_MAX_GC_MECHANISM_BITS_COUNT; i++)
        {
            Debug.Assert(cdacData.bitMechanisms[i] == legacyData.bitMechanisms[i],
                $"bitMechanisms[{i}] - cDAC: {cdacData.bitMechanisms[i]}, DAC: {legacyData.bitMechanisms[i]}");
        }

        // Compare global mechanisms array
        for (int i = 0; i < GCConstants.DAC_MAX_GLOBAL_GC_MECHANISMS_COUNT; i++)
        {
            Debug.Assert(cdacData.globalMechanisms[i] == legacyData.globalMechanisms[i],
                $"globalMechanisms[{i}] - cDAC: {cdacData.globalMechanisms[i]}, DAC: {legacyData.globalMechanisms[i]}");
        }
    }
#endif

    int ISOSDacInterface3.GetGCGlobalMechanisms(DacNullableByRef<DacpGCInterestingInfoData.GlobalMechanismsArray> globalMechanisms)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (globalMechanisms.IsNullRef)
                throw new ArgumentException();

            IGC gc = _target.Contracts.GC;
            IReadOnlyList<TargetNUInt> globalMechanismsData = gc.GetGlobalMechanisms();

            // Clear the array
            globalMechanisms.Value = default;

            // Copy global mechanisms data
            for (int i = 0; i < Math.Min(GCConstants.DAC_MAX_GLOBAL_GC_MECHANISMS_COUNT, globalMechanismsData.Count); i++)
            {
                // This API hardcodes platform sized ints in the struct
                // This is problematic for new cross-bit scenarios.
                // If the target platform is 64-bits but the cDAC/SOS is 32-bits, the values will be truncated.
                globalMechanisms.Value[i] = (nuint)globalMechanismsData[i].Value;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl3 is not null)
        {
            DacpGCInterestingInfoData.GlobalMechanismsArray globalMechanismsLocal = default;
            int hrLocal = _legacyImpl3.GetGCGlobalMechanisms(new(ref globalMechanismsLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                for (int i = 0; i < GCConstants.DAC_MAX_GLOBAL_GC_MECHANISMS_COUNT; i++)
                {
                    Debug.Assert(globalMechanisms.Value[i] == globalMechanismsLocal[i],
                        $"globalMechanisms[{i}] - cDAC: {globalMechanisms.Value[i]}, DAC: {globalMechanismsLocal[i]}");
                }
            }
        }
#endif

        return hr;
    }
    #endregion ISOSDacInterface3

    #region ISOSDacInterface4
    int ISOSDacInterface4.GetClrNotification(ClrDataAddress[] arguments, int count, DacNullableByRef<int> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        _target.TryReadGlobal<uint>(Constants.Globals.MaxClrNotificationArgs, out uint? maxArgs);
        uint MaxClrNotificationArgs = maxArgs ?? 0;
        try
        {
            pNeeded.Value = (int)MaxClrNotificationArgs;
            TargetPointer basePtr = _target.ReadGlobalPointer(Constants.Globals.ClrNotificationArguments);
            if (_target.ReadNUInt(basePtr).Value == 0)
                throw Marshal.GetExceptionForHR(HResults.E_FAIL)!;

            for (int i = 0; i < count && i < MaxClrNotificationArgs; i++)
            {
                arguments[i] = _target.ReadNUInt(basePtr.Value + (ulong)(i * _target.PointerSize)).Value;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl4 is not null)
        {
            ClrDataAddress[] argumentsLocal = new ClrDataAddress[count];
            int neededLocal = 0;
            int hrLocal = _legacyImpl4.GetClrNotification(argumentsLocal, count, new(ref neededLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pNeeded.Value == neededLocal);
                for (int i = 0; i < count && i < MaxClrNotificationArgs; i++)
                {
                    Debug.Assert(arguments[i] == argumentsLocal[i]);
                }
            }
        }
#endif
        return hr;
    }
    #endregion ISOSDacInterface4

    #region ISOSDacInterface5
    int ISOSDacInterface5.GetTieredVersions(
        ClrDataAddress methodDesc,
        int rejitId,
        [In, MarshalUsing(CountElementName = nameof(cNativeCodeAddrs)), Out] DacpTieredVersionData[]? nativeCodeAddrs,
        int cNativeCodeAddrs,
        DacNullableByRef<int> pcNativeCodeAddrs)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (methodDesc == 0 || cNativeCodeAddrs == 0 || pcNativeCodeAddrs.IsNullRef || nativeCodeAddrs is null)
            {
                throw new ArgumentException();
            }

            pcNativeCodeAddrs.Value = 0;

            ILoader loader = _target.Contracts.Loader;
            ICodeVersions codeVersions = _target.Contracts.CodeVersions;
            IReJIT rejitContract = _target.Contracts.ReJIT;
            TargetPointer methodDescPtr = methodDesc.ToTargetPointer(_target);
            ILCodeVersionHandle ilCodeVersionHandle = codeVersions.GetILCodeVersions(methodDescPtr)
                .FirstOrDefault(ilcode => rejitContract.GetRejitId(ilcode).Value == (ulong)rejitId, ILCodeVersionHandle.Invalid);

            if (!ilCodeVersionHandle.IsValid)
                throw new ArgumentException();

            IRuntimeTypeSystem runtimeTypeSystemContract = _target.Contracts.RuntimeTypeSystem;
            MethodDescHandle methodDescHandle = runtimeTypeSystemContract.GetMethodDescHandle(methodDescPtr);
            TargetPointer modulePtr = runtimeTypeSystemContract.GetModule(runtimeTypeSystemContract.GetTypeHandle(runtimeTypeSystemContract.GetMethodTable(methodDescHandle)));
            Contracts.ModuleHandle moduleHandle = loader.GetModuleHandleFromModulePtr(modulePtr);

            TargetPointer r2rImageBase = TargetPointer.Null;
            TargetPointer r2rImageEnd = TargetPointer.Null;
            if (loader.IsReadyToRun(moduleHandle)
                && loader.TryGetLoadedImageContents(moduleHandle, out r2rImageBase, out uint r2rSize, out _))
            {
                r2rImageEnd = r2rImageBase + r2rSize;
            }

            bool isEligibleForTieredCompilation = runtimeTypeSystemContract.IsEligibleForTieredCompilation(methodDescHandle);

            int count = 0;
            foreach (NativeCodeVersionHandle nativeCodeVersionHandle in codeVersions.GetNativeCodeVersions(methodDescPtr, ilCodeVersionHandle))
            {
                TargetCodePointer nativeCode = _target.Contracts.ExecutionManager.GetDiagnosticCodeStartFromEntryPoint(codeVersions.GetNativeCode(nativeCodeVersionHandle));
                TargetPointer nativeCodeAddr = nativeCode.ToAddress(_target);
                nativeCodeAddrs[count].nativeCodeAddr = nativeCodeAddr.ToClrDataAddress(_target);
                nativeCodeAddrs[count].nativeCodeVersionNodePtr = nativeCodeVersionHandle.CodeVersionNodeAddress.ToClrDataAddress(_target);

                if (r2rImageBase <= nativeCodeAddr && nativeCodeAddr < r2rImageEnd)
                {
                    nativeCodeAddrs[count].optimizationTier = DacpTieredVersionData.OptimizationTier.ReadyToRun;
                }
                else if (isEligibleForTieredCompilation)
                {
                    switch (codeVersions.GetOptimizationTier(nativeCodeVersionHandle))
                    {
                        default:
                            nativeCodeAddrs[count].optimizationTier = DacpTieredVersionData.OptimizationTier.Unknown;
                            break;
                        case OptimizationTier.OptimizationTier0:
                            nativeCodeAddrs[count].optimizationTier = DacpTieredVersionData.OptimizationTier.QuickJitted;
                            break;
                        case OptimizationTier.OptimizationTier1:
                            nativeCodeAddrs[count].optimizationTier = DacpTieredVersionData.OptimizationTier.OptimizedTier1;
                            break;
                        case OptimizationTier.OptimizationTier1OSR:
                            nativeCodeAddrs[count].optimizationTier = DacpTieredVersionData.OptimizationTier.OptimizedTier1OSR;
                            break;
                        case OptimizationTier.OptimizationTierOptimized:
                            nativeCodeAddrs[count].optimizationTier = DacpTieredVersionData.OptimizationTier.Optimized;
                            break;
                        case OptimizationTier.OptimizationTier0Instrumented:
                            nativeCodeAddrs[count].optimizationTier = DacpTieredVersionData.OptimizationTier.QuickJittedInstrumented;
                            break;
                        case OptimizationTier.OptimizationTier1Instrumented:
                            nativeCodeAddrs[count].optimizationTier = DacpTieredVersionData.OptimizationTier.OptimizedTier1Instrumented;
                            break;
                    }
                }
                else
                {
                    nativeCodeAddrs[count].optimizationTier = DacpTieredVersionData.OptimizationTier.Unknown;
                }

                count++;

                if (count >= cNativeCodeAddrs)
                {
                    hr = HResults.S_FALSE;
                    break;
                }
            }

            pcNativeCodeAddrs.Value = count;
        }
        catch (NotImplementedException)
        {
            // ReJIT contract not available — feature not active in the target runtime
            return HResults.S_OK;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl5 is not null)
        {
            var legacyBuffer = new DacpTieredVersionData[cNativeCodeAddrs];
            int legacyCount = 0;
            int hrLocal = _legacyImpl5.GetTieredVersions(methodDesc, rejitId, legacyBuffer, cNativeCodeAddrs, new(ref legacyCount));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK || hr == HResults.S_FALSE)
            {
                Debug.Assert(pcNativeCodeAddrs.Value == legacyCount, $"cDAC count: {pcNativeCodeAddrs.Value}, DAC count: {legacyCount}");
                if (nativeCodeAddrs is not null)
                {
                    for (int i = 0; i < pcNativeCodeAddrs.Value; i++)
                    {
                        Debug.Assert(nativeCodeAddrs[i].nativeCodeAddr == legacyBuffer[i].nativeCodeAddr,
                            $"[{i}] cDAC nativeCodeAddr: 0x{(ulong)nativeCodeAddrs[i].nativeCodeAddr:x}, DAC: 0x{(ulong)legacyBuffer[i].nativeCodeAddr:x}");
                        Debug.Assert(nativeCodeAddrs[i].nativeCodeVersionNodePtr == legacyBuffer[i].nativeCodeVersionNodePtr,
                            $"[{i}] cDAC nodePtr: 0x{(ulong)nativeCodeAddrs[i].nativeCodeVersionNodePtr:x}, DAC: 0x{(ulong)legacyBuffer[i].nativeCodeVersionNodePtr:x}");
                        Debug.Assert(nativeCodeAddrs[i].optimizationTier == legacyBuffer[i].optimizationTier,
                            $"[{i}] cDAC tier: {nativeCodeAddrs[i].optimizationTier}, DAC: {legacyBuffer[i].optimizationTier}");
                    }
                }
            }
        }
#endif // DEBUG
        return hr;
    }
    #endregion ISOSDacInterface5

    #region ISOSDacInterface6
    int ISOSDacInterface6.GetMethodTableCollectibleData(ClrDataAddress mt, DacNullableByRef<DacpMethodTableCollectibleData> data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (mt == 0 || data.IsNullRef)
                throw new ArgumentException();

            Contracts.IRuntimeTypeSystem rtsContract = _target.Contracts.RuntimeTypeSystem;
            ILoader loaderContract = _target.Contracts.Loader;
            ITypeHandle typeHandle = GetValidatedTypeHandle(rtsContract, mt.ToTargetPointer(_target));

            bool isCollectible = rtsContract.IsCollectible(typeHandle);
            if (isCollectible)
            {
                TargetPointer modulePtr = rtsContract.GetLoaderModule(typeHandle);
                Contracts.ModuleHandle moduleHandle = loaderContract.GetModuleHandleFromModulePtr(modulePtr);
                TargetPointer loaderAllocator = loaderContract.GetLoaderAllocator(moduleHandle);
                TargetPointer loaderAllocatorHandle = loaderContract.GetObjectHandle(loaderAllocator);
                data.Value.LoaderAllocatorObjectHandle = loaderAllocatorHandle.ToClrDataAddress(_target);
            }
            data.Value.bCollectible = isCollectible ? 1 : 0;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl6 is not null)
        {
            DacpMethodTableCollectibleData dataLocal = default;
            int hrLocal = _legacyImpl6.GetMethodTableCollectibleData(mt, new(ref dataLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert((data.Value.bCollectible == 0) == (dataLocal.bCollectible == 0), $"cDAC: {data.Value.bCollectible}, DAC: {dataLocal.bCollectible}");
                Debug.Assert(data.Value.LoaderAllocatorObjectHandle == dataLocal.LoaderAllocatorObjectHandle, $"cDAC: {data.Value.LoaderAllocatorObjectHandle:x}, DAC: {dataLocal.LoaderAllocatorObjectHandle:x}");
            }
        }
#endif
        return hr;
    }
    #endregion ISOSDacInterface6

    #region ISOSDacInterface7
    int ISOSDacInterface7.GetPendingReJITID(ClrDataAddress methodDesc, DacNullableByRef<int> pRejitId)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (methodDesc == 0 || pRejitId.IsNullRef)
                throw new ArgumentException();
            Contracts.IReJIT rejitContract = _target.Contracts.ReJIT;
            Contracts.ICodeVersions codeVersionsContract = _target.Contracts.CodeVersions;
            TargetPointer methodDescPtr = methodDesc.ToTargetPointer(_target);
            Contracts.ILCodeVersionHandle activeILCodeVersion = codeVersionsContract.GetActiveILCodeVersion(methodDescPtr);

            if (!activeILCodeVersion.IsValid || codeVersionsContract.GetSource(activeILCodeVersion) != CodeVersionSource.ReJIT)
            {
                throw new ArgumentException();
            }
            else if (rejitContract.GetRejitState(activeILCodeVersion) == Contracts.RejitState.Requested)
            {
                pRejitId.Value = (int)rejitContract.GetRejitId(activeILCodeVersion).Value;
            }
            else
            {
                hr = HResults.S_FALSE;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl7 is not null)
        {
            int rejitIdLocal = 0;
            int hrLocal = _legacyImpl7.GetPendingReJITID(methodDesc, new(ref rejitIdLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pRejitId.Value == rejitIdLocal);
            }
        }

#endif
        return hr;
    }
    int ISOSDacInterface7.GetReJITInformation(ClrDataAddress methodDesc, int rejitId, DacNullableByRef<DacpReJitData2> pRejitData)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (methodDesc == 0 || pRejitData.IsNullRef || rejitId < 0)
                throw new ArgumentException();
            ICodeVersions cv = _target.Contracts.CodeVersions;
            IReJIT rejitContract = _target.Contracts.ReJIT;
            TargetPointer methodDescPtr = methodDesc.ToTargetPointer(_target);
            ILCodeVersionHandle ilCodeVersion = cv.GetILCodeVersions(methodDescPtr)
                .FirstOrDefault(ilcode => rejitContract.GetRejitId(ilcode).Value == (ulong)rejitId,
                    ILCodeVersionHandle.Invalid);

            if (!ilCodeVersion.IsValid || cv.GetSource(ilCodeVersion) != CodeVersionSource.ReJIT)
                throw new ArgumentException();
            else
            {
                ref DacpReJitData2 rejitData = ref pRejitData.Value;
                rejitData.rejitID = (uint)rejitId;
                switch (rejitContract.GetRejitState(ilCodeVersion))
                {
                    case RejitState.Requested:
                        rejitData.flags = DacpReJitData2.Flags.kRequested;
                        break;
                    case RejitState.Active:
                        rejitData.flags = DacpReJitData2.Flags.kActive;
                        break;
                    case RejitState.Unknown:
                        rejitData.flags = DacpReJitData2.Flags.kUnknown;
                        break;
                    default:
                        Debug.Fail("Unknown SharedRejitInfo state.  cDAC should be updated to understand this new state.");
                        rejitData.flags = DacpReJitData2.Flags.kUnknown;
                        break;
                }
                rejitData.il = cv.GetIL(ilCodeVersion).ToClrDataAddress(_target);
                if (ilCodeVersion.IsExplicit)
                    rejitData.ilCodeVersionNodePtr = ilCodeVersion.ILCodeVersionNode.ToClrDataAddress(_target);
                else
                    rejitData.ilCodeVersionNodePtr = 0;
            }
        }
        catch (System.Exception ex)
        {
            return ex.HResult;
        }
#if DEBUG
        if (_legacyImpl7 is not null)
        {
            DacpReJitData2 rejitDataLocal = default;
            int hrLocal = _legacyImpl7.GetReJITInformation(methodDesc, rejitId, new(ref rejitDataLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pRejitData.Value.rejitID == rejitDataLocal.rejitID);
                Debug.Assert(pRejitData.Value.il == rejitDataLocal.il);
                Debug.Assert(pRejitData.Value.flags == rejitDataLocal.flags);
                Debug.Assert(pRejitData.Value.ilCodeVersionNodePtr == rejitDataLocal.ilCodeVersionNodePtr);
            }
        }
#endif
        return hr;
    }
    int ISOSDacInterface7.GetProfilerModifiedILInformation(ClrDataAddress methodDesc, DacNullableByRef<DacpProfilerILData> pILData)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (methodDesc == 0 || pILData.IsNullRef)
                throw new ArgumentException();
            ref DacpProfilerILData ilData = ref pILData.Value;
            ilData.type = DacpProfilerILData.ModificationType.Unmodified;
            ilData.rejitID = 0;
            ilData.il = 0;

            Contracts.IReJIT rejit = _target.Contracts.ReJIT;
            Contracts.ICodeVersions cv = _target.Contracts.CodeVersions;
            Contracts.ILoader loader = _target.Contracts.Loader;
            Contracts.IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
            TargetPointer methodDescPtr = methodDesc.ToTargetPointer(_target);
            // getting the module handle and the token from the method desc
            MethodDescHandle mdh = rts.GetMethodDescHandle(methodDescPtr);
            TargetPointer mt = rts.GetMethodTable(mdh);
            ITypeHandle typeHandle = rts.GetTypeHandle(mt);
            TargetPointer modulePtr = rts.GetModule(typeHandle);
            uint token = rts.GetMethodToken(mdh);
            Contracts.ModuleHandle moduleHandle = loader.GetModuleHandleFromModulePtr(modulePtr);

            Contracts.ILCodeVersionHandle activeILCodeVersion = cv.GetActiveILCodeVersion(methodDescPtr);

            // rejit in progress or rejit applied?
            if ((rejit.GetRejitState(activeILCodeVersion) != RejitState.Active || !cv.HasDefaultIL(activeILCodeVersion)) && cv.GetSource(activeILCodeVersion) == CodeVersionSource.ReJIT)
            {
                ilData.type = DacpProfilerILData.ModificationType.ReJITModified;
                ilData.rejitID = (uint)rejit.GetRejitId(activeILCodeVersion).Value;
            }

            TargetPointer il = loader.GetDynamicIL(moduleHandle, token);
            if (il != 0)
            {
                ilData.type = DacpProfilerILData.ModificationType.ILModified;
                ilData.il = il.ToClrDataAddress(_target);
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl7 is not null)
        {
            DacpProfilerILData ilDataLocal = default;
            int hrLocal = _legacyImpl7.GetProfilerModifiedILInformation(methodDesc, new(ref ilDataLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pILData.Value.type == ilDataLocal.type, $"cDAC: {pILData.Value.type}, DAC: {ilDataLocal.type}");
                Debug.Assert(pILData.Value.rejitID == ilDataLocal.rejitID, $"cDAC: {pILData.Value.rejitID}, DAC: {ilDataLocal.rejitID}");
                Debug.Assert(pILData.Value.il == ilDataLocal.il, $"cDAC: {pILData.Value.il:x}, DAC: {ilDataLocal.il:x}");
            }
        }
#endif
        return hr;
    }
    int ISOSDacInterface7.GetMethodsWithProfilerModifiedIL(ClrDataAddress mod, Span<ClrDataAddress> methodDescs, int cMethodDescs, DacNullableByRef<int> pcMethodDescs)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (mod == 0 || methodDescs.IsNull() || cMethodDescs == 0 || pcMethodDescs.IsNullRef)
                throw new ArgumentException();
            pcMethodDescs.Value = 0;
            Contracts.ILoader loader = _target.Contracts.Loader;
            Contracts.IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
            Contracts.IReJIT rejit = _target.Contracts.ReJIT;
            Contracts.ICodeVersions cv = _target.Contracts.CodeVersions;

            TargetPointer modulePtr = mod.ToTargetPointer(_target);
            Contracts.ModuleHandle moduleHandle = loader.GetModuleHandleFromModulePtr(modulePtr);
            // iterate through typedef to method table map
            foreach ((TargetPointer ptr, _) in loader.EnumerateModuleLookupMap(moduleHandle, ModuleLookupMapKind.TypeDefToMethodTable))
            {
                if (pcMethodDescs.Value >= cMethodDescs)
                    break;
                ITypeHandle typeHandle = rts.GetTypeHandle(ptr);
                foreach (TargetPointer md in rts.GetIntroducedMethodDescs(typeHandle))
                {
                    MethodDescHandle mdh = rts.GetMethodDescHandle(md);
                    uint token = rts.GetMethodToken(mdh);
                    Contracts.ILCodeVersionHandle activeILCodeVersion = cv.GetActiveILCodeVersion(md);
                    // first condition: is method in process of being rejitted?
                    // second condition: has rejit been applied or null default IL been otherwise used for profiler modification (see src/coreclr/vm/codeversion.cpp comment)?
                    // third condition: has profiler modified IL through ICorProfilerInfo::SetILFunctionBody?
                    // final condition: EnC versions share the code-versioning infrastructure but must be excluded here.
                    if ((rejit.GetRejitState(activeILCodeVersion) != RejitState.Active ||
                        !cv.HasDefaultIL(activeILCodeVersion) ||
                        loader.GetDynamicIL(moduleHandle, token) != 0) &&
                        cv.GetSource(activeILCodeVersion) == CodeVersionSource.ReJIT)
                    {
                        methodDescs[pcMethodDescs.Value] = md.ToClrDataAddress(_target);
                        pcMethodDescs.Value++;
                    }
                    if (pcMethodDescs.Value >= cMethodDescs)
                        break;
                }
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl7 is not null)
        {
            ClrDataAddress[] methodDescsLocal = new ClrDataAddress[cMethodDescs];
            int pcMethodDescsLocal = 0;
            int hrLocal = _legacyImpl7.GetMethodsWithProfilerModifiedIL(mod, methodDescsLocal, cMethodDescs, new(ref pcMethodDescsLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pcMethodDescs.Value == pcMethodDescsLocal, $"cDAC: {pcMethodDescs.Value}, DAC: {pcMethodDescsLocal}");
                for (int i = 0; i < pcMethodDescs.Value; i++)
                {
                    Debug.Assert(methodDescs[i] == methodDescsLocal[i], $"cDAC: {methodDescs[i]:x}, DAC: {methodDescsLocal[i]:x}");
                }
            }
        }
#endif
        return hr;
    }
    #endregion ISOSDacInterface7

    #region ISOSDacInterface8
    int ISOSDacInterface8.GetNumberGenerations(DacNullableByRef<uint> pGenerations)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (pGenerations.IsNullRef)
                throw new ArgumentException();

            IGC gc = _target.Contracts.GC;
            string[] gcIdentifiers = gc.GetGCIdentifiers();
            GCHeapData heapData = gcIdentifiers.Contains(GCIdentifiers.Server)
                ? gc.GetHeapData(gc.GetGCHeaps().First())
                : gc.GetHeapData();
            pGenerations.Value = (uint)heapData.GenerationTable.Count;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl8 is not null)
        {
            uint pGenerationsLocal = 0;
            int hrLocal = _legacyImpl8.GetNumberGenerations(new(ref pGenerationsLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(pGenerations.Value == pGenerationsLocal);
            }
        }
#endif
        return hr;
    }

    int ISOSDacInterface8.GetGenerationTable(uint cGenerations, Span<DacpGenerationData> pGenerationData, DacNullableByRef<uint> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (cGenerations > 0 && pGenerationData.IsNull())
                throw new ArgumentException();

            IGC gc = _target.Contracts.GC;
            string[] gcIdentifiers = gc.GetGCIdentifiers();
            if (gcIdentifiers.Contains(GCIdentifiers.Server))
                throw Marshal.GetExceptionForHR(HResults.E_FAIL)!;

            GCHeapData heapData = gc.GetHeapData();
            uint totalGenerationCount = (uint)heapData.GenerationTable.Count;

            pNeeded.TrySet(totalGenerationCount);

            if (cGenerations < totalGenerationCount)
            {
                hr = HResults.S_FALSE;
            }
            else
            {
                for (int i = 0; i < (int)totalGenerationCount; i++)
                {
                    GCGenerationData gen = heapData.GenerationTable[i];
                    pGenerationData[i].start_segment = gen.StartSegment.ToClrDataAddress(_target);
                    pGenerationData[i].allocation_start = gen.AllocationStart.ToClrDataAddress(_target);
                    pGenerationData[i].allocContextPtr = gen.AllocationContextPointer.ToClrDataAddress(_target);
                    pGenerationData[i].allocContextLimit = gen.AllocationContextLimit.ToClrDataAddress(_target);
                }
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl8 is not null)
        {
            uint pNeededLocal = 0;
            DacpGenerationData[]? genDataLocal = cGenerations > 0 ? new DacpGenerationData[cGenerations] : null;
            int hrLocal = _legacyImpl8.GetGenerationTable(cGenerations, genDataLocal, new(ref pNeededLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (!pNeeded.IsNullRef)
            {
                Debug.Assert(pNeeded.Value == pNeededLocal);
            }
            if (hr == HResults.S_OK && !pGenerationData.IsNull())
            {
                for (int i = 0; i < (int)pNeededLocal; i++)
                {
                    Debug.Assert(genDataLocal![i].start_segment == pGenerationData[i].start_segment);
                    Debug.Assert(genDataLocal[i].allocation_start == pGenerationData[i].allocation_start);
                    Debug.Assert(genDataLocal[i].allocContextPtr == pGenerationData[i].allocContextPtr);
                    Debug.Assert(genDataLocal[i].allocContextLimit == pGenerationData[i].allocContextLimit);
                }
            }
        }
#endif
        return hr;
    }

    int ISOSDacInterface8.GetFinalizationFillPointers(uint cFillPointers, Span<ClrDataAddress> pFinalizationFillPointers, DacNullableByRef<uint> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (cFillPointers > 0 && pFinalizationFillPointers.IsNull())
                throw new ArgumentException();

            IGC gc = _target.Contracts.GC;
            string[] gcIdentifiers = gc.GetGCIdentifiers();
            if (gcIdentifiers.Contains(GCIdentifiers.Server))
                throw Marshal.GetExceptionForHR(HResults.E_FAIL)!;

            GCHeapData heapData = gc.GetHeapData();
            uint numFillPointers = (uint)heapData.FillPointers.Count;

            pNeeded.TrySet(numFillPointers);

            if (cFillPointers < numFillPointers)
            {
                hr = HResults.S_FALSE;
            }
            else
            {
                for (int i = 0; i < (int)numFillPointers; i++)
                {
                    pFinalizationFillPointers[i] = heapData.FillPointers[i].ToClrDataAddress(_target);
                }
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl8 is not null)
        {
            uint pNeededLocal = 0;
            ClrDataAddress[]? fillPointersLocal = cFillPointers > 0 ? new ClrDataAddress[cFillPointers] : null;
            int hrLocal = _legacyImpl8.GetFinalizationFillPointers(cFillPointers, fillPointersLocal, new(ref pNeededLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (!pNeeded.IsNullRef)
            {
                Debug.Assert(pNeeded.Value == pNeededLocal);
            }
            if (hr == HResults.S_OK && !pFinalizationFillPointers.IsNull())
            {
                for (int i = 0; i < (int)pNeededLocal; i++)
                {
                    Debug.Assert(fillPointersLocal![i] == pFinalizationFillPointers[i]);
                }
            }
        }
#endif
        return hr;
    }

    int ISOSDacInterface8.GetGenerationTableSvr(ClrDataAddress heapAddr, uint cGenerations, Span<DacpGenerationData> pGenerationData, DacNullableByRef<uint> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (heapAddr == 0 || (cGenerations > 0 && pGenerationData.IsNull()))
                throw new ArgumentException();

            IGC gc = _target.Contracts.GC;
            string[] gcIdentifiers = gc.GetGCIdentifiers();
            if (!gcIdentifiers.Contains(GCIdentifiers.Server))
                throw Marshal.GetExceptionForHR(HResults.E_FAIL)!;

            GCHeapData heapData = gc.GetHeapData(heapAddr.ToTargetPointer(_target));
            uint totalGenerationCount = (uint)heapData.GenerationTable.Count;

            pNeeded.TrySet(totalGenerationCount);

            if (cGenerations < totalGenerationCount)
            {
                hr = HResults.S_FALSE;
            }
            else
            {
                for (int i = 0; i < (int)totalGenerationCount; i++)
                {
                    GCGenerationData gen = heapData.GenerationTable[i];
                    pGenerationData[i].start_segment = gen.StartSegment.ToClrDataAddress(_target);
                    pGenerationData[i].allocation_start = gen.AllocationStart.ToClrDataAddress(_target);
                    pGenerationData[i].allocContextPtr = gen.AllocationContextPointer.ToClrDataAddress(_target);
                    pGenerationData[i].allocContextLimit = gen.AllocationContextLimit.ToClrDataAddress(_target);
                }
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl8 is not null)
        {
            uint pNeededLocal = 0;
            DacpGenerationData[]? genDataLocal = cGenerations > 0 ? new DacpGenerationData[cGenerations] : null;
            int hrLocal = _legacyImpl8.GetGenerationTableSvr(heapAddr, cGenerations, genDataLocal, new(ref pNeededLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (!pNeeded.IsNullRef)
            {
                Debug.Assert(pNeeded.Value == pNeededLocal);
            }
            if (hr == HResults.S_OK && !pGenerationData.IsNull())
            {
                for (int i = 0; i < (int)pNeededLocal; i++)
                {
                    Debug.Assert(genDataLocal![i].start_segment == pGenerationData[i].start_segment);
                    Debug.Assert(genDataLocal[i].allocation_start == pGenerationData[i].allocation_start);
                    Debug.Assert(genDataLocal[i].allocContextPtr == pGenerationData[i].allocContextPtr);
                    Debug.Assert(genDataLocal[i].allocContextLimit == pGenerationData[i].allocContextLimit);
                }
            }
        }
#endif
        return hr;
    }

    int ISOSDacInterface8.GetFinalizationFillPointersSvr(ClrDataAddress heapAddr, uint cFillPointers, Span<ClrDataAddress> pFinalizationFillPointers, DacNullableByRef<uint> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (heapAddr == 0 || (cFillPointers > 0 && pFinalizationFillPointers.IsNull()))
                throw new ArgumentException();

            IGC gc = _target.Contracts.GC;
            string[] gcIdentifiers = gc.GetGCIdentifiers();
            if (!gcIdentifiers.Contains(GCIdentifiers.Server))
                throw Marshal.GetExceptionForHR(HResults.E_FAIL)!;

            GCHeapData heapData = gc.GetHeapData(heapAddr.ToTargetPointer(_target));
            uint numFillPointers = (uint)heapData.FillPointers.Count;

            pNeeded.TrySet(numFillPointers);

            if (cFillPointers < numFillPointers)
            {
                hr = HResults.S_FALSE;
            }
            else
            {
                for (int i = 0; i < (int)numFillPointers; i++)
                {
                    pFinalizationFillPointers[i] = heapData.FillPointers[i].ToClrDataAddress(_target);
                }
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl8 is not null)
        {
            uint pNeededLocal = 0;
            ClrDataAddress[]? fillPointersLocal = cFillPointers > 0 ? new ClrDataAddress[cFillPointers] : null;
            int hrLocal = _legacyImpl8.GetFinalizationFillPointersSvr(heapAddr, cFillPointers, fillPointersLocal, new(ref pNeededLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (!pNeeded.IsNullRef)
            {
                Debug.Assert(pNeeded.Value == pNeededLocal);
            }
            if (hr == HResults.S_OK && !pFinalizationFillPointers.IsNull())
            {
                int fillPointersToCompare = (int)Math.Min(cFillPointers, pNeededLocal);
                for (int i = 0; i < fillPointersToCompare; i++)
                {
                    Debug.Assert(fillPointersLocal![i] == pFinalizationFillPointers[i]);
                }
            }
        }
#endif
        return hr;
    }

    int ISOSDacInterface8.GetAssemblyLoadContext(ClrDataAddress methodTable, DacNullableByRef<ClrDataAddress> assemblyLoadContext)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (methodTable == 0 || assemblyLoadContext.IsNullRef)
                throw new ArgumentException();

            Contracts.IRuntimeTypeSystem rtsContract = _target.Contracts.RuntimeTypeSystem;
            Contracts.ILoader loaderContract = _target.Contracts.Loader;
            ITypeHandle methodTableHandle = rtsContract.GetTypeHandle(methodTable.ToTargetPointer(_target));
            Contracts.ModuleHandle moduleHandle = loaderContract.GetModuleHandleFromModulePtr(rtsContract.GetModule(methodTableHandle));
            TargetPointer alc = loaderContract.GetAssemblyLoadContext(moduleHandle);
            assemblyLoadContext.Value = alc.ToClrDataAddress(_target);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl8 is not null)
        {
            ClrDataAddress assemblyLoadContextLocal = 0;
            int hrLocal = _legacyImpl8.GetAssemblyLoadContext(methodTable, new(ref assemblyLoadContextLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(assemblyLoadContext.Value == assemblyLoadContextLocal);
            }
        }
#endif
        return hr;
    }
    #endregion ISOSDacInterface8

    #region ISOSDacInterface9
    int ISOSDacInterface9.GetBreakingChangeVersion()
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int version = _target.ReadGlobal<byte>(Constants.Globals.SOSBreakingChangeVersion);

#if DEBUG
        if (_legacyImpl9 is not null)
        {
            Debug.Assert(version == _legacyImpl9.GetBreakingChangeVersion());
        }
#endif
        return version;
    }
    #endregion ISOSDacInterface9

    #region ISOSDacInterface10
    int ISOSDacInterface10.GetObjectComWrappersData(ClrDataAddress objAddr, DacNullableByRef<ClrDataAddress> rcw, uint count, [In, MarshalUsing(CountElementName = "count"), Out] ClrDataAddress[]? mowList, DacNullableByRef<uint> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_FALSE;
        try
        {
            if (objAddr == 0 || (count > 0 && mowList == null))
                throw new ArgumentException();

            pNeeded.TrySet(0);
            rcw.TrySet(0);

            Contracts.IComWrappers comWrappersContract = _target.Contracts.ComWrappers;
            TargetPointer objPtr = objAddr.ToTargetPointer(_target);

            TargetPointer rcwObj = comWrappersContract.GetComWrappersRCWForObject(objPtr);
            if (rcwObj != TargetPointer.Null)
            {
                rcw.TrySet(rcwObj.ToClrDataAddress(_target) | _rcwMask);
                hr = HResults.S_OK;
            }

            List<TargetPointer> mows = comWrappersContract.GetMOWs(objPtr, out bool hasMOWTable);
            if (hasMOWTable)
                hr = HResults.S_OK;
            if (mows.Count > 0)
            {
                pNeeded.TrySet((uint)mows.Count);

                if (count < (uint)mows.Count)
                    hr = HResults.S_FALSE;

                for (int i = 0; i < (int)count && i < mows.Count; i++)
                {
                    TargetPointer comIdentity = comWrappersContract.GetIdentityForMOW(mows[i]);
                    mowList![i] = comIdentity.ToClrDataAddress(_target);
                }
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl10 is not null)
        {
            ClrDataAddress rcwLocal = 0;
            uint neededLocal = 0;
            ClrDataAddress[]? mowListLocal =  count > 0 ? new ClrDataAddress[count] : null;
            int hrLocal = _legacyImpl10.GetObjectComWrappersData(objAddr, rcw.IsNullRef ? default : new(ref rcwLocal), count, mowListLocal, new(ref neededLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK || hr == HResults.S_FALSE)
            {
                if (!rcw.IsNullRef)
                    Debug.Assert(rcw.Value == rcwLocal);
                if (!pNeeded.IsNullRef)
                    Debug.Assert(pNeeded.Value == neededLocal);
                if (mowList != null)
                {
                    for (int i = 0; i < (int)neededLocal && i < count; i++)
                    {
                        Debug.Assert(mowList[i] == mowListLocal![i]);
                    }
                }
            }
        }
#endif
        return hr;
    }
    int ISOSDacInterface10.IsComWrappersCCW(ClrDataAddress ccw, DacNullableByRef<Interop.BOOL> isComWrappersCCW)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            Contracts.IComWrappers comWrappersContract = _target.Contracts.ComWrappers;
            if (ccw == 0)
                throw new ArgumentException();

            if (!isComWrappersCCW.IsNullRef)
            {
                TargetPointer ccwPtr = comWrappersContract.GetManagedObjectWrapperFromCCW(ccw.ToTargetPointer(_target));
                isComWrappersCCW.Value = (ccwPtr != TargetPointer.Null) ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
                hr = (ccwPtr != TargetPointer.Null) ? HResults.S_OK : HResults.S_FALSE;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl10 is not null)
        {
            Interop.BOOL isComWrappersCCWLocal = default;
            int hrLocal = _legacyImpl10.IsComWrappersCCW(ccw, new(ref isComWrappersCCWLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK || hr == HResults.S_FALSE)
            {
                Debug.Assert(isComWrappersCCW.Value == isComWrappersCCWLocal);
            }
        }
#endif
        return hr;
    }
    int ISOSDacInterface10.GetComWrappersCCWData(ClrDataAddress ccw, DacNullableByRef<ClrDataAddress> managedObject, DacNullableByRef<int> refCount)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (ccw == 0)
                throw new ArgumentException();
            TargetPointer ccwPtr = ccw.ToTargetPointer(_target);
            Contracts.IComWrappers comWrappersContract = _target.Contracts.ComWrappers;
            TargetPointer managedObjectPtr = comWrappersContract.GetManagedObjectWrapperFromCCW(ccwPtr);
            if (managedObjectPtr == TargetPointer.Null)
                throw new ArgumentException();

            if (!managedObject.IsNullRef)
            {
                managedObject.Value = 0;
                managedObject.Value = comWrappersContract.GetComWrappersObjectFromMOW(managedObjectPtr).ToClrDataAddress(_target);
            }

            if (!refCount.IsNullRef)
                refCount.Value = (int)comWrappersContract.GetMOWReferenceCount(managedObjectPtr);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl10 is not null)
        {
            ClrDataAddress managedObjectLocal = 0;
            int refCountLocal = 0;
            int hrLocal = _legacyImpl10.GetComWrappersCCWData(ccw, new(ref managedObjectLocal), new(ref refCountLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                if (!managedObject.IsNullRef)
                    Debug.Assert(managedObject.Value == managedObjectLocal);
                if (!refCount.IsNullRef)
                    Debug.Assert(refCount.Value == refCountLocal);
            }
        }
#endif
        return hr;
    }
    int ISOSDacInterface10.IsComWrappersRCW(ClrDataAddress rcw, DacNullableByRef<Interop.BOOL> isComWrappersRCW)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            Contracts.IComWrappers comWrappersContract = _target.Contracts.ComWrappers;
            if (rcw == 0)
                throw new ArgumentException();
            else if (!isComWrappersRCW.IsNullRef)
            {
                if ((rcw & _rcwMask) == 0)
                    isComWrappersRCW.Value = Interop.BOOL.FALSE;
                else
                {
                    TargetPointer rcwPtr = rcw.ToTargetPointer(_target) & ~_rcwMask;
                    isComWrappersRCW.Value = comWrappersContract.IsComWrappersRCW(rcwPtr) ? Interop.BOOL.TRUE : Interop.BOOL.FALSE;
                }
                hr = (isComWrappersRCW.Value != Interop.BOOL.FALSE) ? HResults.S_OK : HResults.S_FALSE;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl10 is not null)
        {
            Interop.BOOL isComWrappersRCWLocal = default;
            int hrLocal = _legacyImpl10.IsComWrappersRCW(rcw, new(ref isComWrappersRCWLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK || hr == HResults.S_FALSE)
            {
                Debug.Assert(isComWrappersRCW.Value == isComWrappersRCWLocal);
            }
        }
#endif
        return hr;
    }
    int ISOSDacInterface10.GetComWrappersRCWData(ClrDataAddress rcw, DacNullableByRef<ClrDataAddress> identity)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            Contracts.IComWrappers comWrappersContract = _target.Contracts.ComWrappers;
            if (rcw == 0 || identity.IsNullRef)
                throw new ArgumentException();
            else if ((rcw & _rcwMask) == 0)
                identity.Value = 0;
            else
            {
                TargetPointer identityPtr = comWrappersContract.GetComWrappersIdentity(rcw.ToTargetPointer(_target) & ~_rcwMask);
                identity.Value = identityPtr.ToClrDataAddress(_target);
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl10 is not null)
        {
            ClrDataAddress identityLocal = 0;
            int hrLocal = _legacyImpl10.GetComWrappersRCWData(rcw, new(ref identityLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(identity.Value == identityLocal);
            }
        }
#endif
        return hr;
    }
    #endregion ISOSDacInterface10

    #region ISOSDacInterface11
    int ISOSDacInterface11.IsTrackedType(ClrDataAddress objAddr, DacNullableByRef<Interop.BOOL> isTrackedType, DacNullableByRef<Interop.BOOL> hasTaggedMemory)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (objAddr == 0 || isTrackedType.IsNullRef || hasTaggedMemory.IsNullRef)
                throw new ArgumentException();

            isTrackedType.Value = Interop.BOOL.FALSE;
            hasTaggedMemory.Value = Interop.BOOL.FALSE;

            TargetPointer objPtr = objAddr.ToTargetPointer(_target);
            Contracts.IObject objectContract = _target.Contracts.Object;

            TargetPointer mt = objectContract.GetMethodTableAddress(objPtr);
            if (mt == TargetPointer.Null)
                throw new ArgumentException();

            Contracts.IRuntimeTypeSystem rtsContract = _target.Contracts.RuntimeTypeSystem;
            ITypeHandle mtHandle = GetValidatedTypeHandle(rtsContract, mt);
            if (rtsContract.IsTrackedReferenceWithFinalizer(mtHandle))
                isTrackedType.Value = Interop.BOOL.TRUE;

            hr = (isTrackedType.Value == Interop.BOOL.TRUE) ? HResults.S_OK : HResults.S_FALSE;

            if (_target.Contracts.TryGetContract<IObjectiveCMarshal>(out IObjectiveCMarshal? objcContract))
            {
                TargetPointer taggedMemoryPtr = objcContract.GetTaggedMemory(objPtr, out _);
                if (taggedMemoryPtr != TargetPointer.Null)
                    hasTaggedMemory.Value = Interop.BOOL.TRUE;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl11 is not null)
        {
            Interop.BOOL isTrackedTypeLocal = default;
            Interop.BOOL hasTaggedMemoryLocal = default;
            int hrLocal = _legacyImpl11.IsTrackedType(objAddr, new(ref isTrackedTypeLocal), new(ref hasTaggedMemoryLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK || hr == HResults.S_FALSE)
            {
                Debug.Assert(isTrackedType.Value == isTrackedTypeLocal);
                Debug.Assert(hasTaggedMemory.Value == hasTaggedMemoryLocal);
            }
        }
#endif
        return hr;
    }

    int ISOSDacInterface11.GetTaggedMemory(ClrDataAddress objAddr, DacNullableByRef<ClrDataAddress> taggedMemory, DacNullableByRef<nuint> taggedMemorySizeInBytes)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_FALSE;
        try
        {
            if (objAddr == 0 || taggedMemory.IsNullRef || taggedMemorySizeInBytes.IsNullRef)
                throw new ArgumentException();

            taggedMemory.Value = 0;
            taggedMemorySizeInBytes.Value = 0;

            TargetPointer objPtr = objAddr.ToTargetPointer(_target);
            if (_target.Contracts.TryGetContract<IObjectiveCMarshal>(out IObjectiveCMarshal? objcContract))
            {
                TargetPointer taggedMemoryPtr = objcContract.GetTaggedMemory(objPtr, out TargetNUInt taggedMemorySizeNUInt);
                if (taggedMemoryPtr != TargetPointer.Null)
                {
                    taggedMemory.Value = taggedMemoryPtr.ToClrDataAddress(_target);
                    taggedMemorySizeInBytes.Value = (nuint)taggedMemorySizeNUInt.Value;
                    hr = HResults.S_OK;
                }
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl11 is not null)
        {
            ClrDataAddress taggedMemoryLocal = 0;
            nuint taggedMemorySizeInBytesLocal = 0;
            int hrLocal = _legacyImpl11.GetTaggedMemory(objAddr, new(ref taggedMemoryLocal), new(ref taggedMemorySizeInBytesLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK || hr == HResults.S_FALSE)
            {
                Debug.Assert(taggedMemory.Value == taggedMemoryLocal);
                Debug.Assert(taggedMemorySizeInBytes.Value == taggedMemorySizeInBytesLocal);
            }
        }
#endif
        return hr;
    }
    #endregion ISOSDacInterface11

    #region ISOSDacInterface12
    int ISOSDacInterface12.GetGlobalAllocationContext(DacNullableByRef<ClrDataAddress> allocPtr, DacNullableByRef<ClrDataAddress> allocLimit)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (allocPtr.IsNullRef || allocLimit.IsNullRef)
                throw new ArgumentException();

            Contracts.IGC gcContract = _target.Contracts.GC;
            gcContract.GetGlobalAllocationContext(out TargetPointer pointer, out TargetPointer limit);
            allocPtr.Value = pointer.ToClrDataAddress(_target);
            allocLimit.Value = limit.ToClrDataAddress(_target);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl12 is not null)
        {
            ClrDataAddress allocPtrLocal = default;
            ClrDataAddress allocLimitLocal = default;
            int hrLocal = _legacyImpl12.GetGlobalAllocationContext(new(ref allocPtrLocal), new(ref allocLimitLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(allocPtr.Value == allocPtrLocal);
                Debug.Assert(allocLimit.Value == allocLimitLocal);
            }
        }
#endif
        return hr;
    }
    #endregion ISOSDacInterface12

    #region ISOSDacInterface13

    int ISOSDacInterface13.TraverseLoaderHeap(ClrDataAddress loaderHeapAddr, /*LoaderHeapKind*/ int kind, /*VISITHEAP*/ nint pCallback)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = TraverseLoaderHeapCore(loaderHeapAddr.ToTargetPointer(_target), (delegate* unmanaged<ulong, nuint, Interop.BOOL, void>)pCallback);
#if DEBUG
        if (_legacyImpl13 is not null)
        {
            int cdacCount = DebugTraverseLoaderHeapBlocks.Count;
            delegate* unmanaged<ulong, nuint, Interop.BOOL, void> debugCallbackPtr = &TraverseLoaderHeapDebugCallback;
            int hrLocal = _legacyImpl13.TraverseLoaderHeap(loaderHeapAddr, kind, (nint)debugCallbackPtr);
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK || hr == HResults.S_FALSE)
            {
                Debug.Assert(DebugTraverseLoaderHeapBlocks.Count == 0,
                    $"cDAC found {cdacCount} blocks, DAC matched {_debugTraverseLoaderDebugCount}, {DebugTraverseLoaderHeapBlocks.Count} unmatched");
                Debug.Assert(_debugTraverseLoaderDebugCount == (uint)cdacCount,
                    $"cDAC: {cdacCount} blocks, DAC: {_debugTraverseLoaderDebugCount} blocks");
            }
        }
#endif
        return hr;
    }
    int ISOSDacInterface13.GetDomainLoaderAllocator(ClrDataAddress domainAddress, DacNullableByRef<ClrDataAddress> pLoaderAllocator)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (pLoaderAllocator.IsNullRef)
                throw new ArgumentException();

            if (domainAddress == 0)
            {
                pLoaderAllocator.Value = 0;
                hr = HResults.S_FALSE;
            }
            else
            {
                // The one and only app domain uses the global loader allocator
                Contracts.ILoader contract = _target.Contracts.Loader;
                TargetPointer globalLoaderAllocator = contract.GetGlobalLoaderAllocator();
                pLoaderAllocator.Value = globalLoaderAllocator.ToClrDataAddress(_target);
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl13 is not null)
        {
            ClrDataAddress pLoaderAllocatorLocal = 0;
            int hrLocal = _legacyImpl13.GetDomainLoaderAllocator(domainAddress, new(ref pLoaderAllocatorLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK || hr == HResults.S_FALSE)
            {
                Debug.Assert(pLoaderAllocator.Value == pLoaderAllocatorLocal);
            }
        }
#endif
        return hr;
    }

    // Static ANSI string pointers for all known heap names, in the canonical order matching
    // LoaderAllocatorLoaderHeapNames in request.cpp. These are process-lifetime allocations,
    // equivalent to static const char* literals in C++.
    private static readonly (LoaderAllocatorHeapType HeapType, nint AnsiPtr)[] s_heapNameEntries = InitializeHeapNameEntries();
    private (LoaderAllocatorHeapType HeapType, nint AnsiPtr)[]? _filteredHeapNameEntries;

    private static (LoaderAllocatorHeapType heapType, nint AnsiPtr)[] InitializeHeapNameEntries()
    {
        // Order must match LoaderAllocatorLoaderHeapNames in src/coreclr/debug/daccess/request.cpp
        LoaderAllocatorHeapType[] heapTypes =
        [
            LoaderAllocatorHeapType.LowFrequencyHeap,
            LoaderAllocatorHeapType.HighFrequencyHeap,
            LoaderAllocatorHeapType.StaticsHeap,
            LoaderAllocatorHeapType.ExecutableHeap,
            LoaderAllocatorHeapType.FixupPrecodeHeap,
            LoaderAllocatorHeapType.NewStubPrecodeHeap,
            LoaderAllocatorHeapType.DynamicHelpersStubHeap,
            LoaderAllocatorHeapType.IndcellHeap,
            LoaderAllocatorHeapType.CacheEntryHeap
        ];
        var entries = new (LoaderAllocatorHeapType, nint)[heapTypes.Length];
        for (int i = 0; i < heapTypes.Length; i++)
            entries[i] = (heapTypes[i], Marshal.StringToHGlobalAnsi(heapTypes[i].ToString()));
        return entries;
    }

    // Returns the set of heap name entries for this target, filtered by which
    // data descriptor fields exist. This mirrors the DAC's compile-time
    // LoaderAllocatorLoaderHeapNames array and ensures a fixed count/ordering
    // regardless of per-loader-allocator runtime state (e.g. VCS manager being null).
    private (LoaderAllocatorHeapType HeapType, nint AnsiPtr)[] GetFilteredHeapNameEntries()
    {
        if (_filteredHeapNameEntries is not null)
            return _filteredHeapNameEntries;

        Target.TypeInfo laType = _target.GetTypeInfo(DataType.LoaderAllocator);
        Target.TypeInfo vcsType = _target.GetTypeInfo(DataType.VirtualCallStubManager);

        var entries = new List<(LoaderAllocatorHeapType HeapType, nint AnsiPtr)>();
        foreach (var entry in s_heapNameEntries)
        {
            bool include = entry.HeapType is LoaderAllocatorHeapType.IndcellHeap or LoaderAllocatorHeapType.CacheEntryHeap
                ? vcsType.Fields.ContainsKey(entry.HeapType.ToString())
                : laType.Fields.ContainsKey(entry.HeapType.ToString());
            if (include)
                entries.Add(entry);
        }

        _filteredHeapNameEntries = entries.ToArray();
        return _filteredHeapNameEntries;
    }

    int ISOSDacInterface13.GetLoaderAllocatorHeapNames(int count, Span<nint> ppNames, DacNullableByRef<int> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            var filteredEntries = GetFilteredHeapNameEntries();
            int loaderHeapCount = filteredEntries.Length;

            pNeeded.TrySet(loaderHeapCount);

            if (!ppNames.IsNull())
            {
                int fillCount = Math.Min(count, loaderHeapCount);
                for (int i = 0; i < fillCount; i++)
                    ppNames[i] = filteredEntries[i].AnsiPtr;
            }

            if (count < loaderHeapCount)
                hr = HResults.S_FALSE;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl13 is not null)
        {
            int pNeededLocal = 0;
            _legacyImpl13.GetLoaderAllocatorHeapNames(0, default, new(ref pNeededLocal));
            Debug.Assert(pNeeded.IsNullRef || pNeeded.Value == pNeededLocal, $"cDAC needed: {(!pNeeded.IsNullRef ? pNeeded.Value : -1)}, DAC needed: {pNeededLocal}");
            if (hr >= 0 && !ppNames.IsNull() && pNeededLocal > 0)
            {
                Span<nint> ppNamesLocal = stackalloc nint[pNeededLocal];
                _legacyImpl13.GetLoaderAllocatorHeapNames(pNeededLocal, ppNamesLocal, default);
                int compareCount = Math.Min(count, pNeededLocal);
                for (int i = 0; i < compareCount; i++)
                {
                    string cdacName = Marshal.PtrToStringAnsi(ppNames[i])!;
                    string dacName = Marshal.PtrToStringAnsi(ppNamesLocal[i])!;
                    Debug.Assert(cdacName == dacName, $"HeapName[{i}] - cDAC: {cdacName}, DAC: {dacName}");
                }
            }
        }
#endif
        return hr;
    }

    int ISOSDacInterface13.GetLoaderAllocatorHeaps(ClrDataAddress loaderAllocator, int count, Span<ClrDataAddress> pLoaderHeaps, Span<int> pKinds, DacNullableByRef<int> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (loaderAllocator == 0)
                throw new ArgumentException("loaderAllocator cannot be zero.", nameof(loaderAllocator));
            Contracts.ILoader contract = _target.Contracts.Loader;
            IReadOnlyDictionary<LoaderAllocatorHeapType, TargetPointer> heaps = contract.GetLoaderAllocatorHeaps(loaderAllocator.ToTargetPointer(_target));
            var filteredEntries = GetFilteredHeapNameEntries();
            int loaderHeapCount = filteredEntries.Length;

            pNeeded.TrySet(loaderHeapCount);

            if (!pLoaderHeaps.IsNull())
            {
                if (count < loaderHeapCount)
                {
                    throw new ArgumentException($"The count parameter ({count}) is less than the number of loader heaps ({loaderHeapCount}).", nameof(count));
                }
                for (int i = 0; i < loaderHeapCount; i++)
                {
                    pLoaderHeaps[i] = heaps.TryGetValue(filteredEntries[i].HeapType, out TargetPointer heapAddr)
                        ? heapAddr.ToClrDataAddress(_target)
                        : 0;
                    pKinds[i] = 0; // LoaderHeapKindNormal
                }
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl13 is not null)
        {
            int pNeededLocal = 0;
            int hrLocal = _legacyImpl13.GetLoaderAllocatorHeaps(loaderAllocator, 0, default, default, new(ref pNeededLocal));
            Debug.Assert(pNeeded.IsNullRef || pNeeded.Value == pNeededLocal, $"cDAC needed: {(!pNeeded.IsNullRef ? pNeeded.Value : -1)}, DAC needed: {pNeededLocal}");
            if (hr >= 0 && !pLoaderHeaps.IsNull() && pNeededLocal > 0)
            {
                Span<ClrDataAddress> pLoaderHeapsLocal = stackalloc ClrDataAddress[pNeededLocal];
                Span<int> pKindsLocal = stackalloc int[pNeededLocal];
                hrLocal = _legacyImpl13.GetLoaderAllocatorHeaps(loaderAllocator, pNeededLocal, pLoaderHeapsLocal, pKindsLocal, default);
                Debug.Assert(hrLocal == hr, $"cDAC: {hr:x}, DAC: {hrLocal:x}");
                if (hrLocal >= 0)
                {
                    for (int i = 0; i < pNeededLocal; i++)
                    {
                        Debug.Assert(pLoaderHeaps[i] == pLoaderHeapsLocal[i], $"Heap[{i}] - cDAC: {pLoaderHeaps[i]:x}, DAC: {pLoaderHeapsLocal[i]:x}");
                        Debug.Assert(pKinds[i] == pKindsLocal[i], $"Kind[{i}] - cDAC: {pKinds[i]}, DAC: {pKindsLocal[i]}");
                    }
                }
            }
        }
#endif
        return hr;
    }

    int ISOSDacInterface13.GetHandleTableMemoryRegions(DacComNullableByRef<ISOSMemoryEnum> ppEnum)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            IReadOnlyList<GCMemoryRegionData> regions = _target.Contracts.GC.GetHandleTableMemoryRegions();
            ISOSMemoryEnum? legacyMemoryEnum = null;
#if DEBUG
            if (_legacyImpl13 is not null)
            {
                DacComNullableByRef<ISOSMemoryEnum> legacyOut = new(isNullRef: false);
                int hrLocal = _legacyImpl13.GetHandleTableMemoryRegions(legacyOut);
                Debug.ValidateHResult(hr, hrLocal);
                legacyMemoryEnum = legacyOut.Interface;
            }
#endif
            ppEnum.Interface = new SOSMemoryEnum(_target, regions, legacyMemoryEnum, _apiLock);
        }
        catch (System.Exception e)
        {
            hr = e.HResult;
        }

        return hr;
    }
    int ISOSDacInterface13.GetGCBookkeepingMemoryRegions(DacComNullableByRef<ISOSMemoryEnum> ppEnum)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            IReadOnlyList<GCMemoryRegionData> regions = _target.Contracts.GC.GetGCBookkeepingMemoryRegions();
            ISOSMemoryEnum? legacyMemoryEnum = null;
#if DEBUG
            if (_legacyImpl13 is not null)
            {
                DacComNullableByRef<ISOSMemoryEnum> legacyOut = new(isNullRef: false);
                int hrLocal = _legacyImpl13.GetGCBookkeepingMemoryRegions(legacyOut);
                Debug.ValidateHResult(hr, hrLocal);
                legacyMemoryEnum = legacyOut.Interface;
            }
#endif
            ppEnum.Interface = new SOSMemoryEnum(_target, regions, legacyMemoryEnum, _apiLock);
        }
        catch (System.Exception e)
        {
            hr = e.HResult;
        }

        return hr;
    }
    int ISOSDacInterface13.GetGCFreeRegions(DacComNullableByRef<ISOSMemoryEnum> ppEnum)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            IReadOnlyList<GCMemoryRegionData> regions = _target.Contracts.GC.GetGCFreeRegions();
            ISOSMemoryEnum? legacyMemoryEnum = null;
#if DEBUG
            if (_legacyImpl13 is not null)
            {
                DacComNullableByRef<ISOSMemoryEnum> legacyOut = new(isNullRef: false);
                int hrLocal = _legacyImpl13.GetGCFreeRegions(legacyOut);
                Debug.ValidateHResult(hr, hrLocal);
                legacyMemoryEnum = legacyOut.Interface;
            }
#endif
            ppEnum.Interface = new SOSMemoryEnum(_target, regions, legacyMemoryEnum, _apiLock);
        }
        catch (System.Exception e)
        {
            hr = e.HResult;
        }

        return hr;
    }
    int ISOSDacInterface13.LockedFlush()
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        _target.Flush(FlushScope.All);

        if (_legacyImpl13 is not null)
        {
            int hrLocal = _legacyImpl13.LockedFlush();
            Debug.ValidateHResult(HResults.S_OK, hrLocal);
        }

        return HResults.S_OK;
    }
    #endregion ISOSDacInterface13

    #region ISOSDacInterface14
    int ISOSDacInterface14.GetStaticBaseAddress(ClrDataAddress methodTable, DacNullableByRef<ClrDataAddress> nonGCStaticsAddress, DacNullableByRef<ClrDataAddress> GCStaticsAddress)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (nonGCStaticsAddress.IsNullRef && GCStaticsAddress.IsNullRef)
                throw new NullReferenceException();
            if (methodTable == 0)
                throw new ArgumentException();

            Contracts.IRuntimeTypeSystem rtsContract = _target.Contracts.RuntimeTypeSystem;
            ITypeHandle typeHandle = GetValidatedTypeHandle(rtsContract, methodTable.ToTargetPointer(_target));
            if (!GCStaticsAddress.IsNullRef)
                GCStaticsAddress.Value = rtsContract.GetGCStaticsBasePointer(typeHandle).ToClrDataAddress(_target);
            if (!nonGCStaticsAddress.IsNullRef)
                nonGCStaticsAddress.Value = rtsContract.GetNonGCStaticsBasePointer(typeHandle).ToClrDataAddress(_target);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl14 is not null)
        {
            ClrDataAddress nonGCStaticsAddressLocal = 0;
            ClrDataAddress GCStaticsAddressLocal = 0;
            int hrLocal = _legacyImpl14.GetStaticBaseAddress(methodTable, new(ref nonGCStaticsAddressLocal), new(ref GCStaticsAddressLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                if (!GCStaticsAddress.IsNullRef)
                    Debug.Assert(GCStaticsAddress.Value == GCStaticsAddressLocal);
                if (!nonGCStaticsAddress.IsNullRef)
                    Debug.Assert(nonGCStaticsAddress.Value == nonGCStaticsAddressLocal);
            }
        }
#endif
        return hr;
    }
    int ISOSDacInterface14.GetThreadStaticBaseAddress(ClrDataAddress methodTable, ClrDataAddress thread, DacNullableByRef<ClrDataAddress> nonGCStaticsAddress, DacNullableByRef<ClrDataAddress> GCStaticsAddress)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (nonGCStaticsAddress.IsNullRef && GCStaticsAddress.IsNullRef)
                throw new NullReferenceException();
            if (methodTable == 0 || thread == 0)
                throw new ArgumentException();

            Contracts.IRuntimeTypeSystem rtsContract = _target.Contracts.RuntimeTypeSystem;
            TargetPointer methodTablePtr = methodTable.ToTargetPointer(_target);
            TargetPointer threadPtr = thread.ToTargetPointer(_target);
            ITypeHandle typeHandle = GetValidatedTypeHandle(rtsContract, methodTablePtr);
            ushort numThreadStaticFields = rtsContract.GetNumThreadStaticFields(typeHandle);
            if (numThreadStaticFields == 0)
            {
                GCStaticsAddress.TrySet(0);
                nonGCStaticsAddress.TrySet(0);
            }
            else
            {
                if (!GCStaticsAddress.IsNullRef)
                    GCStaticsAddress.Value = rtsContract.GetGCThreadStaticsBasePointer(typeHandle, threadPtr).ToClrDataAddress(_target);
                if (!nonGCStaticsAddress.IsNullRef)
                    nonGCStaticsAddress.Value = rtsContract.GetNonGCThreadStaticsBasePointer(typeHandle, threadPtr).ToClrDataAddress(_target);
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl14 is not null)
        {
            ClrDataAddress nonGCStaticsAddressLocal = default;
            ClrDataAddress GCStaticsAddressLocal = default;
            int hrLocal = _legacyImpl14.GetThreadStaticBaseAddress(methodTable, thread, nonGCStaticsAddress.IsNullRef ? default : new(ref nonGCStaticsAddressLocal), GCStaticsAddress.IsNullRef ? default : new(ref GCStaticsAddressLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                if (!nonGCStaticsAddress.IsNullRef)
                    Debug.Assert(nonGCStaticsAddress.Value == nonGCStaticsAddressLocal);
                if (!GCStaticsAddress.IsNullRef)
                    Debug.Assert(GCStaticsAddress.Value == GCStaticsAddressLocal);
            }
        }
#endif
        return hr;
    }

    int ISOSDacInterface14.GetMethodTableInitializationFlags(ClrDataAddress methodTable, DacNullableByRef<MethodTableInitializationFlags> initializationStatus)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (methodTable == 0)
                throw new ArgumentException();
            if (initializationStatus.IsNullRef)
                throw new NullReferenceException();

            Contracts.IRuntimeTypeSystem rtsContract = _target.Contracts.RuntimeTypeSystem;
            ITypeHandle methodTableHandle = GetValidatedTypeHandle(rtsContract, methodTable.ToTargetPointer(_target));
            initializationStatus.Value = (MethodTableInitializationFlags)0;
            if (rtsContract.IsClassInited(methodTableHandle))
                initializationStatus.Value = MethodTableInitializationFlags.MethodTableInitialized;
            if (rtsContract.IsInitError(methodTableHandle))
                initializationStatus.Value |= MethodTableInitializationFlags.MethodTableInitializationFailed;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }
#if DEBUG
        if (_legacyImpl14 is not null)
        {
            MethodTableInitializationFlags initializationStatusLocal = default;
            int hrLocal = _legacyImpl14.GetMethodTableInitializationFlags(methodTable, new(ref initializationStatusLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK)
            {
                Debug.Assert(initializationStatus.Value == initializationStatusLocal);
            }
        }
#endif
        return hr;
    }

    #endregion ISOSDacInterface14

    #region ISOSDacInterface15
    [GeneratedComClass]
    internal sealed partial class SOSMethodEnum : ISOSMethodEnum
    {
        private readonly Lock _apiLock;
        private readonly Target _target;
        private readonly IRuntimeTypeSystem _rts;
        private readonly ITypeHandle _methodTable;

        private readonly ISOSMethodEnum? _legacyMethodEnum;

        private uint _iteratorIndex;
        private List<SOSMethodData> _methods = [];

        public SOSMethodEnum(Target target, ITypeHandle methodTable, ISOSMethodEnum? legacyMethodEnum, Lock apiLock)
        {
            _apiLock = apiLock;
            _target = target;
            _rts = _target.Contracts.RuntimeTypeSystem;
            _methodTable = methodTable;
            _legacyMethodEnum = legacyMethodEnum;

            PopulateMethods();
        }

        private void PopulateMethods()
        {
            ushort numVtableSlots = _rts.GetNumVtableSlots(_methodTable);

            for (ushort i = 0; i < numVtableSlots; i++)
            {
                SOSMethodData methodData = default;
                TargetPointer mdAddr = TargetPointer.Null;
                try
                {
                    mdAddr = _rts.GetMethodDescForSlot(_methodTable, i);
                }
                catch (System.Exception)
                {
                    // Ignore exceptions reading method data
                }

                if (mdAddr != TargetPointer.Null)
                {
                    MethodDescHandle mdh = _rts.GetMethodDescHandle(mdAddr);

                    methodData.MethodDesc = mdAddr.ToClrDataAddress(_target);

                    TargetPointer mtAddr = _rts.GetMethodTable(mdh);
                    methodData.DefiningMethodTable = mtAddr.ToClrDataAddress(_target);

                    ITypeHandle typeHandle = _rts.GetTypeHandle(mtAddr);
                    methodData.DefiningModule = _rts.GetModule(typeHandle).ToClrDataAddress(_target);
                    methodData.Token = _rts.GetMethodToken(mdh);
                }

                methodData.Entrypoint = _rts.GetSlot(_methodTable, i).ToClrDataAddress(_target);
                methodData.Slot = i;

                _methods.Add(methodData);
            }

            foreach (TargetPointer mdAddr in _rts.GetIntroducedMethodDescs(_methodTable))
            {
                MethodDescHandle mdh = _rts.GetMethodDescHandle(mdAddr);
                ushort slot = _rts.GetSlotNumber(mdh);
                if (slot >= numVtableSlots)
                {
                    SOSMethodData methodData = default;
                    methodData.MethodDesc = mdAddr.ToClrDataAddress(_target);
                    methodData.Entrypoint = _rts.GetMethodEntryPointIfExists(mdh).ToClrDataAddress(_target);

                    TargetPointer mtAddr = _rts.GetMethodTable(mdh);
                    methodData.DefiningMethodTable = mtAddr.ToClrDataAddress(_target);

                    ITypeHandle typeHandle = _rts.GetTypeHandle(mtAddr);
                    methodData.DefiningModule = _rts.GetModule(typeHandle).ToClrDataAddress(_target);
                    methodData.Token = _rts.GetMethodToken(mdh);

                    if (slot == ushort.MaxValue)
                        methodData.Slot = uint.MaxValue;
                    else
                        methodData.Slot = slot;

                    _methods.Add(methodData);
                }
            }
        }

        int ISOSMethodEnum.Next(uint count, [In, Out, MarshalUsing(CountElementName = nameof(count))] SOSMethodData[] values, DacNullableByRef<uint> pNeeded)
        {
            using Lock.Scope scope = _apiLock.EnterScope();
            int hr = HResults.S_OK;
            try
            {
                if (pNeeded.IsNullRef)
                    throw new NullReferenceException();
                if (values is null)
                    throw new NullReferenceException();

                uint i = 0;
                while (i < count && _iteratorIndex < _methods.Count)
                {
                    values[i++] = _methods[(int)_iteratorIndex++];
                }

                pNeeded.Value = i;

                hr = i < count ? HResults.S_FALSE : HResults.S_OK;
            }
            catch (System.Exception ex)
            {
                hr = ex.HResult;
            }

#if DEBUG
            if (_legacyMethodEnum is not null)
            {
                SOSMethodData[] valuesLocal = new SOSMethodData[count];
                uint neededLocal = 0;
                int hrLocal = _legacyMethodEnum.Next(count, valuesLocal, new(ref neededLocal));

                Debug.ValidateHResult(hr, hrLocal);
                if (hr == HResults.S_OK || hr == HResults.S_FALSE)
                {
                    Debug.Assert(pNeeded.Value == neededLocal, $"cDAC: {pNeeded.Value}, DAC: {neededLocal}");
                    for (uint i = 0; i < pNeeded.Value; i++)
                    {
                        Debug.Assert(values[i].MethodDesc == valuesLocal[i].MethodDesc, $"cDAC: {values[i].MethodDesc:x}, DAC: {valuesLocal[i].MethodDesc:x}");
                        Debug.Assert(values[i].DefiningMethodTable == valuesLocal[i].DefiningMethodTable, $"cDAC: {values[i].DefiningMethodTable:x}, DAC: {valuesLocal[i].DefiningMethodTable:x}");
                        Debug.Assert(values[i].DefiningModule == valuesLocal[i].DefiningModule, $"cDAC: {values[i].DefiningModule:x}, DAC: {valuesLocal[i].DefiningModule:x}");
                        Debug.Assert(values[i].Token == valuesLocal[i].Token, $"cDAC: {values[i].Token}, DAC: {valuesLocal[i].Token}");
                        Debug.Assert(values[i].Entrypoint == valuesLocal[i].Entrypoint, $"cDAC: {values[i].Entrypoint:x}, DAC: {valuesLocal[i].Entrypoint:x}");
                        Debug.Assert(values[i].Slot == valuesLocal[i].Slot, $"cDAC: {values[i].Slot}, DAC: {valuesLocal[i].Slot}");
                    }
                }
            }
#endif

            return hr;
        }

        int ISOSEnum.Skip(uint count)
        {
            using Lock.Scope scope = _apiLock.EnterScope();
            _iteratorIndex += count;
#if DEBUG
            _legacyMethodEnum?.Skip(count);
#endif
            return HResults.S_OK;
        }

        int ISOSEnum.Reset()
        {
            using Lock.Scope scope = _apiLock.EnterScope();
            _iteratorIndex = 0;
#if DEBUG
            _legacyMethodEnum?.Reset();
#endif
            return HResults.S_OK;
        }

        int ISOSEnum.GetCount(DacNullableByRef<uint> pCount)
        {
            using Lock.Scope scope = _apiLock.EnterScope();
            int hr = HResults.S_OK;
            try
            {
                if (pCount.IsNullRef)
                    throw new NullReferenceException();
#if DEBUG
                if (_legacyMethodEnum is not null)
                {
                    uint countLocal = 0;
                    _legacyMethodEnum.GetCount(new(ref countLocal));
                    Debug.Assert(countLocal == (uint)_methods.Count);
                }
#endif
                pCount.Value = (uint)_methods.Count;
            }
            catch (System.Exception ex)
            {
                hr = ex.HResult;
            }
            return hr;
        }
    }

    int ISOSDacInterface15.GetMethodTableSlotEnumerator(ClrDataAddress mt, DacComNullableByRef<ISOSMethodEnum> enumerator)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;

        try
        {
            if (mt == 0)
                throw new ArgumentException();

            IRuntimeTypeSystem rts = _target.Contracts.RuntimeTypeSystem;
            ITypeHandle methodTableHandle = GetValidatedTypeHandle(rts, mt.ToTargetPointer(_target));

            ISOSMethodEnum? legacyMethodEnum = null;
#if DEBUG
            if (_legacyImpl15 is not null)
            {
                DacComNullableByRef<ISOSMethodEnum> legacyOut = new(isNullRef: false);
                int hrLocal = _legacyImpl15.GetMethodTableSlotEnumerator(mt, legacyOut);
                Debug.ValidateHResult(hr, hrLocal);
                legacyMethodEnum = legacyOut.Interface;
            }
#endif

            enumerator.Interface = new SOSMethodEnum(_target, methodTableHandle, legacyMethodEnum, _apiLock);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

        return hr;
    }
    #endregion ISOSDacInterface15

    #region ISOSDacInterface16
    int ISOSDacInterface16.GetGCDynamicAdaptationMode(DacNullableByRef<int> pDynamicAdaptationMode)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;

        try
        {
            if (pDynamicAdaptationMode.IsNullRef)
                throw new ArgumentException();

            IGC gc = _target.Contracts.GC;
            if (gc.TryGetGCDynamicAdaptationMode(out int mode))
            {
                pDynamicAdaptationMode.Value = mode;
            }
            else
            {
                pDynamicAdaptationMode.Value = -1;
                hr = HResults.S_FALSE;
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl16 is not null)
        {
            int dynamicAdaptationModeLocal = 0;
            int hrLocal = _legacyImpl16.GetGCDynamicAdaptationMode(new(ref dynamicAdaptationModeLocal));
            Debug.ValidateHResult(hr, hrLocal);
            if (hr == HResults.S_OK || hr == HResults.S_FALSE)
            {
                Debug.Assert(pDynamicAdaptationMode.IsNullRef || pDynamicAdaptationMode.Value == dynamicAdaptationModeLocal);
            }
        }
#endif
        return hr;
    }
    #endregion ISOSDacInterface16

    #region ISOSDacInterface17

    [GeneratedComClass]
    internal sealed partial class SOSStressLogThreadEnum : ISOSStressLogThreadEnum
    {
        private readonly Lock _apiLock;
        private readonly SOSThreadStressLogData[] _threads;
        private uint _index;

        public SOSStressLogThreadEnum(SOSThreadStressLogData[] threads, Lock apiLock)
        {
            _apiLock = apiLock;
            _threads = threads;
        }

        int ISOSStressLogThreadEnum.Next(uint count, SOSThreadStressLogData[] values, DacNullableByRef<uint> pFetched)
        {
            using Lock.Scope scope = _apiLock.EnterScope();
            int hr = HResults.S_OK;
            try
            {
                if (pFetched.IsNullRef || values is null)
                    throw new NullReferenceException();

                pFetched.Value = 0;
                count = Math.Min(count, (uint)values.Length);
                uint written = 0;
                while (written < count && _index < _threads.Length)
                    values[written++] = _threads[(int)_index++];

                pFetched.Value = written;
                hr = written < count ? HResults.S_FALSE : HResults.S_OK;
            }
            catch (System.Exception ex)
            {
                hr = ex.HResult;
            }

            return hr;
        }

        int ISOSEnum.Skip(uint count)
        {
            using Lock.Scope scope = _apiLock.EnterScope();
            _index = Math.Min(_index + count, (uint)_threads.Length);
            return HResults.S_OK;
        }

        int ISOSEnum.Reset()
        {
            using Lock.Scope scope = _apiLock.EnterScope();
            _index = 0;
            return HResults.S_OK;
        }

        int ISOSEnum.GetCount(DacNullableByRef<uint> pCount)
        {
            using Lock.Scope scope = _apiLock.EnterScope();
            if (pCount.IsNullRef) return HResults.E_POINTER;
            pCount.Value = (uint)_threads.Length;
            return HResults.S_OK;
        }
    }

    [GeneratedComClass]
    internal sealed partial class SOSStressLogMsgEnum : ISOSStressLogMsgEnum
    {
        private readonly Lock _apiLock;
        private readonly Target _target;
        private readonly Contracts.StressMsgData[] _messages;
        private uint _index;
        private uint _lastBatchStart;
        private uint _lastBatchCount;

        public SOSStressLogMsgEnum(Target target, IEnumerable<Contracts.StressMsgData> messages, Lock apiLock)
        {
            _apiLock = apiLock;
            _target = target;
            _messages = messages.ToArray();
        }

        int ISOSStressLogMsgEnum.Next(uint count, SOSStressMsgData[] values, DacNullableByRef<uint> pFetched)
        {
            using Lock.Scope scope = _apiLock.EnterScope();
            int hr = HResults.S_OK;
            try
            {
                if (pFetched.IsNullRef || values is null)
                    throw new NullReferenceException();

                pFetched.Value = 0;
                count = Math.Min(count, (uint)values.Length);
                _lastBatchStart = _index;
                uint written = 0;

                while (written < count && _index < _messages.Length)
                {
                    Contracts.StressMsgData msg = _messages[(int)_index++];
                    values[written] = new SOSStressMsgData
                    {
                        Facility = msg.Facility,
                        FormatString = msg.FormatString.ToClrDataAddress(_target),
                        Timestamp = msg.Timestamp,
                        ArgumentCount = (uint)msg.Args.Count,
                    };
                    written++;
                }

                _lastBatchCount = written;
                pFetched.Value = written;
                hr = written < count ? HResults.S_FALSE : HResults.S_OK;
            }
            catch (System.Exception ex)
            {
                hr = ex.HResult;
            }

            return hr;
        }

        int ISOSStressLogMsgEnum.GetArguments(uint messageIndex, uint argCount, ClrDataAddress[] args, DacNullableByRef<uint> pFetched)
        {
            using Lock.Scope scope = _apiLock.EnterScope();
            if (pFetched.IsNullRef || args is null)
                return HResults.E_POINTER;

            pFetched.Value = 0;

            if (messageIndex >= _lastBatchCount)
                return HResults.E_INVALIDARG;

            Contracts.StressMsgData msg = _messages[(int)(_lastBatchStart + messageIndex)];
            uint toFetch = Math.Min(argCount, (uint)msg.Args.Count);
            toFetch = Math.Min(toFetch, (uint)args.Length);

            for (uint i = 0; i < toFetch; i++)
                args[i] = msg.Args[(int)i].ToClrDataAddress(_target);

            pFetched.Value = toFetch;
            return toFetch < argCount ? HResults.S_FALSE : HResults.S_OK;
        }

        int ISOSEnum.Skip(uint count)
        {
            using Lock.Scope scope = _apiLock.EnterScope();
            _index = Math.Min(_index + count, (uint)_messages.Length);
            return HResults.S_OK;
        }

        int ISOSEnum.Reset()
        {
            using Lock.Scope scope = _apiLock.EnterScope();
            _index = 0;
            _lastBatchStart = 0;
            _lastBatchCount = 0;
            return HResults.S_OK;
        }

        int ISOSEnum.GetCount(DacNullableByRef<uint> pCount)
        {
            using Lock.Scope scope = _apiLock.EnterScope();
            if (pCount.IsNullRef) return HResults.E_POINTER;
            pCount.Value = (uint)_messages.Length;
            return HResults.S_OK;
        }
    }

    int ISOSDacInterface17.GetStressLogData(DacNullableByRef<SOSStressLogData> data)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (data.IsNullRef)
                return HResults.E_POINTER;

            ref SOSStressLogData d = ref data.Value;
            d = default;

            Contracts.IStressLog stressLogContract = _target.Contracts.StressLog;
            if (!stressLogContract.HasStressLog())
                return HResults.S_FALSE;

            Contracts.StressLogData logData = stressLogContract.GetStressLogData();
            d.LoggedFacilities = logData.LoggedFacilities;
            d.Level = logData.Level;
            d.MaxSizePerThread = logData.MaxSizePerThread;
            d.MaxSizeTotal = logData.MaxSizeTotal;
            d.TotalChunks = logData.TotalChunks;
            d.TickFrequency = logData.TickFrequency;
            d.StartTimestamp = logData.StartTimestamp;
            d.StartTime = logData.StartTime;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

        return hr;
    }

    int ISOSDacInterface17.GetStressLogThreadEnumerator(DacComNullableByRef<ISOSStressLogThreadEnum> ppEnum)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            Contracts.IStressLog stressLogContract = _target.Contracts.StressLog;
            if (!stressLogContract.HasStressLog())
                return HResults.S_FALSE;

            Contracts.StressLogData logData = stressLogContract.GetStressLogData();

            var threads = stressLogContract.GetThreadStressLogs(logData.Logs)
                .Select(t => new SOSThreadStressLogData
                {
                    ThreadLogAddress = t.Address.ToClrDataAddress(_target),
                    ThreadId = t.ThreadId,
                })
                .ToArray();
            ppEnum.Interface = new SOSStressLogThreadEnum(threads, _apiLock);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

        return hr;
    }

    int ISOSDacInterface17.GetStressLogMessageEnumerator(
        ClrDataAddress threadStressLogAddress,
        DacComNullableByRef<ISOSStressLogMsgEnum> ppEnum)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            Contracts.IStressLog stressLogContract = _target.Contracts.StressLog;
            if (!stressLogContract.HasStressLog())
                return HResults.S_FALSE;

            TargetPointer address = threadStressLogAddress.ToTargetPointer(_target);
            IEnumerable<Contracts.StressMsgData> messages = stressLogContract.GetStressMessages(address);
            ppEnum.Interface = new SOSStressLogMsgEnum(_target, messages, _apiLock);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

        return hr;
    }

    int ISOSDacInterface17.GetStressLogMemoryRanges(DacComNullableByRef<ISOSMemoryEnum> ppEnum)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            Contracts.IStressLog stressLogContract = _target.Contracts.StressLog;
            if (!stressLogContract.HasStressLog())
                return HResults.S_FALSE;

            Contracts.StressLogData logData = stressLogContract.GetStressLogData();

            SOSMemoryRegion[] regions = stressLogContract.GetStressLogMemoryRanges(logData)
                .Select(r => new SOSMemoryRegion
                {
                    Start = r.Start.ToClrDataAddress(_target),
                    Size = (ClrDataAddress)r.Size,
                    ExtraData = default,
                    Heap = 0,
                })
                .ToArray();
            ppEnum.Interface = new SOSMemoryEnum(regions, null, _apiLock);
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

        return hr;
    }

    #endregion ISOSDacInterface17

    int ISOSDacInterface18.GetGCInfoHeader(ClrDataAddress ip, DacNullableByRef<SOSGCInfoHeader> header)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (header.IsNullRef)
                return HResults.E_POINTER;
            if (header.Value.SizeOf < (uint)Unsafe.SizeOf<SOSGCInfoHeader>())
                return HResults.E_INVALIDARG;

            header.Value = new SOSGCInfoHeader { SizeOf = (uint)Unsafe.SizeOf<SOSGCInfoHeader>() };
            (IGCInfo gcInfo, IGCInfoHandle handle) = GetGCInfoForAddress(ip);
            GCInfoHeader info = gcInfo.GetHeader(handle);
            if (info.PSPSym is { Base: not SpecialSlotBase.CallerStackPointer }
                || info.GenericsInstContext is { Base: not SpecialSlotBase.CallerStackPointer })
                return HResults.E_NOTIMPL;

            // Interface18 special slots are caller-SP-relative; other GS cookie bases are reported through Interface19.
            SpecialSlot? gsCookie = info.GSCookie is { Base: SpecialSlotBase.CallerStackPointer } ? info.GSCookie : null;
            header.Value = new SOSGCInfoHeader
            {
                SizeOf = (uint)Unsafe.SizeOf<SOSGCInfoHeader>(),
                GcInfoVersion = info.Version,
                CodeSize = info.CodeSize,
                PrologSize = info.PrologSize,
                StackBaseRegister = info.StackBaseRegister,
                SizeOfStackParameterArea = info.SizeOfStackParameterArea,
                IsVarArg = info.IsVarArg ? 1 : 0,
                WantsReportOnlyLeaf = info.WantsReportOnlyLeaf ? 1 : 0,
                HasTailCalls = info.HasTailCalls ? 1 : 0,
                GSCookieIsPresent = gsCookie.HasValue ? 1 : 0,
                GSCookieStackSlot = gsCookie?.SpOffset ?? 0,
                GSCookieValidRangeStart = gsCookie.HasValue ? info.GSCookieValidRangeStart : 0,
                GSCookieValidRangeEnd = gsCookie.HasValue ? info.GSCookieValidRangeEnd : 0,
                PSPSymIsPresent = info.PSPSym.HasValue ? 1 : 0,
                PSPSymStackSlot = info.PSPSym?.SpOffset ?? 0,
                GenericsInstContextIsPresent = info.GenericsInstContext.HasValue ? 1 : 0,
                GenericsInstContextStackSlot = info.GenericsInstContext?.SpOffset ?? 0,
                GenericsInstContextKind = info.GenericsInstContextKind switch
                {
                    GenericsContextKind.MethodDesc => 1,
                    GenericsContextKind.MethodHandle => 2,
                    _ => 0,
                },
            };
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

        return hr;
    }

    int ISOSDacInterface18.GetGCInfoInterruptibleRanges(
        ClrDataAddress ip, uint count, SOSCodeRange[]? ranges, DacNullableByRef<uint> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (pNeeded.IsNullRef)
                return HResults.E_POINTER;
            pNeeded.Value = 0;
            if (count > (uint)(ranges?.Length ?? 0))
                return HResults.E_INVALIDARG;

            (IGCInfo gcInfo, IGCInfoHandle handle) = GetGCInfoForAddress(ip);
            IReadOnlyList<InterruptibleRange> info = gcInfo.GetInterruptibleRanges(handle);
            // The X86 contract also exposes call-site ranges for stack walking.
            // Interface18 has a separate safe-point table; those are not interruptible regions.
            if (handle is Contracts.GCInfoHelpers.X86.X86GCInfo { Header.Interruptible: false })
                info = Array.Empty<InterruptibleRange>();
            pNeeded.Value = (uint)info.Count;
            if (count < pNeeded.Value)
                return HResults.S_FALSE;

            Span<SOSCodeRange> output = ranges.AsSpan();
            for (int i = 0; i < info.Count; i++)
            {
                InterruptibleRange range = info[i];
                output[i] = new SOSCodeRange
                {
                    BeginOffset = range.StartOffset,
                    EndOffset = range.EndOffset,
                };
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

        return hr;
    }

    int ISOSDacInterface18.GetGCInfoSafePoints(
        ClrDataAddress ip, uint count, uint[]? offsets, DacNullableByRef<uint> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (pNeeded.IsNullRef)
                return HResults.E_POINTER;
            pNeeded.Value = 0;
            if (count > (uint)(offsets?.Length ?? 0))
                return HResults.E_INVALIDARG;

            (IGCInfo gcInfo, IGCInfoHandle handle) = GetGCInfoForAddress(ip);
            IReadOnlyList<uint> info = gcInfo.GetSafePoints(handle);
            pNeeded.Value = (uint)info.Count;
            if (count < pNeeded.Value)
                return HResults.S_FALSE;

            Span<uint> output = offsets.AsSpan();
            for (int i = 0; i < info.Count; i++)
            {
                output[i] = info[i];
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

        return hr;
    }

    int ISOSDacInterface18.GetGCInfoSlotLifetimes(
        ClrDataAddress ip, uint count, SOSGCSlotLifetime[]? lifetimes, DacNullableByRef<uint> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (pNeeded.IsNullRef)
                return HResults.E_POINTER;
            pNeeded.Value = 0;
            if (count > (uint)(lifetimes?.Length ?? 0))
                return HResults.E_INVALIDARG;

            (IGCInfo gcInfo, IGCInfoHandle handle) = GetGCInfoForAddress(ip);
            IReadOnlyList<GCSlotLifetime> info = gcInfo.GetSlotLifetimes(handle);
            pNeeded.Value = (uint)info.Count;
            if (count < pNeeded.Value)
                return HResults.S_FALSE;

            Span<SOSGCSlotLifetime> output = lifetimes.AsSpan();
            for (int i = 0; i < info.Count; i++)
            {
                GCSlotLifetime slot = info[i];
                output[i] = new SOSGCSlotLifetime
                {
                    BeginOffset = slot.BeginOffset,
                    EndOffset = slot.EndOffset,
                    IsRegister = slot.IsRegister ? 1 : 0,
                    RegisterNumber = slot.RegisterNumber,
                    SpOffset = slot.SpOffset,
                    // Contract caller-SP/SP/frame bases (0/1/2) map to Interface18's 2/0/1.
                    BaseRegister = slot.IsRegister ? 0u : slot.BaseRegister switch
                    {
                        0 => 2u,
                        1 => 0u,
                        2 => 1u,
                        _ => throw new InvalidOperationException($"Unexpected GC stack slot base {slot.BaseRegister}."),
                    },
                    GcFlags = slot.GcFlags,
                };
            }
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

        return hr;
    }

    int ISOSDacInterface19.GetGCInfoX86Header(ClrDataAddress ip, DacNullableByRef<SOSGCInfoX86Header> header)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        try
        {
            if (header.IsNullRef)
                return HResults.E_POINTER;
            if (header.Value.SizeOf < (uint)Unsafe.SizeOf<SOSGCInfoX86Header>())
                return HResults.E_INVALIDARG;
            header.Value = new() { SizeOf = (uint)Unsafe.SizeOf<SOSGCInfoX86Header>() };
            (IGCInfo gcInfo, IGCInfoHandle handle) = GetGCInfoForAddress(ip);
            X86GCInfoHeader info = gcInfo.GetX86Header(handle);
            GCInfoHeader commonInfo = gcInfo.GetHeader(handle);
            SpecialSlot? gsCookie = commonInfo.GSCookie;
            header.Value = new()
            {
                SizeOf = (uint)Unsafe.SizeOf<SOSGCInfoX86Header>(),
                EpilogSize = info.EpilogSize,
                EpilogCount = info.EpilogCount,
                SavedRegisters = info.SavedRegisters,
                Flags = info.Flags,
                ArgumentSize = info.ArgumentSize,
                FrameSize = info.FrameSize,
                UntrackedCount = info.UntrackedCount,
                VarPtrTableSize = info.VarPtrTableSize,
                SyncStartOffset = info.SyncStartOffset,
                SyncEndOffset = info.SyncEndOffset,
                NoGCRegionCount = info.NoGCRegionCount,
                ArgumentTableOffset = info.ArgumentTableOffset,
                ReturnKind = info.ReturnKind,
                ReversePInvokeOffset = info.ReversePInvokeOffset,
                GSCookieBase = gsCookie?.Base switch
                {
                    null => 0u,
                    SpecialSlotBase.CallerStackPointer => 1u,
                    SpecialSlotBase.InitialStackPointer => 2u,
                    SpecialSlotBase slotBase => throw new InvalidOperationException($"Unexpected GS cookie base {slotBase}."),
                },
                GSCookieOffset = gsCookie?.SpOffset ?? 0,
                GSCookieValidRangeStart = gsCookie.HasValue ? commonInfo.GSCookieValidRangeStart : 0,
                GSCookieValidRangeEnd = gsCookie.HasValue ? commonInfo.GSCookieValidRangeEnd : 0,
            };
            return HResults.S_OK;
        }
        catch (PlatformNotSupportedException)
        {
            return HResults.E_NOTIMPL;
        }
        catch (System.Exception ex)
        {
            return ex.HResult;
        }
    }

    int ISOSDacInterface19.GetGCInfoX86Epilogs(ClrDataAddress ip, uint count, uint[]? offsets, DacNullableByRef<uint> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        try
        {
            if (pNeeded.IsNullRef)
                return HResults.E_POINTER;
            pNeeded.Value = 0;
            if (count > (uint)(offsets?.Length ?? 0))
                return HResults.E_INVALIDARG;
            (IGCInfo gcInfo, IGCInfoHandle handle) = GetGCInfoForAddress(ip);
            IReadOnlyList<uint> info = gcInfo.GetX86Epilogs(handle);
            pNeeded.Value = (uint)info.Count;
            if (count < pNeeded.Value)
                return HResults.S_FALSE;
            Span<uint> output = offsets.AsSpan();
            for (int i = 0; i < info.Count; i++)
                output[i] = info[i];
            return HResults.S_OK;
        }
        catch (PlatformNotSupportedException)
        {
            return HResults.E_NOTIMPL;
        }
        catch (System.Exception ex)
        {
            return ex.HResult;
        }
    }

    int ISOSDacInterface19.GetGCInfoX86Transitions(
        ClrDataAddress ip, uint count, SOSGCInfoX86Transition[]? transitions, DacNullableByRef<uint> pNeeded)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        try
        {
            if (pNeeded.IsNullRef)
                return HResults.E_POINTER;
            pNeeded.Value = 0;
            if (count > (uint)(transitions?.Length ?? 0))
                return HResults.E_INVALIDARG;
            (IGCInfo gcInfo, IGCInfoHandle handle) = GetGCInfoForAddress(ip);
            IReadOnlyList<X86GCTransition> info = gcInfo.GetX86Transitions(handle);
            pNeeded.Value = (uint)info.Count;
            if (count < pNeeded.Value)
                return HResults.S_FALSE;
            Span<SOSGCInfoX86Transition> output = transitions.AsSpan();
            for (int i = 0; i < info.Count; i++)
            {
                X86GCTransition transition = info[i];
                output[i] = new()
                {
                    CodeOffset = transition.CodeOffset,
                    Kind = (uint)transition.Kind,
                    StackDepthChange = transition.StackDepthChange,
                    RegisterNumber = transition.RegisterNumber,
                    ArgumentOffset = transition.ArgumentOffset,
                    Count = transition.Count,
                    Flags = transition.Flags,
                };
            }
            return HResults.S_OK;
        }
        catch (PlatformNotSupportedException)
        {
            return HResults.E_NOTIMPL;
        }
        catch (System.Exception ex)
        {
            return ex.HResult;
        }
    }

    private (IGCInfo Contract, IGCInfoHandle Handle) GetGCInfoForAddress(ClrDataAddress ip)
    {
        IExecutionManager executionManager = _target.Contracts.ExecutionManager;
        TargetCodePointer codePointer = ip.ToTargetCodePointer(_target);
        if (ip == 0 || executionManager.GetCodeBlockHandle(codePointer) is not CodeBlockHandle codeBlock)
            throw new ArgumentException("The instruction pointer must refer to managed code.", nameof(ip));

        executionManager.GetGCInfo(codeBlock, out TargetPointer address, out uint version);
        IGCInfo gcInfo = _target.Contracts.GCInfo;
        IGCInfoHandle handle = executionManager.GetCodeKind(codePointer) == Contracts.CodeKind.Interpreter
            ? gcInfo.DecodeInterpreterGCInfo(address, version)
            : gcInfo.DecodePlatformSpecificGCInfo(address, version);

        return (gcInfo, handle);
    }

    private static ITypeHandle GetValidatedTypeHandle(IRuntimeTypeSystem rts, TargetPointer address)
    {
        try
        {
            return rts.GetTypeHandle(address);
        }
        catch (VirtualReadException ex)
        {
            throw new ArgumentException("Invalid type handle pointer", nameof(address), ex);
        }
    }

    private static ITypeHandle GetValidatedTypeParam(IRuntimeTypeSystem rts, ITypeHandle typeHandle)
    {
        try
        {
            return rts.GetTypeParam(typeHandle);
        }
        catch (VirtualReadException ex)
        {
            throw new ArgumentException("Invalid type param pointer", nameof(typeHandle), ex);
        }
    }

    private static MethodDescHandle GetValidatedMethodDescHandle(IRuntimeTypeSystem rts, TargetPointer address)
    {
        try
        {
            return rts.GetMethodDescHandle(address);
        }
        catch (VirtualReadException ex)
        {
            throw new ArgumentException("Invalid method desc pointer", nameof(address), ex);
        }
    }
}
