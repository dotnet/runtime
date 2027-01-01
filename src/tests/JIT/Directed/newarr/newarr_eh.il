// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// An exception thrown by the newarr helper must be attributed to the EH region of the
// newarr itself, even when the newarr immediately follows another try region.

.assembly extern System.Runtime { .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A ) }
.assembly extern xunit.core {}
.assembly newarr_eh { }

.class public auto ansi abstract sealed NewArrEH extends [System.Runtime]System.Object
{
  .method private static int32 Test(bool takeInnerTry) noinlining
  {
    .locals init (int32 len)
    .try
    {
      ldc.i4 0x7fffffff
      stloc.0
      ldarg.0
      brtrue.s DOTRY
      // Reach the newarr through a branch, with the length on the stack.
      ldloc.0
      br.s ALLOC
    DOTRY:
      .try
      {
        leave.s DONE
      }
      catch [System.Runtime]System.OutOfMemoryException
      {
        // Must not run: the exception is thrown outside of this try region.
        pop
        ldstr "Inner catch ran for an exception thrown outside of its try region"
        newobj instance void [System.Runtime]System.Exception::.ctor(string)
        throw
      }
    ALLOC:
      // Follows the inner try region, so the code for this newarr can immediately follow its last instruction.
      newarr [System.Runtime]System.Int32
      pop
    DONE:
      leave.s FAIL
    }
    catch [System.Runtime]System.OutOfMemoryException
    {
      pop
      leave.s OK
    }
  FAIL:
    ldc.i4 101
    ret
  OK:
    ldc.i4 100
    ret
  }

  .method public static int32 TestEntryPoint()
  {
    .custom instance void [xunit.core]Xunit.FactAttribute::.ctor() = (01 00 00 00)
    .entrypoint
    ldc.i4.0
    call int32 NewArrEH::Test(bool)
    ret
  }
}
