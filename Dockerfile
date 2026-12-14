# Build stage
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src

# Copy csproj files and restore dependencies
COPY ["Finloop.Api/Finloop.Api.csproj", "Finloop.Api/"]
COPY ["Finloop.Application/Finloop.Application.csproj", "Finloop.Application/"]
COPY ["Finloop.Domain/Finloop.Domain.csproj", "Finloop.Domain/"]
COPY ["Finloop.Infrastructure/Finloop.Infrastructure.csproj", "Finloop.Infrastructure/"]
RUN dotnet restore "Finloop.Api/Finloop.Api.csproj"

# Copy remaining source code and publish
COPY . .
WORKDIR "/src/Finloop.Api"
RUN dotnet publish "Finloop.Api.csproj" -c Release -o /app/publish /p:UseAppHost=false

# Runtime stage
FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS final
WORKDIR /app

ENV ASPNETCORE_URLS=http://+:8080
ENV ASPNETCORE_ENVIRONMENT=Production
ENV DOTNET_GCHeapHardLimit=0x18000000

EXPOSE 8080

COPY --from=build /app/publish .

USER $APP_UID
ENTRYPOINT ["dotnet", "Finloop.Api.dll"]
