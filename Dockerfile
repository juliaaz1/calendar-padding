FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:aff8e56307cc2389d1b07d60a2d9512402361d445be6e24630e1edf89ae50bcd AS build
WORKDIR /src
COPY src/CalendarPadding/CalendarPadding.csproj src/CalendarPadding/
RUN dotnet restore src/CalendarPadding/CalendarPadding.csproj
COPY src/ src/
RUN dotnet publish src/CalendarPadding/CalendarPadding.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/runtime:11.0@sha256:2aab48e9619381d996363a9cdfc23d7f3b3c33a4d86f79e8c5c5b9be716ed7ab
RUN mkdir /data && chown $APP_UID /data
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
ENV PAD_DATA_DIR=/data \
    PAD_SETTINGS=/data/settings.yaml
VOLUME /data
ENTRYPOINT ["dotnet", "calendar-padding.dll"]
CMD ["run"]
