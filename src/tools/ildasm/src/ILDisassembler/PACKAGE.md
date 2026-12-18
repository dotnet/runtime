## About

<!-- A description of the package and where one can find more documentation -->

Microsoft.DotNet.ILDisassembler turns .NET assemblies into Common Intermediate Language (CIL) source text that `ilasm` can reassemble. It exposes the disassembler as a library for tools that inspect or compare IL, without requiring a separate `ildasm` process.

## Key Features

<!-- The key features of this package -->

* Disassemble a PE image into IL source text.
* Disassemble the metadata and IL of mixed-mode (C++/CLI) object files and libraries.
* Control the output with options such as tokens, raw bytes, source lines and a member filter.

## How to Use

<!-- A compelling example on how to use this package with code, as well as any specific guidelines for when to use the package -->

The following example disassembles an assembly and prints the IL.

```csharp
using System;
using System.IO;
using Microsoft.DotNet.ILDisassembler;

using var disassembler = new Disassembler(File.OpenRead("Example.dll"), new Options { ShowTokens = true });
using var output = new StringWriter();
if (!disassembler.Disassemble(output, Console.Error))
{
    throw new InvalidOperationException("Disassembly failed.");
}

Console.WriteLine(output.ToString());
```

## Main Types

<!-- The main types provided in this library -->

The main types provided by this library are:

* `Microsoft.DotNet.ILDisassembler.Disassembler`
* `Microsoft.DotNet.ILDisassembler.Options`

## Additional Documentation

<!-- Links to further documentation -->

* [ECMA-335 - Common Language Infrastructure (CLI)](https://www.ecma-international.org/publications-and-standards/standards/ecma-335)

## Feedback & Contributing

<!-- How to provide feedback on this package and contribute to it -->

Microsoft.DotNet.ILDisassembler is released as open source under the [MIT license](https://licenses.nuget.org/MIT). Bug reports and contributions are welcome at [the GitHub repository](https://github.com/dotnet/runtime).
