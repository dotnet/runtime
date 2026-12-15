// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import CryptoKit
import Foundation

struct HashBox {
    var value: any HashFunction
}

enum X25519Key {
    case privateKey(Curve25519.KeyAgreement.PrivateKey)
    case publicKey(Curve25519.KeyAgreement.PublicKey)

    func getPublic() -> Curve25519.KeyAgreement.PublicKey {
        switch self {
            case .privateKey(let key): return key.publicKey
            case .publicKey(let key): return key
        }
    }
}

@available(macOS 26.0, iOS 26.0, tvOS 26.0, macCatalyst 26.0, *)
enum MLKemKey {
    case privateKey(any KEMPrivateKey, Int32)
    case publicKey(any KEMPublicKey, Int32)

    func getPublic() -> any KEMPublicKey {
        switch self {
            case .privateKey(let key, _): return key.publicKey
            case .publicKey(let key, _): return key
        }
    }
}

protocol NonceProtocol {
    init<D>(data: D) throws where D : DataProtocol
}

protocol SealedBoxProtocol {
    associatedtype Nonce : NonceProtocol

    var ciphertext: Data { get }
    var tag: Data { get }

    init<C, T>(
        nonce: Nonce,
        ciphertext: C,
        tag: T
    ) throws where C : DataProtocol, T : DataProtocol
}

protocol AEADSymmetricAlgorithm {
    associatedtype SealedBox : SealedBoxProtocol

    static func seal<Plaintext>(_ plaintext: Plaintext, using key: SymmetricKey, nonce: SealedBox.Nonce?) throws -> SealedBox where Plaintext: DataProtocol
    static func seal<Plaintext, AuthenticatedData>(_ plaintext: Plaintext, using key: SymmetricKey, nonce: SealedBox.Nonce?, authenticating additionalData: AuthenticatedData) throws -> SealedBox where Plaintext: DataProtocol, AuthenticatedData: DataProtocol
    static func open<AuthenticatedData>(_ sealedBox: SealedBox, using key: SymmetricKey, authenticating additionalData: AuthenticatedData) throws -> Data where AuthenticatedData: DataProtocol
    static func open(_ sealedBox: SealedBox, using key: SymmetricKey) throws -> Data
}

extension AES.GCM.Nonce: NonceProtocol {}

extension AES.GCM.SealedBox: SealedBoxProtocol {
    typealias Nonce = AES.GCM.Nonce
}

extension AES.GCM: AEADSymmetricAlgorithm {}

extension ChaChaPoly.Nonce: NonceProtocol {}

extension ChaChaPoly.SealedBox: SealedBoxProtocol {
    typealias Nonce = ChaChaPoly.Nonce
}

extension ChaChaPoly: AEADSymmetricAlgorithm {}

private func allocatePointer<T>(to value: T) -> UnsafeMutableRawPointer {
    let pointer = UnsafeMutablePointer<T>.allocate(capacity: 1)
    pointer.initialize(to: value)
    return UnsafeMutableRawPointer(pointer)
}

private func deallocatePointer<T>(_ pointer: UnsafeMutableRawPointer, to type: T.Type) {
    let typedPointer = pointer.assumingMemoryBound(to: type)
    typedPointer.deinitialize(count: 1)
    typedPointer.deallocate()
}

func encrypt<Algorithm>(
    _ algorithm: Algorithm.Type,
    key: UnsafeBufferPointer<UInt8>,
    nonceData: UnsafeBufferPointer<UInt8>,
    plaintext: UnsafeBufferPointer<UInt8>,
    cipherText: UnsafeMutableBufferPointer<UInt8>,
    tag: UnsafeMutableBufferPointer<UInt8>,
    aad: UnsafeBufferPointer<UInt8>) throws where Algorithm: AEADSymmetricAlgorithm {

    let symmetricKey = SymmetricKey(data: key)

    let nonce = try Algorithm.SealedBox.Nonce(data: nonceData)

    let result: Algorithm.SealedBox

    if aad.isEmpty {
        result = try Algorithm.seal(plaintext, using: symmetricKey, nonce: nonce)
    } else {
        result = try Algorithm.seal(plaintext, using: symmetricKey, nonce: nonce, authenticating: aad)
    }

    // Data.copyBytes did not correctly handle slices before the 26 releases.
    // See https://github.com/swiftlang/swift-foundation/issues/638.
    if #available(macOS 26.0, iOS 26.0, tvOS 26.0, macCatalyst 26.0, *) {
        _ = result.ciphertext.copyBytes(to: cipherText)
        _ = result.tag.copyBytes(to: tag)
    } else {
        _ = Data(result.ciphertext).copyBytes(to: cipherText)
        _ = Data(result.tag).copyBytes(to: tag)
    }
}

