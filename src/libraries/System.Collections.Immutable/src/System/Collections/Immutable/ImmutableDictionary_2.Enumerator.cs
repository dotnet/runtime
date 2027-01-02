// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;

namespace System.Collections.Immutable
{
    /// <content>
    /// Contains the inner <see cref="ImmutableDictionary{TKey, TValue}.Enumerator"/> struct.
    /// </content>
    public partial class ImmutableDictionary<TKey, TValue>
    {
        /// <summary>
        /// Enumerates the contents of the collection in an allocation-free manner.
        /// </summary>
        public struct Enumerator : IEnumerator<KeyValuePair<TKey, TValue>>, IDisposable
        {
            /// <summary>
            /// The builder being enumerated, if applicable.
            /// </summary>
            private readonly Builder? _builder;

            /// <summary>
            /// The enumerator over the sorted dictionary whose keys are hash values.
            /// </summary>
            private SortedInt32KeyNode<HashBucket>.Enumerator _mapEnumerator;

            /// <summary>
            /// The enumerator in use within an individual <see cref="HashBucket"/>'s collision list.
            /// </summary>
            private ImmutableList<KeyValuePair<TKey, TValue>>.Enumerator _additionalEnumerator;

            /// <summary>
            /// The current element.
            /// </summary>
            private KeyValuePair<TKey, TValue> _current;

            /// <summary>
            /// Whether <see cref="_current"/> is valid.
            /// </summary>
            private bool _hasCurrent;

            /// <summary>
            /// Whether we are currently enumerating <see cref="_additionalEnumerator"/>.
            /// </summary>
            private bool _enumeratingAdditional;

            /// <summary>
            /// The version of the builder (when applicable) that is being enumerated.
            /// </summary>
            private int _enumeratingBuilderVersion;

            /// <summary>
            /// Initializes a new instance of the <see cref="ImmutableDictionary{TKey, TValue}.Enumerator"/> struct.
            /// </summary>
            /// <param name="root">The root.</param>
            /// <param name="builder">The builder, if applicable.</param>
            internal Enumerator(SortedInt32KeyNode<HashBucket> root, Builder? builder = null)
            {
                _builder = builder;
                _mapEnumerator = new SortedInt32KeyNode<HashBucket>.Enumerator(root);
                _additionalEnumerator = default;
                _current = default;
                _hasCurrent = false;
                _enumeratingAdditional = false;
                _enumeratingBuilderVersion = builder != null ? builder.Version : -1;
            }

            /// <summary>
            /// Gets the current element.
            /// </summary>
            public KeyValuePair<TKey, TValue> Current
            {
                get
                {
                    _mapEnumerator.ThrowIfDisposed();
                    if (!_hasCurrent)
                    {
                        ThrowHelper.ThrowInvalidOperationException();
                    }

                    return _current;
                }
            }

            /// <summary>
            /// Gets the current element.
            /// </summary>
            object IEnumerator.Current
            {
                get { return this.Current; }
            }

            /// <summary>
            /// Advances the enumerator to the next element of the collection.
            /// </summary>
            /// <returns>
            /// true if the enumerator was successfully advanced to the next element; false if the enumerator has passed the end of the collection.
            /// </returns>
            /// <exception cref="InvalidOperationException">The collection was modified after the enumerator was created. </exception>
            public bool MoveNext()
            {
                this.ThrowIfChanged();

                if (_enumeratingAdditional)
                {
                    if (_additionalEnumerator.MoveNext())
                    {
                        _current = _additionalEnumerator.Current;
                        return true;
                    }

                    _additionalEnumerator.Dispose();
                    _additionalEnumerator = default;
                    _enumeratingAdditional = false;
                }

                while (_mapEnumerator.MoveNext())
                {
                    HashBucket bucket = _mapEnumerator.CurrentValue;
                    if (!bucket.IsEmpty)
                    {
                        _current = bucket.FirstValue;
                        if (!bucket.AdditionalElements.IsEmpty)
                        {
                            _additionalEnumerator = new ImmutableList<KeyValuePair<TKey, TValue>>.Enumerator(bucket.AdditionalElements);
                            _enumeratingAdditional = true;
                        }

                        _hasCurrent = true;
                        return true;
                    }
                }

                _current = default;
                _hasCurrent = false;
                return false;
            }

            /// <summary>
            /// Sets the enumerator to its initial position, which is before the first element in the collection.
            /// </summary>
            /// <exception cref="InvalidOperationException">The collection was modified after the enumerator was created. </exception>
            public void Reset()
            {
                _enumeratingBuilderVersion = _builder != null ? _builder.Version : -1;
                _mapEnumerator.Reset();

                if (_enumeratingAdditional)
                {
                    _additionalEnumerator.Dispose();
                    _additionalEnumerator = default;
                    _enumeratingAdditional = false;
                }

                _current = default;
                _hasCurrent = false;
            }

            /// <summary>
            /// Performs application-defined tasks associated with freeing, releasing, or resetting unmanaged resources.
            /// </summary>
            public void Dispose()
            {
                _mapEnumerator.Dispose();
                if (_enumeratingAdditional)
                {
                    _additionalEnumerator.Dispose();
                    _additionalEnumerator = default;
                    _enumeratingAdditional = false;
                }

                _current = default;
                _hasCurrent = false;
            }

            /// <summary>
            /// Throws an exception if the underlying builder's contents have been changed since enumeration started.
            /// </summary>
            /// <exception cref="System.InvalidOperationException">Thrown if the collection has changed.</exception>
            private void ThrowIfChanged()
            {
                if (_builder != null && _builder.Version != _enumeratingBuilderVersion)
                {
                    throw new InvalidOperationException(SR.CollectionModifiedDuringEnumeration);
                }
            }
        }
    }
}
