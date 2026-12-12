# Microsoft.Extensions.Primitives

`Microsoft.Extensions.Primitives` contains isolated types that are used in many places within console or ASP.NET Core applications using framework extensions.

Commonly Used Types:
- Microsoft.Extensions.Primitives.IChangeToken
- Microsoft.Extensions.Primitives.StringValues
- Microsoft.Extensions.Primitives.StringSegment

## Contribution Bar
- [x] [We consider new features, new APIs, bug fixes, and performance changes](https://github.com/dotnet/runtime/tree/main/src/libraries#contribution-bar)

The APIs and functionality are mature, but do get extended occasionally.

## Deployment
[Microsoft.Extensions.Primitives](https://www.nuget.org/packages/Microsoft.Extensions.Primitives) is included in the .NET shared framework (`Microsoft.NETCore.App`) starting with .NET 11; in .NET 10 and earlier, it was included in the ASP.NET Core shared framework. The package is deployed as out-of-band (OOB) too and can be referenced into projects directly.