func decrypt<Algorithm>(
    _ algorithm: Algorithm.Type,
    key: UnsafeBufferPointer<UInt8>,
    nonceData: UnsafeBufferPointer<UInt8>,
    cipherText: UnsafeBufferPointer<UInt8>,
    tag: UnsafeBufferPointer<UInt8>,
    plaintext: UnsafeMutableBufferPointer<UInt8>,
    aad: UnsafeBufferPointer<UInt8>) throws where Algorithm: AEADSymmetricAlgorithm {

    let symmetricKey = SymmetricKey(data: key)

    let nonce = try Algorithm.SealedBox.Nonce(data: nonceData)

    let sealedBox = try Algorithm.SealedBox(nonce: nonce, ciphertext: cipherText, tag: tag)

    let result: Data

    if aad.isEmpty {
        result = try Algorithm.open(sealedBox, using: symmetricKey)
    } else {
        result = try Algorithm.open(sealedBox, using: symmetricKey, authenticating: aad)
    }

    _ = result.copyBytes(to: plaintext)
}

@_silgen_name("AppleCryptoNative_ChaCha20Poly1305Encrypt")
public func AppleCryptoNative_ChaCha20Poly1305Encrypt(
    key: UnsafeBufferPointer<UInt8>,
    nonceData: UnsafeBufferPointer<UInt8>,
    plaintext: UnsafeBufferPointer<UInt8>,
    cipherText: UnsafeMutableBufferPointer<UInt8>,
    tag: UnsafeMutableBufferPointer<UInt8>,
    aad: UnsafeBufferPointer<UInt8>
) throws {
    return try encrypt(
        ChaChaPoly.self,
        key: key,
        nonceData: nonceData,
        plaintext: plaintext,
        cipherText: cipherText,
        tag: tag,
        aad: aad)
}

@_silgen_name("AppleCryptoNative_ChaCha20Poly1305Decrypt")
public func AppleCryptoNative_ChaCha20Poly1305Decrypt(
    key: UnsafeBufferPointer<UInt8>,
    nonceData: UnsafeBufferPointer<UInt8>,
    cipherText: UnsafeBufferPointer<UInt8>,
    tag: UnsafeBufferPointer<UInt8>,
    plaintext: UnsafeMutableBufferPointer<UInt8>,
    aad: UnsafeBufferPointer<UInt8>
) throws {
    return try decrypt(
        ChaChaPoly.self,
        key: key,
        nonceData: nonceData,
        cipherText: cipherText,
        tag: tag,
        plaintext: plaintext,
        aad: aad);
}

@_silgen_name("AppleCryptoNative_AesGcmEncrypt")
public func AppleCryptoNative_AesGcmEncrypt(
    key: UnsafeBufferPointer<UInt8>,
    nonceData: UnsafeBufferPointer<UInt8>,
    plaintext: UnsafeBufferPointer<UInt8>,
    cipherText: UnsafeMutableBufferPointer<UInt8>,
    tag: UnsafeMutableBufferPointer<UInt8>,
    aad: UnsafeBufferPointer<UInt8>
) throws {
    return try encrypt(
        AES.GCM.self,
        key: key,
        nonceData: nonceData,
        plaintext: plaintext,
        cipherText: cipherText,
        tag: tag,
        aad: aad)
}

@_silgen_name("AppleCryptoNative_AesGcmDecrypt")
public func AppleCryptoNative_AesGcmDecrypt(
    key: UnsafeBufferPointer<UInt8>,
    nonceData: UnsafeBufferPointer<UInt8>,
    cipherText: UnsafeBufferPointer<UInt8>,
    tag: UnsafeBufferPointer<UInt8>,
    plaintext: UnsafeMutableBufferPointer<UInt8>,
    aad: UnsafeBufferPointer<UInt8>
) throws {
    return try decrypt(
        AES.GCM.self,
        key: key,
        nonceData: nonceData,
        cipherText: cipherText,
        tag: tag,
        plaintext: plaintext,
        aad: aad);
}

@_silgen_name("AppleCryptoNative_AesKeyWrapEncrypt")
@available(macOS 12.0, iOS 15.0, tvOS 15.0, macCatalyst 15.0, *)
public func AppleCryptoNative_AesKeyWrapEncrypt(
    key: UnsafeBufferPointer<UInt8>,
    plaintext: UnsafeBufferPointer<UInt8>,
    ciphertext: UnsafeMutableBufferPointer<UInt8>
) throws -> Int32 {
    let result = try AES.KeyWrap.wrap(
        SymmetricKey(data: plaintext),
        using: SymmetricKey(data: key))

    return Int32(result.copyBytes(to: ciphertext))
}

@_silgen_name("AppleCryptoNative_AesKeyWrapDecrypt")
@available(macOS 12.0, iOS 15.0, tvOS 15.0, macCatalyst 15.0, *)
public func AppleCryptoNative_AesKeyWrapDecrypt(
    key: UnsafeBufferPointer<UInt8>,
    ciphertext: UnsafeBufferPointer<UInt8>,
    plaintext: UnsafeMutableBufferPointer<UInt8>
) throws -> Int32 {
    let result = try AES.KeyWrap.unwrap(
        ciphertext,
        using: SymmetricKey(data: key))

    return result.withUnsafeBytes {
        Int32($0.copyBytes(to: plaintext))
    }
}

