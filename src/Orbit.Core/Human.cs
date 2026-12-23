using System.Globalization;
using System.Runtime.InteropServices;

namespace Orbit.Core;

public static class Human
{
    public static string Size(long b)
    {
        if (b < 0) return "";
        if (b < 1024) return b == 1 ? "1 byte" : $"{b} bytes";
        string[] u = { "KB", "MB", "GB", "TB" };
        double v = b / 1024.0; int i = 0;
        while (v >= 1000 && i < u.Length - 1) { v /= 1024; i++; }
        return v.ToString(v < 10 ? "0.0" : "0", CultureInfo.InvariantCulture) + " " + u[i];
    }
    public static string Time(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{(int)t.TotalMinutes}:{t.Seconds:00}";
    public static string Count(long n, string one, string? many = null) => $"{n.ToString("N0", CultureInfo.InvariantCulture)} {(n == 1 ? one : many ?? one + "s")}";
}

/// <summary>Explorer's order: "2" before "10".</summary>
public sealed class NaturalComparer : IComparer<string>
{
    public static readonly NaturalComparer I = new();
    public int Compare(string? a, string? b)
    {
        if (a is null || b is null) return string.CompareOrdinal(a, b);
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            if (char.IsAsciiDigit(a[i]) && char.IsAsciiDigit(b[j]))
            {
                int i0 = i, j0 = j;
                while (i < a.Length && char.IsAsciiDigit(a[i])) i++;
                while (j < b.Length && char.IsAsciiDigit(b[j])) j++;
                var x = a.AsSpan(i0, i - i0).TrimStart('0'); var y = b.AsSpan(j0, j - j0).TrimStart('0');
                if (x.Length != y.Length) return x.Length - y.Length;
                int c = x.SequenceCompareTo(y);
                if (c != 0) return c;
            }
            else
            {
                char x = char.ToUpperInvariant(a[i]), y = char.ToUpperInvariant(b[j]);
                if (x != y)
                {
                    int c = CultureInfo.CurrentCulture.CompareInfo.Compare(x.ToString(), y.ToString(), CompareOptions.IgnoreCase | CompareOptions.StringSort);
                    return c != 0 ? c : x - y;
                }
                i++; j++;
            }
        }
        int d = (a.Length - i) - (b.Length - j);
        return d != 0 ? d : string.CompareOrdinal(a, b);
    }
}
