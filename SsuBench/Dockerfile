# syntax=docker/dockerfile:1.7
FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS base
USER $APP_UID
WORKDIR /app
EXPOSE 8080
EXPOSE 8081

FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY ["SsuBench/SsuBench.csproj", "SsuBench/"]
RUN --mount=type=cache,id=nuget,target=/root/.nuget/packages \
    dotnet restore "SsuBench/SsuBench.csproj" --disable-parallel --verbosity minimal
COPY . .
WORKDIR "/src/SsuBench"
RUN --mount=type=cache,id=nuget,target=/root/.nuget/packages \
    dotnet build "./SsuBench.csproj" -c $BUILD_CONFIGURATION -o /app/build --no-restore

FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN --mount=type=cache,id=nuget,target=/root/.nuget/packages \
    dotnet publish "./SsuBench.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false --no-restore

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "SsuBench.dll"]
