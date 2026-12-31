using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace JmaXml;

internal struct ArrayBuilder<T> where T : class
{
    private object?[]? _items;
    private int _count;

    public readonly bool IsEmpty => _count == 0;

    public void Add(BufferPool pool, T item)
    {
        if (_items is null || _count == _items.Length) Grow(pool);
        Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(_items!), _count++) = item;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ImmutableArray<T> ToImmutable(BufferPool pool) => _items is null ? [] : Build(pool);

    private void Grow(BufferPool pool)
    {
        if (_items is null)
        {
            _items = pool.RentBuffer(0);
            return;
        }
        var grown = pool.RentBuffer(_count * 2);
        Array.Copy(_items, grown, _count);
        Release(pool);
        _items = grown;
    }

    private ImmutableArray<T> Build(BufferPool pool)
    {
        var result = new T[_count];
        var source = new ReadOnlySpan<object?>(_items, 0, _count);
        var destination = MemoryMarshal.CreateSpan(ref Unsafe.As<T, object?>(ref MemoryMarshal.GetArrayDataReference(result)), result.Length);
        source.CopyTo(destination);
        Release(pool);
        _items = null;
        _count = 0;
        return ImmutableCollectionsMarshal.AsImmutableArray(result);
    }

    private readonly void Release(BufferPool pool)
    {
        Array.Clear(_items!, 0, _count);
        pool.ReturnBuffer(_items!);
    }
}
