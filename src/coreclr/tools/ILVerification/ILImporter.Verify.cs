// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;

using Internal.TypeSystem;
using Internal.TypeSystem.Ecma;

using ILVerify;

#pragma warning disable IDE0060

namespace Internal.IL
{
    class VerificationException : Exception
    {
        public VerificationException()
        {
        }
    }

    class LocalVerificationException : VerificationException
    {
        public LocalVerificationException()
        {
        }
    }

    class VerifierException : Exception
    {
        internal VerifierException(string message)
            : this(VerifierError.None, message)
        {
        }

        internal VerifierException(VerifierError code, string message)
            : base(message)
        {
            Code = code;
        }

        internal VerifierError Code { get; }
    }

    partial class ILImporter
    {
        readonly MethodDesc _method;
        readonly MethodSignature _methodSignature;
        readonly TypeSystemContext _typeSystemContext;

        readonly TypeDesc _thisType;

        readonly MethodIL _methodIL;
        readonly byte[] _ilBytes;
        readonly LocalVariableDefinition[] _locals;

        readonly bool _initLocals;
        readonly int _maxStack;

        bool[] _instructionBoundaries; // For IL verification

        static readonly StackValue[] s_emptyStack = new StackValue[0];
        StackValue[] _stack = s_emptyStack;
        int _stackTop = 0;

        bool _isThisInitialized;
        bool _modifiesThisPtr;
        bool _trackObjCtorState;

        bool[] _validTargetOffsets;

        int? _delegateCreateStart;

        class ExceptionRegion
        {
            public ILExceptionRegion ILRegion;
        };
        ExceptionRegion[] _exceptionRegions;

        [Flags]
        enum Prefix
        {
            ReadOnly    = 0x01,
            Unaligned   = 0x02,
            Volatile    = 0x04,
            Tail        = 0x08,
            Constrained = 0x10,
            No          = 0x20,
        }
        Prefix _pendingPrefix;
        TypeDesc _constrained;

        int _currentInstructionOffset;
        Dictionary<(int Offset, VerifierError Error, string Found, string Expected),
            (int Visit, int Count, int Reported)> _verificationErrors;
        int _verificationVisit;

        class BasicBlock
        {
            // Common fields
            public enum ImportState : byte
            {
                Unmarked,
                IsPending,
                WasVerified
            }

            public BasicBlock Next;

            public int StartOffset;
            public ImportState State = ImportState.Unmarked;

            public StackValue[] EntryStack;
            public StackValue[] EntryLifetimeMemory;
            public bool IsThisInitialized = false;

            public bool TryStart;
            public bool FilterStart;
            public bool HandlerStart;

            //these point to the direct enclosing items in _exceptionRegions
            public int? TryIndex;
            public int? HandlerIndex;
            public int? FilterIndex;

            // Used for Backward Branch Constraint
            public bool HasPredecessorWithLowerOffset = false;

            public int ErrorCount
            {
                get;
                private set;
            }
            public void IncrementErrorCount()
            {
                ErrorCount++;
            }
        };

        void EmptyTheStack() => _stackTop = 0;

        void Push(StackValue value)
        {
            FatalCheck(_stackTop < _maxStack, VerifierError.StackOverflow);

            if (_stackTop >= _stack.Length)
                Array.Resize(ref _stack, 2 * _stackTop + 3);
            _stack[_stackTop++] = value;
        }

        StackValue Pop(bool allowUninitThis = false)
        {
            FatalCheck(_stackTop > 0, VerifierError.StackUnderflow);

            var stackValue = _stack[--_stackTop];

            if (!allowUninitThis)
                Check(!_trackObjCtorState || !stackValue.IsThisPtr || _isThisInitialized, VerifierError.UninitStack, stackValue);

            return stackValue;
        }

        public ILImporter(MethodDesc method, MethodIL methodIL)
        {
            _typeSystemContext = method.Context;

            // Instantiate method and its owning type
            var instantiatedType = method.OwningType;
            var instantiatedMethod = method;
            if (instantiatedType.HasInstantiation)
            {
                Instantiation genericTypeInstantiation = InstantiatedGenericParameter.CreateGenericTypeInstantiaton(instantiatedType.Instantiation);
                instantiatedType = _typeSystemContext.GetInstantiatedType((MetadataType)instantiatedType, genericTypeInstantiation);
                instantiatedMethod = _typeSystemContext.GetMethodForInstantiatedType(instantiatedMethod.GetTypicalMethodDefinition(), (InstantiatedType)instantiatedType);
            }

            if (instantiatedMethod.HasInstantiation)
            {
                Instantiation genericMethodInstantiation = InstantiatedGenericParameter.CreateGenericMethodInstantiation(
                    instantiatedType.Instantiation, instantiatedMethod.Instantiation);
                instantiatedMethod = _typeSystemContext.GetInstantiatedMethod(instantiatedMethod, genericMethodInstantiation);
            }
            _method = instantiatedMethod;

            _methodSignature = _method.Signature;
            _methodIL = method == instantiatedMethod ? methodIL : new InstantiatedMethodIL(instantiatedMethod, methodIL);

            // Determine this type
            if (!_method.Signature.IsStatic)
            {
                _thisType = instantiatedType;

                // ECMA-335 II.13.3 Methods of value types, P. 164:
                // ... By contrast, instance and virtual methods of value types shall be coded to expect a
                // managed pointer(see Partition I) to an unboxed instance of the value type. ...
                if (_thisType.IsValueType)
                    _thisType = _thisType.MakeByRefType();
            }

            _initLocals = _methodIL.IsInitLocals;

            _maxStack = _methodIL.MaxStack;

            _isThisInitialized = false;
            _trackObjCtorState = !_methodSignature.IsStatic && _method.IsConstructor && !method.OwningType.IsValueType;

            _ilBytes = _methodIL.GetILBytes();
            _locals = _methodIL.GetLocals();

            var ilExceptionRegions = _methodIL.GetExceptionRegions();
            _exceptionRegions = new ExceptionRegion[ilExceptionRegions.Length];
            for (int i = 0; i < ilExceptionRegions.Length; i++)
            {
                _exceptionRegions[i] = new ExceptionRegion() { ILRegion = ilExceptionRegions[i] };
            }
        }

        public Action<ErrorArgument[], VerifierError> ReportVerificationError { set; private get; }

        public bool SanityChecks { set; private get; }

        // Report the rules that valid IL must follow, and not some rules only for verifiable IL (ECMA-335 III.1.8).
        public bool ValidationOnly { set; private get; }

        public void Verify()
        {
            // Check code size before any other processing
            FatalCheck(_ilBytes.Length > 0, VerifierError.CodeSizeZero);

            _instructionBoundaries = new bool[_ilBytes.Length];

            FindBasicBlocks();
            InitialPass();
            VerifyExceptionRegions();
            FindEnclosingExceptionRegions();

            // ECMA-335 I.12.4.2.8.1 forbids filters and handlers at method entry.
            _currentInstructionOffset = 0;
            Check(!_basicBlocks[0].HandlerIndex.HasValue, VerifierError.FallthroughIntoHandler);
            Check(!_basicBlocks[0].FilterIndex.HasValue, VerifierError.FallthroughIntoFilter);

            try
            {
                InitializeLifetimes();
                ImportBasicBlocks();
            }
            finally
            {
                ReportLifetimeErrors();
            }
        }

        private void FindEnclosingExceptionRegions()
        {
            for (int i = 0; i < _basicBlocks.Length; i++)
            {
                if (_basicBlocks[i] == null)
                    continue;

                var basicBlock = _basicBlocks[i];
                var offset = basicBlock.StartOffset;

                for (int j = 0; j < _exceptionRegions.Length; j++)
                {
                    var r = _exceptionRegions[j].ILRegion;
                    // Check if offset is within the range [TryOffset, TryOffset + TryLength[
                    if (r.TryOffset <= offset && offset < r.TryOffset + r.TryLength)
                    {
                        if (!basicBlock.TryIndex.HasValue)
                        {
                            basicBlock.TryIndex = j;
                        }
                        else
                        {
                            var currentlySelected = _exceptionRegions[basicBlock.TryIndex.Value].ILRegion;
                            var probeItem = _exceptionRegions[j].ILRegion;

                            if (currentlySelected.TryOffset < probeItem.TryOffset &&
                                currentlySelected.TryOffset + currentlySelected.TryLength >= probeItem.TryOffset + probeItem.TryLength)
                            {
                                basicBlock.TryIndex = j;
                            }
                        }
                    }
                    // Check if offset is within the range [HandlerOffset, HandlerOffset + HandlerLength[
                    if (r.HandlerOffset <= offset && offset < r.HandlerOffset + r.HandlerLength)
                    {
                        if (!basicBlock.HandlerIndex.HasValue)
                        {
                            basicBlock.HandlerIndex = j;
                        }
                        else
                        {
                            var currentlySelected = _exceptionRegions[basicBlock.HandlerIndex.Value].ILRegion;
                            var probeItem = _exceptionRegions[j].ILRegion;

                            if (currentlySelected.HandlerOffset < probeItem.HandlerOffset &&
                                currentlySelected.HandlerOffset + currentlySelected.HandlerLength >= probeItem.HandlerOffset + probeItem.HandlerLength)
                            {
                                basicBlock.HandlerIndex = j;
                            }
                        }
                    }
                    // Check if offset is within the range [FilterOffset, HandlerOffset[
                    if (r.FilterOffset != -1 && r.FilterOffset <= offset && offset < r.HandlerOffset)
                    {
                        if (!basicBlock.FilterIndex.HasValue)
                        {
                            basicBlock.FilterIndex = j;
                        }
                    }
                }

                // Empty regions can mark an entry without enclosing the block. Do not
                // initialize an EH entry stack from an unrelated enclosing region.
                basicBlock.TryStart &= basicBlock.TryIndex.HasValue &&
                    _exceptionRegions[basicBlock.TryIndex.Value].ILRegion.TryOffset == offset;
                basicBlock.HandlerStart &= basicBlock.HandlerIndex.HasValue &&
                    _exceptionRegions[basicBlock.HandlerIndex.Value].ILRegion.HandlerOffset == offset;
                basicBlock.FilterStart &= basicBlock.FilterIndex.HasValue &&
                    _exceptionRegions[basicBlock.FilterIndex.Value].ILRegion.FilterOffset == offset;
            }
        }

        /// <summary>
        /// Checks whether the method's il modifies the this pointer and builds up the
        /// array of valid target offsets.
        /// </summary>
        private void InitialPass()
        {
            _modifiesThisPtr = false;
            _validTargetOffsets = new bool[_ilBytes.Length];

            bool previousWasPrefix = false;

            _currentOffset = 0;

            while (_currentOffset < _ilBytes.Length)
            {
                if (!previousWasPrefix) // The instruction following a prefix is not a valid branch target.
                    _validTargetOffsets[_currentOffset] = true;

                ILOpcode opCode = (ILOpcode)ReadILByte();

                previousWasPrefix = false;
            again:
                switch (opCode)
                {
                    // Check this pointer modification
                    case ILOpcode.starg_s:
                    case ILOpcode.ldarga_s:
                        if (ReadILByte() == 0)
                        {
                            _modifiesThisPtr = true;
                            break;
                        }
                        break;
                    case ILOpcode.starg:
                    case ILOpcode.ldarga:
                        if (ReadILUInt16() == 0)
                        {
                            _modifiesThisPtr = true;
                            break;
                        }
                        break;

                    // Keep track of prefixes
                    case ILOpcode.unaligned:
                    case ILOpcode.no:
                        previousWasPrefix = true;
                        SkipIL(1);
                        continue;
                    case ILOpcode.constrained:
                        previousWasPrefix = true;
                        SkipIL(4);
                        continue;
                    case ILOpcode.tail:
                    case ILOpcode.volatile_:
                    case ILOpcode.readonly_:
                        previousWasPrefix = true;
                        continue;

                    // Check for block predecessors with lower il offset
                    case ILOpcode.br:
                    case ILOpcode.leave:
                        MarkPredecessorWithLowerOffset((int)ReadILUInt32());
                        continue;
                    case ILOpcode.brfalse:
                    case ILOpcode.brtrue:
                    case ILOpcode.beq:
                    case ILOpcode.bge:
                    case ILOpcode.bgt:
                    case ILOpcode.ble:
                    case ILOpcode.blt:
                    case ILOpcode.bne_un:
                    case ILOpcode.bge_un:
                    case ILOpcode.bgt_un:
                    case ILOpcode.ble_un:
                    case ILOpcode.blt_un:
                        MarkPredecessorWithLowerOffset((int)ReadILUInt32());
                        break;
                    case ILOpcode.br_s:
                    case ILOpcode.leave_s:
                        MarkPredecessorWithLowerOffset((sbyte)ReadILByte());
                        continue;
                    case ILOpcode.brfalse_s:
                    case ILOpcode.brtrue_s:
                    case ILOpcode.beq_s:
                    case ILOpcode.bge_s:
                    case ILOpcode.bgt_s:
                    case ILOpcode.ble_s:
                    case ILOpcode.blt_s:
                    case ILOpcode.bne_un_s:
                    case ILOpcode.bge_un_s:
                    case ILOpcode.bgt_un_s:
                    case ILOpcode.ble_un_s:
                    case ILOpcode.blt_un_s:
                        MarkPredecessorWithLowerOffset((sbyte)ReadILByte());
                        break;
                    case ILOpcode.switch_:
                        {
                            uint count = ReadILUInt32();
                            int[] jmpDeltas = new int[count];
                            for (uint i = 0; i < count; i++)
                                jmpDeltas[i] = (int)ReadILUInt32();

                            foreach (int delta in jmpDeltas)
                                MarkPredecessorWithLowerOffset(delta);
                        }
                        break;

                    // Skip all other Opcodes
                    case ILOpcode.ret:
                    case ILOpcode.throw_:
                    case ILOpcode.rethrow:
                    case ILOpcode.endfinally:
                    case ILOpcode.endfilter:
                        continue;
                    case ILOpcode.ldarg_s:
                    case ILOpcode.ldloc_s:
                    case ILOpcode.ldloca_s:
                    case ILOpcode.stloc_s:
                    case ILOpcode.ldc_i4_s:
                        SkipIL(1);
                        break;
                    case ILOpcode.ldarg:
                    case ILOpcode.ldloc:
                    case ILOpcode.ldloca:
                    case ILOpcode.stloc:
                        SkipIL(2);
                        break;
                    case ILOpcode.ldc_i4:
                    case ILOpcode.ldc_r4:
                    case ILOpcode.call:
                    case ILOpcode.calli:
                    case ILOpcode.callvirt:
                    case ILOpcode.cpobj:
                    case ILOpcode.ldobj:
                    case ILOpcode.ldstr:
                    case ILOpcode.newobj:
                    case ILOpcode.castclass:
                    case ILOpcode.isinst:
                    case ILOpcode.unbox:
                    case ILOpcode.ldfld:
                    case ILOpcode.ldflda:
                    case ILOpcode.stfld:
                    case ILOpcode.ldsfld:
                    case ILOpcode.ldsflda:
                    case ILOpcode.stsfld:
                    case ILOpcode.stobj:
                    case ILOpcode.box:
                    case ILOpcode.newarr:
                    case ILOpcode.ldelema:
                    case ILOpcode.ldelem:
                    case ILOpcode.stelem:
                    case ILOpcode.unbox_any:
                    case ILOpcode.refanyval:
                    case ILOpcode.mkrefany:
                    case ILOpcode.ldtoken:
                    case ILOpcode.ldftn:
                    case ILOpcode.ldvirtftn:
                    case ILOpcode.initobj:
                    case ILOpcode.sizeof_:
                        SkipIL(4);
                        break;
                    case ILOpcode.jmp:
                        SkipIL(4);
                        continue;
                    case ILOpcode.ldc_i8:
                    case ILOpcode.ldc_r8:
                        SkipIL(8);
                        break;
                    case ILOpcode.prefix1:
                        opCode = (ILOpcode)(0x100 + ReadILByte());
                        goto again;
                    default:
                        break;
                }

                if (_currentOffset < _basicBlocks.Length)
                {
                    var fallthrough = _basicBlocks[_currentOffset];
                    if (fallthrough != null)
                        MarkPredecessorWithLowerOffset(0);
                }
            }
        }

