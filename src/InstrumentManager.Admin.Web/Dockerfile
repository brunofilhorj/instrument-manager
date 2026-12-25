# Admin.Web: build com Node e estáticos no nginx, que também encaminha /api para o Quality e a Admin.Api.
FROM node:24-alpine AS build
WORKDIR /app
COPY package.json package-lock.json ./
RUN npm ci
COPY . .
# O config.json do repositório é só do `npm run dev`; na imagem ele sai do ambiente.
RUN npm run build && rm dist/config.json

FROM nginxinc/nginx-unprivileged:1.31-alpine
# Vazios de propósito: o 05-check-env.sh recusa subir sem AUTH_MODE, para o login local nunca ser padrão.
ENV AUTH_MODE="" \
    OIDC_AUTHORITY="" \
    OIDC_CLIENT_ID="" \
    OIDC_SCOPE="openid" \
    OIDC_LOGOUT_ENDPOINT="" \
    NGINX_ENTRYPOINT_LOCAL_RESOLVERS=1
COPY docker/*.template /etc/nginx/templates/
COPY --chmod=755 docker/05-check-env.sh /docker-entrypoint.d/
COPY --from=build /app/dist /usr/share/nginx/html