@_silgen_name("AppleCryptoNative_IsAuthenticationFailure")
public func AppleCryptoNative_IsAuthenticationFailure(error: Error) -> Bool {
    if let error = error as? CryptoKitError {
        switch error {
        case .authenticationFailure:
            return true
        default:
            return false
        }
    }
    return false
}

// Must remain in sync with PAL_HashAlgorithm from managed side.
enum PAL_HashAlgorithm: Int32 {
    case unknown = 0
    case md5 = 1
    case sha1 = 2
    case sha256 = 3
    case sha384 = 4
    case sha512 = 5
}

enum HKDFError: Error {
    case unknownHashAlgorithm
}

@_silgen_name("AppleCryptoNative_HKDFExpand")
@available(iOS 14, tvOS 14, *)
public func AppleCryptoNative_HKDFExpand(
    hashAlgorithm: Int32,
    prkPtr: UnsafeMutableRawPointer,
    prkLength: Int32,
    infoPtr: UnsafeMutableRawPointer,
    infoLength: Int32,
    destinationPtr: UnsafeMutablePointer<UInt8>,
    destinationLength: Int32) -> Int32 {

    let prk = Data(bytesNoCopy: prkPtr, count: Int(prkLength), deallocator: Data.Deallocator.none)
    let info = Data(bytesNoCopy: infoPtr, count: Int(infoLength), deallocator: Data.Deallocator.none)
    let destinationLengthInt = Int(destinationLength)

    guard let algorithm = PAL_HashAlgorithm(rawValue: hashAlgorithm) else {
        return -2
    }

    let keyFactory : () throws -> ContiguousBytes = {
        switch algorithm {
            case .unknown:
                throw HKDFError.unknownHashAlgorithm
            case .md5:
                return HKDF<Insecure.MD5>.expand(pseudoRandomKey: prk, info: info, outputByteCount: destinationLengthInt)
            case .sha1:
                return HKDF<Insecure.SHA1>.expand(pseudoRandomKey: prk, info: info, outputByteCount: destinationLengthInt)
            case .sha256:
                return HKDF<SHA256>.expand(pseudoRandomKey: prk, info: info, outputByteCount: destinationLengthInt)
            case .sha384:
                return HKDF<SHA384>.expand(pseudoRandomKey: prk, info: info, outputByteCount: destinationLengthInt)
            case .sha512:
                return HKDF<SHA512>.expand(pseudoRandomKey: prk, info: info, outputByteCount: destinationLengthInt)
        }
    }

    guard let key = try? keyFactory() else {
        return -1
    }

    return key.withUnsafeBytes { keyBytes in
        let destination = UnsafeMutableRawBufferPointer(start: destinationPtr, count: destinationLengthInt)
        return Int32(keyBytes.copyBytes(to: destination))
    }
}

@_silgen_name("AppleCryptoNative_HKDFExtract")
@available(iOS 14, tvOS 14, *)
public func AppleCryptoNative_HKDFExtract(
    hashAlgorithm: Int32,
    ikmPtr: UnsafeMutableRawPointer,
    ikmLength: Int32,
    saltPtr: UnsafeMutableRawPointer,
    saltLength: Int32,
    destinationPtr: UnsafeMutablePointer<UInt8>,
    destinationLength: Int32) -> Int32 {

    let ikm = Data(bytesNoCopy: ikmPtr, count: Int(ikmLength), deallocator: Data.Deallocator.none)
    let salt = Data(bytesNoCopy: saltPtr, count: Int(saltLength), deallocator: Data.Deallocator.none)
    let destinationLengthInt = Int(destinationLength)
    let key = SymmetricKey(data: ikm)

    guard let algorithm = PAL_HashAlgorithm(rawValue: hashAlgorithm) else {
        return -2
    }

    let prkFactory : () throws -> ContiguousBytes  = {
        switch algorithm {
            case .unknown:
                throw HKDFError.unknownHashAlgorithm
            case .md5:
                return HKDF<Insecure.MD5>.extract(inputKeyMaterial: key, salt: salt)
            case .sha1:
                return HKDF<Insecure.SHA1>.extract(inputKeyMaterial: key, salt: salt)
            case .sha256:
                return HKDF<SHA256>.extract(inputKeyMaterial: key, salt: salt)
            case .sha384:
                return HKDF<SHA384>.extract(inputKeyMaterial: key, salt: salt)
            case .sha512:
                return HKDF<SHA512>.extract(inputKeyMaterial: key, salt: salt)
        }
    }

    guard let prk = try? prkFactory() else {
        return -1
    }

    return prk.withUnsafeBytes { prkBytes in
        let destination = UnsafeMutableRawBufferPointer(start: destinationPtr, count: destinationLengthInt)
        return Int32(prkBytes.copyBytes(to: destination))
    }
}

