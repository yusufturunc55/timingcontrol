using Microsoft.Extensions.Logging.Abstractions;
using Ybt.Server;
using Ybt.Server.Admin;
using Ybt.Server.Database;

// Revizyon 58: güncelleme betiği paketteki sürümü sunucuyu başlatmadan okur.
if (args.Contains("--surum"))
{
    Console.WriteLine(Ybt.Server.Diagnostics.ServerVersion.Version);
    return 0;
}

// Revizyon 59: Docker sağlık denetimi (imajda curl / wget yok): /health/ready 200 ise 0, değilse 1. Sunucu başlatılmaz.
if (args.Contains(Ybt.Server.Diagnostics.HealthProbe.Argument))
{
    return await Ybt.Server.Diagnostics.HealthProbe.RunAsync(args, Console.Out);
}

// Revizyon 58: sunucu konsolu komutları (ilk yönetici / parola sıfırlama) web sunucusunu başlatmaz.
if (AdminCli.IsCommand(args))
{
    return await AdminCli.RunAsync(args,
        config => new PostgresAdminStore(DatabaseSettings.Load(config), NullLogger<PostgresAdminStore>.Instance),
        AdminCli.ReadHiddenLine, Console.Out, stdin: Console.In);
}

// Revizyon 56: YBT merkezi sunucu. Yapılandırma ve uç noktalar ServerHost'ta (testler aynı kurulumu bellek içi test sunucusuyla çalıştırır).
var app = ServerHost.Build(args);
app.Run();
return 0;

/// <summary>Test altyapısı (WebApplicationFactory) için giriş noktası türü.</summary>
public partial class Program;
