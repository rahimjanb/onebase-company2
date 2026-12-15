FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props OneBase.slnx ./
COPY src/ src/
RUN dotnet restore src/OneBase.Api/OneBase.Api.csproj
# Сервер 4 ГБ / 2 ядра: по одному проекту, без сервера компиляции, анализаторов (они проверяются при разработке) и PDB,
# обычный сборщик мусора с экономией памяти. Пик — около 3,2 ГБ, поэтому на сервере нужен swap (docs/deploy.md);
# без этих настроек компилятор OneBase.Infrastructure убивается с кодом 137.
ENV DOTNET_gcServer=0 DOTNET_GCConserveMemory=7
RUN dotnet publish src/OneBase.Api/OneBase.Api.csproj -c Release -o /app --no-restore -m:1 \
    -p:UseSharedCompilation=false -p:RunAnalyzers=false -p:DebugType=none

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "OneBase.Api.dll"]
