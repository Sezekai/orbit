// Windows' interfaces for phones and cameras on a cable (Windows Portable Devices).
// The interface definitions follow those in MediaDevices by Ralf Beckers (MIT licence, see THIRD-PARTY.md).
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace Orbit.App.Platform;

[StructLayout(LayoutKind.Sequential)]
internal struct PropertyKey { public Guid Set; public uint Id; public PropertyKey(Guid s, uint i) { Set = s; Id = i; } }

[StructLayout(LayoutKind.Explicit, Size = 24)]
internal struct PropVariant
{
    [FieldOffset(0)] public ushort Type;
    [FieldOffset(8)] public IntPtr Ptr;
    [FieldOffset(8)] public double Date;
    public static PropVariant Of(string s) => new() { Type = 31, Ptr = Marshal.StringToCoTaskMemUni(s) };
    public static PropVariant Of(DateTime d) => new() { Type = 7, Date = d.ToOADate() };
    [DllImport("ole32.dll")] public static extern int PropVariantClear(ref PropVariant v);
}

internal static class Wpd
{
    static readonly Guid Obj = new("EF6B490D-5CD8-437A-AFFC-DA8B60EE4A3C"), Client = new("204D9F0C-2292-4080-9F42-40664E70F859"),
        Storage = new("01A3057A-74D6-4E80-BEA7-DC4C212CE50A"), Device = new("26D4979A-E643-4626-9E2B-736DC0C92FDC");
    public static PropertyKey ParentId = new(Obj, 3), Name = new(Obj, 4), ContentType = new(Obj, 7), Hidden = new(Obj, 9), Size = new(Obj, 11), FileName = new(Obj, 12), Created = new(Obj, 18), Modified = new(Obj, 19);
    public static PropertyKey ClientName = new(Client, 2), ClientMajor = new(Client, 3), ClientMinor = new(Client, 4), ClientRevision = new(Client, 5), ClientSecurity = new(Client, 8);
    public static PropertyKey Capacity = new(Storage, 4), Free = new(Storage, 5), Friendly = new(Device, 12), Model = new(Device, 8);
    public static PropertyKey Data = new(new Guid("E81E79BE-34F0-41BF-B53F-F1A06AE87842"), 0), Thumbnail = new(new Guid("C7C407BA-98FA-46B5-9960-23FEC124CFDE"), 0);
    public static Guid Folder = new("27E2E392-A111-48E0-AB0C-E17705A05F85"), Functional = new("99ED0160-17FF-4C44-9D98-1D7A6F941921"),
        Generic = new("0085E0A6-8D34-45D7-BC5C-447E59C73D48");

    public static T New<T>(string clsid) where T : class => (T)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid(clsid), true)!)!;
    public static IPortableDeviceValues Values() => New<IPortableDeviceValues>("0C15D503-D017-47CE-9016-7B3F978721CC");
    public static IPortableDeviceKeyCollection Keys(params PropertyKey[] keys)
    {
        var c = New<IPortableDeviceKeyCollection>("DE2D022D-2480-43BE-97F0-D1FA2CF98F4F");
        for (int i = 0; i < keys.Length; i++) c.Add(ref keys[i]);
        return c;
    }
    public static IPortableDevicePropVariantCollection Ids(params string[] ids)
    {
        var c = New<IPortableDevicePropVariantCollection>("08A99E2F-6D6D-4B80-AF5A-BAF2BCBE4CB9");
        foreach (var id in ids) { var v = PropVariant.Of(id); c.Add(ref v); PropVariant.PropVariantClear(ref v); }
        return c;
    }
}