        void MarkPredecessorWithLowerOffset(int delta)
        {
            if (delta >= 0)
                _basicBlocks[_currentOffset + delta].HasPredecessorWithLowerOffset = true;
        }

        void AbortBasicBlockVerification()
        {
            throw new LocalVerificationException();
        }

        void AbortMethodVerification()
        {
            throw new VerificationException();
        }

        // Check whether the condition is true. If not, terminate the verification of current method.
        void FatalCheck(bool cond, VerifierError error)
        {
            if (!Check(cond, error))
                AbortMethodVerification();
        }

        // Check whether the condition is true. If not, terminate the verification of current method.
        void FatalCheck(bool cond, VerifierError error, StackValue found)
        {
            if (!Check(cond, error, found))
                AbortMethodVerification();
        }

        // Check whether the condition is true. If not, terminate the verification of current method.
        void FatalCheck(bool cond, VerifierError error, StackValue found, StackValue expected)
        {
            if (!Check(cond, error, found, expected))
                AbortMethodVerification();
        }

        // If not, report verification error and continue verification.
        void Invalid(VerifierError error) => Invalid(error, null, null);

        void Invalid(VerifierError error, object found) => Invalid(error, found, null);

        void Invalid(VerifierError error, object found, object expected)
        {
            // Repeated errors must still prevent ordinary control-flow propagation.
            _currentBasicBlock?.IncrementErrorCount();

            string foundText = found?.ToString();
            string expectedText = expected?.ToString();
            if (_currentBasicBlock is not null)
            {
                var key = (_currentInstructionOffset, error, foundText, expectedText);
                _verificationErrors ??= new();
                _verificationErrors.TryGetValue(key, out var state);
                int count = state.Visit == _verificationVisit ? state.Count + 1 : 1;
                _verificationErrors[key] = (_verificationVisit, count, Math.Max(count, state.Reported));
                if (count <= state.Reported)
                    return;
            }

            var args = new ErrorArgument[expected is not null ? 3 : found is not null ? 2 : 1];
            args[0] = new ErrorArgument("Offset", _currentInstructionOffset);
            if (found is not null)
                args[1] = new ErrorArgument("Found", foundText);
            if (expected is not null)
                args[2] = new ErrorArgument("Expected", expectedText);
            ReportVerificationError(args, error);
        }

        // Check whether the condition is true. If not, report verification error and continue verification.
        bool Check(bool cond, VerifierError error)
        {
            if (!cond)
                Invalid(error);
            return cond;
        }

        bool Check(bool cond, VerifierError error, StackValue found)
        {
            if (!cond)
                Invalid(error, found);
            return cond;
        }

        bool Check(bool cond, VerifierError error, StackValue found, StackValue expected)
        {
            if (!cond)
                Invalid(error, found, expected);
            return cond;
        }

        void Unverifiable(VerifierError error)
        {
            if (!ValidationOnly)
                Invalid(error);
        }

        void CheckIsNumeric(StackValue value)
        {
            if (!Check(StackValueKind.Int32 <= value.Kind && value.Kind <= StackValueKind.Float,
                VerifierError.ExpectedNumericType, value))
            {
                AbortBasicBlockVerification();
            }
        }

        void CheckIsInteger(StackValue value)
        {
            if (!Check(StackValueKind.Int32 <= value.Kind && value.Kind <= StackValueKind.NativeInt,
                VerifierError.ExpectedIntegerType, value))
            {
                AbortBasicBlockVerification();
            }
        }

        void CheckIsIndex(StackValue value)
        {
            if (!Check(value.Kind == StackValueKind.Int32 || value.Kind == StackValueKind.NativeInt,
                VerifierError.StackUnexpected /* TODO: ExpectedIndex */, value))
            {
                AbortBasicBlockVerification();
            }
        }

        void CheckIsByRef(StackValue value)
        {
            if (!Check(value.Kind == StackValueKind.ByRef, VerifierError.StackByRef, value))
            {
                AbortBasicBlockVerification();
            }
        }

        void CheckIsArray(StackValue value)
        {
            if (!Check((value.Kind == StackValueKind.ObjRef) && ((value.Type == null) || value.Type.IsSzArray),
                VerifierError.ExpectedArray /* , value */))
            {
                AbortBasicBlockVerification();
            }
        }

        void CheckIsAssignable(StackValue src, StackValue dst, VerifierError error = VerifierError.StackUnexpected)
        {
            if (!IsAssignable(src, dst))
                Invalid(error, src, dst);
        }

        private void CheckIsValidLeaveTarget(BasicBlock src, BasicBlock target)
        {
            if (!_validTargetOffsets[target.StartOffset])
            {
                Invalid(VerifierError.BadJumpTarget);
                return;
            }

            // If the source is within filter, target shall be within the same
            if (src.FilterIndex.HasValue && src.FilterIndex != target.FilterIndex)
            {
                Invalid(VerifierError.LeaveOutOfFilter);
            }

            // If the source is within fault handler or finally handler, target shall be within the same
            if (src.HandlerIndex.HasValue && src.HandlerIndex != target.HandlerIndex)
            {
                var regionKind = _exceptionRegions[src.HandlerIndex.Value].ILRegion.Kind;
                if (regionKind == ILExceptionRegionKind.Fault)
                    Invalid(VerifierError.LeaveOutOfFault);
                else if (regionKind == ILExceptionRegionKind.Finally)
                    Invalid(VerifierError.LeaveOutOfFinally);
            }

            // If the source is within a try block, target shall be within the same or an enclosing try block
            // or the first instruction of a disjoint try block
            // or not within any try block
            bool invalidLeaveIntoTry = false;
            if (src.TryIndex.HasValue && src.TryIndex != target.TryIndex)
            {
                if (target.TryIndex.HasValue)
                {
                    ref var srcRegion = ref _exceptionRegions[src.TryIndex.Value].ILRegion;
                    ref var targetRegion = ref _exceptionRegions[target.TryIndex.Value].ILRegion;

                    // Target is not enclosing source
                    if (targetRegion.TryOffset > srcRegion.TryOffset ||
                        src.StartOffset >= targetRegion.TryOffset + targetRegion.TryLength)
                    {
                        // Target is not first instruction
                        if (target.StartOffset != targetRegion.TryOffset)
                        {
                            Invalid(VerifierError.LeaveIntoTry);
                            invalidLeaveIntoTry = true;
                        }
                        else if (srcRegion.TryOffset <= targetRegion.TryOffset &&
                            srcRegion.TryOffset + srcRegion.TryLength > targetRegion.TryOffset) // Source is enclosing target
                        {
                            if (!IsDirectChildRegion(src, target))
                            {
                                Invalid(VerifierError.LeaveIntoTry);
                                invalidLeaveIntoTry = true;
                            }
                        }
                        else if (!IsDisjointTryBlock(ref targetRegion, ref srcRegion))
                        {
                            Invalid(VerifierError.LeaveIntoTry);
                            invalidLeaveIntoTry = true;
                        }
                    }
                }
            }

            // If the source is within a catch or filtered handler, target shall be within same catch or filtered handler
            // or within the associated try block
            // or within a try block enclosing the catch / filtered handler
            // or the first instruction of a disjoint try block
            // or not within any try block
            if (src.HandlerIndex.HasValue && src.HandlerIndex != target.HandlerIndex)
            {
                if (target.TryIndex.HasValue)
                {
                    ref var srcRegion = ref _exceptionRegions[src.HandlerIndex.Value].ILRegion;
                    ref var targetRegion = ref _exceptionRegions[target.TryIndex.Value].ILRegion;

                    // If target is not associated try block, and not enclosing srcRegion
                    if (target.TryIndex != src.HandlerIndex &&
                        (targetRegion.TryOffset > srcRegion.HandlerOffset ||
                        targetRegion.TryOffset + targetRegion.TryLength < srcRegion.HandlerOffset))
                    {
                        // If target is not first instruction of try, or not a direct sibling
                        if (target.StartOffset != targetRegion.TryOffset || !IsDisjointTryBlock(ref targetRegion, ref srcRegion))
                            Invalid(VerifierError.LeaveIntoTry);
                    }
                }
            }

            // If the target is within a filter or handler, source shall be within same
            if (target.HandlerIndex.HasValue && src.HandlerIndex != target.HandlerIndex)
            {
                ref var targetRegion = ref _exceptionRegions[target.HandlerIndex.Value].ILRegion;
                // If target region is not enclosing source
                if (targetRegion.HandlerOffset > src.StartOffset || targetRegion.HandlerOffset + targetRegion.HandlerLength < src.StartOffset)
                    Invalid(VerifierError.LeaveIntoHandler);
            }
            if (target.FilterIndex.HasValue && src.FilterIndex != target.FilterIndex)
            {
                ref var targetRegion = ref _exceptionRegions[target.FilterIndex.Value].ILRegion;
                var filterLength = targetRegion.HandlerOffset - targetRegion.FilterOffset;

                // If target region is not enclosing source
                if (targetRegion.FilterOffset > src.StartOffset || targetRegion.FilterOffset + filterLength < src.StartOffset)
                    Invalid(VerifierError.LeaveIntoFilter);
            }

            // If the target is within a try block (except first instruction), source shall be within same
            // or within associated handler
            if (!invalidLeaveIntoTry && target.TryIndex.HasValue && src.TryIndex != target.TryIndex)
            {
                ref var targetRegion = ref _exceptionRegions[target.TryIndex.Value].ILRegion;

                if (target.StartOffset != targetRegion.TryOffset && // Not first instruction
                    (!src.HandlerIndex.HasValue || src.HandlerIndex != target.TryIndex) && // Not associated handler
                    (targetRegion.TryOffset > src.StartOffset || targetRegion.TryOffset + targetRegion.TryLength < src.StartOffset)) // Target region does not enclose source
                    Invalid(VerifierError.LeaveIntoTry);
            }
        }

