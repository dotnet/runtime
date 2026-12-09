# System.Configuration
Contains types that provide the programming model for handling XML configuration data (`App.config`). This library exists only to support migrating existing .NET Framework code that uses System.Configuration. The [`ConfigurationManager`](https://learn.microsoft.com/dotnet/api/system.configuration.configurationmanager) class provides access to configuration files for client applications.

Documentation can be found at https://learn.microsoft.com/dotnet/api/system.configuration

## Contribution Bar
- [x] [We only consider fixes to maintain or improve quality](../../libraries/README.md#primary-bar)
- [x] [We consider PRs that target this library for new source code analyzers](../../libraries/README.md#secondary-bars)

## Deployment
[System.Configuration ](https://www.nuget.org/packages/System.Configuration.ConfigurationManager) is a NuGet package that gets shipped along with every release of .NET.

## Configuration locks
When a child configuration replaces an inherited collection entry, inherited attribute locks are enforced and retained, including when the replacement omits a locked attribute. Attempts to set a locked attribute throw `ConfigurationErrorsException`.

Duplicate `<appSettings>` entries at the same configuration level retain last-entry-wins behavior. A lock declared only on an earlier duplicate does not apply to a later duplicate at that level. Applications that previously relied on overriding inherited attribute locks must remove the override or change the lock in the parent configuration.