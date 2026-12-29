// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Xunit;
using System.Reflection.Metadata;
using System.Reflection;

namespace System.Runtime.Loader.Tests
{
    public class AssemblyExtensionsTest
    {
        [Fact]
        public void TryGetRawMetadata()
        {
            bool supportsRawMetadata = PlatformDetection.IsNotNativeAot;

            Assembly assembly = typeof(AssemblyExtensionsTest).Assembly;
            byte* blob;
            int length;
            bool hasMetadata;
            // SAFETY: To be audited
            unsafe
            {
                hasMetadata = assembly.TryGetRawMetadata(out blob, out length);
            }

            Assert.Equal(supportsRawMetadata, hasMetadata);
            Assert.Equal(supportsRawMetadata, blob != null);
            Assert.Equal(supportsRawMetadata, length > 0);

            if (supportsRawMetadata)
            {
                MetadataReader metadataReader;
                // SAFETY: To be audited
                unsafe
                {
                    metadataReader = new MetadataReader(blob, length);
                }
                string assemblyName = metadataReader.GetString(metadataReader.GetAssemblyDefinition().Name);
                Assert.Equal(assembly.GetName().Name, assemblyName);
            }
        }
    }
}
