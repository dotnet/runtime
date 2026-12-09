// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using Internal.Text;
using Internal.TypeSystem;
using Microsoft.NET.WebAssembly.Webcil;

namespace ILCompiler.ObjectWriter
{
    /// <summary>
    /// A WebCIL section is a subsection of the "webcilPayload" data segment in the WebAssembly module.
    /// </summary>
    internal class WebcilSection : SectionDataEmitter
    {
        public WebcilSectionHeader Header;
        public int Alignment { get; private set; } = WebCilObjectWriter.WebcilSectionAlignment;

        public uint Padding => Header.SizeOfRawData - (uint)ContentReadStream.Length;

        public WebcilSection(Utf8String name, WebcilSectionHeader header, Stream stream, int sectionIndex)
            : base(stream, name, sectionIndex)
        {
            Header = header;
        }

        public void UpdateAlignment(int alignment)
        {
            Debug.Assert(BitOperations.IsPow2(alignment));
            Alignment = Math.Max(Alignment, alignment);
        }

        public override int EncodeSize()
        {
            return (int)ContentReadStream.Length;
        }

        public override int EmitToStream(Stream outputFileStream)
        {
            // Emit the raw contents of this Webcil section followed by any required padding.
            ContentReadStream.Position = 0;
            ContentReadStream.CopyTo(outputFileStream);
            WasmDataSegmentEncoding.EmitPadding(outputFileStream, (int)Padding);

            return (int)ContentReadStream.Length + (int)Padding;
        }
    }

    /// <summary>
    /// An AuxiliaryWebcilSection is allocated space in the primary module, but the content
    /// is stored in an auxiliary module's data segment and copied during module activation.
    /// Its WebcilSection functionality emits 0s for the allocated space in the primary module.
    /// <see cref="GetAuxiliaryDataSegment"/> generates the wasm data segment that contains
    /// the actual content for the auxiliary module.
    /// </summary>
    internal class AuxiliaryWebcilSection : WebcilSection
    {
        private Utf8String _utf8String;
        private WebcilSectionHeader _webcilSectionHeader;
        private Stream _sectionStream;
        private int _sectionIndex;

        public AuxiliaryWebcilSection(
            Utf8String utf8String,
            WebcilSectionHeader webcilSectionHeader,
            Stream sectionStream,
            int sectionIndex)
            : base(utf8String, webcilSectionHeader, new ZeroStream(sectionStream), sectionIndex)
        {
            _utf8String = utf8String;
            _webcilSectionHeader = webcilSectionHeader;
            _sectionStream = sectionStream;
            _sectionIndex = sectionIndex;
        }

        public override int EncodeSize() => (int)_sectionStream.Length;

        public IWasmDataSegment GetAuxiliaryDataSegment()
        {
            byte[] data = new byte[_sectionStream.Length];
            _sectionStream.Read(data, 0, data.Length);
            return new WasmByteArrayDataSegment(data, _utf8String, 1);
        }
    }

    internal class ZeroStream(Stream inner) : Stream
    {
        long _position;
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => _position; set => _position = value; }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            int toRead = (int)Math.Clamp(Length - _position, 0, count);
            Array.Clear(buffer, offset, toRead);
            _position += toRead;
            return toRead;
        }
        public override long Seek(long offset, SeekOrigin origin)
        {
            switch (origin)
            {
                case SeekOrigin.Begin:
                    _position = offset;
                    break;
                case SeekOrigin.Current:
                    _position += offset;
                    break;
                case SeekOrigin.End:
                    _position = inner.Length + offset;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(origin), origin, null);
            }
            return _position;
        }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
