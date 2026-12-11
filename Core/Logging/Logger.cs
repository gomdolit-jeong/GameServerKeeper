using System.Text;

namespace GameServerKeeper.Core.Logging;

public enum LogLevel { Debug, Info, Warn, Error }

/// <param name="ScopeId">서버 프로필 Id (전역 로그는 null)</param>
/// <param name="ScopeName">서버 표시 이름 (전역 로그는 null)</param>
public sealed record LogEntry(DateTime Time, LogLevel Level, string? ScopeId, string? ScopeName, string Source, string Message);

/// <summary>모든 서비스가 사용하는 로그 인터페이스. 서버별 로거는 자동으로 서버 이름이 붙는다.</summary>
public interface IAppLog
{
    void Write(LogLevel level, string source, string message, Exception? ex = null);
}

/// <summary>아무것도 기록하지 않는 로거 (설정 화면에서 임시 어댑터를 만들 때 등)</summary>
public sealed class NullLog : IAppLog
{
    public static readonly NullLog Instance = new();
    public void Write(LogLevel level, string source, string message, Exception? ex = null) { }
}

public static class AppLogExtensions
{
    public static void Debug(this IAppLog log, string source, string message) => log.Write(LogLevel.Debug, source, message);
    public static void Info(this IAppLog log, string source, string message) => log.Write(LogLevel.Info, source, message);
    public static void Warn(this IAppLog log, string source, string message) => log.Write(LogLevel.Warn, source, message);
    public static void Error(this IAppLog log, string source, string message, Exception? ex = null) => log.Write(LogLevel.Error, source, message, ex);
}

/// <summary>
/// UI 로그 창과 일별 로그 파일(logs/yyyy-MM-dd.log)에 동시에 기록하는 스레드 안전 로거.
/// 파일에는 [서버이름/소스] 형태로 기록되므로 서버가 여러 개여도 한 파일에서 구분할 수 있다.
/// </summary>
public sealed class Logger : IAppLog
{
    /// <summary>로그 파일 보관 기간(일). 이보다 오래된 yyyy-MM-dd.log 는 자동 삭제한다.</summary>
    public const int RetentionDays = 30;

    private readonly object _fileLock = new();
    private DateTime _lastCleanupDate = DateTime.MinValue;

    public event Action<LogEntry>? EntryWritten;

    public Logger(string logDir)
    {
        LogDirectory = logDir;
        Directory.CreateDirectory(logDir);
    }

    public string LogDirectory { get; }

    /// <summary>서버별 로거. 이름은 Func 로 받아서 서버 이름을 바꿔도 즉시 반영된다.</summary>
    public IAppLog ForScope(string scopeId, Func<string> scopeName) => new ScopedLog(this, scopeId, scopeName);

    public void Write(LogLevel level, string source, string message, Exception? ex = null) =>
        WriteCore(null, null, level, source, message, ex);

    private void WriteCore(string? scopeId, string? scopeName, LogLevel level, string source, string message, Exception? ex)
    {
        var uiMessage = ex == null ? message : $"{message} ({ex.GetType().Name}: {ex.Message})";
        var entry = new LogEntry(DateTime.Now, level, scopeId, scopeName, source, uiMessage);
        var deleted = 0;

        lock (_fileLock)
        {
            // 앱 시작 후 첫 기록, 그리고 날짜가 바뀔 때마다 오래된 로그 정리 (장기 실행 대비)
            if (entry.Time.Date != _lastCleanupDate)
            {
                _lastCleanupDate = entry.Time.Date;
                deleted = DeleteOldLogs(entry.Time.Date);
            }

            try
            {
                var tag = scopeName != null ? $"{scopeName}/{source}" : source;
                var line = $"[{entry.Time:yyyy-MM-dd HH:mm:ss.fff}] [{LevelText(level)}] [{tag}] {uiMessage}";
                if (ex != null) line += Environment.NewLine + ex;
                File.AppendAllText(Path.Combine(LogDirectory, $"{entry.Time:yyyy-MM-dd}.log"), line + Environment.NewLine, Encoding.UTF8);
            }
            catch
            {
                // 로그 파일 기록 실패가 앱을 죽여서는 안 됨
            }
        }

        try { EntryWritten?.Invoke(entry); } catch { /* UI 쪽 예외 무시 */ }

        // 잠금 밖에서 기록 (WriteCore 재진입). 같은 날짜라 다시 정리하지 않는다.
        if (deleted > 0)
            WriteCore(null, null, LogLevel.Info, "Log", $"{RetentionDays}일 지난 로그 파일 {deleted}개를 삭제했습니다.", null);
    }

    /// <summary>
    /// 파일 이름이 yyyy-MM-dd.log 형식이고 그 날짜가 보관 기간을 넘은 파일만 지운다.
    /// (수정 시각이 아니라 이름의 날짜 기준이라, 다른 파일은 건드리지 않는다)
    /// </summary>
    private int DeleteOldLogs(DateTime today)
    {
        var cutoff = today.AddDays(-RetentionDays);
        var count = 0;
        try
        {
            foreach (var path in Directory.EnumerateFiles(LogDirectory, "????-??-??.log"))
            {
                if (!DateTime.TryParseExact(Path.GetFileNameWithoutExtension(path), "yyyy-MM-dd",
                        System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date))
                    continue;
                if (date >= cutoff) continue;
                try { File.Delete(path); count++; }
                catch { /* 열려 있는 파일 등은 다음 정리 때 다시 시도 */ }
            }
        }
        catch
        {
            // 로그 정리 실패가 앱을 죽여서는 안 됨
        }
        return count;
    }

    public static string LevelText(LogLevel level) => level switch
    {
        LogLevel.Debug => "DBG",
        LogLevel.Info => "INF",
        LogLevel.Warn => "WRN",
        LogLevel.Error => "ERR",
        _ => "???"
    };

    public static string FormatForUi(LogEntry e, bool includeScope)
    {
        var tag = includeScope && e.ScopeName != null ? $"{e.ScopeName}/{e.Source}" : e.Source;
        return $"[{e.Time:HH:mm:ss}] [{LevelText(e.Level)}] [{tag}] {e.Message}";
    }

    private sealed class ScopedLog(Logger root, string scopeId, Func<string> scopeName) : IAppLog
    {
        public void Write(LogLevel level, string source, string message, Exception? ex = null) =>
            root.WriteCore(scopeId, scopeName(), level, source, message, ex);
    }
}