@_silgen_name("AppleCryptoNative_HKDFDeriveKey")
@available(iOS 14, tvOS 14, *)
public func AppleCryptoNative_HKDFDeriveKey(
    hashAlgorithm: Int32,
    ikmPtr: UnsafeMutableRawPointer,
    ikmLength: Int32,
    saltPtr: UnsafeMutableRawPointer,
    saltLength: Int32,
    infoPtr: UnsafeMutableRawPointer,
    infoLength: Int32,
    destinationPtr: UnsafeMutablePointer<UInt8>,
    destinationLength: Int32) -> Int32 {

    let ikm = Data(bytesNoCopy: ikmPtr, count: Int(ikmLength), deallocator: Data.Deallocator.none)
    let salt = Data(bytesNoCopy: saltPtr, count: Int(saltLength), deallocator: Data.Deallocator.none)
    let info = Data(bytesNoCopy: infoPtr, count: Int(infoLength), deallocator: Data.Deallocator.none)
    let destinationLengthInt = Int(destinationLength)
    let key = SymmetricKey(data: ikm)

    guard let algorithm = PAL_HashAlgorithm(rawValue: hashAlgorithm) else {
        return -2
    }

    let derivedKeyFactory : () throws -> ContiguousBytes = {
        switch algorithm {
            case .unknown:
                throw HKDFError.unknownHashAlgorithm
            case .md5:
                return HKDF<Insecure.MD5>.deriveKey(inputKeyMaterial: key, salt: salt, info: info, outputByteCount: destinationLengthInt)
            case .sha1:
                return HKDF<Insecure.SHA1>.deriveKey(inputKeyMaterial: key, salt: salt, info: info, outputByteCount: destinationLengthInt)
            case .sha256:
                return HKDF<SHA256>.deriveKey(inputKeyMaterial: key, salt: salt, info: info, outputByteCount: destinationLengthInt)
            case .sha384:
                return HKDF<SHA384>.deriveKey(inputKeyMaterial: key, salt: salt, info: info, outputByteCount: destinationLengthInt)
            case .sha512:
                return HKDF<SHA512>.deriveKey(inputKeyMaterial: key, salt: salt, info: info, outputByteCount: destinationLengthInt)
        }
    }

    guard let derivedKey = try? derivedKeyFactory() else {
        return -1
    }

    return derivedKey.withUnsafeBytes { keyBytes in
        let destination = UnsafeMutableRawBufferPointer(start: destinationPtr, count: destinationLengthInt)
        return Int32(keyBytes.copyBytes(to: destination))
    }
}

@_silgen_name("AppleCryptoNative_DigestOneShot")
public func AppleCryptoNative_DigestOneShot(
    algorithm: Int32,
    pbData: UnsafeMutableRawPointer?,
    cbData: Int32,
    pbOutput: UnsafeMutablePointer<UInt8>?,
    cbOutput: Int32,
    cbDigest: UnsafeMutablePointer<Int32>?) -> Int32 {

    guard let cbDigest, let pbOutput, let hashAlgorithm = PAL_HashAlgorithm(rawValue: algorithm) else {
        return -1
    }

    let data: Data

    if let ptr = pbData, cbData > 0 {
        data = Data(bytesNoCopy: ptr, count: Int(cbData), deallocator: .none)
    } else {
        data = Data()
    }

    let destination = UnsafeMutableRawBufferPointer(start: pbOutput, count: Int(cbOutput))

    switch hashAlgorithm {
        case .md5:
            let written = Insecure.MD5.hash(data: data).withUnsafeBytes { digest in return digest.copyBytes(to: destination) }
            cbDigest.pointee = Int32(Insecure.MD5.byteCount)
            return written != Insecure.MD5.byteCount ? -1 : 1
        case .sha1:
            let written = Insecure.SHA1.hash(data: data).withUnsafeBytes { digest in return digest.copyBytes(to: destination) }
            cbDigest.pointee = Int32(Insecure.SHA1.byteCount)
            return written != Insecure.SHA1.byteCount ? -1 : 1
        case .sha256:
            let written = SHA256.hash(data: data).withUnsafeBytes { digest in return digest.copyBytes(to: destination) }
            cbDigest.pointee = Int32(SHA256.byteCount)
            return written != SHA256.byteCount ? -1 : 1
        case .sha384:
            let written = SHA384.hash(data: data).withUnsafeBytes { digest in return digest.copyBytes(to: destination) }
            cbDigest.pointee = Int32(SHA384.byteCount)
            return written != SHA384.byteCount ? -1 : 1
        case .sha512:
            let written = SHA512.hash(data: data).withUnsafeBytes { digest in return digest.copyBytes(to: destination) }
            cbDigest.pointee = Int32(SHA512.byteCount)
            return written != SHA512.byteCount ? -1 : 1
        default:
            cbDigest.pointee = 0
            return -1
    }
}

