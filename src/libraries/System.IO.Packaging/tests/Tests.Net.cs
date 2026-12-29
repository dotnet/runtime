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
        [InlineData("<dc:unknown>x</dc:unknown>")]
        [InlineData("<cp:unknown>x</cp:unknown>")]
        [InlineData("<dcterms:foo>x</dcterms:foo>")]
        [InlineData("<x:bar xmlns:x=\"urn:other\">x</x:bar>")]
        [InlineData("<x:title xmlns:x=\"urn:other\">x</x:title>")]
        public void PackageProperties_InvalidOrUnknownElement_ThrowsXmlException(string element)
        {
            using MemoryStream ms = new MemoryStream();
            using (ZipArchive zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            {
                WriteEntry(zip, "[Content_Types].xml",
                    "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
                    "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                    "<Override PartName=\"/docProps/core.xml\" ContentType=\"application/vnd.openxmlformats-package.core-properties+xml\"/>" +
                    "</Types>");
                WriteEntry(zip, "_rels/.rels",
                    "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                    "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties\" Target=\"docProps/core.xml\"/>" +
                    "</Relationships>");
                WriteEntry(zip, "docProps/core.xml",
                    "<cp:coreProperties xmlns:cp=\"http://schemas.openxmlformats.org/package/2006/metadata/core-properties\" " +
                    "xmlns:dc=\"http://purl.org/dc/elements/1.1/\" " +
                    "xmlns:dcterms=\"http://purl.org/dc/terms/\">" +
                    element +
                    "</cp:coreProperties>");
            }

            ms.Position = 0;
            using Package package = Package.Open(ms, FileMode.Open, FileAccess.Read);
            XmlException ex = Assert.Throws<XmlException>(() => package.PackageProperties);
            Assert.Equal(1, ex.LineNumber);
            Assert.True(ex.LinePosition > 0);

            static void WriteEntry(ZipArchive archive, string name, string content)
            {
                using StreamWriter writer = new StreamWriter(archive.CreateEntry(name).Open(), Encoding.UTF8);
                writer.Write(content);
            }
        }
    }
}
