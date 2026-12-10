# Debugging CoreCLR on Android

This document describes how to debug native CoreCLR code in an Android application using Android Studio.
Managed debugging is currently not supported.

## Prerequisites

Install Android Studio and [build CoreCLR for Android](../building/coreclr/android.md#building-coreclr-for-android).
The instructions below use the
[HelloAndroid sample](../building/coreclr/android.md#building-and-running-a-sample-app), but the same
workflow applies to other debuggable APKs that use the locally built runtime.

## Debug native runtime code

1. Build the runtime and the `HelloAndroid` sample in `Debug` configuration for the target architecture.
2. Locate the runtime library and its debug symbols. For an `arm64` sample build, they are under:

   ```text
   <repo-root>/artifacts/bin/AndroidSampleApp/arm64/Debug/android-arm64/publish/
   ```

3. If the symbols are in `libcoreclr.so.dbg`, copy or rename that file to `libcoreclr.so.so`.
   Android Studio's file picker only shows files with a `.so` extension.
4. In Android Studio, select **Profile or Debug APK** and open the sample APK. For an `arm64` build:

   ```text
   <repo-root>/artifacts/bin/AndroidSampleApp/arm64/Debug/android-arm64/Bundle/bin/HelloAndroid.apk
   ```

5. In the project pane, expand **HelloAndroid > cpp > libcoreclr** and open `libcoreclr.so`.

   ![Adding CoreCLR debug symbols](./android-studio-coreclr-debug-symbols-adding.png)

6. In the **Debug Symbols** pane, select **Add**, then select the renamed `libcoreclr.so.so`.
7. Map the source root to the matching dotnet/runtime checkout when prompted. Once the symbols are
   loaded, Android Studio shows the CoreCLR source files.

   ![CoreCLR debug symbols loaded](./android-studio-coreclr-debug-symbols-added.png)

8. Set a breakpoint in native runtime code. For example, open `exports.cpp` and set a breakpoint in
   `coreclr_initialize`.
9. In **Run > Edit Configurations > Debugger**, select a debug type that includes native code, then
   launch the debug session.

   ![Debugging CoreCLR](./android-studio-coreclr-debugging.png)

## Keep symbols in the runtime library

Steps 3 and 6 can be skipped if CoreCLR is built without stripping debug symbols into a separate
`libcoreclr.so.dbg` file. Pass `-keepnativesymbols` when building the runtime:

```bash
./build.sh clr.runtime+clr.alljits+clr.corelib+clr.nativecorelib+clr.tools+clr.packages+libs \
  -os android -arch <x64|arm64> -c Debug -keepnativesymbols
```

Debugging an optimized release build can prevent the debugger from displaying some local variables.