@_silgen_name("AppleCryptoNative_DigestCreate")
public func AppleCryptoNative_DigestCreate(algorithm: Int32, pcbDigest: UnsafeMutablePointer<Int32>?) -> UnsafeMutableRawPointer? {
    guard let pcbDigest, let hashAlgorithm = PAL_HashAlgorithm(rawValue: algorithm) else {
        return nil
    }

    switch hashAlgorithm {
        case .md5:
            pcbDigest.pointee = Int32(Insecure.MD5.byteCount)
            return allocatePointer(to: HashBox(value: Insecure.MD5()))
        case .sha1:
            pcbDigest.pointee = Int32(Insecure.SHA1.byteCount)
            return allocatePointer(to: HashBox(value: Insecure.SHA1()))
        case .sha256:
            pcbDigest.pointee = Int32(SHA256.byteCount)
            return allocatePointer(to: HashBox(value: SHA256()))
        case .sha384:
            pcbDigest.pointee = Int32(SHA384.byteCount)
            return allocatePointer(to: HashBox(value: SHA384()))
        case .sha512:
            pcbDigest.pointee = Int32(SHA512.byteCount)
            return allocatePointer(to: HashBox(value: SHA512()))
        default:
            pcbDigest.pointee = 0
            return nil
    }
}

@_silgen_name("AppleCryptoNative_DigestUpdate")
public func AppleCryptoNative_DigestUpdate(ctx: UnsafeMutableRawPointer?, pBuf: UnsafeMutableRawPointer?, cBuf: Int32) -> Int32 {
    if cBuf == 0 {
        return 1
    }

    guard let ctx, let pBuf, cBuf >= 0 else {
        return -1
    }

    let box = ctx.assumingMemoryBound(to: HashBox.self)
    let source = Data(bytesNoCopy: pBuf, count: Int(cBuf), deallocator: Data.Deallocator.none)
    var hash = box.pointee.value
    hash.update(data: source)
    box.pointee.value = hash
    return 1
}

@_silgen_name("AppleCryptoNative_DigestReset")
public func AppleCryptoNative_DigestReset(ctx: UnsafeMutableRawPointer?) -> Int32 {
    guard let ctx else {
        return -1
    }

    let box = ctx.assumingMemoryBound(to: HashBox.self)

    switch box.pointee.value {
        case is Insecure.MD5:
            box.pointee.value = Insecure.MD5()
            return 1
        case is Insecure.SHA1:
            box.pointee.value = Insecure.SHA1()
            return 1
        case is SHA256:
            box.pointee.value = SHA256()
            return 1
        case is SHA384:
            box.pointee.value = SHA384()
            return 1
        case is SHA512:
            box.pointee.value = SHA512()
            return 1
        default:
            return -2
    }
}

@_silgen_name("AppleCryptoNative_DigestFinal")
public func AppleCryptoNative_DigestFinal(ctx: UnsafeMutableRawPointer?, pOutput: UnsafeMutablePointer<UInt8>?, cbOutput: Int32) -> Int32 {
    guard let ctx, let pOutput else {
        return -1
    }

    let box = ctx.assumingMemoryBound(to: HashBox.self)
    let destination = UnsafeMutableRawBufferPointer(start: pOutput, count: Int(cbOutput))

    let hash = box.pointee.value.finalize()
    let copied = hash.withUnsafeBytes { digest in
        return digest.copyBytes(to: destination) == digest.count
    }

    if (!copied) {
        return -1
    }

    return AppleCryptoNative_DigestReset(ctx: ctx)
}

@_silgen_name("AppleCryptoNative_DigestFree")
public func AppleCryptoNative_DigestFree(ptr: UnsafeMutableRawPointer?) {
    if let ptr {
        deallocatePointer(ptr, to: HashBox.self)
    }
}

@_silgen_name("AppleCryptoNative_DigestClone")
public func AppleCryptoNative_DigestClone(ctx: UnsafeMutableRawPointer?) -> UnsafeMutableRawPointer? {
    guard let ctx else {
        return nil
    }

    let box = ctx.assumingMemoryBound(to: HashBox.self)
    let digest = box.pointee.value
    let clone = digest
    return allocatePointer(to: HashBox(value: clone))
}

@_silgen_name("AppleCryptoNative_DigestCurrent")
public func AppleCryptoNative_DigestCurrent(ctx: UnsafeMutableRawPointer?, pOutput: UnsafeMutablePointer<UInt8>?, cbOutput: Int32) -> Int32 {
    guard let ctx, let pOutput else {
        return -1
    }

    let box = ctx.assumingMemoryBound(to: HashBox.self)
    let destination = UnsafeMutableRawBufferPointer(start: pOutput, count: Int(cbOutput))
    let unboxed = box.pointee.value
    let clone = unboxed
    let hash = clone.finalize()
    let copied = hash.withUnsafeBytes { digest in
        return digest.copyBytes(to: destination) == digest.count
    }

    if (!copied) {
        return -1
    }

    return 1
}