        bool IsValidBranchTarget(BasicBlock src, BasicBlock target, bool isFallthrough, bool reportErrors = true)
        {
            if (!_validTargetOffsets[target.StartOffset])
            {
                if (reportErrors)
                    Invalid(VerifierError.BadJumpTarget);
                return false;
            }

            bool isValid = true;

            if (src.TryIndex != target.TryIndex)
            {
                if (src.TryIndex == null)
                {
                    // Branching to first instruction of try-block is valid
                    if (target.StartOffset != _exceptionRegions[target.TryIndex.Value].ILRegion.TryOffset || !IsDirectChildRegion(src, target))
                    {
                        if (reportErrors)
                        {
                            Debug.Assert(!isFallthrough); // This should not be reachable by fallthrough
                            Invalid(VerifierError.BranchIntoTry);
                        }
                        isValid = false;
                    }
                }
                else if (target.TryIndex == null)
                {
                    if (reportErrors)
                    {
                        if (isFallthrough)
                            Invalid(VerifierError.FallthroughException);
                        else
                            Invalid(VerifierError.BranchOutOfTry);
                    }
                    isValid = false;
                }
                else
                {
                    ref var srcRegion = ref _exceptionRegions[src.TryIndex.Value].ILRegion;
                    ref var targetRegion = ref _exceptionRegions[target.TryIndex.Value].ILRegion;
                    // If target is inside source region
                    if (srcRegion.TryOffset <= targetRegion.TryOffset &&
                        target.StartOffset < srcRegion.TryOffset + srcRegion.TryLength)
                    {
                        // Only branching to first instruction of try-block is valid
                        if (target.StartOffset != targetRegion.TryOffset || !IsDirectChildRegion(src, target))
                        {
                            if (reportErrors)
                            {
                                Debug.Assert(!isFallthrough); // This should not be reachable by fallthrough
                                Invalid(VerifierError.BranchIntoTry);
                            }
                            isValid = false;
                        }
                    }
                    else
                    {
                        if (reportErrors)
                        {
                            if (isFallthrough)
                                Invalid(VerifierError.FallthroughException);
                            else
                                Invalid(VerifierError.BranchOutOfTry);
                        }
                        isValid = false;
                    }
                }
            }

            if (src.FilterIndex != target.FilterIndex)
            {
                if (src.FilterIndex == null)
                {
                    if (reportErrors)
                    {
                        if (isFallthrough)
                            Invalid(VerifierError.FallthroughIntoFilter);
                        else
                            Invalid(VerifierError.BranchIntoFilter);
                    }
                    isValid = false;
                }
                else if (target.FilterIndex == null)
                {
                    if (reportErrors)
                    {
                        if (isFallthrough)
                            Invalid(VerifierError.FallthroughException);
                        else
                            Invalid(VerifierError.BranchOutOfFilter);
                    }
                    isValid = false;
                }
                else
                {
                    ref var srcRegion = ref _exceptionRegions[src.FilterIndex.Value].ILRegion;
                    ref var targetRegion = ref _exceptionRegions[target.FilterIndex.Value].ILRegion;
                    if (srcRegion.FilterOffset <= targetRegion.FilterOffset)
                    {
                        if (reportErrors)
                        {
                            if (isFallthrough)
                                Invalid(VerifierError.FallthroughIntoFilter);
                            else
                                Invalid(VerifierError.BranchIntoFilter);
                        }
                        isValid = false;
                    }
                    else
                    {
                        if (reportErrors)
                        {
                            if (isFallthrough)
                                Invalid(VerifierError.FallthroughException);
                            else
                                Invalid(VerifierError.BranchOutOfFilter);
                        }
                        isValid = false;
                    }
                }
            }

            if (src.HandlerIndex != target.HandlerIndex)
            {
                if (src.HandlerIndex == null)
                {
                    if (reportErrors)
                    {
                        if (isFallthrough)
                            Invalid(VerifierError.FallthroughIntoHandler);
                        else
                            Invalid(VerifierError.BranchIntoHandler);
                    }
                    isValid = false;
                }
                else if (target.HandlerIndex == null)
                {
                    if (reportErrors)
                    {
                        if (isFallthrough)
                            Invalid(VerifierError.FallthroughException);
                        else
                        {
                            if (_exceptionRegions[src.HandlerIndex.Value].ILRegion.Kind == ILExceptionRegionKind.Finally)
                                Invalid(VerifierError.BranchOutOfFinally);
                            else
                                Invalid(VerifierError.BranchOutOfHandler);
                        }
                    }
                    isValid = false;
                }
                else
                {
                    ref var srcRegion = ref _exceptionRegions[src.HandlerIndex.Value].ILRegion;
                    ref var targetRegion = ref _exceptionRegions[target.HandlerIndex.Value].ILRegion;
                    if (srcRegion.HandlerOffset <= targetRegion.HandlerOffset)
                    {
                        if (reportErrors)
                        {
                            if (isFallthrough)
                                Invalid(VerifierError.FallthroughIntoHandler);
                            else
                                Invalid(VerifierError.BranchIntoHandler);
                        }
                        isValid = false;
                    }
                    else
                    {
                        if (reportErrors)
                        {
                            if (isFallthrough)
                                Invalid(VerifierError.FallthroughException);
                            else
                            {
                                if (srcRegion.Kind == ILExceptionRegionKind.Finally)
                                    Invalid(VerifierError.BranchOutOfFinally);
                                else
                                    Invalid(VerifierError.BranchOutOfHandler);
                            }
                        }
                        isValid = false;
                    }
                }
            }

            return isValid;
        }

