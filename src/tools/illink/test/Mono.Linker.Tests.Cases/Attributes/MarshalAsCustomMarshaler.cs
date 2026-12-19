using System.Runtime.InteropServices;
using Mono.Linker.Tests.Cases.Expectations.Assertions;

namespace Mono.Linker.Tests.Cases.Attributes
{
    [KeptModuleReference("lib")]
    class MarshalAsCustomMarshaler
    {
        static void Main()
        {
            KeepParamMarshal(null);
            KeepReturnParamMarshal();
            KeepInheritedParamMarshal(null);
            KeepInheritedGenericParamMarshal(null);
            KeepGenericParameterParamMarshal(null);
            var k = new KeepFieldMarshaler();
        }

        [Kept]
        class ParamMarshal
        {
            [Kept]
            public static ICustomMarshaler GetInstance(string s) => null;
        }

        [Kept]
        [DllImport("lib")]
        static extern void KeepParamMarshal([MarshalAs(UnmanagedType.CustomMarshaler, MarshalTypeRef = typeof(ParamMarshal))] string s);

        [Kept]
        class BaseMarshal
        {
            [Kept]
            private static ICustomMarshaler GetInstance(string s) => null;
        }

        [Kept]
        [KeptBaseType(typeof(BaseMarshal))]
        class InheritedMarshal : BaseMarshal { }

        [Kept]
        [DllImport("lib")]
        static extern void KeepInheritedParamMarshal([MarshalAs(UnmanagedType.CustomMarshaler, MarshalTypeRef = typeof(InheritedMarshal))] string s);

        [Kept]
        class GenericBaseMarshal<T>
        {
            [Kept]
            public static ICustomMarshaler GetInstance(string s) => null;
        }

        [Kept]
        [KeptBaseType(typeof(GenericBaseMarshal<InheritedGenericMarshal>))]
        class InheritedGenericMarshal : GenericBaseMarshal<InheritedGenericMarshal> { }

        [Kept]
        [DllImport("lib")]
        static extern void KeepInheritedGenericParamMarshal([MarshalAs(UnmanagedType.CustomMarshaler, MarshalTypeRef = typeof(InheritedGenericMarshal))] string s);

        [Kept]
        class GenericParameterBaseMarshal<T>
        {
            [Kept]
            public static ICustomMarshaler GetInstance(T s) => null;
        }

        [Kept]
        [KeptBaseType(typeof(GenericParameterBaseMarshal<string>))]
        class InheritedGenericParameterMarshal : GenericParameterBaseMarshal<string> { }

        [Kept]
        [DllImport("lib")]
        static extern void KeepGenericParameterParamMarshal([MarshalAs(UnmanagedType.CustomMarshaler, MarshalTypeRef = typeof(InheritedGenericParameterMarshal))] string s);

        [Kept]
        class RetParamMarshal
        {
            [Kept]
            public static ICustomMarshaler GetInstance(string s) => null;
        }

        [Kept]
        [DllImport("lib")]
        [return: MarshalAs(UnmanagedType.CustomMarshaler, MarshalTypeRef = typeof(RetParamMarshal))]
        static extern int KeepReturnParamMarshal();

        [Kept]
        class FieldMarshal
        {
            [Kept]
            public static ICustomMarshaler GetInstance(string s) => null;
        }

        [Kept]
        struct KeepFieldMarshaler
        {
            [Kept]
            [MarshalAs(UnmanagedType.CustomMarshaler, MarshalTypeRef = typeof(FieldMarshal))]
            int _f;
        }
    }
}
