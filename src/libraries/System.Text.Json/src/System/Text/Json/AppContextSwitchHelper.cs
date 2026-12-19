// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics.CodeAnalysis;

namespace System.Text.Json
{
    internal static class AppContextSwitchHelper
    {
        public static bool IsSourceGenReflectionFallbackEnabled { get; } =
            AppContext.TryGetSwitch(
                switchName: "System.Text.Json.Serialization.EnableSourceGenReflectionFallback",
                isEnabled: out bool value)
            ? value : false;

        public static bool RespectNullableAnnotationsDefault { get; } =
            AppContext.TryGetSwitch(
                switchName: "System.Text.Json.Serialization.RespectNullableAnnotationsDefault",
                isEnabled: out bool value)
            ? value : false;

        public static bool RespectRequiredConstructorParametersDefault { get; } =
            AppContext.TryGetSwitch(
                switchName: "System.Text.Json.Serialization.RespectRequiredConstructorParametersDefault",
                isEnabled: out bool value)
            ? value : false;

#if NET11_0_OR_GREATER
        // When disabled, the reflection resolver doesn't register the BFloat16 and Decimal32/64/128 converters,
        // so trimming can remove those types and their formatting and parsing code.
        [FeatureSwitchDefinition("System.Text.Json.Serialization.Ieee754FloatingPointTypes.IsSupported")]
        public static bool IsIeee754FloatingPointTypeSupportEnabled { get; } =
            AppContext.TryGetSwitch(
                switchName: "System.Text.Json.Serialization.Ieee754FloatingPointTypes.IsSupported",
                isEnabled: out bool value)
            ? value : true;
#endif

#if NET12_0_OR_GREATER
        // When enabled, the reflection resolver finds the converters for the IEEE 754 types through a type map,
        // so trimming keeps a converter only when the app keeps the type it converts.
        // Requires a runtime and trimmer that scan the assembly defining the type map group; NativeAOT doesn't yet.
        [FeatureSwitchDefinition("System.Text.Json.Serialization.UseTypeMapForBuiltInConverters")]
        public static bool UseTypeMapForBuiltInConverters { get; } =
            AppContext.TryGetSwitch(
                switchName: "System.Text.Json.Serialization.UseTypeMapForBuiltInConverters",
                isEnabled: out bool value)
            ? value : false;
#endif
    }
}
