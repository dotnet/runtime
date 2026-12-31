using System;
using Mono.Linker.Tests.Cases.Expectations.Assertions;
using Mono.Linker.Tests.Cases.Expectations.Metadata;

namespace Mono.Linker.Tests.Cases.Attributes.OnlyKeepUsed
{
    /// <summary>
    /// [ContextStatic] controls context-local storage and must remain on a kept field.
    /// </summary>
    [SetupLinkerArgument("--used-attrs-only", "true")]
    public class ContextStaticIsPreservedOnField
    {
        [ContextStatic]
        [Kept]
        [KeptAttributeAttribute(typeof(ContextStaticAttribute))]
        public static int UsedField;

        public static void Main()
        {
            UsedField = 0;
        }
    }
}
