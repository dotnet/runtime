// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;

namespace Internal.TypeSystem
{
    // Keep the shipped ILVerification API and its virtual dispatch after the
    // shared type system switched to StaticBaseKind.
    public partial class FieldDesc
    {
        public bool HasGCStaticBase
        {
            get
            {
                Debug.Assert(IsStatic);
                return Context.ComputeHasGCStaticBase(this);
            }
        }
    }

    public partial class TypeSystemContext
    {
        protected internal virtual bool ComputeHasGCStaticBase(FieldDesc field) =>
            ComputeStaticBase(field).HasGCBase();
    }
}
