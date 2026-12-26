using System.Runtime.InteropServices;
using System.Text;
using Nova.Shell;

namespace Nova.Spatial;

/// <summary>Zero-dependency Win32 drag-and-drop and modern Windows IFileOpenDialog pickers for UploadPanel.</summary>
internal static class Pickers
{
    public const uint WM_DROPFILES = 0x0233;

    [DllImport("shell32.dll")]
    public static extern void DragAcceptFiles(nint hWnd, bool fAccept);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern uint DragQueryFileW(nint hDrop, uint iFile, StringBuilder? lpszFile, uint cch);

    [DllImport("shell32.dll")]
    static extern void DragFinish(nint hDrop);

    public static string[] ReadDrop(nint hDrop)
    {
        try
        {
            uint count = DragQueryFileW(hDrop, 0xFFFFFFFF, null, 0);
            var list = new List<string>((int)count);
            for (uint i = 0; i < count; i++)
            {
                uint len = DragQueryFileW(hDrop, i, null, 0);
                var sb = new StringBuilder((int)len + 2);
                DragQueryFileW(hDrop, i, sb, len + 1);
                if (sb.Length > 0) list.Add(sb.ToString());
            }
            return [.. list];
        }
        finally
        {
            DragFinish(hDrop);
        }
    }

    // ---- Modern Windows FileOpenDialog COM wrapper (works in pure Win32 without WinForms/WPF) ----
    [ComImport, Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
    class FileOpenDialogRCW { }

    [ComImport, Guid("d57c7288-d4ad-4768-be02-9d969532d960"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileOpenDialog
    {
        [PreserveSig] int Show(nint parent);
        void SetFileTypes(uint cFileTypes, nint rgFilterSpec);
        void SetFileTypeIndex(uint iFileType);
        void GetFileTypeIndex(out uint piFileType);
        void Advise(nint pfde, out uint pdwCookie);
        void Unadvise(uint dwCookie);
        void SetOptions(uint fos);
        void GetOptions(out uint pfos);
        void SetDefaultFolder(nint psi);
        void SetFolder(nint psi);
        void GetFolder(out nint ppsi);
        void GetCurrentSelection(out nint ppsi);
        void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string pszName);
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
        void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
        void GetResult(out IShellItem ppsi);
        void AddPlace(nint psi, int alignment);
        void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string pszDefaultExtension);
        void Close(int hr);
        void SetClientGuid(ref Guid guid);
        void ClearClientData();
        void SetFilter(nint pFilter);
        void GetResults(out IShellItemArray ppenum);
        void GetSelectedItems(out nint ppsai);
    }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem
    {
        void BindToHandler(nint pbc, ref Guid bhid, ref Guid riid, out nint ppv);
        void GetParent(out IShellItem ppsi);
        void GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
        void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
        void Compare(IShellItem psi, uint hint, out int piOrder);
    }

    [ComImport, Guid("B63EA76D-1F85-456F-A19C-48159EFA858B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemArray
    {
        void BindToHandler(nint pbc, ref Guid bhid, ref Guid riid, out nint ppv);
        void GetPropertyStore(int flags, ref Guid riid, out nint ppv);
        void GetPropertyDescriptionList(nint keyType, ref Guid riid, out nint ppv);
        void GetAttributes(int attribFlags, uint sfgaoMask, out uint psfgaoAttribs);
        void GetCount(out uint pdwNumItems);
        void GetItemAt(uint dwIndex, out IShellItem ppsi);
    }

    const uint FOS_PICKFOLDERS = 0x20, FOS_FORCEFILESYSTEM = 0x40, FOS_ALLOWMULTISELECT = 0x200, SIGDN_FILESYSPATH = 0x80058000;

    public static void PickAsync(bool folder, Action<string[]> picked)
    {
        var th = new Thread(() =>
        {
            var results = new List<string>();
            try
            {
                var dlg = (IFileOpenDialog)new FileOpenDialogRCW();
                dlg.GetOptions(out var opts);
                opts |= FOS_FORCEFILESYSTEM | (folder ? FOS_PICKFOLDERS : FOS_ALLOWMULTISELECT);
                dlg.SetOptions(opts);
                dlg.SetTitle(folder ? "Choose a folder for NOVA" : "Choose file(s) for NOVA");
                if (dlg.Show(0) == 0)
                {
                    if (folder)
                    {
                        dlg.GetResult(out var item);
                        item.GetDisplayName(SIGDN_FILESYSPATH, out var path);
                        if (!string.IsNullOrEmpty(path)) results.Add(path);
                    }
                    else
                    {
                        dlg.GetResults(out var arr);
                        arr.GetCount(out var count);
                        for (uint i = 0; i < count; i++)
                        {
                            arr.GetItemAt(i, out var item);
                            item.GetDisplayName(SIGDN_FILESYSPATH, out var path);
                            if (!string.IsNullOrEmpty(path)) results.Add(path);
                        }
                    }
                }
            }
            catch (Exception e) { Log.Error("picker", e); }
            if (results.Count > 0) picked([.. results]);
        }) { IsBackground = true, Name = "picker" };
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
    }
}
