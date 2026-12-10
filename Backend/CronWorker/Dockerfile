FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY ["CronWorker/CronWorker.csproj", "CronWorker/"]
COPY ["Service/Service.csproj", "Service/"]
RUN dotnet restore "CronWorker/CronWorker.csproj"
COPY CronWorker/ CronWorker/
COPY Service/ Service/
RUN dotnet publish "CronWorker/CronWorker.csproj" -c Release --no-restore -o /app/publish /p:UseAppHost=false

# aspnet, not runtime: Service references the ASP.NET Core shared framework (GameplayHostSetup).
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
USER $APP_UID
COPY --from=docker:28-cli /usr/local/bin/docker /usr/local/bin/docker
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "CronWorker.dll"]
