// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using ILVerify;
using Internal.TypeSystem.Ecma;
using Xunit;

namespace ILVerification.Tests
{
    public class ILMethodTester
    {
        [Theory(DisplayName = "")]
        [MemberData(nameof(TestDataLoader.GetMethodsWithValidIL), MemberType = typeof(TestDataLoader))]
        [Trait("", "Valid IL Tests")]
        public static void TestMethodsWithValidIL(ValidILTestCase validIL)
        {
            var results = Verify(validIL);
            Assert.Empty(results);
        }

        [Theory(DisplayName = "")]
        [MemberData(nameof(TestDataLoader.GetMethodsWithInvalidIL), MemberType = typeof(TestDataLoader))]
        [Trait("", "Invalid IL Tests")]
        public static void TestMethodsWithInvalidIL(InvalidILTestCase invalidIL)
        {
            IEnumerable<VerificationResult> results = null;

            try
            {
                results = Verify(invalidIL);
            }
            catch
            {
                //in some cases ILVerify throws exceptions when things look too wrong to continue
                //currently these are not caught. In tests we just catch these and do the asserts.
                //Once these exceptions are better handled and ILVerify instead of crashing aborts the verification
                //gracefully we can remove this empty catch block.
            }
            finally
            {
                Assert.NotNull(results);
                Assert.Equal(invalidIL.ExpectedVerifierErrors.Count, results.Count());

                foreach (var item in invalidIL.ExpectedVerifierErrors)
                {
                    var actual = results.Select(e => e.Code.ToString());
                    Assert.True(results.Where(r => r.Code == item).Count() > 0, $"Actual errors were: {string.Join(",", actual)}");
                }
            }
        }

        [Theory(DisplayName = "")]
        [MemberData(nameof(TestDataLoader.GetMethodsForValidationOnlyMode), MemberType = typeof(TestDataLoader))]
        [Trait("", "Validation-only IL Tests")]
        public static void TestMethodsInValidationOnlyMode(ValidationOnlyTestCase testCase)
        {
            var results = Verify(testCase, validationOnly: true).ToList();
            Assert.Equal(testCase.ExpectedVerifierErrors.Order(), results.Select(r => r.Code).Order());
        }

        private static IEnumerable<VerificationResult> Verify(TestCase testCase, bool validationOnly = false)
        {
            EcmaModule module = TestDataLoader.GetModuleForTestAssembly(testCase.ModuleName, allowIgnoresAccessChecksTo: true);
            var methodHandle = (MethodDefinitionHandle) MetadataTokens.EntityHandle(testCase.MetadataToken);
            var method = module.GetMethod(methodHandle);
            var verifier = new Verifier((ILVerifyTypeSystemContext)method.Context, new VerifierOptions
            {
                IncludeMetadataTokensInErrorMessages = true,
                SanityChecks = true,
                ValidationOnly = validationOnly
            });

            return verifier.Verify(module.PEReader, methodHandle);
        }

        [Fact]
        public static void IgnoresAccessChecksToIsOffByDefault()
        {
            EcmaModule module = TestDataLoader.GetModuleForTestAssembly("AccessTestsIgnoreChecks");
            MetadataReader reader = module.MetadataReader;
            MethodDefinitionHandle methodHandle = reader.MethodDefinitions
                .First(h => reader.GetString(reader.GetMethodDefinition(h).Name) == "Load.PrivateField_Valid");
            var verifier = new Verifier((ILVerifyTypeSystemContext)module.Context, new VerifierOptions());

            Assert.Contains(verifier.Verify(module.PEReader, methodHandle), r => r.Code == VerifierError.FieldAccess);
        }

        [Fact]
        public static void ConstrainedCallThisMismatchReportsBothTypes()
        {
            EcmaModule module = TestDataLoader.GetModuleForTestAssembly("PrefixTests");
            MetadataReader reader = module.MetadataReader;
            MethodDefinitionHandle methodHandle = reader.MethodDefinitions
                .First(h => reader.GetString(reader.GetMethodDefinition(h).Name) == "ConstrainedCallvirt.Int32OnInt16Pointer_Invalid_ConstrainedCallThisMismatch");
            var verifier = new Verifier((ILVerifyTypeSystemContext)module.Context, new VerifierOptions());

            VerificationResult result = Assert.Single(verifier.Verify(module.PEReader, methodHandle));
            Assert.Equal("address of Int16", result.GetArgumentValue<string>("Found"));
            Assert.Equal("address of Int32", result.GetArgumentValue<string>("Expected"));
        }
    }
}
