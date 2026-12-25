using System.IO.MemoryMappedFiles;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Colony.Core.World;

/// <summary>
/// A big array of plain values (a value a column of the map: the terrain's heights and water) kept out of the managed heap:
/// in a temporary file mapped into memory once it is big enough (<see cref="MapArrays.DiskFrom"/>), else in memory the
/// collector never moves. Read and written as an array (<c>a[i]</c>, <see cref="Length"/>, spans). Mapped pages are the
/// file's, not the process's: they count against no commit limit, and the system drops them (writing them back once) when
/// memory is short and reads them again when touched, so a map 12288 or more wide needs neither the RAM nor the page file to
/// hold them. The file goes when the array does (or the process: it is deleted on close).
/// </summary>
public sealed unsafe class MapArray<T> : IDisposable, IEnumerable<T> where T : unmanaged
{
    private readonly MemoryMappedFile? _file;
    private readonly MemoryMappedViewAccessor? _view;
    private readonly T[]? _pinned; // (small arrays: pinned in memory, read through the same pointer)
    private T* _p;

    public int Length { get; }

    /// <summary>Whether the values live in a mapped file (diagnostics).</summary>
    public bool OnDisk => _file != null;

    public MapArray(int length, bool? onDisk = null)
    {
        if (length < 0) throw new ArgumentOutOfRangeException(nameof(length));
        Length = length;
        long bytes = (long)length * sizeof(T);
        // Only where the disk has room to spare: a mapped file that can't grow its pages fails on a write, not here (a
        // sparse file, as on Linux), so a nearly full disk keeps the values in memory instead.
        if ((onDisk ?? bytes >= MapArrays.DiskFrom) && MapArrays.Room(bytes))
        {
            try
            {
                string path = Path.Combine(MapArrays.Folder, $"map-{Environment.ProcessId}-{Guid.NewGuid():N}.bin");
                var fs = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 4096, FileOptions.DeleteOnClose);
                _file = MemoryMappedFile.CreateFromFile(fs, null, Math.Max(bytes, 1), MemoryMappedFileAccess.ReadWrite, HandleInheritability.None, leaveOpen: false);
                _view = _file.CreateViewAccessor(0, Math.Max(bytes, 1), MemoryMappedFileAccess.ReadWrite);
                byte* b = null;
                _view.SafeMemoryMappedViewHandle.AcquirePointer(ref b);
                _p = (T*)(b + _view.PointerOffset);
                return; // (a new file reads as zeros, as a new array does)
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _view?.Dispose();
                _file?.Dispose();
                _view = null;
                _file = null; // no room or no right to write a file: kept in memory instead
            }
        }
        _pinned = GC.AllocateArray<T>(length, pinned: true);
        _p = (T*)Unsafe.AsPointer(ref MemoryMarshal.GetArrayDataReference(_pinned));
    }

    public ref T this[int i]
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            if ((uint)i >= (uint)Length) Throw(i);
            return ref _p[i];
        }
    }

    public Span<T> AsSpan() => new(_p, Length);
    public Span<T> AsSpan(int start, int length)
    {
        if ((uint)start > (uint)Length || (uint)length > (uint)(Length - start)) Throw(start);
        return new Span<T>(_p + start, length);
    }

    public Span<T>.Enumerator GetEnumerator() => AsSpan().GetEnumerator();

    // (LINQ and the like, for tools and tests: foreach takes the span's enumerator above)
    IEnumerator<T> IEnumerable<T>.GetEnumerator()
    {
        for (int i = 0; i < Length; i++) yield return this[i];
    }

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => ((IEnumerable<T>)this).GetEnumerator();

    /// <summary>A copy as an array (tools and tests).</summary>
    public T[] ToArray() => AsSpan().ToArray();

    public void Fill(T value) => AsSpan().Fill(value);

    private void Throw(int i) => throw new IndexOutOfRangeException($"{i} of {Length}");

    public void Dispose()
    {
        if (_view != null && _p != null)
        {
            _p = null;
            _view.SafeMemoryMappedViewHandle.ReleasePointer();
            _view.Dispose();
            _file!.Dispose();
        }
        GC.SuppressFinalize(this);
    }

    ~MapArray()
    {
        // (the view and file have finalizers of their own; the pointer goes with them)
        if (_view != null && _p != null)
            try { _view.SafeMemoryMappedViewHandle.ReleasePointer(); } catch (ObjectDisposedException) { }
    }
}

/// <summary>Where and from what size <see cref="MapArray{T}"/> keeps its values in files.</summary>
public static class MapArrays
{
    /// <summary>Arrays this big or bigger go to a file (64 MB: a column map from about 8192 wide; smaller maps lose nothing
    /// by keeping theirs in memory). Tests set it to 0 to put every one in a file.</summary>
    public static long DiskFrom = 64L << 20;

    /// <summary>The folder the files go in (the system's temporary folder: they are deleted on close).</summary>
    public static string Folder = Path.GetTempPath();

    /// <summary>Free space the disk must keep beside a file (1 GB: room for the system and everything else).</summary>
    public static long Spare = 1L << 30;

    /// <summary>Whether <see cref="Folder"/>'s disk has room for a file this big and <see cref="Spare"/> beside it (true
    /// where it can't tell, as creating the file then decides).</summary>
    public static bool Room(long bytes) => Room(bytes, Spare);

    internal static bool Room(long bytes, long spare)
    {
        try { return new DriveInfo(Path.GetFullPath(Folder)).AvailableFreeSpace - spare >= bytes; }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return true; }
    }
}
