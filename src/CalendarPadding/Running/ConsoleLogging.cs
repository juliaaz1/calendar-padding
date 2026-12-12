using Microsoft.Extensions.Logging;

namespace CalendarPadding.Running;

public static class ConsoleLogging
{
    // Writes every log line to standard error with a short timestamp.
    public static ILoggingBuilder AddTo(ILoggingBuilder builder) =>
        builder.AddSimpleConsole(o => o.TimestampFormat = Constants.ConsoleTimestampFormat)
            .AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
}
