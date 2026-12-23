// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace SuperPmi.Driver;

/// <summary>The Azure Storage account holding the SuperPMI collections.</summary>
internal static class SpmiStorage
{
    public const string AccountUri = "https://clrjit2.blob.core.windows.net/";
    public const string SuperPmiContainerUri = AccountUri + "superpmi";
    public const string CollectionsRootFolder = "collections";
}
