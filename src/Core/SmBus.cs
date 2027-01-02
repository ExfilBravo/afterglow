using System.Runtime.InteropServices;

namespace Afterglow.Core;

/// <summary>
/// The Intel memory bus, through the PawnIO driver. Needs administrator rights.
/// The driver keeps a processor core busy while a command crosses the bus (about 0.6 ms each), so send as few as possible.
/// Its sleeping modes (ioctl_set_sleep_mode) are no way out: measured, they slow the lights from 40 updates a second to 12 or fewer.
/// </summary>
public sealed class SmBus : IDisposable
{
    const string Dll = @"C:\Program Files\PawnIO\PawnIOLib.dll";
    [DllImport(Dll)] static extern int pawnio_open(out nint handle);
    [DllImport(Dll)] static extern int pawnio_load(nint handle, byte[] blob, nint size);
    [DllImport(Dll)] static extern int pawnio_execute(nint handle, [MarshalAs(UnmanagedType.LPStr)] string name, ulong[] input, nint inSize, ulong[] output, nint outSize, out nint returned);
    [DllImport(Dll)] static extern int pawnio_close(nint handle);

    readonly nint _h;
    // The name every hardware tool uses to take turns on this bus.
    readonly Mutex _turn = new(false, @"Global\Access_SMBUS.HTP.Method");
    int _depth;

    public static bool DriverInstalled => File.Exists(Dll);

    public SmBus()
    {
        int r = pawnio_open(out _h);
        if (r == unchecked((int)0x80070005)) throw new UnauthorizedAccessException("PawnIO needs administrator rights.");
        if (r != 0) throw new IOException($"PawnIO didn't open (0x{r:X8}).");
        var blob = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "PawnIO", "SmbusI801.bin"));
        r = pawnio_load(_h, blob, blob.Length);
        if (r != 0) { pawnio_close(_h); throw new IOException($"The memory bus module didn't load (0x{r:X8})."); }
    }

    /// <summary>Holds the bus, so a group of commands isn't mixed with another program's.</summary>
    public T Locked<T>(Func<T> f)
    {
        if (_depth == 0)
        {
            try { if (!_turn.WaitOne(1000)) throw new TimeoutException("The memory bus is busy."); }
            catch (AbandonedMutexException) { } // its last owner quit; it's ours now
        }
        _depth++;
        try { return f(); }
        finally { if (--_depth == 0) _turn.ReleaseMutex(); }
    }

    int Transfer(byte address, bool read, byte command, int kind, int data)
    {
        CheckAddress(address);
        return Locked(() =>
        {
            var o = new ulong[1];
            int r = pawnio_execute(_h, "ioctl_smbus_xfer", [address, read ? 1u : 0u, command, (ulong)kind, (ulong)data], 5, o, 1, out _);
            return r != 0 ? -1 : read ? (int)(o[0] & 0xFFFF) : 0;
        });
    }

    /// <returns>The value, or -1 if nothing answered.</returns>
    public int ReadByte(byte address) => Transfer(address, true, 0, 1, 0) is var r and >= 0 ? r & 0xFF : -1;
    public int ReadByte(byte address, byte command) => Transfer(address, true, command, 2, 0) is var r and >= 0 ? r & 0xFF : -1;
    public bool WriteByte(byte address, byte command, byte value) => Transfer(address, false, command, 2, value) >= 0;
    public bool WriteWord(byte address, byte command, ushort value) => Transfer(address, false, command, 3, value) >= 0;

    /// <summary>Up to 7 bytes in one go.</summary>
    public bool WriteBlock(byte address, byte command, ReadOnlySpan<byte> data)
    {
        CheckAddress(address);
        ulong packed = (ulong)data.Length;
        for (int i = 0; i < data.Length; i++) packed |= (ulong)data[i] << (8 * (i + 1));
        return Locked(() => pawnio_execute(_h, "ioctl_smbus_xfer", [address, 0, command, 5, packed, 0, 0, 0, 0], 9, new ulong[5], 5, out _) == 0);
    }

    static void CheckAddress(byte a)
    {
        if (a is < 0x39 or > 0x3D and < 0x70 or > 0x77) throw new ArgumentOutOfRangeException(nameof(a), "Not a lighting address.");
    }

    public void Dispose() { pawnio_close(_h); _turn.Dispose(); }
}
