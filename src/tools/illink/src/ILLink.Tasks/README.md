# ILLink.Tasks

This library contains MSBuild tasks that run the ILLink as part of the .NET Core toolchain. It uses the same code as ILLink but exposes the command line arguments as MSBuild properties.

More details about how to use the task is in [docs/](/docs/tools/illink/illink-tasks.md) folder.

`CreateRuntimeRootILLinkDescriptorFile` generates CoreCLR's embedded trimming roots.
For `DEFINE_METHOD` entries with non-generic binder signatures, it uses `metasig.h`
to root the specific overload. Entries with `NoSig` or generic method metasigs
remain name-based, as do property accessors. Exception types root only their
parameterless constructors, which CoreCLR calls when creating runtime throwables.
`ReflectionTypeLoadException`, `RuntimeWrappedException`, and
`TargetInvocationException` remain name-based because they have no parameterless
constructor.

## Building

To build ILLink.Tasks:

```sh
$ dotnet restore illink.slnx
$ dotnet pack illink.slnx
```

To produce a package:
```sh
$ ./eng/dotnet.{sh/ps1} pack illink.slnx
```
