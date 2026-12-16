// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Net.Test.Common;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.X509Certificates.Tests.Common;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace System.Net.Security.Tests
{
    public static partial class TestHelper
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int SslKeyUpdate(SafeHandle ssl, int request);

        internal static byte[] CreateKeyUpdate(SslStream stream)
        {
            SafeHandle ssl = (SafeHandle)typeof(SslStream).GetField("_securityContext", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(stream)!;
            SafeHandle bio = (SafeHandle)ssl.GetType().GetProperty("OutputBio")!.GetValue(ssl)!;
            string libraryName = PlatformDetection.OpenSslVersion.Major >= 3
                ? $"libssl.so.{PlatformDetection.OpenSslVersion.Major}"
                : "libssl.so.1.1";
            IntPtr library = NativeLibrary.Load(libraryName);
            try
            {
                SslKeyUpdate update = Marshal.GetDelegateForFunctionPointer<SslKeyUpdate>(NativeLibrary.GetExport(library, "SSL_key_update"));
                Assert.Equal(1, update(ssl, 1 /* SSL_KEY_UPDATE_REQUESTED */));
                Assert.Equal(1, SslDoHandshake(ssl, out int error, processPeer: 0));
                Assert.Equal(0, error);
                byte[] ciphertext = new byte[1024];
                int length = BioDrainSpill(bio, ciphertext, ciphertext.Length);
                Assert.InRange(length, 1, ciphertext.Length);
                return ciphertext.AsSpan(0, length).ToArray();
            }
            finally
            {
                NativeLibrary.Free(library);
            }
        }

        [LibraryImport("libSystem.Security.Cryptography.Native.OpenSsl", EntryPoint = "CryptoNative_SslDoHandshake")]
        private static partial int SslDoHandshake(SafeHandle ssl, out int error, int processPeer);

        [LibraryImport("libSystem.Security.Cryptography.Native.OpenSsl", EntryPoint = "CryptoNative_BioDrainSpill")]
        private static partial int BioDrainSpill(SafeHandle bio, [Out] byte[] destination, int length);

        private static readonly X509KeyUsageExtension s_eeKeyUsage =
            new X509KeyUsageExtension(
                X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment | X509KeyUsageFlags.DataEncipherment,
                critical: false);

        private static readonly X509EnhancedKeyUsageExtension s_tlsServerEku =
            new X509EnhancedKeyUsageExtension(
                new OidCollection
                {
                    new Oid("1.3.6.1.5.5.7.3.1", null)
                },
                false);

        private static readonly X509EnhancedKeyUsageExtension s_tlsClientEku =
            new X509EnhancedKeyUsageExtension(
                new OidCollection
                {
                    new Oid("1.3.6.1.5.5.7.3.2", null)
                },
                false);

        private static readonly X509BasicConstraintsExtension s_eeConstraints =
            new X509BasicConstraintsExtension(false, false, 0, false);

        public static readonly byte[] s_ping = "PING"u8.ToArray();
        public static readonly byte[] s_pong = "PONG"u8.ToArray();

        public static bool AllowAnyServerCertificate(object sender, X509Certificate certificate, X509Chain chain, SslPolicyErrors sslPolicyErrors)
        {
            return true;
        }

        public static (SslStream ClientStream, SslStream ServerStream) GetConnectedSslStreams(bool leaveInnerStreamOpen = false)
        {
            (Stream clientStream, Stream serverStream) = GetConnectedStreams();
            return (new SslStream(clientStream, leaveInnerStreamOpen), new SslStream(serverStream, leaveInnerStreamOpen));
        }

        public static (Stream ClientStream, Stream ServerStream) GetConnectedStreams()
        {
            if (Capability.SecurityForceSocketStreams())
            {
                // DOTNET_TEST_NET_SECURITY_FORCE_SOCKET_STREAMS is set.
                return GetConnectedTcpStreams();
            }

            return ConnectedStreams.CreateBidirectional(initialBufferSize: 4096, maxBufferSize: int.MaxValue);
        }

        internal static (NetworkStream ClientStream, NetworkStream ServerStream) GetConnectedTcpStreams()
        {
            using (Socket listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
            {
                listener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
                listener.Listen(1);

                var clientSocket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                clientSocket.Connect(listener.LocalEndPoint);
                Socket serverSocket = listener.Accept();

                serverSocket.NoDelay = true;
                clientSocket.NoDelay = true;

                return (new NetworkStream(clientSocket, ownsSocket: true), new NetworkStream(serverSocket, ownsSocket: true));
            }
        }

        internal static async Task<(NetworkStream ClientStream, NetworkStream ServerStream)> GetConnectedTcpStreamsAsync()
        {
            using (Socket listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
            {
                listener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
                listener.Listen(1);

                var clientSocket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                Task<Socket> acceptTask = listener.AcceptAsync(CancellationToken.None).AsTask();
                await clientSocket.ConnectAsync(listener.LocalEndPoint).WaitAsync(TestConfiguration.PassingTestTimeout);
                Socket serverSocket = await acceptTask.WaitAsync(TestConfiguration.PassingTestTimeout);

                serverSocket.NoDelay = true;
                clientSocket.NoDelay = true;

                return (new NetworkStream(clientSocket, ownsSocket: true), new NetworkStream(serverSocket, ownsSocket: true));
            }
        }

        internal static void CleanupCertificates([CallerMemberName] string? testName = null, StoreName storeName = StoreName.CertificateAuthority)
        {
            string caName = $"O={testName}";
            try
            {
                using (X509Store store = new X509Store(storeName, StoreLocation.LocalMachine))
                {
                    store.Open(OpenFlags.ReadWrite);
                    foreach (X509Certificate2 cert in store.Certificates)
                    {
                        if (cert.Subject.Contains(caName))
                        {
                            store.Remove(cert);
                        }
                        cert.Dispose();
                    }
                }
            }
            catch { };

            try
            {
                using (X509Store store = new X509Store(storeName, StoreLocation.CurrentUser))
                {
                    store.Open(OpenFlags.ReadWrite);
                    foreach (X509Certificate2 cert in store.Certificates)
                    {
                        if (cert.Subject.Contains(caName))
                        {
                            store.Remove(cert);
                        }
                        cert.Dispose();
                    }
                }
            }
            catch { };
        }

        internal static async Task PingPong(SslStream client, SslStream server, CancellationToken cancellationToken = default)
        {
            byte[] buffer = new byte[s_ping.Length];
            ValueTask t = client.WriteAsync(s_ping, cancellationToken);

            int remains = s_ping.Length;
            while (remains > 0)
            {
                int readLength = await server.ReadAsync(buffer, buffer.Length - remains, remains, cancellationToken);
                Assert.True(readLength > 0);
                remains -= readLength;
            }
            Assert.Equal(s_ping, buffer);
            await t;

            t = server.WriteAsync(s_pong, cancellationToken);
            remains = s_pong.Length;
            while (remains > 0)
            {
                int readLength = await client.ReadAsync(buffer, buffer.Length - remains, remains, cancellationToken);
                Assert.True(readLength > 0);
                remains -= readLength;
            }

            Assert.Equal(s_pong, buffer);
            await t;
        }

        internal static string GetTestSNIName(string testMethodName, params SslProtocols?[] protocols)
        {
            static string ProtocolToString(SslProtocols? protocol)
            {
                return (protocol?.ToString() ?? "null").Replace(", ", "-");
            }

            var args = string.Join(".", protocols.Select(p => ProtocolToString(p)));
            var name = testMethodName.Length > 63 ? testMethodName.Substring(0, 63) : testMethodName;

            name = $"{name}.{args}";
            if (PlatformDetection.IsAndroid)
            {
                // Android does not support underscores in host names
                name = name.Replace("_", string.Empty);
            }

            return name;
        }

        internal static async Task<Exception> WaitForSecureConnection(SslStream client, SslClientAuthenticationOptions clientOptions, SslStream server, SslServerAuthenticationOptions serverOptions)
        {
            Task serverTask = null;
            Task clientTask = null;

            // check if failed synchronously
            try
            {
                serverTask = server.AuthenticateAsServerAsync(serverOptions, CancellationToken.None);
                clientTask = client.AuthenticateAsClientAsync(clientOptions, CancellationToken.None);
            }
            catch (Exception e)
            {
                client.Close();
                server.Close();

                if (!(e is AuthenticationException || e is Win32Exception))
                {
                    throw;
                }

                if (serverTask != null)
                {
                    // i.e. for server we used DEFAULT options but for client we chose not supported cipher suite
                    //      this will cause client to fail synchronously while server awaits connection
                    try
                    {
                        // since we broke connection the server should finish
                        await serverTask;
                    }
                    catch (AuthenticationException) { }
                    catch (Win32Exception) { }
                    catch (IOException) { }
                }

                return e;
            }

            // Since we got here it means client and server have at least 1 choice
            // of cipher suite
            // Now we expect both sides to fail or both to succeed

            Exception failure = null;
            Task task = null;

            try
            {
                task = await Task.WhenAny(serverTask, clientTask).WaitAsync(TestConfiguration.PassingTestTimeout);
                await task;
            }
            catch (Exception e) when (e is AuthenticationException || e is Win32Exception)
            {
                failure = e;
                // avoid client waiting for server's response
                if (task == serverTask)
                {
                    server.Close();
                }
                else
                {
                    client.Close();
                }
            }

            try
            {
                // Now wait for the other task to finish.
                task = (task == serverTask ? clientTask : serverTask);
                await task.WaitAsync(TestConfiguration.PassingTestTimeout);

                // Fail if server has failed but client has succeeded
                Assert.Null(failure);
            }
            catch (Exception e) when (e is AuthenticationException || e is Win32Exception || e is IOException)
            {
                // Fail if server has succeeded but client has failed
                Assert.NotNull(failure);

                if (e.GetType() != typeof(IOException))
                {
                    failure = new AggregateException(new Exception[] { failure, e });
                }
            }

            return failure;
        }
    }
}
