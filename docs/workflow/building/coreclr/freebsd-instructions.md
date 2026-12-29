# Build CoreCLR for FreeBSD

This guide covers the available workflows for building CoreCLR for FreeBSD:

* [Cross-build with Docker](#cross-build-with-docker)
* [Cross-build on Linux](#cross-build-on-linux)
* [Build directly on FreeBSD](#build-directly-on-freebsd)
* [Use the FreeBSD .NET package](#use-the-freebsd-net-package)

## Cross-build with Docker

Docker is the simplest and most reproducible workflow. Use the FreeBSD image listed in the
[Docker workflow documentation](/docs/workflow/using-docker.md) and
follow the [FreeBSD Docker cross-build instructions](cross-building.md#cross-compiling-for-freebsd-with-docker).

For example:

```sh
docker run --rm -it \
  -v "$PWD:/runtime" \
  -w /runtime \
  mcr.microsoft.com/dotnet-buildtools/prereqs:azurelinux-4.0-net12.0-cross-freebsd-14-amd64 \
  ./build.sh --subset clr --cross --os freebsd
```

## Cross-build on Linux

Install the normal [Linux prerequisites](/docs/workflow/requirements/linux-requirements.md) and the
additional packages listed in the
[FreeBSD requirements](/docs/workflow/requirements/freebsd-requirements.md#linux-environment).

Create a FreeBSD root filesystem and build with `--cross --os freebsd`, as described in the
[FreeBSD cross-building section](cross-building.md#coreclr-for-freebsd):

```sh
sudo ./eng/common/cross/build-rootfs.sh x64 freebsd14
./build.sh --subset clr --configuration Release --cross --os freebsd
```

Use `--bootstrap` when the host tools needed by the target aren't available from the repository's
last-known-good toolchain. See
[building with bootstrapping](cross-building.md#building-coreclr-with-bootstrapping).

## Build directly on FreeBSD

Install the prerequisites and .NET SDK described in the
[FreeBSD requirements](/docs/workflow/requirements/freebsd-requirements.md).

Confirm that the installed SDK satisfies the version and roll-forward policy in the repository's
[`global.json`](/global.json):

```sh
dotnet --info
```

When it does, build from the repository root using the normal build script:

```sh
./build.sh clr+libs+host -c Debug
```

The FreeBSD package may lag the SDK version required by the current development branch. If it does,
use one of the cross-build workflows above. FreeBSD is a community-supported target and direct builds
aren't covered by the same compatibility guarantees as Microsoft-supported platforms.

## Use the FreeBSD .NET package

FreeBSD Ports contains the community-maintained
[`lang/dotnet`](https://cgit.freebsd.org/ports/tree/lang/dotnet) port. On FreeBSD releases and package
repository branches where a binary package is available, install it with:

```sh
sudo pkg install dotnet
dotnet --info
```

Package availability and .NET versions vary by FreeBSD release and by the `latest` or `quarterly`
package repository. Check before installation:

```sh
pkg search dotnet
```

If a binary package isn't available, build the port:

```sh
cd /usr/ports/lang/dotnet
sudo make install clean
```

The installed SDK replaces the former workflow of downloading `nuget.exe` and using a separate C#
compiler. A normal application can be created, built, and run directly:

```sh
dotnet new console -o hello-freebsd
dotnet run --project hello-freebsd
```

The FreeBSD package is maintained by the FreeBSD community rather than published or supported by
Microsoft.
