// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using System.Reflection.Metadata.Tests;
using Xunit;

namespace System.Reflection.Metadata.Ecma335.Tests
{
    public class MethodBodyStreamEncoderTests
    {
        private static void WriteFakeILWithBranches(BlobBuilder builder, ControlFlowBuilder branchBuilder, int size)
        {
            Assert.Equal(0, builder.Count);

            const byte filling = 0x01;
            int ilOffset = 0;
            foreach (var branch in branchBuilder.Branches)
            {
                builder.WriteBytes(filling, branch.ILOffset - ilOffset);

                Assert.Equal(branch.ILOffset, builder.Count);
                builder.WriteByte((byte)branch.OpCode);

                int operandSize = branch.OpCode.GetBranchOperandSize();
                if (operandSize == 1)
                {
                    builder.WriteSByte(-1);
                }
                else
                {
                    builder.WriteInt32(-1);
                }

                ilOffset = branch.ILOffset + sizeof(byte) + operandSize;
            }

            builder.WriteBytes(filling, size - ilOffset);
            Assert.Equal(size, builder.Count);
        }

        [Fact]
        public void AddMethodBody_Errors()
        {
            var streamBuilder = new BlobBuilder();
            var il = new InstructionEncoder(new BlobBuilder());

            Assert.Throws<ArgumentNullException>(() => new MethodBodyStreamEncoder(streamBuilder).AddMethodBody(default(InstructionEncoder)));
            Assert.Throws<ArgumentOutOfRangeException>(() => new MethodBodyStreamEncoder(streamBuilder).AddMethodBody(il, -1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new MethodBodyStreamEncoder(streamBuilder).AddMethodBody(il, ushort.MaxValue + 1));

            Assert.Throws<ArgumentOutOfRangeException>(() => new MethodBodyStreamEncoder(streamBuilder).AddMethodBody(codeSize: -1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new MethodBodyStreamEncoder(streamBuilder).AddMethodBody(codeSize: 1, maxStack: -1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new MethodBodyStreamEncoder(streamBuilder).AddMethodBody(codeSize: 1, maxStack: ushort.MaxValue + 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new MethodBodyStreamEncoder(streamBuilder).AddMethodBody(codeSize: 1, exceptionRegionCount: -1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new MethodBodyStreamEncoder(streamBuilder).AddMethodBody(codeSize: 1, exceptionRegionCount: 699051));
        }

        [Fact]
        public void AddMethodBody_Reserved_Tiny1()
        {
            var streamBuilder = new BlobBuilder(32);
            var encoder = new MethodBodyStreamEncoder(streamBuilder);

            streamBuilder.WriteBytes(0x01, 3);

            var body = encoder.AddMethodBody(10);
            Assert.Equal(3, body.Offset);

            var segment = body.Instructions.GetBytes();
            Assert.Equal(4, segment.Offset); // +1 byte for the header
            Assert.Equal(10, segment.Count);

            Assert.Null(body.ExceptionRegions.Builder);

            new BlobWriter(body.Instructions).WriteBytes(0x02, 10);

            AssertEx.Equal(new byte[]
            {
                0x01, 0x01, 0x01,
                0x2A, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02
            }, streamBuilder.ToArray());
        }

        [Fact]
        public void AddMethodBody_Reserved_Tiny_AttributesIgnored()
        {
            var streamBuilder = new BlobBuilder();
            var encoder = new MethodBodyStreamEncoder(streamBuilder);

            var body = encoder.AddMethodBody(10, attributes: MethodBodyAttributes.None);
            new BlobWriter(body.Instructions).WriteBytes(0x02, 10);

            AssertEx.Equal(new byte[]
            {
                0x2A, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02
            }, streamBuilder.ToArray());
        }

        [Fact]
        public void AddMethodBody_Reserved_Tiny_MaxStackIgnored()
        {
            var streamBuilder = new BlobBuilder();
            var encoder = new MethodBodyStreamEncoder(streamBuilder);

            var body = encoder.AddMethodBody(10, maxStack: 7);
            new BlobWriter(body.Instructions).WriteBytes(0x02, 10);

            AssertEx.Equal(new byte[]
            {
                0x2A, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02
            }, streamBuilder.ToArray());
        }

        [Fact]
        public void AddMethodBody_Reserved_Tiny_Empty()
        {
            var streamBuilder = new BlobBuilder();
            var encoder = new MethodBodyStreamEncoder(streamBuilder);

            var body = encoder.AddMethodBody(0);
            Assert.Equal(0, body.Offset);

            var segment = body.Instructions.GetBytes();
            Assert.Equal(1, segment.Offset); // +1 byte for the header
            Assert.Equal(0, segment.Count);

            Assert.Null(body.ExceptionRegions.Builder);

            AssertEx.Equal(new byte[]
            {
                0x02
            }, streamBuilder.ToArray());
        }

        [Fact]
        public void AddMethodBody_Reserved_Fat1()
        {
            var streamBuilder = new BlobBuilder(32);
            var encoder = new MethodBodyStreamEncoder(streamBuilder);

            streamBuilder.WriteBytes(0x01, 3);

            var body = encoder.AddMethodBody(10, maxStack: 9);
            Assert.Equal(4, body.Offset); // 4B aligned

            var segment = body.Instructions.GetBytes();
            Assert.Equal(16, segment.Offset); // +12 byte for the header
            Assert.Equal(10, segment.Count);

            Assert.Null(body.ExceptionRegions.Builder);

            new BlobWriter(body.Instructions).WriteBytes(0x02, 10);

            AssertEx.Equal(new byte[]
            {
                0x01, 0x01, 0x01,
                0x00, // padding
                0x13, 0x30,
                0x09, 0x00, // max stack
                0x0A, 0x00, 0x00, 0x00, // code size
                0x00, 0x00, 0x00, 0x00, // local sig
                0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02
            }, streamBuilder.ToArray());
        }

        [Fact]
        public void AddMethodBody_Reserved_Fat2()
        {
            var streamBuilder = new BlobBuilder(32);
            var encoder = new MethodBodyStreamEncoder(streamBuilder);

            streamBuilder.WriteBytes(0x01, 3);

            var body = encoder.AddMethodBody(10, localVariablesSignature: MetadataTokens.StandaloneSignatureHandle(0xABCDEF));
            Assert.Equal(4, body.Offset); // 4B aligned

            var segment = body.Instructions.GetBytes();
            Assert.Equal(16, segment.Offset); // +12 byte for the header
            Assert.Equal(10, segment.Count);

            Assert.Null(body.ExceptionRegions.Builder);

            new BlobWriter(body.Instructions).WriteBytes(0x02, 10);

            AssertEx.Equal(new byte[]
            {
                0x01, 0x01, 0x01,
                0x00, // padding
                0x13, 0x30,
                0x08, 0x00, // max stack
                0x0A, 0x00, 0x00, 0x00, // code size
                0xEF, 0xCD, 0xAB, 0x11, // local sig
                0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02
            }, streamBuilder.ToArray());
        }

        [Fact]
        public void AddMethodBody_Reserved_Exceptions_Fat1()
        {
            var streamBuilder = new BlobBuilder(32);
            var encoder = new MethodBodyStreamEncoder(streamBuilder);

            streamBuilder.WriteBytes(0x01, 3);

            var body = encoder.AddMethodBody(10, exceptionRegionCount: 699050);
            Assert.Equal(4, body.Offset); // 4B aligned

            var segment = body.Instructions.GetBytes();
            Assert.Equal(16, segment.Offset); // +12 byte for the header
            Assert.Equal(10, segment.Count);

            Assert.Same(streamBuilder, body.ExceptionRegions.Builder);

            new BlobWriter(body.Instructions).WriteBytes(0x02, 10);

            AssertEx.Equal(new byte[]
            {
                0x01, 0x01, 0x01,
                0x00, // padding
                0x1B, 0x30, // flags
                0x08, 0x00, // max stack
                0x0A, 0x00, 0x00, 0x00, // code size
                0x00, 0x00, 0x00, 0x00, // local sig
                0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02,

                // exception table

                0x00, 0x00,      // padding
                0x41,            // kind
                0xF4, 0xFF, 0xFF // size fo the table
            }, streamBuilder.ToArray());
        }

        [Fact]
        public void TinyBody()
        {
            var streamBuilder = new BlobBuilder();
            var codeBuilder = new BlobBuilder();
            var flowBuilder = new ControlFlowBuilder();

            var il = new InstructionEncoder(codeBuilder, flowBuilder);

            codeBuilder.WriteBytes(1, 61);
            var l1 = il.DefineLabel();
            il.MarkLabel(l1);

            Assert.Equal(61, flowBuilder.Labels.Single());

            il.Branch(ILOpCode.Br_s, l1);

            var brInfo = flowBuilder.Branches.Single();
            Assert.Equal(61, brInfo.ILOffset);
            Assert.Equal(62, brInfo.OperandOffset);
            Assert.Equal(l1, brInfo.Label);
            Assert.Equal(ILOpCode.Br_s, brInfo.OpCode);

            AssertEx.Equal(new byte[] { 1, (byte)ILOpCode.Br_s, unchecked((byte)-1) }, codeBuilder.ToArray(60, 3));

            var streamEncoder = new MethodBodyStreamEncoder(streamBuilder);
            int bodyOffset = streamEncoder.AddMethodBody(
                il,
                maxStack: 2,
                localVariablesSignature: default,
                attributes: MethodBodyAttributes.None);

            var bodyBytes = streamBuilder.ToArray();

            AssertEx.Equal(new byte[]
            {
                0xFE, // tiny header
                0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                0x01, 0x01, 0x01, 0x01, 0x01, 0x2B, 0xFE
            }, bodyBytes);

            fixed (byte* bodyPtr = &bodyBytes[0])
            {
                MethodBodyBlock body;
                // SAFETY: To be audited
                unsafe
                {
                    body = MethodBodyBlock.Create(new BlobReader(bodyPtr, bodyBytes.Length));
                }

                Assert.Equal(0, body.ExceptionRegions.Length);
                Assert.Equal(default, body.LocalSignature);
                Assert.False(body.LocalVariablesInitialized);
                Assert.Equal(8, body.MaxStack);
                Assert.Equal(bodyBytes.Length, body.Size);

                var ilBytes = body.GetILBytes();
                AssertEx.Equal(new byte[]
                {
                    0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                    0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                    0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                    0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                    0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                    0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                    0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                    0x01, 0x01, 0x01, 0x01, 0x01, 0x2B, 0xFE
                }, ilBytes);
            }
        }

        [Fact]
        public void FatBody()
        {
            var streamBuilder = new BlobBuilder();
            var codeBuilder = new BlobBuilder();
            var flowBuilder = new ControlFlowBuilder();
            var il = new InstructionEncoder(codeBuilder, flowBuilder);

            codeBuilder.WriteBytes(1, 62);
            var l1 = il.DefineLabel();
            il.MarkLabel(l1);

            Assert.Equal(62, flowBuilder.Labels.Single());

            il.Branch(ILOpCode.Br_s, l1);

            var brInfo = flowBuilder.Branches.Single();
            Assert.Equal(62, brInfo.ILOffset);
            Assert.Equal(63, brInfo.OperandOffset);
            Assert.Equal(l1, brInfo.Label);
            Assert.Equal(ILOpCode.Br_s, brInfo.OpCode);

            AssertEx.Equal(new byte[] { 1, 1, (byte)ILOpCode.Br_s, unchecked((byte)-1) }, codeBuilder.ToArray(60, 4));

            var streamEncoder = new MethodBodyStreamEncoder(streamBuilder);
            int bodyOffset = streamEncoder.AddMethodBody(
                il,
                maxStack: 2,
                localVariablesSignature: default,
                attributes: MethodBodyAttributes.None);

            var bodyBytes = streamBuilder.ToArray();

            AssertEx.Equal(new byte[]
            {
                0x03, 0x30, 0x02, 0x00, 0x40, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, // fat header
                0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x2B, 0xFE
            }, bodyBytes);

            fixed (byte* bodyPtr = &bodyBytes[0])
            {
                MethodBodyBlock body;
                // SAFETY: To be audited
                unsafe
                {
                    body = MethodBodyBlock.Create(new BlobReader(bodyPtr, bodyBytes.Length));
                }

                Assert.Equal(0, body.ExceptionRegions.Length);
                Assert.Equal(default, body.LocalSignature);
                Assert.False(body.LocalVariablesInitialized);
                Assert.Equal(2, body.MaxStack);
                Assert.Equal(bodyBytes.Length, body.Size);

                var ilBytes = body.GetILBytes();
                AssertEx.Equal(new byte[]
                {
                    0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                    0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                    0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                    0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                    0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                    0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                    0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                    0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x2B, 0xFE
                }, ilBytes);
            }
        }

        [Fact]
        public void LocAlloc()
        {
            var streamBuilder = new BlobBuilder();
            var codeBuilder = new BlobBuilder();
            var flowBuilder = new ControlFlowBuilder();

            var il = new byte[]
            {
                0x1A,                         // ldc.i4.0
                0xFE, 0x0F,                   // localloc
                0x28, 0x01, 0x00, 0x00, 0x06, // call 0x06000001
                0x2A                          // ret
            };

            var streamEncoder = new MethodBodyStreamEncoder(streamBuilder);
            var methodBody = streamEncoder.AddMethodBody(
                il.Length,
                maxStack: 2,
                localVariablesSignature: default,
                attributes: MethodBodyAttributes.InitLocals,
                hasDynamicStackAllocation: true);

            Assert.Equal(0, methodBody.Offset);
            Assert.Null(methodBody.ExceptionRegions.Builder);
            Assert.False(methodBody.ExceptionRegions.HasSmallFormat);

            new BlobWriter(methodBody.Instructions).WriteBytes(il);

            var bodyBytes = streamBuilder.ToArray();

            AssertEx.Equal(new byte[]
            {
                0x13, 0x30,                   // flags and header size
                0x02, 0x00,                   // max stack
                0x09, 0x00, 0x00, 0x00,       // code size
                0x00, 0x00, 0x00, 0x00,       // local variable signature

                0x1A,                         // ldc.i4.0
                0xFE, 0x0F,                   // localloc
                0x28, 0x01, 0x00, 0x00, 0x06, // call 0x06000001
                0x2A                          // ret
            }, bodyBytes);
        }

        [Fact]
        public void LocAlloc_WithInstructionEncoder()
        {
            var streamBuilder = new BlobBuilder();
            var codeBuilder = new BlobBuilder();
            var flowBuilder = new ControlFlowBuilder();

            var il = new InstructionEncoder(codeBuilder, flowBuilder);

            il.OpCode(ILOpCode.Ldc_i4_4);
            il.OpCode(ILOpCode.Localloc);
            il.Call(MetadataTokens.MethodDefinitionHandle(1));
            il.OpCode(ILOpCode.Ret);

            var streamEncoder = new MethodBodyStreamEncoder(streamBuilder);
            int bodyOffset = streamEncoder.AddMethodBody(
                il,
                maxStack: 2,
                localVariablesSignature: default,
                attributes: MethodBodyAttributes.InitLocals,
                hasDynamicStackAllocation: true);

            var bodyBytes = streamBuilder.ToArray();

            AssertEx.Equal(new byte[]
            {
                0x13, 0x30,                   // flags and header size
                0x02, 0x00,                   // max stack
                0x09, 0x00, 0x00, 0x00,       // code size
                0x00, 0x00, 0x00, 0x00,       // local variable signature

                0x1A,                         // ldc.i4.0
                0xFE, 0x0F,                   // localloc
                0x28, 0x01, 0x00, 0x00, 0x06, // call 0x06000001
                0x2A                          // ret
            }, bodyBytes);

            fixed (byte* bodyPtr = &bodyBytes[0])
            {
                MethodBodyBlock body;
                // SAFETY: To be audited
                unsafe
                {
                    body = MethodBodyBlock.Create(new BlobReader(bodyPtr, bodyBytes.Length));
                }

                Assert.Equal(0, body.ExceptionRegions.Length);
                Assert.Equal(default, body.LocalSignature);
                Assert.Equal(2, body.MaxStack);
                Assert.True(body.LocalVariablesInitialized);
                Assert.Equal(bodyBytes.Length, body.Size);

                var ilBytes = body.GetILBytes();
                AssertEx.Equal(new byte[]
                {
                    0x1A,                         // ldc.i4.0
                    0xFE, 0x0F,                   // localloc
                    0x28, 0x01, 0x00, 0x00, 0x06, // call 0x06000001
                    0x2A                          // ret
                }, ilBytes);
            }
        }

        [Fact]
        public void Branches1()
        {
            var flowBuilder = new ControlFlowBuilder();

            var l0 = flowBuilder.AddLabel();
            var l64 = flowBuilder.AddLabel();
            var l255 = flowBuilder.AddLabel();

            flowBuilder.MarkLabel(0, l0);
            flowBuilder.MarkLabel(64, l64);
            flowBuilder.MarkLabel(255, l255);

            flowBuilder.AddBranch(1, l255, 4, 0, ILOpCode.Bge);
            flowBuilder.AddBranch(17, l0, 1, 16, ILOpCode.Bge_un_s); // blob boundary
            flowBuilder.AddBranch(34, l255, 4, 33, ILOpCode.Ble);    // blob boundary
            flowBuilder.AddBranch(39, l0, 1, 38, ILOpCode.Ble_un_s); // branches immediately next to each other
            flowBuilder.AddBranch(41, l255, 4, 40, ILOpCode.Blt);    // branches immediately next to each other
            flowBuilder.AddBranch(47, l64, 1, 46, ILOpCode.Blt_un_s);
            flowBuilder.AddBranch(255, l0, 4, 254, ILOpCode.Brfalse); // long branch at the end

            var dstBuilder = new BlobBuilder();
            var srcBuilder = new BlobBuilder(capacity: 17);
            WriteFakeILWithBranches(srcBuilder, flowBuilder, size: 259);

            flowBuilder.CopyCodeAndFixupBranches(srcBuilder, dstBuilder);

            AssertEx.Equal(new byte[]
            {
                (byte)ILOpCode.Bge, 0xFA, 0x00, 0x00, 0x00,
                0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                (byte)ILOpCode.Bge_un_s, 0xEE,
                0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                (byte)ILOpCode.Ble, 0xD9, 0x00, 0x00, 0x00,
                (byte)ILOpCode.Ble_un_s, 0xD8,
                (byte)ILOpCode.Blt, 0xD2, 0x00, 0x00, 0x00,
                0x01,
                (byte)ILOpCode.Blt_un_s, 0x10,
                0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01,
                (byte)ILOpCode.Brfalse, 0xFD, 0xFE, 0xFF, 0xFF,
            }, dstBuilder.ToArray());
        }

        [Fact]
        public void AddMethodBody_MixedOpCodeAndCodeBuilderWritesAcrossChunkBoundaries()
        {
            // Explicitly use a 256-byte chunk capacity (the BlobBuilder default) so the test
            // remains deterministic even if BlobBuilder's default capacity ever changes.
            const int chunkSize = 256;
            var codeBuilder = new BlobBuilder(chunkSize);
            var flowBuilder = new ControlFlowBuilder();
            var il = new InstructionEncoder(codeBuilder, flowBuilder);
            var doneLabel = il.DefineLabel();

            for (int i = 0; i < 30; i++)
            {
                var skipLabel = il.DefineLabel();

                il.OpCode(ILOpCode.Ldarg_s);
                codeBuilder.WriteByte(3);

                il.OpCode(ILOpCode.Ldarg_s);
                codeBuilder.WriteByte(0);

                il.OpCode(ILOpCode.Ceq);
                il.Branch(ILOpCode.Brfalse_s, skipLabel);
                il.LoadString(MetadataTokens.UserStringHandle(i + 1));
                il.Branch(ILOpCode.Br, doneLabel);
                il.MarkLabel(skipLabel);
            }

            il.MarkLabel(doneLabel);
            il.OpCode(ILOpCode.Ret);

            var ilStream = new BlobBuilder();
            var bodyEncoder = new MethodBodyStreamEncoder(ilStream);
            bodyEncoder.AddMethodBody(il, maxStack: 8);

            var streamBytes = ilStream.ToArray();

            // Use MethodBodyBlock to decode the header and extract the IL bytes,
            // rather than hard-coding the fat-header size.
            byte[] ilBytes;
            fixed (byte* streamPtr = &streamBytes[0])
            {
                MethodBodyBlock body;
                // SAFETY: To be audited
                unsafe
                {
                    body = MethodBodyBlock.Create(new BlobReader(streamPtr, streamBytes.Length));
                }
                ilBytes = body.GetILBytes()!;
            }

            int pos = 0;
            int ldargCount = 0;
            while (pos < ilBytes.Length)
            {
                switch (ilBytes[pos])
                {
                    case (byte)ILOpCode.Ldarg_s:
                        ldargCount++;
                        byte argIndex = ilBytes[pos + 1];
                        int expected = (ldargCount % 2 == 1) ? 3 : 0;
                        Assert.Equal(expected, argIndex);
                        pos += 2;
                        break;

                    case 0xFE: // first byte of a 2-byte opcode (ceq = 0xfe01)
                        Assert.Equal(unchecked((byte)ILOpCode.Ceq), ilBytes[pos + 1]);
                        pos += 2;
                        break;

                    case (byte)ILOpCode.Ldstr:
                    case (byte)ILOpCode.Br:
                        pos += 5;
                        break;

                    case (byte)ILOpCode.Brfalse_s:
                        pos += 2;
                        break;

                    case (byte)ILOpCode.Ret:
                        pos += 1;
                        break;

                    default:
                        Assert.Fail($"Unexpected opcode 0x{ilBytes[pos]:X2} at IL offset {pos}.");
                        break;
                }
            }

            Assert.Equal(ilBytes.Length, pos);
            Assert.Equal(60, ldargCount);
        }

        [Fact]
        public void AddMethodBody_ShortBranchOperandAtChunkBoundary()
        {
            // Force a short-branch operand to land at the very last byte of the first
            // BlobBuilder chunk (offset 255 in a 256-byte chunk).

            // Use an explicit 256-byte chunk capacity so the boundary is deterministic.
            const int chunkCapacity = 256;
            var codeBuilder = new BlobBuilder(chunkCapacity);
            var flowBuilder = new ControlFlowBuilder();
            var il = new InstructionEncoder(codeBuilder, flowBuilder);
            var skipLabel = il.DefineLabel();

            // 253 nops + ldc.i4.0 = 254 bytes  →  brfalse.s opcode at offset 254,
            // operand placeholder at offset 255 (last byte of the first chunk).
            for (int i = 0; i < 253; i++)
            {
                il.OpCode(ILOpCode.Nop);
            }

            il.OpCode(ILOpCode.Ldc_i4_0);            // push 0 so brfalse.s is taken
            il.Branch(ILOpCode.Brfalse_s, skipLabel); // opcode at 254, operand at 255

            // This instruction starts at the very beginning of the second chunk (offset 256).
            // Before the fix, the first byte of this chunk would be skipped during branch fixup.
            il.OpCode(ILOpCode.Ldc_i4_1);            // unreachable, but validates byte at 256

            il.MarkLabel(skipLabel);                  // skipLabel at offset 257
            il.OpCode(ILOpCode.Ret);

            var ilStream = new BlobBuilder();
            var bodyEncoder = new MethodBodyStreamEncoder(ilStream);
            bodyEncoder.AddMethodBody(il, maxStack: 8);

            var streamBytes = ilStream.ToArray();
            byte[] ilBytes;
            fixed (byte* streamPtr = &streamBytes[0])
            {
                MethodBodyBlock body;
                // SAFETY: To be audited
                unsafe
                {
                    body = MethodBodyBlock.Create(new BlobReader(streamPtr, streamBytes.Length));
                }
                ilBytes = body.GetILBytes()!;
            }

            Assert.Equal(258, ilBytes.Length);

            // Verify the nops
            for (int i = 0; i < 253; i++)
            {
                Assert.Equal((byte)ILOpCode.Nop, ilBytes[i]);
            }

            // Verify ldc.i4.0 + brfalse.s opcode
            Assert.Equal((byte)ILOpCode.Ldc_i4_0, ilBytes[253]);
            Assert.Equal((byte)ILOpCode.Brfalse_s, ilBytes[254]);

            // Verify the branch operand was correctly fixed up:
            // distance = skipLabel(257) - end-of-instruction(256) = 1
            Assert.Equal(1, (sbyte)ilBytes[255]);

            // Verify the first byte of the second chunk was NOT skipped.
            Assert.Equal((byte)ILOpCode.Ldc_i4_1, ilBytes[256]);
            Assert.Equal((byte)ILOpCode.Ret, ilBytes[257]);
        }

        [Fact]
        public void BranchErrors()
        {
            var codeBuilder = new BlobBuilder();

            var il = new InstructionEncoder(codeBuilder);
            Assert.Throws<InvalidOperationException>(() => il.DefineLabel());

            il = new InstructionEncoder(codeBuilder, new ControlFlowBuilder());
            il.DefineLabel();
            il.DefineLabel();
            var l2 = il.DefineLabel();

            var flowBuilder = new ControlFlowBuilder();
            il = new InstructionEncoder(codeBuilder, flowBuilder);
            var l0 = il.DefineLabel();

            AssertExtensions.Throws<ArgumentException>("opCode", () => il.Branch(ILOpCode.Nop, l0));
            Assert.Throws<ArgumentNullException>(() => il.Branch(ILOpCode.Br, default(LabelHandle)));
            AssertExtensions.Throws<ArgumentException>("label", () => il.Branch(ILOpCode.Br, l2));
        }

        [Fact]
        public void BranchErrors_UnmarkedLabel()
        {
            var streamBuilder = new BlobBuilder();
            var codeBuilder = new BlobBuilder();
            var flowBuilder = new ControlFlowBuilder();

            var il = new InstructionEncoder(codeBuilder, flowBuilder);
            var l = il.DefineLabel();
            il.Branch(ILOpCode.Br_s, l);
            il.OpCode(ILOpCode.Ret);

            Assert.Throws<InvalidOperationException>(() => new MethodBodyStreamEncoder(streamBuilder).AddMethodBody(il));
        }
    }
}
