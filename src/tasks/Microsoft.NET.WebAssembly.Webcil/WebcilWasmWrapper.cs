// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable enable

using System;
using System.IO;
using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Microsoft.NET.WebAssembly.Webcil;

//
// Emits a simple WebAssembly wrapper module around a given webcil payload.
//
// The entire wasm module is going to be unchanging, except for the data section which has 2
// segments.  segment 0 is passive, 4 bytes, and contains the length of the webcil payload.  segment 1 is of a
// variable size and contains the webcil payload.
//
// Two wrapper versions are produced. The unchanging parts of each are stored as a "prefix" and "suffix"
// containing the bytes of the WAT module below, split into the parts that come before and after the data
// section.
//
// Version 0 (Mono) keeps the payload in a passive segment that the host copies with getWebcilPayload:
//
// (module
//  (data "\0f\00\00\00") ;; data segment 0: payload size as a 4 byte LE uint32
//  (data "webcil Payload\cc")  ;; data segment 1: webcil payload
//  (memory (import "webcil" "memory") 1)
//  (global (export "webcilVersion") i32 (i32.const 0))
//  (func (export "getWebcilSize") (param $destPtr i32) (result)
//    local.get $destPtr
//    i32.const 0
//    i32.const 4
//    memory.init 0)
//  (func (export "getWebcilPayload") (param $d i32) (param $n i32) (result)
//    local.get $d
//    i32.const 0
//    local.get $n
//    memory.init 1))
//
// Version 2 (CoreCLR) is self-installing: the payload is an active segment that the engine copies to the
// host-supplied __memory_base at instantiation, so the host calls nothing after instantiating it:
//
// (module
//  (import "webcil" "memory" (memory 1))
//  (import "webcil" "__memory_base" (global $memoryBase i32))
//  (global (export "webcilVersion") i32 (i32.const 2))
//  (func (export "getWebcilSize") (param $destPtr i32)
//    local.get $destPtr
//    i32.const 0
//    i32.const 4
//    memory.init 0)
//  (data "\0f\00\00\00")                      ;; data segment 0: payload size as a 4 byte LE uint32
//  (data (global.get $memoryBase) "webcil Payload\cc")) ;; data segment 1: webcil payload
//
// For memory64 (wasm64) hosts, version 2 imports an i64 memory and an i64 __memory_base, and
// getWebcilSize takes an i64 $destPtr. Everything else, including the data section, is unchanged.
public class WebcilWasmWrapper
{
    internal const uint Wasm32MaxMemoryPages = 65536;

    private readonly Stream _webcilPayloadStream;
    private readonly uint _webcilPayloadSize;
    private readonly bool _selfInstalling;
    private readonly bool _memory64;
    private readonly bool _sharedMemory;
    private static readonly string? s_converterVersion =
        typeof(WebcilWasmWrapper).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

    /// <summary>
    /// When true, a WebAssembly tool-conventions <c>producers</c> section and a
    /// <c>build_id</c> section are appended to the wrapped module.
    /// </summary>
    public bool EmitMetadataSections { get; set; }

    public WebcilWasmWrapper(Stream webcilPayloadStream)
        : this(webcilPayloadStream, selfInstalling: false)
    {
    }

    public WebcilWasmWrapper(Stream webcilPayloadStream, bool selfInstalling)
        : this(webcilPayloadStream, selfInstalling, memory64: false)
    {
    }

    public WebcilWasmWrapper(Stream webcilPayloadStream, bool selfInstalling, bool memory64)
        : this(webcilPayloadStream, selfInstalling, memory64, sharedMemory: false)
    {
    }

    internal WebcilWasmWrapper(Stream webcilPayloadStream, bool selfInstalling, bool memory64, bool sharedMemory)
    {
        if (memory64 && !selfInstalling)
            throw new ArgumentException("memory64 is only supported by the self-installing wrapper", nameof(memory64));
        if (sharedMemory && (!selfInstalling || memory64))
            throw new ArgumentException("Shared memory requires a self-installing wasm32 WebCIL wrapper.", nameof(sharedMemory));
        _webcilPayloadStream = webcilPayloadStream;
        long len = webcilPayloadStream.Length;
        if (len > (long)uint.MaxValue)
            throw new InvalidOperationException("webcil payload too large");
        _webcilPayloadSize = (uint)len;
        _selfInstalling = selfInstalling;
        _memory64 = memory64;
        _sharedMemory = sharedMemory;
    }

