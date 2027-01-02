using System.Text;

namespace Afterglow.Core;

/// <summary>ENE lighting chips on memory sticks, used by G.Skill and others.</summary>
public static class EneRam
{
    public static readonly byte[] Addresses = [0x70, 0x71, 0x72, 0x73, 0x74, 0x75, 0x76, 0x77, 0x39, 0x3A, 0x3B, 0x3C, 0x3D];

    /// <summary>Read-only check: these chips answer 0..15 at commands A0..AF.</summary>
    public static bool IsEne(SmBus bus, byte address) =>
        bus.ReadByte(address) >= 0 && Enumerable.Range(0, 16).All(i => bus.ReadByte(address, (byte)(0xA0 + i)) == i);

    /// <summary>Call only on a chip that passed <see cref="IsEne"/>: selecting a register is a write.</summary>
    public static int Read(SmBus bus, byte address, ushort register) => bus.Locked(() =>
        bus.WriteWord(address, 0x00, Swap(register)) ? bus.ReadByte(address, 0x81) : -1);

    public static bool Write(SmBus bus, byte address, ushort register, byte value) => bus.Locked(() =>
        bus.WriteWord(address, 0x00, Swap(register)) && bus.WriteByte(address, 0x01, value));

    public sealed record Stick(byte Address, int Leds);

    /// <summary>Finds the sticks and hands their colours over to us.</summary>
    public static List<Stick> Find(SmBus bus)
    {
        GiveAddresses(bus);
        var found = new List<Stick>();
        foreach (byte a in Addresses)
        {
            // Only the chip version whose registers are known. Anything else is left alone.
            if (!IsEne(bus, a) || Name(bus, a) != "AUDA0-E6K5-0101") continue;
            int leds = Read(bus, a, 0x1C02);
            if (leds is < 1 or > 10) continue;
            if (Write(bus, a, 0x8020, 1) && Write(bus, a, 0x80A0, 1)) found.Add(new(a, leds));
        }
        return found;
    }

    /// <summary>After power-on every stick shares address 77. This gives each slot's stick its own; it lasts until power-off.</summary>
    static void GiveAddresses(SmBus bus)
    {
        for (byte slot = 0; slot < 8 && IsEne(bus, 0x77); slot++)
        {
            byte free = Addresses.FirstOrDefault(a => a != 0x77 && bus.ReadByte(a) < 0);
            if (free == 0) return;
            Write(bus, 0x77, 0x80F8, slot);
            Write(bus, 0x77, 0x80F9, (byte)(free << 1));
            Thread.Sleep(5);
        }
    }

    const ushort Colours = 0x8100;

    /// <summary>The LEDs worth sending: those that changed by more than the eye can tell, or all if nothing was sent yet.</summary>
    public static List<int> Due(byte[]? sent, byte[] rgb) =>
        [.. Enumerable.Range(0, rgb.Length / 3).Where(i => sent == null || Enumerable.Range(i * 3, 3).Any(k => Math.Abs(rgb[k] - sent[k]) > 2))];

    /// <summary>Sends one stick its colours in as few bus commands as it can.</summary>
    public sealed class Painter(SmBus bus, Stick stick)
    {
        byte[]? _sent;
        long _allAt;

        /// <summary>The chip moves on to the next LED by itself, so LEDs in a row need their place given only once.</summary>
        public bool MovesOn { get; private set; }

        /// <summary>Finds out whether the chip moves on by itself, by writing colours that way and reading them back.</summary>
        public void Learn() => bus.Locked(() =>
        {
            int n = stick.Leds * 3;
            _sent = null;
            MovesOn = false;
            if (!Write([.. Enumerable.Range(0, stick.Leds)], new byte[n])) return false;
            byte[] trial = [.. Enumerable.Range(1, n).Select(i => (byte)i)];
            MovesOn = true;
            MovesOn = Write([.. Enumerable.Range(0, stick.Leds)], trial)
                && Enumerable.Range(0, stick.Leds).All(i => Read(bus, stick.Address, (ushort)(Colours + i * 3)) == trial[i * 3]
                    && Read(bus, stick.Address, (ushort)(Colours + i * 3 + 1)) == trial[i * 3 + 2]
                    && Read(bus, stick.Address, (ushort)(Colours + i * 3 + 2)) == trial[i * 3 + 1]);
            return MovesOn;
        });

        /// <param name="rgb">Red, green, blue for each LED.</param>
        public bool Show(byte[] rgb)
        {
            long now = Environment.TickCount64;
            // Everything is repeated once a second, in case something else touched the lights.
            if (now - _allAt >= 1000) { _sent = null; _allAt = now; }
            var due = Due(_sent, rgb);
            if (!bus.Locked(() => Write(due, rgb))) { _sent = null; return false; }
            _sent ??= new byte[rgb.Length];
            foreach (int i in due) rgb.AsSpan(i * 3, 3).CopyTo(_sent.AsSpan(i * 3));
            return true;
        }

        bool Write(List<int> leds, byte[] rgb)
        {
            int next = -1;
            foreach (int i in leds)
            {
                if (!(MovesOn && i == next) && !bus.WriteWord(stick.Address, 0x00, Swap((ushort)(Colours + i * 3)))) return false;
                if (!bus.WriteBlock(stick.Address, 0x03, [rgb[i * 3], rgb[i * 3 + 2], rgb[i * 3 + 1]])) return false; // the chip wants red, blue, green
                next = i + 1;
            }
            return true;
        }
    }

    static ushort Swap(ushort r) => (ushort)(r << 8 | r >> 8);

    public static string Name(SmBus bus, byte address) =>
        Encoding.ASCII.GetString([.. Enumerable.Range(0, 16).Select(i => (byte)Math.Max(0, Read(bus, address, (ushort)(0x1000 + i))))]).TrimEnd('\0');
}
