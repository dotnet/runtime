// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace JSImportGenerator.Unit.Tests
{
    internal static class CodeSnippets
    {
        public static readonly string AllDefault = """
            //AllDefault
            using System;
            using System.Runtime.InteropServices.JavaScript;
            using System.Threading.Tasks;
            partial class Basic
            {
                [JSImport("DoesNotExist")]
                internal static partial void Relaxed(
                    string a1,
                    Exception ex,
                    bool ab, double a6, byte a2, char a3, short a4, float a5, IntPtr a7,
                    bool? nab, double? na6, byte? na2, char? na3, short? na4, float? na5, IntPtr? na7,
                    Task<string> ta1,
                    Task<Exception> tex,
                    Task<bool> tab,
                    Task<double> ta6,
                    Task<byte> ta2,
                    Task<char> ta3,
                    Task<short> ta4,
                    Task<float> ta5,
                    Task<IntPtr> ta7,
                    JSObject jso,
                    string[] aa1, byte[] aab, double[] aad, float[] aaf, int[] aai
                );
            }
            """;

        public static readonly string AllAnnotated = """
            //AllAnnotated
            using System;
            using System.Runtime.InteropServices.JavaScript;
            using System.Threading.Tasks;
            partial class Basic
            {
                [JSImport("DoesNotExist")]
                internal static partial void Annotated(
                    [JSMarshalAs<JSType.Any>] object a1,
                    [JSMarshalAs<JSType.Number>] long a2,
                    [JSMarshalAs<JSType.BigInt>] long a3,
                    [JSMarshalAs<JSType.Function>] Action a4,
                    [JSMarshalAs<JSType.Function<JSType.Number>>] Func<int> a5,
                    [JSMarshalAs<JSType.MemoryView>] Span<byte> a6,
                    [JSMarshalAs<JSType.MemoryView>] ArraySegment<byte> a7,
                    [JSMarshalAs<JSType.Promise<JSType.Any>>] Task<object> a8,
                    [JSMarshalAs<JSType.Array<JSType.Any>>] object[] a9,
                    [JSMarshalAs<JSType.Date>] DateTime a10,
                    [JSMarshalAs<JSType.Date>] DateTimeOffset a11,
                    [JSMarshalAs<JSType.Promise<JSType.Date>>] Task<DateTime> a12,
                    [JSMarshalAs<JSType.Promise<JSType.Date>>] Task<DateTimeOffset> a13,
                    [JSMarshalAs<JSType.Promise<JSType.Number>>] Task<long> a14,
                    [JSMarshalAs<JSType.Promise<JSType.BigInt>>] Task<long> a15,
                    [JSMarshalAs<JSType.MemoryView>] ArraySegment<float> a16
                );
            }
            """;

        public static readonly string AllAnnotatedExport = """
            //AllAnnotated
            using System;
            using System.Runtime.InteropServices.JavaScript;
            using System.Threading.Tasks;
            partial class Basic
            {
                [JSExport]
                internal static void AnnotatedExport(
                    [JSMarshalAs<JSType.Any>] object a1,
                    [JSMarshalAs<JSType.Number>] long a2,
                    [JSMarshalAs<JSType.BigInt>] long a3,
                    [JSMarshalAs<JSType.Function>] Action a4,
                    [JSMarshalAs<JSType.Function<JSType.Number>>] Func<int> a5,
                    [JSMarshalAs<JSType.MemoryView>] Span<byte> a6,
                    [JSMarshalAs<JSType.MemoryView>] ArraySegment<byte> a7,
                    [JSMarshalAs<JSType.Promise<JSType.Any>>] Task<object> a8,
                    [JSMarshalAs<JSType.Array<JSType.Any>>] object[] a9,
                    [JSMarshalAs<JSType.Date>] DateTime a10,
                    [JSMarshalAs<JSType.Date>] DateTimeOffset a11,
                    [JSMarshalAs<JSType.Promise<JSType.Date>>] Task<DateTime> a12,
                    [JSMarshalAs<JSType.Promise<JSType.Date>>] Task<DateTimeOffset> a13,
                    [JSMarshalAs<JSType.Promise<JSType.Number>>] Task<long> a14,
                    [JSMarshalAs<JSType.Promise<JSType.BigInt>>] Task<long> a15,
                    [JSMarshalAs<JSType.MemoryView>] ArraySegment<float> a16
                )
                {}
            }
            """;

        public static readonly string AllMissing = """
            //AllMissing
            using System;
            using System.Runtime.InteropServices.JavaScript;
            using System.Threading.Tasks;
            partial class Basic
            {
                [JSImport("DoesNotExist")]
                internal static partial void Missing(
                    object a1,
                    long a2,
                    long a3,
                    Action a4,
                    Func<int> a5,
                    Span<byte> a6,
                    ArraySegment<byte> a7,
                    Task<object> a8,
                    object[] a9,
                    DateTime a10,
                    DateTimeOffset a11,
                    Task<DateTime> a12,
                    Task<DateTimeOffset> a13,
                    Task<long> a14,
                    Task<long> a15,
                    ArraySegment<float> a16
                );
            }
            """;

        public static readonly string InOutRef = """
            //InOutRef
            using System;
            using System.Runtime.InteropServices.JavaScript;
            using System.Threading.Tasks;
            partial class Basic
            {
                [JSImport("DoesNotExist")]
                internal static partial void InOutRef(
                    out int a1,
                    in int a2,
                    ref int a3
                );
            }
            """;

        // A parameter with an in, out or ref modifier, or an [In] or [Out] attribute, is not supported, whatever its type is.
        // The messages are pinned in Fails.ValidateInOutRefParameters.
        public static readonly string InOutRefParametersToFail = """
            using System;
            using System.Runtime.InteropServices;
            using System.Runtime.InteropServices.JavaScript;
            using System.Threading.Tasks;

            struct SomeStruct { }

            partial class Basic
            {
                [JSImport("DoesNotExist")]
                internal static partial void Hidden(ref long a1, ref SomeStruct a2, out Task<Task<int>> a3, [In] int[] a4, [Out] int[] a5);

                [JSImport("DoesNotExist")]
                internal static partial void Mixed(ref int b1, long b2, int b3);

                [JSExport]
                internal static void Exported(ref int e1, long e2) { }
            }
            """;

        // Methods whose declaration cannot be generated, next to one that can. The messages and locations are pinned in Fails.ValidateInvalidDeclarations.
        public static readonly string InvalidDeclarationsToFail = """
            using System;
            using System.Runtime.InteropServices.JavaScript;
            using System.Threading.Tasks;

            partial class Basic
            {
                static int s_value;

                [JSImport("DoesNotExist")]
                internal static partial void ImportGeneric<T>(int a1);

                [JSImport("DoesNotExist")]
                internal partial void ImportInstance(int a1);

                [JSImport("DoesNotExist")]
                internal static void ImportWithBody(int a1) { }

                [JSImport("DoesNotExist")]
                internal static partial ref int ImportRefReturn(int a1);

                [JSImport("DoesNotExist")]
                internal static partial ref readonly int ImportRefReadonlyReturn(int a1);

                [JSImport("DoesNotExist")]
                internal static partial void ImportValid(int a1);

                [JSExport]
                internal static void ExportGeneric<T>(int e1) { }

                [JSExport]
                internal void ExportInstance(int e1) { }

                [JSExport]
                internal static partial void ExportPartial(int e1);

                [JSExport]
                internal static ref int ExportRefReturn(int e1) => ref s_value;

                [JSExport]
                internal static void ExportValid(int e1) { }

                [JSImport("DoesNotExist")]
                internal static partial void ImportGenericAndLong<T>(long a1);

                [JSImport("DoesNotExist")]
                internal static partial ref int ImportGenericRefReturn<T>(int a1);

                // an annotation that is not made of JSTypes, and a parameter that cannot be marshaled, in a method whose declaration is invalid
                [JSImport("DoesNotExist")]
                internal static partial void ImportGenericMalformed<T>([JSMarshalAs<int>] int a2);

                [JSImport("DoesNotExist")]
                internal static partial ref int ImportRefReturnUnsupported(object a3);

                partial class Inner
                {
                    [JSImport("DoesNotExist")]
                    internal static partial void ImportInNestedPartial(int a1);
                }
            }

            class NotPartial
            {
                [JSImport("DoesNotExist")]
                internal static partial void ImportInNotPartial(int a1);

                [JSExport]
                internal static void ExportInNotPartial(int e1) { }
            }

            partial class OuterOfNotPartial
            {
                class NotPartialInner
                {
                    [JSImport("DoesNotExist")]
                    internal static partial void ImportInNotPartialInner(int a1);
                }
            }
            """;

        // JSImport attributes whose arguments cannot be read, next to ones that can. The messages and locations are pinned in Fails.ValidateUnreadableImportAttributes.
        public static readonly string UnreadableImportAttributesToFail = """
            using System.Runtime.InteropServices.JavaScript;

            partial class Basic
            {
                [JSImport]
                internal static partial void ImportWithoutName(int a1);

                [JSImport(null)]
                internal static partial void ImportNullName(int a1);

                [JSImport(null, "module")]
                internal static partial void ImportNullNameInModule(int a1);

                [JSImport(42)]
                internal static partial void ImportNumberAsName(int a1);

                [JSImport(DoesNotExist)]
                internal static partial void ImportUndefinedName(int a1);

                [JSImport("name", 42)]
                internal static partial void ImportNumberAsModule(int a1);

                // the declaration and a parameter fail as well
                [JSImport(null)]
                internal static partial void ImportGenericNullName<T>(object a2);

                [JSImport("name", null)]
                internal static partial void ImportNullModule(int a1);

                [JSImport("name")]
                internal static partial void ImportValid(int a1);
            }
            """;

        // Methods with both attributes, next to methods with one. The messages and locations are pinned in Fails.ValidateImportAndExportOnOneMethod.
        public static readonly string ImportAndExportToFail = """
            using System.Runtime.InteropServices.JavaScript;

            partial class Basic
            {
                [JSImport("name")]
                [JSExport]
                internal static partial int BothAsImport(int a1);

                [JSImport("name")]
                [JSExport]
                internal static int BothAsExport(int a1) => a1;

                // fits neither
                [JSImport("name")]
                [JSExport]
                internal int BothAsInstance(int a1) => a1;

                // the attribute and a parameter fail as well
                [JSImport(null)]
                [JSExport]
                internal static int BothWithOtherFailures(object a2) => 0;

                [JSImport("name")]
                internal static partial int ImportValid(int a1);

                [JSExport]
                internal static int ExportValid(int a1) => a1;
            }

            class NotPartial
            {
                [JSImport("name")]
                [JSExport]
                internal static int BothInNotPartial(int a1) => a1;
            }
            """;

        public static readonly string AllUnsupported = """
            //AllUnsupported
            using System;
            using System.Runtime.InteropServices.JavaScript;
            using System.Threading.Tasks;
            partial class Basic
            {
                [JSImport("DoesNotExist")]
                internal static partial void Missing(
                    Func<Action> a1,
                    Func<int,int,int,int,int> a2,
                    Span<char> a3,
                    ArraySegment<char> a4,
                    Task<object[]> a5,
                    ulong a6,
                    sbyte a7,
                    ushort a8,
                    uint a9
                );
            }
            """;


        public static readonly string TrivialClassDeclarations = """
            //TrivialClassDeclarations
            using System.Runtime.InteropServices.JavaScript;
            partial class Basic
            {
                [JSImportAttribute("DoesNotExist")]
                public static partial void Import1();

                [JSImport("DoesNotExist")]
                public static partial void Import2();

                [System.Runtime.InteropServices.JavaScript.JSImportAttribute("DoesNotExist")]
                public static partial void Import3();

                [System.Runtime.InteropServices.JavaScript.JSImport("DoesNotExist")]
                public static partial void Import4();

                [JSExportAttribute()]
                public static void Export1(){}

                [JSExport()]
                public static void Export2(){}

                [System.Runtime.InteropServices.JavaScript.JSExportAttribute]
                public static void Export3(){}

                [System.Runtime.InteropServices.JavaScript.JSExport]
                public static void Export4(){}

            }
            """;

        public static readonly string TaskAndDelegateSignatures = """
            using System;
            using System.Runtime.InteropServices.JavaScript;
            using System.Threading.Tasks;

            public partial class Callbacks
            {
                [JSImport("task")]
                public static partial Task ImportTask(Task value);

                [JSExport]
                public static Task ExportTask(Task value) => value;

                [JSImport("taskResult")]
                public static partial Task<IntPtr> ImportTaskResult(Task<IntPtr> value);

                [JSExport]
                public static Task<IntPtr> ExportTaskResult(Task<IntPtr> value) => value;

                [JSImport("action")]
                [return: JSMarshalAs<JSType.Function<JSType.Number, JSType.String, JSType.BigInt>>]
                public static partial Action<int, string, long> ImportAction(
                    [JSMarshalAs<JSType.Function<JSType.Number, JSType.String, JSType.BigInt>>] Action<int, string, long> value);

                [JSExport]
                [return: JSMarshalAs<JSType.Function<JSType.Number, JSType.String, JSType.BigInt>>]
                public static Action<int, string, long> ExportAction(
                    [JSMarshalAs<JSType.Function<JSType.Number, JSType.String, JSType.BigInt>>] Action<int, string, long> value) => value;

                [JSImport("function")]
                [return: JSMarshalAs<JSType.Function<JSType.Number, JSType.String, JSType.BigInt, JSType.Number>>]
                public static partial Func<int, string, long, int> ImportFunction(
                    [JSMarshalAs<JSType.Function<JSType.Number, JSType.String, JSType.BigInt, JSType.Number>>] Func<int, string, long, int> value);

                [JSExport]
                [return: JSMarshalAs<JSType.Function<JSType.Number, JSType.String, JSType.BigInt, JSType.Number>>]
                public static Func<int, string, long, int> ExportFunction(
                    [JSMarshalAs<JSType.Function<JSType.Number, JSType.String, JSType.BigInt, JSType.Number>>] Func<int, string, long, int> value) => value;
            }
            """;

        public static readonly string NestedTaskAndDelegateSignatures = """
            using System;
            using System.Runtime.InteropServices.JavaScript;
            using System.Threading.Tasks;

            public partial class Nested
            {
                [JSImport("taskOfArray")]
                [return: JSMarshalAs<JSType.Promise<JSType.Array<JSType.Number>>>]
                public static partial Task<int[]> ImportTaskOfArray(
                    [JSMarshalAs<JSType.Promise<JSType.Array<JSType.String>>>] Task<string[]> value);

                [JSExport]
                [return: JSMarshalAs<JSType.Promise<JSType.Array<JSType.Number>>>]
                public static Task<double[]> ExportTaskOfArray(
                    [JSMarshalAs<JSType.Promise<JSType.Array<JSType.Any>>>] Task<object[]> value) => throw null;

                [JSImport("taskOfAction")]
                [return: JSMarshalAs<JSType.Promise<JSType.Function<JSType.Number, JSType.BigInt>>>]
                public static partial Task<Action<int, long>> ImportTaskOfAction(
                    [JSMarshalAs<JSType.Promise<JSType.Function>>] Task<Action> value);

                [JSExport]
                [return: JSMarshalAs<JSType.Promise<JSType.Function<JSType.String, JSType.Number>>>]
                public static Task<Func<string, int>> ExportTaskOfFunc(
                    [JSMarshalAs<JSType.Promise<JSType.Function<JSType.Object>>>] Task<Func<JSObject>> value) => throw null;

                [JSImport("delegateOfTask")]
                [return: JSMarshalAs<JSType.Function<JSType.Promise<JSType.Void>>>]
                public static partial Func<Task> ImportFuncOfTask(
                    [JSMarshalAs<JSType.Function<JSType.Promise<JSType.Number>, JSType.String>>] Action<Task<int>, string> value);

                [JSExport]
                [return: JSMarshalAs<JSType.Function<JSType.Number, JSType.Promise<JSType.BigInt>>>]
                public static Func<int, Task<long>> ExportFuncOfTask(
                    [JSMarshalAs<JSType.Function<JSType.Promise<JSType.String>>>] Action<Task<string>> value) => throw null;

                // the nested shapes compose
                [JSImport("taskOfAsyncCallback")]
                [return: JSMarshalAs<JSType.Promise<JSType.Function<JSType.Promise<JSType.Number>>>>]
                public static partial Task<Func<Task<int>>> ImportTaskOfAsyncCallback(
                    [JSMarshalAs<JSType.Promise<JSType.Function<JSType.Promise<JSType.String>>>>] Task<Action<Task<string>>> value);

                [JSExport]
                [return: JSMarshalAs<JSType.Promise<JSType.Function<JSType.Promise<JSType.Number>>>>]
                public static Task<Func<Task<int>>> ExportTaskOfAsyncCallback(
                    [JSMarshalAs<JSType.Function<JSType.Promise<JSType.Array<JSType.Number>>>>] Func<Task<int[]>> value) => throw null;

                [JSImport("asyncCallbackOfDelegate")]
                [return: JSMarshalAs<JSType.Function<JSType.Promise<JSType.Function<JSType.Number>>>>]
                public static partial Func<Task<Action<int>>> ImportAsyncCallbackOfDelegate(
                    [JSMarshalAs<JSType.Function<JSType.Promise<JSType.Function<JSType.Promise<JSType.Number>>>>>] Func<Task<Func<Task<int>>>> value);

                [JSImport("taskOfNullable")]
                [return: JSMarshalAs<JSType.Promise<JSType.BigInt>>]
                public static partial Task<long?> ImportTaskOfNullable(
                    [JSMarshalAs<JSType.Promise<JSType.Date>>] Task<DateTime?> value);

                [JSExport]
                [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
                public static Task<int?> ExportTaskOfNullable(
                    [JSMarshalAs<JSType.Function<JSType.Number, JSType.Boolean>>] Func<double?, bool?> value) => throw null;

                [JSImport("delegateOfNullable")]
                [return: JSMarshalAs<JSType.Function<JSType.Number, JSType.Promise<JSType.Number>>>]
                public static partial Func<int?, Task<int?>> ImportDelegateOfNullable(
                    [JSMarshalAs<JSType.Function<JSType.BigInt, JSType.String>>] Action<long?, char?> value);

                [JSExport]
                [return: JSMarshalAs<JSType.Function<JSType.Date>>]
                public static Action<DateTimeOffset?> ExportDelegateOfNullable(
                    [JSMarshalAs<JSType.Promise<JSType.Function<JSType.Number>>>] Task<Action<byte?>> value) => throw null;
            }
            """;

        // Arrays, ArraySegments, delegates and Tasks composed in every position: an array or a delegate as the argument or result of a delegate,
        // an ArraySegment as a Task result or a delegate argument or result, and trees that mix them, import and export.
        public static readonly string ComposedTypeSignatures = """
            using System;
            using System.Runtime.InteropServices.JavaScript;
            using System.Threading.Tasks;

            public partial class Composed
            {
                [JSImport("arraysInDelegates")]
                [return: JSMarshalAs<JSType.Function<JSType.Array<JSType.Number>, JSType.Array<JSType.String>>>]
                public static partial Func<int[], string[]> ImportArraysInDelegates(
                    [JSMarshalAs<JSType.Function<JSType.Array<JSType.Number>>>] Action<double[]> action,
                    [JSMarshalAs<JSType.Function<JSType.Array<JSType.Any>>>] Func<object[]> func);

                [JSExport]
                [return: JSMarshalAs<JSType.Function<JSType.Array<JSType.Object>>>]
                public static Func<JSObject[]> ExportArraysInDelegates(
                    [JSMarshalAs<JSType.Function<JSType.Array<JSType.Number>, JSType.Array<JSType.Number>>>] Func<byte[], float[]> value) => throw null;

                [JSImport("delegatesInDelegates")]
                [return: JSMarshalAs<JSType.Function<JSType.Function<JSType.Number>>>]
                public static partial Action<Action<int>> ImportDelegatesInDelegates(
                    [JSMarshalAs<JSType.Function<JSType.Function<JSType.Number>>>] Func<Func<int>> result,
                    [JSMarshalAs<JSType.Function<JSType.Function<JSType.Number, JSType.Number>, JSType.Number>>] Func<Func<int, int>, int> argument);

                [JSExport]
                [return: JSMarshalAs<JSType.Function<JSType.Function, JSType.Function<JSType.String>>>]
                public static Func<Action, Action<string>> ExportDelegatesInDelegates(
                    [JSMarshalAs<JSType.Function<JSType.Function<JSType.Function<JSType.Number>>>>] Func<Func<Func<int>>> value) => throw null;

                [JSImport("segments")]
                [return: JSMarshalAs<JSType.Promise<JSType.MemoryView>>]
                public static partial Task<ArraySegment<byte>> ImportSegments(
                    [JSMarshalAs<JSType.Promise<JSType.MemoryView>>] Task<ArraySegment<int>> task,
                    [JSMarshalAs<JSType.Function<JSType.MemoryView>>] Action<ArraySegment<double>> action,
                    [JSMarshalAs<JSType.Function<JSType.MemoryView>>] Func<ArraySegment<float>> func);

                [JSExport]
                [return: JSMarshalAs<JSType.Function<JSType.MemoryView>>]
                public static Func<ArraySegment<byte>> ExportSegments(
                    [JSMarshalAs<JSType.Promise<JSType.MemoryView>>] Task<ArraySegment<double>> value) => throw null;

                [JSImport("trees")]
                [return: JSMarshalAs<JSType.Promise<JSType.Function<JSType.Promise<JSType.Array<JSType.Number>>>>>]
                public static partial Task<Func<Task<int[]>>> ImportTrees(
                    [JSMarshalAs<JSType.Function<JSType.Function<JSType.Array<JSType.Number>>, JSType.Promise<JSType.Array<JSType.Number>>>>] Func<Action<int[]>, Task<int[]>> a1,
                    [JSMarshalAs<JSType.Function<JSType.Function<JSType.Promise<JSType.MemoryView>>, JSType.Promise<JSType.Number>>>] Func<Func<Task<ArraySegment<byte>>>, Task<int>> a2,
                    [JSMarshalAs<JSType.Promise<JSType.Function<JSType.MemoryView>>>] Task<Action<ArraySegment<byte>>> a3,
                    [JSMarshalAs<JSType.Function<JSType.Function<JSType.Function<JSType.Array<JSType.Number>>>>>] Func<Func<Func<int[]>>> a4);

                [JSExport]
                [return: JSMarshalAs<JSType.Function<JSType.Promise<JSType.Function<JSType.Array<JSType.String>, JSType.Promise<JSType.MemoryView>>>>>]
                public static Func<Task<Func<string[], Task<ArraySegment<byte>>>>> ExportTrees(
                    [JSMarshalAs<JSType.Promise<JSType.Function<JSType.Function<JSType.Number>>>>] Task<Func<Func<int>>> value) => throw null;
            }
            """;

        // annotations that don't compile, which the generator still sees while the code is being typed
        public static readonly string MalformedAnnotations = """
            using System;
            using System.Runtime.InteropServices.JavaScript;
            using System.Threading.Tasks;

            public partial class Malformed
            {
                [JSImport("malformed")]
                public static partial void Import1(
                    // a C# type where a JS type belongs (CS0311): string is not JSType.String
                    [JSMarshalAs<JSType.Promise<JSType.Array<string>>>] Task<string[]> a1,
                    // a C# type that is not a named type (CS0311)
                    [JSMarshalAs<JSType.Promise<int[]>>] Task<int> a2,
                    // a type that doesn't exist (CS0246), with the name of a JS type
                    [JSMarshalAs<JSType.Promise<JSType.Function<Date>>>] Task<Action<DateTime>> a3,
                    // a C# type where a JS type belongs, at the top (CS0311)
                    [JSMarshalAs<int>] int a4,
                    // valid
                    [JSMarshalAs<JSType.Promise<JSType.Array<JSType.String>>>] Task<string[]> a5);

                [JSImport("valid")]
                public static partial int Import2(int a1);

                [JSImport("malformed")]
                [return: JSMarshalAs<int>]
                public static partial int Import3();

                [JSExport]
                public static void Export1([JSMarshalAs<int>] int e1) { }

                // next to a parameter that fails for another reason
                [JSImport("malformed")]
                public static partial void Import4([JSMarshalAs<int>] int b1, object b2);

                // inside a function and inside an array
                [JSImport("malformed")]
                public static partial void Import5(
                    [JSMarshalAs<JSType.Function<int>>] Action<int> c1,
                    [JSMarshalAs<JSType.Array<int>>] int[] c2);
            }
            """;

        public static readonly string NestedTaskAndDelegateSignaturesToFail = """
            using System;
            using System.Runtime.InteropServices.JavaScript;
            using System.Threading.Tasks;

            partial class Basic
            {
                [JSImport("DoesNotExist")]
                internal static partial void Nested(
                    Task<int[]> a1,
                    Func<Task<int>> a2,
                    [JSMarshalAs<JSType.Promise<JSType.Any>>] Task<int[]> a3,
                    [JSMarshalAs<JSType.Promise<JSType.Array<JSType.Number>>>] Task<long[]> a4,
                    [JSMarshalAs<JSType.Promise<JSType.Function<JSType.Promise<JSType.String>>>>] Task<Func<Task<int>>> a5,
                    [JSMarshalAs<JSType.Promise<JSType.Function<JSType.Promise<JSType.Promise<JSType.Number>>>>>] Task<Func<Task<Task<int>>>> a6,
                    [JSMarshalAs<JSType.Function<JSType.Promise<JSType.Number>, JSType.Number>>] Action<Task<int>> a7,
                    [JSMarshalAs<JSType.Function<JSType.Promise<JSType.Number>>>] Action<Task<DateTime>> a8,
                    [JSMarshalAs<JSType.Promise<JSType.Function<JSType.Number>>>] Task<Action<DateTime>> a9,
                    [JSMarshalAs<JSType.Promise<JSType.Promise<JSType.Number>>>] Task<Task<int>> a10,
                    Task<int?> a14,
                    [JSMarshalAs<JSType.Function<JSType.String>>] Action<int?> a15,
                    [JSMarshalAs<JSType.Promise<JSType.Function>>] Task<Func<Task<int>>> a16,
                    [JSMarshalAs<JSType.Promise<JSType.Number>>] Task<DateTime?> a17,
                    [JSMarshalAs<JSType.Promise<JSType.Number>>] Task<Guid?> a18);
            }
            """;

        // One parameter per rule where the annotation of a type with children is resolved differently from the same annotation on a type without.
        // The messages are pinned in Fails.ValidateResolutionRules.
        public static readonly string ResolutionRulesToFail = """
            using System;
            using System.Runtime.InteropServices.JavaScript;
            using System.Threading.Tasks;

            partial class Basic
            {
                [JSImport("DoesNotExist")]
                internal static partial void Rules(
                    [JSMarshalAs<JSType.Discard>] int a1,
                    [JSMarshalAs<JSType.Discard>] int[] a2,
                    [JSMarshalAs<JSType.Discard>] Task<int> a3,
                    [JSMarshalAs<JSType.Discard>] int? a4,
                    [JSMarshalAs<JSType.Discard>] Func<int> a5,
                    [JSMarshalAs<JSType.Discard>] Span<byte> a6,
                    [JSMarshalAs<JSType.Array<JSType.Discard>>] int[] a7,
                    [JSMarshalAs<JSType.Promise<JSType.Discard>>] Task<int> a8,
                    [JSMarshalAs<JSType.Discard>] Task<int[]> a9,
                    [JSMarshalAs<JSType.Discard>] Func<Task<int>> a10,
                    long[] a11,
                    object[] a12,
                    Span<long> a13,
                    [JSMarshalAs<JSType.MemoryView>] Span<long> a14,
                    [JSMarshalAs<JSType.Function<JSType.Number, JSType.Number, JSType.Number, JSType.Number>>] Action<int, int, int, int> a15,
                    [JSMarshalAs<JSType.Function<JSType.Number, JSType.Number, JSType.Number, JSType.Number>>] Func<int, int, int, int, int> a16,
                    [JSMarshalAs<JSType.Function<JSType.Number, JSType.Number>>] Func<int> a17,
                    [JSMarshalAs<JSType.Promise<JSType.Number>>] Task a18,
                    [JSMarshalAs<JSType.Function<JSType.Number>>] Task<int> a19,
                    Task<long> a20,
                    [JSMarshalAs<JSType.Promise<JSType.Void>>] Task<int> a21,
                    [JSMarshalAs<JSType.Array<JSType.Number>>] long[] a22,
                    [JSMarshalAs<JSType.Number>] Task<int> a23,
                    [JSMarshalAs<JSType.String>] double a24,
                    [JSMarshalAs<JSType.Number>] decimal a25,
                    [JSMarshalAs<JSType.String>] int[] a26,
                    [JSMarshalAs<JSType.Number>] Span<byte> a27);
            }
            """;

        // One method for each kind of element that cannot be marshaled, as an import and as an export, next to a method that can. None of them is generated.
        // They are pinned in Fails.ValidateFailedMethodsAreNotGenerated.
        public static readonly string FailingElementsToSkip = """
            using System;
            using System.Runtime.InteropServices.JavaScript;
            using System.Threading.Tasks;

            struct SomeStruct { }

            partial class Imports
            {
                [JSImport("x")] internal static partial void UnsupportedParameter(SomeStruct a1);
                [JSImport("x")] internal static partial void NeedsAnnotation(object a1);
                [JSImport("x")] internal static partial void WrongAnnotation([JSMarshalAs<JSType.String>] double a1);
                [JSImport("x")] internal static partial void DiscardOfNonVoid([JSMarshalAs<JSType.Discard>] int a1);
                [JSImport("x")] internal static partial void RefParameter(ref int a1);
                [JSImport("x")] internal static partial void OutParameter(out int a1);
                [JSImport("x")] internal static partial void InAttribute([System.Runtime.InteropServices.In] int a1);
                [JSImport("x")] internal static partial void DelegateWrongAnnotation([JSMarshalAs<JSType.Function<JSType.String>>] Action<long> a1);
                [JSImport("x")] internal static partial void NestedUnsupported(Task<long[]> a1);
                [JSImport("x")] internal static partial object ReturnNeedsAnnotation();
                [JSImport("x")] [return: JSMarshalAs<JSType.String>] internal static partial double ReturnWrongAnnotation();
                [JSImport("x")] internal static partial SomeStruct ReturnUnsupported();
                [JSImport("x")] internal static partial int Valid(int a1);
            }

            partial class Exports
            {
                [JSExport] internal static void ExportUnsupportedParameter(SomeStruct e1) { }
                [JSExport] internal static void ExportNeedsAnnotation(object e1) { }
                [JSExport] internal static void ExportRefParameter(ref int e1) { }
                [JSExport] internal static object ExportReturnNeedsAnnotation() => null;
                [JSExport] internal static int ExportValid(int e1) => e1;
            }
            """;

        // The failures of a bad annotation, a nested type and a Discard in the positions the other snippets do not use: the return value and the export.
        // The messages are pinned in Fails.ValidatePositions.
        public static readonly string PositionsToFail = """
            using System;
            using System.Runtime.InteropServices.JavaScript;
            using System.Threading.Tasks;

            partial class Basic
            {
                [JSImport("DoesNotExist")]
                [return: JSMarshalAs<JSType.String>]
                internal static partial double ImportReturnMismatch();

                [JSExport]
                [return: JSMarshalAs<JSType.String>]
                internal static double ExportReturnMismatch() => 0;

                [JSExport]
                internal static void ExportArgumentMismatch([JSMarshalAs<JSType.String>] double e1) { }

                [JSImport("DoesNotExist")]
                internal static partial Task<long[]> ImportReturnNested();

                [JSExport]
                internal static Task<long[]> ExportReturnNested() => throw null;

                [JSExport]
                internal static void ExportArgumentNested(Task<long[]> e2) { }

                [JSImport("DoesNotExist")]
                [return: JSMarshalAs<JSType.Discard>]
                internal static partial int ImportReturnDiscard();

                [JSExport]
                internal static void ExportArgumentDiscard([JSMarshalAs<JSType.Discard>] int e3) { }
            }
            """;

        // A delegate whose argument or result cannot be bound must not resolve: the failure is the delegate's.
        // The messages are pinned in Fails.ValidateDelegateBindingFailures.
        public static readonly string DelegateBindingToFail = """
            using System;
            using System.Runtime.InteropServices.JavaScript;
            using System.Threading.Tasks;

            partial class Basic
            {
                [JSImport("DoesNotExist")]
                internal static partial void Delegates(
                    [JSMarshalAs<JSType.Function<JSType.String>>] Action<long> a1,
                    [JSMarshalAs<JSType.Function<JSType.Number, JSType.String>>] Func<int, long> a2,
                    [JSMarshalAs<JSType.Function<JSType.String, JSType.Number>>] Func<long, int> a3,
                    [JSMarshalAs<JSType.Function<JSType.Discard>>] Action<int> a4,
                    [JSMarshalAs<JSType.Function<JSType.Number>>] Action<DateTime> a5,
                    [JSMarshalAs<JSType.Promise<JSType.Function<JSType.Number, JSType.String>>>] Task<Func<int, long>> a6,
                    [JSMarshalAs<JSType.Function<JSType.Number>>] Action<bool> a9,
                    [JSMarshalAs<JSType.Function<JSType.Number, JSType.Number>>] Func<int, bool> a10,
                    Func<int, long> a11);

                [JSImport("DoesNotExist")]
                [return: JSMarshalAs<JSType.Function<JSType.String>>]
                internal static partial Action<long> ReturnedDelegate();

                [JSExport]
                internal static void ExportedDelegate([JSMarshalAs<JSType.Function<JSType.String>>] Action<long> e1) { }

                [JSImport("DoesNotExist")]
                internal static partial void Controls(
                    [JSMarshalAs<JSType.Function<JSType.Number, JSType.Number>>] Func<int, long> a7,
                    [JSMarshalAs<JSType.Function<JSType.String>>] Action<string> a8);
            }
            """;

        // A type the generator cannot describe is reported with its reason where a parent takes it as a simple type, and without one where it is the shape that is not supported.
        // The messages are pinned in Fails.ValidateInvalidTypeRules.
        public static readonly string InvalidTypeRulesToFail = """
            using System;
            using System.Runtime.InteropServices.JavaScript;
            using System.Threading.Tasks;

            struct SomeStruct { }

            partial class Basic
            {
                [JSImport("DoesNotExist")]
                internal static partial void Invalid(
                    SomeStruct a1,
                    SomeStruct[] a2,
                    Span<SomeStruct> a3,
                    SomeStruct? a4,
                    [JSMarshalAs<JSType.Promise<JSType.Number>>] Task<SomeStruct> a5,
                    [JSMarshalAs<JSType.Function<JSType.Number>>] Func<SomeStruct> a6,
                    [JSMarshalAs<JSType.Function<JSType.Number>>] Action<SomeStruct> a7,
                    ArraySegment<SomeStruct> a8,
                    [JSMarshalAs<JSType.Discard>] SomeStruct[] a9,
                    [JSMarshalAs<JSType.Promise<JSType.Discard>>] Task<SomeStruct> a10,
                    [JSMarshalAs<JSType.Function<JSType.Discard>>] Action<SomeStruct> a11,
                    [JSMarshalAs<JSType.Promise<JSType.Array<JSType.Number>>>] Task<SomeStruct[]> a12);

                [JSImport("DoesNotExist")]
                internal static partial void Structure(
                    int[][] b1,
                    [JSMarshalAs<JSType.Promise<JSType.Array<JSType.Array<JSType.Number>>>>] Task<int[][]> b2,
                    Task<Task<int>> b3,
                    [JSMarshalAs<JSType.Function<JSType.MemoryView>>] Func<Span<int>> b4,
                    Span<int[]> b5,
                    [JSMarshalAs<JSType.Promise<JSType.MemoryView>>] Task<ArraySegment<int[]>> b6,
                    [JSMarshalAs<JSType.Promise<JSType.Function<JSType.MemoryView>>>] Task<Func<Span<int>>> b7,
                    [JSMarshalAs<JSType.Function<JSType.Promise<JSType.Promise<JSType.Number>>>>] Func<Task<Task<int>>> b8,
                    [JSMarshalAs<JSType.Promise<JSType.Array<JSType.Number>>>] Task<int[][]> b9,
                    [JSMarshalAs<JSType.Function<JSType.MemoryView>>] Action<Span<int>> b10,
                    [JSMarshalAs<JSType.Function<JSType.Promise<JSType.Function<JSType.MemoryView>>>>] Action<Task<Action<Span<int>>>> b11);

                // nothing in these can be marshaled, so annotating them cannot help and they are unsupported, not a request to annotate
                [JSImport("DoesNotExist")]
                internal static partial void Hopeless(
                    Task<long[]> c1,
                    Func<decimal> c2,
                    Func<Task<Task<int>>> c3);
            }
            """;

        // A method that takes a Span cannot return a Task: the view is only valid during the call and the Task completes later.
        // The messages are pinned in Fails.ValidateSpanAndTaskMixing.
        public static readonly string SpanAndTaskMixingToFail = """
            using System;
            using System.Runtime.InteropServices.JavaScript;
            using System.Threading.Tasks;

            partial class Basic
            {
                [JSImport("DoesNotExist")]
                internal static partial Task AnnotatedSpan([JSMarshalAs<JSType.MemoryView>] Span<byte> m1);

                [JSImport("DoesNotExist")]
                internal static partial Task UnannotatedSpan(Span<int> m2);

                [JSImport("DoesNotExist")]
                internal static partial Task<int> UndescribedSpan(Span<int[]> m3);

                [JSImport("DoesNotExist")]
                internal static partial Task ByRefSpan([JSMarshalAs<JSType.MemoryView>] ref Span<byte> m4);

                [JSImport("DoesNotExist")]
                internal static partial Task<int> SpanWithOtherParameter([JSMarshalAs<JSType.MemoryView>] Span<byte> m5, int other);

                [JSImport("DoesNotExist")]
                internal static partial Task<int> SegmentWithTask([JSMarshalAs<JSType.MemoryView>] ArraySegment<byte> m6);

                [JSImport("DoesNotExist")]
                internal static partial void SpanWithoutTask([JSMarshalAs<JSType.MemoryView>] Span<byte> m7);

                [JSImport("DoesNotExist")]
                internal static partial Task TaskWithoutSpan(int m8);

                [JSImport("DoesNotExist")]
                internal static partial Task SpanWithUnsupported([JSMarshalAs<JSType.MemoryView>] Span<byte> m10, object other);

                [JSExport]
                internal static Task ExportedSpan([JSMarshalAs<JSType.MemoryView>] Span<byte> m9) => Task.CompletedTask;
            }
            """;

        public static readonly string ComposedNestedTypesOutput = """
            using System;
            using System.Runtime.InteropServices.JavaScript;
            using System.Threading.Tasks;

            partial class Basic
            {
                [JSImport("DoesNotExist")]
                [return: JSMarshalAs<JSType.Promise<JSType.Function<JSType.Promise<JSType.Number>>>>]
                public static partial Task<Func<Task<int>>> Import1(
                    [JSMarshalAs<JSType.Promise<JSType.Function<JSType.Promise<JSType.Number>>>>] Task<Func<Task<int>>> a1);

                [JSExport]
                [return: JSMarshalAs<JSType.Promise<JSType.Function<JSType.Promise<JSType.Number>>>>]
                public static Task<Func<Task<int>>> Export1(
                    [JSMarshalAs<JSType.Promise<JSType.Function<JSType.Promise<JSType.Number>>>>] Task<Func<Task<int>>> a1) => throw null;
            }
            """;

        public static readonly string NestedTaskAndDelegateOutput = """
            using System;
            using System.Runtime.InteropServices.JavaScript;
            using System.Threading.Tasks;

            partial class Basic
            {
                [JSImport("DoesNotExist")]
                [return: JSMarshalAs<JSType.Promise<JSType.Function<JSType.Number>>>]
                public static partial Task<Action<int>> Import1(
                    [JSMarshalAs<JSType.Function<JSType.Promise<JSType.Number>>>] Func<Task<int>> a1);

                [JSExport]
                [return: JSMarshalAs<JSType.Promise<JSType.Array<JSType.Number>>>]
                public static Task<int[]> Export1(
                    [JSMarshalAs<JSType.Function<JSType.Promise<JSType.String>>>] Action<Task<string>> a1) => throw null;
            }
            """;

        public static readonly string NullableOutput = """
            using System;
            using System.Runtime.InteropServices.JavaScript;
            using System.Threading.Tasks;

            partial class Basic
            {
                [JSImport("DoesNotExist")]
                [return: JSMarshalAs<JSType.BigInt>]
                public static partial long? Import1(
                    int? a1,
                    [JSMarshalAs<JSType.Number>] long? a2,
                    [JSMarshalAs<JSType.Date>] DateTime? a3,
                    [JSMarshalAs<JSType.String>] char? a4);

                [JSExport]
                [return: JSMarshalAs<JSType.Number>]
                public static double? Export1(
                    bool? a1,
                    [JSMarshalAs<JSType.BigInt>] long? a2,
                    [JSMarshalAs<JSType.Date>] DateTimeOffset? a3) => throw null;
            }
            """;

        public static readonly string NullablesToFail = """
            using System;
            using System.Runtime.InteropServices.JavaScript;
            using System.Threading.Tasks;

            partial class Basic
            {
                [JSImport("DoesNotExist")]
                internal static partial void Nullables(
                    long? a1,
                    DateTime? a2,
                    DateTimeOffset? a3,
                    [JSMarshalAs<JSType.String>] int? a4,
                    [JSMarshalAs<JSType.Number>] Guid? a5,
                    [JSMarshalAs<JSType.Discard>] int? a6);
            }
            """;

        public static readonly string NestedNullableOutput = """
            using System;
            using System.Runtime.InteropServices.JavaScript;
            using System.Threading.Tasks;

            partial class Basic
            {
                [JSImport("DoesNotExist")]
                [return: JSMarshalAs<JSType.Promise<JSType.BigInt>>]
                public static partial Task<long?> Import1(
                    [JSMarshalAs<JSType.Function<JSType.BigInt, JSType.Promise<JSType.Date>>>] Func<long?, Task<DateTime?>> a1);

                [JSExport]
                [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
                public static Task<int?> Export1(
                    [JSMarshalAs<JSType.Function<JSType.BigInt>>] Action<long?> a1) => throw null;
            }
            """;

        public static readonly string NestedDeclarations = """
            using System.Runtime.InteropServices.JavaScript;

            namespace Outer.Inner;

            public partial record class Container
            {
                public readonly partial record struct Nested
                {
                    [JSImport("import")]
                    public static partial int Import(int value);

                    [JSExport]
                    public static int Export(int value) => value;
                }
            }
            """;

        public static readonly string EscapedIdentifiersAndLiterals = """
            using System.Runtime.InteropServices.JavaScript;

            namespace @namespace.@event;

            public partial class @class
            {
                [JSImport("function\"\\\r\n\0\u2028", "module\"\\\t")]
                public static partial int @event(int @return);

                [JSImport("", "")]
                public static partial void Empty();

                [JSExport]
                public static int @return(int @class) => @class;

                [JSExport]
                public static int \u0045xport(int @class) => @class;
            }
            """;

        public static readonly string IncrementalGeneration = """
            using System.Runtime.InteropServices.JavaScript;

            public partial class Basic
            {
                [JSImport("import")]
                public static partial int Import(int value);

                [JSExport]
                public static int Export(int value) => value;
            }
            """;

        public static string DefaultReturnMarshaler<T>() => DefaultReturnMarshaler(typeof(T).ToString());

        public static string DefaultReturnMarshaler(string type) => $$"""
            //DefaultReturnMarshaler<{{type}}>
            using System.Runtime.InteropServices.JavaScript;
            partial class Basic
            {
                [JSImport("DoesNotExist")]
                public static partial {{type}} Import1();
            
                [JSExport()]
                public static {{type}} Export1(){ throw null; }
            }
            """;

    }
}
