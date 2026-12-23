FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
# Project files first so `restore` stays cached until dependencies change.
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/Qbeat.Api/Qbeat.Api.csproj src/Qbeat.Api/
RUN dotnet restore src/Qbeat.Api/Qbeat.Api.csproj
COPY src/ src/
RUN dotnet publish src/Qbeat.Api/Qbeat.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
# The cache DB lives in /data so it survives container restarts.
ENV ConnectionStrings__Cache="Data Source=/data/qbeat.db"
RUN mkdir /data && chown $APP_UID /data
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "Qbeat.Api.dll"]
