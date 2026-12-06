using Timing.App.Assistant;

namespace Timing.App;

public sealed partial class EventRuntime
{
    private YbtAssistant? _assistant;

    /// <summary>Revizyon 26: aktif yarışın YBT Asistan'ı (yerel komut motoru; yalnızca bu yarışın verisine erişir).</summary>
    public YbtAssistant Assistant => _assistant ??= new YbtAssistant(this);
}