@_silgen_name("AppleCryptoNative_EccExportPublicKeyFromPrivateKey")
public func AppleCryptoNative_EccExportPublicKeyFromPrivateKey(
    keySizeInBits: Int32,
    privateKey: UnsafeBufferPointer<UInt8>,
    destination: UnsafeMutableBufferPointer<UInt8>) -> Int32 {
    guard !privateKey.isEmpty, !destination.isEmpty else {
        return -1
    }

    // The purpose of this method is to take an EC private scalar D and compute the public value, Q. For this
    // limited purpose it doesn't matter if we use KeyAgreement or Signing because the result will be the same.
    // This implementation just uses KeyAgreement.
    let publicKey: Data

    switch keySizeInBits {
        case 256:
            guard let key = try? P256.KeyAgreement.PrivateKey(rawRepresentation: privateKey) else {
                return 0
            }
            publicKey = key.publicKey.x963Representation
        case 384:
            guard let key = try? P384.KeyAgreement.PrivateKey(rawRepresentation: privateKey) else {
                return 0
            }
            publicKey = key.publicKey.x963Representation
        case 521:
            guard let key = try? P521.KeyAgreement.PrivateKey(rawRepresentation: privateKey) else {
                return 0
            }
            publicKey = key.publicKey.x963Representation
        default:
            return -1
    }

    guard publicKey.count == destination.count else {
        return -1
    }

    let copied = publicKey.copyBytes(to: destination) == publicKey.count

    return copied ? 1 : -1
}

// Return values:
//   1: success
//   0: key agreement failed (e.g. peer is a low-order point and the shared
//      secret would be all-zero; CryptoKit raises an error)
//  -1: invalid arguments or unexpected error
private func deriveRawSecretAgreement(
    key: Curve25519.KeyAgreement.PrivateKey,
    peerKey: Curve25519.KeyAgreement.PublicKey,
    pOutput: UnsafeMutablePointer<UInt8>,
    cbOutput: Int32) -> Int32 {
    let destination = UnsafeMutableRawBufferPointer(start: pOutput, count: Int(cbOutput))

    guard let sharedSecret = try? key.sharedSecretFromKeyAgreement(with: peerKey) else {
        return 0
    }

    let copied = sharedSecret.withUnsafeBytes { rawSecret in
        return rawSecret.copyBytes(to: destination) == rawSecret.count
    }

    if (!copied) {
        return -1
    }

    return 1
}

@_silgen_name("AppleCryptoNative_MLKemFreeKey")
public func AppleCryptoNative_MLKemFreeKey(ptr: UnsafeMutableRawPointer?) {
    if #available(macOS 26.0, iOS 26.0, tvOS 26.0, macCatalyst 26.0, *), let ptr {
        deallocatePointer(ptr, to: MLKemKey.self)
    }
}

@_silgen_name("AppleCryptoNative_MLKemGenerateKey")
public func AppleCryptoNative_MLKemGenerateKey(parameterSet: Int32) -> UnsafeMutableRawPointer? {
    guard #available(macOS 26.0, iOS 26.0, tvOS 26.0, macCatalyst 26.0, *) else {
        return nil
    }

    switch parameterSet {
        case 768:
            guard let key = try? MLKEM768.PrivateKey() else {
                return nil
            }
            return allocatePointer(to: MLKemKey.privateKey(key, parameterSet))
        case 1024:
            guard let key = try? MLKEM1024.PrivateKey() else {
                return nil
            }
            return allocatePointer(to: MLKemKey.privateKey(key, parameterSet))
        default:
            return nil
    }
}

@_silgen_name("AppleCryptoNative_MLKemImportPrivateSeed")
public func AppleCryptoNative_MLKemImportPrivateSeed(parameterSet: Int32, seed: UnsafeBufferPointer<UInt8>) -> UnsafeMutableRawPointer? {
    guard #available(macOS 26.0, iOS 26.0, tvOS 26.0, macCatalyst 26.0, *) else {
        return nil
    }

    switch parameterSet {
        case 768:
            guard let key = try? MLKEM768.PrivateKey(seedRepresentation: seed, publicKey: nil) else {
                return nil
            }
            return allocatePointer(to: MLKemKey.privateKey(key, parameterSet))
        case 1024:
            guard let key = try? MLKEM1024.PrivateKey(seedRepresentation: seed, publicKey: nil) else {
                return nil
            }
            return allocatePointer(to: MLKemKey.privateKey(key, parameterSet))
        default:
            return nil
    }
}

@_silgen_name("AppleCryptoNative_MLKemImportEncapsulationKey")
public func AppleCryptoNative_MLKemImportEncapsulationKey(
    parameterSet: Int32,
    encapsulationKey: UnsafeBufferPointer<UInt8>
) -> UnsafeMutableRawPointer? {
    guard #available(macOS 26.0, iOS 26.0, tvOS 26.0, macCatalyst 26.0, *) else {
        return nil
    }

    switch parameterSet {
        case 768:
            guard let key = try? MLKEM768.PublicKey(rawRepresentation: encapsulationKey) else {
                return nil
            }
            return allocatePointer(to: MLKemKey.publicKey(key, parameterSet))
        case 1024:
            guard let key = try? MLKEM1024.PublicKey(rawRepresentation: encapsulationKey) else {
                return nil
            }
            return allocatePointer(to: MLKemKey.publicKey(key, parameterSet))
        default:
            return nil
    }
}

