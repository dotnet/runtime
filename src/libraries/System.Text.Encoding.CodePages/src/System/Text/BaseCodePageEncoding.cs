// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using Microsoft.Win32.SafeHandles;

namespace System.Text
{
    // Our input file data structures look like:
    //
    // Header structure looks like:
    //   struct NLSPlusHeader
    //   {
    //       WORD[16]    filename;       // 32 bytes
    //       WORD[4]     version;        // 8 bytes = 40     // e.g.: 3, 2, 0, 0
    //       WORD        count;          // 2 bytes = 42     // Number of code page indexes that will follow
    //   }
    //
    // Each code page section looks like:
    //   struct NLSCodePageIndex
    //   {
    //       WORD[16]    codePageName;   // 32 bytes
    //       WORD        codePage;       // +2 bytes = 34
    //       WORD        byteCount;      // +2 bytes = 36
    //       DWORD       offset;         // +4 bytes = 40    // Bytes from beginning of FILE.
    //   }
    //
    // Each code page then has its own header
    //   struct NLSCodePage
    //   {
    //       WORD[16]    codePageName;   // 32 bytes
    //       WORD[4]     version;        // 8 bytes = 40     // e.g.: 3.2.0.0
    //       WORD        codePage;       // 2 bytes = 42
    //       WORD        byteCount;      // 2 bytes = 44     // 1 or 2 byte code page (SBCS or DBCS)
    //       WORD        unicodeReplace; // 2 bytes = 46     // default replacement unicode character
    //       WORD        byteReplace;    // 2 bytes = 48     // default replacement byte(s)
    //       BYTE[]      data;           // data section
    //   }
    internal abstract partial class BaseCodePageEncoding : EncodingNLS, ISerializable
    {
        internal const string CODE_PAGE_DATA_FILE_NAME = "codepages.nlp";

        protected int dataTableCodePage;

        // Variables to help us allocate/mark our memory section correctly
        protected int iExtraBytes;

        // Our private unicode-to-bytes best-fit-array, and vice versa.
        protected char[]? arrayUnicodeBestFit;
        protected char[]? arrayBytesBestFit;

        internal BaseCodePageEncoding(int codepage)
            : this(codepage, codepage)
        {
        }

        internal BaseCodePageEncoding(int codepage, int dataCodePage)
            : base(codepage, new InternalEncoderBestFitFallback(null!), new InternalDecoderBestFitFallback(null!)) // pass in null but then immediately set values to this
        {
            ((InternalEncoderBestFitFallback)EncoderFallback).encoding = this;
            ((InternalDecoderBestFitFallback)DecoderFallback).encoding = this;

            // Remember number of code pages that we'll be using the table for.
            dataTableCodePage = dataCodePage;
            LoadCodePageTables();
        }

        internal BaseCodePageEncoding(int codepage, int dataCodePage, EncoderFallback enc, DecoderFallback dec)
            : base(codepage, enc, dec)
        {
            // Remember number of code pages that we'll be using the table for.
            dataTableCodePage = dataCodePage;
            LoadCodePageTables();
        }

        void ISerializable.GetObjectData(SerializationInfo info, StreamingContext context)
        {
            throw new PlatformNotSupportedException();
        }

