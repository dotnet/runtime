// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Buffers;
using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Net.Security;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Authentication.ExtendedProtection;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

// NTLM uses all sorts of broken cryptographic primitives (HMAC-MD5, MD4, RC4)
#pragma warning disable CA5351

namespace System.Net
{
    internal abstract partial class NegotiateAuthenticationPal
    {
        internal sealed class ManagedNtlmNegotiateAuthenticationPal : NegotiateAuthenticationPal
        {
            // Input parameters
            private readonly NetworkCredential _credential;
            private readonly string? _spn;
            private readonly ChannelBinding? _channelBinding;
            private readonly ProtectionLevel _protectionLevel;
            private readonly TokenImpersonationLevel _impersonationLevel;

            // State parameters
            private byte[]? _negotiateMessage;
            private byte[]? _clientSigningKey;
            private byte[]? _serverSigningKey;
            private byte[]? _clientSealingKey;
            private byte[]? _serverSealingKey;
            private RC4? _clientSeal;
            private RC4? _serverSeal;
            private uint _clientSequenceNumber;
            private uint _serverSequenceNumber;
            private bool _isAuthenticated;

            // value should match the Windows sspicli NTE_FAIL value
            // defined in winerror.h
            private const int NTE_FAIL = unchecked((int)0x80090020);

            private static ReadOnlySpan<byte> NtlmHeader => "NTLMSSP\0"u8;

            private static ReadOnlySpan<byte> ClientSigningKeyMagic => "session key to client-to-server signing key magic constant\0"u8;
            private static ReadOnlySpan<byte> ServerSigningKeyMagic => "session key to server-to-client signing key magic constant\0"u8;
            private static ReadOnlySpan<byte> ClientSealingKeyMagic => "session key to client-to-server sealing key magic constant\0"u8;
            private static ReadOnlySpan<byte> ServerSealingKeyMagic => "session key to server-to-client sealing key magic constant\0"u8;

            private static readonly byte[] s_workstation = Encoding.Unicode.GetBytes(Environment.MachineName);

            private const Flags s_requiredFlags =
                Flags.NegotiateNtlm2 | Flags.NegotiateNtlm | Flags.NegotiateUnicode | Flags.TargetName |
                Flags.NegotiateVersion | Flags.NegotiateKeyExchange | Flags.Negotiate128 |
                Flags.NegotiateTargetInfo | Flags.NegotiateAlwaysSign | Flags.NegotiateSign;

            private static readonly Version s_version = new Version { VersionMajor = 6, VersionMinor = 1, ProductBuild = 7600, CurrentRevision = 15 };

            private const int ChallengeResponseLength = 24;

            private const int HeaderLength = 8;

            private const int ChallengeLength = 8;

            private const int DigestLength = 16;

            private const int SessionKeyLength = 16;
            private const int SignatureLength = 16;

            private enum MessageType : byte
            {
                Negotiate = 1,
                Challenge = 2,
                Authenticate = 3,
            }

            // 2.2.2.5 NEGOTIATE
            [Flags]
            private enum Flags : uint
            {
                NegotiateUnicode = 0x00000001,
                NegotiateOEM = 0x00000002,
                TargetName = 0x00000004,
                NegotiateSign = 0x00000010,
                NegotiateSeal = 0x00000020,
                NegotiateDatagram = 0x00000040,
                NegotiateLMKey = 0x00000080,
                NegotiateNtlm = 0x00000200,
                NegotiateAnonymous = 0x00000800,
                NegotiateDomainSupplied = 0x00001000,
                NegotiateWorkstationSupplied = 0x00002000,
                NegotiateAlwaysSign = 0x00008000,
                TargetTypeDomain = 0x00010000,
                TargetTypeServer = 0x00020000,
                NegotiateNtlm2 = 0x00080000,
                RequestIdenityToken = 0x00100000,
                RequestNonNtSessionKey = 0x00400000,
                NegotiateTargetInfo = 0x00800000,
                NegotiateVersion = 0x02000000,
                Negotiate128 = 0x20000000,
                NegotiateKeyExchange = 0x40000000,
                Negotiate56 = 0x80000000,
            }

            private enum AvId
            {
                EOL,
                NbComputerName,
                NbDomainName,
                DnsComputerName,
                DnsDomainName,
                DnsTreeName,
                Flags,
                Timestamp,
                SingleHost,
                TargetName,
                ChannelBindings,
            }

