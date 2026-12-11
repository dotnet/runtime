// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#ifndef TARGETINTEGER_H
#define TARGETINTEGER_H

// A target integer is not a host address. Keep conversions explicit even when
// the host and target happen to have the same pointer size.
template <bool Signed>
class TargetInteger
{
    uint64_t m_value;

    static uint64_t Normalize(uint64_t value)
    {
        return TargetArchitecture::Is64Bit ? value : static_cast<uint32_t>(value);
    }

    using HostType = typename std::conditional<Signed, int64_t, uint64_t>::type;

    HostType Value() const
    {
        if (Signed && !TargetArchitecture::Is64Bit)
        {
            return static_cast<int32_t>(m_value);
        }
        return static_cast<HostType>(m_value);
    }

    struct Raw
    {
    };

    TargetInteger(uint64_t value, Raw)
        : m_value(Normalize(value))
    {
    }

    friend TargetInteger<false> HostToTargetIntegerUnsigned(uint64_t value);
    friend TargetInteger<true>  HostToTargetIntegerSigned(int64_t value);
    friend TargetInteger<true>  HostBitsToTargetIntegerSigned(uint64_t value);
    friend TargetInteger<false> TargetIntegerSignedToUnsigned(TargetInteger<true> value);
    friend TargetInteger<true>  TargetIntegerUnsignedToSigned(TargetInteger<false> value);
    template <bool S>
    friend typename std::conditional<S, int64_t, uint64_t>::type TargetIntegerToNative(TargetInteger<S> value);

public:
    TargetInteger() = default;

    template <typename T,
              typename std::enable_if<std::is_integral<T>::value && (sizeof(T) <= sizeof(unsigned)) &&
                                          !std::is_same<T, size_t>::value && !std::is_same<T, ssize_t>::value,
                                      int>::type = 0>
    TargetInteger(T value)
        : m_value(Normalize(static_cast<uint64_t>(value)))
    {
    }

    TargetInteger operator-() const
    {
        return TargetInteger(0 - m_value, Raw{});
    }

    TargetInteger operator~() const
    {
        return TargetInteger(~m_value, Raw{});
    }

    explicit operator bool() const
    {
        return m_value != 0;
    }

#define TARGET_INTEGER_BINARY(op)                                                                                      \
    friend TargetInteger operator op(TargetInteger left, TargetInteger right)                                          \
    {                                                                                                                  \
        return TargetInteger(left.m_value op right.m_value, Raw{});                                                    \
    }                                                                                                                  \
    TargetInteger& operator op##=(TargetInteger other)                                                                 \
    {                                                                                                                  \
        return *this = *this op other;                                                                                 \
    }

    TARGET_INTEGER_BINARY(+)
    TARGET_INTEGER_BINARY(-)
    TARGET_INTEGER_BINARY(*)
    TARGET_INTEGER_BINARY(&)
    TARGET_INTEGER_BINARY(|)
    TARGET_INTEGER_BINARY(^)
#undef TARGET_INTEGER_BINARY

    friend TargetInteger operator/(TargetInteger left, TargetInteger right)
    {
        return TargetInteger(static_cast<uint64_t>(left.Value() / right.Value()), Raw{});
    }

    friend TargetInteger operator%(TargetInteger left, TargetInteger right)
    {
        return TargetInteger(static_cast<uint64_t>(left.Value() % right.Value()), Raw{});
    }

    TargetInteger& operator/=(TargetInteger other)
    {
        return *this = *this / other;
    }

    TargetInteger& operator%=(TargetInteger other)
    {
        return *this = *this % other;
    }

    friend TargetInteger operator<<(TargetInteger left, TargetInteger right)
    {
        assert(right.m_value < (TargetArchitecture::Is64Bit ? 64 : 32));
        return TargetInteger(left.m_value << right.m_value, Raw{});
    }

    friend TargetInteger operator>>(TargetInteger left, TargetInteger right)
    {
        assert(right.m_value < (TargetArchitecture::Is64Bit ? 64 : 32));
        return TargetInteger(static_cast<uint64_t>(left.Value() >> right.m_value), Raw{});
    }

    TargetInteger& operator<<=(TargetInteger other)
    {
        return *this = *this << other;
    }

    TargetInteger& operator>>=(TargetInteger other)
    {
        return *this = *this >> other;
    }

#define TARGET_INTEGER_COMPARE(op)                                                                                     \
    friend bool operator op(TargetInteger left, TargetInteger right)                                                   \
    {                                                                                                                  \
        return left.Value() op right.Value();                                                                          \
    }

