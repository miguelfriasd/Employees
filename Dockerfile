FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /build
COPY Employees.slnx ./
COPY src/Employees.Service/Employees.Service.csproj src/Employees.Service/
COPY tests/Employees.Service.Tests/Employees.Service.Tests.csproj tests/Employees.Service.Tests/
RUN dotnet restore Employees.slnx
COPY . .
RUN dotnet publish src/Employees.Service/Employees.Service.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine AS production
WORKDIR /app
# Microsoft.Data.SqlClient refuses to run in the alpine image's default invariant-globalization mode: it needs ICU.
RUN apk add --no-cache icu-libs
ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false
COPY --from=build /app/publish .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
# Where the session cookie keys live: mount a volume here (it takes this ownership on first use).
RUN mkdir /keys && chown app /keys
ENV DataProtection__KeysPath=/keys
USER app
ENTRYPOINT ["dotnet", "Employees.Service.dll"]
