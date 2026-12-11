// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Net.Mime;
using System.Text;
using Xunit;

namespace System.Net.Mail.Tests
{
    public class MailAddressEncodeTest
    {
        public static IEnumerable<object[]> MailAddressFactory_Address()
        {
            yield return new object[] { new Func<string, MailAddress>((string address) => new MailAddress(address)) };
            yield return new object[] { new Func<string, MailAddress>(
            (string address) =>
            {
                Assert.True(MailAddress.TryCreate(address, out MailAddress result));
                return result;
            })};
        }

        public static IEnumerable<object[]> MailAddressFactory_AddressDisplayName()
        {
            yield return new object[] { new Func<string, string, MailAddress>((string address, string displayName) => new MailAddress(address, displayName)) };
            yield return new object[] { new Func<string,string, MailAddress>(
            (string address, string displayName) =>
            {
                Assert.True(MailAddress.TryCreate(address, displayName, out MailAddress result));
                return result;
            })};
        }

        public static IEnumerable<object[]> MailAddressFactory_Mixed()
        {
            yield return new object[] { new Func<string, MailAddress>((string address) => new MailAddress(address)), new Func<string, string, MailAddress>((string address, string displayName) => new MailAddress(address, displayName)) };
            yield return new object[] {
            new Func<string, MailAddress>(
            (string address) =>
            {
                Assert.True(MailAddress.TryCreate(address, out MailAddress result));
                return result;
            }),
            new Func<string,string, MailAddress>(
            (string address, string displayName) =>
            {
                Assert.True(MailAddress.TryCreate(address, displayName, out MailAddress result));
                return result;
            })};
        }

        [Theory]
        [MemberData(nameof(MailAddressFactory_Address))]
        public void EncodeSingleMailAddress_WithAddressAndNoUnicode_AndPaddingValueOfNonZero_ShouldEncodeCorrectly(Func<string, MailAddress> factory)
        {
            MailAddress testAddress = factory("test@example.com");

            string result = testAddress.Encode(2, false);
            Assert.Equal("test@example.com", result);

            result = testAddress.Encode(2, true);
            Assert.Equal("test@example.com", result);
        }

        [Theory]
        [MemberData(nameof(MailAddressFactory_AddressDisplayName))]
        public void EncodeSingleMailAddress_WithAddressAndUnicode_AndPaddingValueOfNonZero_ShouldEncodeCorrectly(Func<string, string, MailAddress> factory)
        {
            MailAddress testAddress = factory("jeff@nclmailtest.com", "jeff \u00C3\u00DA\u00EA\u00EB\u00EF\u00EF");
            string result = testAddress.Encode(2, false);
            Assert.Equal("=?utf-8?Q?jeff_=C3=83=C3=9A=C3=AA=C3=AB=C3=AF=C3=AF?= <jeff@nclmailtest.com>", result);

            result = testAddress.Encode(2, true);
            Assert.Equal("\"jeff \u00C3\u00DA\u00EA\u00EB\u00EF\u00EF\" <jeff@nclmailtest.com>", result);
        }

        [Theory]
        [MemberData(nameof(MailAddressFactory_Address))]
        public void EncodeSingleMailAddress_WithAddressOnly_ShouldEncodeAsAddress(Func<string, MailAddress> factory)
        {
            MailAddress testAddress = factory("test@example.com");
            string result = testAddress.Encode(0, false);
            Assert.Equal("test@example.com", result);
        }

        [Theory]
        [MemberData(nameof(MailAddressFactory_AddressDisplayName))]
        public void EncodeSingleMailAddress_WithAddressAndDisplayName_ShouldEncodeAsDisplayNameAndAddressInBrackets(Func<string, string, MailAddress> factory)
        {
            MailAddress testAddress = factory("test@example.com", "test");
            string result = testAddress.Encode(0, false);
            Assert.Equal("\"test\" <test@example.com>", result);

            result = testAddress.Encode(0, true);
            Assert.Equal("\"test\" <test@example.com>", result);
        }

