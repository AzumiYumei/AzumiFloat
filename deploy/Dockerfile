FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src

COPY shared/AzumiFloat.Shared/AzumiFloat.Shared.csproj shared/AzumiFloat.Shared/
COPY backend/AzumiFloat.Server/AzumiFloat.Server.csproj backend/AzumiFloat.Server/
RUN dotnet restore backend/AzumiFloat.Server/AzumiFloat.Server.csproj

COPY shared/AzumiFloat.Shared/ shared/AzumiFloat.Shared/
COPY backend/AzumiFloat.Server/ backend/AzumiFloat.Server/
RUN dotnet publish backend/AzumiFloat.Server/AzumiFloat.Server.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_URLS=http://+:5080
EXPOSE 5080
ENTRYPOINT ["dotnet", "AzumiFloat.Server.dll"]
