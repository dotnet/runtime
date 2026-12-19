// Copyright (c) .NET Foundation and contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Linq;
using Microsoft.Build.Utilities;
using Xunit;

namespace ILLink.Tasks.Tests
{
    public class CreateRuntimeRootDescriptorFileTests
    {
        [Fact]
        public void ReadsNestedNamespaceDefinitions()
        {
            Dictionary<string, string> namespaces = CreateRuntimeRootILLinkDescriptorFile.ReadNamespaces(new[] {
                "#define g_SystemNS \"System\"",
                "#define g_RuntimeNS g_SystemNS \".Runtime\"",
                "#define g_LoaderNS g_RuntimeNS \".Loader\" // comment"
            });
            Assert.Equal("System.Runtime.Loader", namespaces["Loader"]);
        }

        [Theory]
        [InlineData("#if defined(FEATURE_ON) || defined(FEATURE_OTHER)")]
        [InlineData("#if defined()")]
        [InlineData("#if FEATURE_ON || FEATURE_OTHER")]
        [InlineData("#elif FEATURE_OTHER")]
        [InlineData("#else")]
        [InlineData("#endif")]
        [InlineData("#ifdef FEATURE_ON\n#else\n#else\n#endif")]
        [InlineData("#ifdef FEATURE_ON")]
        public void InvalidHeaderConditionsAreDiagnosed(string source)
        {
            var errors = new List<string>();
            var tracker = new CreateRuntimeRootILLinkDescriptorFile.DefineTracker(new HashSet<string>(), errors.Add, "corelib.h");
            foreach (string line in source.Split('\n'))
                tracker.ProcessLine(line);
            tracker.Complete();
            Assert.NotEmpty(errors);
            Assert.All(errors, error => Assert.Contains("corelib.h", error));
        }

        [Theory]
        [InlineData("#if defined(DEBUGGING_SUPPORTED)", true)]
        [InlineData("#if defined(DEBUGGING_SUPPORTED)", false)]
        [InlineData("#if defined( DEBUGGING_SUPPORTED ) // Comment", true)]
        [InlineData("#if defined( DEBUGGING_SUPPORTED ) // Comment", false)]
        public void DefinedHeaderConditionsSelectTheActiveBranch(string condition, bool isDefined)
        {
            var errors = new List<string>();
            var defines = new HashSet<string>();
            if (isDefined)
                defines.Add("DEBUGGING_SUPPORTED");
            var tracker = new CreateRuntimeRootILLinkDescriptorFile.DefineTracker(defines, errors.Add, "corelib.h");

            Assert.True(tracker.ProcessLine(condition));
            Assert.Equal(isDefined, tracker.IsActiveSection);
            Assert.True(tracker.ProcessLine("#else"));
            Assert.Equal(!isDefined, tracker.IsActiveSection);
            Assert.True(tracker.ProcessLine("#endif"));
            Assert.True(tracker.IsActiveSection);
            tracker.Complete();
            Assert.Empty(errors);
        }

