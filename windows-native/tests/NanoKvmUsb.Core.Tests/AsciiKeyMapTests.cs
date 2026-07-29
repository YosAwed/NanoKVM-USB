using NanoKvmUsb.Core.Input;

namespace NanoKvmUsb.Core.Tests;

public sealed class AsciiKeyMapTests
{
    [Theory]
    [InlineData('a', 0x04, 0)]
    [InlineData('z', 0x1D, 0)]
    [InlineData('A', 0x04, WindowsScanCodeMap.LeftShift)]
    [InlineData('Z', 0x1D, WindowsScanCodeMap.LeftShift)]
    [InlineData('1', 0x1E, 0)]
    [InlineData('9', 0x26, 0)]
    [InlineData('0', 0x27, 0)]
    [InlineData('!', 0x1E, WindowsScanCodeMap.LeftShift)]
    [InlineData(')', 0x27, WindowsScanCodeMap.LeftShift)]
    [InlineData(' ', 0x2C, 0)]
    [InlineData('\n', 0x28, 0)]
    [InlineData('\t', 0x2B, 0)]
    [InlineData('-', 0x2D, 0)]
    [InlineData('_', 0x2D, WindowsScanCodeMap.LeftShift)]
    [InlineData('/', 0x38, 0)]
    [InlineData('?', 0x38, WindowsScanCodeMap.LeftShift)]
    [InlineData('"', 0x34, WindowsScanCodeMap.LeftShift)]
    [InlineData('~', 0x35, WindowsScanCodeMap.LeftShift)]
    public void TryGet_MapsPrintableAsciiToUsQwertyUsages(char character, byte usage, byte modifier)
    {
        Assert.True(AsciiKeyMap.TryGet(character, out var key));
        Assert.Equal(usage, key.Usage);
        Assert.Equal(modifier, key.ModifierMask);
    }

    [Theory]
    [InlineData('\r')]
    [InlineData('\0')]
    [InlineData('あ')]
    [InlineData('€')]
    public void TryGet_RejectsUnmappableCharacters(char character)
    {
        Assert.False(AsciiKeyMap.TryGet(character, out _));
    }

    [Fact]
    public void TryGet_CoversEveryPrintableAsciiCharacter()
    {
        for (var character = (char)0x20; character <= (char)0x7E; character++)
        {
            Assert.True(AsciiKeyMap.TryGet(character, out _));
        }
    }
}
