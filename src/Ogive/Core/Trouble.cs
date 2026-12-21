using System.Diagnostics;

namespace Ogive.Core;

/// <summary>What went wrong, in the user's language and in calm words, for a message that would
/// otherwise carry the system's own English text ("Access to the path … is denied"). The system's text is kept for
/// the details line of a notice and for the log (<see cref="Log"/>), never put in the sentence itself.</summary>
public static class Trouble
{
    /// <summary>Why a file could not be used, or a calculation could not finish (<paramref name="calculation"/>: the
    /// engine was running, so anything that is not about a file is about the values).</summary>
    public static string Reason(Exception e, bool calculation = false) => Loc.T("Common.Trouble." + Kind(e, calculation));

    /// <summary>The key's last part (tests): Denied, Gone, Busy, Damaged, TooBig, Calculation or Other.</summary>
    public static string Kind(Exception e, bool calculation = false)
    {
        if (e is AggregateException { InnerExceptions.Count: 1 } one) e = one.InnerExceptions[0];
        // GMP's save wraps "not allowed" in a plain IOException (GrtLoadFile.Save); the inner cause says why
        if (e.GetType() == typeof(IOException) && e.InnerException is UnauthorizedAccessException or System.Security.SecurityException
                or FileNotFoundException or DirectoryNotFoundException or DriveNotFoundException)
            e = e.InnerException;
        return e switch
        {
            UnauthorizedAccessException or System.Security.SecurityException => "Denied",
            FileNotFoundException or DirectoryNotFoundException or DriveNotFoundException => "Gone",
            // Past a reader's limit is too big, not damaged (what is in it was never looked at)
            Grt.Core.FileTooLargeException or Store.SideFileTooBigException => "TooBig",
            IOException => "Busy",
            System.Xml.XmlException or FormatException or InvalidDataException => "Damaged",
            InvalidOperationException when !calculation => "Damaged",
            _ when calculation => "Calculation",
            _ => "Other",
        };
    }

    /// <summary>What a file that is not a good file of its kind can throw when it is read: the ones that mean
    /// "this file cannot be used". Only what GMP's load reader really throws for a bad file (its
    /// XML reader's XmlException, a value's FormatException, InvalidDataException, the too-large error and the other
    /// IOExceptions) and what the system says about a file it will not hand over. Anything else (an argument, a state, a
    /// disposed object) is a bug and is not hidden as a bad file.</summary>
    public static bool IsFileProblem(Exception e) => e is IOException or UnauthorizedAccessException or System.Security.SecurityException
        or System.Xml.XmlException or InvalidDataException or FormatException;

    /// <summary>The details line of a notice: "Details: " and the system's own text.</summary>
    public static string Details(Exception e) => Loc.F("Common.Details0", e.Message);

    /// <summary>Writes the system's text to the log (a debugger or a trace listener reads it).</summary>
    public static void Log(string what, Exception e) => Trace.WriteLine($"Ogive: {what}: {e.GetType().Name}: {e.Message}");
}
