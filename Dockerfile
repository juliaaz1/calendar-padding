FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/CalendarPadding/CalendarPadding.csproj src/CalendarPadding/
RUN dotnet restore src/CalendarPadding/CalendarPadding.csproj
COPY src/ src/
RUN dotnet publish src/CalendarPadding/CalendarPadding.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0
RUN mkdir /data && chown $APP_UID /data
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
ENV PAD_DATA_DIR=/data \
    PAD_SETTINGS=/data/settings.yaml
VOLUME /data
ENTRYPOINT ["dotnet", "calendar-padding.dll"]
CMD ["run"]
