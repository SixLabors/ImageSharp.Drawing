// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using SixLabors.ImageSharp.Memory;

namespace SixLabors.ImageSharp.Drawing.Tests;

internal class TestMemoryAllocator : MemoryAllocator
{
    private readonly List<AllocationRequest> allocationLog = [];
    private readonly List<ReturnRequest> returnLog = [];
    private readonly object allocationLogSync = new();
    private readonly object returnLogSync = new();
    private long liveBytes;
    private long peakLiveBytes;

    public TestMemoryAllocator(byte dirtyValue = 42) => this.DirtyValue = dirtyValue;

    /// <summary>
    /// Gets the largest number of bytes of the buffers that were allocated and not yet returned at the same time.
    /// </summary>
    public long PeakLiveBytes => Interlocked.Read(ref this.peakLiveBytes);

    /// <summary>
    /// Gets the value to initialize the result buffer with, with non-clean options (<see cref="AllocationOptions.None"/>)
    /// </summary>
    public byte DirtyValue { get; }

    public int BufferCapacityInBytes { get; set; } = int.MaxValue;

    public IReadOnlyList<AllocationRequest> AllocationLog
    {
        get
        {
            // Snapshot under the writer lock: parallel workers can still append while a
            // test enumerates, and List<T> enumeration is not safe against concurrent Add.
            lock (this.allocationLogSync)
            {
                return [.. this.allocationLog];
            }
        }
    }

    public IReadOnlyList<ReturnRequest> ReturnLog
    {
        get
        {
            // Snapshot under the writer lock: the finalizer thread can still append
            // returns while a test enumerates the log.
            lock (this.returnLogSync)
            {
                return [.. this.returnLog];
            }
        }
    }

    protected internal override int GetBufferCapacityInBytes() => this.BufferCapacityInBytes;

    protected override AllocationTrackedMemoryManager<T> AllocateCore<T>(int length, AllocationOptions options = AllocationOptions.None)
    {
        T[] array = this.AllocateArray<T>(length, options);
        return new BasicArrayBuffer<T>(array, length, this);
    }

    private T[] AllocateArray<T>(int length, AllocationOptions options)
        where T : struct
    {
        T[] array = new T[length + 42];

        // Image processors can request buffers from parallel workers. Serialize the test log
        // mutation so its observed allocation count cannot lose or corrupt concurrent entries.
        lock (this.allocationLogSync)
        {
            this.allocationLog.Add(AllocationRequest.Create(options, length, array));
        }

        long live = Interlocked.Add(ref this.liveBytes, (long)length * Unsafe.SizeOf<T>());
        long peak = Interlocked.Read(ref this.peakLiveBytes);
        while (live > peak)
        {
            long seen = Interlocked.CompareExchange(ref this.peakLiveBytes, live, peak);
            if (seen == peak)
            {
                break;
            }

            peak = seen;
        }

        if (options == AllocationOptions.None)
        {
            Span<byte> data = MemoryMarshal.Cast<T, byte>(array.AsSpan());
            data.Fill(this.DirtyValue);
        }

        return array;
    }

    private void Return<T>(BasicArrayBuffer<T> buffer)
        where T : struct
    {
        // Returns can arrive from worker or finalizer threads, so they require the same
        // serialized logging contract as allocations.
        lock (this.returnLogSync)
        {
            this.returnLog.Add(new ReturnRequest(buffer.Array.GetHashCode()));
        }

        _ = Interlocked.Add(ref this.liveBytes, -(long)buffer.Length * Unsafe.SizeOf<T>());
    }

    public struct AllocationRequest
    {
        private AllocationRequest(Type elementType, AllocationOptions allocationOptions, int length, int lengthInBytes, int hashCodeOfBuffer)
        {
            this.ElementType = elementType;
            this.AllocationOptions = allocationOptions;
            this.Length = length;
            this.LengthInBytes = lengthInBytes;
            this.HashCodeOfBuffer = hashCodeOfBuffer;

            if (elementType == typeof(Vector4))
            {
            }
        }

        public static AllocationRequest Create<T>(AllocationOptions allocationOptions, int length, T[] buffer)
        {
            Type type = typeof(T);

            // The managed size: marshalling has no size for a generic element type, such as the scene items of a canvas.
            int elementSize = Unsafe.SizeOf<T>();
            return new AllocationRequest(type, allocationOptions, length, length * elementSize, buffer.GetHashCode());
        }

        public Type ElementType { get; }

        public AllocationOptions AllocationOptions { get; }

        public int Length { get; }

        public int LengthInBytes { get; }

        public int HashCodeOfBuffer { get; }
    }

    public struct ReturnRequest
    {
        public ReturnRequest(int hashCodeOfBuffer) => this.HashCodeOfBuffer = hashCodeOfBuffer;

        public int HashCodeOfBuffer { get; }
    }

    /// <summary>
    /// Wraps an array as an <see cref="IManagedByteBuffer"/> instance.
    /// </summary>
    private class BasicArrayBuffer<T> : AllocationTrackedMemoryManager<T>
        where T : struct
    {
        private readonly TestMemoryAllocator allocator;
        private GCHandle pinHandle;

        public BasicArrayBuffer(T[] array, int length, TestMemoryAllocator allocator)
        {
            this.allocator = allocator;
            this.Array = array;
            this.Length = length;
        }

        public BasicArrayBuffer(T[] array, TestMemoryAllocator allocator)
            : this(array, array.Length, allocator)
        {
        }

        /// <summary>
        /// Gets the array.
        /// </summary>
        public T[] Array { get; }

        /// <summary>
        /// Gets the length.
        /// </summary>
        public int Length { get; }

        /// <inheritdoc />
        public override Span<T> GetSpan() => this.Array.AsSpan(0, this.Length);

        public override unsafe MemoryHandle Pin(int elementIndex = 0)
        {
            if (!this.pinHandle.IsAllocated)
            {
                this.pinHandle = GCHandle.Alloc(this.Array, GCHandleType.Pinned);
            }

            void* ptr = (void*)this.pinHandle.AddrOfPinnedObject();
            return new MemoryHandle(ptr, this.pinHandle);
        }

        public override void Unpin() => throw new NotImplementedException();

        /// <inheritdoc />
        protected override void DisposeCore(bool disposing)
        {
            if (disposing)
            {
                this.allocator.Return(this);
            }
        }
    }
}
