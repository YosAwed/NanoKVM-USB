namespace NanoKvmUsb.Core.Protocol;

public enum CommandEvent : byte
{
    GetInfo = 0x01,
    SendKeyboardGeneralData = 0x02,
    SendKeyboardMediaData = 0x03,
    SendMouseAbsoluteData = 0x04,
    SendMouseRelativeData = 0x05,
    SendCustomHidData = 0x06,
    ReadCustomHidData = 0x87,
    GetParameterConfiguration = 0x08,
    SetParameterConfiguration = 0x09,
    GetUsbString = 0x0A,
    SetUsbString = 0x0B,
    SetDefaultConfiguration = 0x0C,
    Reset = 0x0F,
}
