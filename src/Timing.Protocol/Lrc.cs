namespace Timing.Protocol;

/// <summary>
/// IPICO 8 bit LRC: başlık hariç karakterlerin ASCII kodlarının toplamı, mod 256.
/// Kaynak: IPICO Reader Serial Protocol v1.00 §1.1.1 ve §7.1.
/// </summary>
public static class Lrc
{
    public static byte Compute(ReadOnlySpan<char> body)
    {
        int sum = 0;
        foreach (char c in body)
        {
            sum += (byte)c;
        }
        return (byte)(sum & 0xFF);
    }
}