    public void WriteWasmWrappedWebcil(Stream outputStream)
    {
        WriteWasmHeader(outputStream);
        using (var writer = new BinaryWriter(outputStream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            WriteDataSection(writer);
        }
        WriteWasmSuffix(outputStream);

        if (EmitMetadataSections)
            WriteMetadataSections(outputStream);
    }

    // Appends the tool-conventions producers + build_id custom sections. These must come after the
    // module's name section (which is part of the suffix), which is why this runs last.
    private void WriteMetadataSections(Stream outputStream)
    {
        byte[]? buildId = ComputePayloadHash();
        WriteProducersSection(outputStream);
        if (buildId is not null)
            WriteBuildIdSection(outputStream, buildId);
    }

    private void WriteProducersSection(Stream outputStream)
    {
        string version = s_converterVersion ?? throw new InvalidOperationException("The Webcil converter assembly has no informational version.");
        using var payload = new MemoryStream();
        WriteName(payload, "producers");
        WriteULEB128(payload, 2);
        WriteProducerField(payload, "processed-by", "WebCIL", version);
        WriteProducerField(payload, "sdk", ".NET", version);
        WriteCustomSection(outputStream, payload);
    }

    private static void WriteBuildIdSection(Stream outputStream, byte[] buildId)
    {
        using var payload = new MemoryStream();
        WriteName(payload, "build_id");
        WriteULEB128(payload, checked((uint)buildId.Length));
        payload.Write(buildId, 0, buildId.Length);
        WriteCustomSection(outputStream, payload);
    }

    private static void WriteProducerField(Stream output, string field, string name, string version)
    {
        WriteName(output, field);
        WriteULEB128(output, 1);
        WriteName(output, name);
        WriteName(output, version);
    }

    private static void WriteName(Stream output, string value)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(value);
        WriteULEB128(output, checked((uint)utf8.Length));
        output.Write(utf8, 0, utf8.Length);
    }

    private static void WriteCustomSection(Stream outputStream, MemoryStream payload)
    {
        outputStream.WriteByte(0);
        WriteULEB128(outputStream, checked((uint)payload.Length));
        payload.Position = 0;
        payload.CopyTo(outputStream);
    }

    private static void WriteULEB128(Stream output, uint value)
    {
        byte[] encoded = ULEB128Encode(value);
        output.Write(encoded, 0, encoded.Length);
    }

    // Content hash of the webcil payload, used as the build_id when none was supplied explicitly.
    private byte[]? ComputePayloadHash()
    {
        if (!_webcilPayloadStream.CanSeek)
            return null;

        long savedPosition = _webcilPayloadStream.Position;
        try
        {
            _webcilPayloadStream.Seek(0, SeekOrigin.Begin);
            using var sha = SHA256.Create();
            return sha.ComputeHash(_webcilPayloadStream);
        }
        finally
        {
            _webcilPayloadStream.Seek(savedPosition, SeekOrigin.Begin);
        }
    }

    private
#if NET
        ReadOnlyMemory<byte>
#else
        byte[]
#endif
        WasmWrapperPrefix => _sharedMemory ? s_selfInstallingSharedMemoryWasmWrapperPrefix
            : _selfInstalling ? (_memory64 ? s_selfInstallingMemory64WasmWrapperPrefix : s_selfInstallingWasmWrapperPrefix)
            : s_wasmWrapperPrefix;

