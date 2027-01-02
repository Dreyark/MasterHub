namespace MasterHub.Core.Razer;

/// <summary>The 90-byte reports of a Razer mouse (as in openrazer), the bytes for a polling rate and the model names.</summary>
internal static class RazerProtocol
{
    public const ushort VendorId = 0x1532;

    /// <summary>A report with the report id in front.</summary>
    public const int ReportLength = 91;

    public const byte StatusBusy = 0x01, StatusOk = 0x02, StatusFailed = 0x03, StatusTimeout = 0x04, StatusNotSupported = 0x05;

    public static byte[] CreateReport(byte commandClass, byte commandId, params ReadOnlySpan<byte> arguments)
    {
        var report = new byte[ReportLength];
        report[2] = 0x1F;   // transaction id
        report[6] = (byte)arguments.Length;
        report[7] = commandClass;
        report[8] = commandId;
        arguments.CopyTo(report.AsSpan(9));

        byte checksum = 0;
        for (int i = 3; i <= 88; i++) checksum ^= report[i];
        report[89] = checksum;
        return report;
    }

    /// <summary>The byte of the newer command (HyperPolling, up to 8000 Hz); 0 = this rate does not exist.</summary>
    public static byte ModernRate(int hz) => hz switch
    {
        8000 => 0x01, 4000 => 0x02, 2000 => 0x04, 1000 => 0x08, 500 => 0x10, 250 => 0x20, 125 => 0x40, _ => 0
    };

    public static int FromModernRate(byte rate) => rate switch
    {
        0x01 => 8000, 0x02 => 4000, 0x04 => 2000, 0x08 => 1000, 0x10 => 500, 0x20 => 250, 0x40 => 125, _ => 0
    };

    /// <summary>The byte of the older command (up to 1000 Hz); 0 = it cannot set this rate.</summary>
    public static byte LegacyRate(int hz) => hz switch { 1000 => 0x01, 500 => 0x02, 125 => 0x08, _ => 0 };

    public static int FromLegacyRate(byte rate) => rate switch { 0x01 => 1000, 0x02 => 500, 0x08 => 125, _ => 0 };

    public static string ModelName(ushort pid) => pid switch
    {
        0x009F => "Razer Viper Mini Signature Edition (Wireless)",
        0x009E => "Razer Viper Mini Signature Edition (Wired)",
        0x00A5 => "Razer Viper V2 Pro (Wireless)",
        0x00A6 => "Razer Viper V2 Pro (Wired)",
        0x00B6 => "Razer Viper V3 Pro (Wireless)",
        0x00B7 => "Razer Viper V3 Pro (Wired)",
        0x00B5 => "Razer Viper V3 Hyperspeed",
        0x008A => "Razer Viper 8KHz",
        0x0078 => "Razer Viper",
        0x007A => "Razer Viper Ultimate (Dongle)",
        0x007B => "Razer Viper Ultimate (Wireless)",
        0x007C => "Razer Viper Ultimate (Wired)",
        0x008F => "Razer Viper Mini",
        0x00B3 => "Razer DeathAdder V3 Pro (Wireless)",
        0x00B2 => "Razer DeathAdder V3 Pro (Wired)",
        0x00B4 => "Razer DeathAdder V3 Hyperspeed",
        0x0084 => "Razer DeathAdder V2",
        0x0085 => "Razer DeathAdder V2 Pro (Wireless)",
        0x0086 => "Razer DeathAdder V2 Pro (Wired)",
        0x008C => "Razer DeathAdder V2 Mini",
        0x0091 => "Razer DeathAdder V2 X Hyperspeed",
        0x006E => "Razer DeathAdder Essential",
        0x005C => "Razer DeathAdder Elite",
        0x0043 => "Razer DeathAdder Chroma",
        0x0099 => "Razer Basilisk V3",
        0x009A => "Razer Basilisk V3 Pro (Wireless)",
        0x009B => "Razer Basilisk V3 Pro (Wired)",
        0x00A4 => "Razer Basilisk V3 35K",
        0x0088 => "Razer Basilisk Ultimate",
        0x00AB => "Razer Cobra Pro (Wireless)",
        0x00AC => "Razer Cobra Pro (Wired)",
        0x00B0 => "Razer Cobra",
        0x0090 => "Razer Orochi V2",
        0x0067 => "Razer Naga Trinity",
        0x008D => "Razer Naga Pro (Wireless)",
        0x00A1 => "Razer Naga V2 Pro",
        0x00A2 => "Razer Naga V2 Hyperspeed",
        _ => $"Razer Mouse (PID: 0x{pid:X4})"
    };
}
