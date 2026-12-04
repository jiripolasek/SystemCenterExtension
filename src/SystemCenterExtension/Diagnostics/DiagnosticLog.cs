// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.ComponentModel;
using System.Globalization;
using System.IO.Compression;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class DiagnosticLog : IDisposable
{
    private const string LogFileName = "log-.txt";
    private const string LogFilePattern = "log-*.txt";
    private readonly LoggingLevelSwitch _level = new(LogEventLevel.Information);
    private readonly Logger? _fileLogger;

    internal static DiagnosticLog Current { get; } = new(GetLogDirectory());

    internal string? DirectoryPath { get; }

    internal ILogger Logger => this._fileLogger ?? Serilog.Core.Logger.None;

    internal bool DetailedLogging => this._level.MinimumLevel == LogEventLevel.Debug;

    internal DiagnosticLog(string? directoryPath)
    {
        this.DirectoryPath = directoryPath;
        if (directoryPath is null)
        {
            return;
        }

        try
        {
            this._fileLogger = new LoggerConfiguration()
                .MinimumLevel.ControlledBy(this._level)
                .WriteTo.File(Path.Combine(directoryPath, LogFileName), rollingInterval: RollingInterval.Day,
                    fileSizeLimitBytes: 1024 * 1024, rollOnFileSizeLimit: true, retainedFileCountLimit: 7, shared: true,
                    formatProvider: CultureInfo.InvariantCulture)
                .CreateLogger();
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            System.Diagnostics.Debug.WriteLine(ex);
        }
    }

    internal void ToggleDetailedLogging()
    {
        lock (this._level)
        {
            this._level.MinimumLevel = this.DetailedLogging ? LogEventLevel.Information : LogEventLevel.Debug;
            this.Logger.Information("Detailed logging {State}", this.DetailedLogging ? "enabled" : "disabled");
        }
    }

    internal string WriteFailure(string operation, Exception error, LogEventLevel level)
    {
        var code = error is Win32Exception native ? $"Win32 {native.NativeErrorCode}" : $"HRESULT 0x{error.HResult:X8}";
        var summary = $"{operation}: {error.GetType().Name} ({code}).";
        if (this.DetailedLogging && error.StackTrace is { } stack)
        {
            this.Logger.Write(level, "{Failure}{NewLine}{StackTrace}", summary, Environment.NewLine, stack);
        }
        else
        {
            this.Logger.Write(level, "{Failure}", summary);
        }

        return summary;
    }

    internal string SaveArchive(string destinationDirectory)
    {
        if (this.DirectoryPath is null || !Path.IsPathFullyQualified(destinationDirectory))
        {
            throw new DirectoryNotFoundException("The log directory or the destination is unavailable.");
        }

        this.Logger.Information("Saving diagnostic logs");
        var logs = new DirectoryInfo(this.DirectoryPath).GetFiles(LogFilePattern,
            new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false });
        Directory.CreateDirectory(destinationDirectory);
        var timestamp = DateTime.Now.ToString("yyyyMMdd-HHmmssfff", CultureInfo.InvariantCulture);
        var name = $"SystemCenterExtension-Logs-{timestamp}-{Path.GetRandomFileName()[..8]}.zip";
        var archivePath = Path.Combine(destinationDirectory, name);
        var temporaryPath = Path.ChangeExtension(archivePath, ".tmp");
        var output = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (output)
            using (var archive = new ZipArchive(output, ZipArchiveMode.Create))
            {
                var count = 0;
                foreach (var log in logs.OrderBy(file => file.Name, StringComparer.OrdinalIgnoreCase))
                {
                    FileStream input;
                    try
                    {
                        input = log.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    }
                    catch (FileNotFoundException)
                    {
                        // A rolling log can expire between enumeration and opening.
                        continue;
                    }

                    using (input)
                    using (var entry = archive.CreateEntry(log.Name, CompressionLevel.Fastest).Open())
                    {
                        input.CopyTo(entry);
                    }

                    count++;
                }

                if (count == 0)
                {
                    throw new IOException("No diagnostic logs are available.");
                }
            }

            File.Move(temporaryPath, archivePath);
            return archivePath;
        }
        catch
        {
            try
            {
                File.Delete(temporaryPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                this.WriteFailure("Remove incomplete log archive", ex, LogEventLevel.Warning);
            }

            throw;
        }
    }

    public void Dispose() => this._fileLogger?.Dispose();

    private static string? GetLogDirectory()
    {
        var local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (string.IsNullOrEmpty(local) || !Path.IsPathFullyQualified(local))
        {
            local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify);
        }

        return Path.IsPathFullyQualified(local) ? Path.Combine(local, "JPSoftworks", "SystemCenterExtension", "Logs") : null;
    }
}
