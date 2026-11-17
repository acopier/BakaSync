using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;

namespace BakaSync.MacOS.Platform.Logging;

/// <summary>
/// Minimal append-only file logger. Diagnostics stay local and a fresh file is
/// started when the previous log grows beyond four megabytes.
/// </summary>
public sealed class FileLoggerProvider : ILoggerProvider
{
    private const long MaximumBytes = 4 * 1024 * 1024;

    private readonly string _path;
    private readonly LogLevel _minimum;
    private readonly Lock _gate = new();

    public FileLoggerProvider(string path, LogLevel minimum = LogLevel.Information)
    {
        _path = path;
        _minimum = minimum;

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        TrimIfNeeded();
    }

    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

    public void Dispose()
    {
    }

    internal bool IsEnabled(LogLevel level)
        => level != LogLevel.None && level >= _minimum;

    internal void Write(LogLevel level, string category, string message, Exception? exception)
    {
        var builder = new StringBuilder(256);
        builder.Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture));
        builder.Append(' ');
        builder.Append(level.ToString().ToUpperInvariant());
        builder.Append(' ');
        builder.Append(category);
        builder.Append(": ");
        builder.Append(message);

        if (exception is not null)
        {
            builder.AppendLine();
            builder.Append(exception);
        }

        var line = builder.ToString();

        lock (_gate)
        {
            try
            {
                File.AppendAllText(_path, line + Environment.NewLine);
            }
            catch (IOException)
            {
                // Logging must never take the app down.
            }
            catch (UnauthorizedAccessException)
            {
                // Logging must never take the app down.
            }
        }
    }

    private void TrimIfNeeded()
    {
        try
        {
            var info = new FileInfo(_path);
            if (info is { Exists: true, Length: > MaximumBytes })
            {
                info.Delete();
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed class FileLogger : ILogger
    {
        private readonly FileLoggerProvider _provider;
        private readonly string _category;

        public FileLogger(FileLoggerProvider provider, string category)
        {
            _provider = provider;
            _category = category;
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => _provider.IsEnabled(logLevel);

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            _provider.Write(logLevel, _category, formatter(state, exception), exception);
        }
    }
}
