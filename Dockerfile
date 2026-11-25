# Unified single-container free cloud deployment (Render / Koyeb / Railway / Fly.io)
FROM node:22-alpine AS web-build
WORKDIR /web
COPY vaultshare-web-main/package*.json ./
RUN npm ci
COPY vaultshare-web-main/ ./
ENV VITE_USE_MOCKS=false
RUN npm run build && rm -f dist/mockServiceWorker.js

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS api-build
WORKDIR /src
COPY vaultshare-backend/Directory.Build.props vaultshare-backend/VaultShare.slnx ./
COPY vaultshare-backend/src/ ./src/
RUN dotnet publish src/VaultShare.Api/VaultShare.Api.csproj -c Release -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=api-build /app/publish ./
COPY --from=web-build /web/dist ./wwwroot
RUN mkdir -p /app/App_Data && chown -R app:app /app/App_Data
USER app
ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_URLS=http://+:8080 \
    AllowedHosts=* \
    Bootstrap__AutoProvision=true \
    Bootstrap__DataDirectory=/app/App_Data \
    Bootstrap__TrustProxyHeaders=true \
    Database__Provider=Auto \
    Database__AutoInitialize=true \
    Storage__Provider=FileSystem \
    Storage__Endpoint=local \
    Storage__PublicEndpoint=same-origin \
    Smtp__Host=sandbox \
    Demo__PublicInbox=true \
    Identity__AllowSameOrigin=true \
    Identity__DynamicRpId=true \
    Identity__PromoteFirstVerifiedUserToAdmin=true
EXPOSE 8080
ENTRYPOINT ["dotnet", "VaultShare.Api.dll"]
