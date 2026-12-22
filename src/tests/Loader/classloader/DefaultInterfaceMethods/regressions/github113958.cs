// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using Xunit;
using TestLibrary;

// Exercises default-interface dispatch on a generic interface containing both private and virtual
// default methods. Private methods must not affect selection of the virtual default method.

namespace GenericInterfaceDefaultVirutalMethodBug
{
    public class Program
    {
        [ActiveIssue("needs triage", typeof(PlatformDetection), nameof(PlatformDetection.IsSimulator))]
        [Fact]
        public static void TestEntryPoint()
        {
            var foo = new FooInt();
            string result = foo.Run();
            Assert.Equal("Method3", result);
        }
    }

    public interface IFoo<T>
    {
        private bool Method1() => false;
        private bool Method2() => false;
        string Method3() { return "Method3"; }
    }

    public class FooInt : IFoo<int>
    {
        public string Run()
        {
            return ((IFoo<int>)this).Method3();
        }
    }

}
