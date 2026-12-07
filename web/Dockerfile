# Build on the Pi (arm64 native).
FROM node:22-bookworm AS build
WORKDIR /src
ARG HOMEDOMOTIC_BUILD=unknown
ENV HOMEDOMOTIC_BUILD=$HOMEDOMOTIC_BUILD
COPY package.json package-lock.json* ./
RUN npm ci
COPY . .
RUN npm run build

FROM nginx:1.27-alpine
COPY nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /src/dist /usr/share/nginx/html
EXPOSE 8080
