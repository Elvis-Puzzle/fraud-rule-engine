# --- build ---
FROM mcr.microsoft.com/dotnet/sdk:10.0-noble AS build
WORKDIR /src

# Trust any extra root CA dropped in certs/ (e.g. a corporate TLS-inspecting proxy) before
# restoring packages. Safe to run even when the folder is empty — see certs/README.md.
COPY certs/ /usr/local/share/ca-certificates/extra/
RUN find /usr/local/share/ca-certificates/extra -type f -name '*.pem' \
      -exec sh -c 'cp "$1" "${1%.pem}.crt"' _ {} \; ; \
    update-ca-certificates

# Shared build policy and project files first, so the restore layer below is cached until a
# dependency or the policy actually changes.
COPY nuget.config .editorconfig Directory.Build.props Directory.Packages.props ./
COPY src/FraudEngine.Domain/*.csproj src/FraudEngine.Domain/
COPY src/FraudEngine.Application/*.csproj src/FraudEngine.Application/
COPY src/FraudEngine.Infrastructure/*.csproj src/FraudEngine.Infrastructure/
COPY src/FraudEngine.Api/*.csproj src/FraudEngine.Api/
COPY src/FraudEngine.Worker/*.csproj src/FraudEngine.Worker/
RUN dotnet restore src/FraudEngine.Api && dotnet restore src/FraudEngine.Worker

COPY src/ src/
RUN dotnet publish src/FraudEngine.Api -c Release -o /out/api --no-restore \
 && dotnet publish src/FraudEngine.Worker -c Release -o /out/worker --no-restore

# --- shared runtime ---
# Debian-based ("noble"), not Alpine, on both stages — Confluent.Kafka's native librdkafka
# library has no musl/arm64 build, so it needs glibc.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble AS runtime
ENV ASPNETCORE_URLS=http://+:8080
WORKDIR /app
EXPOSE 8080
# The aspnet images ship a built-in non-root "app" user (uid $APP_UID).
USER $APP_UID

# --- docker build --target worker . ---
FROM runtime AS worker
COPY --from=build /out/worker .
ENTRYPOINT ["dotnet", "FraudEngine.Worker.dll"]

# --- docker build --target api . (also the default) ---
FROM runtime AS api
COPY --from=build /out/api .
ENTRYPOINT ["dotnet", "FraudEngine.Api.dll"]
