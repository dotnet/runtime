using Mono.Linker.Tests.Cases.Expectations.Assertions;
using Mono.Linker.Tests.Cases.Expectations.Metadata;

namespace Mono.Linker.Tests.Cases.Substitutions
{
    [SetupLinkerSubstitutionFile("StubBodyUnsupported.xml")]
    [ExpectedWarning("IL2128", "TryGetValue", FileName = "StubBodyUnsupported.xml", SourceLine = 4, SourceColumn = 8)]
    [ExpectedWarning("IL2129", "Derived.Derived()", "Base", FileName = "StubBodyUnsupported.xml", SourceLine = 7, SourceColumn = 8)]
    public class StubBodyUnsupported
    {
        public static void Main()
        {
            TryGetValue(out _);
            _ = new Derived();
        }

        [Kept]
        static bool TryGetValue(out int value)
        {
            value = 42;
            return true;
        }

        [Kept]
        class Base
        {
            [Kept]
            public Base(int value) { }
        }

        [KeptBaseType(typeof(Base))]
        class Derived : Base
        {
            [Kept]
            public Derived() : base(17) { }
        }
    }
}