            [StructLayout(LayoutKind.Sequential)]
            private struct MessageField
            {
                private ushort _length;
                private ushort _maximumLength;
                private int _payloadOffset;
                public ushort Length
                {
                    readonly get => BitConverter.IsLittleEndian ? _length : BinaryPrimitives.ReverseEndianness(_length);
                    set => _length = BitConverter.IsLittleEndian ? value : BinaryPrimitives.ReverseEndianness(value);
                }
                public ushort MaximumLength
                {
                    readonly get => BitConverter.IsLittleEndian ? _maximumLength : BinaryPrimitives.ReverseEndianness(_maximumLength);
                    set => _maximumLength = BitConverter.IsLittleEndian ? value : BinaryPrimitives.ReverseEndianness(value);
                }
                public int PayloadOffset
                {
                    readonly get => BitConverter.IsLittleEndian ? _payloadOffset : BinaryPrimitives.ReverseEndianness(_payloadOffset);
                    set => _payloadOffset = BitConverter.IsLittleEndian ? value : BinaryPrimitives.ReverseEndianness(value);
                }
            }

            [StructLayout(LayoutKind.Sequential)]
            private struct MessageHeader
            {
                public HeaderBuffer Header;
                public MessageType MessageType;
                private byte _unused1;
                private byte _unused2;
                private byte _unused3;

                [InlineArray(HeaderLength)]
                public struct HeaderBuffer
                {
                    private byte _element0;
                }
            }

            [StructLayout(LayoutKind.Sequential)]
            private struct Version
            {
                public byte VersionMajor;
                public byte VersionMinor;
                private ushort _productBuild;
                private byte _unused4;
                private byte _unused5;
                private byte _unused6;
                public byte CurrentRevision;
                public ushort ProductBuild
                {
                    readonly get => BitConverter.IsLittleEndian ? _productBuild : BinaryPrimitives.ReverseEndianness(_productBuild);
                    set => _productBuild = BitConverter.IsLittleEndian ? value : BinaryPrimitives.ReverseEndianness(value);
                }
            }

            // Type 1 message
            [StructLayout(LayoutKind.Sequential)]
            private struct NegotiateMessage
            {
                public MessageHeader Header;
                private Flags _flags;
                public MessageField DomainName;
                public MessageField WorkStation;
                public Version Version;
                public Flags Flags
                {
                    readonly get => BitConverter.IsLittleEndian ? _flags : (Flags)BinaryPrimitives.ReverseEndianness((uint)_flags);
                    set => _flags = BitConverter.IsLittleEndian ? value : (Flags)BinaryPrimitives.ReverseEndianness((uint)value);
                }
            }

            // TYPE 2 message
            [StructLayout(LayoutKind.Sequential)]
            private struct ChallengeMessage
            {
                public MessageHeader Header;
                public MessageField TargetName;
                private Flags _flags;
                public ChallengeBuffer ServerChallenge;

                [InlineArray(ChallengeLength)]
                public struct ChallengeBuffer
                {
                    private byte _element0;
                }
                private ulong _unused;
                public MessageField TargetInfo;
                public Version Version;

                public Flags Flags
                {
                    readonly get => BitConverter.IsLittleEndian ? _flags : (Flags)BinaryPrimitives.ReverseEndianness((uint)_flags);
                    set => _flags = BitConverter.IsLittleEndian ? value : (Flags)BinaryPrimitives.ReverseEndianness((uint)value);
                }
            }

            // TYPE 3 message
            [StructLayout(LayoutKind.Sequential)]
            private struct AuthenticateMessage
            {
                public MessageHeader Header;
                public MessageField LmChallengeResponse;
                public MessageField NtChallengeResponse;
                public MessageField DomainName;
                public MessageField UserName;
                public MessageField Workstation;
                public MessageField EncryptedRandomSessionKey;
                private Flags _flags;
                public Version Version;
                public MicBuffer Mic;

                [InlineArray(DigestLength)]
                public struct MicBuffer
                {
                    private byte _element0;
                }

                public Flags Flags
                {
                    readonly get => BitConverter.IsLittleEndian ? _flags : (Flags)BinaryPrimitives.ReverseEndianness((uint)_flags);
                    set => _flags = BitConverter.IsLittleEndian ? value : (Flags)BinaryPrimitives.ReverseEndianness((uint)value);
                }
            }

            // Set temp to ConcatenationOf(Responserversion, HiResponserversion, Z(6), Time, ClientChallenge, Z(4), ServerName, Z(4))
            [StructLayout(LayoutKind.Sequential)]
            private struct NtChallengeResponse
            {
                public DigestBuffer Hmac;
                public byte Responserversion;
                public byte HiResponserversion;
                private byte _reserved1;
                private byte _reserved2;
                private int _reserved3;
                private long _time;
                public ChallengeMessage.ChallengeBuffer ClientChallenge;
                private int _reserved4;
                public InlineArray4<byte> ServerInfo; // Has to be non-zero size, so set it to the Z(4) padding
                public long Time
                {
                    readonly get => BitConverter.IsLittleEndian ? _time : BinaryPrimitives.ReverseEndianness(_time);
                    set => _time = BitConverter.IsLittleEndian ? value : BinaryPrimitives.ReverseEndianness(value);
                }

