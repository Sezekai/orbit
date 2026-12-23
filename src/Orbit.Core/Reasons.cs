namespace Orbit.Core;

public enum Why { Other, Name, Damaged, Locked, Denied, Space, TooBig, Missing, DeviceGone, Stuck, Changed }

/// <summary>A file problem that already has its explanation.</summary>
public sealed class FileProblem(Why why, string message, Exception? inner = null) : IOException(message, inner) { public Why Why { get; } = why; }

public readonly record struct Reason(Why Why, string Text);

/// <summary>Turns Windows' errors into a sentence that says what's wrong and what to do.</summary>
public static class Reasons
{
    /// <summary>Which programs have a file open (the Windows app fills this in).</summary>
    public static Func<string, string?>? WhoHasItOpen;

    public static Reason Explain(Exception e, string? path = null)
    {
        if (e is AggregateException { InnerException: { } inner }) e = inner;
        if (e is FileProblem p) return new(p.Why, p.Message);
        int hr = e.HResult, code = ((uint)hr & 0xFFFF0000u) == 0x80070000u ? hr & 0xFFFF : 0;
        switch (code)
        {
            case 32 or 33:
                string? who = path is null ? null : WhoHasItOpen?.Invoke(path);
                return new(Why.Locked, who is null ? "It's open in another program. Close that program and try again." : $"It's open in {who}. Close it there and try again.");
            case 5: return new(Why.Denied, "Windows won't allow it (access denied). The file may belong to another user or be protected.");
            case 112 or 39: return new(Why.Space, "There's no room left on the drive it's going to.");
            case 223: return new(Why.TooBig, "The file is too big for that drive (a FAT32 drive can't hold files over 4 GB).");
            case 23 or 1117 or 1392 or 1393 or 483: return new(Why.Damaged, "The file is damaged: the drive can't read part of it. Check the drive for errors, or restore the file from another copy.");
            case 206 or 111: return new(Why.Name, "The name or the folder path is too long.");
            case 123 or 161: return new(Why.Name, "The name has something in it that isn't allowed there.");
            case 2 or 3: return new(Why.Missing, "It isn't there any more. It may have been moved or deleted.");
            case 21 or 1167 or 55 or 433 or 31: return new(Why.DeviceGone, "The drive or phone was disconnected.");
            case 53 or 59 or 64 or 67 or 121 or 1231: return new(Why.DeviceGone, "The network connection to it was lost.");
            case 19: return new(Why.Denied, "The drive is write-protected.");
            case 225 or 226: return new(Why.Denied, "Windows Security blocked it, because it may contain a virus.");
            case 362 or 389 or 395 or 404: return new(Why.Missing, "It's kept in the cloud and couldn't be downloaded. Open the cloud app (such as OneDrive) and try again.");
        }
        return e switch
        {
            PathTooLongException => new(Why.Name, "The name or the folder path is too long."),
            FileNotFoundException or DirectoryNotFoundException => new(Why.Missing, "It isn't there any more. It may have been moved or deleted."),
            UnauthorizedAccessException => new(Why.Denied, "Windows won't allow it (access denied). The file may be read-only, protected or belong to another user."),
            TimeoutException => new(Why.Stuck, "It stopped answering while this file was being read. The file may be damaged."),
            _ => new(Why.Other, string.IsNullOrWhiteSpace(e.Message) ? "Something went wrong (" + e.GetType().Name + ")." : e.Message),
        };
    }
}
