using System.Text;

namespace Timing.Reader;

/// <summary>
/// Bayt akışını satırlara böler. Satır sonu LF'dir; önündeki CR atılır. Boş satırlar atlanır.
/// Hiçbir veri atılmaz: sınırı aşan satır, sınır uzunluğunda parçalar halinde verilir.
/// </summary>
public sealed class LineSplitter(int maxLineLength = 512)
{
    private readonly StringBuilder _buffer = new();

    public List<string> Push(ReadOnlySpan<byte> data)
    {
        var lines = new List<string>();
        foreach (byte b in data)
        {
            if (b == (byte)'\n')
            {
                Flush(lines);
                continue;
            }
            _buffer.Append((char)b);
            if (_buffer.Length >= maxLineLength)
            {
                Flush(lines);
            }
        }
        return lines;
    }

    /// <summary>Bağlantı kapanırken satır sonu gelmemiş son parçayı verir.</summary>
    public string? TakeRemainder()
    {
        var lines = new List<string>();
        Flush(lines);
        return lines.Count > 0 ? lines[0] : null;
    }

    private void Flush(List<string> lines)
    {
        if (_buffer.Length > 0 && _buffer[^1] == '\r')
        {
            _buffer.Length--;
        }
        if (_buffer.Length > 0)
        {
            lines.Add(_buffer.ToString());
        }
        _buffer.Clear();
    }
}