                [InlineArray(DigestLength)]
                public struct DigestBuffer
                {
                    private byte _element0;
                }
            }

            public override bool IsAuthenticated => _isAuthenticated;
            public override bool IsSigned => _protectionLevel != ProtectionLevel.None;
            public override bool IsEncrypted => _protectionLevel == ProtectionLevel.EncryptAndSign;
            public override bool IsMutuallyAuthenticated => false;
            public override string Package => NegotiationInfoClass.NTLM;
            public override string? TargetName => _spn;
            public override IIdentity RemoteIdentity => throw new InvalidOperationException();
            public override TokenImpersonationLevel ImpersonationLevel => _impersonationLevel;

            private ManagedNtlmNegotiateAuthenticationPal(NegotiateAuthenticationClientOptions clientOptions)
            {
                _credential = clientOptions.Credential;
                _spn = clientOptions.TargetName;
                _channelBinding = clientOptions.Binding;
                _protectionLevel = clientOptions.RequiredProtectionLevel;
                _impersonationLevel = clientOptions.AllowedImpersonationLevel == TokenImpersonationLevel.Identification ?
                    TokenImpersonationLevel.Identification :
                    TokenImpersonationLevel.Impersonation;

                if (NetEventSource.Log.IsEnabled()) NetEventSource.Info(this, $"package={clientOptions.Package}, spn={_spn}, requiredProtectionLevel={_protectionLevel}");
            }

            public static new NegotiateAuthenticationPal Create(NegotiateAuthenticationClientOptions clientOptions)
            {
                Debug.Assert(clientOptions.Package == NegotiationInfoClass.NTLM);

                if (clientOptions.Credential == CredentialCache.DefaultNetworkCredentials ||
                    string.IsNullOrWhiteSpace(clientOptions.Credential.UserName) ||
                    string.IsNullOrWhiteSpace(clientOptions.Credential.Password))
                {
                    // NTLM authentication is not possible with default credentials which are no-op
                    if (NetEventSource.Log.IsEnabled()) NetEventSource.Info(null, SR.net_ntlm_not_possible_default_cred);
                    return new UnsupportedNegotiateAuthenticationPal(clientOptions, NegotiateAuthenticationStatusCode.UnknownCredentials);
                }

                return new ManagedNtlmNegotiateAuthenticationPal(clientOptions);
            }

            public override void Dispose()
            {
                // Dispose of the state
                _negotiateMessage = null;
                _clientSigningKey = null;
                _serverSigningKey = null;
                _clientSealingKey = null;
                _serverSealingKey = null;
                _clientSeal?.Dispose();
                _serverSeal?.Dispose();
                _clientSeal = null;
                _serverSeal = null;
                _clientSequenceNumber = 0;
                _serverSequenceNumber = 0;
                _isAuthenticated = false;
            }

            public override byte[]? GetOutgoingBlob(ReadOnlySpan<byte> incomingBlob, out NegotiateAuthenticationStatusCode statusCode)
            {
                if (_isAuthenticated)
                {
                    statusCode = NegotiateAuthenticationStatusCode.OutOfSequence;
                    return null;
                }

                byte[]? outgoingBlob;

                // TODO: Logging, validation
                if (_negotiateMessage == null)
                {
                    Debug.Assert(incomingBlob.IsEmpty);

                    Flags requiredFlags = s_requiredFlags;
                    if (_protectionLevel == ProtectionLevel.EncryptAndSign)
                    {
                        requiredFlags |= Flags.NegotiateSeal;
                    }
                    if (_impersonationLevel == TokenImpersonationLevel.Identification)
                    {
                        requiredFlags |= Flags.RequestIdenityToken;
                    }

                    _negotiateMessage = new byte[sizeof(NegotiateMessage)];
                    CreateNtlmNegotiateMessage(_negotiateMessage, requiredFlags);

                    outgoingBlob = _negotiateMessage;
                    statusCode = NegotiateAuthenticationStatusCode.ContinueNeeded;
                }
                else
                {
                    Debug.Assert(!incomingBlob.IsEmpty);
                    outgoingBlob = ProcessChallenge(incomingBlob, out statusCode);
                    _isAuthenticated = statusCode == NegotiateAuthenticationStatusCode.Completed;
                }

                return outgoingBlob;
            }

