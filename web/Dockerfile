# syntax=docker/dockerfile:1
# Storefront image (DESIGN.md D67). Build from this folder:
#   docker build -t shopscale/web web

# ---------- build stage: Node compiles the Angular app to static files ----------
FROM node:24-alpine AS build
WORKDIR /app

# 1. Install packages first, copying only the package files, so Docker caches this layer
#    until package.json or package-lock.json changes. npm ci installs exactly the lock file.
COPY package.json package-lock.json ./
RUN npm ci

# 2. Then copy the source and build (production configuration by default).
COPY . .
RUN npx ng build

# ---------- runtime stage: nginx serves the files ----------
# The "unprivileged" variant runs as user nginx (uid 101) and listens on 8080, like the .NET images.
FROM nginxinc/nginx-unprivileged:1.30-alpine AS final
ENV NGINX_ENTRYPOINT_LOCAL_RESOLVERS=1 \
    API_UPSTREAM=http://gateway:8080 \
    STRIPE_PUBLISHABLE_KEY=""
COPY nginx/default.conf.template /etc/nginx/templates/default.conf.template
# Runs at startup, before the template is filled in: reads the Stripe publishable key (D71).
COPY --chmod=755 nginx/05-secrets-to-env.envsh /docker-entrypoint.d/
COPY --from=build /app/dist/web/browser /usr/share/nginx/html
EXPOSE 8080
