using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace WinSpark.App.Services;

/// <summary>
/// Unpackaged desktop apps need a Start Menu shortcut with AppUserModelID for toast notifications.
/// </summary>
internal static class ToastRegistrationService
{
    private static PropertyKey AppUserModelIdKey => new(
        new Guid("9F4C2855-9F79-4F39-A8D0-E1D42DE1D5F3"), 5);

    public static void EnsureRegistered(string appUserModelId)
    {
        try
        {
            var exePath = Process.GetCurrentProcess().MainModule?.FileName;
            if (string.IsNullOrWhiteSpace(exePath))
                return;

            var programsDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                @"Microsoft\Windows\Start Menu\Programs");
            Directory.CreateDirectory(programsDir);

            var shortcutPath = Path.Combine(programsDir, "winSpark.lnk");
            if (!File.Exists(shortcutPath))
                CreateShortcut(exePath, shortcutPath);

            SetAppUserModelId(shortcutPath, appUserModelId);
        }
        catch
        {
            // Toasts may still work on some systems; startup must not fail.
        }
    }

    private static void CreateShortcut(string targetPath, string shortcutPath)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null)
            return;

        dynamic shell = Activator.CreateInstance(shellType)!;
        dynamic shortcut = shell.CreateShortcut(shortcutPath);
        shortcut.TargetPath = targetPath;
        shortcut.WorkingDirectory = Path.GetDirectoryName(targetPath);
        shortcut.Description = "winSpark Desktop Intelligence";
        shortcut.Save();
    }

    private static void SetAppUserModelId(string shortcutPath, string appUserModelId)
    {
        var storeGuid = typeof(IPropertyStore).GUID;
        var hr = SHGetPropertyStoreFromParsingName(
            shortcutPath,
            IntPtr.Zero,
            GETPROPERTYSTOREFLAGS.GPS_READWRITE,
            ref storeGuid,
            out var store);

        if (hr != 0 || store is null)
            return;

        var key = AppUserModelIdKey;
        var variant = new PropVariant { vt = (ushort)VarEnum.VT_LPWSTR, pointerValue = Marshal.StringToCoTaskMemUni(appUserModelId) };
        try
        {
            store.SetValue(ref key, ref variant);
            store.Commit();
        }
        finally
        {
            PropVariantClear(ref variant);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int SHGetPropertyStoreFromParsingName(
        string pszPath,
        IntPtr pbc,
        GETPROPERTYSTOREFLAGS flags,
        ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IPropertyStore? ppv);

    [DllImport("propsys.dll")]
    private static extern int PropVariantClear(ref PropVariant pvar);

    [ComImport]
    [Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint cProps);
        void GetAt(uint iProp, out PropertyKey pkey);
        void GetValue(ref PropertyKey key, out PropVariant pv);
        void SetValue(ref PropertyKey key, ref PropVariant propvar);
        void Commit();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey
    {
        public Guid fmtid;
        public uint pid;

        public PropertyKey(Guid fmtid, uint pid)
        {
            this.fmtid = fmtid;
            this.pid = pid;
        }
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct PropVariant
    {
        [FieldOffset(0)] public ushort vt;
        [FieldOffset(8)] public IntPtr pointerValue;
    }

    private enum GETPROPERTYSTOREFLAGS
    {
        GPS_READWRITE = 0x2
    }
}
