// Windows file identity and exact-handle removal for bounded deployment transactions.
using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace HF1TW
{
    /// <summary>Observes Windows file identity for engineering deployment and unlinks only a verified transaction-owned file.</summary>
    public static class DeploymentIdentity
    {
        /// <summary>Layout of BY_HANDLE_FILE_INFORMATION, used for attributes, hard-link count and stable volume/file identity.</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct Information
        {
            /// <summary>File attributes observed on the open handle.</summary>
            public uint Attributes;
            /// <summary>Native creation, last-access and last-write timestamps, in Win32 layout order.</summary>
            public System.Runtime.InteropServices.ComTypes.FILETIME Creation, Access, Write;
            /// <summary>Volume serial, file size halves, link count and the two halves of the file index.</summary>
            public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
        }
        /// <summary>Reads identity and attributes for the exact open file, including the link count.</summary>
        /// <param name="file">Open file whose directory entry is being verified.</param>
        /// <param name="information">Receives attributes, volume serial, link count and file index for that handle.</param>
        /// <returns>True when the information was obtained; false leaves the native error for the caller.</returns>
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetFileInformationByHandle(SafeFileHandle file, out Information information);

        // Open an existing file exclusively, requesting deletion but without
        // delete-on-close. A failed precondition can then close the handle safely.
        /// <summary>Opens an existing object with the requested access, sharing and reparse-point behavior.</summary>
        /// <param name="path">Path to the existing entry being guarded.</param>
        /// <param name="access">Required Win32 access rights for this operation.</param>
        /// <param name="share">Access granted to concurrent opens while this handle remains live.</param>
        /// <param name="security">Optional security attributes; the guard supplies a null pointer.</param>
        /// <param name="creation">Open disposition; the transaction opens existing entries.</param>
        /// <param name="flags">Native flags controlling directory access and whether to open the link itself.</param>
        /// <param name="template">Optional template handle; unused for the existing entry.</param>
        /// <returns>An owned native handle, or an invalid handle with a Win32 error.</returns>
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(string path, uint access, uint share,
            IntPtr security, uint creation, uint flags, IntPtr template);

        // FILE_DISPOSITION_INFO (4) unlinks only the file opened by this handle.
        /// <summary>Native FILE_DISPOSITION_INFO payload for marking one open entry for deletion.</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct Disposition
        {
            /// <summary>Nonzero FILE_DISPOSITION_INFO flag marking the open entry for deletion.</summary>
            public byte Delete;
        }

        /// <summary>Applies a disposition to the already-validated handle without looking up its path again.</summary>
        /// <param name="file">Validated handle that identifies the exact directory entry.</param>
        /// <param name="kind">File information class selecting the disposition operation.</param>
        /// <param name="disposition">Disposition structure passed by reference to the kernel.</param>
        /// <param name="size">Size in bytes of that disposition structure.</param>
        /// <returns>True if the disposition was applied; otherwise false with the original Win32 error.</returns>
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetFileInformationByHandle(SafeFileHandle file, int kind,
            ref Disposition disposition, uint size);

        /// <summary>Capture the operating-system message and numeric code together with the operation and target.</summary>
        /// <param name="stage">Operation that just failed while the native error is still available.</param>
        /// <param name="path">Target entry supplied to that operation.</param>
        /// <returns>An exception carrying the raw Windows error code, platform message, stage and target.</returns>
        private static Win32Exception FileError(string stage, string path)
        {
            int code = Marshal.GetLastWin32Error();
            var failure = new Win32Exception(code, stage + ": " + path + " Win32=" + code + ": " + new Win32Exception(code).Message);
            failure.Data["stage"] = stage;
            failure.Data["targetPath"] = path;
            failure.Data["nativeErrorCode"] = code;
            return failure;
        }

        // Both the directory-entry identity and bytes must still match the
        // candidate-only file observed by the caller. No pathname-based delete
        // follows this check and no other process may replace the open file.
        /// <summary>Requires matching file ID and content SHA-256 on an exclusive handle before unlinking a regular single-link file.</summary>
        /// <param name="path">Existing candidate-owned file to remove.</param>
        /// <param name="expectedId">Volume and file index captured before reversal.</param>
        /// <param name="expectedSha">SHA-256 of the candidate bytes expected on the still-open handle.</param>
        /// <exception cref="IOException">The current entry is linked, has the wrong type, or differs in identity or content.</exception>
        /// <exception cref="Win32Exception">Windows rejected the exclusive open, metadata read, or delete disposition.</exception>
        public static void DeleteVerified(string path, string expectedId, string expectedSha)
        {
            const uint readAndDelete = 0x80010000, openExisting = 3, openReparsePoint = 0x00200000;
            using (var handle = CreateFileW(path, readAndDelete, 0, IntPtr.Zero, openExisting, openReparsePoint, IntPtr.Zero))
            {
                if (handle.IsInvalid) throw FileError("Open exclusive delete handle", path);
                if (!GetFileInformationByHandle(handle, out Information info))
                    throw FileError("Read delete handle metadata", path);
                if ((info.Attributes & 0x410) != 0 || info.Links != 1)
                    throw new IOException("Expected a single-link regular file: " + path + " attributes=" + info.Attributes + " links=" + info.Links);
                using (var stream = new FileStream(handle, FileAccess.Read))
                {
                    string observedId = Read(stream);
                    string observedSha = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
                    if (expectedId != observedId || expectedSha != observedSha)
                        throw new IOException("CoreDeleteConflict: " + path + " expectedId=" + expectedId +
                            " observedId=" + observedId + " expectedSha=" + expectedSha + " observedSha=" + observedSha);
                    var disposition = new Disposition { Delete = 1 };
                    if (!SetFileInformationByHandle(handle, 4, ref disposition, 1))
                        throw FileError("Unlink verified file", path);
                }
            }
        }

        /// <summary>Returns the volume serial and file index from the open stream. DeleteVerified checks link count separately.</summary>
        /// <param name="stream">Readable stream that remains open during the identity query.</param>
        /// <returns>Hexadecimal volume serial and file index for this stream's handle.</returns>
        /// <exception cref="Win32Exception">Windows could not obtain metadata from the supplied handle.</exception>
        public static string Read(FileStream stream)
        {
            if (!GetFileInformationByHandle(stream.SafeFileHandle, out Information information))
                throw FileError("Read file identity", stream.Name);
            return information.Volume.ToString("x8") + ":" + information.IndexHigh.ToString("x8") + information.IndexLow.ToString("x8");
        }
    }
}
