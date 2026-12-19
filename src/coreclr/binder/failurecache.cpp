// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// ============================================================
//
// FailureCache.cpp
//


//
// Implements the FailureCache class
//
// ============================================================

#include "common.h"
#include "failurecache.hpp"

namespace BINDER_SPACE
{
    FailureCache::FailureCache() : SHash<FailureCacheHashTraits>::SHash()
    {
        // Nothing to do here
    }

    FailureCache::~FailureCache()
    {
    }

    HRESULT FailureCache::Add(SString &assemblyNameorPath,
                              HRESULT hrBindingResult,
                              LPCWSTR diagnosticInfo)
    {
        HRESULT hr = S_OK;

        std::unique_ptr<FailureCacheEntry> pFailureCacheEntry(new (nothrow) FailureCacheEntry());
        if (pFailureCacheEntry == nullptr)
        {
            hr = E_OUTOFMEMORY;
            goto Exit;
        }

        // No error occurred; report the original error
        hr = hrBindingResult;

        pFailureCacheEntry->GetAssemblyNameOrPath().Set(assemblyNameorPath);
        pFailureCacheEntry->SetBindingResult(hrBindingResult);
        if (diagnosticInfo != nullptr)
        {
            pFailureCacheEntry->SetDiagnosticInfo(diagnosticInfo);
        }

        Hash::Add(std::move(pFailureCacheEntry));

    Exit:
        return hr;
    }

    HRESULT FailureCache::Lookup(SString &assemblyNameorPath,
                                 SString *pDiagnosticInfo)
    {
        HRESULT hr = S_OK;
        FailureCacheEntry *pFailureCachEntry = Hash::Lookup(assemblyNameorPath);

        if (pFailureCachEntry != NULL)
        {
            hr = pFailureCachEntry->GetBindingResult();
            if (pDiagnosticInfo != NULL && !pFailureCachEntry->GetDiagnosticInfo().IsEmpty())
            {
                StackSString format;
                format.LoadResource(IDS_BINDING_CACHED_FAILURE_PREFIX);
                pDiagnosticInfo->Printf(format.GetUTF8(), pFailureCachEntry->GetDiagnosticInfo().GetUTF8());
            }
        }

        return hr;
    }

    void FailureCache::Remove(SString &assemblyName)
    {
        Hash::Remove(assemblyName);
    }
};
