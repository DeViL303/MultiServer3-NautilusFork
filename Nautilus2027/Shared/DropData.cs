#nullable disable
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Windows;

namespace Nautilus2027
{
    /// <summary>
    /// Safe access to files dropped on the window.
    ///
    /// WPF reads the dropped file list (CF_HDROP) one name at a time into a buffer of MAX_PATH (260) characters. A path
    /// longer than that (deep Home object folders easily are) makes it throw a COMException "The data area passed to a
    /// system call is too small" (0x8007007A) from inside the drag, which ended the program. Here WPF is tried first, and
    /// on any failure the list is read straight from the drop data with a buffer sized for each name, so long paths and
    /// very large drops (thousands of files) work. Nothing here throws: a drop that can't be read gives no files.
    /// </summary>
    public static class DropData
    {
        const short CF_HDROP = 15;

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern uint DragQueryFileW(IntPtr hDrop, uint iFile, [Out] char[] lpszFile, uint cch);

        [DllImport("ole32.dll")]
        static extern void ReleaseStgMedium(ref STGMEDIUM pmedium);

        /// <summary>True when the drag carries files (never throws).</summary>
        public static bool HasFiles(System.Windows.IDataObject data)
        {
            if (data == null) return false;
            try
            {
                if (data.GetDataPresent(DataFormats.FileDrop)) return true;
            }
            catch (Exception) { }
            try
            {
                if (data is System.Runtime.InteropServices.ComTypes.IDataObject com)
                {
                    var fmt = HdropFormat();
                    return com.QueryGetData(ref fmt) == 0;
                }
            }
            catch (Exception) { }
            return false;
        }

        /// <summary>The dropped files and folders, or an empty array (never throws, never null).</summary>
        public static string[] GetFiles(System.Windows.IDataObject data)
        {
            if (data == null) return Array.Empty<string>();
            try
            {
                if (data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0) return files;
            }
            catch (Exception ex)
            {
                if (Formats.DebugLog.On) Formats.DebugLog.Write("DROP", "WPF could not read the dropped file list (" + ex.Message + "); reading it directly");
            }
            try
            {
                var files = ReadHdrop(data);
                if (files != null && files.Length > 0) return files;
            }
            catch (Exception ex)
            {
                if (Formats.DebugLog.On) Formats.DebugLog.Write("DROP", "the dropped file list (CF_HDROP) could not be read: " + ex.Message);
            }
            try
            {
                // Explorer also offers the items as shell ID lists, which give the full path however long it is
                var files = ReadShellIdList(data);
                if (files != null && files.Length > 0) return files;
            }
            catch (Exception ex)
            {
                if (Formats.DebugLog.On) Formats.DebugLog.Error("DROP", "reading the dropped shell items", ex);
            }
            return Array.Empty<string>();
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern uint RegisterClipboardFormatW(string lpszFormat);

        [DllImport("kernel32.dll")]
        static extern IntPtr GlobalLock(IntPtr hMem);

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool GlobalUnlock(IntPtr hMem);

        [DllImport("kernel32.dll")]
        static extern UIntPtr GlobalSize(IntPtr hMem);

        [DllImport("shell32.dll")]
        static extern IntPtr ILCombine(IntPtr pidl1, IntPtr pidl2);

        [DllImport("shell32.dll")]
        static extern void ILFree(IntPtr pidl);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool SHGetPathFromIDListEx(IntPtr pidl, [Out] char[] pszPath, uint cchPath, uint uOpts);

        /// <summary>The dropped items' paths from "Shell IDList Array" (a CIDA: count, offsets, parent and child ID lists).</summary>
        static string[] ReadShellIdList(System.Windows.IDataObject data)
        {
            if (!(data is System.Runtime.InteropServices.ComTypes.IDataObject com)) return null;
            var fmt = HdropFormat();
            fmt.cfFormat = unchecked((short)RegisterClipboardFormatW("Shell IDList Array"));
            if (com.QueryGetData(ref fmt) != 0) return null;
            com.GetData(ref fmt, out STGMEDIUM medium);
            try
            {
                if (medium.tymed != TYMED.TYMED_HGLOBAL || medium.unionmember == IntPtr.Zero) return null;
                IntPtr p = GlobalLock(medium.unionmember);
                if (p == IntPtr.Zero) return null;
                try
                {
                    long size = (long)GlobalSize(medium.unionmember);
                    int count = Marshal.ReadInt32(p);
                    if (count <= 0 || 4L * (count + 2) > size) return null;
                    IntPtr parent = p + Marshal.ReadInt32(p, 4);
                    var list = new List<string>(count);
                    var buf = new char[32768];
                    for (int i = 0; i < count; i++)
                    {
                        int off = Marshal.ReadInt32(p, 4 * (i + 2));
                        if (off <= 0 || off >= size) continue;
                        IntPtr full = ILCombine(parent, p + off);
                        if (full == IntPtr.Zero) continue;
                        try
                        {
                            if (SHGetPathFromIDListEx(full, buf, (uint)buf.Length, 0))
                            {
                                int len = Array.IndexOf(buf, '\0');
                                list.Add(new string(buf, 0, len < 0 ? buf.Length : len));
                            }
                        }
                        finally { ILFree(full); }
                    }
                    return list.ToArray();
                }
                finally { GlobalUnlock(medium.unionmember); }
            }
            finally { ReleaseStgMedium(ref medium); }
        }

        static FORMATETC HdropFormat() => new FORMATETC
        {
            cfFormat = CF_HDROP,
            dwAspect = DVASPECT.DVASPECT_CONTENT,
            lindex = -1,
            ptd = IntPtr.Zero,
            tymed = TYMED.TYMED_HGLOBAL
        };

        static string[] ReadHdrop(System.Windows.IDataObject data)
        {
            if (!(data is System.Runtime.InteropServices.ComTypes.IDataObject com)) return null;
            var fmt = HdropFormat();
            if (com.QueryGetData(ref fmt) != 0) return null;
            com.GetData(ref fmt, out STGMEDIUM medium);
            try
            {
                if (medium.tymed != TYMED.TYMED_HGLOBAL || medium.unionmember == IntPtr.Zero) return null;
                IntPtr hdrop = medium.unionmember;   // an HDROP is the global handle itself
                uint count = DragQueryFileW(hdrop, 0xFFFFFFFF, null, 0);
                var list = new List<string>((int)Math.Min(count, 100000));
                for (uint i = 0; i < count; i++)
                {
                    uint len = DragQueryFileW(hdrop, i, null, 0);   // length without the terminator
                    if (len == 0) continue;
                    var buf = new char[len + 1];
                    uint got = DragQueryFileW(hdrop, i, buf, len + 1);
                    if (got > 0) list.Add(new string(buf, 0, (int)Math.Min(got, len)));
                }
                return list.ToArray();
            }
            finally { ReleaseStgMedium(ref medium); }
        }
    }
}
