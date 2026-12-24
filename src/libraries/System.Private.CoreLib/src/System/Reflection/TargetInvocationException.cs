// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;
using System.Runtime.Serialization;

namespace System.Reflection
{
    [Serializable]
    [TypeForwardedFrom("mscorlib, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089")]
    public sealed class TargetInvocationException : ApplicationException
    {
        // Used by the runtime and Marshal.GetExceptionForHR to create an exception for COR_E_TARGETINVOCATION.
        internal TargetInvocationException()
            : this(null)
        {
        }

        public TargetInvocationException(Exception? inner)
            : base(SR.Arg_TargetInvocationException, inner)
        {
            HResult = HResults.COR_E_TARGETINVOCATION;
        }

        public TargetInvocationException(string? message, Exception? inner)
            : base(message ?? SR.Arg_TargetInvocationException, inner)
        {
            HResult = HResults.COR_E_TARGETINVOCATION;
        }

        [Obsolete(Obsoletions.LegacyFormatterImplMessage, DiagnosticId = Obsoletions.LegacyFormatterImplDiagId, UrlFormat = Obsoletions.SharedUrlFormat)]
        private TargetInvocationException(SerializationInfo info, StreamingContext context)
            : base(info, context)
        {
        }
    }
}
