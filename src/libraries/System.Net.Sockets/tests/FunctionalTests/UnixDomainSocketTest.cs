// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.DotNet.RemoteExecutor;

using Xunit;
using Xunit.Abstractions;

namespace System.Net.Sockets.Tests
{
    [SkipOnPlatform(TestPlatforms.Wasi, "Wasi doesn't support UnixDomainSocket")]
    public class UnixDomainSocketTest
    {
        private readonly ITestOutputHelper _log;

        public UnixDomainSocketTest(ITestOutputHelper output)
        {
            _log = output;
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.iOS | TestPlatforms.tvOS)]
        public void Socket_OSSupportsUnixDomainSockets_OnAppleMobile()
        {
            Assert.True(Socket.OSSupportsUnixDomainSockets);

            using Socket socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            UnixDomainSocketEndPoint endPoint = new("socket");
            Assert.Equal(AddressFamily.Unix, socket.AddressFamily);
            Assert.Equal(AddressFamily.Unix, endPoint.AddressFamily);
            Assert.Equal("socket", endPoint.ToString());

            using Socket clone = new Socket(socket.SafeHandle);
            Assert.Equal(AddressFamily.Unix, clone.AddressFamily);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.SupportsUnixDomainSocketBinding))]
        [SkipOnPlatform(TestPlatforms.LinuxBionic, "SElinux blocks UNIX sockets in our CI environment")]
        public async Task Socket_ConnectAsyncUnixDomainSocketEndPoint_Success()
        {
            string path = null;
            SocketTestServer server = null;
            UnixDomainSocketEndPoint endPoint = null;

            for (int attempt = 0; attempt < 5; attempt++)
            {
                path = GetRandomNonExistingFilePath();
                endPoint = new UnixDomainSocketEndPoint(path);
                try
                {
                    server = SocketTestServer.SocketTestServerFactory(SocketImplementationType.Async, endPoint, ProtocolType.Unspecified);
                    break;
                }
                catch (SocketException)
                {
                    //Path selection is contingent on a successful Bind().
                    //If it fails, the next iteration will try another path.
                }
            }

            try
            {
                Assert.NotNull(server);

                SocketAsyncEventArgs args = new SocketAsyncEventArgs();
                args.RemoteEndPoint = endPoint;
                args.Completed += (s, e) => ((TaskCompletionSource)e.UserToken).SetResult();

                var complete = new TaskCompletionSource();
                args.UserToken = complete;

                using (Socket sock = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
                {
                    bool willRaiseEvent = sock.ConnectAsync(args);
                    if (willRaiseEvent)
                    {
                        await complete.Task;
                    }

                    Assert.Equal(SocketError.Success, args.SocketError);
                    Assert.Null(args.ConnectByNameError);
                }
            }
            finally
            {
                server?.Dispose();

                Assert.False(File.Exists(path));
            }
        }

        [ConditionalFact(typeof(Socket), nameof(Socket.OSSupportsUnixDomainSockets))]
        public async Task Socket_ConnectAsyncUnixDomainSocketEndPoint_NotServer()
        {
            string path = GetRandomNonExistingFilePath();
            var endPoint = new UnixDomainSocketEndPoint(path);
            try
            {
                SocketAsyncEventArgs args = new SocketAsyncEventArgs();
                args.RemoteEndPoint = endPoint;
                args.Completed += (s, e) => ((TaskCompletionSource)e.UserToken).SetResult();

                var complete = new TaskCompletionSource();
                args.UserToken = complete;

                using (Socket sock = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
                {
                    bool willRaiseEvent = sock.ConnectAsync(args);
                    if (willRaiseEvent)
                    {
                        await complete.Task;

                        Assert.Equal(
                            OperatingSystem.IsWindows() ? SocketError.ConnectionRefused : SocketError.AddressNotAvailable,
                            args.SocketError);
                    }

                    Assert.Equal(
                        RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? SocketError.ConnectionRefused : SocketError.AddressNotAvailable,
                        args.SocketError);
                }
            }
            finally
            {
                try { File.Delete(path); }
                catch { }
            }
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.SupportsUnixDomainSocketBinding))]
        [SkipOnPlatform(TestPlatforms.LinuxBionic, "SElinux blocks UNIX sockets in our CI environment")]
        public void Socket_SendReceive_Success()
        {
            string path = GetRandomNonExistingFilePath();
            var endPoint = new UnixDomainSocketEndPoint(path);
            using (var server = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
            using (var client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
            {
                server.Bind(endPoint);
                server.Listen(1);

                client.Connect(endPoint);
                using (Socket accepted = server.Accept())
                {
                    var data = new byte[1];
                    for (int i = 0; i < 10; i++)
                    {
                        data[0] = (byte)i;

                        accepted.Send(data);
                        data[0] = 0;

                        Assert.Equal(1, client.Receive(data));
                        Assert.Equal(i, data[0]);
                    }
                }
            }

            Assert.False(File.Exists(path));
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.SupportsUnixDomainSocketBinding))]
        [SkipOnPlatform(TestPlatforms.LinuxBionic, "SElinux blocks UNIX sockets in our CI environment")]
        public void Socket_SendReceive_Clone_Success()
        {
            string path = GetRandomNonExistingFilePath();
            var endPoint = new UnixDomainSocketEndPoint(path);
            using (var server = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
            using (var client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
            {
                server.Bind(endPoint);
                server.Listen(1);
                client.Connect(endPoint);

                using (Socket accepted = server.Accept())
                {
                    using var clientClone = new Socket(client.SafeHandle);
                    using var acceptedClone = new Socket(accepted.SafeHandle);

                    _log.WriteLine($"accepted: LocalEndPoint={accepted.LocalEndPoint} RemoteEndPoint={accepted.RemoteEndPoint}");
                    _log.WriteLine($"acceptedClone: LocalEndPoint={acceptedClone.LocalEndPoint} RemoteEndPoint={acceptedClone.RemoteEndPoint}");

                    Assert.Equal(AddressFamily.Unix, clientClone.AddressFamily);
                    Assert.Equal(AddressFamily.Unix, acceptedClone.AddressFamily);
                    Assert.True(clientClone.Connected);
                    Assert.True(acceptedClone.Connected);
                    Assert.NotNull(clientClone.LocalEndPoint);
                    Assert.NotNull(clientClone.RemoteEndPoint);
                    Assert.NotNull(acceptedClone.LocalEndPoint);
                    Assert.NotNull(acceptedClone.RemoteEndPoint);
                    Assert.Equal(client.LocalEndPoint.ToString(), clientClone.LocalEndPoint.ToString());
                    Assert.Equal(client.RemoteEndPoint.ToString(), clientClone.RemoteEndPoint.ToString());
                    Assert.Equal(accepted.LocalEndPoint.ToString(), acceptedClone.LocalEndPoint.ToString());
                    Assert.Equal(accepted.RemoteEndPoint.ToString(), acceptedClone.RemoteEndPoint.ToString());

                    var data = new byte[1];
                    for (int i = 0; i < 10; i++)
                    {
                        data[0] = (byte)i;

                        acceptedClone.Send(data);
                        data[0] = 0;

                        Assert.Equal(1, clientClone.Receive(data));
                        Assert.Equal(i, data[0]);
                    }
                }
            }

            Assert.False(File.Exists(path));
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.SupportsUnixDomainSocketBinding))]
        [SkipOnPlatform(TestPlatforms.LinuxBionic, "SElinux blocks UNIX sockets in our CI environment")]
        public async Task Socket_SendReceiveAsync_Success()
        {
            string path = GetRandomNonExistingFilePath();
            var endPoint = new UnixDomainSocketEndPoint(path);
            using (var server = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
            using (var client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
            {
                server.Bind(endPoint);
                server.Listen(1);

                await client.ConnectAsync(endPoint);
                using (Socket accepted = await server.AcceptAsync())
                {
                    var data = new byte[1];
                    for (int i = 0; i < 10; i++)
                    {
                        data[0] = (byte)i;

                        await accepted.SendAsync(new ArraySegment<byte>(data), SocketFlags.None);
                        data[0] = 0;

                        Assert.Equal(1, await client.ReceiveAsync(new ArraySegment<byte>(data), SocketFlags.None));
                        Assert.Equal(i, data[0]);
                    }
                }
            }

            Assert.False(File.Exists(path));
        }

        [ActiveIssue("https://github.com/dotnet/runtime/issues/26189", TestPlatforms.Windows)]
        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.SupportsUnixDomainSocketBinding))]
        [InlineData(5000, 1, 1)]
        [InlineData(500, 18, 21)]
        [InlineData(500, 21, 18)]
        [InlineData(5, 128000, 64000)]
        [SkipOnPlatform(TestPlatforms.LinuxBionic, "SElinux blocks UNIX sockets in our CI environment")]
        public async Task Socket_SendReceiveAsync_PropagateToStream_Success(int iterations, int writeBufferSize, int readBufferSize)
        {
            var writeBuffer = new byte[writeBufferSize * iterations];
            Random.Shared.NextBytes(writeBuffer);
            var readData = new MemoryStream();

            string path = GetRandomNonExistingFilePath();
            var endPoint = new UnixDomainSocketEndPoint(path);
            using (var server = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
            using (var client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
            {
                server.Bind(endPoint);
                server.Listen(1);

                Task<Socket> serverAccept = server.AcceptAsync();
                await Task.WhenAll(serverAccept, client.ConnectAsync(endPoint));

                Task clientReceives = Task.Run(async () =>
                {
                    byte[] buffer = new byte[readBufferSize];
                    while (true)
                    {
                        int bytesRead = await client.ReceiveAsync(new Memory<byte>(buffer), SocketFlags.None);
                        if (bytesRead == 0)
                        {
                            break;
                        }
                        Assert.InRange(bytesRead, 1, writeBuffer.Length - readData.Length);
                        readData.Write(buffer, 0, bytesRead);
                    }
                });

                using (Socket accepted = await serverAccept)
                {
                    for (int iter = 0; iter < iterations; iter++)
                    {
                        Task<int> sendTask = accepted.SendAsync(new ArraySegment<byte>(writeBuffer, iter * writeBufferSize, writeBufferSize), SocketFlags.None);
                        await await Task.WhenAny(clientReceives, sendTask);
                        Assert.Equal(writeBufferSize, await sendTask);
                    }
                }

                await clientReceives;
            }

            Assert.Equal(writeBuffer.Length, readData.Length);
            AssertExtensions.SequenceEqual(writeBuffer, readData.ToArray());

            Assert.False(File.Exists(path));
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.SupportsUnixDomainSocketBinding))]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/26189", TestPlatforms.Windows)]
        [InlineData(false)]
        [InlineData(true)]
        [SkipOnPlatform(TestPlatforms.LinuxBionic, "SElinux blocks UNIX sockets in our CI environment")]
        public async Task ConcurrentSendReceive(bool forceNonBlocking)
        {
            using (Socket server = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
            using (Socket client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
            {
                const int Iters = 25;
                byte[] sendData = new byte[Iters];
                byte[] receiveData = new byte[sendData.Length];
                Random.Shared.NextBytes(sendData);

                string path = GetRandomNonExistingFilePath();

                server.Bind(new UnixDomainSocketEndPoint(path));
                server.Listen(1);

                Task<Socket> acceptTask = server.AcceptAsync();
                client.Connect(new UnixDomainSocketEndPoint(path));
                await acceptTask;
                Socket accepted = acceptTask.Result;

                client.ForceNonBlocking(forceNonBlocking);
                accepted.ForceNonBlocking(forceNonBlocking);

                Task[] writes = new Task[Iters];
                Task<int>[] reads = new Task<int>[Iters];
                for (int i = 0; i < Iters; i++)
                {
                    reads[i] = Task.Factory.StartNew(s => accepted.Receive(receiveData, (int)s, 1, SocketFlags.None), i,
                        CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                }
                for (int i = 0; i < Iters; i++)
                {
                    writes[i] = Task.Factory.StartNew(s => client.Send(sendData, (int)s, 1, SocketFlags.None), i,
                        CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                }
                await TestSettings.WhenAllOrAnyFailedWithTimeout(writes.Concat(reads).ToArray());

                AssertExtensions.SequenceEqual(sendData.OrderBy(i => i).ToArray(), receiveData.OrderBy(i => i).ToArray());
            }
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.SupportsUnixDomainSocketBinding))]
        [SkipOnPlatform(TestPlatforms.LinuxBionic, "SElinux blocks UNIX sockets in our CI environment")]
        public async Task ConcurrentSendReceiveAsync()
        {
            using (Socket server = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
            using (Socket client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
            {
                const int Iters = 2048;
                byte[] sendData = new byte[Iters];
                byte[] receiveData = new byte[sendData.Length];
                Random.Shared.NextBytes(sendData);

                string path = GetRandomNonExistingFilePath();

                server.Bind(new UnixDomainSocketEndPoint(path));
                server.Listen(1);

                Task<Socket> acceptTask = server.AcceptAsync();
                client.Connect(new UnixDomainSocketEndPoint(path));
                await acceptTask;
                Socket accepted = acceptTask.Result;

                Task[] writes = new Task[Iters];
                Task<int>[] reads = new Task<int>[Iters];
                for (int i = 0; i < Iters; i++)
                {
                    writes[i] = client.SendAsync(new ArraySegment<byte>(sendData, i, 1), SocketFlags.None);
                }
                for (int i = 0; i < Iters; i++)
                {
                    reads[i] = accepted.ReceiveAsync(new ArraySegment<byte>(receiveData, i, 1), SocketFlags.None);
                }

                await TestSettings.WhenAllOrAnyFailedWithTimeout(writes.Concat(reads).ToArray());

                AssertExtensions.SequenceEqual(sendData, receiveData);
            }
        }

        [ConditionalFact(typeof(Socket), nameof(Socket.OSSupportsUnixDomainSockets))]
        public void UnixDomainSocketEndPoint_InvalidPaths_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => new UnixDomainSocketEndPoint(null));
            Assert.Throws<ArgumentOutOfRangeException>(() => new UnixDomainSocketEndPoint(string.Empty));

            FieldInfo fi = typeof(UnixDomainSocketEndPoint).GetField("s_nativePathLength", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(fi);

            int maxNativeSize = (int)fi.GetValue(null);
            string invalidLengthString = new string('a', maxNativeSize + 1);
            Assert.Throws<ArgumentOutOfRangeException>(() => new UnixDomainSocketEndPoint(invalidLengthString));
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.SupportsUnixDomainSocketBinding))]
        [SkipOnPlatform(TestPlatforms.LinuxBionic, "SElinux blocks UNIX sockets in our CI environment")]
        public void UnixDomainSocketEndPoint_RemoteEndPointEqualsBindAddress() =>
            RemoteEndPointEqualsBindAddress(abstractAddress: false);

        [ConditionalFact(typeof(Socket), nameof(Socket.OSSupportsUnixDomainSockets))]
        [PlatformSpecific(TestPlatforms.Linux)]
        [SkipOnPlatform(TestPlatforms.LinuxBionic, "SElinux blocks UNIX sockets in our CI environment")]
        public void UnixDomainSocketEndPoint_AbstractRemoteEndPointEqualsBindAddress() =>
            RemoteEndPointEqualsBindAddress(abstractAddress: true);

        private static void RemoteEndPointEqualsBindAddress(bool abstractAddress)
        {
            string serverAddress;
            string clientAddress;
            string expectedClientAddress;
            if (abstractAddress)
            {
                // An abstract socket address starts with a zero byte.
                serverAddress = '\0' + Guid.NewGuid().ToString();
                clientAddress = '\0' + Guid.NewGuid().ToString() + "ABC";
                expectedClientAddress = '@' + clientAddress.Substring(1);
            }
            else
            {
                serverAddress = GetRandomNonExistingFilePath();
                clientAddress = GetRandomNonExistingFilePath() + "ABC";
                expectedClientAddress = clientAddress;
            }

            using (Socket server = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
            {
                server.Bind(new UnixDomainSocketEndPoint(serverAddress));
                server.Listen(1);

                using (Socket client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
                {
                    // Bind the client.
                    client.Bind(new UnixDomainSocketEndPoint(clientAddress));
                    client.Connect(new UnixDomainSocketEndPoint(serverAddress));
                    using (Socket acceptedClient = server.Accept())
                    {
                        // Verify the client address on the server.
                        EndPoint clientAddressOnServer = acceptedClient.RemoteEndPoint;
                        Assert.True(string.CompareOrdinal(expectedClientAddress, clientAddressOnServer.ToString()) == 0);
                    }
                }
            }

            Assert.False(File.Exists(serverAddress));
            Assert.False(File.Exists(clientAddress));
        }

        [ConditionalTheory(typeof(Socket), nameof(Socket.OSSupportsUnixDomainSockets))]
        [PlatformSpecific(TestPlatforms.Linux)]
        [SkipOnPlatform(TestPlatforms.LinuxBionic, "SElinux blocks UNIX sockets in our CI environment")]
        [InlineData("Task", 20)]
        [InlineData("Task", 100)]
        [InlineData("SocketAsyncEventArgs", 20)]
        [InlineData("SocketAsyncEventArgs", 100)]
        public async Task AcceptAsync_RemoteAddressLongerThanListenerAddress_Success(string acceptMode, int clientAddressLength)
        {
            string serverAddress = "\0" + Guid.NewGuid().ToString("N").Substring(0, 4);
            string clientAddress = ("\0" + Guid.NewGuid().ToString("N") + new string('x', clientAddressLength)).Substring(0, clientAddressLength);

            using Socket server = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            server.Bind(new UnixDomainSocketEndPoint(serverAddress));
            server.Listen(1);

            using Socket client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            client.Bind(new UnixDomainSocketEndPoint(clientAddress));

            Task<Socket> acceptTask = acceptMode == "Task" ? server.AcceptAsync() : AcceptWithSocketAsyncEventArgs(server);

            await client.ConnectAsync(new UnixDomainSocketEndPoint(serverAddress));

            using Socket accepted = await acceptTask.WaitAsync(TestSettings.PassingTestTimeout);
            Assert.Equal('@' + clientAddress.Substring(1), accepted.RemoteEndPoint.ToString());

            static Task<Socket> AcceptWithSocketAsyncEventArgs(Socket server)
            {
                var tcs = new TaskCompletionSource<Socket>(TaskCreationOptions.RunContinuationsAsynchronously);
                var saea = new SocketAsyncEventArgs();
                saea.Completed += (_, e) => Complete(e);
                if (!server.AcceptAsync(saea))
                {
                    Complete(saea);
                }

                return tcs.Task;

                void Complete(SocketAsyncEventArgs e)
                {
                    if (e.SocketError == SocketError.Success)
                    {
                        tcs.SetResult(e.AcceptSocket);
                    }
                    else
                    {
                        tcs.SetException(new SocketException((int)e.SocketError));
                    }

                    e.Dispose();
                }
            }
        }

        [ConditionalFact(typeof(Socket), nameof(Socket.OSSupportsUnixDomainSockets))]
        [PlatformSpecific(TestPlatforms.AnyUnix & ~TestPlatforms.Linux)] // Don't support abstract socket addresses.
        [ActiveIssue("https://github.com/dotnet/runtime/issues/50568", TestPlatforms.Android | TestPlatforms.LinuxBionic)]
        public void UnixDomainSocketEndPoint_UsingAbstractSocketAddressOnUnsupported_Throws()
        {
            // An abstract socket address starts with a zero byte.
            string address = '\0' + Guid.NewGuid().ToString();

            // Bind
            using (Socket socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
            {
                Assert.ThrowsAny<SocketException>(() => socket.Bind(new UnixDomainSocketEndPoint(address)));
            }

            // Connect
            using (Socket socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
            {
                Assert.ThrowsAny<SocketException>(() => socket.Connect(new UnixDomainSocketEndPoint(address)));
            }
        }

        [ConditionalFact(typeof(UnixDomainSocketTest), nameof(IsSubWindows10))]
        [PlatformSpecific(TestPlatforms.Windows)]
        public void Socket_CreateUnixDomainSocket_Throws_OnWindows()
        {
            AssertExtensions.Throws<ArgumentNullException>("path", () => new UnixDomainSocketEndPoint(null));
            AssertExtensions.Throws<ArgumentOutOfRangeException>("path", () => new UnixDomainSocketEndPoint(""));
            AssertExtensions.Throws<ArgumentOutOfRangeException>("path", () => new UnixDomainSocketEndPoint(new string('s', 1000)));
            Assert.Throws<PlatformNotSupportedException>(() => new UnixDomainSocketEndPoint("hello"));
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [SkipOnPlatform(TestPlatforms.LinuxBionic, "SElinux blocks UNIX sockets in our CI environment")]
        public async Task UnixDomainSocketEndPoint_RelativePathDeletesFile()
        {
            if (!Socket.OSSupportsUnixDomainSockets)
            {
                return;
            }
            await RemoteExecutor.Invoke(() =>
            {
                using (Socket socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
                {
                    // Bind to a relative path.
                    string path = GetRandomNonExistingFilePath();
                    string wd = Path.GetDirectoryName(path);
                    Directory.SetCurrentDirectory(wd);
                    socket.Bind(new UnixDomainSocketEndPoint(Path.GetFileName(path)));
                    Assert.True(File.Exists(path));

                    string otherDir = GetRandomNonExistingFilePath();
                    Directory.CreateDirectory(otherDir);
                    try
                    {
                        // Change to another directory.
                        Directory.SetCurrentDirectory(Path.GetDirectoryName(path));

                        // Dispose deletes file from original path.
                        socket.Dispose();
                        Assert.False(File.Exists(path));
                    }
                    finally
                    {
                        Directory.SetCurrentDirectory(wd);
                        Directory.Delete(otherDir);
                    }
                }
            }).DisposeAsync();
        }

        [ConditionalFact(typeof(Socket), nameof(Socket.OSSupportsUnixDomainSockets))]
        public void AbstractPathEquality()
        {
            string abstractPath = '\0' + Guid.NewGuid().ToString();
            UnixDomainSocketEndPoint endPoint1 = new(abstractPath);
            UnixDomainSocketEndPoint endPoint2 = new(abstractPath);
            UnixDomainSocketEndPoint endPoint3 = new('\0' + Guid.NewGuid().ToString());

            Assert.Equal(endPoint1, endPoint2);
            Assert.Equal(endPoint1.GetHashCode(), endPoint2.GetHashCode());

            Assert.NotEqual(endPoint1, endPoint3);
            Assert.NotEqual(endPoint2, endPoint3);
        }

        [ConditionalFact(typeof(Socket), nameof(Socket.OSSupportsUnixDomainSockets))]
        public void FilePathEquality()
        {
            string path1 = "relative" + Path.DirectorySeparatorChar + "path";
            string path2 = new(path1); // make a copy to avoid reference equality
            string path3 = GetRandomNonExistingFilePath();

            UnixDomainSocketEndPoint endPoint1 = new(path1);
            UnixDomainSocketEndPoint endPoint2 = new(path2);
            UnixDomainSocketEndPoint endPoint3 = new(path3);

            Assert.Equal(endPoint1, endPoint2);
            Assert.Equal(endPoint1.GetHashCode(), endPoint2.GetHashCode());

            Assert.NotEqual(endPoint1, endPoint3);
            Assert.NotEqual(endPoint2, endPoint3);
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.SupportsUnixDomainSocketBinding))]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/26189", TestPlatforms.Windows)]
        [SkipOnPlatform(TestPlatforms.LinuxBionic, "SElinux blocks UNIX sockets in our CI environment")]
        [InlineData(true)]
        [InlineData(false)]
        public async Task ReceiveFrom_EndPoints_Correct(bool useAsync)
        {
            string serverAddress = GetRandomNonExistingFilePath();
            string clientAddress = GetRandomNonExistingFilePath() + "ABCD";

            using (Socket server = new Socket(AddressFamily.Unix, SocketType.Dgram, ProtocolType.Unspecified))
            {
                server.Bind(new UnixDomainSocketEndPoint(serverAddress));
                using (Socket client = new Socket(AddressFamily.Unix, SocketType.Dgram, ProtocolType.Unspecified))
                {
                    byte[] data = Encoding.ASCII.GetBytes(nameof(ReceiveFrom_EndPoints_Correct));
                    // Bind the client.
                    client.Bind(new UnixDomainSocketEndPoint(clientAddress));

                    var sender = new UnixDomainSocketEndPoint(GetRandomNonExistingFilePath());
                    EndPoint senderRemote = (EndPoint)sender;
                    int transferredBytes;
                    if (useAsync)
                    {
                        transferredBytes = await client.SendToAsync(data, server.LocalEndPoint);
                    }
                    else
                    {
                        transferredBytes = client.SendTo(data, server.LocalEndPoint);
                    }
                    Assert.Equal(data.Length, transferredBytes);

                    byte[] buffer = new byte[data.Length * 2];
                    if (useAsync)
                    {
                        SocketReceiveFromResult result = await server.ReceiveFromAsync(buffer, senderRemote);
                        Assert.Equal(clientAddress, result.RemoteEndPoint.ToString());
                        Assert.Equal(data.Length, result.ReceivedBytes);
                    }
                    else
                    {
                        transferredBytes = server.ReceiveFrom(buffer, ref senderRemote);
                        Assert.Equal(data.Length, transferredBytes);
                        Assert.Equal(clientAddress, senderRemote.ToString());
                    }
                }
            }
        }

        [ConditionalFact(typeof(Socket), nameof(Socket.OSSupportsUnixDomainSockets))]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/52124", TestPlatforms.iOS | TestPlatforms.tvOS | TestPlatforms.MacCatalyst)]
        public async Task UnixDomainSocket_Receive_GetsCanceledByDispose()
        {
            string path = GetRandomNonExistingFilePath();
            var endPoint = new UnixDomainSocketEndPoint(path);

            using (var server = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
            using (var client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
            {
                server.Bind(endPoint);
                server.Listen(1);

                client.Connect(endPoint);
                int msDelay = 100;
                bool readFailed = false;
                byte[] buffer = new byte[100];
                using (Socket accepted = server.Accept())
                {
                    while (msDelay < 10_000)
                    {
                        Task disposeTask = Task.Run(() =>
                        {
                            Thread.Sleep(msDelay);
                            client.Dispose();
                        });

                        try
                        {
                            client.Receive(buffer);
                        }
                        catch (SocketException)
                        {
                            await disposeTask;
                            readFailed = true;
                            break;
                        }
                        catch (ObjectDisposedException)
                        {
                            await disposeTask;
                            // Dispose happened before the operation, retry.
                            msDelay *= 2;
                            continue;
                        }
                    }
                }
                Assert.True(readFailed);
            }
        }

        internal static string GetRandomNonExistingFilePath()
        {
            string directory = PlatformDetection.UnixDomainSocketDirectory;
            bool isAppleMobile = PlatformDetection.IsiOS || PlatformDetection.IstvOS;

            string result;
            do
            {
                string fileName = Path.GetRandomFileName();
                if (isAppleMobile)
                {
                    // App container paths are long; leave room for the socket name and test-specific suffixes.
                    fileName = fileName.Substring(0, 8);
                }
                else
                {
                    // Append a random number of characters to get variable name length.
                    fileName += new string('A', Random.Shared.Next(1, 32));
                }

                result = Path.Combine(directory, fileName);
            }
            while (File.Exists(result));

            return result;
        }

        private static bool IsSubWindows10 => PlatformDetection.IsWindows && PlatformDetection.WindowsVersion < 10;
    }
}
