FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY Shared/Shared.csproj Shared/
COPY QueueWorker/QueueWorker.csproj QueueWorker/
RUN dotnet restore QueueWorker/QueueWorker.csproj
COPY Shared/ Shared/
COPY QueueWorker/ QueueWorker/
RUN dotnet publish QueueWorker/QueueWorker.csproj -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
RUN apt-get update && apt-get install -y --no-install-recommends libgssapi-krb5-2 \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
ENTRYPOINT ["dotnet", "QueueWorker.dll"]
