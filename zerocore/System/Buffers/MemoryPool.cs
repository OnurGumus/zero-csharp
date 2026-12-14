#nullable enable annotations
namespace System.Buffers;

public interface IMemoryOwner<T> : IDisposable
{
    Memory<T> Memory { get; }
}

public abstract class MemoryPool<T> : IDisposable
{
    public static MemoryPool<T> Shared { get; } = new ArrayMemoryPool();
    public abstract int MaxBufferSize { get; }
    public abstract IMemoryOwner<T> Rent(int minBufferSize = -1);
    public void Dispose() => Dispose(true);
    protected abstract void Dispose(bool disposing);

    // Arrays live in the caller's object scope. A global return list would
    // retain references after that scope ends. PipeBuffer caches its own.
    sealed class ArrayMemoryPool : MemoryPool<T>
    {
        public override int MaxBufferSize => int.MaxValue;
        public override IMemoryOwner<T> Rent(int minBufferSize = -1)
        {
            if (minBufferSize < -1) throw new ArgumentOutOfRangeException(nameof(minBufferSize));
            return new Owner(minBufferSize == -1 ? 4096 : minBufferSize);
        }
        protected override void Dispose(bool disposing) { }
    }

    sealed class Owner(int size) : IMemoryOwner<T>
    {
        T[]? _array = new T[size];
        public Memory<T> Memory => _array ?? throw new ObjectDisposedException(nameof(Owner));
        public void Dispose() => _array = null;
    }
}
