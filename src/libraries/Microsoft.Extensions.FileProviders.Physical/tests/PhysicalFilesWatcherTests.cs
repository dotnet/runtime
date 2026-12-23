// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Primitives;
using Xunit;
using Xunit.Sdk;

namespace Microsoft.Extensions.FileProviders.Physical.Tests
{
    public class PhysicalFilesWatcherTests : FileCleanupTestBase
    {
        private const int WaitTimeForTokenToFire = 500;

        public static TheoryData<bool> WatcherModeData
        {
            get
            {
                var data = new TheoryData<bool>();

                if (!PlatformDetection.IsWasm && !PlatformDetection.IsiOS && !PlatformDetection.IstvOS)
                {
                    data.Add(false); // useActivePolling = false: real FileSystemWatcher
                }

                data.Add(true); // useActivePolling = true: polling

                return data;
            }
        }

        private static PhysicalFilesWatcher CreateWatcher(string rootPath, bool useActivePolling)
        {
            FileSystemWatcher? fsw = useActivePolling ? null : new FileSystemWatcher();
            var watcher = new PhysicalFilesWatcher(rootPath, fsw, pollForChanges: useActivePolling);

            if (useActivePolling)
            {
                watcher.UseActivePolling = true;
            }

            return watcher;
        }

        private static async Task WhenChanged(IChangeToken token, bool withTimeout = true)
        {
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var registration = token.RegisterChangeCallback(_ => tcs.TrySetResult(true), null);

            try
            {
                if (withTimeout)
                {
                    await tcs.Task.WaitAsync(TimeSpan.FromSeconds(30));
                }
                else
                {
                    await tcs.Task;
                }
            }
            catch (TimeoutException ex)
            {
                throw new XunitException("Change token did not fire within 30 seconds.", ex);
            }
        }