@_silgen_name("AppleCryptoNative_MLKemExportPrivateSeed")
public func AppleCryptoNative_MLKemExportPrivateSeed(
    keyPtr: UnsafeRawPointer?,
    seed: UnsafeMutableBufferPointer<UInt8>
) -> Int32 {
    guard #available(macOS 26.0, iOS 26.0, tvOS 26.0, macCatalyst 26.0, *), let keyPtr else {
        return -1
    }

    guard case .privateKey(let key, _) = keyPtr.assumingMemoryBound(to: MLKemKey.self).pointee else {
        return -1
    }

    switch key {
        case let key as MLKEM768.PrivateKey:
            return Int32(key.seedRepresentation.copyBytes(to: seed))
        case let key as MLKEM1024.PrivateKey:
            return Int32(key.seedRepresentation.copyBytes(to: seed))
        default:
            return -1
    }
}

@_silgen_name("AppleCryptoNative_MLKemExportEncapsulationKey")
public func AppleCryptoNative_MLKemExportEncapsulationKey(
    keyPtr: UnsafeRawPointer?,
    encapsulationKey: UnsafeMutableBufferPointer<UInt8>
) -> Int32 {
    guard #available(macOS 26.0, iOS 26.0, tvOS 26.0, macCatalyst 26.0, *), let keyPtr else {
        return -1
    }

    let key = keyPtr.assumingMemoryBound(to: MLKemKey.self).pointee.getPublic()

    switch key {
        case let key as MLKEM768.PublicKey:
            return Int32(key.rawRepresentation.copyBytes(to: encapsulationKey))
        case let key as MLKEM1024.PublicKey:
            return Int32(key.rawRepresentation.copyBytes(to: encapsulationKey))
        default:
            return -1
    }
}

@_silgen_name("AppleCryptoNative_MLKemEncapsulate")
public func AppleCryptoNative_MLKemEncapsulate(
    keyPtr: UnsafeRawPointer?,
    ciphertext: UnsafeMutableBufferPointer<UInt8>,
    sharedSecret: UnsafeMutableBufferPointer<UInt8>
) -> Int32 {
    guard #available(macOS 26.0, iOS 26.0, tvOS 26.0, macCatalyst 26.0, *), let keyPtr else {
        return -1
    }

    let key = keyPtr.assumingMemoryBound(to: MLKemKey.self).pointee.getPublic()

    guard let result = try? key.encapsulate(), result.encapsulated.count == ciphertext.count else {
        return -1
    }

    let ciphertextWritten = result.encapsulated.copyBytes(to: ciphertext)
    let secretCopied = result.sharedSecret.withUnsafeBytes { secret in
        return secret.count == sharedSecret.count && secret.copyBytes(to: sharedSecret) == sharedSecret.count
    }

    return ciphertextWritten == ciphertext.count && secretCopied ? 1 : -1
}

@_silgen_name("AppleCryptoNative_MLKemDecapsulate")
public func AppleCryptoNative_MLKemDecapsulate(
    keyPtr: UnsafeRawPointer?,
    ciphertext: UnsafeBufferPointer<UInt8>,
    sharedSecret: UnsafeMutableBufferPointer<UInt8>
) -> Int32 {
    guard #available(macOS 26.0, iOS 26.0, tvOS 26.0, macCatalyst 26.0, *), let keyPtr else {
        return -1
    }

    guard case .privateKey(let key, _) = keyPtr.assumingMemoryBound(to: MLKemKey.self).pointee else {
        return -1
    }

    let result: SymmetricKey?

    switch key {
        case let key as MLKEM768.PrivateKey:
            result = try? key.decapsulate(ciphertext)
        case let key as MLKEM1024.PrivateKey:
            result = try? key.decapsulate(ciphertext)
        default:
            return -1
    }

    guard let result else {
        return -1
    }

    return result.withUnsafeBytes { secret in
        guard secret.count == sharedSecret.count else {
            return -1
        }

        return Int32(secret.copyBytes(to: sharedSecret))
    }
}

@_silgen_name("AppleCryptoNative_X25519DeriveRawSecretAgreement")
public func AppleCryptoNative_X25519DeriveRawSecretAgreement(
    keyPtr: UnsafeMutableRawPointer?,
    peerKeyPtr: UnsafeMutableRawPointer?,
    pOutput: UnsafeMutablePointer<UInt8>?,
    cbOutput: Int32) -> Int32 {
    guard let keyPtr, let peerKeyPtr, let pOutput else {
        return -1
    }

    let keyBox = keyPtr.assumingMemoryBound(to: X25519Key.self)
    let peerBox = peerKeyPtr.assumingMemoryBound(to: X25519Key.self)

    guard case .privateKey(let key) = keyBox.pointee else {
        return -1
    }

    let peerKey = peerBox.pointee.getPublic()
    return deriveRawSecretAgreement(key: key, peerKey: peerKey, pOutput: pOutput, cbOutput: cbOutput)
}

