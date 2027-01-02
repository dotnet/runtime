// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Win32.SafeHandles;
using SafeNwHandle = Interop.SafeNwHandle;

namespace System.Net
{
    internal static partial class CertificateValidationPal
    {
        internal static SslPolicyErrors VerifyCertificateProperties(
            SafeDeleteContext? _ /*securityContext*/,
            X509Chain chain,
            X509Certificate2 remoteCertificate,
            bool checkCertName,
            bool isServer,
            string? hostName)
        {
            return CertificateValidation.BuildChainAndVerifyProperties(chain, remoteCertificate, checkCertName, isServer, hostName, Span<byte>.Empty);
        }

        private static X509Certificate2? GetRemoteCertificate(
            SafeDeleteContext? securityContext,
            bool retrieveChainCertificates,
            ref X509Chain? chain,
            X509ChainPolicy? chainPolicy)
        {
            if (securityContext == null)
            {
                return null;
            }

            X509Certificate2? result = null;

            SafeX509ChainHandle? chainHandle = securityContext switch
            {
                SafeDeleteNwContext nwContext => nwContext.PeerX509ChainHandle,
                SafeDeleteSslContext sslContext => Interop.AppleCrypto.SslCopyCertChain(sslContext.SslContext),
                _ => throw new ArgumentException("Invalid context type", nameof(securityContext))
            };

            bool hasTrustChain = chainHandle is { IsInvalid: false };
            using SafeCFArrayHandle? metadataChain = !hasTrustChain && securityContext is SafeDeleteNwContext { IsHandshakeComplete: true } nw
                ? CopyNetworkFrameworkPeerCertificates(nw)
                : null;

            if (!hasTrustChain && (metadataChain is null || metadataChain.IsInvalid))
            {
                if (securityContext is SafeDeleteSslContext)
                {
                    chainHandle?.Dispose();
                }

                if (NetEventSource.Log.IsEnabled()) NetEventSource.Log.RemoteCertificate(result);
                return result;
            }

            try
            {
                long chainSize;
                if (metadataChain is not null)
                {
                    chainSize = Interop.CoreFoundation.CFArrayGetCount(metadataChain);
                }
                else
                {
                    Debug.Assert(chainHandle is not null);
                    // SAFETY: The context or this method owns chainHandle.
                    unsafe
                    {
                        chainSize = Interop.AppleCrypto.X509ChainGetChainSize(chainHandle);
                    }
                }

                if (retrieveChainCertificates && chainSize > 1)
                {
                    chain ??= new X509Chain();
                    if (chainPolicy != null)
                    {
                        chain.ChainPolicy = chainPolicy;
                    }

                    // First certificate is peer's certificate.
                    // Add any additional intermediate CAs to ExtraStore.
                    for (int i = 1; i < chainSize; i++)
                    {
                        chain.ChainPolicy.ExtraStore.Add(GetCertificateAtIndex(i));
                    }
                }

                // This will be a distinct object than remoteCertificateStore[0] (if applicable),
                // to match what the Windows and Unix PALs do.
                if (chainSize > 0)
                {
                    result = GetCertificateAtIndex(0);
                }
            }
            finally
            {
                if (securityContext is SafeDeleteSslContext)
                {
                    chainHandle?.Dispose();
                }
            }

            if (NetEventSource.Log.IsEnabled()) NetEventSource.Log.RemoteCertificate(result);

            return result;

            X509Certificate2 GetCertificateAtIndex(int index)
            {
                // SAFETY: The array or trust chain owns the certificate handle until the constructor retains it.
                unsafe
                {
                    if (metadataChain is not null)
                    {
                        return new X509Certificate2(Interop.CoreFoundation.CFArrayGetValueAtIndex(metadataChain, index));
                    }

                    Debug.Assert(chainHandle is not null);
                    return new X509Certificate2(Interop.AppleCrypto.X509ChainGetCertificateAtIndex(chainHandle, index));
                }
            }
        }

        private static SafeCFArrayHandle CopyNetworkFrameworkPeerCertificates(SafeDeleteNwContext context)
        {
            // Network.framework can skip the verify block on resumption, but still exposes
            // the peer certificates on the ready connection for managed validation.
            SafeCFArrayHandle certificates;
            int result;
            // SAFETY: the P/Invoke keeps the connection alive and transfers ownership of the array.
            unsafe
            {
                result = Interop.NetworkFramework.Tls.NwCopyPeerCertificates(context.ConnectionHandle, context.StateHandle, out certificates);
            }

            if (result != 0)
            {
                certificates.Dispose();
                throw Interop.AppleCrypto.CreateExceptionForOSStatus(result);
            }

            return certificates;
        }

        // This is only called when we selected local client certificate.
        // We need to check if the server actually requested it during handshake.
        internal static bool IsLocalCertificateUsed(SafeFreeCredentials? _, SafeDeleteContext? context)
        {
            return context switch
            {
                // For Network Framework, we need to check if the server actually requested
                // a client certificate during the handshake.
                SafeDeleteNwContext nwContext => nwContext.ClientCertificateRequested,
                SafeDeleteSslContext => true,
                _ => true
            };
        }

        //
        // Used only by client SSL code, never returns null.
        //
        internal static string[] GetRequestCertificateAuthorities(SafeDeleteContext securityContext)
        {
            return securityContext switch
            {
                SafeDeleteNwContext nwContext => nwContext.AcceptableIssuers,
                SafeDeleteSslContext sslContext => GetRequestCertificateAuthorities(sslContext),
                _ => throw new ArgumentException("Invalid context type", nameof(securityContext))
            };
        }

        private static string[] GetRequestCertificateAuthorities(SafeDeleteSslContext securityContext)
        {
            SafeSslHandle sslContext = securityContext.SslContext;

            if (sslContext == null)
            {
                return Array.Empty<string>();
            }

            using (SafeCFArrayHandle dnArray = Interop.AppleCrypto.SslCopyCADistinguishedNames(sslContext))
            {
                if (dnArray.IsInvalid)
                {
                    return Array.Empty<string>();
                }

                long size = Interop.CoreFoundation.CFArrayGetCount(dnArray);

                if (size == 0)
                {
                    return Array.Empty<string>();
                }

                string[] distinguishedNames = new string[size];

                for (int i = 0; i < size; i++)
                {
                    IntPtr element = Interop.CoreFoundation.CFArrayGetValueAtIndex(dnArray, i);

                    using (SafeCFDataHandle cfData = new SafeCFDataHandle(element, ownsHandle: false))
                    {
                        bool addedRef = false;
                        try
                        {
                            cfData.DangerousAddRef(ref addedRef);

                            ReadOnlySpan<byte> dnData = Interop.CoreFoundation.CFDataDangerousGetSpan(cfData);
                            X500DistinguishedName dn = new X500DistinguishedName(dnData);
                            distinguishedNames[i] = dn.Name;
                        }
                        finally
                        {
                            if (addedRef)
                            {
                                cfData.DangerousRelease();
                            }
                        }
                    }
                }

                return distinguishedNames;
            }
        }

        private static X509Store OpenStore(StoreLocation storeLocation)
        {
            X509Store store = new X509Store(StoreName.My, storeLocation);
            store.Open(OpenFlags.ReadOnly);
            return store;
        }
    }
}
