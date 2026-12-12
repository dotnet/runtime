// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Internal.Text;
using Internal.TypeSystem;

using Debug = System.Diagnostics.Debug;

namespace ILCompiler
{
    /// <summary>
    /// Represents a field whose address is the interface map shared by all array types.
    /// </summary>
    public sealed class ArrayInterfaceMapField : FieldDesc
    {
        private readonly TypeSystemContext _context;

        public ArrayInterfaceMapField(TypeSystemContext context)
        {
            _context = context;
        }

        public override Utf8Span Name => "ArrayInterfaceMap"u8;

        public override MetadataType OwningType => _context.SystemModule.GetGlobalModuleType();

        public override TypeDesc FieldType => _context.GetWellKnownType(WellKnownType.IntPtr);
        public override EmbeddedSignatureData[] GetEmbeddedSignatureData() => null;
        public override bool HasEmbeddedSignatureData => false;

        public override bool IsStatic => true;

        public override bool IsInitOnly => true;

        public override bool IsThreadStatic => false;

        public override bool HasRva => true;

        public override bool IsLiteral => false;

        public override TypeSystemContext Context => _context;

        public override bool HasCustomAttribute(string attributeNamespace, string attributeName)
        {
            return false;
        }

        protected override int CompareToImpl(FieldDesc other, TypeSystemComparer comparer)
        {
            Debug.Assert(this == other);
            return 0;
        }

        protected override int ClassCode => 1508329718;
    }
}
