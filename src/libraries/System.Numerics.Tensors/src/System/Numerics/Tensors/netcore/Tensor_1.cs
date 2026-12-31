// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace System.Numerics.Tensors
{
    /// <summary>
    /// Represents a tensor.
    /// </summary>
    public sealed class Tensor<T> : ITensor<Tensor<T>, T>, IEnumerable<T>
    {
        /// <summary>Gets an empty tensor.</summary>
        public static Tensor<T> Empty { get; } = new();

        internal readonly TensorShape _shape;
        internal readonly T[] _values;
        internal readonly int _start;

        internal Tensor(scoped ReadOnlySpan<nint> lengths, scoped ReadOnlySpan<nint> strides, bool pinned)
        {
            _shape = TensorShape.Create(lengths, strides, pinned);
            _values = GC.AllocateArray<T>(checked((int)(_shape.LinearLength)), pinned);
            _start = 0;
        }

        internal Tensor(T[]? array)
        {
            ThrowHelper.ThrowIfArrayTypeMismatch(array);
            _shape = TensorShape.Create(array);
            _values = (array is not null) ? array : [];
            _start = 0;
        }

        internal Tensor(T[]? array, scoped ReadOnlySpan<nint> lengths, scoped ReadOnlySpan<nint> strides)
        {
            ThrowHelper.ThrowIfArrayTypeMismatch(array);
            _shape = TensorShape.Create(array, lengths, strides);
            _values = (array is not null) ? array : [];
            _start = 0;
        }

        internal Tensor(T[]? array, int start, scoped ReadOnlySpan<nint> lengths, scoped ReadOnlySpan<nint> strides, bool pinned = false)
        {
            ThrowHelper.ThrowIfArrayTypeMismatch(array);
            _shape = TensorShape.Create(array, start, lengths, strides, pinned);
            _values = (array is not null) ? array : [];
            _start = start;
        }

        internal Tensor(T[] array, in TensorShape shape)
        {
            ThrowHelper.ThrowIfArrayTypeMismatch(array);

            _shape = shape;
            _values = array;
            _start = 0;
        }

        internal Tensor(T[] array, int start, in TensorShape shape)
        {
            ThrowHelper.ThrowIfArrayTypeMismatch(array);

            _shape = shape;
            _values = array;
            _start = start;
        }

        private Tensor()
        {
            _shape = default;
            _values = [];
            _start = 0;
        }

        /// <inheritdoc cref="TensorSpan{T}.this[ReadOnlySpan{nint}]" />
        public ref T this[params scoped ReadOnlySpan<nint> indexes]
        {
            get
            {
                // SAFETY: To be audited
                unsafe
                {
                    return ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(_values), _start + _shape.GetLinearOffset<TensorShape.GetOffsetAndLengthForNInt, nint>(indexes));
                }
            }
        }

        /// <inheritdoc cref="TensorSpan{T}.this[ReadOnlySpan{NIndex}]" />
        public ref T this[params scoped ReadOnlySpan<NIndex> indexes]
        {
            get
            {
                // SAFETY: To be audited
                unsafe
                {
                    return ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(_values), _start + _shape.GetLinearOffset<TensorShape.GetOffsetAndLengthForNIndex, NIndex>(indexes));
                }
            }
        }

        /// <inheritdoc cref="TensorSpan{T}.this[ReadOnlySpan{NRange}]" />
        public Tensor<T> this[params ReadOnlySpan<NRange> ranges]
        {
            get => Slice(ranges);
            set => value.CopyTo(Slice(ranges));
        }

        /// <inheritdoc cref="IReadOnlyTensor.FlattenedLength" />
        public nint FlattenedLength => _shape.FlattenedLength;

        /// <inheritdoc cref="IReadOnlyTensor.HasAnyDenseDimensions" />
        public bool HasAnyDenseDimensions => _shape.HasAnyDenseDimensions;

        /// <inheritdoc cref="IReadOnlyTensor.IsDense" />
        public bool IsDense => _shape.IsDense;

        /// <inheritdoc cref="IReadOnlyTensor.IsEmpty" />
        public bool IsEmpty => _shape.IsEmpty;

        /// <inheritdoc cref="IReadOnlyTensor.IsPinned" />
        public bool IsPinned => _shape.IsPinned;

        /// <inheritdoc cref="IReadOnlyTensor.Lengths" />
        public ReadOnlySpan<nint> Lengths => _shape.Lengths;

        /// <inheritdoc cref="IReadOnlyTensor.Rank" />
        public int Rank => _shape.Rank;

        /// <inheritdoc cref="IReadOnlyTensor.Strides" />
        public ReadOnlySpan<nint> Strides => _shape.Strides;

        /// <summary>Defines an implicit conversion of an array to a tensor.</summary>
        /// <param name="array">The array to convert to a tensor.</param>
        /// <returns>The tensor span that corresponds to <paramref name="array" />.</returns>
        public static implicit operator Tensor<T>(T[] array) => Tensor.Create(array);

        /// <summary>Defines an implicit conversion of a tensor to a tensor span.</summary>
        /// <param name="tensor">The tensor to convert to a tensor span.</param>
        /// <returns>The tensor that corresponds to <paramref name="tensor" />.</returns>
        public static implicit operator TensorSpan<T>(Tensor<T> tensor) => tensor.AsTensorSpan();

        /// <inheritdoc cref="TensorSpan{T}.implicit operator ReadOnlyTensorSpan{T}(in TensorSpan{T})" />
        public static implicit operator ReadOnlyTensorSpan<T>(Tensor<T> tensor) => tensor.AsReadOnlyTensorSpan();

        /// <inheritdoc cref="IReadOnlyTensor{TSelf, T}.AsReadOnlyTensorSpan()" />
        public ReadOnlyTensorSpan<T> AsReadOnlyTensorSpan()
        {
            // SAFETY: To be audited
            unsafe
            {
                return new ReadOnlyTensorSpan<T>(ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(_values), _start), in _shape);
            }
        }

        /// <inheritdoc cref="IReadOnlyTensor{TSelf, T}.AsReadOnlyTensorSpan(ReadOnlySpan{nint})" />
        public ReadOnlyTensorSpan<T> AsReadOnlyTensorSpan(params scoped ReadOnlySpan<nint> startIndexes) => AsReadOnlyTensorSpan().Slice(startIndexes);

        /// <inheritdoc cref="IReadOnlyTensor{TSelf, T}.AsReadOnlyTensorSpan(ReadOnlySpan{NIndex})" />
        public ReadOnlyTensorSpan<T> AsReadOnlyTensorSpan(params scoped ReadOnlySpan<NIndex> startIndexes) => AsReadOnlyTensorSpan().Slice(startIndexes);

        /// <inheritdoc cref="IReadOnlyTensor{TSelf, T}.AsReadOnlyTensorSpan(ReadOnlySpan{NRange})" />
        public ReadOnlyTensorSpan<T> AsReadOnlyTensorSpan(params scoped ReadOnlySpan<NRange> ranges) => AsReadOnlyTensorSpan().Slice(ranges);

        /// <inheritdoc cref="ITensor{TSelf, T}.AsTensorSpan()" />
        public TensorSpan<T> AsTensorSpan()
        {
            // SAFETY: To be audited
            unsafe
            {
                return new TensorSpan<T>(ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(_values), _start), in _shape);
            }
        }

        /// <inheritdoc cref="ITensor{TSelf, T}.AsTensorSpan(ReadOnlySpan{nint})" />
        public TensorSpan<T> AsTensorSpan(params scoped ReadOnlySpan<nint> startIndexes) => AsTensorSpan().Slice(startIndexes);

        /// <inheritdoc cref="ITensor{TSelf, T}.AsTensorSpan(ReadOnlySpan{NIndex})" />
        public TensorSpan<T> AsTensorSpan(params scoped ReadOnlySpan<NIndex> startIndexes) => AsTensorSpan().Slice(startIndexes);

        /// <inheritdoc cref="ITensor{TSelf, T}.AsTensorSpan(ReadOnlySpan{NRange})" />
        public TensorSpan<T> AsTensorSpan(params scoped ReadOnlySpan<NRange> ranges) => AsTensorSpan().Slice(ranges);

        /// <inheritdoc cref="ITensor.Clear()" />
        public void Clear() => AsTensorSpan().Clear();

        /// <inheritdoc cref="IReadOnlyTensor{TSelf, T}.CopyTo(in TensorSpan{T})" />
        public void CopyTo(scoped in TensorSpan<T> destination)
        {
            if (!TryCopyTo(destination))
            {
                ThrowHelper.ThrowArgument_DestinationTooShort();
            }
        }

        /// <inheritdoc cref="ITensor{TSelf, T}.Fill(T)" />
        public void Fill(T value) => AsTensorSpan().Fill(value);

        /// <inheritdoc cref="IReadOnlyTensor{TSelf, T}.FlattenTo(Span{T})" />
        public void FlattenTo(scoped Span<T> destination)
        {
            if (!TryFlattenTo(destination))
            {
                ThrowHelper.ThrowArgument_DestinationTooShort();
            }
        }

        /// <inheritdoc cref="ITensor{TSelf, T}.GetDimensionSpan(int)" />
        public TensorDimensionSpan<T> GetDimensionSpan(int dimension) => AsTensorSpan().GetDimensionSpan(dimension);

        /// <summary>Gets an enumerator for the readonly tensor.</summary>
        public Enumerator GetEnumerator() => new Enumerator(this);

        /// <inheritdoc cref="ITensor{TSelf, T}.GetPinnableReference()" />
        [EditorBrowsable(EditorBrowsableState.Never)]
        public ref T GetPinnableReference()
        {
            // Ensure that the native code has just one forward branch that is predicted-not-taken.
            ref T ret = ref Unsafe.NullRef<T>();
            if (_shape.FlattenedLength != 0)
            {
                // SAFETY: To be audited
                unsafe
                {
                    ret = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(_values), _start);
                }
            }
            return ref ret;
        }

        /// <inheritdoc cref="ITensor{TSelf, T}.GetSpan(ReadOnlySpan{nint}, int)" />
        public Span<T> GetSpan(scoped ReadOnlySpan<nint> startIndexes, int length) => AsTensorSpan().GetSpan(startIndexes, length);

        /// <inheritdoc cref="ITensor{TSelf, T}.GetSpan(ReadOnlySpan{NIndex}, int)" />
        public Span<T> GetSpan(scoped ReadOnlySpan<NIndex> startIndexes, int length) => AsTensorSpan().GetSpan(startIndexes, length);

        /// <summary>Pins and gets a <see cref="MemoryHandle"/> to the backing memory.</summary>
        /// <returns><see cref="MemoryHandle"/></returns>
        public MemoryHandle GetPinnedHandle()
        {
            GCHandle handle = GCHandle.Alloc(_values, GCHandleType.Pinned);
            // SAFETY: To be audited
            unsafe
            {
                return new MemoryHandle(Unsafe.AsPointer(ref GetPinnableReference()), handle);
            }
        }

        /// <inheritdoc cref="IReadOnlyTensor{TSelf, T}.Slice(ReadOnlySpan{nint})" />
        public Tensor<T> Slice(params ReadOnlySpan<nint> startIndexes)
        {
            TensorShape shape = _shape.Slice<TensorShape.GetOffsetAndLengthForSlice, nint>(startIndexes, out nint linearOffset);

            // The source tensor can have no more than int.MaxValue elements so linearOffset will always be in range of int.
            Debug.Assert((int)(linearOffset) == linearOffset);

            return new Tensor<T>(
                _values,
                (int)(_start + linearOffset),
                in shape
            );
        }

        /// <inheritdoc cref="IReadOnlyTensor{TSelf, T}.Slice(ReadOnlySpan{NIndex})" />
        public Tensor<T> Slice(params ReadOnlySpan<NIndex> startIndexes)
        {
            TensorShape shape = _shape.Slice<TensorShape.GetOffsetAndLengthForNIndex, NIndex>(startIndexes, out nint linearOffset);

            // The source tensor can have no more than int.MaxValue elements so linearOffset will always be in range of int.
            Debug.Assert((int)(linearOffset) == linearOffset);

            return new Tensor<T>(
                _values,
                (int)(_start + linearOffset),
                in shape
            );
        }

        /// <inheritdoc cref="IReadOnlyTensor{TSelf, T}.Slice(ReadOnlySpan{NRange})" />
        public Tensor<T> Slice(params ReadOnlySpan<NRange> ranges)
        {
            TensorShape shape = _shape.Slice<TensorShape.GetOffsetAndLengthForNRange, NRange>(ranges, out nint linearOffset);

            // The source tensor can have no more than int.MaxValue elements so linearOffset will always be in range of int.
            Debug.Assert((int)(linearOffset) == linearOffset);

            return new Tensor<T>(
                _values,
                (int)(_start + linearOffset),
                in shape
            );
        }

        /// <inheritdoc cref="IReadOnlyTensor{TSelf, T}.ToDenseTensor()" />
        public Tensor<T> ToDenseTensor()
        {
            Tensor<T> result = this;

            if (!IsDense)
            {
                result = Tensor.CreateFromShape<T>(Lengths, IsPinned);
                CopyTo(result);
            }

            return result;
        }

        /// <inheritdoc cref="IReadOnlyTensor{TSelf, T}.TryCopyTo(in TensorSpan{T})" />
        public bool TryCopyTo(scoped in TensorSpan<T> destination) => AsReadOnlyTensorSpan().TryCopyTo(destination);

        /// <inheritdoc cref="IReadOnlyTensor{TSelf, T}.TryFlattenTo(Span{T})" />
        public bool TryFlattenTo(scoped Span<T> destination) => AsReadOnlyTensorSpan().TryFlattenTo(destination);

        /// <inheritdoc cref="ITensor{TSelf, T}.TryGetSpan(ReadOnlySpan{nint}, int, out Span{T})" />
        public bool TryGetSpan(scoped ReadOnlySpan<nint> startIndexes, int length, out Span<T> span) => AsTensorSpan().TryGetSpan(startIndexes, length, out span);

        /// <inheritdoc cref="ITensor{TSelf, T}.TryGetSpan(ReadOnlySpan{NIndex}, int, out Span{T})" />
        public bool TryGetSpan(scoped ReadOnlySpan<NIndex> startIndexes, int length, out Span<T> span) => AsTensorSpan().TryGetSpan(startIndexes, length, out span);

        /// <inheritdoc cref="IReadOnlyTensor{TSelf, T}.TryGetSpan(ReadOnlySpan{nint}, int, out ReadOnlySpan{T})" />
        public bool TryGetSpan(scoped ReadOnlySpan<nint> startIndexes, int length, out ReadOnlySpan<T> span) => AsReadOnlyTensorSpan().TryGetSpan(startIndexes, length, out span);

        /// <inheritdoc cref="IReadOnlyTensor{TSelf, T}.TryGetSpan(ReadOnlySpan{NIndex}, int, out ReadOnlySpan{T})" />
        public bool TryGetSpan(scoped ReadOnlySpan<NIndex> startIndexes, int length, out ReadOnlySpan<T> span) => AsReadOnlyTensorSpan().TryGetSpan(startIndexes, length, out span);

        /// <inheritdoc cref="ReadOnlyTensorSpan{T}.ToString()" />
        public override string ToString() => ToString([]);

        /// <inheritdoc cref="ReadOnlyTensorSpan{T}.ToString(ReadOnlySpan{nint})" />
        public string ToString(params scoped ReadOnlySpan<nint> maximumLengths) => Tensor.ToString(AsReadOnlyTensorSpan(), maximumLengths, "System.Numerics.Tensors.Tensor");

        //
        // IEnumerable
        //

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        //
        // IEnumerable<T>
        //

        IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();

        //
        // IReadOnlyTensor
        //

        object? IReadOnlyTensor.this[params scoped ReadOnlySpan<NIndex> indexes] => this[indexes];

        object? IReadOnlyTensor.this[params scoped ReadOnlySpan<nint> indexes] => this[indexes];

        //
        // IReadOnlyTensor<TSelf, T>
        //

        ref readonly T IReadOnlyTensor<Tensor<T>, T>.this[params ReadOnlySpan<nint> indexes] => ref this[indexes];

        ref readonly T IReadOnlyTensor<Tensor<T>, T>.this[params ReadOnlySpan<NIndex> indexes] => ref this[indexes];

        ReadOnlyTensorDimensionSpan<T> IReadOnlyTensor<Tensor<T>, T>.GetDimensionSpan(int dimension) => AsReadOnlyTensorSpan().GetDimensionSpan(dimension);

        ref readonly T IReadOnlyTensor<Tensor<T>, T>.GetPinnableReference() => ref GetPinnableReference();

        ReadOnlySpan<T> IReadOnlyTensor<Tensor<T>, T>.GetSpan(scoped ReadOnlySpan<nint> startIndexes, int length) => AsReadOnlyTensorSpan().GetSpan(startIndexes, length);

        ReadOnlySpan<T> IReadOnlyTensor<Tensor<T>, T>.GetSpan(scoped ReadOnlySpan<NIndex> startIndexes, int length) => AsReadOnlyTensorSpan().GetSpan(startIndexes, length);

        //
        // ITensor
        //

        bool ITensor.IsReadOnly => false;

        object? ITensor.this[params scoped ReadOnlySpan<NIndex> indexes]
        {
            get => this[indexes];

            set
            {
                this[indexes] = (T)value!;
            }
        }

        object? ITensor.this[params scoped ReadOnlySpan<nint> indexes]
        {
            get => this[indexes];

            set
            {
                this[indexes] = (T)value!;
            }
        }

        void ITensor.Fill(object value) => Fill(value is T t ? t : throw new ArgumentException($"Cannot convert {value} to {typeof(T)}"));

        //
        // ITensor<TSelf, T>
        //

        static Tensor<T> ITensor<Tensor<T>, T>.CreateFromShape(scoped ReadOnlySpan<nint> lengths, bool pinned) => Tensor.CreateFromShape<T>(lengths, pinned);

        static Tensor<T> ITensor<Tensor<T>, T>.CreateFromShape(scoped ReadOnlySpan<nint> lengths, scoped ReadOnlySpan<nint> strides, bool pinned) => Tensor.CreateFromShape<T>(lengths, strides, pinned);

        static Tensor<T> ITensor<Tensor<T>, T>.CreateFromShapeUninitialized(scoped ReadOnlySpan<nint> lengths, bool pinned) => Tensor.CreateFromShapeUninitialized<T>(lengths, pinned);

        static Tensor<T> ITensor<Tensor<T>, T>.CreateFromShapeUninitialized(scoped ReadOnlySpan<nint> lengths, scoped ReadOnlySpan<nint> strides, bool pinned) => Tensor.CreateFromShapeUninitialized<T>(lengths, strides, pinned);

        /// <summary>Enumerates the elements of a tensor.</summary>
        public struct Enumerator : IEnumerator<T>
        {
            private readonly Tensor<T> _tensor;
            private nint _linearOffset;
            private nint _itemsEnumerated;
            private bool _hasCurrent;

            internal Enumerator(Tensor<T> tensor)
            {
                _tensor = tensor;
                _linearOffset = tensor._start;
                _itemsEnumerated = 0;
                _hasCurrent = false;
            }

            /// <inheritdoc cref="IEnumerator{T}.Current" />
            public readonly ref T Current
            {
                get
                {
                    if (!_hasCurrent)
                    {
                        ThrowHelper.ThrowInvalidOperation_EnumerationNotPositioned();
                    }
                    // SAFETY: To be audited
                    unsafe
                    {
                        return ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(_tensor._values), _linearOffset);
                    }
                }
            }

            /// <inheritdoc cref="IEnumerator.MoveNext()" />
            public bool MoveNext()
            {
                if (_itemsEnumerated == _tensor._shape.FlattenedLength)
                {
                    _hasCurrent = false;
                    return false;
                }

                _linearOffset = _tensor._start + (_tensor.IsDense
                    ? _itemsEnumerated
                    : _tensor._shape.GetLinearOffsetForDimension(_itemsEnumerated, _tensor.Rank));

                _itemsEnumerated++;
                _hasCurrent = true;
                return true;
            }

            /// <inheritdoc cref="IEnumerator.Reset()" />
            public void Reset()
            {
                _linearOffset = _tensor._start;
                _itemsEnumerated = 0;
                _hasCurrent = false;
            }

            //
            // IDisposable
            //

            void IDisposable.Dispose() { }

            //
            // IEnumerator
            //

            readonly object? IEnumerator.Current => Current;

            //
            // IEnumerator<T>
            //

            readonly T IEnumerator<T>.Current => Current;
        }
    }
}
