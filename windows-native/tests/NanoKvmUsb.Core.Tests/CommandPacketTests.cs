using NanoKvmUsb.Core.Protocol;

namespace NanoKvmUsb.Core.Tests;

public sealed class CommandPacketTests
{
    [Fact]
    public void Encode_ProducesKnownKeyboardPacket()
    {
        var report = new byte[] { 0x02, 0, 0x04, 0, 0, 0, 0, 0 };
        var encoded = new CommandPacket(0, CommandEvent.SendKeyboardGeneralData, report).Encode();

        Assert.Equal(new byte[]
        {
            0x57, 0xAB, 0x00, 0x02, 0x08,
            0x02, 0x00, 0x04, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x12,
        }, encoded);
    }

    [Fact]
    public void TryDecode_AcceptsNoiseBeforeACompletePacket()
    {
        var source = new CommandPacket(0, CommandEvent.GetInfo, [0x31, 0x01, 0x03]).Encode();
        var buffer = new byte[] { 0x99, 0x88, 0x77 }.Concat(source).ToArray();

        var success = CommandPacket.TryDecode(buffer, out var decoded, out var consumed);

        Assert.True(success);
        Assert.NotNull(decoded);
        Assert.Equal(buffer.Length, consumed);
        Assert.Equal(CommandEvent.GetInfo, decoded.Command);
        Assert.Equal(new byte[] { 0x31, 0x01, 0x03 }, decoded.Data);
    }

    [Fact]
    public void TryDecode_RejectsACorruptChecksum()
    {
        var encoded = new CommandPacket(0, CommandEvent.GetInfo, [0x31, 0x01, 0x03]).Encode();
        encoded[^1] ^= 0xFF;

        Assert.False(CommandPacket.TryDecode(encoded, out _, out var consumed));
        Assert.Equal(2, consumed);
    }

    [Fact]
    public void TryDecode_WaitsForTheCompletePayloadAndChecksum()
    {
        var encoded = new CommandPacket(0, CommandEvent.GetInfo, [0x31, 0x01, 0x03]).Encode();

        Assert.False(CommandPacket.TryDecode(encoded.AsSpan(0, encoded.Length - 1), out _, out var consumed));
        Assert.Equal(0, consumed);
    }
}
