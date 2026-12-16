using System.Collections;
using System.Runtime.CompilerServices;

namespace ProMapCargo.OfflineRouting;

/// <summary>
/// A read-only array of a package: a normal array (the builder, tests) or a view into the
/// package file mapped into memory (the phone, GraphBundle.Map): then the operating system keeps
/// in RAM only the parts a route touches, instead of the whole package on the .NET heap.
/// Indexing and Length work the same for both.
/// </summary>
[CollectionBuilder(typeof(BundleArray), nameof(BundleArray.Create))]
public readonly unsafe struct BundleArray<T> : IReadOnlyList<T> where T : unmanaged
{
    private readonly T[]? array;
    private readonly T* pointer;

    public BundleArray(T[] array)
    {
        this.array = array;
        pointer = null;
        Length = array.Length;
    }

    internal BundleArray(T* pointer, int length)
    {
        array = null;
        this.pointer = pointer;
        Length = length;
    }

    public int Length { get; }

    public int Count => Length;

    public T this[int index]
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            if ((uint)index >= (uint)Length) throw new IndexOutOfRangeException();
            return array is not null ? array[index] : Unsafe.ReadUnaligned<T>((byte*)pointer + (long)index * sizeof(T));
        }
    }

    public ReadOnlySpan<T> AsSpan() => array is not null ? array : new ReadOnlySpan<T>(pointer, Length);

    public T[] ToArray() => AsSpan().ToArray();

    public static implicit operator BundleArray<T>(T[] array) => new(array);

    public IEnumerator<T> GetEnumerator()
    {
        for (var i = 0; i < Length; i++) yield return this[i];
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>Lets the builder write <c>bundle.X = [.. list]</c>.</summary>
public static class BundleArray
{
    public static BundleArray<T> Create<T>(ReadOnlySpan<T> values) where T : unmanaged => new(values.ToArray());
}
