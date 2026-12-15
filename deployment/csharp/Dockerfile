FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY app/ ./
RUN mkdir -p /app/logs/access /app/logs/peer /app/logs/performance /app/logs/performance-peer && chown "$APP_UID" /app/logs/access /app/logs/peer /app/logs/performance /app/logs/performance-peer && chmod 700 /app/logs/access /app/logs/peer /app/logs/performance /app/logs/performance-peer
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "CargoHub.Api.dll"]
