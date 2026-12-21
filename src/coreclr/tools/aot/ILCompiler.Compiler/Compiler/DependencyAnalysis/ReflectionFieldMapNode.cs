// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics;

using Internal.Text;
using Internal.TypeSystem;
using Internal.NativeFormat;

using FieldTableFlags = Internal.Runtime.FieldTableFlags;

namespace ILCompiler.DependencyAnalysis
{
    /// <summary>
    /// Represents a map between reflection metadata and native field offsets.
    /// </summary>
    internal sealed class ReflectionFieldMapNode : ObjectNode, ISymbolDefinitionNode
    {
        private ExternalReferencesTableNode _externalReferences;

        public ReflectionFieldMapNode(ExternalReferencesTableNode externalReferences)
        {
            _externalReferences = externalReferences;
        }

        public void AppendMangledName(NameMangler nameMangler, Utf8StringBuilder sb)
        {
            sb.Append(nameMangler.CompilationUnitPrefix).Append("__field_to_offset_map"u8);
        }

        public int Offset => 0;
        public override bool IsShareable => false;

        public override ObjectNodeSection GetSection(NodeFactory factory) => _externalReferences.GetSection(factory);

        public override bool StaticDependenciesAreComputed => true;

        protected override string GetName(NodeFactory factory) => this.GetMangledName(factory.NameMangler);

        public override ObjectData GetData(NodeFactory factory, bool relocsOnly = false)
        {
            // This node does not trigger generation of other nodes.
            if (relocsOnly)
                return new ObjectData(Array.Empty<byte>(), Array.Empty<Relocation>(), 1, new ISymbolDefinitionNode[] { this });

            var writer = new NativeWriter();
            var fieldMapHashTable = new VertexHashtable();

            Section hashTableSection = writer.NewSection();
            hashTableSection.Place(fieldMapHashTable);

            foreach (var fieldMapping in factory.MetadataManager.GetFieldMapping(factory))
            {
                FieldDesc field = fieldMapping.Entity;

                if (field.IsLiteral || field.HasRva)
                    continue;

                FieldTableFlags flags;
                if (field.IsStatic)
                {
                    flags = field.StaticBase switch
                    {
                        StaticBaseKind.ThreadGC => FieldTableFlags.ThreadStatic,
                        StaticBaseKind.GC => FieldTableFlags.GCStatic,
                        StaticBaseKind.NonGC => FieldTableFlags.NonGCStatic,
                        _ => throw new UnreachableException(),
                    };

                    if (field.OwningType.HasInstantiation)
                        flags |= FieldTableFlags.FieldOffsetEncodedDirectly;
                }
                else
                {
                    flags = FieldTableFlags.Instance | FieldTableFlags.FieldOffsetEncodedDirectly;
                }

                if (field.IsInitOnly)
                    flags |= FieldTableFlags.IsInitOnly;

                // Grammar of a hash table entry:
                // Flags + DeclaringType + MdHandle or Name + Cookie or Ordinal or Offset

                Vertex vertex = writer.GetUnsignedConstant((uint)flags);

                uint declaringTypeId = _externalReferences.GetIndex(factory.NecessaryTypeSymbol(field.OwningType));
                vertex = writer.GetTuple(vertex,
                    writer.GetUnsignedConstant(declaringTypeId));

                // Only store the offset portion of the metadata handle to get better integer compression
                vertex = writer.GetTuple(vertex,
                    writer.GetUnsignedConstant((uint)(fieldMapping.MetadataHandle & MetadataManager.MetadataOffsetMask)));

                switch (flags & FieldTableFlags.StorageClass)
                {
                    case FieldTableFlags.ThreadStatic:
                    case FieldTableFlags.GCStatic:
                    case FieldTableFlags.NonGCStatic:
                        {
                            uint fieldOffset = (uint)field.Offset.AsInt;
                            if (field.StaticBase == StaticBaseKind.ThreadGC && field.OwningType is MetadataType mt)
                            {
                                fieldOffset += factory.ThreadStaticBaseOffset(mt);
                            }

                            if (field.OwningType.HasInstantiation)
                            {
                                vertex = writer.GetTuple(vertex, writer.GetUnsignedConstant(fieldOffset));
                            }
                            else
                            {
                                MetadataType metadataType = (MetadataType)field.OwningType;

                                StaticBaseKind staticBase = field.StaticBase;
                                ISymbolNode staticsNode = staticBase switch
                                {
                                    StaticBaseKind.ThreadGC => factory.TypeThreadStaticIndex(metadataType),
                                    StaticBaseKind.GC => factory.TypeGCStaticsSymbol(metadataType),
                                    StaticBaseKind.NonGC => factory.TypeNonGCStaticsSymbol(metadataType),
                                    _ => throw new UnreachableException(),
                                };

                                if (staticBase == StaticBaseKind.NonGC)
                                {
                                    uint index = _externalReferences.GetIndex(staticsNode, (int)fieldOffset);
                                    vertex = writer.GetTuple(vertex, writer.GetUnsignedConstant(index));
                                }
                                else
                                {
                                    uint index = _externalReferences.GetIndex(staticsNode);
                                    vertex = writer.GetTuple(vertex, writer.GetUnsignedConstant(index));
                                    vertex = writer.GetTuple(vertex, writer.GetUnsignedConstant(fieldOffset));
                                }
                            }
                        }
                        break;

                    case FieldTableFlags.Instance:
                        vertex = writer.GetTuple(vertex, writer.GetUnsignedConstant((uint)field.Offset.AsInt));
                        break;
                }

                int hashCode = field.OwningType.ConvertToCanonForm(CanonicalFormKind.Specific).GetHashCode();
                fieldMapHashTable.Append((uint)hashCode, hashTableSection.Place(vertex));
            }

            byte[] hashTableBytes = writer.Save();

            return new ObjectData(hashTableBytes, Array.Empty<Relocation>(), 1, new ISymbolDefinitionNode[] { this });
        }

        protected internal override int Phase => (int)ObjectNodePhase.Ordered;
        public override int ClassCode => (int)ObjectNodeOrder.ReflectionFieldMapNode;
    }
}
