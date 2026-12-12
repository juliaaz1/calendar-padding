using System.Globalization;
using System.Text;
using CalendarPadding.Security;
using Microsoft.Extensions.Logging;

namespace CalendarPadding.Running;

public static class FileLog
{
    public static ILoggingBuilder AddTo(ILoggingBuilder builder, string dataDir) =>
        builder.AddProvider(new FileLogProvider(Path.Combine(dataDir, Constants.LogFileName), Constants.LogMaxBytes));
}

internal sealed class FileLogProvider(string path, long maxBytes) : ILoggerProvider
{
    private readonly object _lock = new();

    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

    public void Dispose()
    {
    }

    private void Append(string line)
    {
        lock (_lock)
        {
            try
            {
                var fullPath = Path.GetFullPath(path);
                var directory = Path.GetDirectoryName(fullPath);
                if (directory is not null)
                {
                    PrivateFiles.CreateFolder(directory);
                }
                var size = File.Exists(fullPath) ? new FileInfo(fullPath).Length : 0;
                if (size > 0 && size + Encoding.UTF8.GetByteCount(line) > maxBytes)
                {
                    File.Move(fullPath, fullPath + Constants.LogRollSuffix, overwrite: true);
                }
                using var stream = new FileStream(fullPath, AppendOptions());
                stream.Write(Encoding.UTF8.GetBytes(line));
            }
            catch (Exception)
            {
            }
        }
    }

    private static FileStreamOptions AppendOptions()
    {
        var options = new FileStreamOptions { Mode = FileMode.Append, Access = FileAccess.Write, Share = FileShare.Read };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = Constants.PrivateFileMode;
        }
        return options;
    }

    private sealed class FileLogger(FileLogProvider owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            try
            {
                var time = DateTime.Now.ToString(Constants.LogTimestampFormat, CultureInfo.InvariantCulture);
                owner.Append($"{time} {logLevel.ToString().ToLowerInvariant()}: {category}: {formatter(state, exception)}{Constants.SettingsNewLine}");
            }
            catch (Exception)
            {
            }
        }
    }
}
