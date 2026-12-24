## About

`Microsoft.NET.WebAssembly.Threading` exposes threading reference assemblies (`System.Threading`, `System.Threading.Thread`, and `System.Threading.ThreadPool`) for WebAssembly projects.

## Key Features

* Bundles threading reference assemblies for WebAssembly targets:
  * `System.Threading.WebAssembly.Threading`
  * `System.Threading.Thread.WebAssembly.Threading`
  * `System.Threading.ThreadPool.WebAssembly.Threading`
* Enables compiling against threading APIs in .NET WebAssembly projects.

## How to Use

This package is consumed by the .NET WebAssembly tooling/SDK when threading support is enabled. In most cases, you do not need to reference it directly.

## Additional Documentation

* [API documentation](https://learn.microsoft.com/dotnet/api/system.threading)

## Feedback & Contributing

`Microsoft.NET.WebAssembly.Threading` is released as open source under the [MIT license](https://licenses.nuget.org/MIT). Bug reports and contributions are welcome at [the GitHub repository](https://github.com/dotnet/runtime).
