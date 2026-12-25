// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;

using Internal.ReadyToRunConstants;
using ILCompiler.DependencyAnalysisFramework;

namespace ILCompiler.DependencyAnalysis.ReadyToRun
{
    public class ImportSectionNode : EmbeddedObjectNode
    {
        private class ImportTable : ArrayOfEmbeddedDataNode<Import>
        {
            private byte _alignment;

            public ImportTable(string symbol, byte alignment) : base(symbol, nodeSorter: new EmbeddedObjectNodeComparer(CompilerComparer.Instance))
            {
                _alignment = alignment;
            }

            public override bool ShouldSkipEmittingObjectNode(NodeFactory factory) => false;

            public override int ClassCode => (int)ObjectNodeOrder.ImportSectionNode;

            protected override int GetAlignmentRequirement(NodeFactory factory)
            {
                return _alignment;
            }
        }

        private readonly ImportTable _imports;
        // TODO: annoying - today there's no way to put signature RVA's into R/O data section
        private readonly ArrayOfEmbeddedPointersNode<Signature> _signatures;
        // TODO: annoying - cannot enumerate the ArrayOfEmbeddedPointersNode so we must keep a copy.
        private readonly List<Signature> _signatureList;

        private readonly ReadyToRunImportSectionType _type;
        private readonly ReadyToRunImportSectionFlags _flags;
        private readonly byte _entrySize;
        private readonly string _name;
        private readonly bool _emitPrecode;

        private bool _materializedSignature;

        public ImportSectionNode(string name, ReadyToRunImportSectionType importType, ReadyToRunImportSectionFlags flags, byte entrySize, bool emitPrecode, bool emitGCRefMap)
        {
            _name = name;
            _type = importType;
            _flags = flags | (emitGCRefMap ? ReadyToRunImportSectionFlags.GCRefMap : ReadyToRunImportSectionFlags.None);
            _entrySize = entrySize;
            _emitPrecode = emitPrecode;

            _imports = new ImportTable(_name + "_ImportBegin", (byte)EntryAlignment);
            _signatures = new ArrayOfEmbeddedPointersNode<Signature>(_name + "_SigBegin", new EmbeddedObjectNodeComparer(CompilerComparer.Instance));
            _signatureList = new List<Signature>();
        }

        public void MaterializeSignature(NodeFactory r2rFactory)
        {
            if (!_materializedSignature)
            {
                bool requireCoreLibOnly = false;
                if (IsEager)
                {
                    foreach (var module in r2rFactory.CompilationModuleGroup.CompilationModuleSet)
                    {
                        if (module == r2rFactory.TypeSystemContext.SystemModule)
                        {
                            requireCoreLibOnly = true;
                            break;
                        }
                    }
                }

                _signatureList.MergeSortAllowDuplicates(new SortableDependencyNode.ObjectNodeComparer(CompilerComparer.Instance));

                foreach (Signature signature in _signatureList)
                {
                    if (requireCoreLibOnly)
                    {
                        signature.RequireCoreLibOnly = true;
                    }
                    signature.GetData(r2rFactory, relocsOnly: false);
                }
                _materializedSignature = true;
            }
        }

        public void AddImport(NodeFactory factory, Import import)
        {
            if (_materializedSignature)
            {
                throw new Exception("Cannot call AddImport after MaterializeSignature");
            }

            _imports.AddEmbeddedObject(import);
            _signatures.AddEmbeddedObject(import.ImportSignature);

            lock (_signatureList)
            {
                _signatureList.Add(import.ImportSignature.Target);
            }

            if (EmitGCRefMap)
            {
                ((GCRefMapSignature)import.Signature).EmitGCRefMap = true;
            }
        }

        public string Name => _name;

        public bool EmitPrecode => _emitPrecode;

        public bool EmitGCRefMap => (_flags & ReadyToRunImportSectionFlags.GCRefMap) != 0;

        public bool IsEager => (_flags & ReadyToRunImportSectionFlags.Eager) != 0;

        public bool IsEmpty => _signatureList.Count == 0;

        public override bool StaticDependenciesAreComputed => true;

        protected internal override int Phase => (int)ObjectNodePhase.Ordered;

        public override int ClassCode => (int)ObjectNodeOrder.ImportSectionNode;

        public override void EncodeData(ref ObjectDataBuilder dataBuilder, NodeFactory factory, bool relocsOnly)
        {
            if (!_imports.ShouldSkipEmittingObjectNode(factory))
            {
                dataBuilder.EmitReloc(_imports, RelocType.IMAGE_REL_BASED_ADDR32NB, 0);
            }
            else
            {
                dataBuilder.EmitUInt(0);
            }

            if (!relocsOnly)
            {
                dataBuilder.EmitReloc(_imports, RelocType.IMAGE_REL_SYMBOL_SIZE);
                dataBuilder.EmitShort((short)_flags);
                dataBuilder.EmitByte((byte)_type);
                dataBuilder.EmitByte(_entrySize);
            }

            if (!_signatures.ShouldSkipEmittingObjectNode(factory))
            {
                dataBuilder.EmitReloc(_signatures, RelocType.IMAGE_REL_BASED_ADDR32NB, 0);
            }
            else
            {
                dataBuilder.EmitUInt(0);
            }

            dataBuilder.EmitUInt(0);
        }

        public override void AddStaticDependencies(DependencySink sink, NodeFactory context)
        {
            sink.Add(_imports, "Import section fixup data");
            sink.Add(_signatures, "Import section signatures");
        }

        protected override string GetName(NodeFactory context)
        {
            return _name;
        }

        public override int CompareToImpl(ISortableNode other, CompilerComparer comparer)
        {
            return _name.CompareTo(((ImportSectionNode)other)._name);
        }

        public int EntrySize => _entrySize;

        // Entries are laid out back to back, so each one is aligned to the largest power of two dividing the entry size.
        public int EntryAlignment => _entrySize & -_entrySize;
    }
}
