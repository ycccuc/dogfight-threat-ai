FROM mcr.microsoft.com/dotnet/aspnet:8.0-alpine
WORKDIR /app
COPY . .
USER $APP_UID
EXPOSE 7780
ENTRYPOINT ["dotnet", "RoomDirectory.dll"]
