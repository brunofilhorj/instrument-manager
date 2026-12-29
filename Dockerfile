# syntax=docker/dockerfile:1
# As três aplicações, uma por target: docker build --target worker|api|web .
# O BuildKit só executa os estágios do target pedido: a web não compila o .NET, e o .NET não roda o npm.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS dotnet
WORKDIR /src
COPY --exclude=src/InstrumentManager.Admin.Web . .
RUN dotnet restore InstrumentManager.slnx

FROM dotnet AS worker-build
RUN dotnet publish src/InstrumentManager.Worker/InstrumentManager.Worker.csproj -c Release --no-restore -o /app

FROM dotnet AS api-build
RUN dotnet publish src/InstrumentManager.Api/InstrumentManager.Api.csproj -c Release --no-restore -o /app

FROM node:26-alpine AS web-build
WORKDIR /app
COPY src/InstrumentManager.Admin.Web/package.json src/InstrumentManager.Admin.Web/package-lock.json ./
RUN npm ci
COPY src/InstrumentManager.Admin.Web .
# O config.json do repositório é só do `npm run dev`; na imagem ele sai do ambiente.
RUN npm run build && rm dist/config.json

# O dotnet como PID 1 não termina quando a subida falha: fica preso a 100% de CPU, e o orquestrador não o reinicia.
# O tini assume o PID 1 e repassa os sinais.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
RUN apt-get update && apt-get install -y --no-install-recommends tini && rm -rf /var/lib/apt/lists/*
WORKDIR /app

# Processamento: Landing, Normalizer, Master e Enrichment.
FROM runtime AS worker
COPY --from=worker-build /app .
ENTRYPOINT ["/usr/bin/tini", "--", "dotnet", "InstrumentManager.Worker.dll"]

# APIs: Query API, Admin.Api, Quality e a proveniência do Master.
FROM runtime AS api
COPY --from=api-build /app .
ENTRYPOINT ["/usr/bin/tini", "--", "dotnet", "InstrumentManager.Api.dll"]

# Admin.Web: estáticos no nginx, que também encaminha /api para a api.
FROM nginxinc/nginx-unprivileged:1.31-alpine AS web
# Vazios de propósito: o 05-check-env.sh recusa subir sem AUTH_MODE, para o login local nunca ser padrão.
ENV AUTH_MODE="" \
    OIDC_AUTHORITY="" \
    OIDC_CLIENT_ID="" \
    OIDC_SCOPE="openid" \
    OIDC_LOGOUT_ENDPOINT="" \
    NGINX_ENTRYPOINT_LOCAL_RESOLVERS=1
COPY src/InstrumentManager.Admin.Web/docker/*.template /etc/nginx/templates/
COPY --chmod=755 src/InstrumentManager.Admin.Web/docker/05-check-env.sh /docker-entrypoint.d/
COPY --from=web-build /app/dist /usr/share/nginx/html
