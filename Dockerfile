FROM node:24-bookworm-slim AS frontend
WORKDIR /src
COPY frontend/package*.json ./
RUN npm ci
COPY frontend/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY api/ ./
COPY --from=frontend /src/dist/portal/browser/ ./wwwroot/
RUN dotnet publish Aurora.csproj -c Release -o /out

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
RUN apt-get update && apt-get install -y --no-install-recommends fonts-liberation \
    && mkdir -p /usr/local/share/aurora/fonts \
    && cp "$(dpkg-query -L fonts-liberation | grep '/LiberationSans-Regular.ttf$')" /usr/local/share/aurora/fonts/ \
    && cp "$(dpkg-query -L fonts-liberation | grep '/LiberationSans-Bold.ttf$')" /usr/local/share/aurora/fonts/ \
    && rm -rf /var/lib/apt/lists/*
COPY --from=build /out/ ./
ENV ASPNETCORE_HTTP_PORTS=8080
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "Aurora.dll"]
