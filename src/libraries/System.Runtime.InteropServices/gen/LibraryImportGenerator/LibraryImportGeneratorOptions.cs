// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.CodeAnalysis.Diagnostics;

namespace Microsoft.Interop
{
    internal sealed record LibraryImportGeneratorOptions(bool GenerateForwarders, bool UseMarshalType)
    {
        public LibraryImportGeneratorOptions(AnalyzerConfigOptions options)
            : this(options.GenerateForwarders(), options.UseMarshalType())
        {
        }
    }

    public static class OptionsHelper
    {
        public const string UseMarshalTypeOption = "build_property.LibraryImportGenerator_UseMarshalType";
        public const string GenerateForwardersOption = "build_property.LibraryImportGenerator_GenerateForwarders";

        /// <summary>
        /// The .editorconfig option that controls which P/Invokes the SYSLIB1054 analyzer suggests converting to LibraryImport.
        /// Supported values are <see cref="ConvertToLibraryImportScope_Always"/> (the default) and
        /// <see cref="ConvertToLibraryImportScope_WhenMarshallingRequired"/>.
        /// </summary>
        public const string ConvertToLibraryImportScopeOption = "dotnet_interop_convert_to_libraryimport";
        public const string ConvertToLibraryImportScope_Always = "always";
        public const string ConvertToLibraryImportScope_WhenMarshallingRequired = "when_marshalling_required";

        private static bool GetBoolOption(this AnalyzerConfigOptions options, string key)
        {
            return options.TryGetValue(key, out string? value)
                && bool.TryParse(value, out bool result)
                && result;
        }

        internal static bool UseMarshalType(this AnalyzerConfigOptions options) => options.GetBoolOption(UseMarshalTypeOption);

        internal static bool GenerateForwarders(this AnalyzerConfigOptions options) => options.GetBoolOption(GenerateForwardersOption);
    }
}