        [Theory]
        [InlineData(null, null)]
        [InlineData("corelib.h", "#if FEATURE_ON || FEATURE_OTHER")]
        [InlineData("cortypeinfo.h", "#if FEATURE_ON || FEATURE_OTHER")]
        [InlineData("rexcep.h", "#if FEATURE_ON || FEATURE_OTHER")]
        [InlineData("metasig.h", "#if FEATURE_ON || FEATURE_OTHER")]
        [InlineData("corelib.h", "DEFINE_METHOD(TESTCLASS, UNKNOWN, TestMethod, SM_Unknown)")]
        [InlineData("corelib.h", "DEFINE_METHOD(TESTCLASS, INVALID, TestMethod, SM_Invalid)")]
        [InlineData("corelib.h", "DEFINE_METHOD(TESTCLASS, INVALID, TestMethod)")]
        [InlineData("corelib.h", "#ifdef FEATURE_ON")]
        [InlineData("cortypeinfo.h", "#ifdef FEATURE_ON")]
        [InlineData("rexcep.h", "#ifdef FEATURE_ON")]
        [InlineData("corelib.h", "#ifdef FEATURE_OFF")]
        [InlineData("cortypeinfo.h", "#ifdef FEATURE_OFF")]
        [InlineData("rexcep.h", "#ifdef FEATURE_OFF")]
        public void TestCoreLibClassGen(string invalidHeader, string condition)
        {
            File.WriteAllLines("corelib.h", new string[] {
                "#ifndef TESTDEF",
                "#define TESTDEF",
                "#endif",
                "DEFINE_CLASS(TESTCLASS, TestNS, TestClass)",
                "DEFINE_METHOD(TESTCLASS, TESTMETHOD, TestMethod, SM_PtrTest_RetVoid)",
                "DEFINE_METHOD(TESTCLASS, TESTMETHOD_OVERLOAD, TestMethod, SM_Int_RetVoid)",
                "#ifdef FEATURE_ON",
                "DEFINE_METHOD(TESTCLASS, TESTMETHODIFON, TestMethodIfOn, NoSig)",
                "#endif",
                "#ifdef FEATURE_OFF",
                "DEFINE_METHOD(TESTCLASS, TESTMETHODIFOFF, TestMethodIfOff, NoSig)",
                "#endif",
                "#ifndef FEATURE_BOTH // Comment",
                "DEFINE_METHOD(TESTCLASS, TESTMETHODIFBOTH, TestMethodIfBoth, NoSig)",
                "#if FOR_ILLINK",
                "DEFINE_METHOD(TESTCLASS, TESTMETHODIFBOTH, TestMethodIfBothForILLink, NoSig)",
                "#endif",
                "#else",
                "DEFINE_METHOD(TESTCLASS, TESTMETHODIFNOTBOTH, TestMethodIfNotBoth, NoSig)",
                "#if FOR_ILLINK",
                "DEFINE_METHOD(TESTCLASS, TESTMETHODIFNOTBOTH, TestMethodIfNotBothForILLink, NoSig)",
                "#endif",
                "#endif // FEATURE_BOTH",
                "#if FOR_ILLINK",
                "DEFINE_METHOD(TESTCLASS, TESTMETHODFORILLINK, TestMethodForILLink, GM_RetT)",
                "#endif",
                "DEFINE_CLASS(NESTEDTESTCLASS, TestNS, TestClass+Nested)",
                "DEFINE_METHOD(NESTEDTESTCLASS, TESTMETHOD, TestMethod, NoSig)",
                "DEFINE_CLASS(TEST_SPAN, TestNS, TestSpan`1)",
                "DEFINE_METHOD(TESTCLASS, TESTCOMPLEX, Complex, IM_Complex)"
                });

            File.WriteAllLines("metasig.h", new[] {
                "#ifdef DEFINE_METASIG",
                "DEFINE_METASIG_T(SM(PtrTest_RetVoid, P(C(NESTEDTESTCLASS)), v))",
                "#ifdef FEATURE_ON",
                "DEFINE_METASIG(SM(Int_RetVoid, i, v))",
                "#else",
                "DEFINE_METASIG(SM(Int_RetVoid, K, v))",
                "#endif",
                "DEFINE_METASIG(GM(RetT, IMAGE_CEE_CS_CALLCONV_DEFAULT, 1, _, M(0)))",
                "DEFINE_METASIG_T(IM(Complex, r(GI(g(TEST_SPAN), 1, a(b))), F)) // Nested arguments",
                "DEFINE_METASIG(SM(Invalid, P(i, v))",
                "#endif"
            });

            File.WriteAllText("namespace.h",
                "#define g_TestNS \"TestNS\"" + Environment.NewLine);

            File.WriteAllLines("cortypeinfo.h", Array.Empty<string>());

            File.WriteAllLines("rexcep.h", new string[] {
                "DEFINE_EXCEPTION(g_TestNS, TestAlwaysException, false, C)",
                "DEFINE_EXCEPTION(g_TestNS, RuntimeWrappedException, false, C)",
                "#ifdef FEATURE_ON",
                "DEFINE_EXCEPTION(g_TestNS, TestFeatureOnException, false, C)",
                "#endif",
                "#ifdef FEATURE_OFF",
                "DEFINE_EXCEPTION(g_TestNS, TestFeatureOffException, false, C)",
                "#endif"
                });

            XElement existingAssembly = new XElement("assembly", new XAttribute("fullname", "testassembly"),
                    new XComment("Existing content"));
            XElement existingContent = new XElement("linker", existingAssembly);
            new XDocument(existingContent).Save("Test.ILLink.Descriptors.Combined.xml");

            if (invalidHeader is not null)
                File.AppendAllText(invalidHeader, $"\n{condition}\n");

            File.Delete("Test.ILLink.Descriptors.xml");
            var buildEngine = new MockBuildEngine();
            var task = new CreateRuntimeRootILLinkDescriptorFile()
            {
                BuildEngine = buildEngine,
                NamespaceFilePath = new TaskItem("namespace.h"),
                MscorlibFilePath = new TaskItem("corelib.h"),
                MetasigFilePath = new TaskItem("metasig.h"),
                CortypeFilePath = new TaskItem("cortypeinfo.h"),
                RexcepFilePath = new TaskItem("rexcep.h"),
                ILLinkTrimXmlFilePath = new TaskItem("Test.ILLink.Descriptors.Combined.xml"),
                DefineConstants = new TaskItem[] {
                    new TaskItem("FOR_ILLINK"),
                    new TaskItem("_TEST"),
                    new TaskItem("FEATURE_ON"),
                    new TaskItem("FEATURE_BOTH")
                },
                RuntimeRootDescriptorFilePath = new TaskItem("Test.ILLink.Descriptors.xml")
            };

            bool success = task.Execute();
            if (invalidHeader is not null)
            {
                Assert.False(success);
                Assert.Single(buildEngine.Errors);
                Assert.Contains(invalidHeader, buildEngine.Errors[0].Message);
                Assert.False(File.Exists("Test.ILLink.Descriptors.xml"));
                return;
            }

            Assert.True(success);
            Assert.Empty(buildEngine.Errors);

            XDocument output = XDocument.Load("Test.ILLink.Descriptors.xml");
            string expectedXml = new XElement("linker",
                new XElement("assembly",
                    existingAssembly.Attributes(),
                    existingAssembly.Nodes(),
                    new XElement("type", new XAttribute("fullname", "TestNS.TestClass"),
                        new XElement("method", new XAttribute("signature", "System.Void TestMethod(TestNS.TestClass/Nested*)")),
                        new XElement("method", new XAttribute("signature", "System.Void TestMethod(System.Int32)")),
                        new XElement("method", new XAttribute("name", "TestMethodIfOn")),
                        new XElement("method", new XAttribute("name", "TestMethodIfNotBoth")),
                        new XElement("method", new XAttribute("name", "TestMethodIfNotBothForILLink")),
                        new XElement("method", new XAttribute("name", "TestMethodForILLink")),
                        new XElement("method", new XAttribute("signature", "System.Boolean Complex(TestNS.TestSpan`1<System.Byte[]>&)"))),
                    new XElement("type", new XAttribute("fullname", "TestNS.TestClass/Nested"),
                        new XElement("method", new XAttribute("name", "TestMethod"))),
                    new XElement("type", new XAttribute("fullname", "TestNS.TestSpan`1"), new XAttribute("preserve", "nothing")),
                    new XElement("type", new XAttribute("fullname", "TestNS.TestAlwaysException"),
                        new XElement("method", new XAttribute("signature", "System.Void .ctor()"))),
                    new XElement("type", new XAttribute("fullname", "TestNS.RuntimeWrappedException"),
                        new XElement("method", new XAttribute("name", ".ctor"))),
                    new XElement("type", new XAttribute("fullname", "TestNS.TestFeatureOnException"),
                        new XElement("method", new XAttribute("signature", "System.Void .ctor()")))
                    )).ToString();
            Assert.Equal(expectedXml, output.Root.ToString());
        }

