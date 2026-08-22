FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /origem

COPY Directory.Build.props ./
COPY src/Korp.Compartilhado/*.csproj src/Korp.Compartilhado/
COPY src/Korp.Estoque/*.csproj src/Korp.Estoque/
RUN dotnet restore src/Korp.Estoque

COPY src/ src/
RUN dotnet publish src/Korp.Estoque -c Release -o /publicado

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime

# A imagem de runtime do .NET nao traz wget nem curl; o healthcheck do
# compose precisa de um cliente HTTP dentro do container.
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /app
COPY --from=build /publicado ./
EXPOSE 8080
ENTRYPOINT ["dotnet", "Korp.Estoque.dll"]