        /// <summary>
        /// Checks whether the given enclosed try block is a direct child try-region of
        /// the given enclosing try block.
        /// </summary>
        /// <param name="enclosingBlock">The block enclosing the try block given by <paramref name="enclosedBlock"/>.</param>
        /// <param name="enclosedBlock">The block to check whether it is a direct child try-region of <paramref name="enclosingBlock"/>.</param>
        /// <returns>True if <paramref name="enclosedBlock"/> is a direct child try region of <paramref name="enclosingBlock"/>.</returns>
        bool IsDirectChildRegion(BasicBlock enclosingBlock, BasicBlock enclosedBlock)
        {
            ref var enclosedRegion = ref _exceptionRegions[enclosedBlock.TryIndex.Value].ILRegion;

            // Walk from enclosed try start backwards and check each BasicBlock whether it is a try-start
            for (int i = enclosedRegion.TryOffset - 1; i > enclosingBlock.StartOffset; --i)
            {
                var block = _basicBlocks[i];
                if (block == null)
                    continue;

                if (block.TryStart && block.TryIndex != enclosingBlock.TryIndex)
                {
                    ref var blockRegion = ref _exceptionRegions[block.TryIndex.Value].ILRegion;
                    // blockRegion is actually enclosing enclosedRegion
                    if (blockRegion.TryOffset + blockRegion.TryLength > enclosedRegion.TryOffset)
                        return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Checks whether the try block <paramref name="disjoint"/> is a disjoint try block relative to <paramref name="source"/>.
        /// </summary>
        /// <returns>True if <paramref name="disjoint"/> is a disjoint try block relative to <paramref name="source"/>.</returns>
        bool IsDisjointTryBlock(ref ILExceptionRegion disjoint, ref ILExceptionRegion source)
        {
            if (source.TryOffset <= disjoint.TryOffset && source.TryOffset + source.TryLength >= disjoint.TryOffset + disjoint.TryLength)
            {
                // source is enclosing disjoint
                return false;
            }

            // Walk from disjoint region backwards and check for enclosing exception regions.
            for (int i = disjoint.TryOffset - 1; i >= 0; --i)
            {
                var block = _basicBlocks[i];
                if (block == null)
                    continue;

                if (block.TryStart)
                {
                    ref var blockRegion = ref _exceptionRegions[block.TryIndex.Value].ILRegion;
                    // blockRegion is enclosing disjoint, but not source
                    if (blockRegion.TryOffset + blockRegion.TryLength > disjoint.TryOffset &&
                        (blockRegion.TryOffset > source.TryOffset || blockRegion.TryOffset + blockRegion.TryLength <= source.TryOffset))
                        return false;
                }

                if (block.HandlerStart)
                {
                    ref var blockRegion = ref _exceptionRegions[block.HandlerIndex.Value].ILRegion;
                    // blockRegion is enclosing secondRegion, but not source
                    if (blockRegion.HandlerOffset + blockRegion.HandlerLength > disjoint.TryOffset &&
                        (blockRegion.HandlerOffset > source.TryOffset || blockRegion.HandlerOffset + blockRegion.HandlerLength <= source.TryOffset))
                        return false;
                }

                if (block.FilterStart)
                {
                    ref var blockRegion = ref _exceptionRegions[block.FilterIndex.Value].ILRegion;
                    // blockRegion is enclosing secondRegion, but not source
                    var filterLength = blockRegion.HandlerOffset - blockRegion.FilterOffset;
                    if (blockRegion.FilterOffset + filterLength > disjoint.TryOffset &&
                        (blockRegion.FilterOffset > source.TryOffset || blockRegion.FilterOffset + filterLength <= source.TryOffset))
                        return false;
                }
            }

            return true;
        }

        // For now, match PEVerify type formating to make it easy to compare with baseline
        static string TypeToStringForIsAssignable(TypeDesc type)
        {
            switch (type.Category)
            {
                case TypeFlags.Boolean: return "Boolean";
                case TypeFlags.Char: return "Char";
                case TypeFlags.SByte:
                case TypeFlags.Byte: return "Byte";
                case TypeFlags.Int16:
                case TypeFlags.UInt16: return "Short";
                case TypeFlags.Int32:
                case TypeFlags.UInt32: return "Int32";
                case TypeFlags.Int64:
                case TypeFlags.UInt64: return "Long";
                case TypeFlags.Single: return "Single";
                case TypeFlags.Double: return "Double";
                case TypeFlags.IntPtr:
                case TypeFlags.UIntPtr: return "Native Int";
            }

            return StackValue.CreateFromType(type).ToString();
        }

        void CheckIsAssignable(TypeDesc src, TypeDesc dst)
        {
            if (!IsAssignable(src, dst))
            {
                Invalid(VerifierError.StackUnexpected, TypeToStringForIsAssignable(src), TypeToStringForIsAssignable(dst));
            }
        }

        void CheckIsArrayElementCompatibleWith(TypeDesc src, TypeDesc dst)
        {
            if (!IsAssignable(src, dst, true))
            {
                // TODO: Better error message
                Invalid(VerifierError.StackUnexpected, TypeToStringForIsAssignable(src));
            }
        }

        void CheckIsPointerElementCompatibleWith(TypeDesc src, TypeDesc dst)
        {
            if (!(src == dst || IsSameReducedType(src, dst)))
            {
                // TODO: Better error message
                // Invalid(VerifierError.StackUnexpected, TypeToStringForIsAssignable(src), TypeToStringForIsAssignable(dst));
                Invalid(VerifierError.StackUnexpectedArrayType, TypeToStringForIsAssignable(src));
            }
        }

        void CheckIsObjRef(TypeDesc type)
        {
            if (!IsAssignable(type, GetWellKnownType(WellKnownType.Object), false))
            {
                // TODO: Better error message
                Invalid(VerifierError.StackUnexpected, TypeToStringForIsAssignable(type));
            }
        }

        void CheckIsObjRef(StackValue value)
        {
            if (value.Kind != StackValueKind.ObjRef)
                Invalid(VerifierError.StackObjRef, value);
        }

        private void CheckIsNotPointer(TypeDesc type)
        {
            if (type.IsPointer)
                Invalid(VerifierError.UnmanagedPointer);
        }

        void CheckIsComparable(StackValue a, StackValue b, ILOpcode op)
        {
            if (!IsBinaryComparable(a, b, op))
            {
                Invalid(VerifierError.StackUnexpected, a, b);
            }
        }

        void CheckDelegateCreation(StackValue ftn, StackValue obj)
        {
            if (!_delegateCreateStart.HasValue)
            {
                Invalid(VerifierError.DelegatePattern);
                return;
            }

            int delegateStart = _delegateCreateStart.Value;

            if (_currentInstructionOffset - delegateStart == 6) // ldftn <tok> takes 6 bytes
            {
                if (GetOpcodeAt(delegateStart) != ILOpcode.ldftn)
                {
                    Invalid(VerifierError.DelegatePattern);
                    return;
                }
                if (!ftn.Method.Signature.IsStatic)
                {
                    // See "Rules for non-virtual call to a non-final virtual method" in ImportCall
                    if (ftn.Method.IsVirtual && !ftn.Method.IsFinal && !obj.IsBoxedValueType)
                    {
                        var methodTypeDef = ftn.Method.OwningType.GetTypeDefinition() as MetadataType; // Method is always considered final if owning type is sealed
                        if (methodTypeDef == null || !methodTypeDef.IsSealed)
                            Check(obj.IsThisPtr && !_modifiesThisPtr, VerifierError.LdftnNonFinalVirtual);
                    }
                }
            }
            else if (_currentInstructionOffset - _delegateCreateStart == 7) // dup, ldvirtftn <tok> takes 7 bytes
            {
                if (GetOpcodeAt(delegateStart) != ILOpcode.dup ||
                    GetOpcodeAt(delegateStart + 1) != ILOpcode.ldvirtftn)
                {
                    Invalid(VerifierError.DelegatePattern);
                    return;
                }
            }
            else
                Invalid(VerifierError.DelegatePattern);
        }

        bool IsDelegateAssignable(MethodDesc targetMethod, TypeDesc delegateType, StackValue firstArg)
        {
            var invokeMethod = delegateType.GetMethod("Invoke"u8, null);
            if (invokeMethod == null)
                return false;

            var targetSignature = targetMethod.Signature;
            var invokeSignature = invokeMethod.Signature;

            // Compare calling convention ignoring distinction between static and instance
            if ((targetSignature.Flags & ~MethodSignatureFlags.Static) != (invokeSignature.Flags & ~MethodSignatureFlags.Static))
                return false;

            // Compare return type
            if (!IsAssignable(targetSignature.ReturnType, invokeSignature.ReturnType))
                return false;

            int totalTargetArgs = targetSignature.Length + (targetSignature.IsStatic ? 0 : 1);

            // Compare signature parameters

            bool isOpenDelegate;
            if (totalTargetArgs == invokeSignature.Length)
            {
                // All arguments provided by invoke, delegate must be open.
                isOpenDelegate = true;
            }
            else if (totalTargetArgs == invokeSignature.Length + 1)
            {
                // One too few arguments provided by invoke, delegate must be closed.
                isOpenDelegate = false;
            }
            else
            {
                return false;
            }

            if (!IsDelegateReadOnlyCompatible(targetMethod, invokeMethod, isOpenDelegate))
                return false;

            // An open static delegate which takes no arguments. In that case we're done.
            if (totalTargetArgs == 0)
            {
                Debug.Assert(isOpenDelegate);
                return true;
            }

            int consumedArgs = 0;

            if (isOpenDelegate)
            {
                // If we're looking at an open delegate but the caller has provided a target it's not a match.
                if (firstArg.Type != null)
                    return false;

                consumedArgs++;
            }
            else
            {
                // If we're looking at a closed delegate but the caller has not provided a target it's not a match.
                if (firstArg.Type == null)
                    return false;
            }

            TypeDesc firstTargetArg;
            if (targetSignature.IsStatic)
            {
                // Checked above
                Debug.Assert(targetSignature.Length != 0);

                // The first argument for a static method is the first fixed arg.
                firstTargetArg = targetSignature[0];
                consumedArgs--;
            }
            else
            {
                // The type of the first argument to an instance method is from the method type.
                firstTargetArg = targetMethod.OwningType;

                // If the delegate is open and the target method is on a value type or primitive then the first argument of the invoke
                // method must be a reference to that type. So make the type we got from the reference to a ref. (We don't need to
                // do this for the closed instance case because there we got the invocation side type from the first arg passed in, i.e.
                // ref was stripped from it implicitly).
                if (isOpenDelegate && firstTargetArg.IsValueType)
                    firstTargetArg = firstTargetArg.MakeByRefType();
            }

            // For a closed delegate it is the target pushed on the stack, so compare against the stack value itself:
            // it keeps track of boxed value types, which are object references and assignable to anything they can be cast to
            // (e.g. a boxed int32 target for ToString()).
            bool firstArgAssignable = isOpenDelegate
                ? IsAssignable(invokeSignature[0], firstTargetArg)
                : IsAssignable(firstArg, StackValue.CreateObjRef(firstTargetArg));

            if (!firstArgAssignable)
                return false;

            // We better have same number of remaining args
            if (invokeSignature.Length - consumedArgs != targetSignature.Length)
                return false;

            for (int i = isOpenDelegate ? 1 : 0; i < invokeSignature.Length; i++)
            {
                if (!IsAssignable(invokeSignature[i], targetSignature[i - consumedArgs]))
                    return false;
            }

            return true;
        }

        bool IsDelegateReadOnlyCompatible(MethodDesc targetMethod, MethodDesc invokeMethod, bool isOpenDelegate)
        {
            // Delegate Invoke must be an instance method (ECMA-335 II.14.6).
            if (invokeMethod.Signature.IsStatic)
                return false;

            // ECMA-335 II.14.6.1 ignores custom modifiers when binding delegates.
            // Readonly promises therefore need an explicit compatibility check.
            LifetimeContract invokeContract = null;
            if (targetMethod.Signature.ReturnType.IsByRef)
            {
                LifetimeContract targetContract = GetLifetimeContract(targetMethod);
                if (targetContract.ReadOnlyReturn)
                {
                    invokeContract = GetLifetimeContract(invokeMethod);
                    if (!targetContract.Valid || !invokeContract.Valid || !invokeContract.ReadOnlyReturn)
                        return false;
                }
            }

            bool exactTarget = !targetMethod.OwningType.IsDelegate &&
                (HasFixedMethodTarget(targetMethod) ||
                 !targetMethod.Signature.IsStatic && _delegateCreateStart.HasValue &&
                 _currentInstructionOffset - _delegateCreateStart.Value == 6 &&
                 GetOpcodeAt(_delegateCreateStart.Value) == ILOpcode.ldftn);
            for (int i = 0; i < invokeMethod.Signature.Length; i++)
            {
                if (!invokeMethod.Signature[i].IsByRef)
                    continue;
                invokeContract ??= GetLifetimeContract(invokeMethod);
                if (invokeContract.ReadOnly[i + 1])
                {
                    if (!invokeContract.Valid)
                        return false;
                    int slot = i + (isOpenDelegate ? 0 : 1);
                    LifetimeContract targetContract = GetLifetimeContract(targetMethod);
                    // This is a construction-time compatibility check, not permission
                    // to pass a readonly actual to the delegate's Invoke method.
                    bool compatible = targetMethod.OwningType.IsDelegate ?
                        targetContract.Valid && targetContract.ReadOnly[slot] :
                        CanPassReadOnlyReference(targetMethod, slot, exactTarget);
                    if (!compatible)
                        return false;
                }
            }
            return true;
        }

        ILOpcode GetOpcodeAt(int instructionOffset)
        {
            var opCode = (ILOpcode)_ilBytes[instructionOffset];
            if (opCode == ILOpcode.prefix1)
                opCode = (ILOpcode)(0x100 + _ilBytes[instructionOffset + 1]);

            return opCode;
        }

        TypeDesc GetWellKnownType(WellKnownType wellKnownType)
        {
            return _typeSystemContext.GetWellKnownType(wellKnownType);
        }

        void HandleTokenResolveException(int token)
        {
            var args = new ErrorArgument[]
             {
                new ErrorArgument("Offset", _currentInstructionOffset),
                new ErrorArgument("Token", token)
             };
            ReportVerificationError(args, VerifierError.TokenResolve);
            AbortBasicBlockVerification();
        }

        Object ResolveToken(int token)
        {
            Object tokenObj = null;
            try
            {
                tokenObj = _methodIL.GetObject(token);
            }
            catch (BadImageFormatException)
            {
                HandleTokenResolveException(token);
            }
            catch (ArgumentException)
            {
                HandleTokenResolveException(token);
            }
            return tokenObj;
        }

        TypeDesc ResolveTypeToken(int token)
        {
            object tokenObj = ResolveToken(token);
            FatalCheck(tokenObj is TypeDesc, VerifierError.ExpectedTypeToken);
            return (TypeDesc)tokenObj;
        }

        FieldDesc ResolveFieldToken(int token)
        {
            object tokenObj = ResolveToken(token);
            FatalCheck(tokenObj is FieldDesc, VerifierError.ExpectedFieldToken);
            return (FieldDesc)tokenObj;
        }

        MethodDesc ResolveMethodToken(int token)
        {
            object tokenObj = ResolveToken(token);
            FatalCheck(tokenObj is MethodDesc, VerifierError.ExpectedMethodToken);
            return (MethodDesc)tokenObj;
        }

        void MarkInstructionBoundary()
        {
            _instructionBoundaries[_currentOffset] = true;
        }

        void StartImportingInstruction()
        {
            _currentInstructionOffset = _currentOffset;
        }

        void EndImportingInstruction()
        {
            CheckPendingPrefix(_pendingPrefix);
            ClearPendingPrefix(_pendingPrefix); // Make sure prefix is cleared
        }

        void StartImportingBasicBlock(BasicBlock basicBlock)
        {
            _verificationVisit++;
            _currentInstructionOffset = basicBlock.StartOffset;
            _delegateCreateStart = null;
            _isThisInitialized = basicBlock.IsThisInitialized;
            StartLifetimeBlock(basicBlock);

            if (basicBlock.TryStart)
            {
                for (int i = 0; i < _exceptionRegions.Length; i++)
                {
                    var r = _exceptionRegions[i];

                    if (basicBlock.StartOffset != r.ILRegion.TryOffset || r.ILRegion.TryLength == 0)
                        continue;

                    if (r.ILRegion.Kind == ILExceptionRegionKind.Filter && _validTargetOffsets[r.ILRegion.FilterOffset])
                    {
                        var filterBlock = _basicBlocks[r.ILRegion.FilterOffset];
                        PropagateThisState(basicBlock, filterBlock);
                        PropagateLifetimeMemory(filterBlock);
                        MarkBasicBlock(filterBlock);
                    }

                    if (r.ILRegion.HandlerLength != 0 && _validTargetOffsets[r.ILRegion.HandlerOffset])
                    {
                        var handlerBlock = _basicBlocks[r.ILRegion.HandlerOffset];
                        PropagateThisState(basicBlock, handlerBlock);
                        PropagateLifetimeMemory(handlerBlock);
                        MarkBasicBlock(handlerBlock);
                    }
                }
            }

            if (basicBlock.FilterStart || basicBlock.HandlerStart)
            {
                ExceptionRegion r = _exceptionRegions[basicBlock.FilterStart ?
                    basicBlock.FilterIndex.Value : basicBlock.HandlerIndex.Value];

                if (r.ILRegion.Kind == ILExceptionRegionKind.Filter || r.ILRegion.Kind == ILExceptionRegionKind.Catch)
                {
                    // stack must uninit or 1 (exception object)
                    Check(basicBlock.EntryStack == null || basicBlock.EntryStack.Length == 1, VerifierError.FilterOrCatchUnexpectedStack);

                    if (basicBlock.EntryStack == null)
                        basicBlock.EntryStack = new StackValue[1];

                    if (r.ILRegion.Kind == ILExceptionRegionKind.Filter)
                    {
                        basicBlock.EntryStack[0] = StackValue.CreateObjRef(GetWellKnownType(WellKnownType.Object));
                    }
                    else
                    if (r.ILRegion.Kind == ILExceptionRegionKind.Catch)
                    {
                        var exceptionType = ResolveTypeToken(r.ILRegion.ClassToken);
                        Check(!exceptionType.IsByRef, VerifierError.CatchByRef);
                        basicBlock.EntryStack[0] = StackValue.CreateObjRef(exceptionType);

                        if (SanityChecks && basicBlock.EntryStack[0] != StackValue.CreateObjRef(GetWellKnownType(WellKnownType.Object)))
                        {
                            CheckIsAssignable(basicBlock.EntryStack[0], StackValue.CreateObjRef(GetWellKnownType(WellKnownType.Exception)),
                                VerifierError.ThrowOrCatchOnlyExceptionType);
                        }
                    }
                }
                else
                {
                    // stack must be uninit or empty
                    Check(basicBlock.EntryStack == null || basicBlock.EntryStack.Length == 0, VerifierError.FinOrFaultNonEmptyStack);
                    if (basicBlock.EntryStack == null)
                        basicBlock.EntryStack = s_emptyStack;
                }
            }

            if (basicBlock.TryStart)
            {
                // A catch/filter entry supplies an exception object even when no predecessor
                // propagated a stack. Check after initializing that entry stack.
                Check(basicBlock.EntryStack == null || basicBlock.EntryStack.Length == 0, VerifierError.TryNonEmptyStack);
            }

            if (basicBlock.EntryStack?.Length > 0)
            {
                if (!basicBlock.TryStart && !basicBlock.HandlerStart && !basicBlock.FilterStart)
                {
                    // ECMA III 1.7.5 Backward Branch Constraints
                    // if stack is not empty at beginning of this block,
                    // there must exist a predecessor block with lower IL offset.
                    Check(basicBlock.HasPredecessorWithLowerOffset, VerifierError.BackwardBranch);
                }

                // Copy stack state
                if (_stack == null || _stack.Length < basicBlock.EntryStack.Length)
                    Array.Resize(ref _stack, basicBlock.EntryStack.Length);
                Array.Copy(basicBlock.EntryStack, _stack, basicBlock.EntryStack.Length);
                _stackTop = basicBlock.EntryStack.Length;
            }
            else
            {
                _stackTop = 0;
            }
        }

        void EndImportingBasicBlock(BasicBlock basicBlock)
        {
            basicBlock.State = BasicBlock.ImportState.WasVerified;
            EndLifetimeBlock(basicBlock);
        }

        void ImportNop()
        {
            // Always verifiable
        }

        void ImportBreak()
        {
            // Always verifiable
        }

        TypeDesc GetVarType(int index, bool argument)
        {
            if (argument)
            {
                if (_thisType != null)
                {
                    if (index == 0)
                        return _thisType;
                    index--;
                }
                FatalCheck(index < _methodSignature.Length, VerifierError.UnrecognizedArgumentNumber);
                return _methodSignature[index];
            }
            else
            {
                FatalCheck(index < _locals.Length, VerifierError.UnrecognizedLocalNumber);
                return _locals[index].Type;
            }
        }

        void ImportLoadVar(int index, bool argument)
        {
            var varType = GetVarType(index, argument);

            if (!argument)
                Check(_initLocals, VerifierError.InitLocals);

            CheckIsNotPointer(varType);

            var stackValue = StackValue.CreateFromType(varType);
            if (_lifetimeMemory.Length != 0)
                stackValue = stackValue.CopyLifetime(_lifetimeMemory[VariableCell(index, argument)]);
            if (argument && stackValue.Kind == StackValueKind.ByRef && _lifetimeContract?.ReadOnly[index] == true)
                stackValue.SetIsReadOnly();
            if (index == 0 && argument && _thisType != null)
            {
                Debug.Assert(varType == _thisType);
                stackValue.SetIsThisPtr();
            }

            Push(stackValue);
        }

        void ImportStoreVar(int index, bool argument)
        {
            var varType = GetVarType(index, argument);

            var value = Pop();

            if (_trackObjCtorState && !_isThisInitialized)
                Check(index != 0 || !argument, VerifierError.ThisUninitStore);

            StackValue declared = StackValue.CreateFromType(varType);
            if (declared.Kind == StackValueKind.ByRef && value.IsReadOnly)
                declared.SetIsReadOnly();
            CheckIsAssignable(value, declared);
            StoreLifetimeCell(VariableCell(index, argument), value, true);
        }

        void ImportAddressOfVar(int index, bool argument)
        {
            var varType = GetVarType(index, argument);

            if (!argument)
                Check(_initLocals, VerifierError.InitLocals);

            Check(!varType.IsByRef, VerifierError.ByrefOfByref);

            var stackValue = StackValue.CreateByRef(varType).WithLifetime(LifetimeScope.Function, LifetimeScope.Global,
                target: _lifetimeMemory.Length == 0 ? -1 : VariableCell(index, argument) + 1,
                whole: true, capacity: LifetimeScope.Function);
            if (index == 0 && argument && _thisType != null)
            {
                Debug.Assert(varType == _thisType);
                stackValue.SetIsThisPtr();

                Check(!_trackObjCtorState || _isThisInitialized, VerifierError.ThisUninitStore);
            }

            Push(stackValue);
        }

        void ImportDup()
        {
            var value = Pop(allowUninitThis: true);

            // this could be the beginning of a delegate create
            _delegateCreateStart = _currentInstructionOffset;

            Push(value);
            Push(value);
        }

        void ImportPop()
        {
            Pop(allowUninitThis: true);
        }

        void ImportJmp(int token)
        {
            Unverifiable(VerifierError.Unverifiable);

            var method = ResolveMethodToken(token);
        }

        void ImportCasting(ILOpcode opcode, int token)
        {
            var type = ResolveTypeToken(token);

            var value = Pop();

            CheckIsObjRef(value);

            Check(_method.OwningType.CanAccess(type), VerifierError.TypeAccess);

            Push(StackValue.CreateObjRef(type).WithLifetime(ValueLifetime(value)));
        }

        void ImportCall(ILOpcode opcode, int token)
        {
            FatalCheck(opcode != ILOpcode.calli, VerifierError.Unverifiable);

            TypeDesc constrained = null;
            bool tailCall = false;

            MethodDesc method = ResolveMethodToken(token);
            MethodSignature sig = method.Signature;
            int firstLifetimeParameter = sig.IsStatic ? 0 : 1;

            if (opcode != ILOpcode.newobj)
            {
                if (HasPendingPrefix(Prefix.Constrained))
                {
                    if (opcode == ILOpcode.callvirt)
                    {
                        ClearPendingPrefix(Prefix.Constrained);
                        constrained = _constrained;
                    }
                    else if (opcode == ILOpcode.call && method.IsVirtual && sig.IsStatic && method.OwningType.IsInterface)
                    {
                        ClearPendingPrefix(Prefix.Constrained);
                        constrained = _constrained;

                        // The constrained type must implement the interface declaring the static virtual method
                        if (!constrained.CanCastTo(method.OwningType))
                            Invalid(VerifierError.ConstrainedTypeNoInterfaceImpl, constrained, method.OwningType);
                    }
                }

                if (HasPendingPrefix(Prefix.Tail))
                {
                    ClearPendingPrefix(Prefix.Tail);
                    tailCall = true;
                }
            }

            bool needsLifetimeContract = NeedsCallLifetimes(method, constrained);
            MethodDesc lifetimeTarget = null;
            bool exactTarget = !method.OwningType.IsDelegate && constrained is null &&
                (opcode != ILOpcode.callvirt || HasFixedMethodTarget(method));
            StackValue[] lifetimeArguments = needsLifetimeContract || HasTypedReferenceArguments(method) ?
                new StackValue[sig.Length + firstLifetimeParameter] : null;

            // TODO: VarArgs
            // if (sig.isVarArg())
            //      eeGetCallSiteSig(memberRef, getCurrentModuleHandle(), getCurrentContext(), &sig, false);

            TypeDesc methodType = sig.IsStatic ? null : method.OwningType;

            if (opcode == ILOpcode.callvirt)
            {
                FatalCheck(methodType != null, VerifierError.CallVirtOnStatic);
                Check(!methodType.IsValueType, VerifierError.CallVirtOnValueType);
            }
            else if (opcode != ILOpcode.newobj)
            {
                EcmaMethod ecmaMethod = method.GetTypicalMethodDefinition() as EcmaMethod;
                if (ecmaMethod != null)
                {
                    Check(!ecmaMethod.IsAbstract || (method.OwningType.IsInterface && constrained != null), VerifierError.CallAbstract);
                }
            }

            if (opcode == ILOpcode.newobj && methodType.IsDelegate)
            {
                Check(sig.Length == 2, VerifierError.DelegateCtor);
                var declaredObj = StackValue.CreateFromType(sig[0]);
                var declaredFtn = StackValue.CreateFromType(sig[1]);

                Check(declaredFtn.Kind == StackValueKind.NativeInt, VerifierError.DelegateCtorSigI, declaredFtn);

                var actualFtn = Pop();
                var actualObj = Pop();

                Check(actualFtn.IsMethod, VerifierError.StackMethod);

                CheckIsAssignable(actualObj, declaredObj);
                Check(actualObj.Kind == StackValueKind.ObjRef, VerifierError.DelegateCtorSigO, actualObj);

                CheckDelegateCreation(actualFtn, actualObj);

                // A function pointer that did not come from ldftn/ldvirtftn carries no method;
                // StackMethod has already been reported for it above.
                if (actualFtn.IsMethod && !IsDelegateAssignable(actualFtn.Method, methodType, actualObj))
                    Invalid(VerifierError.DelegateCtor);
            }
            else
            {
                for (int i = sig.Length - 1; i >= 0; i--)
                {
                    var actual = Pop(allowUninitThis: true);
                    if (lifetimeArguments is not null)
                        lifetimeArguments[firstLifetimeParameter + i] = actual;
                    var declared = StackValue.CreateFromType(sig[i]);
                    if (declared.Kind == StackValueKind.ByRef && (lifetimeArguments is not null || actual.IsReadOnly))
                    {
                        if (!exactTarget && constrained is not null)
                            lifetimeTarget ??= ResolveLifetimeTarget(method, constrained);
                        if (CanPassReadOnlyReference(lifetimeTarget ?? method, firstLifetimeParameter + i,
                            exactTarget || lifetimeTarget is not null))
                            declared.SetIsReadOnly();
                    }

                    CheckIsAssignable(actual, declared);

                    // check that the argument is not a byref for tailcalls
                    if (tailCall)
                        Check(!IsByRefLike(declared), VerifierError.TailByRef, declared);
                }
            }

            TypeDesc instance = null;

            if (opcode == ILOpcode.newobj)
            {
                Check(method.IsConstructor, VerifierError.CtorExpected);
                if (sig.IsStatic || methodType == null || method.IsAbstract)
                {
                    Invalid(VerifierError.CtorSig);
                }
                else
                {
                    if (methodType.IsArray)
                    {
                        var arrayType = (ArrayType)methodType;
                        Check(!IsByRefLike(StackValue.CreateFromType(arrayType.ElementType)), VerifierError.ArrayByRef);
                    }
                    else
                    {
                        var metadataType = (MetadataType)methodType;
                        Check(!metadataType.IsAbstract, VerifierError.NewobjAbstractClass);
                    }
                }
            }
            else if (methodType != null)
            {
                var actualThis = Pop(allowUninitThis: true);
                if (lifetimeArguments is not null)
                    lifetimeArguments[0] = actualThis;
                instance = actualThis.Type;
                var declaredThis = methodType.IsValueType ?
                    StackValue.CreateByRef(methodType) : StackValue.CreateObjRef(methodType);

                // If this is a call to the base class .ctor, set thisPtr Init for this block.
                if (method.IsConstructor)
                {
                    if (_trackObjCtorState && actualThis.IsThisPtr &&
                        (methodType == _thisType || methodType == _thisType.BaseType)) // Call to overloaded ctor or base ctor
                    {
                        _isThisInitialized = true;
                    }
                    else
                    {
                        // Allow direct calls to value type constructors
                        Check(actualThis.Kind == StackValueKind.ByRef && actualThis.Type.IsValueType, VerifierError.CallCtor);
                    }
                }

                if (constrained != null)
                {
                    Check(actualThis.Kind == StackValueKind.ByRef, VerifierError.ConstrainedCallWithNonByRefThis);

                    // We just dereference this and test for equality
                    //todo: improve error - "this type mismatch with constrained type operand"
                    Check(actualThis.Type == constrained, VerifierError.StackUnexpected);

                    // Now pretend the this type is the boxed constrained type, for the sake of subsequent checks
                    actualThis = StackValue.CreateObjRef(constrained);
                }

                // To support direct calls on readonly byrefs, just pretend declaredThis is readonly too
                if (declaredThis.Kind == StackValueKind.ByRef && (actualThis.Kind == StackValueKind.ByRef && actualThis.IsReadOnly))
                {
                    declaredThis.SetIsReadOnly();
                }
                CheckIsAssignable(actualThis, declaredThis);

                if (opcode == ILOpcode.call)
                {
                    // Rules for non-virtual call to a non-final virtual method (ECMA III.3.19: Verifiability of 'call'):

                    // Define:
                    // The "this" pointer is considered to be "possibly written" if
                    //   1. Its address have been taken (LDARGA 0) anywhere in the method.
                    //   (or)
                    //   2. It has been stored to (STARG.0) anywhere in the method.

                    // A non-virtual call to a non-final virtual method is only allowed if
                    //   1. The this pointer passed to the callee is an instance of a boxed value type.
                    //   (or)
                    //   2. The this pointer passed to the callee is the current method's this pointer.
                    //      (and) The current method's this pointer is not "possibly written".

                    // Thus the rule is that if you assign to this ANYWHERE you can't make "base" calls to
                    // virtual methods.  (Luckily this does not affect .ctors, since they are not virtual).
                    // This is stronger than is strictly needed, but implementing a laxer rule is significantly
                    // harder and more error prone.
                    if (method.IsVirtual && !method.IsFinal && !actualThis.IsBoxedValueType)
                    {
                        var methodTypeDef = methodType.GetTypeDefinition() as MetadataType; // Method is always considered final if owning type is sealed
                        if (methodTypeDef == null || !methodTypeDef.IsSealed)
                            Check(actualThis.IsThisPtr && !_modifiesThisPtr, VerifierError.ThisMismatch);
                    }
                }

                if (tailCall)
                {
                    // also check the special tailcall rule
                    Check(!IsByRefLike(declaredThis), VerifierError.TailByRef, declaredThis);

                    // Tail calls on constrained calls should be illegal too:
                    // when instantiated at a value type, a constrained call may pass the address of a stack allocated value
                    Check(constrained == null, VerifierError.TailByRef);
                }
            }

            // Check any constraints on the callee's class and type parameters
            if (!method.OwningType.CheckConstraints())
                Invalid(VerifierError.UnsatisfiedMethodParentInst, method.OwningType);
            else if (!method.CheckConstraints())
                Invalid(VerifierError.UnsatisfiedMethodInst, method);

            Check(_method.OwningType.CanAccess(method, instance), VerifierError.MethodAccess);

            TypeDesc returnType = sig.ReturnType;

            // special checks for tailcalls
            if (tailCall)
                CheckTailCallReturn(returnType);

            if (opcode == ILOpcode.newobj && lifetimeArguments is not null)
            {
                lifetimeArguments[0] = StackValue.CreateByRef(methodType).WithLifetime(
                    LifetimeScope.Function, LifetimeScope.Unknown, -1, true, LifetimeScope.Function);
            }
            if (lifetimeArguments is not null)
                lifetimeTarget ??= ResolveLifetimeTarget(method, constrained);
            StackValue lifetimeResult = ApplyCallLifetimes(lifetimeTarget ?? method, lifetimeArguments,
                opcode == ILOpcode.newobj ? methodType : returnType,
                lifetimeTarget is not null || exactTarget, needsLifetimeContract);

            // now push on the result
            if (opcode == ILOpcode.newobj)
            {
                Push(lifetimeResult);
            }
            else if (!returnType.IsVoid)
            {
                var returnValue = lifetimeResult;

                // "readonly." prefixed calls only allowed for the Address operation on arrays.
                // The methods supported by array types are under the control of the EE
                // so we can trust that only the Address operation returns a byref.
                if (HasPendingPrefix(Prefix.ReadOnly))
                {
                    if (method.OwningType.IsArray && sig.ReturnType.IsByRef)
                        returnValue.SetIsReadOnly();
                    else
                        Invalid(VerifierError.ReadonlyUnexpectedCallee);

                    ClearPendingPrefix(Prefix.ReadOnly);
                }
                Push(returnValue);
            }
        }

        void CheckTailCallReturn(TypeDesc returnType)
        {
            TypeDesc callerReturnType = _methodSignature.ReturnType;

            if (returnType.IsVoid || callerReturnType.IsVoid)
            {
                Check(returnType.IsVoid && callerReturnType.IsVoid, VerifierError.TailRetVoid);
            }
            // else
            // if (returnType.IsValueType || callerReturnType.IsValueType)
            // {
            //      TODO: Check exact match
            // }
            else
            {
                var retStackType = StackValue.CreateFromType(returnType);
                var callerRetStackType = StackValue.CreateFromType(callerReturnType);
                Check(IsAssignable(retStackType, callerRetStackType), VerifierError.TailRetType, retStackType, callerRetStackType);
            }

            // for tailcall, stack must be empty
            Check(_stackTop == 0, VerifierError.TailStackEmpty);

            // The instruction following a tail.call shall be a ret
            Check(_currentOffset < _ilBytes.Length && (ILOpcode)_ilBytes[_currentOffset] == ILOpcode.ret, VerifierError.TailRet);
        }

        void ImportCalli(int token)
        {
            // calli is never verifiable. The runtime does not track the lifetime of function
            // pointers, so the target may be code that has been unloaded. The call site is still checked, and
            // verification goes on.
            Unverifiable(VerifierError.Unverifiable);

            bool tailCall = HasPendingPrefix(Prefix.Tail);
            ClearPendingPrefix(Prefix.Tail);

            object tokenObj = ResolveToken(token);
            FatalCheck(tokenObj is MethodSignature, VerifierError.ExpectedSignatureToken);
            var sig = (MethodSignature)tokenObj;

            var ftn = Pop();
            Check(ftn.Kind == StackValueKind.NativeInt, VerifierError.StackMethod, ftn);

            // An instance call site that does not list the type of 'this' takes one argument more than it declares.
            bool implicitThis = !sig.IsStatic && !sig.IsExplicitThis;
            var args = new StackValue[sig.Length + (implicitThis ? 1 : 0)];
            for (int i = args.Length - 1; i >= 0; i--)
                args[i] = Pop();

            int firstParameter = args.Length - sig.Length;
            for (int i = 0; i < sig.Length; i++)
            {
                var declared = StackValue.CreateFromType(sig[i]);
                CheckIsAssignable(args[firstParameter + i], declared);

                if (tailCall)
                    Check(!IsByRefLike(declared), VerifierError.TailByRef, declared);
            }

            if (implicitThis && tailCall)
                Check(!IsByRefLike(args[0]), VerifierError.TailByRef, args[0]);

            if (tailCall)
                CheckTailCallReturn(sig.ReturnType);

            InvalidateLifetimeMemory();

            if (!sig.ReturnType.IsVoid)
                Push(StackValue.CreateFromType(sig.ReturnType).WithLifetime(LifetimeScope.Unknown));
        }

        void ImportLdFtn(int token, ILOpcode opCode)
        {
            MethodDesc method = ResolveMethodToken(token);
            Check(!method.IsConstructor, VerifierError.LdftnCtor);

#if false
            if (sig.hasTypeArg())
                NO_WAY("Currently do not support LDFTN of Parameterized functions");
#endif

            TypeDesc instance;

            if (opCode == ILOpcode.ldftn)
            {
                _delegateCreateStart = _currentInstructionOffset;

                instance = null;

                if (HasPendingPrefix(Prefix.Constrained) && method.IsVirtual &&
                    method.Signature.IsStatic && method.OwningType.IsInterface)
                {
                    ClearPendingPrefix(Prefix.Constrained);
                    if (!_constrained.CanCastTo(method.OwningType))
                        Invalid(VerifierError.ConstrainedTypeNoInterfaceImpl, _constrained, method.OwningType);
                }
                else
                {
                    Check(!method.IsAbstract, VerifierError.CallAbstract);
                }
            }
            else if (opCode == ILOpcode.ldvirtftn)
            {
                Check(!method.Signature.IsStatic, VerifierError.LdvirtftnOnStatic);

                StackValue declaredType;
                if (method.OwningType.IsValueType)
                {
                    // Box value type for comparison
                    declaredType = StackValue.CreateObjRef(method.OwningType);
                }
                else
                    declaredType = StackValue.CreateFromType(method.OwningType);

                var thisPtr = Pop();
                instance = thisPtr.Type;

                CheckIsObjRef(thisPtr);
                CheckIsAssignable(thisPtr, declaredType);
            }
            else
            {
                Debug.Fail("Unexpected ldftn opcode: " + opCode.ToString());
                return;
            }

            // Check any constraints on the callee's class and type parameters
            if (!method.OwningType.CheckConstraints())
                Invalid(VerifierError.UnsatisfiedMethodParentInst, method.OwningType);
            else if (!method.CheckConstraints())
                Invalid(VerifierError.UnsatisfiedMethodInst, method);

            Check(_method.OwningType.CanAccess(method, instance), VerifierError.MethodAccess);

            Push(StackValue.CreateMethod(method));
        }

        void ImportLoadInt(long value, StackValueKind kind)
        {
            Push(StackValue.CreatePrimitive(kind));
        }

        void ImportLoadFloat(double value)
        {
            Push(StackValue.CreatePrimitive(StackValueKind.Float));
        }

        void ImportLoadNull()
        {
            Push(StackValue.CreateObjRef(null));
        }

        void ImportReturn()
        {
            CheckOutputLifetimes();
            // 'this' must be init before return, unless System.Object
            if (_trackObjCtorState)
                Check(_isThisInitialized || _thisType.IsObject, VerifierError.ThisUninitReturn);

            // Check current region type
            Check(_currentBasicBlock.FilterIndex == null, VerifierError.ReturnFromFilter);
            Check(_currentBasicBlock.TryIndex == null, VerifierError.ReturnFromTry);
            Check(_currentBasicBlock.HandlerIndex == null, VerifierError.ReturnFromHandler);

            var declaredReturnType = _method.Signature.ReturnType;

            // For async methods, unwrap Task/ValueTask return types
            TypeDesc expectedReturnType = declaredReturnType;
            if (_method.IsAsync)
            {
                if (IsTaskOrValueTaskType(declaredReturnType, out TypeDesc unwrappedType))
                {
                    expectedReturnType = unwrappedType;
                }
                else
                {
                    // Async methods must return Task or ValueTask
                    Invalid(VerifierError.StackUnexpected);
                }
            }

            if (expectedReturnType.IsVoid)
            {
                Debug.Assert(_stackTop >= 0);

                if (_stackTop > 0)
                    Invalid(VerifierError.ReturnVoid, _stack[_stackTop - 1]);
            }
            else
            {
                if (_stackTop <= 0)
                    Invalid(VerifierError.ReturnMissing);
                else
                {
                    Check(_stackTop == 1, VerifierError.ReturnEmpty);

                    var actualReturnType = Pop();
                    StackValue declared = StackValue.CreateFromType(expectedReturnType);
                    if (declared.Kind == StackValueKind.ByRef)
                    {
                        LifetimeContract contract = GetLifetimeContract(_method);
                        if (_lifetimeContract is null && contract.ReadOnlyReturn)
                            LifetimeUnverifiable(contract.Valid);
                        if (contract.ReadOnlyReturn)
                            declared.SetIsReadOnly();
                    }
                    CheckIsAssignable(actualReturnType, declared);

                    if (HasLifetime(expectedReturnType))
                    {
                        LifetimeUnverifiable(!IsRestrictedLifetimeType(expectedReturnType), VerifierError.ReturnPtrToStack);
                        CheckLifetimeEscape(ValueLifetime(actualReturnType), LifetimeScope.ReturnOnly, VerifierError.ReturnPtrToStack);
                        if (expectedReturnType.IsByRef)
                            CheckLifetimeEscape(ReadLifetime(actualReturnType), LifetimeScope.ReturnOnly, VerifierError.ReturnPtrToStack);
                    }
                }
            }
        }

        bool IsTaskOrValueTaskType(TypeDesc type, out TypeDesc unwrappedType)
        {
            unwrappedType = null;

            if (type is not MetadataType metadataType)
                return false;

            if (metadataType.Namespace != "System.Threading.Tasks"u8)
                return false;

            // Check for Task (non-generic)
            if (metadataType.Name == "Task"u8 && !metadataType.HasInstantiation)
            {
                unwrappedType = _typeSystemContext.GetWellKnownType(WellKnownType.Void);
                return true;
            }

            // Check for ValueTask (non-generic)
            if (metadataType.Name == "ValueTask"u8 && !metadataType.HasInstantiation)
            {
                unwrappedType = _typeSystemContext.GetWellKnownType(WellKnownType.Void);
                return true;
            }

            // Check for Task<T> and ValueTask<T>
            if (metadataType.HasInstantiation && metadataType.Instantiation.Length == 1)
            {
                if (metadataType.Name == "Task`1"u8 ||
                    metadataType.Name == "ValueTask`1"u8)
                {
                    unwrappedType = metadataType.Instantiation[0];
                    return true;
                }
            }

            return false;
        }

        void ImportFallthrough(BasicBlock next)
        {
            PropagateControlFlow(next, isFallthrough: true);
        }

        void PropagateThisState(BasicBlock current, BasicBlock next)
        {
            if (next.State == BasicBlock.ImportState.Unmarked)
                next.IsThisInitialized = _isThisInitialized;
            else
            {
                if (next.IsThisInitialized && !_isThisInitialized)
                {
                    // Next block has 'this' initialized, but current state has not
                    // therefore next block must be reverified with 'this' uninitialized
                    if (next.State == BasicBlock.ImportState.WasVerified && next.ErrorCount == 0)
                        next.State = BasicBlock.ImportState.Unmarked;
                }

                next.IsThisInitialized = next.IsThisInitialized && _isThisInitialized;
            }
        }

        void ImportSwitchJump(int jmpBase, int[] jmpDelta, BasicBlock fallthrough)
        {
            var value = Pop();
            CheckIsAssignable(value, StackValue.CreatePrimitive(StackValueKind.Int32));

            for (int i = 0; i < jmpDelta.Length; i++)
            {
                BasicBlock target = _basicBlocks[jmpBase + jmpDelta[i]];
                PropagateControlFlow(target, isFallthrough: false);
            }

            if (fallthrough != null)
                ImportFallthrough(fallthrough);
        }

        void ImportBranch(ILOpcode opcode, BasicBlock target, BasicBlock fallthrough)
        {
            switch (opcode)
            {
                case ILOpcode.br:
                    break;
                case ILOpcode.brfalse:
                case ILOpcode.brtrue:
                    {
                        StackValue value = Pop();
                        Check(value.Kind >= StackValueKind.Int32 && value.Kind <= StackValueKind.NativeInt || value.Kind == StackValueKind.ObjRef || value.Kind == StackValueKind.ByRef, VerifierError.StackUnexpected);
                    }
                    break;
                case ILOpcode.beq:
                case ILOpcode.bge:
                case ILOpcode.bgt:
                case ILOpcode.ble:
                case ILOpcode.blt:
                case ILOpcode.bne_un:
                case ILOpcode.bge_un:
                case ILOpcode.bgt_un:
                case ILOpcode.ble_un:
                case ILOpcode.blt_un:
                    {
                        StackValue value1 = Pop();
                        StackValue value2 = Pop();

                        CheckIsComparable(value1, value2, opcode);
                    }
                    break;
                default:
                    Debug.Fail("Unexpected branch opcode");
                    break;
            }

            PropagateControlFlow(target, isFallthrough: false);

            if (fallthrough != null)
                ImportFallthrough(fallthrough);
        }

        void PropagateControlFlow(BasicBlock next, bool isFallthrough)
        {
            if (!IsValidBranchTarget(_currentBasicBlock, next, isFallthrough) || _currentBasicBlock.ErrorCount > 0)
                return;

            PropagateThisState(_currentBasicBlock, next);
            PropagateLifetimeMemory(next);

            // Propagate stack across block bounds
            StackValue[] entryStack = next.EntryStack;

            if (entryStack != null)
            {
                FatalCheck(entryStack.Length == _stackTop, VerifierError.PathStackDepth);

                for (int i = 0; i < entryStack.Length; i++)
                {
                    // TODO: Do we need to allow conversions?
                    FatalCheck(entryStack[i].Kind == _stack[i].Kind, VerifierError.PathStackUnexpected, entryStack[i], _stack[i]);

                    if (entryStack[i].Type != _stack[i].Type)
                    {
                        if (!IsAssignable(_stack[i], entryStack[i]))
                        {
                            StackValue mergedValue;
                            if (!TryMergeStackValues(entryStack[i], _stack[i], out mergedValue))
                                FatalCheck(false, VerifierError.PathStackUnexpected, entryStack[i], _stack[i]);

                            // If merge actually changed entry stack
                            if (mergedValue != entryStack[i])
                            {
                                entryStack[i] = mergedValue;

                                if (next.ErrorCount == 0 && next.State != BasicBlock.ImportState.IsPending)
                                    next.State = BasicBlock.ImportState.Unmarked; // Make sure block is reverified
                            }

                        }
                    }
                    StackValue lifetimeMerged = entryStack[i].MergeLifetime(_stack[i]);
                    if (!lifetimeMerged.HasSameLifetime(entryStack[i]))
                    {
                        entryStack[i] = lifetimeMerged;
                        RevisitLifetimeBlock(next);
                    }
                }
            }
            else
            {
                entryStack = (_stackTop != 0) ? new StackValue[_stackTop] : s_emptyStack;

                for (int i = 0; i < entryStack.Length; i++)
                    entryStack[i] = _stack[i];

                next.EntryStack = entryStack;
            }

            MarkBasicBlock(next);
        }

        void ImportBinaryOperation(ILOpcode opcode)
        {
            var op1 = Pop();
            var op2 = Pop();

            switch (opcode)
            {
                case ILOpcode.add:
                case ILOpcode.sub:
                case ILOpcode.mul:
                case ILOpcode.div:
                case ILOpcode.rem:
                    CheckIsNumeric(op1);
                    CheckIsNumeric(op2);
                    break;
                case ILOpcode.and:
                case ILOpcode.or:
                case ILOpcode.xor:
                case ILOpcode.div_un:
                case ILOpcode.rem_un:
                case ILOpcode.add_ovf:
                case ILOpcode.add_ovf_un:
                case ILOpcode.mul_ovf:
                case ILOpcode.mul_ovf_un:
                case ILOpcode.sub_ovf:
                case ILOpcode.sub_ovf_un:
                    CheckIsInteger(op1);
                    CheckIsInteger(op2);
                    break;
            }

            // StackValueKind is carefully ordered to make this work
            StackValue result = (op1.Kind > op2.Kind) ? op1 : op2;

            if ((op1.Kind != op2.Kind) && (result.Kind != StackValueKind.NativeInt))
            {
                Invalid(VerifierError.StackUnexpected, op2, op1);
            }

            // The one exception from the above rule
            if ((result.Kind == StackValueKind.ByRef) &&
                    (opcode == ILOpcode.sub || opcode == ILOpcode.sub_ovf || opcode == ILOpcode.sub_ovf_un))
            {
                result = StackValue.CreatePrimitive(StackValueKind.NativeInt);
            }

            Push(result);
        }

        void ImportShiftOperation(ILOpcode opcode)
        {
            var shiftBy = Pop();
            var toBeShifted = Pop();

            Check(shiftBy.Kind == StackValueKind.Int32 || shiftBy.Kind == StackValueKind.NativeInt, VerifierError.StackUnexpected, shiftBy);
            CheckIsInteger(toBeShifted);

            Push(StackValue.CreatePrimitive(toBeShifted.Kind));
        }

        void ImportCompareOperation(ILOpcode opcode)
        {
            var value1 = Pop();
            var value2 = Pop();

            CheckIsComparable(value1, value2, opcode);

            Push(StackValue.CreatePrimitive(StackValueKind.Int32));
        }

        void ImportConvert(WellKnownType wellKnownType, bool checkOverflow, bool unsigned)
        {
            var value = Pop();

            CheckIsNumeric(value);

            Push(StackValue.CreateFromType(GetWellKnownType(wellKnownType)));
        }

        void ImportLoadField(int token, bool isStatic)
        {
            ClearPendingPrefix(Prefix.Unaligned);
            ClearPendingPrefix(Prefix.Volatile);

            var field = ResolveFieldToken(token);
            CheckLifetimeField(field);
            LifetimeScope contentsScope = LifetimeScope.Global;

            TypeDesc instance;
            if (isStatic)
            {
                Check(field.IsStatic, VerifierError.ExpectedStaticField);

                instance = null;
            }
            else
            {
                var owningType = field.OwningType;

                // Note that even if the field is static, we require that the this pointer
                // satisfy the same constraints as a non-static field  This happens to
                // be simpler and seems reasonable
                var actualThis = Pop(allowUninitThis: true);
                contentsScope = ReadFieldLifetime(actualThis, field);
                if (actualThis.Kind == StackValueKind.ValueType)
                    actualThis = StackValue.CreateByRef(actualThis.Type);

                var declaredThis = owningType.IsValueType ?
                    StackValue.CreateByRef(owningType, readOnly : true) : StackValue.CreateObjRef(owningType);

                CheckIsAssignable(actualThis, declaredThis);

                instance = actualThis.Type;
            }

            Check(_method.OwningType.CanAccess(field, instance), VerifierError.FieldAccess);

            if (HasLifetime(field.FieldType))
                LifetimeUnverifiable(contentsScope != LifetimeScope.Unknown);
            StackValue value = StackValue.CreateFromType(field.FieldType).WithLifetime(contentsScope);
            if (IsReadOnlyLifetimeField(field))
                value.SetIsReadOnly();
            Push(value);
        }

        void ImportAddressOfField(int token, bool isStatic)
        {
            var field = ResolveFieldToken(token);
            CheckLifetimeField(field);
            LifetimeInvalid(!field.FieldType.IsByRef);
            bool isPermanentHome = false;
            StackValue lifetimeAddress = StackValue.CreateByRef(field.FieldType)
                .WithLifetime(LifetimeScope.Global, capacity: LifetimeScope.Global);

            TypeDesc instance;
            if (isStatic)
            {
                Check(field.IsStatic, VerifierError.ExpectedStaticField);

                isPermanentHome = true;
                instance = null;

                // TODO: verification of readonly references https://github.com/dotnet/runtime/issues/57444
            }
            else
            {
                var owningType = field.OwningType;

                // Note that even if the field is static, we require that the this pointer
                // satisfy the same constraints as a non-static field  This happens to
                // be simpler and seems reasonable
                var actualThis = Pop(allowUninitThis: true);
                LifetimeScope contents = ReadFieldLifetime(actualThis, field);
                lifetimeAddress = lifetimeAddress.WithLifetime(
                    actualThis.Kind == StackValueKind.ObjRef ? LifetimeScope.Global :
                    actualThis.Kind == StackValueKind.ByRef ? actualThis.EscapeScope : LifetimeScope.Function,
                    contents,
                    actualThis.Kind == StackValueKind.ByRef ? actualThis.LifetimeTarget : -1,
                    capacity: actualThis.Kind == StackValueKind.ByRef ?
                        actualThis.LifetimeCapacity : actualThis.Kind == StackValueKind.ObjRef ?
                            LifetimeScope.Global : LifetimeScope.Function,
                    writeFloor: actualThis.Kind == StackValueKind.ValueType ? contents : actualThis.LifetimeWriteFloor);
                if (HasLifetime(field.FieldType) && actualThis.Kind == StackValueKind.ByRef && actualThis.IsWholeLifetimeTarget &&
                    actualThis.LifetimeTarget > 0 && _lifetimeCellTypes[actualThis.LifetimeTarget - 1] == owningType &&
                    GetLifetimeFieldMask(owningType, field, out ulong fieldMask) != ulong.MaxValue && fieldMask != 0)
                    lifetimeAddress.InitializedLifetimeFields = fieldMask;
                if (actualThis.IsReadOnly)
                    lifetimeAddress.SetIsReadOnly();
                if (actualThis.Kind == StackValueKind.ValueType)
                    actualThis = StackValue.CreateByRef(actualThis.Type);

                var declaredThis = owningType.IsValueType ?
                    StackValue.CreateByRef(owningType, readOnly: true) : StackValue.CreateObjRef(owningType);

                CheckIsAssignable(actualThis, declaredThis);

                isPermanentHome = actualThis.Kind == StackValueKind.ObjRef || actualThis.IsPermanentHome;
                instance = actualThis.Type;

                // TODO: verification of readonly references https://github.com/dotnet/runtime/issues/57444
                // if (field.IsInitOnly)
                //    Check(_method.IsConstructor && field.OwningType == _method.OwningType && actualThis.IsThisPtr, VerifierError.InitOnly);
            }

            Check(_method.OwningType.CanAccess(field, instance), VerifierError.FieldAccess);

            Push(StackValue.CreateByRef(field.FieldType, lifetimeAddress.IsReadOnly, isPermanentHome).CopyLifetime(lifetimeAddress));
        }

        void ImportStoreField(int token, bool isStatic)
        {
            ClearPendingPrefix(Prefix.Unaligned);
            ClearPendingPrefix(Prefix.Volatile);

            var value = Pop();
            var field = ResolveFieldToken(token);
            CheckLifetimeField(field);
            TypeDesc instance;
            StackValue lifetimeAddress = StackValue.CreateByRef(field.FieldType)
                .WithLifetime(LifetimeScope.Global, capacity: LifetimeScope.Global);

            if (isStatic)
            {
                Check(field.IsStatic, VerifierError.ExpectedStaticField);

                instance = null;

                if (field.IsInitOnly)
                    Check(_method.IsStaticConstructor && field.OwningType == _method.OwningType, VerifierError.InitOnly);
            }
            else
            {
                var owningType = field.OwningType;

                // Note that even if the field is static, we require that the this pointer
                // satisfy the same constraints as a non-static field  This happens to
                // be simpler and seems reasonable
                var actualThis = Pop(allowUninitThis: true);
                lifetimeAddress = actualThis.Kind switch
                {
                    StackValueKind.ObjRef => actualThis.WithLifetime(LifetimeScope.Global, capacity: LifetimeScope.Global),
                    StackValueKind.ValueType => actualThis.WithLifetime(LifetimeScope.Function,
                        target: -1, capacity: LifetimeScope.Function),
                    _ => actualThis,
                };
                if (actualThis.Kind == StackValueKind.ValueType)
                    actualThis = StackValue.CreateByRef(actualThis.Type);

                var declaredThis = owningType.IsValueType ?
                    StackValue.CreateByRef(owningType) : StackValue.CreateObjRef(owningType);

                CheckIsAssignable(actualThis, declaredThis);

                instance = actualThis.Type;

                if (field.IsInitOnly)
                    Check(field.OwningType == _method.OwningType && actualThis.IsThisPtr &&
                        (_method.IsConstructor || HasIsExternalInit(_method.Signature)), VerifierError.InitOnly);
            }

            // Check any constraints on the fields' class --- accessing the field might cause a class constructor to run.
            Check(field.OwningType.CheckConstraints(), VerifierError.UnsatisfiedFieldParentInst);

            Check(_method.OwningType.CanAccess(field, instance), VerifierError.FieldAccess);

            StackValue declared = StackValue.CreateFromType(field.FieldType);
            if (IsReadOnlyLifetimeField(field))
                declared.SetIsReadOnly();
            CheckIsAssignable(value, declared);
            StoreFieldLifetime(lifetimeAddress, value, field);
        }

        void ImportLoadIndirect(int token)
        {
            ImportLoadIndirect(ResolveTypeToken(token));
        }

        void ImportLoadIndirect(TypeDesc type)
        {
            ClearPendingPrefix(Prefix.Unaligned);
            ClearPendingPrefix(Prefix.Volatile);

            var address = Pop();
            CheckIsByRef(address);

            if (type == null)
            {
                CheckIsObjRef(address.Type);
                type = address.Type;
            }
            else
            {
                CheckIsAssignable(address.Type.GetVerificationType(), type.GetVerificationType());
            }
            LifetimeScope contents = ReadLifetime(address);
            if (HasLifetime(type))
                LifetimeUnverifiable(contents != LifetimeScope.Unknown);
            Push(StackValue.CreateFromType(type).WithLifetime(contents));
        }

        void ImportStoreIndirect(int token)
        {
            ImportStoreIndirect(ResolveTypeToken(token));
        }

        void ImportStoreIndirect(TypeDesc type)
        {
            ClearPendingPrefix(Prefix.Unaligned);
            ClearPendingPrefix(Prefix.Volatile);

            var value = Pop();
            var address = Pop();

            Check(!address.IsReadOnly, VerifierError.ReadOnlyIllegalWrite);

            CheckIsByRef(address);

            if (type == null)
                type = address.Type;

            var typeVal = StackValue.CreateFromType(type);
            var addressVal = StackValue.CreateFromType(address.Type);

            CheckIsAssignable(typeVal, addressVal);
            CheckIsAssignable(value, typeVal);
            StoreLifetime(address, value, type);
        }

        void ImportThrow()
        {
            var value = Pop();

            CheckIsObjRef(value);

            if (SanityChecks && value != StackValue.CreateObjRef(GetWellKnownType(WellKnownType.Object)))
            {
                CheckIsAssignable(value, StackValue.CreateFromType(GetWellKnownType(WellKnownType.Exception)),
                    VerifierError.ThrowOrCatchOnlyExceptionType);
            }

            EmptyTheStack();
        }

        void ImportLoadString(int token)
        {
            object tokenObj = _methodIL.GetObject(token);
            Check(tokenObj is String, VerifierError.StringOperand);

            Push(StackValue.CreateObjRef(_typeSystemContext.GetWellKnownType(WellKnownType.String)));
        }

        void ImportInitObj(int token)
        {
            var type = ResolveTypeToken(token);

            var value = Pop();

            Check(value.Kind == StackValueKind.ByRef, VerifierError.StackByRef, value);

            CheckIsAssignable(value, StackValue.CreateByRef(type));
            StoreLifetime(value, StackValue.CreateFromType(type).WithLifetime(LifetimeScope.Global), type);
        }

        void ImportBox(int token)
        {
            var type = ResolveTypeToken(token);

            var value = Pop();

            var targetType = StackValue.CreateFromType(type);

            if (!ValidationOnly || type is not GenericParameterDesc)
                Check(!IsByRefLike(targetType) ||
                    type is GenericParameterDesc && IsSupportedGenericBox(type), VerifierError.BoxByRef, targetType);

            Check(type.IsPrimitive || targetType.Kind == StackValueKind.ObjRef ||
                type.IsGenericParameter || type.IsValueType, VerifierError.ExpectedValClassObjRefVariable);

            Check(type.CheckConstraints(), VerifierError.UnsatisfiedBoxOperand);

            Check(_method.OwningType.CanAccess(type), VerifierError.TypeAccess);

            CheckIsAssignable(value, targetType);

            // for nullable<T> we push T
            var typeForBox = type.IsNullable ? type.Instantiation[0] : type;

            // even if type is a value type we want the ref
            Push(StackValue.CreateObjRef(typeForBox).CopyLifetime(value));
        }

        bool IsSupportedGenericBox(TypeDesc type)
        {
            // See docs/design/features/byreflike-generics.md, "Special IL sequences".
            int offset = _currentOffset;
            if (offset >= _ilBytes.Length || _basicBlocks[offset] is not null)
                return false;
            TypeDesc testedType = null;
            if (offset < _ilBytes.Length && (ILOpcode)_ilBytes[offset] == ILOpcode.isinst)
            {
                if (_ilBytes.Length - offset < 1 + sizeof(int))
                    return false;
                testedType = ResolveTypeToken(BinaryPrimitives.ReadInt32LittleEndian(_ilBytes.AsSpan(offset + 1)));
                offset += 1 + sizeof(int);
                if (offset >= _ilBytes.Length || _basicBlocks[offset] is not null)
                    return false;
            }
            if (offset < _ilBytes.Length && (ILOpcode)_ilBytes[offset] == ILOpcode.unbox_any)
                return _ilBytes.Length - offset >= 1 + sizeof(int) &&
                    (testedType is null || testedType == type) &&
                    ResolveTypeToken(BinaryPrimitives.ReadInt32LittleEndian(_ilBytes.AsSpan(offset + 1))) == type;
            return offset < _ilBytes.Length && (ILOpcode)_ilBytes[offset] is
                ILOpcode.brtrue or ILOpcode.brtrue_s or ILOpcode.brfalse or ILOpcode.brfalse_s;
        }

        static bool IsOffsetContained(int offset, int start, int length)
        {
            return start <= offset && offset < start + length;
        }

        void ImportLeave(BasicBlock target)
        {
            EmptyTheStack();

            PropagateThisState(_currentBasicBlock, target);
            PropagateLifetimeMemory(target);
            MarkBasicBlock(target);

            CheckIsValidLeaveTarget(_currentBasicBlock, target);
        }

        void ImportEndFinally()
        {
            // ECMA-335 I.12.4.2.8.2.6: the innermost enclosing protected block, filter or handler
            // shall be a finally or fault handler.
            if (Check(_currentBasicBlock.HandlerIndex.HasValue, VerifierError.Endfinally))
            {
                ILExceptionRegionKind handlerKind = _exceptionRegions[_currentBasicBlock.HandlerIndex.Value].ILRegion.Kind;
                if (Check(handlerKind is ILExceptionRegionKind.Finally or ILExceptionRegionKind.Fault, VerifierError.Endfinally))
                {
                    bool isFault = handlerKind == ILExceptionRegionKind.Fault;

                    // Test the filter first. A block in a filter can also be in a try block that encloses
                    // the filter's clause, and nothing can be nested in a filter, so when both lie inside
                    // the handler, the filter is the innermost.
                    if (IsInFilterNestedInHandler(_currentBasicBlock))
                        Invalid(isFault ? VerifierError.EndfaultInNestedFilter : VerifierError.EndfinallyInNestedFilter);
                    else if (IsInTryNestedInHandler(_currentBasicBlock))
                        Invalid(isFault ? VerifierError.EndfaultInNestedTry : VerifierError.EndfinallyInNestedTry);
                }
            }

            EmptyTheStack();
        }

        /// <summary>
        /// Checks whether the innermost try block enclosing <paramref name="block"/> lies inside the
        /// innermost handler enclosing it.
        /// </summary>
        bool IsInTryNestedInHandler(BasicBlock block)
        {
            if (!block.TryIndex.HasValue)
                return false;

            ref var handler = ref _exceptionRegions[block.HandlerIndex.Value].ILRegion;
            ref var tryRegion = ref _exceptionRegions[block.TryIndex.Value].ILRegion;
            return handler.HandlerOffset <= tryRegion.TryOffset &&
                tryRegion.TryOffset + tryRegion.TryLength <= handler.HandlerOffset + handler.HandlerLength;
        }

        /// <summary>
        /// Checks whether the filter enclosing <paramref name="block"/> lies inside the innermost
        /// handler enclosing it.
        /// </summary>
        bool IsInFilterNestedInHandler(BasicBlock block)
        {
            if (!block.FilterIndex.HasValue)
                return false;

            ref var handler = ref _exceptionRegions[block.HandlerIndex.Value].ILRegion;
            ref var filterRegion = ref _exceptionRegions[block.FilterIndex.Value].ILRegion;
            return handler.HandlerOffset <= filterRegion.FilterOffset &&
                filterRegion.HandlerOffset <= handler.HandlerOffset + handler.HandlerLength;
        }

        void ImportNewArray(int token)
        {
            var elementType = ResolveTypeToken(token);

            var length = Pop();

            Check(!IsByRefLike(StackValue.CreateFromType(elementType)), VerifierError.ArrayByRef);

            Push(StackValue.CreateObjRef(elementType.Context.GetArrayType(elementType)));
        }

        void ImportLoadElement(int token)
        {
            ImportLoadElement(ResolveTypeToken(token));
        }

        void ImportLoadElement(TypeDesc elementType)
        {
            var index = Pop();
            var array = Pop();

            CheckIsIndex(index);
            CheckIsArray(array);

            if (array.Type != null)
            {
                var actualElementType = ((ArrayType)array.Type).ElementType;

                if (elementType != null)
                {
                    CheckIsArrayElementCompatibleWith(actualElementType.GetVerificationType(), elementType);
                }
                else
                {
                    elementType = actualElementType;
                    CheckIsObjRef(elementType);
                }
            }

            // ldelem.ref on a null array has no element type; the result is a null reference
            Push(elementType != null ? StackValue.CreateFromType(elementType) : StackValue.CreateObjRef(null));
        }

        void ImportStoreElement(int token)
        {
            ImportStoreElement(ResolveTypeToken(token));
        }

        void ImportStoreElement(TypeDesc elementType)
        {
            var value = Pop();
            var index = Pop();
            var array = Pop();

            CheckIsIndex(index);
            CheckIsArray(array);

            if (array.Type != null)
            {
                var actualElementType = ((ArrayType)array.Type).ElementType;

                if (elementType != null)
                {
                    CheckIsArrayElementCompatibleWith(elementType, actualElementType.GetVerificationType());
                }
                else
                {
                    elementType = actualElementType;
                    CheckIsObjRef(elementType);
                }
            }

            if (elementType != null)
            {
                // TODO: Change to CheckIsArrayElementCompatibleWith for two intermediate types
                CheckIsAssignable(value, StackValue.CreateFromType(elementType));
            }
        }

        void ImportAddressOfElement(int token)
        {
            var elementType = ResolveTypeToken(token);

            var index = Pop();
            var array = Pop();

            CheckIsIndex(index);
            CheckIsArray(array);

            if (array.Type != null)
            {
                var actualElementType = ((ArrayType)array.Type).ElementType;

                CheckIsPointerElementCompatibleWith(actualElementType, elementType);
            }

            // an array interior pointer is always on the heap, hence permanentHome = true
            Push(StackValue.CreateByRef(elementType, HasPendingPrefix(Prefix.ReadOnly), true));
            ClearPendingPrefix(Prefix.ReadOnly);
        }

        void ImportLoadLength()
        {
            var array = Pop();

            CheckIsArray(array);

            Push(StackValue.CreatePrimitive(StackValueKind.NativeInt));
        }

        void ImportUnaryOperation(ILOpcode opCode)
        {
            var operand = Pop();

            switch (opCode)
            {
                case ILOpcode.neg:
                    CheckIsNumeric(operand);
                    break;
                case ILOpcode.not:
                    CheckIsInteger(operand);
                    break;
                default:
                    Debug.Fail("Unexpected branch opcode");
                    break;
            }

            Push(StackValue.CreatePrimitive(operand.Kind));
        }

        void ImportCpOpj(int token)
        {
            var type = ResolveTypeToken(token);

            var src = Pop();
            var dst = Pop();

            bool sourceIsByRef = Check(src.Kind == StackValueKind.ByRef, VerifierError.StackByRef, src);
            bool destinationIsByRef = Check(dst.Kind == StackValueKind.ByRef, VerifierError.StackByRef, dst);

            // ECMA-335 III.4.4: verify source-to-token and token-to-destination assignability.
            if (sourceIsByRef)
                CheckIsAssignable(src.Type.GetVerificationType(), type.GetVerificationType());
            if (destinationIsByRef)
            {
                Check(!dst.IsReadOnly, VerifierError.ReadOnlyIllegalWrite);
                CheckIsAssignable(type.GetVerificationType(), dst.Type.GetVerificationType());
            }
            if (sourceIsByRef && destinationIsByRef)
                StoreLifetime(dst, StackValue.CreateFromType(type).WithLifetime(ReadLifetime(src)), type);
        }

        void ImportUnbox(int token, ILOpcode opCode)
        {
            var type = ResolveTypeToken(token);

            StackValue value = Pop();
            CheckIsObjRef(value);

            if (opCode == ILOpcode.unbox_any)
            {
                StackValue result = StackValue.CreateFromType(type);
                Push(HasLifetime(type) ? result.WithLifetime(ValueLifetime(value)) : result);
            }
            else
            {
                Check(type.IsValueType, VerifierError.ValueTypeExpected);

                // We always come from an ObjRef, hence this is permanentHome
                Push(StackValue.CreateByRef(type, true, true));
            }
        }

        void ImportCkFinite()
        {
            var value = Pop();

            Check(value.Kind == StackValueKind.Float, VerifierError.ExpectedFloatType);

            Push(value);
        }

        void ImportLdToken(int token)
        {
            Object obj = ResolveToken(token);

            WellKnownType handleKind;

            if (obj is TypeDesc)
            {
                handleKind = WellKnownType.RuntimeTypeHandle;
            }
            else
            if (obj is MethodDesc)
            {
                handleKind = WellKnownType.RuntimeMethodHandle;
            }
            else
            if (obj is FieldDesc)
            {
                handleKind = WellKnownType.RuntimeFieldHandle;
            }
            else
            {
                throw new BadImageFormatException("Invalid token");
            }

            var handleType = _typeSystemContext.GetWellKnownType(handleKind);

            Push(StackValue.CreateValueType(handleType));
        }

        void ImportLocalAlloc()
        {
            // localloc is never verifiable (III.3.47); the checks below are validity rules.
            Unverifiable(VerifierError.Unverifiable);

            Check(!_currentBasicBlock.FilterIndex.HasValue && !_currentBasicBlock.HandlerIndex.HasValue, VerifierError.LocallocInHandler);

            var size = Pop();

            Check(_stackTop == 0, VerifierError.LocallocStackNotEmpty);

            // The size is a native unsigned int or an unsigned int32.
            CheckIsIndex(size);

            Push(StackValue.CreatePrimitive(StackValueKind.NativeInt));
        }

        void ImportEndFilter()
        {
            if (Check(_currentBasicBlock.FilterIndex.HasValue, VerifierError.Endfilter))
                Check(_currentOffset == _exceptionRegions[_currentBasicBlock.FilterIndex.Value].ILRegion.HandlerOffset, VerifierError.Endfilter);

            var result = Pop(allowUninitThis: true);
            Check(result.Kind == StackValueKind.Int32, VerifierError.StackUnexpected, result);
            Check(_stackTop == 0, VerifierError.EndfilterStack);
        }

        void ImportCpBlk()
        {
            ClearPendingPrefix(Prefix.Unaligned);
            ClearPendingPrefix(Prefix.Volatile);

            Unverifiable(VerifierError.Unverifiable);

            var size = Pop();
            var srcaddr = Pop();
            var dstaddr = Pop();

            CheckIsInteger(size);

            // TODO: Validate srcaddr, dstaddr
        }

        void ImportInitBlk()
        {
            ClearPendingPrefix(Prefix.Unaligned);
            ClearPendingPrefix(Prefix.Volatile);

            Unverifiable(VerifierError.Unverifiable);

            var size = Pop();
            var value = Pop();
            var addr = Pop();

            CheckIsInteger(size);
            CheckIsInteger(value);

            // TODO: Validate addr
        }

        void ImportRethrow()
        {
            if (_currentBasicBlock.HandlerIndex.HasValue)
            {
                var eR = _exceptionRegions[_currentBasicBlock.HandlerIndex.Value].ILRegion;

                //in case a simple catch
                if (eR.Kind == ILExceptionRegionKind.Catch)
                {
                    return;
                }

                //in case a filter make sure rethrow is within the handler
                if (eR.Kind == ILExceptionRegionKind.Filter &&
                    _currentOffset >= eR.HandlerOffset &&
                    _currentOffset <= eR.HandlerOffset + eR.HandlerLength)
                {
                    return;
                }
            }

            Invalid(VerifierError.Rethrow);
        }

        void ImportSizeOf(int token)
        {
            var type = ResolveTypeToken(token);

            Push(StackValue.CreatePrimitive(StackValueKind.Int32));
        }

        //
        // Prefix
        //

        void ImportUnalignedPrefix(byte alignment)
        {
            Check(alignment is 1 or 2 or 4, VerifierError.UnalignedAlignment);
            CheckPendingPrefix(_pendingPrefix & ~Prefix.Volatile);
            _pendingPrefix |= Prefix.Unaligned;
        }

        void ImportVolatilePrefix()
        {
            CheckPendingPrefix(_pendingPrefix & ~Prefix.Unaligned);
            _pendingPrefix |= Prefix.Volatile;
        }

        void ImportTailPrefix()
        {
            CheckPendingPrefix(_pendingPrefix);
            _pendingPrefix |= Prefix.Tail;

            Check(!_currentBasicBlock.TryIndex.HasValue && !_currentBasicBlock.FilterIndex.HasValue &&
                !_currentBasicBlock.HandlerIndex.HasValue, VerifierError.TailCallInsideER);
        }

        void ImportConstrainedPrefix(int token)
        {
            CheckPendingPrefix(_pendingPrefix);
            _pendingPrefix |= Prefix.Constrained;

            _constrained = ResolveTypeToken(token);
        }

        void ImportNoPrefix(byte mask)
        {
            Unverifiable(VerifierError.Unverifiable);

            CheckPendingPrefix(_pendingPrefix);
            _pendingPrefix |= Prefix.No;
        }

        void ImportReadOnlyPrefix()
        {
            CheckPendingPrefix(_pendingPrefix);
            _pendingPrefix |= Prefix.ReadOnly;
        }

        void CheckPendingPrefix(Prefix mask)
        {
            if (mask == 0) return;

            //illegal to stack prefixes
            Check((mask & Prefix.Unaligned) == 0, VerifierError.Unaligned);
            Check((mask & Prefix.Tail) == 0, VerifierError.TailCall);
            Check((mask & Prefix.Volatile) == 0, VerifierError.Volatile);
            Check((mask & Prefix.ReadOnly) == 0, VerifierError.ReadOnly);
            Check((mask & Prefix.Constrained) == 0, VerifierError.Constrained);
        }

        static bool HasIsExternalInit(MethodSignature signature)
        {
            if (signature.HasEmbeddedSignatureData)
            {
                foreach (var data in signature.GetEmbeddedSignatureData())
                {
                    if (data.type is MetadataType mdType && mdType.Namespace == "System.Runtime.CompilerServices"u8 && mdType.Name == "IsExternalInit"u8 &&
                        data.index == MethodSignature.IndexOfCustomModifiersOnReturnType)
                        return true;
                }
            }

            return false;
        }

        bool HasPendingPrefix(Prefix prefix)
        {
            return (_pendingPrefix & prefix) != 0;
        }

        void ClearPendingPrefix(Prefix prefix)
        {
            _pendingPrefix &= ~prefix;
        }

        void ReportInvalidBranchTarget(int targetOffset)
        {
            Invalid(VerifierError.BadBranch);
            // The later passes index the basic block array with the branch target.
            AbortMethodVerification();
        }

        void ReportFallthroughAtEndOfMethod()
        {
            Invalid(VerifierError.MethodFallthrough);
            AbortMethodVerification();
        }

        void ReportMethodEndInsideInstruction()
        {
            Invalid(VerifierError.MethodEnd);
            AbortMethodVerification();
        }

        void ReportInvalidInstruction(ILOpcode opcode)
        {
            Invalid(VerifierError.UnknownOpcode);
        }

        void ReportInvalidExceptionRegion()
        {
            Invalid(VerifierError.EHClauseOutOfRange);
            AbortMethodVerification();
        }

        //
        // Variable argument lists and typed references
        //

        void ImportArgList()
        {
            throw new PlatformNotSupportedException("RuntimeArgumentHandle not supported in .NET Core");
        }

        void ImportRefAnyType()
        {
            var typedReference = Pop();
            CheckIsAssignable(typedReference, StackValue.CreateValueType(GetWellKnownType(WellKnownType.TypedReference)));

            Push(StackValue.CreateValueType(GetWellKnownType(WellKnownType.RuntimeTypeHandle)));
        }

        void ImportMkRefAny(int token)
        {
            var type = ResolveTypeToken(token);

            var ptr = Pop();

            // ECMA-335 III.4.19: verification requires a managed pointer to an instance of the class.
            // The class may be byref-like: the ECMA-335 augments allow a managed pointer to a byref-like type.
            if (Check(ptr.Kind == StackValueKind.ByRef, VerifierError.StackByRef, ptr))
            {
                // III.1.8.1.2.2: a controlled-mutability managed pointer cannot be used with mkrefany.
                Check(!ptr.IsReadOnly, VerifierError.ReadOnlyInMkrefany);

                if (ptr.Type != type)
                    Invalid(VerifierError.StackUnexpected, ptr, StackValue.CreateByRef(type));
            }

            Check(_method.OwningType.CanAccess(type), VerifierError.TypeAccess);

            // Only tracked value cells can be invalidated after a callee writes through the typed reference.
            if (HasLifetimeContents(type))
                LifetimeUnverifiable(ptr.LifetimeTarget > 0 && ptr.LifetimeTarget - 1 < _variableCount);

            Push(StackValue.CreateValueType(GetWellKnownType(WellKnownType.TypedReference)));
        }

        void ImportRefAnyVal(int token)
        {
            var type = ResolveTypeToken(token);

            var typedReference = Pop();
            CheckIsAssignable(typedReference, StackValue.CreateValueType(GetWellKnownType(WellKnownType.TypedReference)));

            // The target may belong to any ancestor frame, not just the immediate caller.
            Push(StackValue.CreateByRef(type).WithLifetime(LifetimeScope.Unknown, capacity: LifetimeScope.Global));
        }
    }
}
