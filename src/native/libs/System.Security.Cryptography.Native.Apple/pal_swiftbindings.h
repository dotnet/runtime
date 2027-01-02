// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#pragma once

#include "pal_types.h"
#include "pal_compiler.h"

EXTERN_C void* AppleCryptoNative_ChaCha20Poly1305Encrypt;
EXTERN_C void* AppleCryptoNative_ChaCha20Poly1305Decrypt;
EXTERN_C void* AppleCryptoNative_AesGcmEncrypt;
EXTERN_C void* AppleCryptoNative_AesGcmDecrypt;
EXTERN_C void* AppleCryptoNative_AesKeyWrapEncrypt;
EXTERN_C void* AppleCryptoNative_AesKeyWrapDecrypt;
EXTERN_C void* AppleCryptoNative_IsAuthenticationFailure;

EXTERN_C void* AppleCryptoNative_EccExportPublicKeyFromPrivateKey;

EXTERN_C void* AppleCryptoNative_HKDFDeriveKey;
EXTERN_C void* AppleCryptoNative_HKDFExpand;
EXTERN_C void* AppleCryptoNative_HKDFExtract;

EXTERN_C void* AppleCryptoNative_DigestFree;
EXTERN_C void* AppleCryptoNative_DigestCreate;
EXTERN_C void* AppleCryptoNative_DigestUpdate;
EXTERN_C void* AppleCryptoNative_DigestFinal;
EXTERN_C void* AppleCryptoNative_DigestCurrent;
EXTERN_C void* AppleCryptoNative_DigestOneShot;
EXTERN_C void* AppleCryptoNative_DigestReset;
EXTERN_C void* AppleCryptoNative_DigestClone;

EXTERN_C void* AppleCryptoNative_MLKemDecapsulate;
EXTERN_C void* AppleCryptoNative_MLKemEncapsulate;
EXTERN_C void* AppleCryptoNative_MLKemExportEncapsulationKey;
EXTERN_C void* AppleCryptoNative_MLKemExportPrivateSeed;
EXTERN_C void* AppleCryptoNative_MLKemFreeKey;
EXTERN_C void* AppleCryptoNative_MLKemGenerateKey;
EXTERN_C void* AppleCryptoNative_MLKemImportEncapsulationKey;
EXTERN_C void* AppleCryptoNative_MLKemImportPrivateSeed;

EXTERN_C void* AppleCryptoNative_X25519DeriveRawSecretAgreement;
EXTERN_C void* AppleCryptoNative_X25519DeriveRawSecretAgreementWithBytes;
EXTERN_C void* AppleCryptoNative_X25519ExportPrivateKey;
EXTERN_C void* AppleCryptoNative_X25519ExportPublicKey;
EXTERN_C void* AppleCryptoNative_X25519FreeKey;
EXTERN_C void* AppleCryptoNative_X25519GenerateKey;
EXTERN_C void* AppleCryptoNative_X25519ImportPublicKey;
EXTERN_C void* AppleCryptoNative_X25519ImportPrivateKey;
