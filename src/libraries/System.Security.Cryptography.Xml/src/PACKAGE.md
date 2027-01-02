## About

<!-- A description of the package and where one can find more documentation -->

System.Security.Cryptography.Xml creates and verifies XML digital signatures, and encrypts and decrypts XML.
It implements the W3C recommendations [XML Signature Syntax and Processing](https://www.w3.org/TR/xmldsig-core/) and [XML Encryption Syntax and Processing](https://www.w3.org/TR/xmlenc-core/).

## Key Features

<!-- The key features of this package -->

* Sign a whole XML document or selected elements, and verify the signature.
* Encrypt and decrypt XML elements or their content.
* Canonicalize XML, so that formatting differences that carry no meaning do not break a signature.
* Describe the signing key with RSA, DSA or X.509 certificate information.

## How to Use

<!-- A compelling example on how to use this package with code, as well as any specific guidelines for when to use the package -->

Sign an XML document and verify the signature:

```csharp
using System.Security.Cryptography;
using System.Security.Cryptography.Xml;
using System.Xml;

using RSA key = RSA.Create(2048);

XmlDocument document = new() { PreserveWhitespace = true };
document.LoadXml("<order><item>Book</item></order>");

// An empty URI signs the whole document.
Reference reference = new("");
reference.AddTransform(new XmlDsigEnvelopedSignatureTransform());

SignedXml signedXml = new(document) { SigningKey = key };
signedXml.AddReference(reference);
signedXml.ComputeSignature();
document.DocumentElement!.AppendChild(document.ImportNode(signedXml.GetXml(), deep: true));

// Load the signed document and verify it with a key you already trust.
XmlDocument received = new() { PreserveWhitespace = true };
received.LoadXml(document.OuterXml);

SignedXml verifier = new(received);
XmlNodeList signatures = received.GetElementsByTagName("Signature", SignedXml.XmlDsigNamespaceUrl);
verifier.LoadXml((XmlElement)signatures[0]!);

Console.WriteLine($"Valid signature: {verifier.CheckSignature(key)}");
```

When you verify a document from someone else:

* Pass a key or certificate that you trust to `CheckSignature`. The overload without a key uses the one inside the document, which only shows that the document matches its own key.
* Check that `SignedInfo.References` covers the elements you are going to use. A valid signature can cover only part of a document.

## Main Types

<!-- The main types provided in this library -->

The main types provided by this library are:

* `System.Security.Cryptography.Xml.SignedXml`
* `System.Security.Cryptography.Xml.Reference`
* `System.Security.Cryptography.Xml.KeyInfo`
* `System.Security.Cryptography.Xml.XmlDsigEnvelopedSignatureTransform`
* `System.Security.Cryptography.Xml.XmlDsigExcC14NTransform`
* `System.Security.Cryptography.Xml.EncryptedXml`
* `System.Security.Cryptography.Xml.EncryptedData`

## Additional Documentation

<!-- Links to further documentation. Remove conceptual documentation if not available for the library. -->

* [How to: Sign XML Documents with Digital Signatures](https://learn.microsoft.com/dotnet/standard/security/how-to-sign-xml-documents-with-digital-signatures)
* [How to: Verify the Digital Signatures of XML Documents](https://learn.microsoft.com/dotnet/standard/security/how-to-verify-the-digital-signatures-of-xml-documents)
* [API documentation](https://learn.microsoft.com/dotnet/api/system.security.cryptography.xml)

## Related Packages

<!-- The related packages associated with this package -->

* PKCS and CMS algorithms: [System.Security.Cryptography.Pkcs](https://www.nuget.org/packages/System.Security.Cryptography.Pkcs/)

## Feedback & Contributing

<!-- How to provide feedback on this package and contribute to it -->

System.Security.Cryptography.Xml is released as open source under the [MIT license](https://licenses.nuget.org/MIT). Bug reports and contributions are welcome at [the GitHub repository](https://github.com/dotnet/runtime).
