// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using Internal.Text;
using Internal.TypeSystem;

namespace Microsoft.Diagnostics.Tools.Pgo.TypeRefTypeSystem
{
    internal class TypeRefTypeSystemField : FieldDesc
    {
        private TypeRefTypeSystemType _type;
        private byte[] _name;
        private TypeDesc _fieldType;
        private EmbeddedSignatureData[] _embeddedSignatureData;

        public TypeRefTypeSystemField(TypeRefTypeSystemType type, ReadOnlySpan<byte> name, TypeDesc fieldType, EmbeddedSignatureData[] embeddedSigData)
        {
            _type = type;
            _name = name.ToArray();
            _fieldType = fieldType;
            _embeddedSignatureData = embeddedSigData;
        }

        public override Utf8Span Name => _name;
        public override MetadataType OwningType => _type;

        public override TypeDesc FieldType => _fieldType;

        public override EmbeddedSignatureData[] GetEmbeddedSignatureData() => _embeddedSignatureData;

        public override bool HasEmbeddedSignatureData => _embeddedSignatureData != null;

        public override bool IsStatic => throw new NotImplementedException();

        public override bool IsInitOnly => throw new NotImplementedException();

        public override bool IsThreadStatic => throw new NotImplementedException();

        public override bool HasRva => throw new NotImplementedException();

        public override bool IsLiteral => throw new NotImplementedException();

        public override TypeSystemContext Context => throw new NotImplementedException();

        protected override int ClassCode => throw new NotImplementedException();

        public override bool HasCustomAttribute(string attributeNamespace, string attributeName) => throw new NotImplementedException();
        protected override int CompareToImpl(FieldDesc other, TypeSystemComparer comparer) => throw new NotImplementedException();
    }
}
