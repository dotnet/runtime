// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Specialized;
using System.Net.Mail;
using System.Text;

namespace System.Net.Mime
{
    /// <summary>
    /// Summary description for HeaderCollection.
    /// </summary>
    internal sealed class HeaderCollection : NameValueCollection
    {
        // default constructor
        // intentionally override the default comparer in the derived base class
        internal HeaderCollection() : base(StringComparer.OrdinalIgnoreCase)
        {
        }

#pragma warning disable CS8765 // Nullability of parameter 'name' doesn't match overridden member
        public override void Remove(string name)
#pragma warning restore CS8765
        {
            ArgumentException.ThrowIfNullOrEmpty(name);

            base.Remove(name);
        }


#pragma warning disable CS8765 // Nullability of parameter 'name' doesn't match overridden member
        public override string? Get(string name)
#pragma warning restore CS8765
        {
            ArgumentException.ThrowIfNullOrEmpty(name);

            return base.Get(name);
        }

#pragma warning disable CS8765 // Nullability of parameter 'name' doesn't match overridden member
        public override string[]? GetValues(string name)
#pragma warning restore CS8765
        {
            ArgumentException.ThrowIfNullOrEmpty(name);

            return base.GetValues(name);
        }


        internal void InternalRemove(string name) => base.Remove(name);

        //set an existing header's value
        internal void InternalSet(string name, string value) => base.Set(name, value);

        //add a new header and set its value
        internal void InternalAdd(string name, string value)
        {
            if (MailHeaderInfo.IsSingleton(name))
            {
                base.Set(name, value);
            }
            else
            {
                base.Add(name, value);
            }
        }

#pragma warning disable CS8765 // Nullability of parameters 'name' and 'value' don't match overridden member
        public override void Set(string name, string value)
#pragma warning restore CS8765
        {
            ArgumentException.ThrowIfNullOrEmpty(name);
            ArgumentException.ThrowIfNullOrEmpty(value);

            if (!MimeBasePart.IsAscii(name, false))
            {
                throw new FormatException(SR.InvalidHeaderName);
            }

            ValidateHeaderValue(name, value);

            // normalize the case of well known headers
            name = MailHeaderInfo.NormalizeCase(name);

            value = value.Normalize(NormalizationForm.FormC);

            base.Set(name, value);
        }


#pragma warning disable CS8765 // Nullability of parameters 'name' and 'value' don't match overridden member
        public override void Add(string name, string value)
#pragma warning restore CS8765
        {
            ArgumentException.ThrowIfNullOrEmpty(name);
            ArgumentException.ThrowIfNullOrEmpty(value);

            MailBnfHelper.ValidateHeaderName(name);
            ValidateHeaderValue(name, value);

            // normalize the case of well known headers
            name = MailHeaderInfo.NormalizeCase(name);

            value = value.Normalize(NormalizationForm.FormC);

            InternalAdd(name, value);
        }

        /// <summary>Validates header values on a best-effort basis.</summary>
        private static void ValidateHeaderValue(string name, string value)
        {
            // User-settable headers are encoded before sending, so they're excluded from this check.
            // Most other well-known headers (e.g. Subject, From, To) are overwritten or removed before sending,
            // and may legitimately contain folded values (e.g. when copying headers from a sent message).
            // The headers below can be written verbatim, so they must not contain new lines.
            if (MailBnfHelper.HasCROrLF(value) &&
                MailHeaderInfo.GetID(name) is
                    MailHeaderID.ContentID or MailHeaderID.ContentLocation or MailHeaderID.ContentTransferEncoding or
                    MailHeaderID.Priority or MailHeaderID.Importance or MailHeaderID.XPriority)
            {
                throw new ArgumentException(SR.MailHeaderInvalid, nameof(value));
            }
        }
    }
}
