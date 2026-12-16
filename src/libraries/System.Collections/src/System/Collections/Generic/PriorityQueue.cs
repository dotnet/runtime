// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace System.Collections.Generic
{
    /// <summary>
    ///  Represents a min priority queue.
    /// </summary>
    /// <typeparam name="TElement">Specifies the type of elements in the queue.</typeparam>
    /// <typeparam name="TPriority">Specifies the type of priority associated with enqueued elements.</typeparam>
    /// <remarks>
    ///  Implements an array-backed quaternary min-heap. Each element is enqueued with an associated priority
    ///  that determines the dequeue order: elements with the lowest priority get dequeued first.
    /// </remarks>
    [DebuggerDisplay("Count = {Count}")]
    [DebuggerTypeProxy(typeof(PriorityQueueDebugView<,>))]
    public class PriorityQueue<TElement, TPriority>
    {
        /// <summary>
        /// Represents an implicit heap-ordered complete d-ary tree, stored as an array.
        /// </summary>
        private NodeStorage _nodes;

        /// <summary>
        /// Custom comparer used to order the heap.
        /// </summary>
        private readonly IComparer<TPriority>? _comparer;

        /// <summary>
        /// The number of nodes in the heap.
        /// </summary>
        private int _size;

        /// <summary>
        /// Version updated on mutation to help validate enumerators operate on a consistent state.
        /// </summary>
        private int _version;

        /// <summary>
        /// Specifies the arity of the d-ary heap, which here is quaternary.
        /// It is assumed that this value is a power of 2.
        /// </summary>
        private const int Arity = 4;

        /// <summary>
        /// The binary logarithm of <see cref="Arity" />.
        /// </summary>
        private const int Log2Arity = 2;

        private const int PriorityColumnMinCapacity = 2048;

#if DEBUG
        static PriorityQueue()
        {
            Debug.Assert(Log2Arity > 0 && Math.Pow(2, Log2Arity) == Arity);
        }
#endif

        /// <summary>
        ///  Initializes a new instance of the <see cref="PriorityQueue{TElement, TPriority}"/> class.
        /// </summary>
        public PriorityQueue()
        {
            _comparer = InitializeComparer(null);
            _nodes = new NodeStorage(0, split: false);
        }

        /// <summary>
        ///  Initializes a new instance of the <see cref="PriorityQueue{TElement, TPriority}"/> class
        ///  with the specified initial capacity.
        /// </summary>
        /// <param name="initialCapacity">Initial capacity to allocate in the underlying heap array.</param>
        /// <exception cref="ArgumentOutOfRangeException">
        ///  The specified <paramref name="initialCapacity"/> was negative.
        /// </exception>
        public PriorityQueue(int initialCapacity)
            : this(initialCapacity, comparer: null)
        {
        }

        /// <summary>
        ///  Initializes a new instance of the <see cref="PriorityQueue{TElement, TPriority}"/> class
        ///  with the specified custom priority comparer.
        /// </summary>
        /// <param name="comparer">
        ///  Custom comparer dictating the ordering of elements.
        ///  Uses <see cref="Comparer{T}.Default" /> if the argument is <see langword="null"/>.
        /// </param>
        public PriorityQueue(IComparer<TPriority>? comparer)
        {
            _comparer = InitializeComparer(comparer);
            _nodes = new NodeStorage(0, split: false);
        }

        /// <summary>
        ///  Initializes a new instance of the <see cref="PriorityQueue{TElement, TPriority}"/> class
        ///  with the specified initial capacity and custom priority comparer.
        /// </summary>
        /// <param name="initialCapacity">Initial capacity to allocate in the underlying heap array.</param>
        /// <param name="comparer">
        ///  Custom comparer dictating the ordering of elements.
        ///  Uses <see cref="Comparer{T}.Default" /> if the argument is <see langword="null"/>.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        ///  The specified <paramref name="initialCapacity"/> was negative.
        /// </exception>
        public PriorityQueue(int initialCapacity, IComparer<TPriority>? comparer)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(initialCapacity);

            _comparer = InitializeComparer(comparer);
            _nodes = new NodeStorage(initialCapacity, UsePriorityColumn(initialCapacity, _comparer));
        }

        /// <summary>
        ///  Initializes a new instance of the <see cref="PriorityQueue{TElement, TPriority}"/> class
        ///  that is populated with the specified elements and priorities.
        /// </summary>
        /// <param name="items">The pairs of elements and priorities with which to populate the queue.</param>
        /// <exception cref="ArgumentNullException">
        ///  The specified <paramref name="items"/> argument was <see langword="null"/>.
        /// </exception>
        /// <remarks>
        ///  Constructs the heap using a heapify operation,
        ///  which is generally faster than enqueuing individual elements sequentially.
        /// </remarks>
        public PriorityQueue(IEnumerable<(TElement Element, TPriority Priority)> items)
            : this(items, comparer: null)
        {
        }

        /// <summary>
        ///  Initializes a new instance of the <see cref="PriorityQueue{TElement, TPriority}"/> class
        ///  that is populated with the specified elements and priorities,
        ///  and with the specified custom priority comparer.
        /// </summary>
        /// <param name="items">The pairs of elements and priorities with which to populate the queue.</param>
        /// <param name="comparer">
        ///  Custom comparer dictating the ordering of elements.
        ///  Uses <see cref="Comparer{T}.Default" /> if the argument is <see langword="null"/>.
        /// </param>
        /// <exception cref="ArgumentNullException">
        ///  The specified <paramref name="items"/> argument was <see langword="null"/>.
        /// </exception>
        /// <remarks>
        ///  Constructs the heap using a heapify operation,
        ///  which is generally faster than enqueuing individual elements sequentially.
        /// </remarks>
        public PriorityQueue(IEnumerable<(TElement Element, TPriority Priority)> items, IComparer<TPriority>? comparer)
        {
            ArgumentNullException.ThrowIfNull(items);

            (TElement, TPriority)[] nodes = EnumerableHelpers.ToArray(items, out _size);
            _comparer = InitializeComparer(comparer);
            _nodes = new NodeStorage(nodes, _size, UsePriorityColumn(nodes.Length, _comparer));

            if (_size > 1)
            {
                Heapify();
            }
        }

        /// <summary>
        ///  Gets the number of elements contained in the <see cref="PriorityQueue{TElement, TPriority}"/>.
        /// </summary>
        public int Count => _size;

        /// <summary>
        ///  Gets the total numbers of elements the queue's backing storage can hold without resizing.
        /// </summary>
        public int Capacity => _nodes.Length;

        /// <summary>
        ///  Gets the priority comparer used by the <see cref="PriorityQueue{TElement, TPriority}"/>.
        /// </summary>
        public IComparer<TPriority> Comparer => _comparer ?? Comparer<TPriority>.Default;

        /// <summary>
        ///  Gets a collection that enumerates the elements of the queue in an unordered manner.
        /// </summary>
        /// <remarks>
        ///  The enumeration does not order items by priority, since that would require N * log(N) time and N space.
        ///  Items are instead enumerated following the internal array heap layout.
        /// </remarks>
        public UnorderedItemsCollection UnorderedItems => field ??= new UnorderedItemsCollection(this);

        /// <summary>
        ///  Adds the specified element with associated priority to the <see cref="PriorityQueue{TElement, TPriority}"/>.
        /// </summary>
        /// <param name="element">The element to add to the <see cref="PriorityQueue{TElement, TPriority}"/>.</param>
        /// <param name="priority">The priority with which to associate the new element.</param>
        public void Enqueue(TElement element, TPriority priority)
        {
            // Virtually add the node at the end of the underlying array.
            // Note that the node being enqueued does not need to be physically placed
            // there at this point, as such an assignment would be redundant.

            int currentSize = _size;
            _version++;

            if (_nodes.Length == currentSize)
            {
                Grow(currentSize + 1);
            }

            _size = currentSize + 1;

            if (_comparer == null)
            {
                MoveUpDefaultComparer((element, priority), currentSize);
            }
            else
            {
                MoveUpCustomComparer((element, priority), currentSize);
            }
        }

        /// <summary>
        ///  Returns the minimal element from the <see cref="PriorityQueue{TElement, TPriority}"/> without removing it.
        /// </summary>
        /// <exception cref="InvalidOperationException">The <see cref="PriorityQueue{TElement, TPriority}"/> is empty.</exception>
        /// <returns>The minimal element of the <see cref="PriorityQueue{TElement, TPriority}"/>.</returns>
        public TElement Peek()
        {
            if (_size == 0)
            {
                throw new InvalidOperationException(SR.InvalidOperation_EmptyQueue);
            }

            return _nodes[0].Element;
        }

        /// <summary>
        ///  Removes and returns the minimal element from the <see cref="PriorityQueue{TElement, TPriority}"/>.
        /// </summary>
        /// <exception cref="InvalidOperationException">The queue is empty.</exception>
        /// <returns>The minimal element of the <see cref="PriorityQueue{TElement, TPriority}"/>.</returns>
        public TElement Dequeue()
        {
            if (_size == 0)
            {
                throw new InvalidOperationException(SR.InvalidOperation_EmptyQueue);
            }

            TElement element = _nodes[0].Element;
            RemoveRootNode();
            return element;
        }

        /// <summary>
        ///  Removes the minimal element and then immediately adds the specified element with associated priority to the <see cref="PriorityQueue{TElement, TPriority}"/>,
        /// </summary>
        /// <param name="element">The element to add to the <see cref="PriorityQueue{TElement, TPriority}"/>.</param>
        /// <param name="priority">The priority with which to associate the new element.</param>
        /// <exception cref="InvalidOperationException">The queue is empty.</exception>
        /// <returns>The minimal element removed before performing the enqueue operation.</returns>
        /// <remarks>
        ///  Implements an extract-then-insert heap operation that is generally more efficient
        ///  than sequencing Dequeue and Enqueue operations: in the worst case scenario only one
        ///  shift-down operation is required.
        /// </remarks>
        public TElement DequeueEnqueue(TElement element, TPriority priority)
        {
            if (_size == 0)
            {
                throw new InvalidOperationException(SR.InvalidOperation_EmptyQueue);
            }

            (TElement Element, TPriority Priority) root = _nodes[0];

            if (_comparer == null)
            {
                if (Comparer<TPriority>.Default.Compare(priority, root.Priority) > 0)
                {
                    MoveDownDefaultComparer((element, priority), 0);
                }
                else
                {
                    _nodes[0] = (element, priority);
                }
            }
            else
            {
                if (_comparer.Compare(priority, root.Priority) > 0)
                {
                    MoveDownCustomComparer((element, priority), 0);
                }
                else
                {
                    _nodes[0] = (element, priority);
                }
            }

            _version++;
            return root.Element;
        }

        /// <summary>
        ///  Removes the minimal element from the <see cref="PriorityQueue{TElement, TPriority}"/>,
        ///  and copies it to the <paramref name="element"/> parameter,
        ///  and its associated priority to the <paramref name="priority"/> parameter.
        /// </summary>
        /// <param name="element">The removed element.</param>
        /// <param name="priority">The priority associated with the removed element.</param>
        /// <returns>
        ///  <see langword="true"/> if the element is successfully removed;
        ///  <see langword="false"/> if the <see cref="PriorityQueue{TElement, TPriority}"/> is empty.
        /// </returns>
        public bool TryDequeue([MaybeNullWhen(false)] out TElement element, [MaybeNullWhen(false)] out TPriority priority)
        {
            if (_size != 0)
            {
                (element, priority) = _nodes[0];
                RemoveRootNode();
                return true;
            }

            element = default;
            priority = default;
            return false;
        }

        /// <summary>
        ///  Returns a value that indicates whether there is a minimal element in the <see cref="PriorityQueue{TElement, TPriority}"/>,
        ///  and if one is present, copies it to the <paramref name="element"/> parameter,
        ///  and its associated priority to the <paramref name="priority"/> parameter.
        ///  The element is not removed from the <see cref="PriorityQueue{TElement, TPriority}"/>.
        /// </summary>
        /// <param name="element">The minimal element in the queue.</param>
        /// <param name="priority">The priority associated with the minimal element.</param>
        /// <returns>
        ///  <see langword="true"/> if there is a minimal element;
        ///  <see langword="false"/> if the <see cref="PriorityQueue{TElement, TPriority}"/> is empty.
        /// </returns>
        public bool TryPeek([MaybeNullWhen(false)] out TElement element, [MaybeNullWhen(false)] out TPriority priority)
        {
            if (_size != 0)
            {
                (element, priority) = _nodes[0];
                return true;
            }

            element = default;
            priority = default;
            return false;
        }

        /// <summary>
        ///  Adds the specified element with associated priority to the <see cref="PriorityQueue{TElement, TPriority}"/>,
        ///  and immediately removes the minimal element, returning the result.
        /// </summary>
        /// <param name="element">The element to add to the <see cref="PriorityQueue{TElement, TPriority}"/>.</param>
        /// <param name="priority">The priority with which to associate the new element.</param>
        /// <returns>The minimal element removed after the enqueue operation.</returns>
        /// <remarks>
        ///  Implements an insert-then-extract heap operation that is generally more efficient
        ///  than sequencing Enqueue and Dequeue operations: in the worst case scenario only one
        ///  shift-down operation is required.
        /// </remarks>
        public TElement EnqueueDequeue(TElement element, TPriority priority)
        {
            if (_size != 0)
            {
                (TElement Element, TPriority Priority) root = _nodes[0];

                if (_comparer == null)
                {
                    if (Comparer<TPriority>.Default.Compare(priority, root.Priority) > 0)
                    {
                        MoveDownDefaultComparer((element, priority), 0);
                        _version++;
                        return root.Element;
                    }
                }
                else
                {
                    if (_comparer.Compare(priority, root.Priority) > 0)
                    {
                        MoveDownCustomComparer((element, priority), 0);
                        _version++;
                        return root.Element;
                    }
                }
            }

            return element;
        }

        /// <summary>
        ///  Enqueues a sequence of element/priority pairs to the <see cref="PriorityQueue{TElement, TPriority}"/>.
        /// </summary>
        /// <param name="items">The pairs of elements and priorities to add to the queue.</param>
        /// <exception cref="ArgumentNullException">
        ///  The specified <paramref name="items"/> argument was <see langword="null"/>.
        /// </exception>
        public void EnqueueRange(IEnumerable<(TElement Element, TPriority Priority)> items)
        {
            ArgumentNullException.ThrowIfNull(items);

            int count = 0;
            var collection = items as ICollection<(TElement Element, TPriority Priority)>;
            if (collection is not null && (count = collection.Count) > _nodes.Length - _size)
            {
                Grow(checked(_size + count));
            }

            if (_size == 0)
            {
                // build using Heapify() if the queue is empty.

                if (collection is not null)
                {
                    _nodes.CopyFrom(collection, count);
                    _size = count;
                }
                else
                {
                    int i = 0;
                    NodeStorage nodes = _nodes;
                    foreach ((TElement element, TPriority priority) in items)
                    {
                        if (nodes.Length == i)
                        {
                            Grow(i + 1, i);
                            nodes = _nodes;
                        }

                        nodes[i++] = (element, priority);
                    }

                    _size = i;
                }

                _version++;

                if (_size > 1)
                {
                    Heapify();
                }
            }
            else
            {
                foreach ((TElement element, TPriority priority) in items)
                {
                    Enqueue(element, priority);
                }
            }
        }

        /// <summary>
        ///  Enqueues a sequence of elements pairs to the <see cref="PriorityQueue{TElement, TPriority}"/>,
        ///  all associated with the specified priority.
        /// </summary>
        /// <param name="elements">The elements to add to the queue.</param>
        /// <param name="priority">The priority to associate with the new elements.</param>
        /// <exception cref="ArgumentNullException">
        ///  The specified <paramref name="elements"/> argument was <see langword="null"/>.
        /// </exception>
        public void EnqueueRange(IEnumerable<TElement> elements, TPriority priority)
        {
            ArgumentNullException.ThrowIfNull(elements);

            int count;
            if (elements is ICollection<TElement> collection &&
                (count = collection.Count) > _nodes.Length - _size)
            {
                Grow(checked(_size + count));
            }

            if (_size == 0)
            {
                // If the queue is empty just append the elements since they all have the same priority.

                int i = 0;
                NodeStorage nodes = _nodes;
                foreach (TElement element in elements)
                {
                    if (nodes.Length == i)
                    {
                        Grow(i + 1, i);
                        nodes = _nodes;
                    }

                    nodes[i++] = (element, priority);
                }

                _size = i;
                _version++;
            }
            else
            {
                foreach (TElement element in elements)
                {
                    Enqueue(element, priority);
                }
            }
        }

        /// <summary>
        /// Removes the first occurrence that equals the specified parameter.
        /// </summary>
        /// <param name="element">The element to try to remove.</param>
        /// <param name="removedElement">The actual element that got removed from the queue.</param>
        /// <param name="priority">The priority value associated with the removed element.</param>
        /// <param name="equalityComparer">The equality comparer governing element equality.</param>
        /// <returns><see langword="true"/> if matching entry was found and removed, <see langword="false"/> otherwise.</returns>
        /// <remarks>
        /// The method performs a linear-time scan of every element in the heap, removing the first value found to match the <paramref name="element"/> parameter.
        /// In case of duplicate entries, what entry does get removed is non-deterministic and does not take priority into account.
        ///
        /// If no <paramref name="equalityComparer"/> is specified, <see cref="EqualityComparer{TElement}.Default"/> will be used instead.
        /// </remarks>
        public bool Remove(
            TElement element,
            [MaybeNullWhen(false)] out TElement removedElement,
            [MaybeNullWhen(false)] out TPriority priority,
            IEqualityComparer<TElement>? equalityComparer = null)
        {
            int index = FindIndex(element, equalityComparer);
            if (index < 0)
            {
                removedElement = default;
                priority = default;
                return false;
            }

            NodeStorage nodes = _nodes;
            (removedElement, priority) = nodes[index];
            int newSize = --_size;

            if (index < newSize)
            {
                // We're removing an element from the middle of the heap.
                // Pop the last element in the collection and sift from the removed index.
                (TElement Element, TPriority Priority) lastNode = nodes[newSize];

                if (_comparer == null)
                {
                    if (Comparer<TPriority>.Default.Compare(lastNode.Priority, priority) < 0)
                    {
                        MoveUpDefaultComparer(lastNode, index);
                    }
                    else
                    {
                        MoveDownDefaultComparer(lastNode, index);
                    }
                }
                else
                {
                    if (_comparer.Compare(lastNode.Priority, priority) < 0)
                    {
                        MoveUpCustomComparer(lastNode, index);
                    }
                    else
                    {
                        MoveDownCustomComparer(lastNode, index);
                    }
                }
            }

            nodes[newSize] = default;
            _version++;
            return true;
        }

        /// <summary>
        ///  Removes all items from the <see cref="PriorityQueue{TElement, TPriority}"/>.
        /// </summary>
        public void Clear()
        {
            if (RuntimeHelpers.IsReferenceOrContainsReferences<(TElement, TPriority)>())
            {
                // Clear the elements so that the gc can reclaim the references
                _nodes.Clear(_size);
            }
            _size = 0;
            _version++;
        }

        /// <summary>
        ///  Ensures that the <see cref="PriorityQueue{TElement, TPriority}"/> can hold up to
        ///  <paramref name="capacity"/> items without further expansion of its backing storage.
        /// </summary>
        /// <param name="capacity">The minimum capacity to be used.</param>
        /// <exception cref="ArgumentOutOfRangeException">
        ///  The specified <paramref name="capacity"/> is negative.
        /// </exception>
        /// <returns>The current capacity of the <see cref="PriorityQueue{TElement, TPriority}"/>.</returns>
        public int EnsureCapacity(int capacity)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(capacity);

            if (_nodes.Length < capacity)
            {
                Grow(capacity);
            }

            return _nodes.Length;
        }

        /// <summary>
        ///  Sets the capacity to the actual number of items in the <see cref="PriorityQueue{TElement, TPriority}"/>,
        ///  if that is less than 90 percent of current capacity.
        /// </summary>
        /// <remarks>
        ///  This method can be used to minimize a collection's memory overhead
        ///  if no new elements will be added to the collection.
        /// </remarks>
        public void TrimExcess()
        {
            int threshold = (int)(_nodes.Length * 0.9);
            if (_size < threshold)
            {
                _nodes.Resize(_size, _size, _size >= PriorityColumnMinCapacity && _nodes.Rows is null);
            }
        }

        /// <summary>
        /// Grows the priority queue to match the specified min capacity.
        /// </summary>
        private void Grow(int minCapacity) => Grow(minCapacity, _size);

        // Bulk enqueue into an empty queue keeps the number of initialized nodes in a local until heapify.
        private void Grow(int minCapacity, int initializedCount)
        {
            Debug.Assert(_nodes.Length < minCapacity);

            const int GrowFactor = 2;
            const int MinimumGrow = 4;

            int newcapacity = GrowFactor * _nodes.Length;

            // Allow the queue to grow to maximum possible capacity (~2G elements) before encountering overflow.
            // Note that this check works even when _nodes.Length overflowed thanks to the (uint) cast
            if ((uint)newcapacity > Array.MaxLength) newcapacity = Array.MaxLength;

            // Ensure minimum growth is respected.
            newcapacity = Math.Max(newcapacity, _nodes.Length + MinimumGrow);

            // If the computed capacity is still less than specified, set to the original argument.
            // Capacities exceeding Array.MaxLength will be surfaced as OutOfMemoryException by Array.Resize.
            if (newcapacity < minCapacity) newcapacity = minCapacity;

            _nodes.Resize(newcapacity, initializedCount, _nodes.Rows is null || UsePriorityColumn(newcapacity, _comparer));
        }

        /// <summary>
        /// Removes the node from the root of the heap
        /// </summary>
        private void RemoveRootNode()
        {
            int lastNodeIndex = --_size;
            _version++;

            if (lastNodeIndex > 0)
            {
                (TElement Element, TPriority Priority) lastNode = _nodes[lastNodeIndex];
                if (_comparer == null)
                {
                    MoveDownDefaultComparer(lastNode, 0);
                }
                else
                {
                    MoveDownCustomComparer(lastNode, 0);
                }
            }

            if (RuntimeHelpers.IsReferenceOrContainsReferences<(TElement, TPriority)>())
            {
                _nodes[lastNodeIndex] = default;
            }
        }

        /// <summary>
        /// Gets the index of an element's parent.
        /// </summary>
        private static int GetParentIndex(int index) => (index - 1) >> Log2Arity;

        /// <summary>
        /// Gets the index of the first child of an element.
        /// </summary>
        private static int GetFirstChildIndex(int index) => (index << Log2Arity) + 1;

        /// <summary>
        /// Converts an unordered list into a heap.
        /// </summary>
        private void Heapify()
        {
            // Leaves of the tree are in fact 1-element heaps, for which there
            // is no need to correct them. The heap property needs to be restored
            // only for higher nodes, starting from the first node that has children.
            // It is the parent of the very last element in the array.

            NodeStorage nodes = _nodes;
            int lastParentWithChildren = GetParentIndex(_size - 1);

            if (_comparer == null)
            {
                for (int index = lastParentWithChildren; index >= 0; --index)
                {
                    MoveDownDefaultComparer(nodes[index], index);
                }
            }
            else
            {
                for (int index = lastParentWithChildren; index >= 0; --index)
                {
                    MoveDownCustomComparer(nodes[index], index);
                }
            }
        }

        /// <summary>
        /// Moves a node up in the tree to restore heap order.
        /// </summary>
        private void MoveUpDefaultComparer((TElement Element, TPriority Priority) node, int nodeIndex)
        {
            // Instead of swapping items all the way to the root, we will perform
            // a similar optimization as in the insertion sort.

            Debug.Assert(_comparer is null);
            Debug.Assert(0 <= nodeIndex && nodeIndex < _size);

            if (_nodes.Priorities is TPriority[] priorities)
            {
                TElement[] elements = _nodes.Elements!;
                while (nodeIndex > 0)
                {
                    int parentIndex = GetParentIndex(nodeIndex);
                    TPriority parentPriority = priorities[parentIndex];
                    if (Comparer<TPriority>.Default.Compare(node.Priority, parentPriority) >= 0)
                        break;
                    elements[nodeIndex] = elements[parentIndex];
                    priorities[nodeIndex] = parentPriority;
                    nodeIndex = parentIndex;
                }

                elements[nodeIndex] = node.Element;
                priorities[nodeIndex] = node.Priority;
                return;
            }

            (TElement Element, TPriority Priority)[] nodes = _nodes.Rows!;

            while (nodeIndex > 0)
            {
                int parentIndex = GetParentIndex(nodeIndex);
                (TElement Element, TPriority Priority) parent = nodes[parentIndex];

                if (Comparer<TPriority>.Default.Compare(node.Priority, parent.Priority) < 0)
                {
                    nodes[nodeIndex] = parent;
                    nodeIndex = parentIndex;
                }
                else
                {
                    break;
                }
            }

            nodes[nodeIndex] = node;
        }

        /// <summary>
        /// Moves a node up in the tree to restore heap order.
        /// </summary>
        private void MoveUpCustomComparer((TElement Element, TPriority Priority) node, int nodeIndex)
        {
            // Instead of swapping items all the way to the root, we will perform
            // a similar optimization as in the insertion sort.

            Debug.Assert(_comparer is not null);
            Debug.Assert(0 <= nodeIndex && nodeIndex < _size);

            IComparer<TPriority> comparer = _comparer;
            (TElement Element, TPriority Priority)[] nodes = _nodes.Rows!;

            while (nodeIndex > 0)
            {
                int parentIndex = GetParentIndex(nodeIndex);
                (TElement Element, TPriority Priority) parent = nodes[parentIndex];

                if (comparer.Compare(node.Priority, parent.Priority) < 0)
                {
                    nodes[nodeIndex] = parent;
                    nodeIndex = parentIndex;
                }
                else
                {
                    break;
                }
            }

            nodes[nodeIndex] = node;
        }

        /// <summary>
        /// Moves a node down in the tree to restore heap order.
        /// </summary>
        private void MoveDownDefaultComparer((TElement Element, TPriority Priority) node, int nodeIndex)
        {
            // The node to move down will not actually be swapped every time.
            // Rather, values on the affected path will be moved up, thus leaving a free spot
            // for this value to drop in. Similar optimization as in the insertion sort.

            Debug.Assert(_comparer is null);
            Debug.Assert(0 <= nodeIndex && nodeIndex < _size);

            if (_nodes.Priorities is TPriority[] priorities)
            {
                MoveDownPriorityColumn(node, nodeIndex, _nodes.Elements!, priorities);
                return;
            }

            (TElement Element, TPriority Priority)[] nodes = _nodes.Rows!;
            int size = _size;

            int i;
            while ((i = GetFirstChildIndex(nodeIndex)) < size)
            {
                // Find the child node with the minimal priority
                (TElement Element, TPriority Priority) minChild = nodes[i];
                int minChildIndex = i;

                int childIndexUpperBound = Math.Min(i + Arity, size);
                while (++i < childIndexUpperBound)
                {
                    (TElement Element, TPriority Priority) nextChild = nodes[i];
                    if (Comparer<TPriority>.Default.Compare(nextChild.Priority, minChild.Priority) < 0)
                    {
                        minChild = nextChild;
                        minChildIndex = i;
                    }
                }

                // Heap property is satisfied; insert node in this location.
                if (Comparer<TPriority>.Default.Compare(node.Priority, minChild.Priority) <= 0)
                {
                    break;
                }

                // Move the minimal child up by one node and
                // continue recursively from its location.
                nodes[nodeIndex] = minChild;
                nodeIndex = minChildIndex;
            }

            nodes[nodeIndex] = node;
        }

        private void MoveDownPriorityColumn((TElement Element, TPriority Priority) node, int nodeIndex,
                                            TElement[] elements, TPriority[] priorities)
        {
            int size = _size;
            int first;
            while ((uint)(first = GetFirstChildIndex(nodeIndex)) < (uint)size)
            {
                int child = first;
                if (size - first >= Arity)
                {
                    ref TPriority start = ref priorities[first];
                    if (typeof(TPriority) == typeof(int))
                    {
                        Vector128<int> values = Vector128.LoadUnsafe(ref Unsafe.As<TPriority, int>(ref start));
                        Vector128<int> pairs = Vector128.Min(values, Vector128.Shuffle(values, Vector128.Create(2, 3, 0, 1)));
                        Vector128<int> minimum = Vector128.Min(pairs, Vector128.Shuffle(pairs, Vector128.Create(1, 0, 3, 2)));
                        // Use the lowest matching lane to preserve the scalar tie order.
                        child += BitOperations.TrailingZeroCount(Vector128.Equals(values, minimum).ExtractMostSignificantBits());
                    }
                    else
                    {
                        Debug.Assert(typeof(TPriority) == typeof(long));
                        Vector256<long> values = Vector256.LoadUnsafe(ref Unsafe.As<TPriority, long>(ref start));
                        Vector256<long> pairs = Vector256.Min(values, Vector256.Shuffle(values, Vector256.Create(2L, 3L, 0L, 1L)));
                        Vector256<long> minimum = Vector256.Min(pairs, Vector256.Shuffle(pairs, Vector256.Create(1L, 0L, 3L, 2L)));
                        child += BitOperations.TrailingZeroCount(Vector256.Equals(values, minimum).ExtractMostSignificantBits());
                    }
                }
                else
                {
                    for (int i = first + 1; i < size; i++)
                    {
                        if (Comparer<TPriority>.Default.Compare(priorities[i], priorities[child]) < 0)
                            child = i;
                    }
                }

                TPriority minimumPriority = priorities[child];
                if (Comparer<TPriority>.Default.Compare(node.Priority, minimumPriority) <= 0)
                    break;

                elements[nodeIndex] = elements[child];
                priorities[nodeIndex] = minimumPriority;
                nodeIndex = child;
            }

            elements[nodeIndex] = node.Element;
            priorities[nodeIndex] = node.Priority;
        }

        /// <summary>
        /// Moves a node down in the tree to restore heap order.
        /// </summary>
        private void MoveDownCustomComparer((TElement Element, TPriority Priority) node, int nodeIndex)
        {
            // The node to move down will not actually be swapped every time.
            // Rather, values on the affected path will be moved up, thus leaving a free spot
            // for this value to drop in. Similar optimization as in the insertion sort.

            Debug.Assert(_comparer is not null);
            Debug.Assert(0 <= nodeIndex && nodeIndex < _size);

            IComparer<TPriority> comparer = _comparer;
            (TElement Element, TPriority Priority)[] nodes = _nodes.Rows!;
            int size = _size;

            int i;
            while ((i = GetFirstChildIndex(nodeIndex)) < size)
            {
                // Find the child node with the minimal priority
                (TElement Element, TPriority Priority) minChild = nodes[i];
                int minChildIndex = i;

                int childIndexUpperBound = Math.Min(i + Arity, size);
                while (++i < childIndexUpperBound)
                {
                    (TElement Element, TPriority Priority) nextChild = nodes[i];
                    if (comparer.Compare(nextChild.Priority, minChild.Priority) < 0)
                    {
                        minChild = nextChild;
                        minChildIndex = i;
                    }
                }

                // Heap property is satisfied; insert node in this location.
                if (comparer.Compare(node.Priority, minChild.Priority) <= 0)
                {
                    break;
                }

                // Move the minimal child up by one node and continue recursively from its location.
                nodes[nodeIndex] = minChild;
                nodeIndex = minChildIndex;
            }

            nodes[nodeIndex] = node;
        }

        /// <summary>
        /// Scans the heap for the first index containing an element equal to the specified parameter.
        /// </summary>
        private int FindIndex(TElement element, IEqualityComparer<TElement>? equalityComparer)
        {
            equalityComparer ??= EqualityComparer<TElement>.Default;
            return _nodes.Rows is { } rows
                ? FindIndexInRows(rows.AsSpan(0, _size), element, equalityComparer)
                : FindIndexInColumn(_nodes.Elements!, _size, element, equalityComparer);
        }

        private static int FindIndexInRows(ReadOnlySpan<(TElement Element, TPriority Priority)> rows, TElement element,
                                           IEqualityComparer<TElement> equalityComparer)
        {
            // Keep the row loop independent of the column layout. The span supplies
            // a loop bound that also proves each indexed access is in range.
            if (typeof(TElement).IsValueType && equalityComparer == EqualityComparer<TElement>.Default)
            {
                for (int i = 0; i < rows.Length; i++)
                {
                    if (EqualityComparer<TElement>.Default.Equals(element, rows[i].Element))
                        return i;
                }
            }
            else
            {
                for (int i = 0; i < rows.Length; i++)
                {
                    if (equalityComparer.Equals(element, rows[i].Element))
                        return i;
                }
            }

            return -1;
        }

        private static int FindIndexInColumn(TElement[] elements, int count, TElement element,
                                             IEqualityComparer<TElement> equalityComparer)
        {
            if (typeof(TElement).IsValueType && equalityComparer == EqualityComparer<TElement>.Default)
            {
                if (typeof(TElement) == typeof(int) || typeof(TElement) == typeof(long))
                    return Array.IndexOf(elements, element, 0, count);

                ReadOnlySpan<TElement> values = elements.AsSpan(0, count);
                int index = 0;
                if (Vector.IsHardwareAccelerated && (typeof(TElement) == typeof(float) || typeof(TElement) == typeof(double)))
                {
                    bool searchNaN = typeof(TElement) == typeof(float)
                        ? float.IsNaN(Unsafe.As<TElement, float>(ref element))
                        : double.IsNaN(Unsafe.As<TElement, double>(ref element));

                    Vector<TElement> needle = new Vector<TElement>(element);
                    int width = Vector<TElement>.Count;
                    for (; index <= values.Length - width; index += width)
                    {
                        Vector<TElement> block = new Vector<TElement>(values.Slice(index));
                        // NaN matches every NaN under the default equality comparer.
                        Vector<TElement> equal = Vector.Equals(block, searchNaN ? block : needle);
                        bool hasMatch = typeof(TElement) == typeof(float)
                            ? Vector.AsVectorInt32(equal) != (searchNaN ? Vector<int>.AllBitsSet : Vector<int>.Zero)
                            : Vector.AsVectorInt64(equal) != (searchNaN ? Vector<long>.AllBitsSet : Vector<long>.Zero);
                        if (hasMatch)
                            break;
                    }
                }

                for (; index < values.Length; index++)
                {
                    if (EqualityComparer<TElement>.Default.Equals(element, values[index]))
                        return index;
                }
            }
            else
            {
                ReadOnlySpan<TElement> values = elements.AsSpan(0, count);
                for (int i = 0; i < values.Length; i++)
                {
                    if (equalityComparer.Equals(element, values[i]))
                        return i;
                }
            }

            return -1;
        }

        /// <summary>
        /// Initializes the custom comparer to be used internally by the heap.
        /// </summary>
        private static IComparer<TPriority>? InitializeComparer(IComparer<TPriority>? comparer)
        {
            if (typeof(TPriority).IsValueType)
            {
                if (comparer == Comparer<TPriority>.Default)
                {
                    // if the user manually specifies the default comparer,
                    // revert to using the optimized path.
                    return null;
                }

                return comparer;
            }
            else
            {
                // Currently the JIT doesn't optimize direct Comparer<T>.Default.Compare
                // calls for reference types, so we want to cache the comparer instance instead.
                // TODO https://github.com/dotnet/runtime/issues/10050: Update if this changes in the future.
                return comparer ?? Comparer<TPriority>.Default;
            }
        }

        private static bool UsePriorityColumn(int capacity, IComparer<TPriority>? comparer) =>
            capacity >= PriorityColumnMinCapacity && comparer is null &&
            ((typeof(TPriority) == typeof(int) && Vector128.IsHardwareAccelerated) ||
             (typeof(TPriority) == typeof(long) && Vector256.IsHardwareAccelerated)) &&
            PriorityColumnSwitch.Enabled;

        private static class PriorityColumnSwitch
        {
            internal static readonly bool Enabled =
                AppContext.TryGetSwitch("System.Collections.ExperimentalPriorityQueueColumns", out bool enabled) && enabled;
        }

        private struct NodeStorage
        {
            private (TElement Element, TPriority Priority)[]? _rows;
            public TElement[]? Elements { get; private set; }
            public TPriority[]? Priorities { get; private set; }

            public NodeStorage(int capacity, bool split)
            {
                if (split)
                {
                    Debug.Assert(capacity >= PriorityColumnMinCapacity);
                    Elements = new TElement[capacity];
                    Priorities = new TPriority[capacity];
                }
                else
                {
                    _rows = capacity == 0 ? Array.Empty<(TElement, TPriority)>() : new (TElement, TPriority)[capacity];
                }
            }

            public NodeStorage((TElement, TPriority)[] rows, int count, bool split)
                : this(split ? rows.Length : 0, split)
            {
                if (split)
                {
                    for (int i = 0; i < count; i++)
                        (Elements![i], Priorities![i]) = rows[i];
                }
                else
                {
                    _rows = rows;
                }
            }

            public readonly (TElement Element, TPriority Priority)[]? Rows => _rows;
            public readonly int Length => _rows?.Length ?? Elements!.Length;

            public (TElement Element, TPriority Priority) this[int index]
            {
                readonly get => _rows is { } rows ? rows[index] : (Elements![index], Priorities![index]);
                set
                {
                    if (_rows is { } rows)
                        rows[index] = value;
                    else
                        (Elements![index], Priorities![index]) = value;
                }
            }

            public void Resize(int capacity, int initializedCount, bool split)
            {
                if (split != (_rows is null))
                {
                    var storage = new NodeStorage(capacity, split);
                    for (int i = 0; i < initializedCount; i++)
                        storage[i] = this[i];

                    // Publish the new layout only after both allocation and copying succeed.
                    this = storage;
                    return;
                }

                if (_rows is not null)
                {
                    Array.Resize(ref _rows, capacity);
                }
                else
                {
                    // Allocate both arrays before publishing either of them.
                    TElement[]? elements = Elements;
                    TPriority[]? priorities = Priorities;
                    Array.Resize(ref elements, capacity);
                    Array.Resize(ref priorities, capacity);
                    Elements = elements;
                    Priorities = priorities;
                }
            }

            public readonly void Clear(int count)
            {
                if (_rows is { } rows)
                    Array.Clear(rows, 0, count);
                else
                    Array.Clear(Elements!, 0, count);
            }

            public readonly void CopyFrom(ICollection<(TElement, TPriority)> collection, int count)
            {
                if (_rows is { } rows)
                {
                    collection.CopyTo(rows, 0);
                }
                else
                {
                    if (collection is not (TElement, TPriority)[] items)
                    {
                        items = new (TElement, TPriority)[count];
                        collection.CopyTo(items, 0);
                    }
                    for (int i = 0; i < count; i++)
                        (Elements![i], Priorities![i]) = items[i];
                }
            }

            public readonly void CopyTo(Array array, int index, int count)
            {
                if (_rows is { } rows)
                {
                    Array.Copy(rows, 0, array, index, count);
                }
                else if (array is (TElement, TPriority)[] destination &&
                         (uint)index <= (uint)destination.Length && count <= destination.Length - index)
                {
                    for (int i = 0; i < count; i++)
                        destination[index + i] = (Elements![i], Priorities![i]);
                }
                else
                {
                    var items = new (TElement, TPriority)[count];
                    for (int i = 0; i < count; i++)
                        items[i] = (Elements![i], Priorities![i]);
                    Array.Copy(items, 0, array, index, count);
                }
            }
        }

        /// <summary>
        ///  Enumerates the contents of a <see cref="PriorityQueue{TElement, TPriority}"/>, without any ordering guarantees.
        /// </summary>
        [DebuggerDisplay("Count = {Count}")]
        [DebuggerTypeProxy(typeof(PriorityQueueDebugView<,>))]
        public sealed class UnorderedItemsCollection : IReadOnlyCollection<(TElement Element, TPriority Priority)>, ICollection
        {
            internal readonly PriorityQueue<TElement, TPriority> _queue;

            internal UnorderedItemsCollection(PriorityQueue<TElement, TPriority> queue) => _queue = queue;

            public int Count => _queue._size;
            object ICollection.SyncRoot => this;
            bool ICollection.IsSynchronized => false;

            void ICollection.CopyTo(Array array, int index)
            {
                ArgumentNullException.ThrowIfNull(array);

                if (array.Rank != 1)
                {
                    throw new ArgumentException(SR.Arg_RankMultiDimNotSupported, nameof(array));
                }

                if (array.GetLowerBound(0) != 0)
                {
                    throw new ArgumentException(SR.Arg_NonZeroLowerBound, nameof(array));
                }

                if (index < 0 || index > array.Length)
                {
                    throw new ArgumentOutOfRangeException(nameof(index), index, SR.ArgumentOutOfRange_IndexMustBeLessOrEqual);
                }

                if (array.Length - index < _queue._size)
                {
                    throw new ArgumentException(SR.Argument_InvalidOffLen);
                }

                try
                {
                    _queue._nodes.CopyTo(array, index, _queue._size);
                }
                catch (ArrayTypeMismatchException)
                {
                    throw new ArgumentException(SR.Argument_IncompatibleArrayType, nameof(array));
                }
            }

            /// <summary>
            ///  Enumerates the element and priority pairs of a <see cref="PriorityQueue{TElement, TPriority}"/>,
            ///  without any ordering guarantees.
            /// </summary>
            public struct Enumerator : IEnumerator<(TElement Element, TPriority Priority)>
            {
                private readonly PriorityQueue<TElement, TPriority> _queue;
                private readonly int _version;
                private int _index;
                private (TElement, TPriority) _current;

                internal Enumerator(PriorityQueue<TElement, TPriority> queue)
                {
                    _queue = queue;
                    _index = 0;
                    _version = queue._version;
                    _current = default;
                }

                /// <summary>
                /// Releases all resources used by the <see cref="Enumerator"/>.
                /// </summary>
                public void Dispose() { }

                /// <summary>
                /// Advances the enumerator to the next element of the <see cref="UnorderedItems"/>.
                /// </summary>
                /// <returns><see langword="true"/> if the enumerator was successfully advanced to the next element; <see langword="false"/> if the enumerator has passed the end of the collection.</returns>
                public bool MoveNext()
                {
                    PriorityQueue<TElement, TPriority> localQueue = _queue;

                    if (_version != localQueue._version)
                    {
                        ThrowHelper.ThrowVersionCheckFailed();
                    }

                    if ((uint)_index < (uint)localQueue._size)
                    {
                        _current = localQueue._nodes[_index];
                        _index++;
                        return true;
                    }

                    _current = default;
                    _index = -1;
                    return false;
                }

                /// <summary>
                /// Gets the element at the current position of the enumerator.
                /// </summary>
                public (TElement Element, TPriority Priority) Current => _current;
                object IEnumerator.Current => _current;

                void IEnumerator.Reset()
                {
                    if (_version != _queue._version)
                    {
                        ThrowHelper.ThrowVersionCheckFailed();
                    }

                    _index = 0;
                    _current = default;
                }
            }

            /// <summary>
            /// Returns an enumerator that iterates through the <see cref="UnorderedItems"/>.
            /// </summary>
            /// <returns>An <see cref="Enumerator"/> for the <see cref="UnorderedItems"/>.</returns>
            public Enumerator GetEnumerator() => new Enumerator(_queue);

            IEnumerator<(TElement Element, TPriority Priority)> IEnumerable<(TElement Element, TPriority Priority)>.GetEnumerator() =>
                _queue.Count == 0 ? EnumerableHelpers.GetEmptyEnumerator<(TElement Element, TPriority Priority)>() :
                GetEnumerator();

            IEnumerator IEnumerable.GetEnumerator() => ((IEnumerable<(TElement Element, TPriority Priority)>)this).GetEnumerator();
        }
    }
}
