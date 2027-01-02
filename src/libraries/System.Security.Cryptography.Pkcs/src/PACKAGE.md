## About

<!-- A description of the package and where one can find more documentation -->

System.Security.Cryptography.Pkcs signs and encrypts data with the Cryptographic Message Syntax (CMS), which began as PKCS #7 and is defined in [RFC 5652](https://www.rfc-editor.org/rfc/rfc5652).
It also reads and writes PKCS #8 private keys and PKCS #12 (PFX) files, and works with RFC 3161 timestamps.

## Key Features

<!-- The key features of this package -->

* Create and verify CMS signatures, with the content embedded or detached.
* Encrypt data for one or more certificate holders, and decrypt it.
* Build and read PKCS #12 (PFX) files, with control over their contents and encryption.
* Read, write and decrypt PKCS #8 private keys.
* Request and verify RFC 3161 timestamps.

The PKCS #8, PKCS #12 and RFC 3161 types need .NET or .NET Standard 2.1. They are not available on .NET Framework or .NET Standard 2.0.

## How to Use

<!-- A compelling example on how to use this package with code, as well as any specific guidelines for when to use the package -->

Sign data and verify the signature:

```csharp
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;

// A self-signed certificate keeps the example short. Use your own certificate instead.
using RSA key = RSA.Create(2048);
CertificateRequest request = new("CN=Example", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
using X509Certificate2 certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));

byte[] data = Encoding.UTF8.GetBytes("Hello, CMS!");

SignedCms signedCms = new(new ContentInfo(data));
signedCms.ComputeSignature(new CmsSigner(certificate));
byte[] encoded = signedCms.Encode();

SignedCms received = new();
received.Decode(encoded);

// Throws a CryptographicException if the signature is not valid.
// Pass false to validate the signer's certificate chain as well.
received.CheckSignature(verifySignatureOnly: true);

Console.WriteLine(Encoding.UTF8.GetString(received.ContentInfo.Content));
```

Encrypt data for the holder of a certificate, and decrypt it with the matching private key:

```csharp
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;

using RSA key = RSA.Create(2048);
CertificateRequest request = new("CN=Recipient", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
using X509Certificate2 certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));

byte[] data = Encoding.UTF8.GetBytes("For the recipient only");

// Encrypting needs only the recipient's public certificate.
EnvelopedCms envelopedCms = new(new ContentInfo(data));
envelopedCms.Encrypt(new CmsRecipient(certificate));
byte[] encoded = envelopedCms.Encode();

EnvelopedCms received = new();
received.Decode(encoded);
received.Decrypt(new X509Certificate2Collection(certificate));

Console.WriteLine(Encoding.UTF8.GetString(received.ContentInfo.Content));
```

CMS encryption does not show who sent the data or whether it was changed. Sign the data as well when that matters.

## Main Types

<!-- The main types provided in this library -->

The main types provided by this library are:

* `System.Security.Cryptography.Pkcs.SignedCms`
* `System.Security.Cryptography.Pkcs.CmsSigner`
* `System.Security.Cryptography.Pkcs.EnvelopedCms`
* `System.Security.Cryptography.Pkcs.CmsRecipient`
* `System.Security.Cryptography.Pkcs.Pkcs12Builder`
* `System.Security.Cryptography.Pkcs.Pkcs12Info`
* `System.Security.Cryptography.Pkcs.Pkcs8PrivateKeyInfo`
* `System.Security.Cryptography.Pkcs.Rfc3161TimestampRequest`
* `System.Security.Cryptography.Pkcs.Rfc3161TimestampToken`

## Additional Documentation

<!-- Links to further documentation. Remove conceptual documentation if not available for the library. -->

* [API documentation](https://learn.microsoft.com/dotnet/api/system.security.cryptography.pkcs)
* [RFC 5652: Cryptographic Message Syntax (CMS)](https://www.rfc-editor.org/rfc/rfc5652)

## Related Packages

<!-- The related packages associated with this package -->

* XML signatures and encryption: [System.Security.Cryptography.Xml](https://www.nuget.org/packages/System.Security.Cryptography.Xml/)
* CBOR signatures: [System.Security.Cryptography.Cose](https://www.nuget.org/packages/System.Security.Cryptography.Cose/)

## Feedback & Contributing

<!-- How to provide feedback on this package and contribute to it -->

System.Security.Cryptography.Pkcs is released as open source under the [MIT license](https://licenses.nuget.org/MIT). Bug reports and contributions are welcome at [the GitHub repository](https://github.com/dotnet/runtime).
