using System.Text;

namespace VatisSync.Core;

/// <summary>
/// What the app did, on disk: one file per day in %APPDATA%\VatisSync\logs (<c>activity-2026-11-10.log</c>),
/// one entry per line:
/// <code>2026-11-10 14:03:22.123  INFO   KSFO_A: update approved (...)</code>
/// <para>
/// Gets everything the Log panel shows. <see cref="Trace"/> adds every vATIS message and why each station was written
/// or held, and can be switched off. Writing never throws and waits only on the file.
/// </para>
/// </summary>
public sealed class ActivityLog
{
    /// <summary>Past this size a day's file is moved aside (to <c>.old</c>, replacing an older one) and a fresh one started.</summary>
    public const long MaxBytes = 10_000_000;

    /// <summary>Files not written to for this many days are deleted.</summary>
    public const int KeepDays = 14;

    /// <summary>A single entry longer than this is cut, so one enormous message cannot fill the file.</summary>
    public const int MaxEntryChars = 20_000;

    private readonly TimeProvider _time;
    private readonly object _gate = new();
    private DateOnly _prunedOn;
    private volatile bool _traceEnabled = true;

    public ActivityLog(string? directory = null, TimeProvider? time = null)
    {
        Directory = directory ?? DefaultDirectory;
        _time = time ?? TimeProvider.System;
    }

    public string Directory { get; }

    public static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VatisSync", "logs");

    /// <summary>Whether <see cref="Trace"/> writes anything. On by default: a first run needs the detail most.</summary>
    public bool TraceEnabled
    {
        get => _traceEnabled;
        set => _traceEnabled = value;
    }

    /// <summary>The file today's entries go to.</summary>
    public string TodaysFile => FileFor(DateOnly.FromDateTime(_time.GetLocalNow().DateTime));

    /// <summary>A line of the Log panel, with how serious it is.</summary>
    public void Write(string message, LogKind kind = LogKind.Info) => Append(Label(kind), message);

    /// <summary>Detail for finding a problem. Written only while <see cref="TraceEnabled"/> is on.</summary>
    public void Trace(string message)
    {
        if (_traceEnabled) Append("TRACE", message);
    }

    /// <summary>An error with its full details (type, message, stack).</summary>
    public void Write(Exception error, string source) => Append("ERROR", $"{source}: {error}");

    private static string Label(LogKind kind) => kind switch
    {
        LogKind.Success => "OK",
        LogKind.Warning => "WARN",
        LogKind.Error => "ERROR",
        _ => "INFO",
    };

    private string FileFor(DateOnly day) => Path.Combine(Directory, $"activity-{day:yyyy-MM-dd}.log");

    private void Append(string label, string message)
    {
        try
        {
            lock (_gate)
            {
                var now = _time.GetLocalNow();
                var day = DateOnly.FromDateTime(now.DateTime);
                var path = FileFor(day);

                System.IO.Directory.CreateDirectory(Directory);
                if (_prunedOn != day) { Prune(now); _prunedOn = day; }
                if (File.Exists(path) && new FileInfo(path).Length > MaxBytes)
                    File.Move(path, path + ".old", overwrite: true);

                if (message.Length > MaxEntryChars) message = message[..MaxEntryChars] + $" ...[cut, {message.Length} characters]";
                // Continuation lines are indented so every entry starts with a timestamp, and control characters
                // become codes so outside text (a web error, a vATIS reply) cannot pass for an entry.
                var text = OneEntry(message).Replace("\n", "\n" + new string(' ', 32));
                var entry = $"{now:yyyy-MM-dd HH:mm:ss.fff}  {label,-5}  {text}{Environment.NewLine}";

                // Shared, so the file can be opened in an editor while the app is writing to it.
                using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                stream.Write(Encoding.UTF8.GetBytes(entry));
            }
        }
        catch
        {
            // Never let logging fail the app (disk full, folder locked, antivirus).
        }
    }

    /// <summary>The message with "\n" as its only line break and no other control characters.</summary>
    private static string OneEntry(string message)
    {
        var sb = new StringBuilder(message.Length);
        for (var i = 0; i < message.Length; i++)
        {
            var c = message[i];
            if (c == '\r')
            {
                sb.Append('\n');
                if (i + 1 < message.Length && message[i + 1] == '\n') i++;
            }
            else if (c is '\n' or '\v' or '\f' or (char)0x85 or (char)0x2028 or (char)0x2029) sb.Append('\n');
            else if (char.IsControl(c) && c != '\t') sb.Append("\\u").Append(((int)c).ToString("X4"));
            else sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>Deletes day files nobody has written to for <see cref="KeepDays"/> days.</summary>
    private void Prune(DateTimeOffset now)
    {
        var cutoff = now.UtcDateTime.AddDays(-KeepDays);
        foreach (var file in System.IO.Directory.EnumerateFiles(Directory, "activity-*"))
        {
            try
            {
                if (File.GetLastWriteTimeUtc(file) < cutoff) File.Delete(file);
            }
            catch
            {
                // In use, or already gone: leave it for next time.
            }
        }
    }
}
