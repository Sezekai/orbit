// The PC's real Wi-Fi code (WifiFs) moving files to and from the phone app's real file server (phone/test/link_test.dart starts it).
using Orbit.App.Phone;
using Orbit.Core;

string root = args[0], store = Path.Combine(root, "phone"), pc = Path.Combine(root, "pc");
Environment.SetEnvironmentVariable("ORBIT_DATA", Path.Combine(root, "data"));
Directory.CreateDirectory(pc);
Phones.One = new PairedPhone { Id = "p1", Name = "Test phone", Key = args[2], Ip = "127.0.0.1", Port = int.Parse(args[1]) };
Fs.Wifi = new WifiFs(); var en = Engine.I; en.HasRecycleBin = _ => false; int bad = 0; bool full = false;
void Is(bool ok, string what) { Console.WriteLine((ok ? "ok    " : "FAIL  ") + what); if (!ok) bad++; }
Job Run(JobKind k, string dest, params string[] from)
{
    var j = en.Add(new JobSpec { Kind = k, Dest = dest, Sources = from.ToList(), FullCheck = full }); var until = DateTime.UtcNow.AddSeconds(90);
    while (j.Active && DateTime.UtcNow < until) { if (en.Pending is { } q) q.Reply(null, Choice.KeepBoth); Thread.Sleep(10); }
    while (en.Busy) Thread.Sleep(5); foreach (var l in Log.Tail(6)) Console.WriteLine("      " + l); return j;
}
var made = new DateTime(2021, 3, 4, 5, 6, 8, DateTimeKind.Local);
Directory.CreateDirectory(Path.Combine(store, "DCIM", "Camera", "sub")); var rnd = new Random(1); var big = new byte[30_000_000]; rnd.NextBytes(big);
File.WriteAllBytes(Path.Combine(store, "DCIM/Camera/big.mp4"), big); File.SetLastWriteTime(Path.Combine(store, "DCIM/Camera/big.mp4"), made);
for (int i = 0; i < 300; i++) File.WriteAllText(Path.Combine(store, $"DCIM/Camera/sub/絵 & #{i}%20+.txt"), "picture " + i);
File.WriteAllText(Path.Combine(store, "DCIM/Camera/empty.txt"), "");
var list = Fs.Wifi.List("wifi://p1/DCIM/Camera").ToList(); Is(list.Count == 3 && list.Any(e => e.IsDir && e.Name == "sub"), "lists the phone's folder");
var j1 = Run(JobKind.Move, pc, "wifi://p1/DCIM/Camera/big.mp4", "wifi://p1/DCIM/Camera/sub", "wifi://p1/DCIM/Camera/empty.txt");
Is(j1.FailedCount == 0 && File.ReadAllBytes(Path.Combine(pc, "big.mp4")).AsSpan().SequenceEqual(big), "moves a big file from the phone, every byte the same");
Is(Math.Abs((File.GetLastWriteTime(Path.Combine(pc, "big.mp4")) - made).TotalSeconds) < 3, "keeps its date");
Is(Directory.GetFiles(Path.Combine(pc, "sub")).Length == 300 && File.ReadAllText(Path.Combine(pc, "sub", "絵 & #7%20+.txt")) == "picture 7", "and 300 awkwardly named small ones");
Is(!Directory.EnumerateFileSystemEntries(Path.Combine(store, "DCIM/Camera")).Any(), "nothing is left behind on the phone");
full = true; var j2 = Run(JobKind.Move, "wifi://p1/Pictures", Path.Combine(pc, "big.mp4"), Path.Combine(pc, "sub"));
Is(j2.FailedCount == 0 && File.ReadAllBytes(Path.Combine(store, "Pictures/big.mp4")).AsSpan().SequenceEqual(big) && Directory.GetFiles(Path.Combine(store, "Pictures/sub")).Length == 300, "moves them back to the phone with the full check");
Is(!File.Exists(Path.Combine(pc, "big.mp4")) && !Directory.EnumerateFiles(store, "~orbit*", SearchOption.AllDirectories).Any(), "the originals are gone and no half files are left");
Run(JobKind.Copy, "wifi://p1/Pictures", "wifi://p1/Pictures/sub/絵 & #1%20+.txt"); Is(File.Exists(Path.Combine(store, "Pictures/絵 & #1%20+.txt")), "copies within the phone");
Run(JobKind.Delete, "", "wifi://p1/Pictures/sub"); Is(!Directory.Exists(Path.Combine(store, "Pictures/sub")), "deletes a folder on the phone");
bool refused = false; try { Fs.Wifi.List("wifi://p1/../..").ToList(); } catch (FileProblem) { refused = true; } Is(refused, "won't leave the phone's storage");
Phones.One.Key = "wrong"; refused = false; try { Fs.Wifi.List("wifi://p1/DCIM").ToList(); } catch (FileProblem) { refused = true; } Is(refused, "a wrong key is refused");
Console.WriteLine(bad == 0 ? "link: all passed" : $"link: {bad} failed"); return bad == 0 ? 0 : 1;

namespace Orbit.App.Phone
{
    public sealed class PairedPhone { public string Id = "", Name = "", Key = "", Ip = ""; public int Port; }
    public static class Phones { public static PairedPhone? One; public static PairedPhone? Get(string id) => One?.Id == id ? One : null; public static string NameOf(string id) => One?.Name ?? "Phone"; }
}
