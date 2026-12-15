FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY app/ ./
RUN mkdir -p /app/logs/access /app/logs/peer /app/logs/performance && chown "$APP_UID" /app/logs/access /app/logs/peer /app/logs/performance && chmod 700 /app/logs/access /app/logs/peer /app/logs/performance
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "CargoHub.Api.dll"]