        [Theory]
        [MemberData(nameof(MailAddressFactory_AddressDisplayName))]
        public void EncodeSingleMailAddress_WithAddressAndDisplayNameUnicode_ShouldQEncode(Func<string, string, MailAddress> factory)
        {
            MailAddress testAddress = factory("test@example.com", "test\u00DC");

            string result = testAddress.Encode(0, false);
            Assert.Equal("=?utf-8?Q?test=C3=9C?= <test@example.com>", result);

            result = testAddress.Encode(0, true);
            Assert.Equal("\"test\u00DC\" <test@example.com>", result);
        }

        [Theory]
        [MemberData(nameof(MailAddressFactory_AddressDisplayName))]
        public void EncodeSingleMailAddress_WithAddressAndLongDisplayNameUnicode_ShouldQEncode(Func<string, string, MailAddress> factory)
        {
            MailAddress testAddress = factory("test@example.com",
                "test\u00DCtesttesttesttesttesttesttesttesttesttesttesttesttesttesttesttesttesttest");
            string result = testAddress.Encode(0, false);
            Assert.Equal("=?utf-8?Q?test=C3=9Ctesttesttesttesttesttesttesttesttesttesttesttest?=\r\n "
                + "=?utf-8?Q?testtesttesttesttesttest?= <test@example.com>", result);

            result = testAddress.Encode(0, true);
            Assert.Equal("\"test\u00DCtesttesttesttesttesttesttesttesttesttesttesttesttesttesttesttesttesttest\" "
                + "<test@example.com>", result);
        }

        [Theory]
        [MemberData(nameof(MailAddressFactory_AddressDisplayName))]
        public void EncodeSingleMailAddress_WithAddressAndNonAsciiAndRangeOfChars_ShouldQEncode(Func<string, string, MailAddress> factory)
        {
            MailAddress testAddress = factory("test@example.com",
                "\u00AE !\"#$%&'()+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`abcdefghijklmnopqrstuvwxyz{|}~");
            string result = testAddress.Encode(0, false);
            Assert.Equal("=?utf-8?Q?=C2=AE_=21=22=23=24=25=26=27=28=29=2B=2C=2D=2E=2F012345678?="
                + "\r\n =?utf-8?Q?9=3A=3B=3C=3D=3E=3F=40ABCDEFGHIJKLMNOPQRSTUVWXYZ=5B=5C=5D?="
                + "\r\n =?utf-8?Q?=5E=5F=60abcdefghijklmnopqrstuvwxyz=7B=7C=7D=7E?= <test@example.com>", result);

            result = testAddress.Encode(0, true);
            Assert.Equal(
                "\"\u00AE !\\\"#$%&'()+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\\\]^_`abcdefghijklmnopqrstuvwxyz{|}~\" "
                + "<test@example.com>", result);
        }

        [Theory]
        [MemberData(nameof(MailAddressFactory_AddressDisplayName))]
        public void EncodeMultipleMailAddress_WithOneAddressAndDisplayName_ShouldEncodeAsDisplayNameAndAddressInBrackets(Func<string, string, MailAddress> factory)
        {
            MailAddress testAddress = factory("test@example.com", "test");
            MailAddressCollection collection = new MailAddressCollection();
            collection.Add(testAddress);

            string result = collection.Encode(0, false);
            Assert.Equal("\"test\" <test@example.com>", result);

            result = collection.Encode(0, true);
            Assert.Equal("\"test\" <test@example.com>", result);
        }

        [Theory]
        [MemberData(nameof(MailAddressFactory_AddressDisplayName))]
        public void EncodeMultipleMailAddress_WithTwoAddressesThatAreTheSame_ShouldEncodeCorrectly(Func<string, string, MailAddress> factory)
        {
            MailAddress testAddress = factory("test@example.com", "test");
            MailAddress testAddress2 = factory("test@example.com", "test");
            MailAddressCollection collection = new MailAddressCollection();
            collection.Add(testAddress);
            collection.Add(testAddress2);

            string result = collection.Encode(0, false);
            Assert.Equal("\"test\" <test@example.com>, \"test\" <test@example.com>", result);

            result = collection.Encode(0, true);
            Assert.Equal("\"test\" <test@example.com>, \"test\" <test@example.com>", result);
        }

