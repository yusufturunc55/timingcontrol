# syntax=docker/dockerfile:1
# YBT.Server imaji (Revizyon 59). Cok asamali: SDK ile derlenir, yalnizca ASP.NET Core calisma ortami + yayin ciktisi son imaja girer.
# Derleme baglami depo koku (.dockerignore izin listesi). Surum Timing.Desktop.csproj'tan (YBT.Server.csproj YbtServerVersion hedefi).
# Imajda parola / baglanti metni YOKTUR: veritabani parolasi calisma aninda Docker secret dosyasindan okunur.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY src/Timing.Desktop/Timing.Desktop.csproj src/Timing.Desktop/
COPY src/Timing.Desktop/Assets/ybt-simge-256.png src/Timing.Desktop/Assets/YBT.ico src/Timing.Desktop/Assets/
COPY src/YBT.Server/YBT.Server.csproj src/YBT.Server/
RUN dotnet restore src/YBT.Server/YBT.Server.csproj -r linux-x64
COPY src/Timing.Clock/ReaderStatusStandard.cs src/Timing.Clock/
COPY src/YBT.Server/ src/YBT.Server/
RUN dotnet publish src/YBT.Server/YBT.Server.csproj -c Release -r linux-x64 --self-contained false --no-restore -o /out \
 && rm -rf /out/deploy

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
ARG YBT_SURUM=bilinmiyor
LABEL org.opencontainers.image.title="YBT.Server" \
      org.opencontainers.image.version="${YBT_SURUM}" \
      org.opencontainers.image.description="YBT merkezi sunucu ve Web Admin (Revizyon 59)" \
      com.ybt.bilesen="ybt-server"
# ASPNETCORE_HTTP_PORTS bos: temel imajin 8080 varsayilani kullanilmaz (YBT.Server HTTP_PORTS'u reddeder).
# Dinleme adresi onek SIZ "Urls" degiskeniyle: paketteki appsettings.json ("Urls": 127.0.0.1) ASPNETCORE_URLS'ten SONRA yuklenip onu ezer
# (Revizyon 59 kok nedeni: container yalnizca kendi dongu adresini dinliyordu, Nginx 502 aliyordu). Onek siz ortam degiskeni appsettings'ten sonra gelir.
# Container modu YALNIZCA bu imajda (DOTNET_RUNNING_IN_CONTAINER=true) ve acikca istendiginde acilir; dis erisim Compose'da kapali.
ENV ASPNETCORE_HTTP_PORTS= \
    Urls=http://0.0.0.0:5080 \
    ASPNETCORE_ENVIRONMENT=Production \
    Ybt__Deployment__Mode=Container \
    Ybt__Logging__Directory=/var/log/ybt-server \
    DOTNET_NOLOGO=1
WORKDIR /app
COPY --from=build /out ./
RUN mkdir -p /var/log/ybt-server && chown "$APP_UID" /var/log/ybt-server
# Yetkisiz kullanici (temel imajin "app" kullanicisi, UID 1654).
USER $APP_UID
EXPOSE 5080
HEALTHCHECK --interval=15s --timeout=6s --start-period=20s --retries=3 CMD ["dotnet", "YBT.Server.dll", "--saglik-denetimi"]
ENTRYPOINT ["dotnet", "YBT.Server.dll"]
