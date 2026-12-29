// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Specialized;
using System.Net.Mail;
using Xunit;

namespace System.Net.Mime.Tests
{
    public class HeaderCollectionTest
    {
        private MailMessage mail = new MailMessage();

        [Fact]
        public void Set_ValidNameAndValue_Success()
        {
          string validName = "foo";
          string validValue = "bar";
          mail.Headers.Set(validName, validValue);
          Assert.Equal(validValue, mail.Headers.Get(validName));
          mail.Headers.Remove(validName);
        }

        [Fact]
        public void Set_EmptyName_Throws()
        {
          AssertExtensions.Throws<ArgumentException>("name", () => mail.Headers.Set(string.Empty, "value"));
        }

        [Fact]
        public void Set_EmptyValue_Throws()
        {
          AssertExtensions.Throws<ArgumentException>("value", () => mail.Headers.Set("name", string.Empty));
        }

        [Fact]
        public void Add_ValidNameAndValue_Success()
        {
          string validName = "foo";
          string validValue = "bar";
          mail.Headers.Add(validName, validValue);
          Assert.Equal(validValue, mail.Headers.Get(validName));
          mail.Headers.Remove(validName);
        }

        [Fact]
        public void Add_EmptyName_Throws()
        {
          AssertExtensions.Throws<ArgumentException>("name", () => mail.Headers.Add(string.Empty, "value"));
        }

        [Fact]
        public void Add_EmptyValue_Throws()
        {
          AssertExtensions.Throws<ArgumentException>("value", () => mail.Headers.Add("name", string.Empty));
        }

        [Theory]
        [InlineData("Content-ID")]
        [InlineData("content-id")]
        [InlineData("Content-Location")]
        [InlineData("Content-Transfer-Encoding")]
        [InlineData("Priority")]
        [InlineData("Importance")]
        [InlineData("X-Priority")]
        public void HeaderThatCanBeWrittenVerbatim_NewLineInValue_Throws(string name)
        {
            mail.Headers[name] = "first";

            foreach (string newline in new[] { "\r", "\n", "\r\n", "\r\n " })
            {
                string value = "first" + newline + "X-Test: value";
                var headers = new NameValueCollection { { name, value } };

                AssertExtensions.Throws<ArgumentException>("value", () => mail.Headers.Add(name, value));
                AssertExtensions.Throws<ArgumentException>("value", () => mail.Headers.Add(headers));
                AssertExtensions.Throws<ArgumentException>("value", () => mail.Headers.Set(name, value));
                AssertExtensions.Throws<ArgumentException>("value", () => mail.Headers[name] = value);
                Assert.Equal("first", mail.Headers[name]);
            }
        }

        [Theory]
        [InlineData("Bcc")]
        [InlineData("Cc")]
        [InlineData("Content-Type")]
        [InlineData("Date")]
        [InlineData("From")]
        [InlineData("MIME-Version")]
        [InlineData("Reply-To")]
        [InlineData("Sender")]
        [InlineData("Subject")]
        [InlineData("To")]
        public void HeaderReplacedOrRemoved_NewLineInValue_Accepted(string name)
        {
            const string Value = "first\r\n second";

            mail.Headers.Add(name, Value);
            Assert.Equal(Value, mail.Headers[name]);

            mail.Headers.Set(name, Value);
            Assert.Equal(Value, mail.Headers[name]);
        }
    }
}
