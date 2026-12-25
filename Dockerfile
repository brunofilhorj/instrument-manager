# Imagem de um host da Fase 0. O projeto vem do build arg PROJECT (ver docker-compose.yml).
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY . .
# O restore vem antes do ARG para que os quatro hosts reaproveitem a mesma camada.
RUN dotnet restore InstrumentManager.slnx
ARG PROJECT
RUN dotnet publish "src/${PROJECT}/${PROJECT}.csproj" -c Release --no-restore -o /app

# O runtime do ASP.NET também roda os workers, então uma imagem base serve para todos.
FROM mcr.microsoft.com/dotnet/aspnet:10.0
ARG PROJECT
ENV APP_DLL="${PROJECT}.dll"
WORKDIR /app
COPY --from=build /app .
ENTRYPOINT ["sh", "-c", "exec dotnet \"$APP_DLL\""]