    //
    // Everything from the above version 0 wat module before the data section
    //
    // extracted by wasm-reader -s wrapper.wasm
    private static
#if NET
        ReadOnlyMemory<byte>
#else
        byte[]
#endif
        s_wasmWrapperPrefix = new byte[] {
        0x00, 0x61, 0x73, 0x6d, 0x01, 0x00, 0x00, 0x00, 0x01, 0x0a, 0x02, 0x60, 0x01, 0x7f, 0x00, 0x60, 0x02, 0x7f, 0x7f, 0x00, 0x02, 0x12, 0x01, 0x06, 0x77, 0x65, 0x62, 0x63, 0x69, 0x6c, 0x06, 0x6d,
        0x65, 0x6d, 0x6f, 0x72, 0x79, 0x02, 0x00, 0x01, 0x03, 0x03, 0x02, 0x00, 0x01, 0x06, 0x0b, 0x02, 0x7f, 0x00, 0x41, 0x00, 0x0b, 0x7f, 0x00, 0x41, 0x00, 0x0b, 0x07, 0x41, 0x04, 0x0d, 0x77, 0x65,
        0x62, 0x63, 0x69, 0x6c, 0x56, 0x65, 0x72, 0x73, 0x69, 0x6f, 0x6e, 0x03, 0x00, 0x0a, 0x77, 0x65, 0x62, 0x63, 0x69, 0x6c, 0x53, 0x69, 0x7a, 0x65, 0x03, 0x01, 0x0d, 0x67, 0x65, 0x74, 0x57, 0x65,
        0x62, 0x63, 0x69, 0x6c, 0x53, 0x69, 0x7a, 0x65, 0x00, 0x00, 0x10, 0x67, 0x65, 0x74, 0x57, 0x65, 0x62, 0x63, 0x69, 0x6c, 0x50, 0x61, 0x79, 0x6c, 0x6f, 0x61, 0x64, 0x00, 0x01, 0x0c, 0x01, 0x02,
        0x0a, 0x1b, 0x02, 0x0c, 0x00, 0x20, 0x00, 0x41, 0x00, 0x41, 0x04, 0xfc, 0x08, 0x00, 0x00, 0x0b, 0x0c, 0x00, 0x20, 0x00, 0x41, 0x00, 0x20, 0x01, 0xfc, 0x08, 0x01, 0x00, 0x0b,
    };
    //
    // Everything from the above version 0 wat module after the data section
    //
    // extracted by wasm-reader -s wrapper.wasm
    private static
#if NET
        ReadOnlyMemory<byte>
#else
        byte[]
#endif
        s_wasmWrapperSuffix = new byte[] {
        0x00, 0x1b, 0x04, 0x6e, 0x61, 0x6d, 0x65, 0x02, 0x14, 0x02, 0x00, 0x01, 0x00, 0x07, 0x64, 0x65, 0x73, 0x74, 0x50, 0x74, 0x72, 0x01, 0x02, 0x00, 0x01, 0x64, 0x01, 0x01, 0x6e,
    };

    //
    // Everything from the above version 2 wat module before the data section. The data section is last,
    // so there is no suffix.
    //
    // generated by `wasm-tools parse` and `wasm-tools strip -a`
    private static
#if NET
        ReadOnlyMemory<byte>
#else
        byte[]
#endif
        s_selfInstallingWasmWrapperPrefix = new byte[] {
        0x00, 0x61, 0x73, 0x6d, 0x01, 0x00, 0x00, 0x00, 0x01, 0x05, 0x01, 0x60, 0x01, 0x7f, 0x00, 0x02, 0x2a, 0x02, 0x06, 0x77, 0x65, 0x62, 0x63, 0x69, 0x6c, 0x06, 0x6d, 0x65, 0x6d, 0x6f, 0x72, 0x79,
        0x02, 0x00, 0x01, 0x06, 0x77, 0x65, 0x62, 0x63, 0x69, 0x6c, 0x0d, 0x5f, 0x5f, 0x6d, 0x65, 0x6d, 0x6f, 0x72, 0x79, 0x5f, 0x62, 0x61, 0x73, 0x65, 0x03, 0x7f, 0x00, 0x03, 0x02, 0x01, 0x00, 0x06,
        0x06, 0x01, 0x7f, 0x00, 0x41, 0x02, 0x0b, 0x07, 0x21, 0x02, 0x0d, 0x77, 0x65, 0x62, 0x63, 0x69, 0x6c, 0x56, 0x65, 0x72, 0x73, 0x69, 0x6f, 0x6e, 0x03, 0x01, 0x0d, 0x67, 0x65, 0x74, 0x57, 0x65,
        0x62, 0x63, 0x69, 0x6c, 0x53, 0x69, 0x7a, 0x65, 0x00, 0x00, 0x0c, 0x01, 0x02, 0x0a, 0x0e, 0x01, 0x0c, 0x00, 0x20, 0x00, 0x41, 0x00, 0x41, 0x04, 0xfc, 0x08, 0x00, 0x00, 0x0b,
    };

