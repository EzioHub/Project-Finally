FROM node:22-alpine AS build
WORKDIR /web
COPY package*.json ./
RUN npm ci
COPY . .
ENV VITE_USE_MOCKS=false
RUN npm run build
RUN rm -f dist/mockServiceWorker.js
FROM caddy:2-alpine
COPY --from=build /web/dist /srv
COPY Caddyfile /etc/caddy/Caddyfile