        //
        // This is the header for the native data table that we load from CODE_PAGE_DATA_FILE_NAME.
        //
        [StructLayout(LayoutKind.Sequential)]
        internal struct CodePageDataFileHeader
        {
            internal fixed char TableName[16];     // WORD[16]
            internal fixed ushort Version[4];      // WORD[4]
            internal short CodePageCount;          // WORD
            internal short unused1;                // Add an unused WORD so that CodePages is aligned with DWORD boundary.
        }
        private static void ReadCodePageDataFileHeader(ReadOnlySpan<byte> file, out CodePageDataFileHeader codePageDataFileHeader)
        {
            // SAFETY: CodePageDataFileHeader is a blittable struct whose fields are all of types where each bit pattern is a valid value
            codePageDataFileHeader = unsafe (MemoryMarshal.Read<CodePageDataFileHeader>(file));

            if (!BitConverter.IsLittleEndian)
            {
                // SAFETY: Access of fixed buffers is within bounds
                unsafe
                {
                    for (int i = 0; i < 16; i++)
                    {
                        codePageDataFileHeader.TableName[i] = (char)BinaryPrimitives.ReverseEndianness(codePageDataFileHeader.TableName[i]);
                    }
                    for (int i = 0; i < 4; i++)
                    {
                        codePageDataFileHeader.Version[i] = BinaryPrimitives.ReverseEndianness(codePageDataFileHeader.Version[i]);
                    }
                }
                codePageDataFileHeader.CodePageCount = BinaryPrimitives.ReverseEndianness(codePageDataFileHeader.CodePageCount);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct CodePageIndex
        {
            internal fixed char CodePageName[16];     // WORD[16]
            internal short CodePage;                  // WORD
            internal short ByteCount;                 // WORD
            internal int Offset;                      // DWORD
        }
        private static void ReadCodePageIndex(ReadOnlySpan<byte> buffer, int index, out CodePageIndex codePageIndex)
        {
            // SAFETY: CodePageIndex is a blittable struct whose fields are all of types where each bit pattern is a valid value
            codePageIndex = unsafe (MemoryMarshal.Read<CodePageIndex>(buffer.Slice(sizeof(CodePageDataFileHeader) + index * sizeof(CodePageIndex))));

            if (!BitConverter.IsLittleEndian)
            {
                for (int i = 0; i < 16; i++)
                {
                    // SAFETY: Access of fixed buffer is within bounds
                    unsafe
                    {
                        codePageIndex.CodePageName[i] = (char)BinaryPrimitives.ReverseEndianness(codePageIndex.CodePageName[i]);
                    }
                }
                codePageIndex.CodePage = BinaryPrimitives.ReverseEndianness(codePageIndex.CodePage);
                codePageIndex.ByteCount = BinaryPrimitives.ReverseEndianness(codePageIndex.ByteCount);
                codePageIndex.Offset = BinaryPrimitives.ReverseEndianness(codePageIndex.Offset);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct CodePageHeader
        {
            internal fixed char CodePageName[16];     // WORD[16]
            internal ushort VersionMajor;             // WORD
            internal ushort VersionMinor;             // WORD
            internal ushort VersionRevision;          // WORD
            internal ushort VersionBuild;             // WORD
            internal short CodePage;                  // WORD
            internal short ByteCount;                 // WORD     // 1 or 2 byte code page (SBCS or DBCS)
            internal char UnicodeReplace;             // WORD     // default replacement unicode character
            internal ushort ByteReplace;              // WORD     // default replacement bytes
        }
        private static void ReadCodePageHeader(ReadOnlySpan<byte> buffer, int offset, out CodePageHeader codePageHeader)
        {
            // SAFETY: CodePageHeader is a blittable struct whose fields are all of types where each bit pattern is a valid value
            codePageHeader = unsafe (MemoryMarshal.Read<CodePageHeader>(buffer.Slice(offset)));

            if (!BitConverter.IsLittleEndian)
            {
                for (int i = 0; i < 16; i++)
                {
                    // SAFETY: Access of fixed buffer is within bounds
                    unsafe
                    {
                        codePageHeader.CodePageName[i] = (char)BinaryPrimitives.ReverseEndianness(codePageHeader.CodePageName[i]);
                    }
                }
                codePageHeader.VersionMajor = BinaryPrimitives.ReverseEndianness(codePageHeader.VersionMajor);
                codePageHeader.VersionMinor = BinaryPrimitives.ReverseEndianness(codePageHeader.VersionMinor);
                codePageHeader.VersionRevision = BinaryPrimitives.ReverseEndianness(codePageHeader.VersionRevision);
                codePageHeader.VersionBuild = BinaryPrimitives.ReverseEndianness(codePageHeader.VersionBuild);
                codePageHeader.CodePage = BinaryPrimitives.ReverseEndianness(codePageHeader.CodePage);
                codePageHeader.ByteCount = BinaryPrimitives.ReverseEndianness(codePageHeader.ByteCount);
                codePageHeader.UnicodeReplace = (char)BinaryPrimitives.ReverseEndianness(codePageHeader.UnicodeReplace);
                codePageHeader.ByteReplace = BinaryPrimitives.ReverseEndianness(codePageHeader.ByteReplace);
            }
        }

        // Initialize our global stuff
        private static CodePageDataFileHeader s_codePagesDataHeader;
        private static readonly UnmanagedMemoryStream s_codePagesEncodingDataStream = GetEncodingDataStream(CODE_PAGE_DATA_FILE_NAME);
        protected static ReadOnlySpan<byte> CodePagesEncodingData
        {
            get
            {
                Debug.Assert(s_codePagesEncodingDataStream.Position == 0);
                // SAFETY: Wrapping read-only data from the assembly into a ReadOnlySpan<byte>, which causes the garbage collector to keep the assembly loaded.
                unsafe
                {
                    return new ReadOnlySpan<byte>(s_codePagesEncodingDataStream.PositionPointer, (int)s_codePagesEncodingDataStream.Length);
                }
            }
        }

        // Real variables
        protected CodePageHeader m_codePageHeader;
        protected int m_firstDataWordOffset;
        protected int m_dataSize;

        // Safe handle wrapper around section map view
        protected SafeAllocHHandle? safeNativeMemoryHandle;

        private static UnmanagedMemoryStream GetEncodingDataStream(string tableName)
        {
            Debug.Assert(tableName != null, "table name can not be null");

            // NOTE: We must reflect on a public type that is exposed in the contract here
            // (i.e. CodePagesEncodingProvider), otherwise we will not get a reference to
            // the right assembly.
            UnmanagedMemoryStream stream = (UnmanagedMemoryStream?)typeof(CodePagesEncodingProvider).Assembly.GetManifestResourceStream(tableName) ??
                // We can not continue if we can't get the resource.
                throw new InvalidOperationException();

            // Read the header
            // SAFETY: Wrapping read-only data from the assembly into a ReadOnlySpan<byte>, which causes the garbage collector to keep the assembly loaded.
            unsafe
            {
                ReadCodePageDataFileHeader(new ReadOnlySpan<byte>(stream.PositionPointer, (int)stream.Length), out s_codePagesDataHeader);
            }

            return stream;
        }

        // We need to load tables for our code page
        private void LoadCodePageTables()
        {
            if (!FindCodePage(dataTableCodePage))
            {
                // Didn't have one
                throw new NotSupportedException(SR.Format(SR.NotSupported_NoCodepageData, CodePage));
            }

            // We had it, so load it
            LoadManagedCodePage();
        }


        // Look up the code page pointer
        private bool FindCodePage(int codePage)
        {
            // Loop through all of the m_pCodePageIndex[] items to find our code page

            ReadOnlySpan<byte> file = CodePagesEncodingData;
            int codePagesCount = s_codePagesDataHeader.CodePageCount;

            for (int i = 0; i < codePagesCount; i++)
            {
                ReadCodePageIndex(file, i, out CodePageIndex codePageIndex);

                if (codePageIndex.CodePage == codePage)
                {
                    // Found it!
                    ReadCodePageHeader(file, codePageIndex.Offset, out m_codePageHeader);
                    m_firstDataWordOffset = codePageIndex.Offset + sizeof(CodePageHeader);

                    int nextCodePageOffset;
                    if (i == codePagesCount - 1) // last codepage
                    {
                        nextCodePageOffset = file.Length;
                    }
                    else
                    {
                        // Read Next codepage data to get the offset and then calculate the size
                        ReadCodePageIndex(file, i + 1, out CodePageIndex nextCodePageIndex);
                        nextCodePageOffset = nextCodePageIndex.Offset;
                    }
                    m_dataSize = nextCodePageOffset - codePageIndex.Offset - sizeof(CodePageHeader);

                    return true;
                }
            }

            // Couldn't find it
            return false;
        }

        // Get our code page byte count
        internal static int GetCodePageByteSize(int codePage)
        {
            // Loop through all of the m_pCodePageIndex[] items to find our code page

            ReadOnlySpan<byte> file = CodePagesEncodingData;
            int codePagesCount = s_codePagesDataHeader.CodePageCount;

            for (int i = 0; i < codePagesCount; i++)
            {
                ReadCodePageIndex(file, i, out CodePageIndex codePageIndex);

                if (codePageIndex.CodePage == codePage)
                {
                    Debug.Assert(codePageIndex.ByteCount is 1 or 2,
                        $"[BaseCodePageEncoding] Code page ({codePage}) has invalid byte size ({codePageIndex.ByteCount}) in table");
                    // Return what it says for byte count
                    return codePageIndex.ByteCount;
                }
            }

            // Couldn't find it
            return 0;
        }

        // We have a managed code page entry, so load our tables
        protected abstract void LoadManagedCodePage();

        // Allocate memory to load our code page
        protected byte* GetNativeMemory(int iSize)
        {
            if (safeNativeMemoryHandle == null)
            {
                byte* pNativeMemory = (byte*)Marshal.AllocHGlobal(iSize);
                Debug.Assert(pNativeMemory != null);

                safeNativeMemoryHandle = new SafeAllocHHandle((IntPtr)pNativeMemory);
            }

            return (byte*)safeNativeMemoryHandle.DangerousGetHandle();
        }

        protected abstract void ReadBestFitTable();

        internal char[] GetBestFitUnicodeToBytesData()
        {
            // Read in our best fit table if necessary
            if (arrayUnicodeBestFit == null) ReadBestFitTable();

            Debug.Assert(arrayUnicodeBestFit != null, "[BaseCodePageEncoding.GetBestFitUnicodeToBytesData]Expected non-null arrayUnicodeBestFit");

            // Normally we don't have any best fit data.
            return arrayUnicodeBestFit!;
        }

        internal char[] GetBestFitBytesToUnicodeData()
        {
            // Read in our best fit table if necessary
            if (arrayBytesBestFit == null) ReadBestFitTable();

            Debug.Assert(arrayBytesBestFit != null, "[BaseCodePageEncoding.GetBestFitBytesToUnicodeData]Expected non-null arrayBytesBestFit");

            // Normally we don't have any best fit data.
            return arrayBytesBestFit!;
        }

        // During the AppDomain shutdown the Encoding class may have already finalized, making the memory section
        // invalid. We detect that by validating the memory section handle then re-initializing the memory
        // section by calling LoadManagedCodePage() method and eventually the mapped file handle and
        // the memory section pointer will get finalized one more time.
        internal void CheckMemorySection()
        {
            if (safeNativeMemoryHandle != null && safeNativeMemoryHandle.DangerousGetHandle() == IntPtr.Zero)
            {
                LoadManagedCodePage();
            }
        }
    }
}
