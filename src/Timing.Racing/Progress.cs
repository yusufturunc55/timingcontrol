namespace Timing.Racing;

/// <summary>
/// Uzun işlemlerin ilerleme bildirimi (yüzde, 0–100). Yalnızca tam yüzde değiştiğinde bildirir; böylece arka plan
/// işi arayüze saniyede binlerce mesaj göndermez. <see cref="Range"/> ile bir aşama genel ilerlemenin bir dilimine
/// eşlenir (ör. dosya okuma %0–50, denetim %50–100).
/// </summary>
public sealed class PercentReporter
{
    private readonly IProgress<int>? _target;
    private readonly int _from, _to;
    private int _last = -1;

    public PercentReporter(IProgress<int>? target, int from = 0, int to = 100)
    {
        _target = target;
        _from = Math.Clamp(from, 0, 100);
        _to = Math.Clamp(to, _from, 100);
    }

    /// <summary>Bu aşamanın 0–100 arası ilerlemesini genel dilime çevirip bildirir.</summary>
    public void Report(double fraction)
    {
        if (_target is null) return;
        if (double.IsNaN(fraction)) fraction = 0;
        int p = _from + (int)Math.Floor((_to - _from) * Math.Clamp(fraction, 0, 1));
        if (p == _last) return;
        _last = p;
        _target.Report(p);
    }

    public void Report(long done, long total) => Report(total <= 0 ? 1 : (double)done / total);

    /// <summary>Hedefin [from, to] dilimine eşlenmiş yeni bir bildirici (iç içe aşamalar için).</summary>
    public static IProgress<int>? Range(IProgress<int>? target, int from, int to) =>
        target is null ? null : new Mapped(target, from, to);

    private sealed class Mapped(IProgress<int> target, int from, int to) : IProgress<int>
    {
        public void Report(int value) => target.Report(from + (to - from) * Math.Clamp(value, 0, 100) / 100);
    }
}

/// <summary>Okunan bayt sayısını sayan salt-okunur akış (sıkıştırılmış Excel sayfasının okunma yüzdesi için).</summary>
public sealed class CountingStream(Stream inner) : Stream
{
    private long _read;

    public long BytesRead => Interlocked.Read(ref _read);

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => BytesRead; set => throw new NotSupportedException(); }

    public override int Read(byte[] buffer, int offset, int count)
    {
        int n = inner.Read(buffer, offset, count);
        Interlocked.Add(ref _read, n);
        return n;
    }

    public override int Read(Span<byte> buffer)
    {
        int n = inner.Read(buffer);
        Interlocked.Add(ref _read, n);
        return n;
    }

    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing) inner.Dispose();
        base.Dispose(disposing);
    }
}