            private static void CreateNtlmNegotiateMessage(Span<byte> asBytes, Flags requiredFlags)
            {
                Debug.Assert(HeaderLength == NtlmHeader.Length);
                Debug.Assert(asBytes.Length == sizeof(NegotiateMessage));

                // SAFETY: To be audited
                unsafe
                {
                    ref NegotiateMessage message = ref MemoryMarshal.AsRef<NegotiateMessage>(asBytes);

                    asBytes.Clear();
                    NtlmHeader.CopyTo(asBytes);
                    message.Header.MessageType = MessageType.Negotiate;
                    message.Flags = requiredFlags;
                    message.Version = s_version;
                }
            }

            private static ReadOnlySpan<byte> GetField(MessageField field, ReadOnlySpan<byte> payload)
            {
                int offset = field.PayloadOffset;
                int length = field.Length;

                if (length == 0 || offset < 0 || offset > payload.Length - length)
                {
                    return ReadOnlySpan<byte>.Empty;
                }

                return payload.Slice(offset, length);
            }

            private static void SetField(ref MessageField field, int length, int offset)
            {
                if (length is < 0 or > short.MaxValue)
                {
                    throw new Win32Exception(NTE_FAIL);
                }

                field.Length = (ushort)length;
                field.MaximumLength = (ushort)length;
                field.PayloadOffset = offset;
            }

            private static void AddToPayload(ref MessageField field, ReadOnlySpan<byte> data, Span<byte> payload, ref int offset)
            {
                SetField(ref field, data.Length, offset);
                data.CopyTo(payload.Slice(offset));
                offset += data.Length;
            }

            private static void AddToPayload(ref MessageField field, ReadOnlySpan<char> data, Span<byte> payload, ref int offset)
            {
                int dataLength = Encoding.Unicode.GetBytes(data, payload.Slice(offset));
                SetField(ref field, dataLength, offset);
                offset += dataLength;
            }

            // Section 3.3.2
            // Define NTOWFv2(Passwd, User, UserDom) as HMAC_MD5(MD4(UNICODE(Passwd)), UNICODE(ConcatenationOf(Uppercase(User),
            // UserDom ) ) )
            // EndDefine
            private static void makeNtlm2Hash(string domain, string userName, ReadOnlySpan<char> password, Span<byte> hash)
            {
                // Maximum password length for Windows authentication is 128 characters, we enforce
                // the limit early to prevent allocating large buffers on stack.
                if (password.Length > 128)
                {
                    throw new Win32Exception(NTE_FAIL);
                }

                Span<byte> pwHash = stackalloc byte[DigestLength];
                Span<byte> pwBytes = stackalloc byte[Encoding.Unicode.GetByteCount(password)];

                try
                {
                    Encoding.Unicode.GetBytes(password, pwBytes);
                    MD4.HashData(pwBytes, pwHash);
                    // strangely, user is upper case, domain is not.
                    byte[] blob = Encoding.Unicode.GetBytes(string.Concat(userName.ToUpperInvariant(), domain));
                    int written = HMACMD5.HashData(pwHash, blob, hash);
                    Debug.Assert(written == HMACMD5.HashSizeInBytes);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(pwBytes);
                    CryptographicOperations.ZeroMemory(pwHash);
                }
            }

            // Section 3.3.2
            //
            // Set temp to ConcatenationOf(Responserversion, HiResponserversion, Z(6), Time, ClientChallenge, Z(4), ServerName, Z(4))
            // Set NTProofStr to HMAC_MD5(ResponseKeyNT, ConcatenationOf(CHALLENGE_MESSAGE.ServerChallenge, temp))
            // Set NtChallengeResponse to ConcatenationOf(NTProofStr, temp)
            private static void makeNtlm2ChallengeResponse(DateTime time, ReadOnlySpan<byte> ntlm2hash, ReadOnlySpan<byte> serverChallenge, Span<byte> clientChallenge, ReadOnlySpan<byte> serverInfo, ref MessageField field, Span<byte> payload, ref int payloadOffset)
            {
                Debug.Assert(serverChallenge.Length == ChallengeLength);
                Debug.Assert(clientChallenge.Length == ChallengeLength);
                Debug.Assert(ntlm2hash.Length == DigestLength);

                Span<byte> blob = payload.Slice(payloadOffset, sizeof(NtChallengeResponse) + serverInfo.Length);
                // SAFETY: To be audited
                unsafe
                {
                    ref NtChallengeResponse temp = ref MemoryMarshal.AsRef<NtChallengeResponse>(blob.Slice(0, sizeof(NtChallengeResponse)));

                    temp.HiResponserversion = 1;
                    temp.Responserversion = 1;
                    temp.Time = time.ToFileTimeUtc();

                    clientChallenge.CopyTo((Span<byte>)temp.ClientChallenge);
                    serverInfo.CopyTo(MemoryMarshal.CreateSpan(ref temp.ServerInfo[0], serverInfo.Length));
                }

                // Calculate NTProofStr
                // we created temp part in place where it needs to be.
                // now we need to prepend it with calculated hmac.
                using (var hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.MD5, ntlm2hash))
                {
                    hmac.AppendData(serverChallenge);
                    hmac.AppendData(blob.Slice(DigestLength));
                    hmac.GetHashAndReset(blob);
                }

