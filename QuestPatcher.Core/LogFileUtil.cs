using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace QuestPatcher.Core;

/// <summary>
/// Utilities for naming, finding and cleaning up QuestPatcher's log files.
/// </summary>
public static class LogFileUtil
{
    private const int MinKeptLogs = 10;

    private static readonly TimeSpan MaxLogAge = TimeSpan.FromDays(30);

    /// <summary>
    /// Gets the path for a new log file, named after the current time.
    /// </summary>
    public static string GetNewLogPath(string logsFolder)
    {
        // Other cultures can have a different calendar
        var time = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        return Path.Combine(logsFolder, $"log-{time}.log");
    }

    /// <summary>
    /// Finds the existing log files, newest first.
    /// </summary>
    public static IEnumerable<FileInfo> Find(string logsFolder)
    {
        var folder = new DirectoryInfo(logsFolder);
        return folder.EnumerateFiles("log-*.log")
            .Concat(folder.EnumerateFiles("log.log")) // Used for every launch by QuestPatcher 2.13.0 and older
            .OrderByDescending(file => file.LastWriteTimeUtc);
    }

    /// <summary>
    /// Deletes logs older than 30 days, but always keeps the latest 10.
    /// </summary>
    public static void DeleteOld(string logsFolder)
    {
        var oldest = DateTime.UtcNow - MaxLogAge;
        foreach (var file in Find(logsFolder).Skip(MinKeptLogs).Where(file => file.LastWriteTimeUtc < oldest).ToList())
        {
            try
            {
                file.Delete();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Tried again on the next launch
            }
        }
    }
}
