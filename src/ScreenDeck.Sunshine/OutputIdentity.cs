using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace ScreenDeck.Sunshine;

// Mirrors libdisplaydevice 6e9722f for Windows. Prediction only, never writes config.
public static class OutputIdentity
{
    public static Guid Predict(string path)
    {
        var fields = path.Split('#');
        if (fields.Length != 4) throw new ArgumentException("Unexpected monitor interface", nameof(path));
        string instance = $@"DISPLAY\{fields[1]}\{fields[2]}".ToUpperInvariant();
        using var key = Registry.LocalMachine.OpenSubKey(
            $@"SYSTEM\CurrentControlSet\Enum\{instance}\Device Parameters");
        return Compute(path, instance, key?.GetValue("EDID") as byte[]);
    }

    public static Guid Compute(string path, string instance, byte[]? edid)
    {
        var parts = instance.Split('&',4);
        // SetupDiGetDeviceInstanceIdW size includes a terminating wide NUL.
        byte[] data = edid is { Length: > 0 } && parts.Length == 4
            ? [..edid, ..Encoding.Unicode.GetBytes($"{parts[0]}&{parts[1]}&{parts[3]}\0")]
            : Encoding.Unicode.GetBytes(path);
        byte[] hash = SHA1.HashData([..new byte[16], ..data]);
        hash[6] = (byte)((hash[6] & 15) | 0x50);
        hash[8] = (byte)((hash[8] & 63) | 0x80);
        return new Guid(hash.AsSpan(0,16), bigEndian:true);
    }
}
