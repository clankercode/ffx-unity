#nullable enable
using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace FFXU.Runtime.Setup
{
    internal static class SetupFolderDialog
    {
        internal static bool Available => RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

        internal static Task<string?> Pick()
        {
            if (!Available) return Task.FromResult<string?>(null);
            var result = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var thread = new Thread(() => {
                try { result.SetResult(PickWindows()); }
                catch (Exception e) { result.SetException(e); }
            }) { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            return result.Task;
        }

        private static string? PickWindows()
        {
            var type = Type.GetTypeFromCLSID(new Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7"));
            if (type == null) return null;
            var dialog = (IFileDialog)Activator.CreateInstance(type)!;
            try
            {
                dialog.GetOptions(out uint options);
                dialog.SetOptions(options | 0x20 | 0x40 | 0x800); // pick folders, file system, existing path
                const int canceled = unchecked((int)0x800704c7);
                int hr = dialog.Show(IntPtr.Zero);
                if (hr == canceled) return null;
                Marshal.ThrowExceptionForHR(hr);
                dialog.GetResult(out var item);
                try
                {
                    item.GetDisplayName(0x80058000, out var name);
                    try { return Marshal.PtrToStringUni(name); }
                    finally { Marshal.FreeCoTaskMem(name); }
                }
                finally { Marshal.ReleaseComObject(item); }
            }
            finally { Marshal.ReleaseComObject(dialog); }
        }

        [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileDialog
        {
            [PreserveSig] int Show(IntPtr parent);
            void SetFileTypes(); void SetFileTypeIndex(); void GetFileTypeIndex(); void Advise(); void Unadvise();
            void SetOptions(uint options); void GetOptions(out uint options);
            void SetDefaultFolder(); void SetFolder(); void GetFolder(); void GetCurrentSelection();
            void SetFileName(); void GetFileName(); void SetTitle(); void SetOkButtonLabel(); void SetFileNameLabel();
            void GetResult(out IShellItem item);
        }

        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem
        {
            void BindToHandler(); void GetParent(); void GetDisplayName(uint sigdn, out IntPtr name);
        }
    }
}
