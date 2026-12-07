using Ybt.Server;

// Revizyon 56: YBT merkezi sunucu — yalnızca temel altyapı (sağlık, veritabanı denetimi, sürüm, çalışma süresi, UTC saat, kayıtlar).
// Yapılandırma ve uç noktalar ServerHost'ta (testler aynı kurulumu WebApplicationFactory ile çalıştırır).
var app = ServerHost.Build(args);
app.Run();

/// <summary>Test altyapısı (WebApplicationFactory) için giriş noktası türü.</summary>
public partial class Program;
