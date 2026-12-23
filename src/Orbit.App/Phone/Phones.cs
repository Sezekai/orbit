using System.Security.Cryptography;
using System.Text;
using Orbit.Core;

namespace Orbit.App.Phone;

/// <summary>A paired phone. Its own token is kept only as a fingerprint; Key is what this PC shows the phone when it asks it for files.</summary>
public sealed class PairedPhone { public string Id { get; set; } = ""; public string Name { get; set; } = "Phone"; public string TokenHash { get; set; } = ""; public string Key { get; set; } = ""; public string Ip { get; set; } = ""; public int Port { get; set; } = 47853; public long PairedAt { get; set; } public long LastSeen { get; set; } }

/// <summary>The phones that may connect, and the six-digit codes that pair them (each works once, for five minutes).</summary>
public static class Phones
{
    private static readonly object Gate = new(); private static List<PairedPhone> _list = new(); private static int _wrong; private static long _saved;
    public static string? Code { get; private set; } public static DateTime CodeUntil { get; private set; }
    public static event Action? Changed;
    public static void Load() { lock (Gate) _list = AppPaths.Load<List<PairedPhone>>("phones.json"); }
    private static void Save() { lock (Gate) { AppPaths.Save("phones.json", _list); _saved = Now; } }
    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public static List<PairedPhone> List() { lock (Gate) return _list.ToList(); }
    public static string NameOf(string id) { lock (Gate) return _list.FirstOrDefault(p => p.Id == id)?.Name ?? "Phone"; }
    public static PairedPhone? Get(string id) { lock (Gate) return _list.FirstOrDefault(p => p.Id == id); }
    public static bool Online(PairedPhone p) => Now - p.LastSeen < 45_000;
    public static bool Pairing { get { lock (Gate) return Code is not null && DateTime.UtcNow < CodeUntil; } }
    public static string NewCode() { lock (Gate) { Code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6"); CodeUntil = DateTime.UtcNow.AddMinutes(5); _wrong = 0; return Code; } }
    private static string Hash(string t) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(t)));

    public static (PairedPhone? phone, string token, string error) Pair(string code, string name, string key, string ip, int port)
    {
        PairedPhone p; string token;
        lock (Gate)
        {
            if (Code is null || DateTime.UtcNow >= CodeUntil) return (null, "", "There's no pairing code on the PC right now. In Orbit on the PC, open Settings, Phone and make one.");
            if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(code), Encoding.UTF8.GetBytes(Code))) { if (++_wrong >= 5) { Code = null; return (null, "", "That was wrong too many times. Make a new code on the PC."); } return (null, "", "That's not the code shown on the PC."); }
            Code = null; token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant(); p = new() { Id = Guid.NewGuid().ToString("N")[..10], Name = name.Trim() is { Length: > 0 } n ? n[..Math.Min(40, n.Length)] : "Phone", TokenHash = Hash(token), Key = key, Ip = ip, Port = port, PairedAt = Now, LastSeen = Now }; _list.RemoveAll(x => x.Name == p.Name); _list.Add(p);
        }
        Save(); Log.Good($"Paired {p.Name}."); Changed?.Invoke(); return (p, token, "");
    }
    public static PairedPhone? Find(string token, string ip, int port)
    {
        if (token.Length == 0) return null; string h = Hash(token); PairedPhone? p; bool back;
        lock (Gate) { p = _list.FirstOrDefault(x => x.TokenHash == h); if (p is null) return null; back = !Online(p) || p.Ip != ip || port > 0 && p.Port != port; p.LastSeen = Now; p.Ip = ip; if (port > 0) p.Port = port; }
        if (back || Now - _saved > 300_000) Save(); if (back) { Log.Info($"{p.Name} connected over Wi-Fi."); Changed?.Invoke(); } return p;
    }
    public static void Forget(string id) { lock (Gate) _list.RemoveAll(p => p.Id == id); Save(); Changed?.Invoke(); }
}