        [Fact]
        public void TestCoreLibClassGenWithFeatureSwitch()
        {
            File.WriteAllLines("corelib.h", new string[] {
                "#ifndef TESTDEF",
                "#define TESTDEF",
                "#endif",
                "BEGIN_ILLINK_FEATURE_SWITCH(TestFeatureName, true, true)",
                "DEFINE_CLASS(TESTCLASS, TestNS, TestClass)",
                "DEFINE_METHOD(TESTCLASS, TESTMETHOD, TestMethod, IM_RetVoid)",
                "#ifdef FEATURE_ON",
                "DEFINE_METHOD(TESTCLASS, TESTMETHODIFON, TestMethodIfOn, NoSig)",
                "#endif",
                "#ifdef FEATURE_OFF",
                "DEFINE_METHOD(TESTCLASS, TESTMETHODIFOFF, TestMethodIfOff, NoSig)",
                "#endif",
                "#ifndef FEATURE_BOTH // Comment",
                "DEFINE_METHOD(TESTCLASS, TESTMETHODIFBOTH, TestMethodIfBoth, NoSig)",
                "#if FOR_ILLINK",
                "DEFINE_METHOD(TESTCLASS, TESTMETHODIFBOTH, TestMethodIfBothForILLink, NoSig)",
                "#endif",
                "#else",
                "DEFINE_METHOD(TESTCLASS, TESTMETHODIFNOTBOTH, TestMethodIfNotBoth, NoSig)",
                "#if FOR_ILLINK",
                "DEFINE_METHOD(TESTCLASS, TESTMETHODIFNOTBOTH, TestMethodIfNotBothForILLink, NoSig)",
                "#endif",
                "#endif // FEATURE_BOTH",
                "#if FOR_ILLINK",
                "DEFINE_METHOD(TESTCLASS, TESTMETHODFORILLINK, TestMethodForILLink, NoSig)",
                "#endif",
                "END_ILLINK_FEATURE_SWITCH()",
                "BEGIN_ILLINK_FEATURE_SWITCH(TestFeature2Name, false, false)",
                "#ifdef FEATURE_OFF",
                "DEFINE_CLASS(TESTCLASS)",
                "DEFINE_METHOD(TESTCLASS, TESTMETHODFEATURE2, TestMethodFeature2, NoSig)",
                "#endif",
                "END_ILLINK_FEATURE_SWITCH()"
                });

            File.WriteAllText("metasig.h", "DEFINE_METASIG(IM(RetVoid, _, v))");

            File.WriteAllText("namespace.h",
                "#define g_TestNS \"TestNS\"" + Environment.NewLine);

            File.WriteAllLines("cortypeinfo.h", Array.Empty<string>());

            File.WriteAllLines("rexcep.h", new string[] {
                "DEFINE_EXCEPTION(g_TestNS, TestAlwaysException, false, C)",
                "#ifdef FEATURE_ON",
                "DEFINE_EXCEPTION(g_TestNS, TestFeatureOnException, false, C)",
                "#endif",
                "#ifdef FEATURE_OFF",
                "DEFINE_EXCEPTION(g_TestNS, TestFeatureOffException, false, C)",
                "#endif"
                });

            XElement existingAssembly = new XElement("assembly", new XAttribute("fullname", "testassembly"),
                    new XComment("Existing content"));
            XElement existingContent = new XElement("linker", existingAssembly);
            new XDocument(existingContent).Save("Test.ILLink.Descriptors.Combined.xml");

            var task = new CreateRuntimeRootILLinkDescriptorFile()
            {
                NamespaceFilePath = new TaskItem("namespace.h"),
                MscorlibFilePath = new TaskItem("corelib.h"),
                MetasigFilePath = new TaskItem("metasig.h"),
                CortypeFilePath = new TaskItem("cortypeinfo.h"),
                RexcepFilePath = new TaskItem("rexcep.h"),
                ILLinkTrimXmlFilePath = new TaskItem("Test.ILLink.Descriptors.Combined.xml"),
                DefineConstants = new TaskItem[] {
                    new TaskItem("FOR_ILLINK"),
                    new TaskItem("_TEST"),
                    new TaskItem("FEATURE_ON"),
                    new TaskItem("FEATURE_BOTH")
                },
                RuntimeRootDescriptorFilePath = new TaskItem("Test.ILLink.Descriptors.xml")
            };

            Assert.True(task.Execute());

            XDocument output = XDocument.Load("Test.ILLink.Descriptors.xml");
            string expectedXml = new XElement("linker",
                new XElement("assembly",
                    existingAssembly.Attributes(),
                    existingAssembly.Nodes(),
                    new XElement("type", new XAttribute("fullname", "TestNS.TestAlwaysException"),
                        new XElement("method", new XAttribute("signature", "System.Void .ctor()"))),
                    new XElement("type", new XAttribute("fullname", "TestNS.TestFeatureOnException"),
                        new XElement("method", new XAttribute("signature", "System.Void .ctor()")))
                    ),
                new XElement("assembly", new XAttribute("fullname", "System.Private.CoreLib"), new XAttribute("feature", "TestFeatureName"), new XAttribute("featurevalue", "true"), new XAttribute("featuredefault", "true"),
                    new XElement("type", new XAttribute("fullname", "TestNS.TestClass"),
                        new XElement("method", new XAttribute("signature", "System.Void TestMethod()")),
                        new XElement("method", new XAttribute("name", "TestMethodIfOn")),
                        new XElement("method", new XAttribute("name", "TestMethodIfNotBoth")),
                        new XElement("method", new XAttribute("name", "TestMethodIfNotBothForILLink")),
                        new XElement("method", new XAttribute("name", "TestMethodForILLink")))
                    )
                ).ToString();
            Assert.Equal(expectedXml, output.Root.ToString());
        }

    }
}