    //
    // Everything before the data section of the memory64 variant of the version 2 module:
    //
    // (module
    //  (import "webcil" "memory" (memory i64 1))
    //  (import "webcil" "__memory_base" (global $memoryBase i64))
    //  (global (export "webcilVersion") i32 (i32.const 2))
    //  (func (export "getWebcilSize") (param $destPtr i64)
    //    local.get $destPtr
    //    i32.const 0
    //    i32.const 4
    //    memory.init 0)
    //  (data "\0f\00\00\00")
    //  (data (global.get $memoryBase) "webcil Payload\cc"))
    //
    // generated by `wasm-tools parse` and `wasm-tools strip -a`
    private static
#if NET
        ReadOnlyMemory<byte>
#else
        byte[]
#endif
        s_selfInstallingMemory64WasmWrapperPrefix = new byte[] {
        0x00, 0x61, 0x73, 0x6d, 0x01, 0x00, 0x00, 0x00, 0x01, 0x05, 0x01, 0x60, 0x01, 0x7e, 0x00, 0x02, 0x2a, 0x02, 0x06, 0x77, 0x65, 0x62, 0x63, 0x69, 0x6c, 0x06, 0x6d, 0x65, 0x6d, 0x6f, 0x72, 0x79,
        0x02, 0x04, 0x01, 0x06, 0x77, 0x65, 0x62, 0x63, 0x69, 0x6c, 0x0d, 0x5f, 0x5f, 0x6d, 0x65, 0x6d, 0x6f, 0x72, 0x79, 0x5f, 0x62, 0x61, 0x73, 0x65, 0x03, 0x7e, 0x00, 0x03, 0x02, 0x01, 0x00, 0x06,
        0x06, 0x01, 0x7f, 0x00, 0x41, 0x02, 0x0b, 0x07, 0x21, 0x02, 0x0d, 0x77, 0x65, 0x62, 0x63, 0x69, 0x6c, 0x56, 0x65, 0x72, 0x73, 0x69, 0x6f, 0x6e, 0x03, 0x01, 0x0d, 0x67, 0x65, 0x74, 0x57, 0x65,
        0x62, 0x63, 0x69, 0x6c, 0x53, 0x69, 0x7a, 0x65, 0x00, 0x00, 0x0c, 0x01, 0x02, 0x0a, 0x0e, 0x01, 0x0c, 0x00, 0x20, 0x00, 0x41, 0x00, 0x41, 0x04, 0xfc, 0x08, 0x00, 0x00, 0x0b,
    };

    // The version 2 payload segment's offset expression: global.get 0 (the imported __memory_base), end.
    private static readonly byte[] s_selfInstallingPayloadOffsetExpr = { 0x23, 0x00, 0x0b };

    // Shared memory imports require a maximum.
    // Everything before the data section of the shared-memory variant of the version 2 module:
    //
    // (module
    //  (import "webcil" "memory" (memory 1 65536 shared))
    //  (import "webcil" "__memory_base" (global $memoryBase i32))
    //  (global (export "webcilVersion") i32 (i32.const 2))
    //  (func (export "getWebcilSize") (param $destPtr i32)
    //    local.get $destPtr
    //    i32.const 0
    //    i32.const 4
    //    memory.init 0)
    //  (data "\0f\00\00\00")
    //  (data (global.get $memoryBase) "webcil Payload\cc"))
    //
    // generated by `wasm-tools parse` and `wasm-tools strip -a`
    private static readonly
#if NET
        ReadOnlyMemory<byte>
#else
        byte[]
#endif
        s_selfInstallingSharedMemoryWasmWrapperPrefix = new byte[] {
        0x00, 0x61, 0x73, 0x6d, 0x01, 0x00, 0x00, 0x00, 0x01, 0x05, 0x01, 0x60, 0x01, 0x7f, 0x00, 0x02, 0x2d, 0x02, 0x06, 0x77, 0x65, 0x62, 0x63, 0x69, 0x6c, 0x06, 0x6d, 0x65, 0x6d, 0x6f, 0x72, 0x79,
        0x02, 0x03, 0x01, 0x80, 0x80, 0x04, 0x06, 0x77, 0x65, 0x62, 0x63, 0x69, 0x6c, 0x0d, 0x5f, 0x5f, 0x6d, 0x65, 0x6d, 0x6f, 0x72, 0x79, 0x5f, 0x62, 0x61, 0x73, 0x65, 0x03, 0x7f, 0x00, 0x03, 0x02,
        0x01, 0x00, 0x06, 0x06, 0x01, 0x7f, 0x00, 0x41, 0x02, 0x0b, 0x07, 0x21, 0x02, 0x0d, 0x77, 0x65, 0x62, 0x63, 0x69, 0x6c, 0x56, 0x65, 0x72, 0x73, 0x69, 0x6f, 0x6e, 0x03, 0x01, 0x0d, 0x67, 0x65,
        0x74, 0x57, 0x65, 0x62, 0x63, 0x69, 0x6c, 0x53, 0x69, 0x7a, 0x65, 0x00, 0x00, 0x0c, 0x01, 0x02, 0x0a, 0x0e, 0x01, 0x0c, 0x00, 0x20, 0x00, 0x41, 0x00, 0x41, 0x04, 0xfc, 0x08, 0x00, 0x00, 0x0b,
    };

    private void WriteWasmHeader(Stream outputStream)
    {
#if NET
        outputStream.Write(WasmWrapperPrefix.Span);
#else
        outputStream.Write(WasmWrapperPrefix, 0, WasmWrapperPrefix.Length);
#endif
    }

