ARG ASPNET_IMAGE=mcr.microsoft.com/dotnet/aspnet:10.0
ARG SDK_IMAGE=mcr.microsoft.com/dotnet/sdk:10.0
FROM ${ASPNET_IMAGE} AS base
WORKDIR /app
EXPOSE 5005

FROM ${SDK_IMAGE} AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src

COPY src/Database/Ruoyu.Study.Student.Database.csproj src/Database/
COPY src/Domain/Ruoyu.Study.Student.Domain.csproj src/Domain/
COPY src/Service/Ruoyu.Study.Student.Service.csproj src/Service/
COPY src/Host/Ruoyu.Study.Student.Host.csproj src/Host/
COPY src/Shared/Ruoyu.Study.Common/Ruoyu.Study.Common.csproj src/Shared/Ruoyu.Study.Common/
COPY src/Shared/Ruoyu.Study.Consul.Shared/Ruoyu.Study.Consul.Shared.csproj src/Shared/Ruoyu.Study.Consul.Shared/
COPY src/Shared/Ruoyu.Study.Ai.Shared/Ruoyu.Study.Ai.Shared.csproj src/Shared/Ruoyu.Study.Ai.Shared/
COPY src/Shared/Ruoyu.Study.LoginQuotes.Shared/Ruoyu.Study.LoginQuotes.Shared.csproj src/Shared/Ruoyu.Study.LoginQuotes.Shared/

RUN dotnet restore "src/Host/Ruoyu.Study.Student.Host.csproj"

COPY src src

RUN dotnet publish "src/Host/Ruoyu.Study.Student.Host.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false --no-restore

FROM base AS final
ARG APP_VERSION=local
ARG APP_REVISION=unknown
ARG APP_CHANNEL=local
LABEL org.opencontainers.image.version=$APP_VERSION \
      org.opencontainers.image.revision=$APP_REVISION \
      io.studia.channel=$APP_CHANNEL
WORKDIR /app
COPY --from=build /app/publish .

ENTRYPOINT ["dotnet", "Ruoyu.Study.Student.Host.dll"]
