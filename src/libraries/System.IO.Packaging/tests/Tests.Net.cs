// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.IO.Compression;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Xunit;

namespace System.IO.Packaging.Tests
{
    public partial class Tests : FileCleanupTestBase
    {
        [Fact]
        public void Can_Create_Package_On_Unseekable_Stream()
        {
            var documentPath = "untitled.txt";
            Uri partUriDocument = PackUriHelper.CreatePartUri(new Uri(documentPath, UriKind.Relative));

            using (MemoryStream ms = new MemoryStream())
            using (WrappedStream ws = new WrappedStream(ms, true, true, false))
            {
                Package package = Package.Open(ws, FileMode.Create, FileAccess.Write);
                PackagePart part = package.CreatePart(partUriDocument, "application/text");

                package.Flush();
                package.Close();
                (package as IDisposable).Dispose();

                ms.Seek(0, SeekOrigin.Begin);

                package = Package.Open(ws, FileMode.Open, FileAccess.Read);

                Assert.NotNull(package.GetPart(partUriDocument));
            }
        }

        [Theory]
        [InlineData("<Default Extension='xml' ContentType='application/xml' /><Default Extension='xml' ContentType='application/xml' />")]
        [InlineData("<Override PartName='/document.xml' ContentType='application/xml' /><Override PartName='/document.xml' ContentType='application/xml' />")]
        public void Open_Package_With_Duplicate_Content_Types_Throws_XmlException(string contentTypeEntries)
        {
            string contentTypes = "<Types xmlns='http://schemas.openxmlformats.org/package/2006/content-types'>" + contentTypeEntries + "</Types>";

            using (MemoryStream stream = new MemoryStream())
            {
                using (ZipArchive archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
                {
                    ZipArchiveEntry entry = archive.CreateEntry("[Content_Types].xml");
                    using (Stream entryStream = entry.Open())
                    {
                        byte[] bytes = Encoding.UTF8.GetBytes(contentTypes);
                        entryStream.Write(bytes, 0, bytes.Length);
                    }
                }

                stream.Position = 0;
                Assert.Throws<XmlException>(() => { Package.Open(stream, FileMode.Open, FileAccess.Read); });
            }
        }
    }
}
