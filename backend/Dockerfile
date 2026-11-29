# syntax=docker/dockerfile:1

# ---- Derleme ----
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Önce yalnız proje dosyaları: paket geri yükleme katmanı kod değişikliklerinde önbellekte kalır.
COPY global.json Directory.Build.props Isg.sln ./
COPY src/Isg.Api/Isg.Api.csproj src/Isg.Api/
COPY tests/Isg.Api.Tests/Isg.Api.Tests.csproj tests/Isg.Api.Tests/
RUN dotnet restore Isg.sln

COPY . .
RUN dotnet build Isg.sln -c Release --no-restore

# ---- Testler: docker compose --profile test run --rm api-tests ----
FROM build AS test
ENTRYPOINT ["dotnet", "test", "--solution", "Isg.sln", "-c", "Release", "--no-build"]

# ---- Yayın ----
FROM build AS publish
RUN dotnet publish src/Isg.Api/Isg.Api.csproj -c Release --no-build -o /app

# ---- Çalışma zamanı ----
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_gcServer=0
COPY --from=publish /app .
# Oturum çerezlerini imzalayan anahtarlar; compose bu klasörü kalıcı bir volume'a bağlar.
RUN mkdir -p /keys /data/files && chown $APP_UID /keys /data/files
ENV DataProtection__KeysPath=/keys \
    Files__Root=/data/files
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Isg.Api.dll"]
