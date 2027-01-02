// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text;

namespace System.Net.Quic;

/// <summary>Specifies the inputs for a TLS 1.3 exporter as defined in RFC 8446 section 7.5.</summary>
public sealed class QuicTlsExporterOptions
{
    /// <summary>Initializes a TLS exporter request. Both peers must agree on all three inputs.</summary>
    /// <param name="label">The protocol-specific ASCII label, between 1 and 249 characters, with no embedded nulls.</param>
    /// <param name="outputLength">The number of bytes to derive, between 1 and 8160.</param>
    /// <param name="context">Optional application context, up to 65535 bytes. The constructor copies this data.</param>
    public QuicTlsExporterOptions(string label, int outputLength, ReadOnlySpan<byte> context = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(label);
        // The one-byte HKDF label length includes the six-byte "tls13 " prefix.
        ArgumentOutOfRangeException.ThrowIfGreaterThan(label.Length, 249, nameof(label));
        if (!Ascii.IsValid(label) || label.Contains('\0'))
        {
            throw new ArgumentException(SR.net_quic_invalid_exporter_label, nameof(label));
        }

        // HKDF-Expand allows 255 blocks. SHA-256 has the shortest hash among the TLS 1.3 cipher suites.
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(outputLength);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(outputLength, 255 * 32);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(context.Length, (int)ushort.MaxValue, nameof(context));

        Label = label;
        OutputLength = outputLength;
        Context = context.ToArray();
    }

    /// <summary>Gets the label identifying the purpose of the exported keying material.</summary>
    public string Label { get; }

    /// <summary>Gets the number of bytes to derive.</summary>
    public int OutputLength { get; }

    /// <summary>Gets the application context included in the derivation.</summary>
    public ReadOnlyMemory<byte> Context { get; }
}