                SetField(ref field, blob.Length, payloadOffset);

                payloadOffset += blob.Length;
            }

            private void WriteChannelBindingHash(Span<byte> hashBuffer)
            {
                if (_channelBinding != null)
                {
                    int appDataOffset = sizeof(SecChannelBindings);
                    IntPtr cbtData = (nint)_channelBinding.DangerousGetHandle() + appDataOffset;
                    int cbtDataSize = _channelBinding.Size - appDataOffset;

                    // Channel bindings are calculated according to RFC 4121, section 4.1.1.2,
                    // so we need to include zeroed initiator fields and length prefix for the
                    // application data.
                    Span<byte> prefix = stackalloc byte[sizeof(uint) * 5];
                    prefix.Clear();
                    BinaryPrimitives.WriteInt32LittleEndian(prefix.Slice(sizeof(uint) * 4), cbtDataSize);
                    using (var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5))
                    {
                        md5.AppendData(prefix);
                        // SAFETY: To be audited
                        unsafe
                        {
                            md5.AppendData(new Span<byte>((void*)cbtData, cbtDataSize));
                        }
                        int written = md5.GetHashAndReset(hashBuffer);
                        Debug.Assert(written == MD5.HashSizeInBytes);
                    }
                }
                else
                {
                    hashBuffer.Clear();
                }
            }

            private byte[]? ProcessTargetInfo(ReadOnlySpan<byte> targetInfo, out DateTime time, out bool hasNbNames)
            {
                int spnSize = _spn != null ? Encoding.Unicode.GetByteCount(_spn) : 0;

                if (spnSize > short.MaxValue)
                {
                    throw new Win32Exception(NTE_FAIL);
                }

                bool hasNbComputerName = false, hasNbDomainName = false;
                byte[] targetInfoBuffer = new byte[targetInfo.Length + 20 /* channel binding */ + 4 + spnSize /* SPN */ + 8 /* flags */ + 4 /* EOL */];
                int targetInfoOffset = 0;

                time = DateTime.UtcNow;
                hasNbNames = false;

                if (targetInfo.Length > 0)
                {
                    ReadOnlySpan<byte> info = targetInfo;
                    while (info.Length >= 4)
                    {
                        AvId ID = (AvId)info[0];
                        byte l1 = info[2];
                        byte l2 = info[3];
                        int length = (l2 << 8) + l1;

                        if (ID == AvId.EOL)
                        {
                            break;
                        }

                        // Make sure the AV pair fits in the remaining target info bytes.
                        if (length > info.Length - 4)
                        {
                            return null;
                        }

                        if (ID == AvId.Timestamp)
                        {
                            if (length < 8)
                            {
                                return null;
                            }

                            time = DateTime.FromFileTimeUtc(BinaryPrimitives.ReadInt64LittleEndian(info.Slice(4, 8)));
                        }
                        else if (ID == AvId.TargetName || ID == AvId.ChannelBindings)
                        {
                            // Skip these, we insert them ourselves
                            info = info.Slice(length + 4);
                            continue;
                        }
                        else if (ID == AvId.NbComputerName)
                        {
                            hasNbComputerName = true;
                        }
                        else if (ID == AvId.NbDomainName)
                        {
                            hasNbDomainName = true;
                        }

                        // Copy attribute-value pair into destination target info
                        info.Slice(0, length + 4).CopyTo(targetInfoBuffer.AsSpan(targetInfoOffset, length + 4));
                        targetInfoOffset += length + 4;

                        info = info.Slice(length + 4);
                    }
                }

                hasNbNames = hasNbComputerName && hasNbDomainName;

                // Add new entries into destination target info

                // Target name (eg. HTTP/example.org)
                targetInfoBuffer[targetInfoOffset] = (byte)AvId.TargetName;
                BinaryPrimitives.WriteUInt16LittleEndian(targetInfoBuffer.AsSpan(2 + targetInfoOffset), (ushort)spnSize);
                if (_spn != null)
                {
                    int bytesWritten = Encoding.Unicode.GetBytes(_spn, targetInfoBuffer.AsSpan(4 + targetInfoOffset));
                    Debug.Assert(bytesWritten == spnSize);
                }
                targetInfoOffset += spnSize + 4;

                // Channel binding
                targetInfoBuffer[targetInfoOffset] = (byte)AvId.ChannelBindings;
                targetInfoBuffer[targetInfoOffset + 2] = 16;
                WriteChannelBindingHash(targetInfoBuffer.AsSpan(targetInfoOffset + 4, 16));
                targetInfoOffset += 16 + 4;

                // Flags
                targetInfoBuffer[targetInfoOffset] = (byte)AvId.Flags;
                targetInfoBuffer[targetInfoOffset + 2] = 4; // Length of flags
                targetInfoBuffer[targetInfoOffset + 4] = 2; // MIC flag
                targetInfoOffset += 8;

                // EOL
                targetInfoOffset += 4;

                if (targetInfoOffset == targetInfoBuffer.Length)
                {
                    return targetInfoBuffer;
                }

                return targetInfoBuffer.AsSpan(0, targetInfoOffset).ToArray();
            }

