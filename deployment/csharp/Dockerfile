FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY app/ ./
RUN mkdir -p /app/logs/access && chown "$APP_UID" /app/logs/access && chmod 700 /app/logs/access
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "CargoHub.Api.dll"]
