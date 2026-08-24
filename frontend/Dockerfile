FROM node:24-alpine AS build
WORKDIR /origem

COPY frontend/package*.json ./
RUN npm ci

COPY frontend/ ./
RUN npm run build

FROM nginx:1.27-alpine AS runtime
COPY frontend/nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /origem/dist/frontend/browser /usr/share/nginx/html
EXPOSE 80
