using System;
using System.IO;
using System.Runtime.InteropServices;

namespace VidDown
{
    static class Native
    {
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int what, ref int value, int size);
        [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int pid);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHParseDisplayName(string name, IntPtr context, out IntPtr item, uint wanted, out uint got);
        [DllImport("shell32.dll")] static extern int SHOpenFolderAndSelectItems(IntPtr folder, uint count, IntPtr items, uint flags);
        [DllImport("ole32.dll")] static extern void CoTaskMemFree(IntPtr p);

        /// <summary>The colour of the thin edge and the round corners of Windows 11. Older Windows doesn't know them, which does no harm.</summary>
        public static void Frame(IntPtr hwnd, bool dark, System.Windows.Media.Color edge)
        {
            int on = dark ? 1 : 0, round = 2, color = edge.R | edge.G << 8 | edge.B << 16;
            DwmSetWindowAttribute(hwnd, 20, ref on, 4); DwmSetWindowAttribute(hwnd, 33, ref round, 4); DwmSetWindowAttribute(hwnd, 34, ref color, 4);
        }

        [DllImport("user32.dll")] static extern int GetSystemMetricsForDpi(int what, uint dpi);
        /// <summary>How far a maximized window goes over the edge of its screen.</summary>
        public static double Over(double dpi) { return (GetSystemMetricsForDpi(32, (uint)dpi) + GetSystemMetricsForDpi(92, (uint)dpi)) * 96 / dpi; }

        public static void ShowInFolder(string file)
        {
            IntPtr item; uint got; if (SHParseDisplayName(file, IntPtr.Zero, out item, 0, out got) != 0) return;
            try { SHOpenFolderAndSelectItems(item, 0, IntPtr.Zero, 0); } finally { CoTaskMemFree(item); }
        }

        /// <summary>Windows' own window for choosing a folder. Null when it was closed.</summary>
        public static string ChooseFolder(IntPtr owner, string now)
        {
            var d = (IFileOpenDialog)new FileOpenDialog();
            try
            {
                uint o; d.GetOptions(out o); d.SetOptions(o | 0x20 | 0x40); // folders, and only real ones
                IShellItem at; var id = typeof(IShellItem).GUID; if (Directory.Exists(now) && SHCreateItemFromParsingName(now, IntPtr.Zero, ref id, out at) == 0) d.SetFolder(at);
                if (d.Show(owner) != 0) return null; IShellItem chosen; d.GetResult(out chosen); string path; chosen.GetDisplayName(0x80058000, out path); return path;
            }
            finally { Marshal.ReleaseComObject(d); }
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid id, out IShellItem item);
        [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")] class FileOpenDialog { }
        [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileOpenDialog
        {
            [PreserveSig] int Show(IntPtr owner); void SetFileTypes(uint n, IntPtr types); void SetFileTypeIndex(uint i); void GetFileTypeIndex(out uint i); void Advise(IntPtr events, out uint cookie); void Unadvise(uint cookie);
            void SetOptions(uint o); void GetOptions(out uint o); void SetDefaultFolder(IShellItem i); void SetFolder(IShellItem i); void GetFolder(out IShellItem i); void GetCurrentSelection(out IShellItem i);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string s); void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string s); void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string s);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string s); void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string s); void GetResult(out IShellItem i);
        }
        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem { void BindToHandler(IntPtr context, ref Guid handler, ref Guid id, out IntPtr v); void GetParent(out IShellItem i); void GetDisplayName(uint form, [MarshalAs(UnmanagedType.LPWStr)] out string name); }
    }
}