        [Theory]
        [MemberData(nameof(MailAddressFactory_AddressDisplayName))]
        public void EncodeMultipleMailAddress_WithTwoAddressesThatAreDifferentAndContainUnicode_ShouldEncodeCorrectly(Func<string, string, MailAddress> factory)
        {
            MailAddress testAddress = factory("test@example.com", "test");
            MailAddress testAddress2 = factory("test2@example.com", "test\u00DC");
            MailAddressCollection collection = new MailAddressCollection();
            collection.Add(testAddress);
            collection.Add(testAddress2);

            string result = collection.Encode(0, false);
            Assert.Equal("\"test\" <test@example.com>, =?utf-8?Q?test=C3=9C?= <test2@example.com>", result);

            result = collection.Encode(0, true);
            Assert.Equal("\"test\" <test@example.com>, \"test\u00DC\" <test2@example.com>", result);
        }

        [Theory]
        [MemberData(nameof(MailAddressFactory_Mixed))]
        public void EncodeMultipleMailAddress_WithManyAddressesThatAreDifferentAndContainUnicode_ShouldEncodeCorrectly(Func<string, MailAddress> factoryAddress, Func<string, string, MailAddress> factoryAddressDisplayName)
        {
            MailAddress testAddress = factoryAddressDisplayName("test@example.com", "test");
            MailAddress testAddress2 = factoryAddressDisplayName("test2@example.com", "test\u00DC");
            MailAddress testAddress3 = factoryAddress("test5@example2.com");
            MailAddress testAddress4 = factoryAddressDisplayName("test2@example.com", "test\u00DC");

            MailAddressCollection collection = new MailAddressCollection();
            collection.Add(testAddress);
            collection.Add(testAddress2);
            collection.Add(testAddress3);
            collection.Add(testAddress4);

            string result = collection.Encode(0, false);
            Assert.Equal("\"test\" <test@example.com>, =?utf-8?Q?test=C3=9C?= <test2@example.com>,"
                + " test5@example2.com, =?utf-8?Q?test=C3=9C?= <test2@example.com>", result);

            result = collection.Encode(0, true);
            Assert.Equal("\"test\" <test@example.com>, \"test\u00DC\" <test2@example.com>, test5@example2.com,"
                + " \"test\u00DC\" <test2@example.com>", result);
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsNotInvariantGlobalization))]
        [InlineData("example\uFF1E.com")]
        [InlineData("example\u3000.com")]
        [InlineData("example\uFF1B.com")]
        [InlineData("example\uFF20.com")]
        [InlineData("example\uFF1C.com")]
        [InlineData("example\uFF0C.com")]
        [InlineData("example\uFF1A.com")]
        [InlineData("example\uFF08.com")]
        [InlineData("example\uFF09.com")]
        [InlineData("evil.example\uFF1E\u3000NOTIFY\uFF1DSUCCESS\u3000ORCPT\uFF1Drfc822\uFF1Btarget\uFF20x.allowed.example")]
        public void GetSmtpAddress_UnsafeIdnDomain_Throws(string domain)
        {
            Assert.True(MailAddress.TryCreate("user@" + domain, out MailAddress address));
            Assert.Equal(domain, address.Host);

            Assert.Throws<SmtpException>(() => address.GetSmtpAddress(allowUnicode: false));
            Assert.Throws<SmtpException>(() => address.Encode(0, allowUnicode: false));
            Assert.Equal("<user@" + domain + ">", address.GetSmtpAddress(allowUnicode: true));
        }

        [Theory]
        [InlineData("example.com", "example.com")]
        [InlineData("bucher.foo_bar", "bucher.foo_bar")]
        [InlineData("b\u00FCcher.example", "xn--bcher-kva.example")]
        [InlineData("[127.0.0.1]", "[127.0.0.1]")]
        [InlineData("[IPv6:::1]", "[IPv6:::1]")]
        public void GetSmtpAddress_ValidDomain_PreservesEncoding(string domain, string asciiDomain)
        {
            var address = new MailAddress("user@" + domain);

            Assert.Equal("<user@" + asciiDomain + ">", address.GetSmtpAddress(allowUnicode: false));
            Assert.Equal("user@" + asciiDomain, address.Encode(0, allowUnicode: false));
            Assert.Equal("<user@" + domain + ">", address.GetSmtpAddress(allowUnicode: true));
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsNotInvariantGlobalization))]
        [InlineData("\uFF45xample.com", "example.com")]
        [InlineData("example\u3002com", "example.com")]
        [InlineData("b\u00FCcher.foo_bar", "xn--bcher-kva.foo_bar")]
        public void GetSmtpAddress_ValidCompatibilityDomain_Normalizes(string domain, string asciiDomain)
        {
            var address = new MailAddress("user@" + domain);

            Assert.Equal("<user@" + asciiDomain + ">", address.GetSmtpAddress(allowUnicode: false));
            Assert.Equal("user@" + asciiDomain, address.Encode(0, allowUnicode: false));
        }

        public static IEnumerable<object[]> DisplayNamesWithSpecialChars()
        {
            // displayName, expected encoded form (without the address suffix).
            // Both '"' and '\' are RFC 5322 quoted-string specials and must be
            // escaped as quoted-pairs ('\"' and '\\').
            yield return new object[] { "Henry \"The Fonz\" Winkler", "\"Henry \\\"The Fonz\\\" Winkler\"" };
            yield return new object[] { "with \" quote", "\"with \\\" quote\"" };
            yield return new object[] { "with \\ backslash", "\"with \\\\ backslash\"" };
            yield return new object[] { "with \\\" both", "\"with \\\\\\\" both\"" };
            yield return new object[] { "C:\\path\\to\\file", "\"C:\\\\path\\\\to\\\\file\"" };
            yield return new object[] { "\\", "\"\\\\\"" };
            yield return new object[] { "\"", "\"\\\"\"" };
        }

        [Theory]
        [MemberData(nameof(DisplayNamesWithSpecialChars))]
        public void EncodeSingleMailAddress_WithDisplayNameContainingSpecials_ShouldEscapeAsQuotedPairs(string displayName, string expectedEncodedDisplayName)
        {
            string expected = $"{expectedEncodedDisplayName} <test@example.com>";

            MailAddress ctorAddress = new MailAddress("test@example.com", displayName);
            Assert.Equal(expected, ctorAddress.Encode(0, false));
            Assert.Equal(expected, ctorAddress.Encode(0, true));
            Assert.Equal(expected, ctorAddress.ToString());

            Assert.True(MailAddress.TryCreate("test@example.com", displayName, out MailAddress tryCreateAddress));
            Assert.Equal(expected, tryCreateAddress.Encode(0, false));
            Assert.Equal(expected, tryCreateAddress.Encode(0, true));
            Assert.Equal(expected, tryCreateAddress.ToString());
        }

        [Theory]
        [MemberData(nameof(DisplayNamesWithSpecialChars))]
        public void EncodeMultipleMailAddress_WithDisplayNameContainingSpecials_ShouldEscapeAsQuotedPairs(string displayName, string expectedEncodedDisplayName)
        {
            MailAddress testAddress = new MailAddress("test@example.com", displayName);
            MailAddressCollection collection = new MailAddressCollection();
            collection.Add(testAddress);

            string expected = $"{expectedEncodedDisplayName} <test@example.com>";
            Assert.Equal(expected, collection.Encode(0, false));
            Assert.Equal(expected, collection.Encode(0, true));
        }

        [Fact]
        public void CustomEncoding_Null()
        {
            Encoding defaultCharset = Encoding.GetEncoding(MimeBasePart.DefaultCharSet);

            Assert.True(MailAddress.TryCreate("test@example.com", "te\u03a0st", null, out MailAddress mailAddress));
            Assert.Contains(defaultCharset.BodyName, mailAddress.Encode(0, false));

            mailAddress = new MailAddress("test@example.com", "te\u03a0st", null);
            Assert.Contains(defaultCharset.BodyName, mailAddress.Encode(0, false));
        }

        public static IEnumerable<object[]> EncodingList()
        {
            yield return new object[] { Encoding.Unicode };
            yield return new object[] { Encoding.ASCII };
        }

        [Theory]
        [MemberData(nameof(EncodingList))]
        public void CustomEncoding(Encoding encoding)
        {
            Assert.True(MailAddress.TryCreate("test@example.com", "te\u03a0st", encoding, out MailAddress mailAddress));
            Assert.Contains(encoding.BodyName, mailAddress.Encode(0, false));

            mailAddress = new MailAddress("test@example.com", "te\u03a0st", encoding);
            Assert.Contains(encoding.BodyName, mailAddress.Encode(0, false));
        }
    }
}
