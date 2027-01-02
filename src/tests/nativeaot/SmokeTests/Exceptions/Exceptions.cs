// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Text;

public class BringUpTest
{
    const int Pass = 100;
    const int Fail = -1;

    volatile int myField;
    volatile Object myObjectField;

    public BringUpTest()
    {
        myField = 1;
    }

    static BringUpTest g = null;

    static int finallyCounter = 0;

    public static int Main()
    {

        // This test also doubles as server GC test
        if (Environment.ProcessorCount > 1 && !System.Runtime.GCSettings.IsServerGC)
            return 42;

        if (string.Empty.Length > 0)
        {
            // Just something to make sure we generate reflection metadata for the type
            new BringUpTest().ToString();
        }

        TestGenericExceptions();

        int counter = 0;
        AppDomain.CurrentDomain.UnhandledException += UnhandledExceptionEventHandler;

        try
        {
            try
            {
                throw new Exception("My exception");
            }
            catch (OutOfMemoryException)
            {
                Console.WriteLine("Unexpected exception caught");
                return Fail;
            }
        }
        catch (Exception e)
        {
            Console.WriteLine("Exception caught!");
            if (e.Message != "My exception")
            {
                Console.WriteLine("Unexpected exception message!");
                return Fail;
            }

            string stackTrace = e.StackTrace;
            if (!stackTrace.Contains("BringUpTest.Main"))
            {
                Console.WriteLine("Unexpected stack trace: " + stackTrace);
                return Fail;
            }
            counter++;
        }

        try
        {
            g.myObjectField = new Object();
        }
        catch (NullReferenceException)
        {
            Console.WriteLine("Null reference exception in write barrier caught!");
            counter++;
        }

        try
        {
            try
            {
                g.myField++;
            }
            finally
            {
                counter++;
            }
        }
        catch (NullReferenceException)
        {
            Console.WriteLine("Null reference exception caught!");
            counter++;
        }

        try
        {
            throw new Exception("Testing filter");
        }
        catch (Exception e) when (FilterWithStackTrace(e) && counter++ > 0)
        {
            Console.WriteLine("Exception caught via filter!");
            if (e.Message != "Testing filter")
            {
                Console.WriteLine("Unexpected exception message!");
                return Fail;
            }
            counter++;
        }

        // test interaction of filters and finally clauses with GC
        try
        {
            ThrowExcThroughMethodsWithFinalizers1("Main");
        }
        catch (Exception e) when (FilterWithGC() && counter++ > 0)
        {
            Console.WriteLine(e.Message);
            if (e.Message != "ThrowExcThroughMethodsWithFinalizers2")
            {
                Console.WriteLine("Unexpected exception message!");
                return Fail;
            }
            if (finallyCounter != 2)
            {
                Console.WriteLine("Finalizers didn't execute!");
                return Fail;
            }
            counter++;
        }

        try
        {
            try
            {
                throw new Exception("Hello");
            }
            catch
            {
                counter++;
                throw;
            }
        }
        catch (Exception ex)
        {
            if (ex.Message != "Hello")
                return Fail;
            counter++;
        }

        if (counter != 10)
        {
            Console.WriteLine("Unexpected counter value");
            return Fail;
        }

        TestFirstChanceExceptionEvent();

        TestFirstChanceExceptionEventIsNotReentrant();

        TestUnwindInFunclet();

        if (!OperatingSystem.IsAndroid())
        {
            // Environment.Exit doesn't propagate to RuntimeRunner.java
            throw new Exception("UnhandledException");

            return Fail;
        }
        else
        {
            return Pass;
        }
    }

    static void UnhandledExceptionEventHandler(object sender, UnhandledExceptionEventArgs e)
    {
        Console.WriteLine("Exception triggered UnhandledExceptionHandler");
        if (e.ExceptionObject is Exception ex && ex.Message == "UnhandledException")
        {
            Environment.Exit(Pass);
        }

        Console.WriteLine("Unexpected exception!");

        Environment.Exit(Fail);
    }

    static void CreateSomeGarbage()
    {
        for (int i = 0; i < 100; i++)
        {
            string s = new string('.', 100);
        }
    }

