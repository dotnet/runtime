// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;

namespace System.Text
{
    internal abstract partial class BaseCodePageEncoding : EncodingNLS, ISerializable
    {
        internal static EncodingInfo[] GetEncodings(CodePagesEncodingProvider provider)
        {
            ReadOnlySpan<byte> file = CodePagesEncodingData;
            int codePagesCount = s_codePagesDataHeader.CodePageCount;
            EncodingInfo[] encodingInfoList = new EncodingInfo[codePagesCount];

            for (int i = 0; i < codePagesCount; i++)
            {
                ReadCodePageIndex(file, i, out CodePageIndex codePageIndex);

                string codePageName;
                switch (codePageIndex.CodePage)
                {
                    // Fixup some encoding names.
                    case 950: codePageName = "big5"; break;
                    case 10002: codePageName = "x-mac-chinesetrad"; break;
                    case 20833: codePageName = "x-ebcdic-koreanextended"; break;
                    // SAFETY: To be audited
                    default: codePageName = unsafe (new string(codePageIndex.CodePageName)); break;
                }

                string? displayName = null;
                if (!SR.UsingResourceKeys())
                {
                    displayName = EncodingNLS.GetLocalizedEncodingNameResource(codePageIndex.CodePage);
                }

                encodingInfoList[i] = new EncodingInfo(provider, codePageIndex.CodePage, codePageName, displayName ?? codePageName);
            }

            return encodingInfoList;
        }
    }
}
