FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY . .
RUN dotnet restore HomeDomotic.Server/HomeDomotic.Server.csproj
RUN dotnet publish HomeDomotic.Server/HomeDomotic.Server.csproj -c Release -o /out --no-restore
FROM mcr.microsoft.com/dotnet/aspnet:11.0
RUN apt-get update && apt-get install -y --no-install-recommends iputils-ping && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /out .
RUN mkdir /app/data && chown $APP_UID /app/data
USER $APP_UID
ENTRYPOINT ["dotnet","HomeDomotic.Server.dll"]
