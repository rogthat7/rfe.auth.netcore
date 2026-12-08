FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build-env
WORKDIR /app

COPY RFE.Auth.Core/RFE.Auth.Core.csproj ./RFE.Auth.Core/RFE.Auth.Core.csproj
COPY RFE.Auth.Infrastructure/RFE.Auth.Infrastructure.csproj ./RFE.Auth.Infrastructure/RFE.Auth.Infrastructure.csproj
COPY RFE.Auth.API/RFE.Auth.API.csproj ./RFE.Auth.API/RFE.Auth.API.csproj
RUN dotnet restore RFE.Auth.API/RFE.Auth.API.csproj

COPY . ./
RUN dotnet publish RFE.Auth.API/RFE.Auth.API.csproj -c Release -o out

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
RUN apt-get update && apt-get install -y --no-install-recommends libgssapi-krb5-2 openssl ca-certificates && rm -rf /var/lib/apt/lists/*
EXPOSE 5001
EXPOSE 8080
COPY --from=build-env /app/out .

ENTRYPOINT [ "dotnet", "RFE.Auth.API.dll" ]