    private void WriteWasmSuffix(Stream outputStream)
    {
        if (_selfInstalling)
            return;
#if NET
        outputStream.Write(s_wasmWrapperSuffix.Span);
#else
        outputStream.Write(s_wasmWrapperSuffix, 0, s_wasmWrapperSuffix.Length);
#endif
    }

    // 1 byte to encode the data segment mode
    private const uint SegmentCodeSize = 1;

    private uint PayloadSegmentHeaderSize => SegmentCodeSize + (_selfInstalling ? (uint)s_selfInstallingPayloadOffsetExpr.Length : 0);

    // Align the payload start to a 4-byte boundary within the wrapper.  If the runtime reads the
    // payload directly, instead of by instantiatng the wasm module, we don't want the WebAssembly
    // prefix to push some of the values inside the image to odd byte offsets as the runtime assumes
    // the image will be aligned.
    //
    // There are requirements in ECMA-335 (Section II.25.4) that fat method headers and method data
    // sections be 4-byte aligned.
    private const uint WebcilPayloadInternalAlignment = 4;

    private void WriteDataSection(BinaryWriter writer)
    {

        uint dataSectionSize = 0;
        // uleb128 encoding of number of segments
        dataSectionSize += 1; // there's always 2 segments which encodes to 1 byte
        // compute the segment 0 size:
        //   segment 0 has 1 byte segment code, 1 byte of size and at least 4 bytes of payload
        uint segment0MinimumSize = SegmentCodeSize + 1 + 4;
        dataSectionSize += segment0MinimumSize;

        // encode webcil size as a uleb128
        byte[] ulebWebcilPayloadSize = ULEB128Encode(_webcilPayloadSize);

        // compute the segment 1 size:
        //   segment 1 has its mode byte (plus, when active, its offset expression), a uleb128 encoding of the
        //   webcilPayloadSize, and the payload. don't count the size of the payload yet
        checked
        {
            dataSectionSize += PayloadSegmentHeaderSize + (uint)ulebWebcilPayloadSize.Length;
        }

        // The size encoding can grow when padding crosses a ULEB128 boundary. Choose padding
        // using the final encoding rather than assuming that the unpadded length has the same size.
        uint unpaddedSectionSize = checked(dataSectionSize + _webcilPayloadSize);
        uint paddingSize = 0;
        uint payloadOffset;
        byte[] ulebSectionSize;
        while (true)
        {
            ulebSectionSize = ULEB128Encode(checked(unpaddedSectionSize + paddingSize));
            payloadOffset = checked((uint)WasmWrapperPrefix.Length + 1 + (uint)ulebSectionSize.Length + dataSectionSize + paddingSize);
            if (payloadOffset % WebcilPayloadInternalAlignment == 0)
                break;
            paddingSize++;
        }

        writer.Write((byte)11); // section Data
        writer.Write(ulebSectionSize, 0, ulebSectionSize.Length);

        writer.Write((byte)2); // number of segments

        // write segment 0
        writer.Write((byte)1); // passive segment
        if (paddingSize + 4 > 127) {
            throw new InvalidOperationException ("padding would cause segment 0 to need a multi-byte ULEB128 size encoding");
        }
        writer.Write((byte)(4 + paddingSize)); // segment size: 4 plus any padding
        writer.Write((uint)_webcilPayloadSize); // payload is an unsigned 32 bit number
        for (int i = 0; i < paddingSize; i++)
            writer.Write((byte)0);

        // write segment 1
        if (_selfInstalling)
        {
            writer.Write((byte)0); // active segment, memory 0
            writer.Write(s_selfInstallingPayloadOffsetExpr);
        }
        else
        {
            writer.Write((byte)1); // passive segment
        }
        writer.Write(ulebWebcilPayloadSize, 0, ulebWebcilPayloadSize.Length); // segment size:  _webcilPayloadSize
        if (writer.BaseStream.Position % WebcilPayloadInternalAlignment != 0) {
            throw new Exception ($"Expected offset {payloadOffset}, actual position {writer.BaseStream.Position}");
        }
        _webcilPayloadStream.CopyTo(writer.BaseStream); // payload is the entire webcil content
    }

    private static byte[] ULEB128Encode(uint value)
    {
        uint n = value;
        int len = 0;
        do
        {
            n >>= 7;
            len++;
        } while (n != 0);
        byte[] arr = new byte[len];
        int i = 0;
        n = value;
        do
        {
            byte b = (byte)(n & 0x7f);
            n >>= 7;
            if (n != 0)
                b |= 0x80;
            arr[i++] = b;
        } while (n != 0);
        return arr;
    }

}
