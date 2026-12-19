// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

/**
This is meant to contain useful utilities for IO related work in ReparsePoints
 - MountVolume
 - Encryption
**/
#define TRACE
#define DEBUG

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
#if !NETFRAMEWORK
using System.IO.Enumeration;
#endif
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Xunit;

public static partial class MountHelper
{
    [DllImport("kernel32.dll", EntryPoint = "GetVolumeNameForVolumeMountPointW", CharSet = CharSet.Unicode, BestFitMapping = false, SetLastError = true)]
    private static extern unsafe bool GetVolumeNameForVolumeMountPoint(string volumeName, StringBuilder uniqueVolumeName, int uniqueNameBufferCapacity);
    // unique volume name must be "\\?\Volume{GUID}\"
    [DllImport("kernel32.dll", EntryPoint = "SetVolumeMountPointW", CharSet = CharSet.Unicode, BestFitMapping = false, SetLastError = true)]
    private static extern unsafe bool SetVolumeMountPoint(string mountPoint, string uniqueVolumeName);
    [DllImport("kernel32.dll", EntryPoint = "DeleteVolumeMountPointW", CharSet = CharSet.Unicode, BestFitMapping = false, SetLastError = true)]
    private static extern unsafe bool DeleteVolumeMountPoint(string mountPoint);

    // Helper for ConditionalClass attributes
    internal static bool IsSubstAvailable => PlatformDetection.IsSubstAvailable;

    /// <summary>
    /// Verifies that hard link creation is supported on the file system.
    /// </summary>
    internal static bool CanCreateHardLinks => s_canCreateHardLinks.Value;

    private static readonly Lazy<bool> s_canCreateHardLinks = new Lazy<bool>(() =>
    {
        bool success = true;

        // Verify file hard link creation
        string path = Path.GetTempFileName();
        string linkPath = path + ".link";
        success = CreateHardLink(linkPath: linkPath, targetPath: path);
        try { File.Delete(path); } catch { }
        try { File.Delete(linkPath); } catch { }

        return success;
    });

    /// <summary>
    /// In some cases (such as when running without elevated privileges),
    /// the symbolic link may fail to create. Only run this test if it creates
    /// links successfully.
    /// </summary>
    internal static bool CanCreateSymbolicLinks => s_canCreateSymbolicLinks.Value;

    private static readonly Lazy<bool> s_canCreateSymbolicLinks = new Lazy<bool>(() =>
    {
        bool success = true;

        // Verify file symlink creation
        string path = Path.GetTempFileName();
        string linkPath = path + ".link";
        success = CreateSymbolicLink(linkPath: linkPath, targetPath: path, isDirectory: false);
        try { File.Delete(path); } catch { }
        try { File.Delete(linkPath); } catch { }

        // Verify directory symlink creation
        path = Path.GetTempFileName();
        linkPath = path + ".link";
        success = success && CreateSymbolicLink(linkPath: linkPath, targetPath: path, isDirectory: true);
        try { Directory.Delete(path); } catch { }
        try { Directory.Delete(linkPath); } catch { }

        // Reduce the risk we accidentally stop running these altogether
        // on Windows, due to a bug in CreateSymbolicLink
        if (!success && PlatformDetection.IsWindows)
            Assert.False(PlatformDetection.IsPrivilegedProcess);

        return success;
    });

