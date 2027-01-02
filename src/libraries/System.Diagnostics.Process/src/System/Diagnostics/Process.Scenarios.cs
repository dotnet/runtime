// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace System.Diagnostics
{
    public partial class Process
    {
        /// <summary>
        /// Starts the process described by <paramref name="startInfo"/>, releases all associated resources,
        /// and returns the process ID.
        /// </summary>
        /// <param name="startInfo">The <see cref="ProcessStartInfo"/> that contains the information used to start the process.</param>
        /// <returns>The process ID of the started process.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="startInfo"/> is <see langword="null"/>.</exception>
        /// <exception cref="InvalidOperationException">
        /// <para>One or more of <see cref="ProcessStartInfo.RedirectStandardInput"/>,
        /// <see cref="ProcessStartInfo.RedirectStandardOutput"/>, or
        /// <see cref="ProcessStartInfo.RedirectStandardError"/> is set to <see langword="true"/>.
        /// Stream redirection is not supported in fire-and-forget scenarios because redirected streams
        /// must be drained to avoid deadlocks.</para>
        /// <para>-or-</para>
        /// <para><see cref="ProcessStartInfo.UseShellExecute"/> is set to <see langword="true"/>.
        /// Shell execution is not supported in fire-and-forget scenarios because on Windows it may not
        /// create a new process, making it impossible to return a valid process ID.</para>
        /// </exception>
        /// <remarks>
        /// <para>
        /// When a standard handle (<see cref="ProcessStartInfo.StandardInputHandle"/>,
        /// <see cref="ProcessStartInfo.StandardOutputHandle"/>, or <see cref="ProcessStartInfo.StandardErrorHandle"/>)
        /// is not provided, it is redirected to the null file by default.
        /// </para>
        /// <para>
        /// This method is designed for fire-and-forget scenarios where the caller wants to launch a process
        /// and does not need to interact with it further. It starts the process, releases all associated
        /// resources, and returns the process ID. The started process continues to run independently.
        /// </para>
        /// </remarks>
        [UnsupportedOSPlatform("ios")]
        [UnsupportedOSPlatform("tvos")]
        [SupportedOSPlatform("maccatalyst")]
        public static int StartAndForget(ProcessStartInfo startInfo)
        {
            ArgumentNullException.ThrowIfNull(startInfo);

            ThrowIfUseShellExecute(startInfo, nameof(StartAndForget));

            using SafeProcessHandle processHandle = SafeProcessHandle.Start(startInfo, fallbackToNull: true);
            return processHandle.ProcessId;
        }

        /// <summary>
        /// Starts a process with the specified file name and optional arguments, releases all associated resources,
        /// and returns the process ID.
        /// </summary>
        /// <param name="fileName">The name of the application or document to start.</param>
        /// <param name="arguments">
        /// The command-line arguments to pass to the process. Pass <see langword="null"/> or an empty sequence
        /// to start the process without additional arguments.
        /// </param>
        /// <returns>The process ID of the started process.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="fileName"/> is <see langword="null"/>.</exception>
        /// <remarks>
        /// <para>
        /// This method is designed for fire-and-forget scenarios where the caller wants to launch a process
        /// and does not need to interact with it further. It starts the process, captures its process ID,
        /// releases all associated resources, and returns the process ID. The started process continues to
        /// run independently.
        /// </para>
        /// <para>
        /// Standard handles are redirected to the null file by default.
        /// </para>
        /// </remarks>
        [UnsupportedOSPlatform("ios")]
        [UnsupportedOSPlatform("tvos")]
        [SupportedOSPlatform("maccatalyst")]
        public static int StartAndForget(string fileName, IEnumerable<string>? arguments = null)
            => StartAndForget(CreateStartInfo(fileName, arguments));

        /// <summary>
        /// Starts the process described by <paramref name="startInfo"/>, waits for it to exit, and returns its exit status.
        /// </summary>
        /// <param name="startInfo">The <see cref="ProcessStartInfo"/> that contains the information used to start the process.</param>
        /// <param name="timeout">
        /// The maximum amount of time to wait for the process to exit.
        /// When <see langword="null"/>, waits indefinitely.
        /// If the process does not exit within the specified timeout, it is killed.
        /// </param>
        /// <returns>The exit status of the process.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="startInfo"/> is <see langword="null"/>.</exception>
        /// <exception cref="InvalidOperationException">
        /// <para><see cref="ProcessStartInfo.UseShellExecute"/> is set to <see langword="true"/>.</para>
        /// <para>-or-</para>
        /// <para><see cref="ProcessStartInfo.StartSuspended"/> is set to <see langword="true"/>.</para>
        /// </exception>
        [UnsupportedOSPlatform("ios")]
        [UnsupportedOSPlatform("tvos")]
        [SupportedOSPlatform("maccatalyst")]
        public static ProcessExitStatus Run(ProcessStartInfo startInfo, TimeSpan? timeout = default)
        {
            ArgumentNullException.ThrowIfNull(startInfo);

            ThrowIfUseShellExecute(startInfo, nameof(Run));
            ThrowIfStartSuspended(startInfo, nameof(Run));

            using SafeProcessHandle processHandle = SafeProcessHandle.Start(startInfo);

            return timeout.HasValue
                ? processHandle.WaitForExitOrKillOnTimeout(timeout.Value)
                : processHandle.WaitForExit();
        }

        /// <summary>
        /// Starts a process with the specified file name and optional arguments, waits for it to exit, and returns its exit status.
        /// </summary>
        /// <param name="fileName">The name of the application or document to start.</param>
        /// <param name="arguments">
        /// The command-line arguments to pass to the process. Pass <see langword="null"/> or an empty sequence
        /// to start the process without additional arguments.
        /// </param>
        /// <param name="silent">
        /// When <see langword="true"/>, redirects standard input, output, and error to the null device,
        /// ensuring the process produces no visible console output.
        /// When <see langword="false"/>, the process inherits standard handles from the parent.
        /// </param>
        /// <param name="timeout">
        /// The maximum amount of time to wait for the process to exit.
        /// When <see langword="null"/>, waits indefinitely.
        /// If the process does not exit within the specified timeout, it is killed.
        /// </param>
        /// <returns>The exit status of the process.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="fileName"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException"><paramref name="fileName"/> is empty.</exception>
        [UnsupportedOSPlatform("ios")]
        [UnsupportedOSPlatform("tvos")]
        [SupportedOSPlatform("maccatalyst")]
        public static ProcessExitStatus Run(string fileName, IEnumerable<string>? arguments = null, bool silent = false, TimeSpan? timeout = default)
        {
            ProcessStartInfo startInfo = CreateStartInfo(fileName, arguments);

            using SafeFileHandle? nullHandle = silent ? File.OpenNullHandle() : null;
            startInfo.StandardInputHandle = nullHandle;
            startInfo.StandardOutputHandle = nullHandle;
            startInfo.StandardErrorHandle = nullHandle;

            return Run(startInfo, timeout);
        }

        /// <summary>
        /// Asynchronously starts the process described by <paramref name="startInfo"/>, waits for it to exit, and returns its exit status.
        /// </summary>
        /// <param name="startInfo">The <see cref="ProcessStartInfo"/> that contains the information used to start the process.</param>
        /// <param name="cancellationToken">
        /// A token to cancel the asynchronous operation.
        /// If the token is canceled, the process is killed.
        /// </param>
        /// <returns>A task that represents the asynchronous operation. The value of the task contains the exit status of the process.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="startInfo"/> is <see langword="null"/>.</exception>
        /// <exception cref="InvalidOperationException">
        /// <para><see cref="ProcessStartInfo.UseShellExecute"/> is set to <see langword="true"/>.</para>
        /// <para>-or-</para>
        /// <para><see cref="ProcessStartInfo.StartSuspended"/> is set to <see langword="true"/>.</para>
        /// </exception>
        [UnsupportedOSPlatform("ios")]
        [UnsupportedOSPlatform("tvos")]
        [SupportedOSPlatform("maccatalyst")]
        public static async Task<ProcessExitStatus> RunAsync(ProcessStartInfo startInfo, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(startInfo);

            ThrowIfUseShellExecute(startInfo, nameof(RunAsync));
            ThrowIfStartSuspended(startInfo, nameof(RunAsync));

            using SafeProcessHandle processHandle = SafeProcessHandle.Start(startInfo);

            return await processHandle.WaitForExitOrKillOnCancellationAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Asynchronously starts a process with the specified file name and optional arguments, waits for it to exit, and returns its exit status.
        /// </summary>
        /// <param name="fileName">The name of the application or document to start.</param>
        /// <param name="arguments">
        /// The command-line arguments to pass to the process. Pass <see langword="null"/> or an empty sequence
        /// to start the process without additional arguments.
        /// </param>
        /// <param name="silent">
        /// When <see langword="true"/>, redirects standard input, output, and error to the null device,
        /// ensuring the process produces no visible console output.
        /// When <see langword="false"/>, the process inherits standard handles from the parent.
        /// </param>
        /// <param name="cancellationToken">
        /// A token to cancel the asynchronous operation.
        /// If the token is canceled, the process is killed.
        /// </param>
        /// <returns>A task that represents the asynchronous operation. The value of the task contains the exit status of the process.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="fileName"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException"><paramref name="fileName"/> is empty.</exception>
        [UnsupportedOSPlatform("ios")]
        [UnsupportedOSPlatform("tvos")]
        [SupportedOSPlatform("maccatalyst")]
        public static async Task<ProcessExitStatus> RunAsync(string fileName, IEnumerable<string>? arguments = null, bool silent = false, CancellationToken cancellationToken = default)
        {
            ProcessStartInfo startInfo = CreateStartInfo(fileName, arguments);

            using SafeFileHandle? nullHandle = silent ? File.OpenNullHandle() : null;
            startInfo.StandardInputHandle = nullHandle;
            startInfo.StandardOutputHandle = nullHandle;
            startInfo.StandardErrorHandle = nullHandle;

            return await RunAsync(startInfo, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Starts the process described by <paramref name="startInfo"/>, captures its standard output and error,
        /// waits for it to exit, and returns the captured text and exit status.
        /// </summary>
        /// <param name="startInfo">The <see cref="ProcessStartInfo"/> that contains the information used to start the process.</param>
        /// <param name="timeout">
        /// The maximum amount of time to wait for the process to exit.
        /// When <see langword="null"/>, waits indefinitely.
        /// If the process does not exit within the specified timeout, it is killed.
        /// </param>
        /// <returns>The captured text output and exit status of the process.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="startInfo"/> is <see langword="null"/>.</exception>
        /// <exception cref="InvalidOperationException">
        /// <para><see cref="ProcessStartInfo.UseShellExecute"/> is set to <see langword="true"/>.</para>
        /// <para>-or-</para>
        /// <para><see cref="ProcessStartInfo.StartSuspended"/> is set to <see langword="true"/>.</para>
        /// <para>-or-</para>
        /// <para><see cref="ProcessStartInfo.RedirectStandardOutput"/> or <see cref="ProcessStartInfo.RedirectStandardError"/> is not set to <see langword="true"/>.</para>
        /// </exception>
        [UnsupportedOSPlatform("ios")]
        [UnsupportedOSPlatform("tvos")]
        [SupportedOSPlatform("maccatalyst")]
        public static ProcessTextOutput RunAndCaptureText(ProcessStartInfo startInfo, TimeSpan? timeout = default)
        {
            ArgumentNullException.ThrowIfNull(startInfo);

            ThrowIfUseShellExecute(startInfo, nameof(RunAndCaptureText));
            ThrowIfStartSuspended(startInfo, nameof(RunAndCaptureText));
            ThrowIfNotRedirected(startInfo, nameof(RunAndCaptureText));

            long startTimestamp = Stopwatch.GetTimestamp();

            using Process process = Start(startInfo)!;

            string standardOutput, standardError;
            try
            {
                (standardOutput, standardError) = process.ReadAllText(timeout);
            }
            catch
            {
                try { process.Kill(); } catch { }
                throw;
            }

            ProcessExitStatus exitStatus = WaitForExitWithRemainingTimeout(process.SafeHandle, timeout, startTimestamp);

            return new ProcessTextOutput(exitStatus, standardOutput, standardError, process.Id);
        }

        /// <summary>
        /// Starts a process with the specified file name and optional arguments, captures its standard output and error,
        /// waits for it to exit, and returns the captured text and exit status.
        /// </summary>
        /// <param name="fileName">The name of the application or document to start.</param>
        /// <param name="arguments">
        /// The command-line arguments to pass to the process. Pass <see langword="null"/> or an empty sequence
        /// to start the process without additional arguments.
        /// </param>
        /// <param name="timeout">
        /// The maximum amount of time to wait for the process to exit.
        /// When <see langword="null"/>, waits indefinitely.
        /// If the process does not exit within the specified timeout, it is killed.
        /// </param>
        /// <returns>The captured text output and exit status of the process.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="fileName"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException"><paramref name="fileName"/> is empty.</exception>
        [UnsupportedOSPlatform("ios")]
        [UnsupportedOSPlatform("tvos")]
        [SupportedOSPlatform("maccatalyst")]
        public static ProcessTextOutput RunAndCaptureText(string fileName, IEnumerable<string>? arguments = null, TimeSpan? timeout = default)
            => RunAndCaptureText(CreateStartInfoForCapture(fileName, arguments), timeout);

        /// <summary>
        /// Asynchronously starts the process described by <paramref name="startInfo"/>, captures its standard output and error,
        /// waits for it to exit, and returns the captured text and exit status.
        /// </summary>
        /// <param name="startInfo">The <see cref="ProcessStartInfo"/> that contains the information used to start the process.</param>
        /// <param name="cancellationToken">
        /// A token to cancel the asynchronous operation.
        /// If the token is canceled, the process is killed.
        /// </param>
        /// <returns>A task that represents the asynchronous operation. The value of the task contains the captured text output and exit status of the process.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="startInfo"/> is <see langword="null"/>.</exception>
        /// <exception cref="InvalidOperationException">
        /// <para><see cref="ProcessStartInfo.UseShellExecute"/> is set to <see langword="true"/>.</para>
        /// <para>-or-</para>
        /// <para><see cref="ProcessStartInfo.StartSuspended"/> is set to <see langword="true"/>.</para>
        /// <para>-or-</para>
        /// <para><see cref="ProcessStartInfo.RedirectStandardOutput"/> or <see cref="ProcessStartInfo.RedirectStandardError"/> is not set to <see langword="true"/>.</para>
        /// </exception>
        [UnsupportedOSPlatform("ios")]
        [UnsupportedOSPlatform("tvos")]
        [SupportedOSPlatform("maccatalyst")]
        public static async Task<ProcessTextOutput> RunAndCaptureTextAsync(ProcessStartInfo startInfo, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(startInfo);

            ThrowIfUseShellExecute(startInfo, nameof(RunAndCaptureTextAsync));
            ThrowIfStartSuspended(startInfo, nameof(RunAndCaptureTextAsync));
            ThrowIfNotRedirected(startInfo, nameof(RunAndCaptureTextAsync));

            using Process process = Start(startInfo)!;

            string standardOutput, standardError;
            try
            {
                (standardOutput, standardError) = await process.ReadAllTextAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                try { process.Kill(); } catch { }
                throw;
            }

            ProcessExitStatus exitStatus = await process.SafeHandle.WaitForExitOrKillOnCancellationAsync(cancellationToken).ConfigureAwait(false);

            return new ProcessTextOutput(exitStatus, standardOutput, standardError, process.Id);
        }

        /// <summary>
        /// Asynchronously starts a process with the specified file name and optional arguments, captures its standard output and error,
        /// waits for it to exit, and returns the captured text and exit status.
        /// </summary>
        /// <param name="fileName">The name of the application or document to start.</param>
        /// <param name="arguments">
        /// The command-line arguments to pass to the process. Pass <see langword="null"/> or an empty sequence
        /// to start the process without additional arguments.
        /// </param>
        /// <param name="cancellationToken">
        /// A token to cancel the asynchronous operation.
        /// If the token is canceled, the process is killed.
        /// </param>
        /// <returns>A task that represents the asynchronous operation. The value of the task contains the captured text output and exit status of the process.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="fileName"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException"><paramref name="fileName"/> is empty.</exception>
        [UnsupportedOSPlatform("ios")]
        [UnsupportedOSPlatform("tvos")]
        [SupportedOSPlatform("maccatalyst")]
        public static Task<ProcessTextOutput> RunAndCaptureTextAsync(string fileName, IEnumerable<string>? arguments = null, CancellationToken cancellationToken = default)
            => RunAndCaptureTextAsync(CreateStartInfoForCapture(fileName, arguments), cancellationToken);

        /// <summary>
        /// Starts the process described by <paramref name="startInfo"/>, captures its standard output and error
        /// combined into a single stream, waits for it to exit, and returns the captured text and exit status.
        /// </summary>
        /// <param name="startInfo">The <see cref="ProcessStartInfo"/> that contains the information used to start the process.</param>
        /// <param name="timeout">
        /// The maximum amount of time to wait for the process to exit.
        /// When <see langword="null"/>, waits indefinitely.
        /// If the process does not exit within the specified timeout, it is killed.
        /// </param>
        /// <returns>
        /// The captured text output and exit status of the process.
        /// <see cref="ProcessTextOutput.StandardOutput"/> and <see cref="ProcessTextOutput.StandardError"/>
        /// both return the same combined text.
        /// </returns>
        /// <remarks>
        /// Standard output and standard error of the child process are redirected to the same pipe,
        /// so the captured text preserves the order in which the process wrote to them.
        /// The text is decoded using <see cref="ProcessStartInfo.StandardOutputEncoding"/>;
        /// <see cref="ProcessStartInfo.StandardErrorEncoding"/> is ignored.
        /// </remarks>
        /// <exception cref="ArgumentNullException"><paramref name="startInfo"/> is <see langword="null"/>.</exception>
        /// <exception cref="InvalidOperationException">
        /// <para><see cref="ProcessStartInfo.UseShellExecute"/> is set to <see langword="true"/>.</para>
        /// <para>-or-</para>
        /// <para><see cref="ProcessStartInfo.StartSuspended"/> is set to <see langword="true"/>.</para>
        /// <para>-or-</para>
        /// <para><see cref="ProcessStartInfo.RedirectStandardOutput"/> or <see cref="ProcessStartInfo.RedirectStandardError"/> is not set to <see langword="true"/>.</para>
        /// <para>-or-</para>
        /// <para><see cref="ProcessStartInfo.StandardOutputHandle"/> or <see cref="ProcessStartInfo.StandardErrorHandle"/> is set.</para>
        /// <para>-or-</para>
        /// <para><see cref="ProcessStartInfo.RedirectStandardInput"/> is set to <see langword="true"/>.</para>
        /// </exception>
        /// <exception cref="TimeoutException">The output was not fully read within the specified <paramref name="timeout"/>.</exception>
        [UnsupportedOSPlatform("ios")]
        [UnsupportedOSPlatform("tvos")]
        [SupportedOSPlatform("maccatalyst")]
        public static ProcessTextOutput RunAndCaptureCombinedText(ProcessStartInfo startInfo, TimeSpan? timeout = default)
        {
            ArgumentNullException.ThrowIfNull(startInfo);

            int timeoutMs = timeout.HasValue
                ? ProcessUtils.ToTimeoutMilliseconds(timeout.Value)
                : Timeout.Infinite;

            long startTimestamp = Stopwatch.GetTimestamp();

            using SafeProcessHandle processHandle = StartWithCombinedOutput(startInfo, nameof(RunAndCaptureCombinedText), out SafeFileHandle readHandle);
            using (readHandle)
            {
                byte[] buffer = ArrayPool<byte>.Shared.Rent(InitialReadAllBufferSize);
                int bytesRead = 0;

                try
                {
                    try
                    {
                        ReadPipe(readHandle, timeoutMs, ref buffer, ref bytesRead);
                    }
                    catch
                    {
                        try { processHandle.Kill(); } catch { }
                        throw;
                    }

                    ProcessExitStatus exitStatus = WaitForExitWithRemainingTimeout(processHandle, timeout, startTimestamp);
                    string text = GetCombinedOutputEncoding(startInfo).GetString(buffer, 0, bytesRead);

                    return new ProcessTextOutput(exitStatus, text, text, processHandle.ProcessId);
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(buffer);
                }
            }
        }

        /// <summary>
        /// Asynchronously starts the process described by <paramref name="startInfo"/>, captures its standard output and error
        /// combined into a single stream, waits for it to exit, and returns the captured text and exit status.
        /// </summary>
        /// <param name="startInfo">The <see cref="ProcessStartInfo"/> that contains the information used to start the process.</param>
        /// <param name="cancellationToken">
        /// A token to cancel the asynchronous operation.
        /// If the token is canceled, the process is killed.
        /// </param>
        /// <returns>
        /// A task that represents the asynchronous operation. The value of the task contains the captured text output and exit status of the process.
        /// <see cref="ProcessTextOutput.StandardOutput"/> and <see cref="ProcessTextOutput.StandardError"/>
        /// both return the same combined text.
        /// </returns>
        /// <remarks>
        /// Standard output and standard error of the child process are redirected to the same pipe,
        /// so the captured text preserves the order in which the process wrote to them.
        /// The text is decoded using <see cref="ProcessStartInfo.StandardOutputEncoding"/>;
        /// <see cref="ProcessStartInfo.StandardErrorEncoding"/> is ignored.
        /// </remarks>
        /// <exception cref="ArgumentNullException"><paramref name="startInfo"/> is <see langword="null"/>.</exception>
        /// <exception cref="InvalidOperationException">
        /// <para><see cref="ProcessStartInfo.UseShellExecute"/> is set to <see langword="true"/>.</para>
        /// <para>-or-</para>
        /// <para><see cref="ProcessStartInfo.StartSuspended"/> is set to <see langword="true"/>.</para>
        /// <para>-or-</para>
        /// <para><see cref="ProcessStartInfo.RedirectStandardOutput"/> or <see cref="ProcessStartInfo.RedirectStandardError"/> is not set to <see langword="true"/>.</para>
        /// <para>-or-</para>
        /// <para><see cref="ProcessStartInfo.StandardOutputHandle"/> or <see cref="ProcessStartInfo.StandardErrorHandle"/> is set.</para>
        /// <para>-or-</para>
        /// <para><see cref="ProcessStartInfo.RedirectStandardInput"/> is set to <see langword="true"/>.</para>
        /// </exception>
        [UnsupportedOSPlatform("ios")]
        [UnsupportedOSPlatform("tvos")]
        [SupportedOSPlatform("maccatalyst")]
        public static async Task<ProcessTextOutput> RunAndCaptureCombinedTextAsync(ProcessStartInfo startInfo, CancellationToken cancellationToken = default)
        {
            using SafeProcessHandle processHandle = StartWithCombinedOutput(startInfo, nameof(RunAndCaptureCombinedTextAsync), out SafeFileHandle readHandle);
            using FileStream stream = new(readHandle, FileAccess.Read, bufferSize: 0, readHandle.IsAsync);

            ArraySegment<byte> output;
            try
            {
                output = await ReadPipeToBufferAsync(stream, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                try { processHandle.Kill(); } catch { }
                throw;
            }

            try
            {
                ProcessExitStatus exitStatus = await processHandle.WaitForExitOrKillOnCancellationAsync(cancellationToken).ConfigureAwait(false);
                string text = GetCombinedOutputEncoding(startInfo).GetString(output.AsSpan());

                return new ProcessTextOutput(exitStatus, text, text, processHandle.ProcessId);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(output.Array!);
            }
        }

        /// <summary>
        /// Starts the process with both standard output and standard error redirected to the write end of a single pipe
        /// and returns the read end of that pipe. The caller owns both returned handles.
        /// </summary>
        [UnsupportedOSPlatform("ios")]
        [UnsupportedOSPlatform("tvos")]
        [SupportedOSPlatform("maccatalyst")]
        private static SafeProcessHandle StartWithCombinedOutput(ProcessStartInfo startInfo, string methodName, out SafeFileHandle readHandle)
        {
            ArgumentNullException.ThrowIfNull(startInfo);

            ThrowIfUseShellExecute(startInfo, methodName);
            ThrowIfStartSuspended(startInfo, methodName);
            ThrowIfNotRedirected(startInfo, methodName);

            if (startInfo.RedirectStandardInput)
            {
                throw new InvalidOperationException(SR.Format(SR.RedirectStandardInputNotSupportedForScenario, methodName));
            }

            startInfo.ThrowIfInvalid(out _, out SafeHandle[]? inheritedHandles);

            if (!ProcessUtils.PlatformSupportsProcessStartAndKill)
            {
                throw new PlatformNotSupportedException();
            }

            SerializationGuard.ThrowIfDeserializationInProgress("AllowProcessCreation", ref ProcessUtils.s_cachedSerializationSwitch);

            SafeFileHandle writeHandle;

            // See the comment in Process.Start about non-atomic non-inheritable pipe creation.
            bool requiresLock = !ProcessUtils.SupportsAtomicNonInheritablePipeCreation;
            if (requiresLock)
            {
                ProcessUtils.s_processStartLock.EnterWriteLock();
            }

            try
            {
                SafeFileHandle.CreateAnonymousPipe(out readHandle, out writeHandle, asyncRead: true);
            }
            finally
            {
                if (requiresLock)
                {
                    ProcessUtils.s_processStartLock.ExitWriteLock();
                }
            }

            try
            {
                SafeFileHandle? inputHandle = startInfo.StandardInputHandle;
                using SafeFileHandle? nullDeviceHandle = inputHandle is null && startInfo.StartDetached ? File.OpenNullHandle() : null;
                inputHandle ??= nullDeviceHandle ?? (ProcessUtils.PlatformSupportsConsole ? Console.OpenStandardInputHandle() : null);

                ProcessStartInfo.ValidateInheritedHandles(inputHandle, writeHandle, writeHandle, inheritedHandles);

                return SafeProcessHandle.StartCore(startInfo, inputHandle, writeHandle, writeHandle, inheritedHandles);
            }
            catch
            {
                readHandle.Dispose();
                throw;
            }
            finally
            {
                // The parent must close its copy of the write end, otherwise it would never observe EOF.
                writeHandle.Dispose();
            }
        }

        private static Encoding GetCombinedOutputEncoding(ProcessStartInfo startInfo)
            => startInfo.StandardOutputEncoding ?? GetStandardOutputEncoding();

        [UnsupportedOSPlatform("ios")]
        [UnsupportedOSPlatform("tvos")]
        [SupportedOSPlatform("maccatalyst")]
        private static ProcessExitStatus WaitForExitWithRemainingTimeout(SafeProcessHandle processHandle, TimeSpan? timeout, long startTimestamp)
        {
            if (!timeout.HasValue || timeout.Value == Timeout.InfiniteTimeSpan)
            {
                return processHandle.WaitForExit();
            }

            TimeSpan elapsed = Stopwatch.GetElapsedTime(startTimestamp);
            TimeSpan remaining = timeout.Value - elapsed;
            remaining = remaining >= TimeSpan.Zero ? remaining : TimeSpan.Zero;

            return processHandle.WaitForExitOrKillOnTimeout(remaining);
        }

        private static ProcessStartInfo CreateStartInfo(string fileName, IEnumerable<string>? arguments)
        {
            ArgumentException.ThrowIfNullOrEmpty(fileName);

            return arguments is not null ? new ProcessStartInfo(fileName, arguments) : new ProcessStartInfo(fileName);
        }

        private static ProcessStartInfo CreateStartInfoForCapture(string fileName, IEnumerable<string>? arguments)
        {
            ProcessStartInfo startInfo = CreateStartInfo(fileName, arguments);
            startInfo.RedirectStandardOutput = true;
            startInfo.RedirectStandardError = true;

            return startInfo;
        }

        private static void ThrowIfUseShellExecute(ProcessStartInfo startInfo, string methodName)
        {
            if (startInfo.UseShellExecute)
            {
                throw new InvalidOperationException(SR.Format(SR.UseShellExecuteNotSupportedForScenario, methodName));
            }
        }

        private static void ThrowIfStartSuspended(ProcessStartInfo startInfo, string methodName)
        {
#pragma warning disable CA1416 // StartSuspended getter works on all platforms
            if (startInfo.StartSuspended)
#pragma warning restore CA1416
            {
                throw new InvalidOperationException(SR.Format(SR.StartSuspendedNotSupportedForScenario, methodName));
            }
        }

        private static void ThrowIfNotRedirected(ProcessStartInfo startInfo, string methodName)
        {
            if (!startInfo.RedirectStandardOutput || !startInfo.RedirectStandardError)
            {
                throw new InvalidOperationException(SR.Format(SR.RedirectStandardOutputAndErrorRequired, methodName));
            }
        }
    }
}
