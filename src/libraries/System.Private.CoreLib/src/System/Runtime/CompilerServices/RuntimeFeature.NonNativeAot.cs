// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics.CodeAnalysis;

namespace System.Runtime.CompilerServices
{
    public static partial class RuntimeFeature
    {
        [FeatureSwitchDefinition("System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported")]
        public static bool IsDynamicCodeSupported
        {
            get;
        } = AppContext.TryGetSwitch("System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported", out bool isDynamicCodeSupported) ? isDynamicCodeSupported : true;

        [FeatureGuard(typeof(RequiresDynamicCodeAttribute))]
        public static bool IsDynamicCodeCompiled
        {
#if CORECLR && !FEATURE_DYNAMIC_CODE_COMPILED
            get => false;
#else
            get => IsDynamicCodeSupported;
#endif
        }
    }
}