    /// <summary>Creates a hard link using command line tools.</summary>
    public static bool CreateHardLink(string linkPath, string targetPath)
    {
        // It's easy to get the parameters backwards.
        Assert.EndsWith(".link", linkPath);
        if (linkPath != targetPath) // testing loop
            Assert.False(targetPath.EndsWith(".link"), $"{targetPath} should not end with .link");

#if NETFRAMEWORK
        bool isWindows = true;
#else
        if (!IsProcessStartSupported())
        {
            return false;
        }

        bool isWindows = OperatingSystem.IsWindows();
#endif

        using Process hardLinkProcess = new Process();
        if (isWindows)
        {
            hardLinkProcess.StartInfo.FileName = "cmd";
            hardLinkProcess.StartInfo.Arguments = string.Format("/c mklink /H \"{0}\" \"{1}\"", linkPath, targetPath);
        }
        else
        {
            hardLinkProcess.StartInfo.FileName = LnPath;
            hardLinkProcess.StartInfo.Arguments = string.Format("\"{0}\" \"{1}\"", targetPath, linkPath);
        }
        hardLinkProcess.StartInfo.UseShellExecute = false;
        hardLinkProcess.StartInfo.RedirectStandardOutput = true;

        hardLinkProcess.Start();

        hardLinkProcess.WaitForExit();

        return hardLinkProcess.ExitCode == 0;
    }

    /// <summary>Creates a symbolic link using command line tools.</summary>
    public static bool CreateSymbolicLink(string linkPath, string targetPath, bool isDirectory)
    {
        // It's easy to get the parameters backwards.
        Assert.EndsWith(".link", linkPath);
        if (linkPath != targetPath) // testing loop
            Assert.False(targetPath.EndsWith(".link"), $"{targetPath} should not end with .link");

#if NETFRAMEWORK
        bool isWindows = true;
#else
        if (!IsProcessStartSupported())
        {
            return false;
        }

        bool isWindows = OperatingSystem.IsWindows();
#endif

        using Process symLinkProcess = new Process();
        if (isWindows)
        {
            symLinkProcess.StartInfo.FileName = "cmd";
            symLinkProcess.StartInfo.Arguments = string.Format("/c mklink{0} \"{1}\" \"{2}\"", isDirectory ? " /D" : "", linkPath, targetPath);
        }
        else
        {
            symLinkProcess.StartInfo.FileName = LnPath;
            symLinkProcess.StartInfo.Arguments = string.Format("-s \"{0}\" \"{1}\"", targetPath, linkPath);
        }
        symLinkProcess.StartInfo.UseShellExecute = false;
        symLinkProcess.StartInfo.RedirectStandardOutput = true;

        symLinkProcess.Start();

        symLinkProcess.WaitForExit();

        return symLinkProcess.ExitCode == 0;
    }

    // Android versions before 10 have no /bin; command-line tools are under /system/bin.
    private static string LnPath =>
#if NETFRAMEWORK
        "/bin/ln";
#else
        OperatingSystem.IsAndroid() ? "/system/bin/ln" : "/bin/ln";
#endif

    private static bool IsProcessStartSupported()
    {
#if NETFRAMEWORK
        return true;
#else
        return !(OperatingSystem.IsIOS() || OperatingSystem.IsTvOS() || OperatingSystem.IsMacCatalyst() || OperatingSystem.IsBrowser() || OperatingSystem.IsWasi()); // OSes that don't support Process.Start()
#endif
    }

    /// <summary>On Windows, creates a junction using command line tools.</summary>
    public static bool CreateJunction(string junctionPath, string targetPath)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            throw new PlatformNotSupportedException();
        }

        return RunProcess(CreateProcessStartInfo("cmd", "/c", "mklink", "/J", junctionPath, targetPath));
    }

    /// <summary>Creates a directory link (symbolic link on Unix, junction on Windows).</summary>
    public static void CreateDirectoryLink(string linkPath, string targetPath)
    {
#if NET
        if (!PlatformDetection.IsWindows)
        {
            Directory.CreateSymbolicLink(linkPath, targetPath);
            return;
        }
#endif

        // Unlike symbolic links, junctions can be created without extra privileges.
        Assert.True(CreateJunction(linkPath, targetPath));
    }

