FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
USER $APP_UID
WORKDIR /app
EXPOSE 8080
EXPOSE 8081

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY ["RestfulAPI/RestfulAPI.csproj", "RestfulAPI/"]
COPY ["Service/Service.csproj", "Service/"]
RUN dotnet restore "RestfulAPI/RestfulAPI.csproj"
COPY . .
WORKDIR "/src/RestfulAPI"
RUN dotnet build "./RestfulAPI.csproj" -c $BUILD_CONFIGURATION -o /app/build

FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN dotnet publish "./RestfulAPI.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=docker:28-cli /usr/local/bin/docker /usr/local/bin/docker
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "RestfulAPI.dll"]
