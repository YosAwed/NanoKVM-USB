namespace NanoKvmUsb.Core.Protocol;

public sealed record CommandPacket(byte Address, CommandEvent Command, byte[] Data)
{
    public const byte Header1 = 0x57;
    public const byte Header2 = 0xAB;
    public const int OverheadLength = 6;

    public byte[] Encode()
    {
        if (Data.Length > byte.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(Data), "A NanoKVM packet payload cannot exceed 255 bytes.");
        }

        var packet = new byte[Data.Length + OverheadLength];
        packet[0] = Header1;
        packet[1] = Header2;
        packet[2] = Address;
        packet[3] = (byte)Command;
        packet[4] = checked((byte)Data.Length);
        Data.CopyTo(packet, 5);
        packet[^1] = CalculateChecksum(packet.AsSpan(0, packet.Length - 1));
        return packet;
    }

    public static bool TryDecode(ReadOnlySpan<byte> buffer, out CommandPacket? packet, out int consumed)
    {
        packet = null;
        consumed = 0;

        var header = FindHeader(buffer);
        if (header < 0)
        {
            consumed = Math.Max(0, buffer.Length - 1);
            return false;
        }

        if (buffer.Length - header < OverheadLength)
        {
            consumed = header;
            return false;
        }

        var payloadLength = buffer[header + 4];
        var packetLength = payloadLength + OverheadLength;
        if (buffer.Length - header < packetLength)
        {
            consumed = header;
            return false;
        }

        var candidate = buffer.Slice(header, packetLength);
        var expectedChecksum = CalculateChecksum(candidate[..^1]);
        if (candidate[^1] != expectedChecksum)
        {
            consumed = header + 2;
            return false;
        }

        packet = new CommandPacket(
            candidate[2],
            (CommandEvent)candidate[3],
            candidate.Slice(5, payloadLength).ToArray());
        consumed = header + packetLength;
        return true;
    }

    public static byte CalculateChecksum(ReadOnlySpan<byte> bytes)
    {
        var sum = 0;
        foreach (var value in bytes)
        {
            sum += value;
        }

        return unchecked((byte)sum);
    }

    private static int FindHeader(ReadOnlySpan<byte> buffer)
    {
        for (var i = 0; i < buffer.Length - 1; i++)
        {
            if (buffer[i] == Header1 && buffer[i + 1] == Header2)
            {
                return i;
            }
        }

        return -1;
    }
}