    TARGET_INTEGER_COMPARE(==)
    TARGET_INTEGER_COMPARE(!=)
    TARGET_INTEGER_COMPARE(<)
    TARGET_INTEGER_COMPARE(<=)
    TARGET_INTEGER_COMPARE(>)
    TARGET_INTEGER_COMPARE(>=)
#undef TARGET_INTEGER_COMPARE
};

inline TargetInteger<false> HostToTargetIntegerUnsigned(uint64_t value)
{
    return TargetInteger<false>(value, typename TargetInteger<false>::Raw{});
}

inline TargetInteger<true> HostToTargetIntegerSigned(int64_t value)
{
    return TargetInteger<true>(static_cast<uint64_t>(value), typename TargetInteger<true>::Raw{});
}

inline TargetInteger<true> HostBitsToTargetIntegerSigned(uint64_t value)
{
    return TargetInteger<true>(value, typename TargetInteger<true>::Raw{});
}

template <bool Signed>
inline typename std::conditional<Signed, int64_t, uint64_t>::type TargetIntegerToNative(TargetInteger<Signed> value)
{
    return value.Value();
}

inline TargetInteger<false> TargetIntegerSignedToUnsigned(TargetInteger<true> value)
{
    return HostToTargetIntegerUnsigned(static_cast<uint64_t>(TargetIntegerToNative(value)));
}

inline TargetInteger<true> TargetIntegerUnsignedToSigned(TargetInteger<false> value)
{
    return HostBitsToTargetIntegerSigned(TargetIntegerToNative(value));
}

#ifdef DEBUG
inline void RunTargetIntegerTests()
{
    using Unsigned = TargetInteger<false>;
    using Signed   = TargetInteger<true>;

    static_assert(!std::is_convertible<size_t, Unsigned>::value);
    static_assert(!std::is_convertible<ssize_t, Signed>::value);
    static_assert(!std::is_convertible<Unsigned, size_t>::value);
    static_assert(!std::is_convertible<Signed, ssize_t>::value);

    unsigned bits      = TargetArchitecture::Is64Bit ? 64 : 32;
    uint64_t mask      = UINT64_MAX >> (64 - bits);
    Unsigned max       = HostToTargetIntegerUnsigned(mask);
    Unsigned high      = HostToTargetIntegerUnsigned(uint64_t{1} << (bits - 1));
    Signed   min       = HostBitsToTargetIntegerSigned(uint64_t{1} << (bits - 1));
    Signed   signedMax = HostBitsToTargetIntegerSigned(mask >> 1);

    const Unsigned unsignedZero = HostToTargetIntegerUnsigned(0);
    const Unsigned unsignedOne  = HostToTargetIntegerUnsigned(1);
    const Unsigned shift        = HostToTargetIntegerUnsigned(bits - 1);
    const Signed   zero         = HostToTargetIntegerSigned(0);
    const Signed   one          = HostToTargetIntegerSigned(1);
    const Signed   two          = HostToTargetIntegerSigned(2);
    const Signed   three        = HostToTargetIntegerSigned(3);
    const Signed   minusOne     = HostToTargetIntegerSigned(-1);
    const Signed   minusSeven   = HostToTargetIntegerSigned(-7);

    assert(TargetIntegerToNative(max + unsignedOne) == 0);
    assert(TargetIntegerToNative(unsignedZero - unsignedOne) == mask);
    assert(TargetIntegerToNative(high * HostToTargetIntegerUnsigned(2)) == 0);
    assert(signedMax + one == min);
    assert(signedMax + one < zero);
    assert(min - one == signedMax);
    assert(min * two == zero);
    assert(!(min * two));
    assert(-min == min);
    assert(TargetIntegerToNative(~unsignedZero) == mask);
    assert(TargetIntegerToNative(max >> shift) == 1);
    assert(TargetIntegerToNative(unsignedOne << shift) == TargetIntegerToNative(high));
    assert(TargetIntegerToNative(HostToTargetIntegerSigned(-8) >> two) == -2);
    assert(TargetIntegerToNative(minusSeven / three) == -2);
    assert(TargetIntegerToNative(minusSeven % three) == -1);
    assert(minusOne < zero);
    assert(min < minusOne);
    assert(max > unsignedZero);
    assert(TargetIntegerToNative(TargetIntegerSignedToUnsigned(minusOne)) == mask);
    assert(TargetIntegerToNative(TargetIntegerUnsignedToSigned(max)) == -1);

    Signed value = HostToTargetIntegerSigned(5);
    value *= three;
    value -= one;
    value >>= one;
    assert(TargetIntegerToNative(value) == 7);
    assert(TargetIntegerToNative(HostToTargetIntegerUnsigned(uint64_t{1} << 32)) ==
           (bits == 64 ? uint64_t{1} << 32 : 0));
}
#endif // DEBUG

#endif // TARGETINTEGER_H
