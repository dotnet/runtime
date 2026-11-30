# ILVerification

The ILVerification library is part of the ILVerify project. See details under [src/coreclr/tools/ILVerify](../ILVerify).

[PACKAGE.md](PACKAGE.md) has an example of using the library. Its API is described in the XML doc comments in its source, starting with [Verifier.cs](Verifier.cs) and [IResolver.cs](IResolver.cs).

The shared type system sources under [src/coreclr/tools/Common](../Common) are compiled into this library too. Apart from `ExceptionStringID`, which `VerificationResult.ExceptionID` returns, their public types are not part of the library's API.

Lifetime analysis distinguishes invalid escapes from missing verification proofs. Validation-only
mode still reports frame-bound references escaping through returns or longer-lived storage, scoped
value-type receivers escaping, and managed-reference type errors. Unknown lifetimes, unresolved
dispatch, incomplete initialization, and other missing lifetime proofs are reported only in full
verification mode. Validation-only calls may rely on a delegate's declared readonly parameters;
full verification additionally requires a proof that cannot be bypassed by reflection or unverified
delegate construction.

Full verification accepts unresolved virtual and interface calls with no byref or lifetime-bearing
actual inputs, including the receiver: their results cannot refer to the caller's stack. This does
not include delegate calls, whose binding rules can weaken readonly return signatures.
The same caveat applies to writable-byref interface returns: a delegate's runtime `Invoke` can
implement an interface method. Those calls still need a fixed target; readonly byref returns
carrying the required signature modifier can use the input-free rule.
