// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Threading;
using Microsoft.Diagnostics.DataContractReader.Contracts;

namespace Microsoft.Diagnostics.DataContractReader.Legacy;

[GeneratedComClass]
public sealed partial class ClrDataAppDomain : IXCLRDataAppDomain
{
    internal const uint DefaultAppDomainId = 1;

    private readonly Lock _apiLock;
    private readonly Target _target;
    private readonly TargetPointer _appDomain;
    private readonly IXCLRDataAppDomain? _legacyImpl;

    public TargetPointer Address => _appDomain;
    internal IXCLRDataAppDomain? LegacyImpl => _legacyImpl;

    public ClrDataAppDomain(Target target, TargetPointer appDomain, IXCLRDataAppDomain? legacyImpl, Lock apiLock)
    {
        _apiLock = apiLock;
        _target = target;
        _appDomain = appDomain;
        _legacyImpl = legacyImpl;
    }

    int IXCLRDataAppDomain.GetProcess(DacComNullableByRef<IXCLRDataProcess> process)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataAppDomain.GetName(uint bufLen, DacNullableByRef<uint> nameLen, Span<char> name)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        string friendlyName;
        try
        {
            ILoader loader = _target.Contracts.Loader;
            friendlyName = loader.GetAppDomainFriendlyName();
        }
        catch (VirtualReadException)
        {
            // Match native DAC / SOSDacImpl behavior: fall back to empty string
            // when the FriendlyName pointer targets unreadable memory.
            friendlyName = string.Empty;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
            friendlyName = string.Empty;
        }

        if (hr >= 0)
        {
            OutputBufferHelpers.CopyStringToBuffer(name, nameLen, friendlyName);

            // Match native DAC behavior: return S_FALSE when output is truncated.
            uint requiredLen = (uint)friendlyName.Length + 1;
            if (!name.IsEmpty && bufLen < requiredLen)
                hr = HResults.S_FALSE;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            uint nameLenLocal = 0;
            char[]? legacyNameBuf = !name.IsNull() ? new char[bufLen > 0 ? bufLen : 1] : null;
            int hrLocal = _legacyImpl.GetName(bufLen, new(ref nameLenLocal), legacyNameBuf is not null ? legacyNameBuf.AsSpan(0, (int)bufLen) : default);

            Debug.ValidateHResult(hr, hrLocal);
            if (hr >= 0)
            {
                if (!nameLen.IsNullRef)
                    Debug.Assert(nameLen.Value == nameLenLocal, $"cDAC: {nameLen.Value}, DAC: {nameLenLocal}");

                if (!name.IsEmpty)
                {
                    // On truncation (S_FALSE), nameLenLocal is the full required length
                    // which may exceed bufLen. Cap to the actual buffer size.
                    int compareLen = (int)Math.Min(nameLenLocal, bufLen) - 1;
                    if (compareLen > 0)
                    {
                        string dacName = new string(legacyNameBuf!, 0, compareLen);
                        string cdacName = new string(name.Slice(0, compareLen));
                        Debug.Assert(dacName == cdacName, $"cDAC: {cdacName}, DAC: {dacName}");
                    }
                }
            }
        }
#endif

        return hr;
    }

    int IXCLRDataAppDomain.GetUniqueID(DacNullableByRef<ulong> id)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (id.IsNullRef)
                throw new ArgumentNullException(nameof(id));

            id.Value = DefaultAppDomainId;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null && hr >= 0)
        {
            ulong idLocal = 0;
            int hrLocal = _legacyImpl.GetUniqueID(new(ref idLocal));
            Debug.ValidateHResult(hr, hrLocal);
            Debug.Assert(id.Value == idLocal, $"cDAC: {id.Value}, DAC: {idLocal}");
        }
#endif

        return hr;
    }

    int IXCLRDataAppDomain.GetFlags(DacNullableByRef<uint> flags)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_OK;
        try
        {
            if (flags.IsNullRef)
                throw new ArgumentNullException(nameof(flags));

            // CLRDATA_DOMAIN_DEFAULT = 0
            flags.Value = 0;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null && hr >= 0)
        {
            uint flagsLocal = 0;
            int hrLocal = _legacyImpl.GetFlags(new(ref flagsLocal));
            Debug.ValidateHResult(hr, hrLocal);
            Debug.Assert(flags.Value == flagsLocal, $"cDAC: {flags.Value}, DAC: {flagsLocal}");
        }
#endif

        return hr;
    }

    int IXCLRDataAppDomain.IsSameObject(IXCLRDataAppDomain? appDomain)
    {
        using Lock.Scope scope = _apiLock.EnterScope();
        int hr = HResults.S_FALSE;
        try
        {
            if (appDomain is ClrDataAppDomain other)
                hr = _appDomain == other._appDomain ? HResults.S_OK : HResults.S_FALSE;
        }
        catch (System.Exception ex)
        {
            hr = ex.HResult;
        }

#if DEBUG
        if (_legacyImpl is not null)
        {
            int hrLocal = _legacyImpl.IsSameObject(appDomain);
            Debug.Assert(hrLocal == hr, $"cDAC: {hr}, DAC: {hrLocal}");
        }
#endif

        return hr;
    }

    int IXCLRDataAppDomain.GetManagedObject(DacComNullableByRef<IXCLRDataValue> value)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }

    int IXCLRDataAppDomain.Request(uint reqCode, uint inBufferSize, ReadOnlySpan<byte> inBuffer, uint outBufferSize, Span<byte> outBuffer)
    {
        using Lock.Scope scope = _apiLock.EnterScope();

        return HResults.E_NOTIMPL;
    }
}
