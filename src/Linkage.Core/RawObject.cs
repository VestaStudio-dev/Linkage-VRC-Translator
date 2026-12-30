using System.Diagnostics;
using System.Runtime.InteropServices;

namespace VrcTranslator;

/// <summary>
/// A Windows Runtime or COM object whose functions are called by position, because the official .NET classes
/// for them would double the size of the program.
/// </summary>
internal readonly unsafe struct RawObject(IntPtr pointer) : IDisposable
{
    private static readonly Guid AsyncInfo = new("00000036-0000-0000-c000-000000000046");
    private static readonly Guid Closable = new("30d5a829-7fa4-4026-83bb-d75bae4ea99e");

    // The first six functions belong to every Windows Runtime object.
    private const int AsyncStatus = 7, AsyncError = 8, AsyncResult = 8, CloseFunction = 6;
    private const int Started = 0, Completed = 1;

    public IntPtr Pointer => pointer;
    public bool IsNull => pointer == IntPtr.Zero;

    public void* this[int function] =>
        IsNull ? throw new InvalidOperationException("Windows returned nothing.") : (*(void***)pointer)[function];

    /// <summary>The part of a Windows Runtime class that belongs to the class itself, not to one object.</summary>
    public static RawObject Class(string name, in Guid part)
    {
        Marshal.ThrowExceptionForHR(WindowsCreateString(name, name.Length, out var text));
        try
        {
            Marshal.ThrowExceptionForHR(RoGetActivationFactory(text, in part, out var factory));
            return new RawObject(factory);
        }
        finally
        {
            WindowsDeleteString(text);
        }
    }

    public RawObject As(in Guid part) => TryAs(part, out var result) ? result : throw new InvalidCastException();

    /// <summary>False when this version of Windows does not know that part yet.</summary>
    public bool TryAs(in Guid part, out RawObject result)
    {
        var error = Marshal.QueryInterface(pointer, in part, out var other);
        result = new RawObject(other);
        return error >= 0;
    }

    public RawObject Get(int function)
    {
        IntPtr result = default;
        Check(((delegate* unmanaged<IntPtr, void*, int>)this[function])(pointer, &result));
        return new RawObject(result);
    }

    public RawObject Get(int function, RawObject argument)
    {
        IntPtr result = default;
        Check(((delegate* unmanaged<IntPtr, IntPtr, void*, int>)this[function])(pointer, argument.Pointer, &result));
        return new RawObject(result);
    }

    public RawObject Get(int function, int argument)
    {
        IntPtr result = default;
        Check(((delegate* unmanaged<IntPtr, int, void*, int>)this[function])(pointer, argument, &result));
        return new RawObject(result);
    }

    public T GetValue<T>(int function) where T : unmanaged
    {
        T result = default;
        Check(((delegate* unmanaged<IntPtr, void*, int>)this[function])(pointer, &result));
        return result;
    }

    public string GetText(int function)
    {
        // A handle to a string, not an object, so it is deleted instead of released.
        var text = Get(function).Pointer;
        var result = new string(WindowsGetStringRawBuffer(text, out var length), 0, (int)length);
        WindowsDeleteString(text);
        return result;
    }

    /// <summary>Goes through a list of the Windows Runtime.</summary>
    public IEnumerable<RawObject> Items()
    {
        const int itemAt = 6, size = 7;
        for (int i = 0, count = GetValue<int>(size); i < count; i++) yield return Get(itemAt, i);
    }

    /// <summary>Waits for something that Windows does in the background and returns its result.</summary>
    public RawObject Await(TimeSpan limit, CancellationToken cancel = default)
    {
        using var info = As(AsyncInfo);
        var started = Stopwatch.GetTimestamp();
        int status;
        while ((status = info.GetValue<int>(AsyncStatus)) == Started)
        {
            cancel.ThrowIfCancellationRequested();
            if (Stopwatch.GetElapsedTime(started) > limit) throw new TimeoutException();
            Thread.Sleep(2);
        }
        if (status != Completed) Check(info.GetValue<int>(AsyncError));
        return Get(AsyncResult);
    }

    /// <summary>Ends what the object does right away, instead of some time after the last reference is gone.</summary>
    public void Close()
    {
        if (IsNull || !TryAs(Closable, out var closable)) return;
        using (closable) ((delegate* unmanaged<IntPtr, int>)closable[CloseFunction])(closable.Pointer);
    }

    public void Dispose()
    {
        if (!IsNull) Marshal.Release(pointer);
    }

    public static void Check(int error) => Marshal.ThrowExceptionForHR(error);

    [DllImport("combase.dll", CharSet = CharSet.Unicode)] private static extern int WindowsCreateString(string text, int length, out IntPtr result);
    [DllImport("combase.dll")] private static extern int WindowsDeleteString(IntPtr text);
    [DllImport("combase.dll")] private static extern char* WindowsGetStringRawBuffer(IntPtr text, out uint length);
    [DllImport("combase.dll")] private static extern int RoGetActivationFactory(IntPtr name, in Guid id, out IntPtr factory);
}