@_silgen_name("AppleCryptoNative_X25519DeriveRawSecretAgreementWithBytes")
public func AppleCryptoNative_X25519DeriveRawSecretAgreementWithBytes(
    keyPtr: UnsafeMutableRawPointer?,
    peerKeyPtr: UnsafeMutableRawPointer?,
    cbPeerKey: Int32,
    pOutput: UnsafeMutablePointer<UInt8>?,
    cbOutput: Int32) -> Int32 {
    guard let keyPtr, let peerKeyPtr, let pOutput else {
        return -1
    }

    let keyBox = keyPtr.assumingMemoryBound(to: X25519Key.self)

    guard case .privateKey(let key) = keyBox.pointee else {
        return -1
    }

    let source = Data(bytesNoCopy: peerKeyPtr, count: Int(cbPeerKey), deallocator: Data.Deallocator.none)

    guard let peerKey = try? Curve25519.KeyAgreement.PublicKey.init(rawRepresentation: source) else {
        return -1
    }

    return deriveRawSecretAgreement(key: key, peerKey: peerKey, pOutput: pOutput, cbOutput: cbOutput)
}

@_silgen_name("AppleCryptoNative_X25519FreeKey")
public func AppleCryptoNative_X25519FreeKey(ptr: UnsafeMutableRawPointer?) {
    if let ptr {
        deallocatePointer(ptr, to: X25519Key.self)
    }
}

@_silgen_name("AppleCryptoNative_X25519ExportPrivateKey")
public func AppleCryptoNative_X25519ExportPrivateKey(
    keyPtr: UnsafeMutableRawPointer?,
    pOutput: UnsafeMutablePointer<UInt8>?,
    cbOutput: Int32) -> Int32 {
    guard let keyPtr, let pOutput else {
        return -1
    }

    let box = keyPtr.assumingMemoryBound(to: X25519Key.self)

    guard case .privateKey(let key) = box.pointee else {
        return -1
    }

    let destination = UnsafeMutableRawBufferPointer(start: pOutput, count: Int(cbOutput))
    let copied = key.rawRepresentation.withUnsafeBytes { privateKey in
        return privateKey.copyBytes(to: destination) == privateKey.count
    }

    if (!copied) {
        return -1
    }

    return 1
}

@_silgen_name("AppleCryptoNative_X25519ExportPublicKey")
public func AppleCryptoNative_X25519ExportPublicKey(
    keyPtr: UnsafeMutableRawPointer?,
    pOutput: UnsafeMutablePointer<UInt8>?,
    cbOutput: Int32) -> Int32 {
    guard let keyPtr, let pOutput else {
        return -1
    }

    let box = keyPtr.assumingMemoryBound(to: X25519Key.self)
    let key = box.pointee.getPublic()
    let destination = UnsafeMutableRawBufferPointer(start: pOutput, count: Int(cbOutput))

    let copied = key.rawRepresentation.withUnsafeBytes { pubKey in
        return pubKey.copyBytes(to: destination) == pubKey.count
    }

    if (!copied) {
        return -1
    }

    return 1
}

@_silgen_name("AppleCryptoNative_X25519GenerateKey")
public func AppleCryptoNative_X25519GenerateKey() -> UnsafeMutableRawPointer? {
    let key = Curve25519.KeyAgreement.PrivateKey.init()
    return allocatePointer(to: X25519Key.privateKey(key))
}

@_silgen_name("AppleCryptoNative_X25519ImportPrivateKey")
public func AppleCryptoNative_X25519ImportPrivateKey(pKey: UnsafeMutableRawPointer?, cbKey: Int32) -> UnsafeMutableRawPointer? {
    guard let pKey else {
        return nil
    }

    let source = Data(bytesNoCopy: pKey, count: Int(cbKey), deallocator: Data.Deallocator.none)

    guard let key = try? Curve25519.KeyAgreement.PrivateKey.init(rawRepresentation: source) else {
        return nil
    }

    return allocatePointer(to: X25519Key.privateKey(key))
}

@_silgen_name("AppleCryptoNative_X25519ImportPublicKey")
public func AppleCryptoNative_X25519ImportPublicKey(pKey: UnsafeMutableRawPointer?, cbKey: Int32) -> UnsafeMutableRawPointer? {
    guard let pKey else {
        return nil
    }

    let source = Data(bytesNoCopy: pKey, count: Int(cbKey), deallocator: Data.Deallocator.none)

    guard let key = try? Curve25519.KeyAgreement.PublicKey.init(rawRepresentation: source) else {
        return nil
    }

    return allocatePointer(to: X25519Key.publicKey(key))
}