[ComImport, Guid("A1567595-4C2F-4574-A6FA-ECEF917B9A40"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPortableDeviceManager
{
    void GetDevices([In, Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPWStr)] string[]? ids, ref uint count);
    void RefreshDeviceList();
    void GetDeviceFriendlyName([MarshalAs(UnmanagedType.LPWStr)] string id, [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder? name, ref uint size);
    void GetDeviceDescription([MarshalAs(UnmanagedType.LPWStr)] string id, [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder? name, ref uint size);
    void GetDeviceManufacturer([MarshalAs(UnmanagedType.LPWStr)] string id, [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder? name, ref uint size);
}
[ComImport, Guid("625E2DF8-6392-4CF0-9AD1-3CFA5F17775C"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPortableDevice
{
    void Open([MarshalAs(UnmanagedType.LPWStr)] string id, IPortableDeviceValues client);
    void SendCommand(uint flags, IPortableDeviceValues parameters, out IPortableDeviceValues results);
    void Content(out IPortableDeviceContent content);
    void Capabilities([MarshalAs(UnmanagedType.IUnknown)] out object caps);
    void Cancel();
    void Close();
}
[ComImport, Guid("6A96ED84-7C73-4480-9938-BF5AF477D426"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPortableDeviceContent
{
    void EnumObjects(uint flags, [MarshalAs(UnmanagedType.LPWStr)] string parent, IPortableDeviceValues? filter, out IEnumPortableDeviceObjectIDs ids);
    void Properties(out IPortableDeviceProperties properties);
    void Transfer(out IPortableDeviceResources resources);
    void CreateObjectWithPropertiesOnly(IPortableDeviceValues values, [In, Out, MarshalAs(UnmanagedType.LPWStr)] ref string? id);
    void CreateObjectWithPropertiesAndData(IPortableDeviceValues values, out IStream data, ref uint bufferSize, [In, Out, MarshalAs(UnmanagedType.LPWStr)] ref string? cookie);
    void Delete(uint options, IPortableDevicePropVariantCollection ids, [In, Out] ref IPortableDevicePropVariantCollection? results);
    void GetObjectIDsFromPersistentUniqueIDs(IPortableDevicePropVariantCollection persistent, out IPortableDevicePropVariantCollection ids);
    void Cancel();
    void Move(IPortableDevicePropVariantCollection ids, [MarshalAs(UnmanagedType.LPWStr)] string folder, [In, Out] ref IPortableDevicePropVariantCollection? results);
}
[ComImport, Guid("7F6D695C-03DF-4439-A809-59266BEEE3A6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPortableDeviceProperties
{
    void GetSupportedProperties([MarshalAs(UnmanagedType.LPWStr)] string id, out IPortableDeviceKeyCollection keys);
    void GetPropertyAttributes([MarshalAs(UnmanagedType.LPWStr)] string id, ref PropertyKey key, out IPortableDeviceValues attributes);
    void GetValues([MarshalAs(UnmanagedType.LPWStr)] string id, IPortableDeviceKeyCollection? keys, out IPortableDeviceValues values);
    void SetValues([MarshalAs(UnmanagedType.LPWStr)] string id, IPortableDeviceValues values, out IPortableDeviceValues results);
    void Delete([MarshalAs(UnmanagedType.LPWStr)] string id, IPortableDeviceKeyCollection keys);
    void Cancel();
}
[ComImport, Guid("6848F6F2-3155-4F86-B6F5-263EEEAB3143"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPortableDeviceValues
{
    void GetCount(ref uint count);
    void GetAt(uint i, ref PropertyKey key, ref PropVariant value);
    void SetValue(ref PropertyKey key, ref PropVariant value);
    [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
    void SetStringValue(ref PropertyKey key, [MarshalAs(UnmanagedType.LPWStr)] string value);
    [PreserveSig] int GetStringValue(ref PropertyKey key, [MarshalAs(UnmanagedType.LPWStr)] out string? value);
    void SetUnsignedIntegerValue(ref PropertyKey key, uint value);
    [PreserveSig] int GetUnsignedIntegerValue(ref PropertyKey key, out uint value);
    void SetSignedIntegerValue(ref PropertyKey key, int value);
    [PreserveSig] int GetSignedIntegerValue(ref PropertyKey key, out int value);
    void SetUnsignedLargeIntegerValue(ref PropertyKey key, ulong value);
    [PreserveSig] int GetUnsignedLargeIntegerValue(ref PropertyKey key, out ulong value);
    void SetSignedLargeIntegerValue(ref PropertyKey key, long value);
    [PreserveSig] int GetSignedLargeIntegerValue(ref PropertyKey key, out long value);
    void SetFloatValue(ref PropertyKey key, float value);
    [PreserveSig] int GetFloatValue(ref PropertyKey key, out float value);
    void SetErrorValue(ref PropertyKey key, int value);
    [PreserveSig] int GetErrorValue(ref PropertyKey key, out int value);
    void SetKeyValue(ref PropertyKey key, ref PropertyKey value);
    [PreserveSig] int GetKeyValue(ref PropertyKey key, out PropertyKey value);
    void SetBoolValue(ref PropertyKey key, int value);
    [PreserveSig] int GetBoolValue(ref PropertyKey key, out int value);
    void SetIUnknownValue(ref PropertyKey key, [MarshalAs(UnmanagedType.IUnknown)] object value);
    [PreserveSig] int GetIUnknownValue(ref PropertyKey key, [MarshalAs(UnmanagedType.IUnknown)] out object? value);
    void SetGuidValue(ref PropertyKey key, ref Guid value);
    [PreserveSig] int GetGuidValue(ref PropertyKey key, out Guid value);
}
[ComImport, Guid("DADA2357-E0AD-492E-98DB-DD61C53BA353"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPortableDeviceKeyCollection { void GetCount(ref uint n); void GetAt(uint i, ref PropertyKey key); void Add(ref PropertyKey key); void Clear(); void RemoveAt(uint i); }
[ComImport, Guid("89B2E422-4F1B-4316-BCEF-A44AFEA83EB3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPortableDevicePropVariantCollection { void GetCount(ref uint n); void GetAt(uint i, ref PropVariant v); void Add(ref PropVariant v); }
[ComImport, Guid("FD8878AC-D841-4D17-891C-E6829CDB6934"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPortableDeviceResources
{
    void GetSupportedResources([MarshalAs(UnmanagedType.LPWStr)] string id, out IPortableDeviceKeyCollection keys);
    void GetResourceAttributes([MarshalAs(UnmanagedType.LPWStr)] string id, ref PropertyKey key, out IPortableDeviceValues attributes);
    void GetStream([MarshalAs(UnmanagedType.LPWStr)] string id, ref PropertyKey key, uint mode, ref uint bufferSize, out IStream stream);
    void Delete([MarshalAs(UnmanagedType.LPWStr)] string id, IPortableDeviceKeyCollection keys);
    void Cancel();
}
[ComImport, Guid("10ECE955-CF41-4728-BFA0-41EEDF1BBF19"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IEnumPortableDeviceObjectIDs { void Next(uint n, [Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPWStr, SizeParamIndex = 0)] string[] ids, ref uint got); }
/// <summary>The stream a new file is written to; it knows the id the phone gave the file.</summary>
[ComImport, Guid("88E04DB3-1012-4D64-9996-F703A950D3F4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPortableDeviceDataStream
{
    void Read(IntPtr b, uint n, IntPtr got); void Write(IntPtr b, uint n, IntPtr done); void Seek(long m, uint o, IntPtr p); void SetSize(ulong s); void CopyTo(IStream s, ulong n, IntPtr r, IntPtr w);
    void Commit(uint f); void Revert(); void LockRegion(ulong o, ulong n, uint t); void UnlockRegion(ulong o, ulong n, uint t); void Stat(IntPtr s, uint f); void Clone(out IStream s);
    void GetObjectID([MarshalAs(UnmanagedType.LPWStr)] out string id);
    void Cancel();
}
