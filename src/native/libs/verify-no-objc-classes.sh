#!/usr/bin/env bash

if (( $# != 2 )); then
  echo "Usage:"
  echo "verify-no-objc-classes.sh <path to library> <path to NM command>"
  exit 1
fi

library=$1
nmCommand=$2

if ! nmOutput=$("$nmCommand" -m "$library"); then
  echo "ERROR: failed to inspect $library for ObjC class definitions." >&2
  exit 2
fi

objCClasses=()
while IFS= read -r line; do
  # ObjC classes (including Swift classes, which are registered as ObjC classes) have
  # process-global names. Local definitions in this library collide if another copy is
  # loaded into the same process (for instance a NativeAOT app that statically links this
  # library and also loads the shared library), so don't define any classes here.
  if [[ $line != *"(undefined)"* && $line =~ (_OBJC_CLASS_\$_|_OBJC_METACLASS_\$_|__DATA__TtC|__METACLASS_DATA__TtC|__IVARS__TtC) ]]; then
    objCClasses+=("$line")
  fi
done <<< "$nmOutput"

if (( ${#objCClasses[@]} != 0 )); then
  echo "ERROR: $library contains ObjC class definitions." >&2
  echo "ObjC and Swift classes have process-global ObjC runtime names and must not be defined in this native library." >&2
  printf '%s\n' "${objCClasses[@]}" >&2
  exit 2
fi
