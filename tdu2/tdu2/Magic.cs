namespace Tdu2;

internal static class Magic
{
    /// <summary>Short tag for a file from its first bytes (ASCII magic at 0 or 8, else "bin").</summary>
    public static string Of(byte[] d)
    {
        foreach (int at in new[] { 0, 8 })
        {
            if (d.Length < at + 4) continue;
            bool ascii = true;
            for (int i = 0; i < 4; i++) { byte c = d[at + i]; if (!(c >= 'A' && c <= 'Z' || c >= 'a' && c <= 'z' || c >= '0' && c <= '9')) ascii = false; }
            if (ascii) return System.Text.Encoding.ASCII.GetString(d, at, 4);
        }
        return "bin";
    }
}
