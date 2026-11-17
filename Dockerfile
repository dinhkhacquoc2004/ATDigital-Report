FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src/Projects
COPY Projects/ ./
COPY LICENSE THIRD-PARTY-NOTICES.md /src/
RUN dotnet publish SealWebServer/SealWebServer.csproj -c Release --self-contained false \
    -p:DocumentationFile= --source https://api.nuget.org/v3/index.json -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish ./
ENV ASPNETCORE_HTTP_PORTS=8080 \
    SealConfiguration__RepositoryPath=/repository
VOLUME ["/repository"]
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "SealWebServer.dll"]
