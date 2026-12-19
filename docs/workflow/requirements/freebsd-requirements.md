# Requirements to build dotnet/runtime for FreeBSD

This guide lists the prerequisites for cross-building and native FreeBSD development.

## Docker

The repository's FreeBSD cross-build images contain all required build tools. See the
[Docker workflow documentation](/docs/workflow/using-docker.md).

## Linux Environment

Install the normal [Linux prerequisites](/docs/workflow/requirements/linux-requirements.md), plus:

* `libarchive-dev`
* `libbsd-dev`
* `libbz2-dev`
* `liblzma-dev`

These packages are used to construct the FreeBSD cross root filesystem.

## FreeBSD Environment

Install the build tools and native dependencies with FreeBSD's `pkg`:

```sh
sudo pkg install --yes \
  bash \
  brotli \
  cmake \
  dotnet \
  git \
  ggrep \
  icu \
  krb5 \
  libinotify \
  libunwind-devel \
  llvm \
  ninja \
  pkgconf \
  python \
  terminfo-db
```

The `dotnet` package comes from the community-maintained
[`lang/dotnet`](https://cgit.freebsd.org/ports/tree/lang/dotnet) port. Package availability and
versions vary by FreeBSD release and package repository branch. Use `pkg search dotnet` to inspect
the configured repository.

The installed SDK must satisfy the repository's [`global.json`](/global.json). If the package is
older than the SDK required by the current development branch, use the Docker or Linux cross-build
workflow instead of a native build.

The FreeBSD base system provides OpenSSL.