    static void ThrowExcThroughMethodsWithFinalizers1(string caller)
    {
        CreateSomeGarbage();
        string s = caller + " + ThrowExcThroughMethodsWithFinalizers1";
        CreateSomeGarbage();
        try
        {
            ThrowExcThroughMethodsWithFinalizers2(s);
        }
        finally
        {
            Console.WriteLine("Executing finally in {0}", s);
            finallyCounter++;
        }
    }

    static void ThrowExcThroughMethodsWithFinalizers2(string caller)
    {
        CreateSomeGarbage();
        string s = caller + " + ThrowExcThroughMethodsWithFinalizers2";
        CreateSomeGarbage();
        try
        {
            throw new Exception("ThrowExcThroughMethodsWithFinalizers2");
        }
        finally
        {
            Console.WriteLine("Executing finally in {0}", s);
            finallyCounter++;
        }
    }

    static void TestGenericExceptions()
    {
        if (CatchGenericException<DivideByZeroException>(100, 0) != 42)
        {
            Environment.Exit(Fail);
        }

        try
        {
            CatchGenericException<NotSupportedException>(100, 0);
        }
        catch (DivideByZeroException)
        {
            return;
        }
        Environment.Exit(Fail);
    }

    static int CatchGenericException<T>(int a, int b) where T : Exception
    {
        try
        {
            return a / b;
        }
        catch (T)
        {
            return 42;
        }
    }

    static void TestFirstChanceExceptionEvent()
    {
        bool didInvokeHandler = false;
        Exception exception = new Exception();
        EventHandler<FirstChanceExceptionEventArgs> handler = (_, e) =>
        {
            Console.WriteLine("Exception triggered FirstChanceException event handler");
            if (e.Exception != exception)
            {
                Console.WriteLine("Unexpected exception!");
                Environment.Exit(Fail);
            }

            didInvokeHandler = true;
        };
        Func<Exception, bool> check = e =>
        {
            if (!didInvokeHandler)
            {
                Console.WriteLine("Did not invoke FirstChanceException event handler!");
                Environment.Exit(Fail);
            }

            return e == exception;
        };

        AppDomain.CurrentDomain.FirstChanceException += handler;
        try
        {
            throw exception;
        }
        catch (Exception e) when (check(e))
        {
        }
        AppDomain.CurrentDomain.FirstChanceException -= handler;
    }

    static void TestFirstChanceExceptionEventIsNotReentrant()
    {
        int outerCount = 0;
        int nestedCount = 0;
        Exception outer = new Exception("Outer");
        Exception nested = new Exception("Nested");
        EventHandler<FirstChanceExceptionEventArgs> handler = (_, e) =>
        {
            if (e.Exception == nested)
            {
                nestedCount++;
            }
            else if (e.Exception == outer)
            {
                outerCount++;
                try
                {
                    throw nested;
                }
                catch (Exception ex) when (ex == nested)
                {
                }
            }
        };

        AppDomain.CurrentDomain.FirstChanceException += handler;
        for (int i = 0; i < 2; i++)
        {
            try
            {
                throw outer;
            }
            catch (Exception ex) when (ex == outer)
            {
            }
        }
        AppDomain.CurrentDomain.FirstChanceException -= handler;

        // The exception thrown by the handler must not be reported, and the second
        // outer exception must be reported once the first notification has completed.
        if (outerCount != 2 || nestedCount != 0)
        {
            Console.WriteLine($"Unexpected FirstChanceException notifications: outer {outerCount}, nested {nestedCount}");
            Environment.Exit(Fail);
        }
    }

    static bool FilterWithStackTrace(Exception e)
    {
        var stackTrace = new StackTrace(0, true);
        Console.WriteLine("Test Stacktrace with exception on stack:");
        Console.WriteLine(stackTrace);
        return e.Message == "Testing filter";
    }

    static bool FilterWithGC()
    {
        CreateSomeGarbage();
        GC.Collect();
        CreateSomeGarbage();
        return true;
    }

    static void TestUnwindInFunclet()
    {
        try
        {
            throw new Exception();
        }
        catch (Exception e)
        {
            // x86 pushes the call arguments on the stack and moves the stack pointer.
            // We use a non-inlined call with enough parameters to force this to happen,
            // so we can verify that the unwinder can walk through this funclet. The
            // unwinding is triggered by the GC.Collect call.
            MultiparameterCallWithGC(0, 1, 2, 3, 4);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void MultiparameterCallWithGC(nint a, nint b, nint c, nint d, nint f)
    {
        GC.Collect();
    }
}

