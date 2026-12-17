# syntax=docker/dockerfile:1
# Payment service image (DESIGN.md D10, D40). Build from the repository root:
#   docker build -f src/Services/Payment/Payment.Api/Dockerfile -t shopscale/payment .

# ---------- build stage: full .NET SDK ----------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# 1. Restore first, copying only the project files. Docker caches this layer, so package
#    downloads are skipped on later builds unless a .csproj changes.
COPY global.json Directory.Build.props ./
COPY src/ServiceDefaults/ServiceDefaults.csproj src/ServiceDefaults/
COPY src/Contracts/Contracts.csproj src/Contracts/
COPY src/Services/Payment/Payment.Api/Payment.Api.csproj src/Services/Payment/Payment.Api/
RUN dotnet restore src/Services/Payment/Payment.Api/Payment.Api.csproj

# 2. Then copy the source and publish a Release build.
COPY src/ServiceDefaults/ src/ServiceDefaults/
COPY src/Contracts/ src/Contracts/
COPY src/Services/Payment/Payment.Api/ src/Services/Payment/Payment.Api/
RUN dotnet publish src/Services/Payment/Payment.Api/Payment.Api.csproj -c Release -o /app --no-restore /p:UseAppHost=false

# ---------- runtime stage: small "chiseled" ASP.NET image ----------
# Ubuntu-based, no shell or package manager, runs as a non-root user (uid 1654) by default.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled AS final
WORKDIR /app
COPY --from=build /app .
# The base image already listens on 8080 (ASPNETCORE_HTTP_PORTS=8080).
EXPOSE 8080
ENTRYPOINT ["dotnet", "Payment.Api.dll"]