#if !NETFRAMEWORK
    /// <summary>
    /// Retrieves the first appexeclink in this machine, if any.
    /// </summary>
    /// <returns>A string that represents a path to an appexeclink, if found, or null if not.</returns>
    public static string? GetAppExecLinkPath()
    {
        string localAppDataPath = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (localAppDataPath is null)
        {
            return null;
        }

        string windowsAppsDir = Path.Join(localAppDataPath, "Microsoft", "WindowsApps");

        if (!Directory.Exists(windowsAppsDir))
        {
            return null;
        }

        var opts = new EnumerationOptions { RecurseSubdirectories = true };

        return new FileSystemEnumerable<string?>(
            windowsAppsDir,
            (ref FileSystemEntry entry) => entry.ToFullPath(),
            opts)
        {
            ShouldIncludePredicate = (ref FileSystemEntry entry) =>
                FileSystemName.MatchesWin32Expression("*.exe", entry.FileName) &&
                (entry.Attributes & FileAttributes.ReparsePoint) != 0
        }.FirstOrDefault();
    }
#endif

    public static void Mount(string volumeName, string mountPoint)
    {
        if (volumeName[volumeName.Length - 1] != Path.DirectorySeparatorChar)
            volumeName += Path.DirectorySeparatorChar;
        if (mountPoint[mountPoint.Length - 1] != Path.DirectorySeparatorChar)
            mountPoint += Path.DirectorySeparatorChar;

        Console.WriteLine(string.Format("Mounting volume {0} at {1}", volumeName, mountPoint));
        bool r;
        StringBuilder sb = new StringBuilder(1024);
        // SAFETY: To be audited
        unsafe
        {
            r = GetVolumeNameForVolumeMountPoint(volumeName, sb, sb.Capacity);
        }
        if (!r)
            throw new Exception(string.Format("Win32 error: {0}", Marshal.GetLastWin32Error()));

        string uniqueName = sb.ToString();
        Console.WriteLine(string.Format("uniqueName: <{0}>", uniqueName));
        // SAFETY: To be audited
        unsafe
        {
            r = SetVolumeMountPoint(mountPoint, uniqueName);
        }
        if (!r)
            throw new Exception(string.Format("Win32 error: {0}", Marshal.GetLastWin32Error()));
        Task.Delay(100).Wait(); // adding sleep for the file system to settle down so that reparse point mounting works
    }

    public static void Unmount(string mountPoint, bool deleteDirectory = false)
    {
        if (mountPoint[mountPoint.Length - 1] != Path.DirectorySeparatorChar)
            mountPoint += Path.DirectorySeparatorChar;
        Console.WriteLine(string.Format("Unmounting the volume at {0}", mountPoint));

        bool r;
        // SAFETY: To be audited
        unsafe
        {
            r = DeleteVolumeMountPoint(mountPoint);
        }
        if (!r)
        {
            int error = Marshal.GetLastWin32Error();
            // Ignore expected cleanup errors: 4390 (ERROR_NOT_A_REPARSE_POINT),
            // 3 (ERROR_PATH_NOT_FOUND), 2 (ERROR_FILE_NOT_FOUND)
            if (error != 4390 && error != 3 && error != 2)
                throw new Exception(string.Format("Win32 error: {0}", error));
            Console.WriteLine(string.Format("Ignoring expected Win32 error {0} while unmounting {1}", error, mountPoint));
        }

        if (deleteDirectory)
        {
            string dirPath = mountPoint.TrimEnd(Path.DirectorySeparatorChar);
            if (Directory.Exists(dirPath))
                Directory.Delete(dirPath, recursive: true);
        }
    }

    private static ProcessStartInfo CreateProcessStartInfo(string fileName, params string[] arguments)
    {
        var info = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            RedirectStandardOutput = true
        };

#if NETFRAMEWORK
        info.Arguments = String.Join(" ", arguments);
#else
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }
#endif

        return info;
    }

    private static bool RunProcess(ProcessStartInfo startInfo)
    {
        using Process process = Process.Start(startInfo);
        process.WaitForExit();
        return process.ExitCode == 0;
    }

    /// For standalone debugging help. Change Main0 to Main
    public static void Main0(string[] args)
    {
         try
        {
            if (args[0]=="-m")
                Mount(args[1], args[2]);
            if (args[0]=="-u")
                Unmount(args[1]);
         }
        catch (Exception ex)
        {
             Console.WriteLine(ex);
        }
    }

}
