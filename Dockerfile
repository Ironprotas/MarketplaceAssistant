FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/MarketplaceAssistant/ src/MarketplaceAssistant/
COPY data/ data/
COPY prompts/ prompts/
RUN dotnet restore src/MarketplaceAssistant/MarketplaceAssistant.csproj
RUN dotnet publish src/MarketplaceAssistant/MarketplaceAssistant.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
COPY data/ data/
COPY prompts/ prompts/
RUN mkdir -p /app/reports && chown -R $APP_UID /app
USER $APP_UID
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "MarketplaceAssistant.dll"]
