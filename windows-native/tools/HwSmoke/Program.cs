using System.IO.Ports;
using NanoKvmUsb.Core.Input;
using NanoKvmUsb.Core.Protocol;

var portName = args.ElementAtOrDefault(0) ?? "COM4";
var baud = int.TryParse(args.ElementAtOrDefault(1), out var b) ? b : 57600;

Console.WriteLine($"Opening {portName} @ {baud} ...");
using var port = new SerialPort(portName, baud, Parity.None, 8, StopBits.One)
{
    ReadTimeout = 800,
    WriteTimeout = 800,
    DtrEnable = false,
    RtsEnable = false,
};
port.Open();
port.DiscardInBuffer();

var getInfo = new CommandPacket(0, CommandEvent.GetInfo, []).Encode();
Console.WriteLine($"TX GET_INFO: {Convert.ToHexString(getInfo)}");
port.Write(getInfo, 0, getInfo.Length);

var buffer = new byte[256];
var length = 0;
var deadline = DateTime.UtcNow.AddMilliseconds(800);
CommandPacket? packet = null;
while (DateTime.UtcNow < deadline && length < buffer.Length)
{
    if (port.BytesToRead > 0)
    {
        length += port.Read(buffer, length, Math.Min(port.BytesToRead, buffer.Length - length));
        if (CommandPacket.TryDecode(buffer.AsSpan(0, length), out packet, out _))
        {
            break;
        }
    }
    else
    {
        Thread.Sleep(20);
    }
}

if (length == 0)
{
    Console.WriteLine("RX: (no data)");
    Console.WriteLine("RESULT: GET_INFO failed");
}
else
{
    Console.WriteLine($"RX ({length} bytes): {Convert.ToHexString(buffer.AsSpan(0, length))}");
    if (packet is null)
    {
        Console.WriteLine("RESULT: GET_INFO decode failed");
    }
    else
    {
        Console.WriteLine($"DECODED cmd=0x{(byte)packet.Command:X2} payload={Convert.ToHexString(packet.Data)}");
        try
        {
            var info = DeviceInfo.Parse(packet.Data);
            Console.WriteLine($"chip={info.ChipVersion} targetConnected={info.IsTargetConnected} caps={info.CapsLock} num={info.NumLock}");
            Console.WriteLine("RESULT: GET_INFO OK");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"RESULT: GET_INFO decoded but DeviceInfo.Parse failed: {ex.Message}");
        }
    }
}

var keyboard = new HidKeyboardReport();
var press = keyboard.Press(0x2C);
var release = keyboard.Reset();
var pressPacket = new CommandPacket(0, CommandEvent.SendKeyboardGeneralData, press).Encode();
var releasePacket = new CommandPacket(0, CommandEvent.SendKeyboardGeneralData, release).Encode();
Console.WriteLine($"TX KB Space: {Convert.ToHexString(pressPacket)}");
port.Write(pressPacket, 0, pressPacket.Length);
Thread.Sleep(50);
port.Write(releasePacket, 0, releasePacket.Length);
Console.WriteLine("RESULT: keyboard Space press/release sent");

var mouse = HidMouseReport.Relative(MouseButtons.None, 10, 10, 0);
var mousePacket = new CommandPacket(0, CommandEvent.SendMouseRelativeData, mouse).Encode();
Console.WriteLine($"TX MS REL: {Convert.ToHexString(mousePacket)}");
port.Write(mousePacket, 0, mousePacket.Length);
Console.WriteLine("RESULT: relative mouse nudge (+10,+10) sent");