            // Section 3.4.5.2 SIGNKEY, 3.4.5.3 SEALKEY
            private static byte[] DeriveKey(ReadOnlySpan<byte> exportedSessionKey, ReadOnlySpan<byte> magic)
            {
                using (var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5))
                {
                    md5.AppendData(exportedSessionKey);
                    md5.AppendData(magic);
                    return md5.GetHashAndReset();
                }
            }

            // This gets decoded byte blob and returns response in binary form.
            private byte[]? ProcessChallenge(ReadOnlySpan<byte> blob, out NegotiateAuthenticationStatusCode statusCode)
            {
                // The challenge must be at least large enough to hold the fixed-size header.
                if (blob.Length < sizeof(ChallengeMessage))
                {
                    statusCode = NegotiateAuthenticationStatusCode.InvalidToken;
                    return null;
                }


                Flags flags;
                DateTime time;
                bool hasNbNames;
                byte[]? targetInfoBuffer;
                // SAFETY: To be audited
                unsafe
                {
                    ref readonly ChallengeMessage challengeMessage = ref MemoryMarshal.AsRef<ChallengeMessage>(blob.Slice(0, sizeof(ChallengeMessage)));

                    // Verify message type and signature
                    if (challengeMessage.Header.MessageType != MessageType.Challenge ||
                        !NtlmHeader.SequenceEqual(blob.Slice(0, NtlmHeader.Length)))
                    {
                        statusCode = NegotiateAuthenticationStatusCode.InvalidToken;
                        return null;
                    }
                    flags = challengeMessage.Flags;
                    ReadOnlySpan<byte> targetName = GetField(challengeMessage.TargetName, blob);

                    // Only NTLMv2 with MIC is supported
                    //
                    // NegotiateSign and NegotiateKeyExchange are necessary to calculate the key
                    // that is used for MIC.
                    if ((flags & s_requiredFlags) != s_requiredFlags)
                    {
                        statusCode = NegotiateAuthenticationStatusCode.InvalidToken;
                        return null;
                    }

                    // We already negotiate signing, so we only need to check sealing/encryption.
                    if ((flags & Flags.NegotiateSeal) == 0 && _protectionLevel == ProtectionLevel.EncryptAndSign)
                    {
                        statusCode = NegotiateAuthenticationStatusCode.QopNotSupported;
                        return null;
                    }

                    ReadOnlySpan<byte> targetInfo = GetField(challengeMessage.TargetInfo, blob);
                    targetInfoBuffer = ProcessTargetInfo(targetInfo, out time, out hasNbNames);
                }
                if (targetInfoBuffer is null)
                {
                    statusCode = NegotiateAuthenticationStatusCode.InvalidToken;
                    return null;
                }

                // If NTLM v2 authentication is used and the CHALLENGE_MESSAGE does not contain both
                // MsvAvNbComputerName and MsvAvNbDomainName AVPairs and either Integrity is TRUE or
                // Confidentiality is TRUE, then return STATUS_LOGON_FAILURE ([MS-ERREF] section 2.3.1).
                if (!hasNbNames && (flags & (Flags.NegotiateSign | Flags.NegotiateSeal)) != 0)
                {
                    statusCode = NegotiateAuthenticationStatusCode.InvalidToken;
                    return null;
                }

                int responseLength =
                    sizeof(AuthenticateMessage) +
                    ChallengeResponseLength +
                    sizeof(NtChallengeResponse) +
                    targetInfoBuffer.Length +
                    Encoding.Unicode.GetByteCount(_credential.UserName) +
                    Encoding.Unicode.GetByteCount(_credential.Domain) +
                    s_workstation.Length +
                    SessionKeyLength;

                byte[] responseBytes = new byte[responseLength];
                Span<byte> responseAsSpan = new Span<byte>(responseBytes);
                int payloadOffset;

                // Generate random session key that will be used for signing the messages
                scoped Span<byte> exportedSessionKey;
                // SAFETY: To be audited
                unsafe
                {
                    ref AuthenticateMessage response = ref MemoryMarshal.AsRef<AuthenticateMessage>(responseAsSpan.Slice(0, sizeof(AuthenticateMessage)));

                    // variable fields
                    Span<byte> payload = responseAsSpan;
                    payloadOffset = sizeof(AuthenticateMessage);

                    responseAsSpan.Clear();
                    NtlmHeader.CopyTo(responseAsSpan);

                    response.Header.MessageType = MessageType.Authenticate;
                    response.Flags = s_requiredFlags | (flags & Flags.NegotiateSeal);
                    response.Version = s_version;

                    // Calculate hash for hmac - same for lm2 and ntlm2
                    Span<byte> ntlm2hash = stackalloc byte[DigestLength];
                    makeNtlm2Hash(_credential.Domain, _credential.UserName, _credential.Password, ntlm2hash);

                    // Get random bytes for client challenge
                    Span<byte> clientChallenge = stackalloc byte[ChallengeLength];
                    RandomNumberGenerator.Fill(clientChallenge);

                    // Create empty LM2 response.
                    SetField(ref response.LmChallengeResponse, ChallengeResponseLength, payloadOffset);
                    payload.Slice(payloadOffset, ChallengeResponseLength).Clear();
                    payloadOffset += ChallengeResponseLength;

                    // Create NTLM2 response
                    ReadOnlySpan<byte> serverChallenge = blob.Slice(24, 8);
                    makeNtlm2ChallengeResponse(time, ntlm2hash, serverChallenge, clientChallenge, targetInfoBuffer, ref response.NtChallengeResponse, payload, ref payloadOffset);
                    Debug.Assert(payloadOffset == sizeof(AuthenticateMessage) + ChallengeResponseLength + sizeof(NtChallengeResponse) + targetInfoBuffer.Length);

                    AddToPayload(ref response.UserName, _credential.UserName, payload, ref payloadOffset);
                    AddToPayload(ref response.DomainName, _credential.Domain, payload, ref payloadOffset);
                    AddToPayload(ref response.Workstation, s_workstation, payload, ref payloadOffset);
                    exportedSessionKey = stackalloc byte[16];
                    RandomNumberGenerator.Fill(exportedSessionKey);

                    // Both flags are necessary to exchange keys needed for MIC (!)
                    Debug.Assert(flags.HasFlag(Flags.NegotiateSign) && flags.HasFlag(Flags.NegotiateKeyExchange));

                    // Derive session base key
                    Span<byte> sessionBaseKey = stackalloc byte[HMACMD5.HashSizeInBytes];
                    int sessionKeyWritten = HMACMD5.HashData(ntlm2hash, responseAsSpan.Slice(response.NtChallengeResponse.PayloadOffset, 16), sessionBaseKey);
                    Debug.Assert(sessionKeyWritten == HMACMD5.HashSizeInBytes);

                    // Encrypt exportedSessionKey with sessionBaseKey
                    using (RC4 rc4 = new RC4(sessionBaseKey))
                    {
                        Span<byte> encryptedRandomSessionKey = payload.Slice(payloadOffset, 16);
                        rc4.Transform(exportedSessionKey, encryptedRandomSessionKey);
                        SetField(ref response.EncryptedRandomSessionKey, 16, payloadOffset);
                        payloadOffset += 16;
                    }

                    // Calculate MIC
                    Debug.Assert(_negotiateMessage != null);
                    using (var hmacMic = IncrementalHash.CreateHMAC(HashAlgorithmName.MD5, exportedSessionKey))
                    {
                        hmacMic.AppendData(_negotiateMessage);
                        hmacMic.AppendData(blob);
                        hmacMic.AppendData(responseBytes.AsSpan(0, payloadOffset));
                        hmacMic.GetHashAndReset((Span<byte>)response.Mic);
                    }
                }

                // Derive signing keys
                _clientSigningKey = DeriveKey(exportedSessionKey, ClientSigningKeyMagic);
                _serverSigningKey = DeriveKey(exportedSessionKey, ServerSigningKeyMagic);
                _clientSealingKey = DeriveKey(exportedSessionKey, ClientSealingKeyMagic);
                _serverSealingKey = DeriveKey(exportedSessionKey, ServerSealingKeyMagic);
                ResetKeys();
                _clientSequenceNumber = 0;
                _serverSequenceNumber = 0;
                CryptographicOperations.ZeroMemory(exportedSessionKey);

                Debug.Assert(payloadOffset == responseBytes.Length);

                statusCode = NegotiateAuthenticationStatusCode.Completed;
                return responseBytes;
            }

            internal void ResetKeys()
            {
                // Release buffers to pool
                _clientSeal?.Dispose();
                _serverSeal?.Dispose();

                _clientSeal = new RC4(_clientSealingKey);
                _serverSeal = new RC4(_serverSealingKey);
            }

            private void CalculateSignature(
                ReadOnlySpan<byte> message,
                uint sequenceNumber,
                ReadOnlySpan<byte> signingKey,
                RC4 seal,
                Span<byte> signature)
            {
                BinaryPrimitives.WriteInt32LittleEndian(signature, 1);
                BinaryPrimitives.WriteUInt32LittleEndian(signature.Slice(12), sequenceNumber);
                using (var hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.MD5, signingKey))
                {
                    hmac.AppendData(signature.Slice(12, 4));
                    hmac.AppendData(message);
                    Span<byte> hmacResult = stackalloc byte[hmac.HashLengthInBytes];
                    hmac.GetHashAndReset(hmacResult);
                    seal.Transform(hmacResult.Slice(0, 8), signature.Slice(4, 8));
                }
            }

            public override bool VerifyMIC(ReadOnlySpan<byte> message, ReadOnlySpan<byte> signature)
            {
                // Check length and version
                if (signature.Length != SignatureLength ||
                    BinaryPrimitives.ReadInt32LittleEndian(signature) != 1 ||
                    _serverSeal == null ||
                    _serverSigningKey == null)
                {
                    return false;
                }

                Span<byte> expectedSignature = stackalloc byte[SignatureLength];
                CalculateSignature(message, _serverSequenceNumber, _serverSigningKey, _serverSeal, expectedSignature);

                _serverSequenceNumber++;

                return signature.SequenceEqual(expectedSignature);
            }

            public override void GetMIC(ReadOnlySpan<byte> message, IBufferWriter<byte> signature)
            {
                Debug.Assert(_clientSeal is not null);
                Debug.Assert(_clientSigningKey is not null);

                Span<byte> signatureBuffer = signature.GetSpan(SignatureLength);
                CalculateSignature(message, _clientSequenceNumber, _clientSigningKey, _clientSeal, signatureBuffer);
                _clientSequenceNumber++;
                signature.Advance(SignatureLength);
            }

            public override NegotiateAuthenticationStatusCode Wrap(ReadOnlySpan<byte> input, IBufferWriter<byte> outputWriter, bool _/*requestEncryption*/, out bool isEncrypted)
            {
                if (_clientSeal == null)
                {
                    throw new InvalidOperationException(SR.net_auth_noauth);
                }

                Span<byte> output = outputWriter.GetSpan(input.Length + SignatureLength);
                _clientSeal.Transform(input, output.Slice(SignatureLength, input.Length));
                CalculateSignature(input, _clientSequenceNumber, _clientSigningKey, _clientSeal, output.Slice(0, SignatureLength));
                _clientSequenceNumber++;

                isEncrypted = true;
                outputWriter.Advance(input.Length + SignatureLength);

                return NegotiateAuthenticationStatusCode.Completed;
            }

            public override NegotiateAuthenticationStatusCode Unwrap(ReadOnlySpan<byte> input, IBufferWriter<byte> outputWriter, out bool wasEncrypted)
            {
                wasEncrypted = true;

                if (_serverSeal == null)
                {
                    throw new InvalidOperationException(SR.net_auth_noauth);
                }

                if (input.Length < SignatureLength)
                {
                    return NegotiateAuthenticationStatusCode.InvalidToken;
                }

                Span<byte> output = outputWriter.GetSpan(input.Length - SignatureLength);
                _serverSeal.Transform(input.Slice(SignatureLength), output.Slice(0, input.Length - SignatureLength));
                if (!VerifyMIC(output.Slice(0, input.Length - SignatureLength), input.Slice(0, SignatureLength)))
                {
                    CryptographicOperations.ZeroMemory(output);
                    return NegotiateAuthenticationStatusCode.MessageAltered;
                }

                outputWriter.Advance(input.Length - SignatureLength);

                return NegotiateAuthenticationStatusCode.Completed;
            }

            public override NegotiateAuthenticationStatusCode UnwrapInPlace(Span<byte> input, out int unwrappedOffset, out int unwrappedLength, out bool wasEncrypted)
            {
                wasEncrypted = true;
                unwrappedOffset = SignatureLength;
                unwrappedLength = input.Length - SignatureLength;

                if (_serverSeal == null)
                {
                    throw new InvalidOperationException(SR.net_auth_noauth);
                }

                if (input.Length < SignatureLength)
                {
                    return NegotiateAuthenticationStatusCode.InvalidToken;
                }

                _serverSeal.Transform(input.Slice(SignatureLength), input.Slice(SignatureLength));
                if (!VerifyMIC(input.Slice(SignatureLength), input.Slice(0, SignatureLength)))
                {
                    CryptographicOperations.ZeroMemory(input.Slice(SignatureLength));
                    return NegotiateAuthenticationStatusCode.MessageAltered;
                }

                return NegotiateAuthenticationStatusCode.Completed;
            }
        }
    }
}
