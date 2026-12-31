// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// An exception thrown by a call instruction itself, before the callee starts executing, must be
// attributed to the EH region of the call, even when a try region starts right after the call.

.assembly extern System.Runtime { .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A ) }
.assembly extern xunit.core {}
.assembly CallSiteEH { }

.class public auto ansi abstract sealed CallSiteEH extends [System.Runtime]System.Object
{
  // Invalid IL (stack underflow), so preparing this method for execution throws.
  .method private static void InvalidIL() noinlining
  {
    pop
    ret
  }

  .method private static void CallInvalidIL() noinlining
  {
    call void CallSiteEH::InvalidIL()
    .try
    {
      leave.s DONE
    }
    catch [System.Runtime]System.InvalidProgramException
    {
      // Must not run: the exception is thrown outside of this try region.
      pop
      ldstr "Inner catch ran for an exception thrown outside of its try region"
      newobj instance void [System.Runtime]System.Exception::.ctor(string)
      throw
    }
  DONE:
    ret
  }

  .method private static void InvokeDelegate(class [System.Runtime]System.Action action) noinlining
  {
    // A non-virtual call doesn't get a separate null check of the delegate.
    ldarg.0
    call instance void [System.Runtime]System.Action::Invoke()
    .try
    {
      leave.s DONE
    }
    catch [System.Runtime]System.NullReferenceException
    {
      // Must not run: the exception is thrown outside of this try region.
      pop
      ldstr "Inner catch ran for an exception thrown outside of its try region"
      newobj instance void [System.Runtime]System.Exception::.ctor(string)
      throw
    }
  DONE:
    ret
  }

  .method public static int32 TestEntryPoint()
  {
    .custom instance void [xunit.core]Xunit.FactAttribute::.ctor() = (01 00 00 00)
    .entrypoint
    .try
    {
      call void CallSiteEH::CallInvalidIL()
      leave.s FAIL1
    }
    catch [System.Runtime]System.InvalidProgramException
    {
      pop
      leave.s TEST2
    }
  FAIL1:
    ldc.i4 101
    ret
  TEST2:
    .try
    {
      ldnull
      call void CallSiteEH::InvokeDelegate(class [System.Runtime]System.Action)
      leave.s FAIL2
    }
    catch [System.Runtime]System.NullReferenceException
    {
      pop
      leave.s OK
    }
  FAIL2:
    ldc.i4 102
    ret
  OK:
    ldc.i4 100
    ret
  }
}
