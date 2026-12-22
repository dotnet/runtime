// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Net.Security;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace System.Net
{
    internal static partial class UnmanagedCertificateContext
    {
        internal static void GetRemoteCertificatesFromStoreContext(IntPtr certContext, X509Certificate2Collection result)
        {
            if (certContext == IntPtr.Zero)
            {
                return;
            }

            Interop.Crypt32.CERT_CONTEXT context;
            // SAFETY: To be audited
            unsafe
            {
                context = *(Interop.Crypt32.CERT_CONTEXT*)certContext;
            }

            if (context.hCertStore != IntPtr.Zero)
            {
                Interop.Crypt32.CERT_CONTEXT* last = null;

                while (true)
                {
                    Interop.Crypt32.CERT_CONTEXT* next;
                    // SAFETY: To be audited
                    unsafe
                    {
                        next =
                            Interop.Crypt32.CertEnumCertificatesInStore(context.hCertStore, last);
                    }

                    if (next == null)
                    {
                        break;
                    }

                    if ((IntPtr)next != certContext)
                    {
                        X509Certificate2? cert;
                        // SAFETY: To be audited
                        unsafe
                        {
                            cert = new X509Certificate2(new IntPtr(next));
                        }
                        if (NetEventSource.Log.IsEnabled()) NetEventSource.Info(certContext, $"Adding remote certificate:{cert}");

                        result.Add(cert);
                    }

                    last = next;
                }
            }
        }
    }
}
