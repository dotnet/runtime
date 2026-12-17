// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// ---------------------------------------------------------------------------
// Generic functions to compute the hashcode value of types
// ---------------------------------------------------------------------------

#pragma once
#include <stdlib.h>
#include <dn_xxhash.h>

//
// Returns the hashcode value of the 'src' string
//
inline static int ComputeNameHashCode(LPCUTF8 src)
{
    LIMITED_METHOD_CONTRACT;

    if (src == NULL || *src == '\0')
        return 0;

    int hash1 = 0x6DA3B944;
    int hash2 = 0;

    // DIFFERENT FROM NATIVEAOT: We hash UTF-8 bytes here, while NativeAOT hashes UTF-16 characters.

    for (COUNT_T i = 0; src[i] != '\0'; i += 2)
    {
        hash1 = (hash1 + minipal_rotate_left32(hash1, 5)) ^ src[i];
        if (src[i + 1] != '\0')
            hash2 = (hash2 + minipal_rotate_left32(hash2, 5)) ^ src[i + 1];
        else
            break;
    }

    hash1 += minipal_rotate_left32(hash1, 8);
    hash2 += minipal_rotate_left32(hash2, 8);

    return hash1 ^ hash2;
}

inline static int ComputeNameHashCode(LPCUTF8 src, COUNT_T length)
{
    LIMITED_METHOD_CONTRACT;

    if (src == NULL || length == 0)
        return 0;

    int hash1 = 0x6DA3B944;
    int hash2 = 0;

    // DIFFERENT FROM NATIVEAOT: We hash UTF-8 bytes here, while NativeAOT hashes UTF-16 characters.

    for (COUNT_T i = 0; i < length; i += 2)
    {
        hash1 = (hash1 + minipal_rotate_left32(hash1, 5)) ^ src[i];
        if (i + 1 < length)
            hash2 = (hash2 + minipal_rotate_left32(hash2, 5)) ^ src[i + 1];
        else
            break;
    }

    hash1 += minipal_rotate_left32(hash1, 8);
    hash2 += minipal_rotate_left32(hash2, 8);

    return hash1 ^ hash2;
}

inline static int ComputeNameHashCode(LPCUTF8 pszNamespace, LPCUTF8 pszName)
{
    LIMITED_METHOD_CONTRACT;

    // DIFFERENT FROM NATIVEAOT: NativeAOT hashes the full name as one string ("namespace.name"),
    // as the full name is already available. In CoreCLR we normally only have separate
    // strings for namespace and name, thus we hash them separately.
    return ComputeNameHashCode(pszNamespace) ^ ComputeNameHashCode(pszName);
}

inline static int ComputeArrayTypeHashCode(int elementTypeHashcode, int rank)
{
    LIMITED_METHOD_CONTRACT;

    // DIFFERENT FROM NATIVEAOT: This is much simplified compared to NativeAOT, to avoid converting.rank to string.
    // For single-dimensinal array, the result is identical to NativeAOT.
    int hashCode = 0xd5313556 + rank;
    if (rank == 1)
        _ASSERTE(hashCode == ComputeNameHashCode("System.Array`1"));

    hashCode = (hashCode + minipal_rotate_left32(hashCode, 13)) ^ elementTypeHashcode;
    return (hashCode + minipal_rotate_left32(hashCode, 15));
}

inline static int ComputePointerTypeHashCode(int pointeeTypeHashcode)
{
    LIMITED_METHOD_CONTRACT;

    return (pointeeTypeHashcode + minipal_rotate_left32(pointeeTypeHashcode, 5)) ^ 0x12D0;
}

inline static int ComputeByrefTypeHashCode(int parameterTypeHashcode)
{
    LIMITED_METHOD_CONTRACT;

    return (parameterTypeHashcode + minipal_rotate_left32(parameterTypeHashcode, 7)) ^ 0x4C85;
}

inline static int ComputeNestedTypeHashCode(int enclosingTypeHashcode, int nestedTypeNameHash)
{
    LIMITED_METHOD_CONTRACT;

    return (enclosingTypeHashcode + minipal_rotate_left32(enclosingTypeHashcode, 11)) ^ nestedTypeNameHash;
}

template <typename TA, typename TB>
inline static int ComputeGenericInstanceHashCode(int definitionHashcode, int arity, const TA& genericTypeArguments, int (*getHashCode)(TB))
{
    LIMITED_METHOD_CONTRACT;

    int hashcode = definitionHashcode;
    for (int i = 0; i < arity; i++)
    {
        int argumentHashCode = getHashCode(genericTypeArguments[i]);
        hashcode = (hashcode + minipal_rotate_left32(hashcode, 13)) ^ argumentHashCode;
    }
    return (hashcode + minipal_rotate_left32(hashcode, 15));
}

inline static UINT32 HashMDToken(mdToken token)
{
    // Hash function to generate a value usable for reasonable hashes from a single 32bit value
    // This function was taken from http://burtleburtle.net/bob/hash/integer.html
    UINT32 a = token;
    a -= (a<<6);
    a ^= (a>>17);
    a -= (a<<9);
    a ^= (a<<4);
    a -= (a<<3);
    a ^= (a<<10);
    a ^= (a>>15);
    return a;
}

struct xxHashVersionResilientTraits
{
    // Unlike System.HashCode, these hash values are required to be stable, so don't
    // mix in a random process specific value.
    // See src/libraries/Common/src/Internal/VersionResilientHashCode.cs for the managed version.
    static uint32_t GenerateGlobalSeed() { return 0; }
};

using xxHashVersionResilient = xxHash<xxHashVersionResilientTraits>;