        [Theory]
        [InlineData(new[] { "appsettings.json" }, false)]
        [InlineData(new[] { "appsettings.json", "appsettings.Production.json" }, false)]
        [InlineData(new[] { "*.json" }, false)]
        [InlineData(new[] { "*" }, false)]
        [InlineData(new[] { "sub/file.json" }, true)]
        [InlineData(new[] { "sub/*.json" }, true)]
        [InlineData(new[] { "**/appsettings.json" }, true)]
        [InlineData(new[] { "**" }, true)]
        [InlineData(new[] { "sub/" }, true)]
        [InlineData(new[] { "appsettings.json", "sub/file.json" }, true)]
        [SkipOnPlatform(TestPlatforms.Browser | TestPlatforms.Wasi | TestPlatforms.iOS | TestPlatforms.tvOS, "System.IO.FileSystem.Watcher is not supported on Browser/WASI/iOS/tvOS")]
        public void IncludeSubdirectories_OnlyEnabledWhenAPatternRequiresIt(string[] patterns, bool expectedIncludeSubdirectories)
        {
            using var root = new TempDirectory(GetTestFilePath());
            using var fileSystemWatcher = new MockFileSystemWatcher(root.Path);
            using var physicalFilesWatcher = new PhysicalFilesWatcher(root.Path, fileSystemWatcher, pollForChanges: false);

            foreach (string pattern in patterns)
            {
                physicalFilesWatcher.CreateFileChangeToken(pattern);
            }

            Assert.Equal(expectedIncludeSubdirectories, fileSystemWatcher.IncludeSubdirectories);
            Assert.True(fileSystemWatcher.EnableRaisingEvents);
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.Browser | TestPlatforms.Wasi | TestPlatforms.iOS | TestPlatforms.tvOS, "System.IO.FileSystem.Watcher is not supported on Browser/WASI/iOS/tvOS")]
        public void IncludeSubdirectories_UpgradedWhenSubdirectoryPatternAddedLater()
        {
            using var root = new TempDirectory(GetTestFilePath());
            using var fileSystemWatcher = new MockFileSystemWatcher(root.Path);
            using var physicalFilesWatcher = new PhysicalFilesWatcher(root.Path, fileSystemWatcher, pollForChanges: false);

            physicalFilesWatcher.CreateFileChangeToken("appsettings.json");
            Assert.False(fileSystemWatcher.IncludeSubdirectories);

            physicalFilesWatcher.CreateFileChangeToken("sub/file.json");
            Assert.True(fileSystemWatcher.IncludeSubdirectories);
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.Browser | TestPlatforms.Wasi | TestPlatforms.iOS | TestPlatforms.tvOS, "System.IO.FileSystem.Watcher is not supported on Browser/WASI/iOS/tvOS")]
        public void IncludeSubdirectories_DowngradedWhenSubdirectoryPatternRemoved()
        {
            using var root = new TempDirectory(GetTestFilePath());
            using var fileSystemWatcher = new MockFileSystemWatcher(root.Path);
            using var physicalFilesWatcher = new PhysicalFilesWatcher(root.Path, fileSystemWatcher, pollForChanges: false);

            physicalFilesWatcher.CreateFileChangeToken("appsettings.json");
            physicalFilesWatcher.CreateFileChangeToken("sub/file.json");
            Assert.True(fileSystemWatcher.IncludeSubdirectories);

            // Fire an event matching the subdirectory token to remove it from the lookup.
            // The remaining root-only token does not require subdirectory watching, IncludeSubdirectories should be downgraded.
            fileSystemWatcher.CallOnChanged(new FileSystemEventArgs(WatcherChangeTypes.Changed, root.Path, "sub/file.json"));
            Assert.False(fileSystemWatcher.IncludeSubdirectories);
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.Browser | TestPlatforms.Wasi | TestPlatforms.iOS | TestPlatforms.tvOS, "System.IO.FileSystem.Watcher is not supported on Browser/WASI/iOS/tvOS")]
        public void IncludeSubdirectories_NotDowngradedWhileSubdirectoryPatternRemains()
        {
            using var root = new TempDirectory(GetTestFilePath());
            using var fileSystemWatcher = new MockFileSystemWatcher(root.Path);
            using var physicalFilesWatcher = new PhysicalFilesWatcher(root.Path, fileSystemWatcher, pollForChanges: false);

            physicalFilesWatcher.CreateFileChangeToken("sub/file.json");
            physicalFilesWatcher.CreateFileChangeToken("appsettings.json");
            Assert.True(fileSystemWatcher.IncludeSubdirectories);

            // Remove only the root-level token; the subdirectory token must keep subdirectories enabled.
            fileSystemWatcher.CallOnChanged(new FileSystemEventArgs(WatcherChangeTypes.Changed, root.Path, "appsettings.json"));
            Assert.True(fileSystemWatcher.IncludeSubdirectories);
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.Browser | TestPlatforms.Wasi | TestPlatforms.iOS | TestPlatforms.tvOS, "System.IO.FileSystem.Watcher is not supported on Browser/WASI/iOS/tvOS")]
        public void IncludeSubdirectories_NotDowngradedWhenWildcardSubdirectoryPatternRemains()
        {
            using var root = new TempDirectory(GetTestFilePath());
            using var fileSystemWatcher = new MockFileSystemWatcher(root.Path);
            using var physicalFilesWatcher = new PhysicalFilesWatcher(root.Path, fileSystemWatcher, pollForChanges: false);

            physicalFilesWatcher.CreateFileChangeToken("sub/*.json");
            physicalFilesWatcher.CreateFileChangeToken("appsettings.json");
            Assert.True(fileSystemWatcher.IncludeSubdirectories);

            // Remove the root-level token; the recursive wildcard token must keep subdirectories enabled.
            fileSystemWatcher.CallOnChanged(new FileSystemEventArgs(WatcherChangeTypes.Changed, root.Path, "appsettings.json"));
            Assert.True(fileSystemWatcher.IncludeSubdirectories);
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.Browser | TestPlatforms.Wasi | TestPlatforms.iOS | TestPlatforms.tvOS, "System.IO.FileSystem.Watcher is not supported on Browser/WASI/iOS/tvOS")]
        public void IncludeSubdirectories_AlwaysTrueWhenWatcherIsAboveRoot()
        {
            using var tempDir = new TempDirectory(GetTestFilePath());
            string rootDir = Path.Combine(tempDir.Path, "rootDir");
            Directory.CreateDirectory(rootDir);

            using var fsw = new FileSystemWatcher(tempDir.Path);
            using var physicalFilesWatcher = new PhysicalFilesWatcher(rootDir, fsw, pollForChanges: false);

            // Even with only a root-only pattern, IncludeSubdirectories must be true because
            // the FSW watches an ancestor of _root.
            physicalFilesWatcher.CreateFileChangeToken("appsettings.json");
            Assert.True(fsw.IncludeSubdirectories);
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.Browser | TestPlatforms.Wasi | TestPlatforms.iOS | TestPlatforms.tvOS, "System.IO.FileSystem.Watcher is not supported on Browser/WASI/iOS/tvOS")]
        public async Task IncludeSubdirectories_StarPatternIsNotRecursive_DoesNotMatchSubdirectoryFile()
        {
            using var root = new TempDirectory(GetTestFilePath());
            using var fileSystemWatcher = new MockFileSystemWatcher(root.Path);
            using var physicalFilesWatcher = new PhysicalFilesWatcher(root.Path, fileSystemWatcher, pollForChanges: false);

            IChangeToken token = physicalFilesWatcher.CreateFileChangeToken("*.json");
            Assert.False(fileSystemWatcher.IncludeSubdirectories);

            Task changed = WhenChanged(token);

            // A '*' pattern should not match files in subdirectories.
            fileSystemWatcher.CallOnChanged(new FileSystemEventArgs(WatcherChangeTypes.Changed, root.Path, "sub/foo.json"));
            await Task.Delay(WaitTimeForTokenToFire);
            Assert.False(changed.IsCompleted, "Token must not fire for an event in a subdirectory.");

            // Sanity check: a root-level event does fire the token.
            fileSystemWatcher.CallOnChanged(new FileSystemEventArgs(WatcherChangeTypes.Changed, root.Path, "foo.json"));
            await changed;
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.Browser | TestPlatforms.Wasi | TestPlatforms.iOS | TestPlatforms.tvOS, "System.IO.FileSystem.Watcher is not supported on Browser/WASI/iOS/tvOS")]
        public void CreateFileChangeToken_DoesNotAllowPathsAboveRoot()
        {
            using (var root = new TempDirectory(GetTestFilePath()))
            using (var fileSystemWatcher = new MockFileSystemWatcher(root.Path))
            using (var physicalFilesWatcher = new PhysicalFilesWatcher(root.Path, fileSystemWatcher, pollForChanges: false))
            {
                var token = physicalFilesWatcher.CreateFileChangeToken(Path.GetFullPath(Path.Combine(root.Path, "..")));
                Assert.IsType<NullChangeToken>(token);

                token = physicalFilesWatcher.CreateFileChangeToken(Path.GetFullPath(Path.Combine(root.Path, "../")));
                Assert.IsType<NullChangeToken>(token);

                token = physicalFilesWatcher.CreateFileChangeToken("..");
                Assert.IsType<NullChangeToken>(token);
            }
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.Browser | TestPlatforms.Wasi | TestPlatforms.iOS | TestPlatforms.tvOS, "System.IO.FileSystem.Watcher is not supported on Browser/WASI/iOS/tvOS")]
        public async Task Constructor_AcceptsFswWithPathAboveRoot()
        {
            using var root = new TempDirectory(GetTestFilePath());
            string subDir = Path.Combine(root.Path, "sub");
            Directory.CreateDirectory(subDir);

            // FSW watches root.Path which is above subDir
            using var fsw = new FileSystemWatcher(root.Path);
            using var physicalFilesWatcher = new PhysicalFilesWatcher(subDir, fsw, pollForChanges: false);

            IChangeToken token = physicalFilesWatcher.CreateFileChangeToken("file.txt");
            Task changed = WhenChanged(token);

            File.WriteAllText(Path.Combine(subDir, "file.txt"), string.Empty);

            await changed;
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.Browser | TestPlatforms.Wasi | TestPlatforms.iOS | TestPlatforms.tvOS, "System.IO.FileSystem.Watcher is not supported on Browser/WASI/iOS/tvOS")]
        public async Task Constructor_AcceptsFswWithPathBelowRoot()
        {
            using var root = new TempDirectory(GetTestFilePath());
            string subDir = Path.Combine(root.Path, "sub");
            Directory.CreateDirectory(subDir);

            // FSW watches subDir which is below root.Path
            using var fsw = new FileSystemWatcher(subDir);
            using var physicalFilesWatcher = new PhysicalFilesWatcher(root.Path, fsw, pollForChanges: false);

            // A file directly under root (but not under subDir) should not trigger the token,
            // because the FSW only watches subDir.
            IChangeToken rootFileToken = physicalFilesWatcher.CreateFileChangeToken("rootfile.txt");
            Task rootFileChanged = WhenChanged(rootFileToken, withTimeout: false);

            File.WriteAllText(Path.Combine(root.Path, "rootfile.txt"), string.Empty);
            await Task.Delay(WaitTimeForTokenToFire);
            Assert.False(rootFileChanged.IsCompleted, "Token must not fire for a file outside the FSW's watched path");

            // A file under subDir should trigger its token.
            IChangeToken subFileToken = physicalFilesWatcher.CreateFileChangeToken("sub/file.txt");
            Task subFileChanged = WhenChanged(subFileToken);

            File.WriteAllText(Path.Combine(subDir, "file.txt"), string.Empty);

            await subFileChanged;
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.Browser | TestPlatforms.Wasi | TestPlatforms.iOS | TestPlatforms.tvOS, "System.IO.FileSystem.Watcher is not supported on Browser/WASI/iOS/tvOS")]
        public void Constructor_RejectsFswWithUnrelatedPath()
        {
            using var root = new TempDirectory(GetTestFilePath());

            string dir = Path.Combine(root.Path, "dir");
            string siblingDir = Path.Combine(root.Path, "dir-sibling");

            Directory.CreateDirectory(dir);
            Directory.CreateDirectory(siblingDir);

            using var fsw = new FileSystemWatcher(siblingDir);
            Assert.Throws<ArgumentException>(() =>
                new PhysicalFilesWatcher(dir, fsw, pollForChanges: false));
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.Browser | TestPlatforms.Wasi | TestPlatforms.iOS | TestPlatforms.tvOS, "System.IO.FileSystem.Watcher is not supported on Browser/WASI/iOS/tvOS")]
        public async Task HandlesOnRenamedEventsThatMatchRootPath()
        {
            using (var root = new TempDirectory(GetTestFilePath()))
            using (var fileSystemWatcher = new MockFileSystemWatcher(root.Path))
            using (var physicalFilesWatcher = new PhysicalFilesWatcher(root.Path, fileSystemWatcher, pollForChanges: false))
            {
                var token = physicalFilesWatcher.CreateFileChangeToken("**");
                var called = false;
                token.RegisterChangeCallback(o => called = true, null);

                fileSystemWatcher.CallOnRenamed(new RenamedEventArgs(WatcherChangeTypes.Renamed, root.Path, string.Empty, string.Empty));
                await Task.Delay(WaitTimeForTokenToFire).ConfigureAwait(false);
                Assert.False(called, "Callback should not have been triggered");

                fileSystemWatcher.CallOnRenamed(new RenamedEventArgs(WatcherChangeTypes.Renamed, root.Path, "old.txt", "new.txt"));
                await Task.Delay(WaitTimeForTokenToFire).ConfigureAwait(false);
                Assert.True(called, "Callback should have been triggered");
            }
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.Browser | TestPlatforms.Wasi | TestPlatforms.iOS | TestPlatforms.tvOS, "System.IO.FileSystem.Watcher is not supported on Browser/WASI/iOS/tvOS")]
        public async Task OnRenamed_DirectoryContainsLinkIntoCycle_FinishesAndFiresTokens()
        {
            using var root = new TempDirectory(GetTestFilePath());
            string cycle = CreateLinkCycle(root.Path);

            string newDir = Path.Combine(root.Path, "new");
            Directory.CreateDirectory(Path.Combine(newDir, "sub"));
            File.WriteAllText(Path.Combine(newDir, "sub", "file.txt"), string.Empty);
            CreateDirectoryLink(Path.Combine(newDir, "link"), cycle);

            using var fileSystemWatcher = new MockFileSystemWatcher(root.Path);
            using var physicalFilesWatcher = new PhysicalFilesWatcher(root.Path, fileSystemWatcher, pollForChanges: false);

            Task oldFileChanged = WhenChanged(physicalFilesWatcher.CreateFileChangeToken("old/sub/file.txt"));
            Task newFileChanged = WhenChanged(physicalFilesWatcher.CreateFileChangeToken("new/sub/file.txt"));
            Task linkChanged = WhenChanged(physicalFilesWatcher.CreateFileChangeToken("new/link"));

            Task renamed = Task.Run(() => fileSystemWatcher.CallOnRenamed(new RenamedEventArgs(WatcherChangeTypes.Renamed, root.Path, "new", "old")));

            await renamed.WaitAsync(TimeSpan.FromSeconds(30));
            await Task.WhenAll(oldFileChanged, newFileChanged, linkChanged);
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.Browser | TestPlatforms.Wasi | TestPlatforms.iOS | TestPlatforms.tvOS, "System.IO.FileSystem.Watcher is not supported on Browser/WASI/iOS/tvOS")]
        public async Task OnRenamed_LinkToDirectory_FiresTokensForDirectoryContents()
        {
            // Kubernetes updates mounted configuration by renaming a link to a directory.
            using var root = new TempDirectory(GetTestFilePath());

            string target = Path.Combine(root.Path, "target");
            Directory.CreateDirectory(Path.Combine(target, "sub"));
            File.WriteAllText(Path.Combine(target, "sub", "file.txt"), string.Empty);
            CreateDirectoryLink(Path.Combine(root.Path, "new"), target);

            using var fileSystemWatcher = new MockFileSystemWatcher(root.Path);
            using var physicalFilesWatcher = new PhysicalFilesWatcher(root.Path, fileSystemWatcher, pollForChanges: false);

            Task oldFileChanged = WhenChanged(physicalFilesWatcher.CreateFileChangeToken("old/sub/file.txt"));
            Task newFileChanged = WhenChanged(physicalFilesWatcher.CreateFileChangeToken("new/sub/file.txt"));

            fileSystemWatcher.CallOnRenamed(new RenamedEventArgs(WatcherChangeTypes.Renamed, root.Path, "new", "old"));

            await Task.WhenAll(oldFileChanged, newFileChanged);
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.Browser | TestPlatforms.Wasi | TestPlatforms.iOS | TestPlatforms.tvOS, "System.IO.FileSystem.Watcher is not supported on Browser/WASI/iOS/tvOS")]
        public async Task CreateFileChangeToken_MissingRootAppearsWithLinkIntoCycle_DoesNotFollowLink()
        {
            using var tempDir = new TempDirectory(GetTestFilePath());
            string cycle = CreateLinkCycle(tempDir.Path);

            string staging = Path.Combine(tempDir.Path, "staging");
            Directory.CreateDirectory(Path.Combine(staging, "sub", "deeper"));
            File.WriteAllText(Path.Combine(staging, "sub", "deeper", "file.txt"), string.Empty);
            CreateDirectoryLink(Path.Combine(staging, "link"), cycle);

            string rootDir = Path.Combine(tempDir.Path, "rootDir");
            using PhysicalFilesWatcher physicalFilesWatcher = CreateWatcher(rootDir, useActivePolling: false);

            Task deeperFileChanged = WhenChanged(physicalFilesWatcher.CreateFileChangeToken("sub/deeper/file.txt"));
            IChangeToken linkedFileToken = physicalFilesWatcher.CreateFileChangeToken("link/file.txt");

            Directory.Move(staging, rootDir);

            // The linked file is at a higher level, so it would have been found first.
            await deeperFileChanged;
            await Task.Delay(WaitTimeForTokenToFire);
            Assert.False(linkedFileToken.HasChanged, "Token must not fire for a file behind a link.");
        }

        // Creates two directories that link to each other and returns the path of one of them.
        private static string CreateLinkCycle(string parent)
        {
            string a = Path.Combine(parent, "a");
            string b = Path.Combine(parent, "b");
            Directory.CreateDirectory(a);
            Directory.CreateDirectory(b);
            File.WriteAllText(Path.Combine(a, "file.txt"), string.Empty);

            // Unix limits the number of links in a path, which would end a walk through a single chain of them.
            // With two links in each directory, the number of paths is too large for that to help.
            for (int i = 0; i < 2; i++)
            {
                CreateDirectoryLink(Path.Combine(a, $"b{i}"), b);
                CreateDirectoryLink(Path.Combine(b, $"a{i}"), a);
            }

            return a;
        }

        private static void CreateDirectoryLink(string linkPath, string targetPath)
        {
#if NET
            if (!PlatformDetection.IsWindows)
            {
                Directory.CreateSymbolicLink(linkPath, targetPath);
                return;
            }
#endif

            // Unlike symbolic links, junctions can be created without extra privileges.
            Assert.True(MountHelper.CreateJunction(linkPath, targetPath));
        }

        [Fact]
        public void RaiseChangeEvents_CancelsCancellationTokenSourceForExpiredTokens()
        {
            // Arrange
            var cts1 = new CancellationTokenSource();
            var cts2 = new CancellationTokenSource();
            var cts3 = new CancellationTokenSource();

            var token1 = new TestPollingChangeToken { Id = 1, CancellationTokenSource = cts1 };
            var token2 = new TestPollingChangeToken { Id = 2, HasChanged = true, CancellationTokenSource = cts2 };
            var token3 = new TestPollingChangeToken { Id = 3, CancellationTokenSource = cts3 };

            var tokens = new ConcurrentDictionary<IPollingChangeToken, IPollingChangeToken>
            {
                [token1] = token1,
                [token2] = token2,
                [token3] = token3,
            };

            // Act
            PhysicalFilesWatcher.RaiseChangeEvents(tokens);

            // Assert
            Assert.False(cts1.IsCancellationRequested);
            Assert.False(cts3.IsCancellationRequested);
            Assert.True(cts2.IsCancellationRequested);

            // Ensure token2 is removed from the collection.
            Assert.Equal(new[] { token1, token3, }, tokens.Keys.OfType<TestPollingChangeToken>().OrderBy(t => t.Id));
        }

        [Fact]
        public void RaiseChangeEvents_CancelsAndRemovesMultipleChangedTokens()
        {
            // Arrange
            var cts1 = new CancellationTokenSource();
            var cts2 = new CancellationTokenSource();
            var cts3 = new CancellationTokenSource();
            var cts4 = new CancellationTokenSource();
            var cts5 = new CancellationTokenSource();

            var token1 = new TestPollingChangeToken { Id = 1, HasChanged = true, CancellationTokenSource = cts1 };
            var token2 = new TestPollingChangeToken { Id = 2, CancellationTokenSource = cts2 };
            var token3 = new TestPollingChangeToken { Id = 3, CancellationTokenSource = cts3 };
            var token4 = new TestPollingChangeToken { Id = 4, HasChanged = true, CancellationTokenSource = cts4 };
            var token5 = new TestPollingChangeToken { Id = 5, HasChanged = true, CancellationTokenSource = cts5 };

            var tokens = new ConcurrentDictionary<IPollingChangeToken, IPollingChangeToken>
            {
                [token1] = token1,
                [token2] = token2,
                [token3] = token3,
                [token4] = token4,
                [token5] = token5,
            };

            // Act
            PhysicalFilesWatcher.RaiseChangeEvents(tokens);

            // Assert
            Assert.False(cts2.IsCancellationRequested);
            Assert.False(cts3.IsCancellationRequested);

            Assert.True(cts1.IsCancellationRequested);
            Assert.True(cts4.IsCancellationRequested);
            Assert.True(cts5.IsCancellationRequested);

            // Ensure changed tokens are removed
            Assert.Equal(new[] { token2, token3, }, tokens.Keys.OfType<TestPollingChangeToken>().OrderBy(t => t.Id));
        }

        [Fact]
        public void RaiseChangeEvents_KeepsPollingRemainingTokens_WhenATokenFailsToPoll()
        {
            // Arrange
            var cts1 = new CancellationTokenSource();
            var cts2 = new CancellationTokenSource();

            var token1 = new TestPollingChangeToken { Id = 1, PollingException = new IOException("Host is down"), CancellationTokenSource = cts1 };
            var token2 = new TestPollingChangeToken { Id = 2, HasChanged = true, CancellationTokenSource = cts2 };

            var tokens = new ConcurrentDictionary<IPollingChangeToken, IPollingChangeToken>
            {
                [token1] = token1,
                [token2] = token2,
            };

            // Act
            PhysicalFilesWatcher.RaiseChangeEvents(tokens);

            // Assert
            Assert.False(cts1.IsCancellationRequested);
            Assert.True(cts2.IsCancellationRequested);

            // The token that failed stays registered so it is polled again and can recover.
            Assert.Equal(new[] { token1 }, tokens.Keys.OfType<TestPollingChangeToken>());

            token1.PollingException = null;
            token1.HasChanged = true;
            PhysicalFilesWatcher.RaiseChangeEvents(tokens);

            Assert.True(cts1.IsCancellationRequested);
            Assert.Empty(tokens);
        }

        [Fact]
        public void RaiseChangeEvents_PropagatesUnexpectedPollingException()
        {
            // Arrange
            var cts = new CancellationTokenSource();
            var token = new TestPollingChangeToken
            {
                PollingException = new InvalidOperationException(),
                CancellationTokenSource = cts,
            };
            var tokens = new ConcurrentDictionary<IPollingChangeToken, IPollingChangeToken>
            {
                [token] = token,
            };

            // Act and assert
            Assert.Throws<InvalidOperationException>(() => PhysicalFilesWatcher.RaiseChangeEvents(tokens));
            Assert.Contains(token, tokens.Keys);
            Assert.False(cts.IsCancellationRequested);
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.Browser | TestPlatforms.Wasi | TestPlatforms.iOS | TestPlatforms.tvOS, "System.IO.FileSystem.Watcher is not supported on Browser/WASI/iOS/tvOS")]
        public void GetOrAddFilePathChangeToken_AddsPollingChangeTokenWithCancellationToken_WhenActiveCallbackIsTrue()
        {
            using (var root = new TempDirectory(GetTestFilePath()))
            using (var fileSystemWatcher = new MockFileSystemWatcher(root.Path))
            using (var physicalFilesWatcher = new PhysicalFilesWatcher(root.Path, fileSystemWatcher, pollForChanges: true))
            {
                physicalFilesWatcher.UseActivePolling = true;

                var changeToken = physicalFilesWatcher.GetOrAddFilePathChangeToken("some-path");

                var compositeChangeToken = Assert.IsType<CompositeChangeToken>(changeToken);
                Assert.Collection(
                    compositeChangeToken.ChangeTokens,
                    token => Assert.IsType<CancellationChangeToken>(token),
                    token =>
                    {
                        var pollingChangeToken = Assert.IsType<PollingFileChangeToken>(token);
                        Assert.NotNull(pollingChangeToken.CancellationTokenSource);
                        Assert.True(pollingChangeToken.ActiveChangeCallbacks);
                    });

                Assert.NotEmpty(physicalFilesWatcher.PollingChangeTokens);
            }
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.Browser | TestPlatforms.Wasi | TestPlatforms.iOS | TestPlatforms.tvOS, "System.IO.FileSystem.Watcher is not supported on Browser/WASI/iOS/tvOS")]
        public void GetOrAddFilePathChangeToken_AddsPollingChangeTokenWhenPollingIsEnabled()
        {
            using (var root = new TempDirectory(GetTestFilePath()))
            using (var fileSystemWatcher = new MockFileSystemWatcher(root.Path))
            using (var physicalFilesWatcher = new PhysicalFilesWatcher(root.Path, fileSystemWatcher, pollForChanges: true))
            {
                var changeToken = physicalFilesWatcher.GetOrAddFilePathChangeToken("some-path");

                var compositeChangeToken = Assert.IsType<CompositeChangeToken>(changeToken);
                Assert.Collection(
                    compositeChangeToken.ChangeTokens,
                    token => Assert.IsType<CancellationChangeToken>(token),
                    token =>
                    {
                        var pollingChangeToken = Assert.IsType<PollingFileChangeToken>(token);
                        Assert.Null(pollingChangeToken.CancellationTokenSource);
                        Assert.False(pollingChangeToken.ActiveChangeCallbacks);
                    });

                Assert.Empty(physicalFilesWatcher.PollingChangeTokens);
            }
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.Browser | TestPlatforms.Wasi | TestPlatforms.iOS | TestPlatforms.tvOS, "System.IO.FileSystem.Watcher is not supported on Browser/WASI/iOS/tvOS")]
        public void GetOrAddFilePathChangeToken_DoesNotAddsPollingChangeTokenWhenCallbackIsDisabled()
        {
            using (var root = new TempDirectory(GetTestFilePath()))
            using (var fileSystemWatcher = new MockFileSystemWatcher(root.Path))
            using (var physicalFilesWatcher = new PhysicalFilesWatcher(root.Path, fileSystemWatcher, pollForChanges: false))
            {
                var changeToken = physicalFilesWatcher.GetOrAddFilePathChangeToken("some-path");

                Assert.IsType<CancellationChangeToken>(changeToken);
                Assert.Empty(physicalFilesWatcher.PollingChangeTokens);
            }
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.Browser | TestPlatforms.Wasi | TestPlatforms.iOS | TestPlatforms.tvOS, "System.IO.FileSystem.Watcher is not supported on Browser/WASI/iOS/tvOS")]
        public void GetOrAddWildcardChangeToken_AddsPollingChangeTokenWithCancellationToken_WhenActiveCallbackIsTrue()
        {
            using (var root = new TempDirectory(GetTestFilePath()))
            using (var fileSystemWatcher = new MockFileSystemWatcher(root.Path))
            using (var physicalFilesWatcher = new PhysicalFilesWatcher(root.Path, fileSystemWatcher, pollForChanges: true))
            {
                physicalFilesWatcher.UseActivePolling = true;

                var changeToken = physicalFilesWatcher.GetOrAddWildcardChangeToken("*.cshtml");

                var compositeChangeToken = Assert.IsType<CompositeChangeToken>(changeToken);
                Assert.Collection(
                    compositeChangeToken.ChangeTokens,
                    token => Assert.IsType<CancellationChangeToken>(token),
                    token =>
                    {
                        var pollingChangeToken = Assert.IsType<PollingWildCardChangeToken>(token);
                        Assert.NotNull(pollingChangeToken.CancellationTokenSource);
                        Assert.True(pollingChangeToken.ActiveChangeCallbacks);
                    });

                Assert.NotEmpty(physicalFilesWatcher.PollingChangeTokens);
            }
        }

        [Theory]
        [MemberData(nameof(WatcherModeData))]
        public async Task CreateFileChangeToken_FiresWhenFileIsCreated_WithMissingParentDirectory(bool useActivePolling)
        {
            using var root = new TempDirectory(GetTestFilePath());
            string missingDir = Path.Combine(root.Path, "missingdir");
            string targetFile = Path.Combine(missingDir, "file.txt");

            using var physicalFilesWatcher = CreateWatcher(root.Path, useActivePolling);

            IChangeToken token = physicalFilesWatcher.CreateFileChangeToken("missingdir/file.txt");

            Task changed = WhenChanged(token);

            // Create the missing directory - the token must NOT fire yet
            Directory.CreateDirectory(missingDir);
            await Task.Delay(WaitTimeForTokenToFire);
            Assert.False(changed.IsCompleted, "Token must not fire when only the parent directory is created");

            // Create the actual file - now the token must fire
            File.WriteAllText(targetFile, string.Empty);

            await changed;
        }

        [Theory]
        [MemberData(nameof(WatcherModeData))]
        public async Task CreateFileChangeToken_IgnoresFileCreatedWithExpectedDirectoryName(bool useActivePolling)
        {
            using var root = new TempDirectory(GetTestFilePath());
            string missingDir = Path.Combine(root.Path, "missingdir");
            string targetFile = Path.Combine(missingDir, "file.txt");

            using var physicalFilesWatcher = CreateWatcher(root.Path, useActivePolling);

            IChangeToken token = physicalFilesWatcher.CreateFileChangeToken("missingdir/file.txt");
            Task changed = WhenChanged(token);

            File.WriteAllText(missingDir, string.Empty);
            await Task.Delay(WaitTimeForTokenToFire);
            Assert.False(changed.IsCompleted, "Token must not fire when a file is created with the expected directory name.");

            File.Delete(missingDir);
            Directory.CreateDirectory(missingDir);
            // On Linux, the recursive FSW needs time to add an inotify watch on
            // the new subdirectory before it can detect file changes inside it,
            // see e.g. https://github.com/dotnet/runtime/issues/116351.
            await Task.Delay(WaitTimeForTokenToFire);
            File.WriteAllText(targetFile, string.Empty);

            await changed;
        }

        [Theory]
        [MemberData(nameof(WatcherModeData))]
        public async Task CreateFileChangeToken_FiresOnlyWhenFileIsCreated_WithMultipleMissingDirectories(bool useActivePolling)
        {
            using var root = new TempDirectory(GetTestFilePath());
            string level1 = Path.Combine(root.Path, "level1");
            string level2 = Path.Combine(level1, "level2");
            string targetFile = Path.Combine(level2, "file.txt");

            using var physicalFilesWatcher = CreateWatcher(root.Path, useActivePolling);

            IChangeToken token = physicalFilesWatcher.CreateFileChangeToken("level1/level2/file.txt");

            Task changed = WhenChanged(token);

            // Create level1 - token must NOT fire
            Directory.CreateDirectory(level1);
            await Task.Delay(WaitTimeForTokenToFire);
            Assert.False(changed.IsCompleted, "Token must not fire when level1 is created");

            // Create level2 - token must NOT fire
            Directory.CreateDirectory(level2);
            await Task.Delay(WaitTimeForTokenToFire);
            Assert.False(changed.IsCompleted, "Token must not fire when level2 is created");

            // Create the target file - now the token must fire exactly once
            File.WriteAllText(targetFile, string.Empty);

            await changed;
        }

        [Theory]
        [MemberData(nameof(WatcherModeData))]
        public async Task CreateFileChangeToken_FiresAfterSubdirectoryDeletedAndRecreated(bool useActivePolling)
        {
            using var root = new TempDirectory(GetTestFilePath());
            string dir = Path.Combine(root.Path, "dir");

            using var physicalFilesWatcher = CreateWatcher(root.Path, useActivePolling);

            IChangeToken token = physicalFilesWatcher.CreateFileChangeToken("dir/file.txt");

            Task changed = WhenChanged(token);

            // Create the directory — token must NOT fire
            Directory.CreateDirectory(dir);
            await Task.Delay(WaitTimeForTokenToFire);
            Assert.False(changed.IsCompleted, "Token must not fire when dir is created");

            // Delete the directory
            Directory.Delete(dir);
            await Task.Delay(WaitTimeForTokenToFire);

            // Recreate the directory — token must NOT fire
            Directory.CreateDirectory(dir);
            await Task.Delay(WaitTimeForTokenToFire);
            Assert.False(changed.IsCompleted, "Token must not fire when dir is recreated without the file");

            // Create the target file — now the token must fire
            File.WriteAllText(Path.Combine(dir, "file.txt"), string.Empty);

            await changed;
        }

        [Theory]
        [MemberData(nameof(WatcherModeData))]
        public void CreateFileChangeToken_DoesNotThrow_WhenRootDeletedBeforeFirstWatch(bool useActivePolling)
        {
            // Regression test for https://github.com/dotnet/runtime/issues/107700:
            // Root exists at construction time but is deleted before the first
            // CreateFileChangeToken call. Previously this threw FileNotFoundException.
            using var root = new TempDirectory(GetTestFilePath());

            using var physicalFilesWatcher = CreateWatcher(root.Path, useActivePolling);

            Directory.Delete(root.Path, recursive: true);

            IChangeToken token = physicalFilesWatcher.CreateFileChangeToken("test.txt");
            Assert.NotNull(token);
        }

        [Theory]
        [MemberData(nameof(WatcherModeData))]
        public async Task CreateFileChangeToken_RootDeletedAndRecreated_TokenFiresWhenFileCreated(bool useActivePolling)
        {
            using var root = new TempDirectory(GetTestFilePath());
            string rootPath = root.Path;

            using var physicalFilesWatcher = CreateWatcher(rootPath, useActivePolling);

            // When using a real FileSystemWatcher, deleting the watched directory fires OnError
            // which causes the token to fire. With polling there is no FSW, so we just wait briefly.
            IChangeToken initialToken = physicalFilesWatcher.CreateFileChangeToken("file.txt");

            Directory.Delete(rootPath, recursive: true);

            if (useActivePolling)
            {
                await Task.Delay(WaitTimeForTokenToFire);
            }
            else
            {
                await WhenChanged(initialToken);
            }

            // Re-watch the same file — root is now missing, so this goes through PendingCreationWatcher where available
            Task changed = WhenChanged(physicalFilesWatcher.CreateFileChangeToken("file.txt"));

            // Recreate the root — token must not fire yet
            Directory.CreateDirectory(rootPath);
            await Task.Delay(WaitTimeForTokenToFire);
            Assert.False(changed.IsCompleted, "Token must not fire when only the root directory is recreated");

            // Create the target file — now the token must fire
            File.WriteAllText(Path.Combine(rootPath, "file.txt"), string.Empty);

            await changed;
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.Browser | TestPlatforms.Wasi | TestPlatforms.iOS | TestPlatforms.tvOS, "System.IO.FileSystem.Watcher is not supported on Browser/WASI/iOS/tvOS")]
        public void CreateFileChangeToken_ReRegisterWhileRootMissing_TearsDownStaleWatcher()
        {
            using var root = new TempDirectory(GetTestFilePath());
            string rootPath = root.Path;

            using var fileSystemWatcher = new MockFileSystemWatcher(rootPath);

            // Call BeginInit, which suspends the watcher so enabling it stores EnableRaisingEvents without starting a real
            // OS watch. This lets us delete the root directory below without the watcher's background
            // thread asynchronously raising Error (which would make this test racy) while still
            // reproducing the state this test targets: EnableRaisingEvents == true over a dead watch.
            fileSystemWatcher.BeginInit();

            using var physicalFilesWatcher = new PhysicalFilesWatcher(rootPath, fileSystemWatcher, pollForChanges: false);

            physicalFilesWatcher.CreateFileChangeToken("file.txt");
            Assert.True(fileSystemWatcher.EnableRaisingEvents);

            // The watched root is deleted out from under the watcher. On Linux the inotify watch is
            // torn down (bound to the now-deleted inode), but EnableRaisingEvents keeps reporting true
            // until OnError runs. A token can be re-registered in that window.
            Directory.Delete(rootPath);

            // Re-registering while the root is missing must tear down the stale watcher and fall back
            // to watching for the root to reappear, rather than leaving the dead watch in place.
            physicalFilesWatcher.CreateFileChangeToken("file.txt");
            Assert.False(fileSystemWatcher.EnableRaisingEvents);
        }

        [Theory]
        [MemberData(nameof(WatcherModeData))]
        public async Task WildcardToken_DoesNotThrow_WhenRootIsMissing(bool useActivePolling)
        {
            using var root = new TempDirectory(GetTestFilePath());
            string rootPath = root.Path;

            using var physicalFilesWatcher = CreateWatcher(rootPath, useActivePolling);

            // Delete the root so it no longer exists
            Directory.Delete(rootPath, recursive: true);

            // Watching a wildcard pattern when root is missing must not throw
            IChangeToken token = physicalFilesWatcher.CreateFileChangeToken("**/*.json");
            Assert.NotNull(token);
            Assert.False(token.HasChanged);

            Task changed = WhenChanged(token);

            // Recreate the root — token must not fire yet (no matching file)
            Directory.CreateDirectory(rootPath);
            await Task.Delay(WaitTimeForTokenToFire);
            Assert.False(changed.IsCompleted, "Token must not fire when only the root directory is recreated");

            // Create a matching file — now the token must fire
            File.WriteAllText(Path.Combine(rootPath, "config.json"), "{}");

            await changed;
        }

        [Theory]
        [MemberData(nameof(WatcherModeData))]
        public async Task WildcardToken_FiresWhenFileCreatedInMissingPrefixDirectory(bool useActivePolling)
        {
            using var root = new TempDirectory(GetTestFilePath());
            string missingDir = Path.Combine(root.Path, "subdir");

            using var physicalFilesWatcher = CreateWatcher(root.Path, useActivePolling);

            // Watch a wildcard pattern whose non-wildcard prefix directory doesn't exist
            IChangeToken token = physicalFilesWatcher.CreateFileChangeToken("subdir/**/*.json");
            Assert.NotNull(token);
            Assert.False(token.HasChanged);

            Task changed = WhenChanged(token);

            // Create the missing directory - token must not fire yet
            Directory.CreateDirectory(missingDir);
            await Task.Delay(WaitTimeForTokenToFire);
            Assert.False(changed.IsCompleted, "Token must not fire when only the prefix directory is created");

            // Create a matching file — now the token must fire
            File.WriteAllText(Path.Combine(missingDir, "app.json"), "{}");

            await changed;
        }

        [Theory]
        [MemberData(nameof(WatcherModeData))]
        public async Task CreateFileChangeToken_FiresWhenDirectoryIsCreated(bool useActivePolling)
        {
            using var root = new TempDirectory(GetTestFilePath());

            using var physicalFilesWatcher = CreateWatcher(root.Path, useActivePolling);

            IChangeToken token = physicalFilesWatcher.CreateFileChangeToken("newdir");
            Assert.False(token.HasChanged);

            Task changed = WhenChanged(token);

            Assert.False(changed.IsCompleted, "Token must not fire when watching for a directory that doesn't exist");

            Directory.CreateDirectory(Path.Combine(root.Path, "newdir"));

            await changed;
        }

        [Fact]
        // Hidden directories only make sense on Windows.
        [PlatformSpecific(TestPlatforms.Windows)]
        public async Task CreateFileChangeToken_DoesNotFireForHiddenDirectory()
        {
            using var root = new TempDirectory(GetTestFilePath());
            string dirPath = Path.Combine(root.Path, "hiddendir");
            Directory.CreateDirectory(dirPath);
            File.SetAttributes(dirPath, File.GetAttributes(dirPath) | FileAttributes.Hidden);

            using var fileSystemWatcher = new MockFileSystemWatcher(root.Path);
            using var physicalFilesWatcher = new PhysicalFilesWatcher(
                root.Path, fileSystemWatcher, pollForChanges: false);

            IChangeToken token = physicalFilesWatcher.CreateFileChangeToken("hiddendir");
            Assert.False(token.HasChanged);

            fileSystemWatcher.CallOnChanged(new FileSystemEventArgs(WatcherChangeTypes.Changed, root.Path, "hiddendir"));
            await Task.Delay(WaitTimeForTokenToFire);
            Assert.False(token.HasChanged, "Token must not fire for a hidden directory");
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.Browser | TestPlatforms.Wasi | TestPlatforms.iOS | TestPlatforms.tvOS, "System.IO.FileSystem.Watcher is not supported on Browser/WASI/iOS/tvOS")]
        public async Task Watch_DoesNotFireForSiblingDirectoryWithSharedPrefix()
        {
            using var tempDir = new TempDirectory(GetTestFilePath());

            string rootDir = Path.Combine(tempDir.Path, "rootDir");
            string siblingDir = Path.Combine(tempDir.Path, "nextDir");

            Assert.Equal(rootDir.Length, siblingDir.Length);
            Assert.NotEqual(rootDir, siblingDir);

            // rootDir doesn't exist yet — the FSW watches tempDir (ancestor of rootDir).
            using var fsw = new FileSystemWatcher(tempDir.Path);
            using var physicalFilesWatcher = new PhysicalFilesWatcher(
                rootDir, fsw, pollForChanges: false);

            var token = physicalFilesWatcher.CreateFileChangeToken("appsettings.json");
            Task changed = WhenChanged(token);

            Directory.CreateDirectory(rootDir);
            Directory.CreateDirectory(siblingDir);

            // Create a file with the same name in the sibling directory — token must NOT fire
            File.WriteAllText(Path.Combine(siblingDir, "appsettings.json"), "{}");
            await Task.Delay(WaitTimeForTokenToFire);
            Assert.False(changed.IsCompleted, "Token must not fire for a file in a sibling directory with a shared prefix.");

            // Create the file in the actual root directory — token must fire
            File.WriteAllText(Path.Combine(rootDir, "appsettings.json"), "{}");

            await changed;
        }

        [Theory]
        [InlineData(true)]  // Win32Exception -> matched on NativeErrorCode
        [InlineData(false)] // IOException -> matched on HResult
        [SkipOnPlatform(TestPlatforms.Browser | TestPlatforms.Wasi | TestPlatforms.iOS | TestPlatforms.tvOS, "System.IO.FileSystem.Watcher is not supported on Browser/WASI/iOS/tvOS")]
        public async Task OnError_SameErrorRecurs_SecondOccurrenceIsSuppressed(bool win32)
        {
            // Regression test for https://github.com/dotnet/runtime/issues/121475:
            // On a file system that can't be watched (e.g. a WSL path accessed from Windows), enabling
            // the FileSystemWatcher keeps raising the same Error, which cancels tokens, which re-creates
            // tokens and re-enables the watcher, recursing until the stack overflows. The first
            // occurrence of an error is reported, but an identical recurrence (same type and error code)
            // with no change delivered in between is suppressed so the loop can't form.
            using var root = new TempDirectory(GetTestFilePath());
            using var fileSystemWatcher = new MockFileSystemWatcher(root.Path);
            using var physicalFilesWatcher = new PhysicalFilesWatcher(root.Path, fileSystemWatcher, pollForChanges: false);

            // First error is reported: it cancels the token created before it.
            IChangeToken first = physicalFilesWatcher.CreateFileChangeToken("appsettings.json");
            fileSystemWatcher.CallOnError(new ErrorEventArgs(MakeError(win32, code: 5)));
            await WhenChanged(first);

            // The same error (same code) recurs: it must NOT cancel the new token.
            IChangeToken second = physicalFilesWatcher.CreateFileChangeToken("appsettings.json");
            fileSystemWatcher.CallOnError(new ErrorEventArgs(MakeError(win32, code: 5)));
            await Task.Delay(WaitTimeForTokenToFire);
            Assert.False(second.HasChanged, "A repeated identical error must not cancel tokens.");
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        [SkipOnPlatform(TestPlatforms.Browser | TestPlatforms.Wasi | TestPlatforms.iOS | TestPlatforms.tvOS, "System.IO.FileSystem.Watcher is not supported on Browser/WASI/iOS/tvOS")]
        public async Task OnError_DifferentErrorCode_IsReported(bool win32)
        {
            // Distinct errors (same type, different error code) are not the same persistent failure, so
            // each is reported.
            using var root = new TempDirectory(GetTestFilePath());
            using var fileSystemWatcher = new MockFileSystemWatcher(root.Path);
            using var physicalFilesWatcher = new PhysicalFilesWatcher(root.Path, fileSystemWatcher, pollForChanges: false);

            IChangeToken first = physicalFilesWatcher.CreateFileChangeToken("appsettings.json");
            fileSystemWatcher.CallOnError(new ErrorEventArgs(MakeError(win32, code: 5)));
            await WhenChanged(first);

            IChangeToken second = physicalFilesWatcher.CreateFileChangeToken("appsettings.json");
            fileSystemWatcher.CallOnError(new ErrorEventArgs(MakeError(win32, code: 6)));
            await WhenChanged(second);
        }

        [Theory]
        [InlineData(true)]  // InternalBufferOverflowException
        [InlineData(false)] // DirectoryNotFoundException
        [SkipOnPlatform(TestPlatforms.Browser | TestPlatforms.Wasi | TestPlatforms.iOS | TestPlatforms.tvOS, "System.IO.FileSystem.Watcher is not supported on Browser/WASI/iOS/tvOS")]
        public async Task OnError_RecoverableError_IsAlwaysReported(bool bufferOverflow)
        {
            // InternalBufferOverflowException (events were dropped, rescan needed) and
            // DirectoryNotFoundException (the watched directory was deleted/moved) mean the watcher is
            // still functioning or a real change happened, so every occurrence must be reported even when
            // it repeats identically.
            using var root = new TempDirectory(GetTestFilePath());
            using var fileSystemWatcher = new MockFileSystemWatcher(root.Path);
            using var physicalFilesWatcher = new PhysicalFilesWatcher(root.Path, fileSystemWatcher, pollForChanges: false);

            Func<Exception> createError = bufferOverflow
                ? () => new InternalBufferOverflowException()
                : () => new DirectoryNotFoundException();

            IChangeToken first = physicalFilesWatcher.CreateFileChangeToken("appsettings.json");
            fileSystemWatcher.CallOnError(new ErrorEventArgs(createError()));
            await WhenChanged(first);

            IChangeToken second = physicalFilesWatcher.CreateFileChangeToken("appsettings.json");
            fileSystemWatcher.CallOnError(new ErrorEventArgs(createError()));
            await WhenChanged(second);
        }

        private static Exception MakeError(bool win32, int code)
            => win32 ? new Win32Exception(code) : new IOException("watcher error", code);

        [Fact]
        [SkipOnPlatform(TestPlatforms.Browser | TestPlatforms.Wasi | TestPlatforms.iOS | TestPlatforms.tvOS, "System.IO.FileSystem.Watcher is not supported on Browser/WASI/iOS/tvOS")]
        public async Task OnError_SameError_AfterDeliveredChange_IsReportedAgain()
        {
            // A change delivered between two identical errors proves the watcher works, so the second
            // error starts over and is reported rather than suppressed as a persistent recurrence.
            using var root = new TempDirectory(GetTestFilePath());
            using var fileSystemWatcher = new MockFileSystemWatcher(root.Path);
            using var physicalFilesWatcher = new PhysicalFilesWatcher(root.Path, fileSystemWatcher, pollForChanges: false);

            IChangeToken first = physicalFilesWatcher.CreateFileChangeToken("appsettings.json");
            fileSystemWatcher.CallOnError(new ErrorEventArgs(MakeError(win32: false, code: 5)));
            await WhenChanged(first);

            // A delivered change resets the remembered error.
            fileSystemWatcher.CallOnChanged(new FileSystemEventArgs(WatcherChangeTypes.Changed, root.Path, "unrelated.txt"));

            IChangeToken second = physicalFilesWatcher.CreateFileChangeToken("appsettings.json");
            fileSystemWatcher.CallOnError(new ErrorEventArgs(MakeError(win32: false, code: 5)));
            await WhenChanged(second);
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.Browser | TestPlatforms.Wasi | TestPlatforms.iOS | TestPlatforms.tvOS, "System.IO.FileSystem.Watcher is not supported on Browser/WASI/iOS/tvOS")]
        public async Task OnError_ChangeOutsideRoot_DoesNotResetDetection()
        {
            // When the watcher watches an ancestor, it can deliver events for
            // siblings outside _root. Such events must not reset the persistent-error detection, otherwise
            // unrelated activity could prevent suppression from engaging during an unwatchable-root loop.
            using var tempDir = new TempDirectory(GetTestFilePath());
            string rootDir = Path.Combine(tempDir.Path, "rootDir");
            Directory.CreateDirectory(rootDir);

            // The FSW watches the ancestor (tempDir), so it can raise events outside rootDir.
            using var fileSystemWatcher = new MockFileSystemWatcher(tempDir.Path);
            using var physicalFilesWatcher = new PhysicalFilesWatcher(rootDir, fileSystemWatcher, pollForChanges: false);

            IChangeToken first = physicalFilesWatcher.CreateFileChangeToken("appsettings.json");
            fileSystemWatcher.CallOnError(new ErrorEventArgs(MakeError(win32: false, code: 5)));
            await WhenChanged(first);

            // A change to a sibling outside rootDir must NOT reset the remembered error.
            fileSystemWatcher.CallOnChanged(new FileSystemEventArgs(WatcherChangeTypes.Changed, tempDir.Path, "outside.txt"));

            // The same error recurs: it must still be suppressed.
            IChangeToken second = physicalFilesWatcher.CreateFileChangeToken("appsettings.json");
            fileSystemWatcher.CallOnError(new ErrorEventArgs(MakeError(win32: false, code: 5)));
            await Task.Delay(WaitTimeForTokenToFire);
            Assert.False(second.HasChanged, "An out-of-root change must not reset persistent-error detection.");
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.Browser | TestPlatforms.Wasi | TestPlatforms.iOS | TestPlatforms.tvOS, "System.IO.FileSystem.Watcher is not supported on Browser/WASI/iOS/tvOS")]
        public async Task OnError_NullException_IsAlwaysReported()
        {
            // An Error with no exception carries no identity to de-duplicate, so every occurrence is
            // reported rather than suppressed.
            using var root = new TempDirectory(GetTestFilePath());
            using var fileSystemWatcher = new MockFileSystemWatcher(root.Path);
            using var physicalFilesWatcher = new PhysicalFilesWatcher(root.Path, fileSystemWatcher, pollForChanges: false);

            IChangeToken first = physicalFilesWatcher.CreateFileChangeToken("appsettings.json");
            fileSystemWatcher.CallOnError(new ErrorEventArgs(null!));
            await WhenChanged(first);

            IChangeToken second = physicalFilesWatcher.CreateFileChangeToken("appsettings.json");
            fileSystemWatcher.CallOnError(new ErrorEventArgs(null!));
            await WhenChanged(second);
        }

        private class TestPollingChangeToken : IPollingChangeToken
        {
            private bool _hasChanged;

            public int Id { get; set; }

            public CancellationTokenSource CancellationTokenSource { get; set; }

            // When set, polling the token fails with this exception.
            public Exception PollingException { get; set; }

            public bool HasChanged
            {
                get => PollingException is null ? _hasChanged : throw PollingException;
                set => _hasChanged = value;
            }

            public bool ActiveChangeCallbacks => throw new NotImplementedException();

            public IDisposable RegisterChangeCallback(Action<object> callback, object state)
            {
                throw new NotImplementedException();
            }
        }
    }
}
