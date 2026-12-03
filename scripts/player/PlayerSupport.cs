// Windows PowerShell 5.1 / .NET Framework support. No external runtime.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace HF1TW.Player
{
    /// <summary>Parses the integer-only JSON used by the player manifests and maintenance receipts under .NET Framework.</summary>
    public static class StrictJson
    {
        /// <summary>Returns one JSON value. Duplicate keys, invalid escapes, malformed UTF-16 and trailing tokens are errors.</summary>
        /// <param name="text">Complete text decoded from a player bundle, receipt or operation record.</param>
        /// <returns>One parsed value; objects use ordinal property names, arrays preserve order, and integers are signed Int64.</returns>
        /// <exception cref="FormatException">The document violates the supported JSON grammar or contains extra tokens.</exception>
        public static object Read(string text) { return new Parser(text).Read(); }
        /// <summary>Consumes one document with an ordinal key comparer, a bounded nesting depth and UTF-16 offsets for diagnostics.</summary>
        private sealed class Parser
        {
            /// <summary>Input document, decoded by the caller using the encoding required by the contract.</summary>
            private readonly string text;
            /// <summary>Zero-based position of the next UTF-16 code unit.</summary>
            private int at;
            /// <summary>Starts a new parse at the beginning of the supplied document.</summary>
            /// <param name="text">Decoded document consumed from the first UTF-16 code unit.</param>
            internal Parser(string text) { this.text = text; }
            /// <summary>Includes the parser branch and current position in a format failure.</summary>
            /// <param name="reason">Failed grammar check or offending property name.</param>
            /// <returns>A format exception containing the reason and current UTF-16 offset.</returns>
            private FormatException Error(string reason) { return new FormatException("PlayerJson:" + reason + ":offset=" + at); }
            /// <summary>Consumes the four whitespace characters permitted between JSON tokens.</summary>
            private void Space() { while (at < text.Length && (text[at] == ' ' || text[at] == '\t' || text[at] == '\r' || text[at] == '\n')) ++at; }
            /// <summary>Requires a complete value followed only by whitespace.</summary>
            /// <returns>The sole value in the document after checking the end of the input.</returns>
            /// <exception cref="FormatException">The value is malformed or is followed by non-whitespace content.</exception>
            internal object Read() { object value = Value(0); Space(); if (at != text.Length) throw Error("TrailingContent"); return value; }
            /// <summary>Reads a scalar, object or array and rejects excessive nesting before recursing.</summary>
            /// <param name="depth">Current nesting depth, incremented when entering arrays or objects.</param>
            /// <returns>The decoded scalar, ordinal dictionary or ordered object array at the cursor.</returns>
            /// <exception cref="FormatException">A token, nesting level, numeric range or container delimiter is invalid.</exception>
            private object Value(int depth)
            {
                if (depth > 24) throw Error("Depth"); Space(); if (at == text.Length) throw Error("UnexpectedEnd");
                char token = text[at];
                if (token == '"') return String();
                if (token == '{')
                {
                    ++at; var map = new Dictionary<string, object>(StringComparer.Ordinal); Space();
                    if (at < text.Length && text[at] == '}') { ++at; return map; }
                    while (true)
                    {
                        Space(); if (at == text.Length || text[at] != '"') throw Error("ObjectKey"); string name = String();
                        if (map.ContainsKey(name)) throw Error("DuplicateProperty:" + name);
                        Space(); if (at == text.Length || text[at++] != ':') throw Error("Colon"); map.Add(name, Value(depth + 1)); Space();
                        if (at == text.Length) throw Error("ObjectEnd"); char next = text[at++]; if (next == '}') return map; if (next != ',') throw Error("ObjectSeparator");
                    }
                }
                if (token == '[')
                {
                    ++at; var list = new List<object>(); Space(); if (at < text.Length && text[at] == ']') { ++at; return list.ToArray(); }
                    while (true) { list.Add(Value(depth + 1)); Space(); if (at == text.Length) throw Error("ArrayEnd"); char next = text[at++]; if (next == ']') return list.ToArray(); if (next != ',') throw Error("ArraySeparator"); }
                }
                foreach (string word in new[] { "true", "false", "null" }) if (text.Length - at >= word.Length && text.Substring(at, word.Length) == word) { at += word.Length; return word == "null" ? null : (object)(word == "true"); }
                // Receipt numbers are signed Int64 values. Fractions and exponents cannot be mistaken for schema revisions.
                int start = at; if (token == '-') ++at;
                if (at == text.Length || text[at] < '0' || text[at] > '9') throw Error("Token");
                if (text[at] == '0') ++at; else while (at < text.Length && text[at] >= '0' && text[at] <= '9') ++at;
                long number; if (!long.TryParse(text.Substring(start, at - start), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out number)) throw Error("IntegerRange"); return number;
            }
            /// <summary>Decodes JSON string escapes and checks surrogate pairing without normalizing characters.</summary>
            /// <returns>The unescaped UTF-16 string with valid surrogate pairing.</returns>
            /// <exception cref="FormatException">The quoted token contains an invalid escape, control character or missing delimiter.</exception>
            /// <exception cref="EncoderFallbackException">The decoded string contains an unpaired surrogate.</exception>
            private string String()
            {
                ++at; var result = new StringBuilder(); bool ended = false;
                while (at < text.Length)
                {
                    char value = text[at++]; if (value == '"') { ended = true; break; }
                    if (value < 32) throw Error("StringControl");
                    if (value != '\\') { result.Append(value); continue; }
                    if (at == text.Length) throw Error("EscapeEnd"); value = text[at++];
                    switch (value)
                    {
                        case '"': case '\\': case '/': result.Append(value); break;
                        case 'b': result.Append('\b'); break;
                        case 'f': result.Append('\f'); break;
                        case 'n': result.Append('\n'); break;
                        case 'r': result.Append('\r'); break;
                        case 't': result.Append('\t'); break;
                        case 'u': int code; if (at + 4 > text.Length || !int.TryParse(text.Substring(at, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code)) throw Error("UnicodeEscape"); result.Append((char)code); at += 4; break;
                        default: throw Error("Escape");
                    }
                }
                if (!ended) throw Error("StringEnd"); string output = result.ToString(); new UTF8Encoding(false, true).GetByteCount(output); return output;
            }
        }
    }
    /// <summary>Windows file-identity and access operations used by the player maintenance transaction.</summary>
    public static class NativeFile
    {
        /// <summary>Reads directory-entry attributes and preserves the Win32 reason on failure.</summary>
        /// <param name="path">Path of the existing or prospective directory entry.</param>
        /// <returns>Native attribute mask, or all bits set on failure; the caller inspects the Windows error.</returns>
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetFileAttributesW(string path);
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
        /// <param name="data">Disposition structure passed by reference to the kernel.</param>
        /// <param name="size">Size in bytes of that disposition structure.</param>
        /// <returns>True if the disposition was applied; otherwise false with the original Win32 error.</returns>
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetFileInformationByHandle(SafeFileHandle file, int kind,
            ref Disposition data, uint size);
        /// <summary>Submits the variable-length FILE_RENAME_INFO buffer for the verified source handle.</summary>
        /// <param name="file">Source opened for read and deletion, with no write or delete sharing.</param>
        /// <param name="kind">FileRenameInfo (3) for a same-volume rename.</param>
        /// <param name="data">Zero replacement flag, null directory handle and absolute UTF-16 destination.</param>
        /// <param name="size">Entire buffer size in bytes, including its header.</param>
        /// <returns>True only when Windows has renamed the source; otherwise the Win32 error is available.</returns>
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetFileInformationByHandle(SafeFileHandle file, int kind,
            [In] byte[] data, uint size);
        /// <summary>Captures the native error, operation and target path before closing the failing handle.</summary>
        /// <param name="stage">Operation that just failed while the native error is still available.</param>
        /// <param name="path">Target entry supplied to that operation.</param>
        /// <returns>An exception carrying the raw Windows error code, platform message, stage and target.</returns>
        private static Win32Exception Error(string stage, string path)
        {
            int code = Marshal.GetLastWin32Error();
            var error = new Win32Exception(code, stage + ": " + path + ": " + new Win32Exception(code).Message);
            error.Data["targetPath"] = path; error.Data["stage"] = stage;
            error.Data["nativeErrorCode"] = code; return error;
        }
        // Unlike File.Exists, this distinguishes access denied from absence,
        // including a dangling reparse object. It never follows a reparse target.
        /// <summary>Returns the entry attributes or -1 for a missing path. Other Win32 errors propagate.</summary>
        /// <param name="path">Entry to inspect without changing its contents.</param>
        /// <returns>The native attribute bits or -1 if the entry or its parent is absent.</returns>
        /// <exception cref="Win32Exception">Windows returned an error other than file or path not found.</exception>
        public static long Attributes(string path)
        {
            uint value = GetFileAttributesW(path);
            if (value != uint.MaxValue) return value;
            int error = Marshal.GetLastWin32Error();
            if (error == 2 || error == 3) return -1;
            throw Error("PlayerAttributes", path);
        }
        /// <summary>Opens an existing entry and rejects reparse objects. The caller owns the returned handle.</summary>
        /// <param name="path">Existing directory entry whose own metadata must be checked.</param>
        /// <param name="access">Win32 rights needed by the calling operation.</param>
        /// <param name="share">Allowed concurrent Win32 sharing modes.</param>
        /// <returns>A caller-owned handle to an existing entry verified to be free of the reparse attribute.</returns>
        /// <exception cref="IOException">The opened entry is a reparse point.</exception>
        /// <exception cref="Win32Exception">The requested access or handle-information query failed.</exception>
        private static SafeFileHandle Open(string path, uint access, uint share)
        {
            Information info;
            return Open(path, access, share, out info);
        }

        /// <summary>Also returns the opened object's metadata for callers verifying its type and identity.</summary>
        /// <param name="path">Existing path whose final link must not be followed.</param>
        /// <param name="access">Required rights on that entry.</param>
        /// <param name="share">Access permitted to other opens.</param>
        /// <param name="info">Metadata obtained on the returned handle.</param>
        /// <returns>An owned, non-reparse handle, or an exception with the native cause.</returns>
        private static SafeFileHandle Open(string path, uint access, uint share, out Information info)
        {
            var handle = CreateFileW(path, access, share, IntPtr.Zero, 3,
                0x02000000 | 0x00200000, IntPtr.Zero); // BACKUP_SEMANTICS | OPEN_REPARSE_POINT
            if (handle.IsInvalid) { var error = Error("PlayerOpenPath", path); handle.Dispose(); throw error; }
            if (!GetFileInformationByHandle(handle, out info))
            { var error = Error("PlayerPathInformation", path); handle.Dispose(); throw error; }
            if ((info.Attributes & 0x400) != 0)
            { handle.Dispose(); throw new IOException("PlayerReparsePoint: " + path); }
            return handle;
        }

        /// <summary>Holds one verified shared-loader staging file and its parent path through publication.</summary>
        public sealed class SharedPublication : IDisposable
        {
            /// <summary>Live directory leases, acquired from the drive root down to the common parent.</summary>
            private readonly List<SafeFileHandle> parents = new List<SafeFileHandle>();
            /// <summary>Absolute sibling destination selected by the validated loader distribution row.</summary>
            private readonly string target;
            /// <summary>Original path associated with a failed observation of the source handle.</summary>
            private readonly string source;
            /// <summary>Source handle remains live while PowerShell checks the game and Steam state.</summary>
            private SafeFileHandle file;
            /// <summary>The stream used for hashing shares the source handle and is released before readback.</summary>
            private FileStream stream;

            /// <summary>Acquire the source, then verify its journal identity and digest before allowing a rename.</summary>
            /// <param name="staged">Staging entry named by the transaction, next to its final destination.</param>
            /// <param name="destination">Manifest-approved absolute destination beneath the selected game root.</param>
            /// <param name="identity">Volume and file index recorded in the matching operation proof.</param>
            /// <param name="expected">SHA-256 common to the release row and its proof.</param>
            public SharedPublication(string staged, string destination, string identity, string expected)
            {
                target = Path.GetFullPath(destination);
                source = Path.GetFullPath(staged);
                string parent = Path.GetDirectoryName(target);
                if (!String.Equals(parent, Path.GetDirectoryName(source), StringComparison.OrdinalIgnoreCase))
                    throw new IOException("PlayerSharedStageParent: " + staged + " target=" + target);
                try
                {
                    // Resolve each component only after its non-reparse parent is protected against rename.
                    string root = Path.GetPathRoot(parent);
                    string cursor = root;
                    parents.Add(Open(cursor, 0x80, 3)); // READ_ATTRIBUTES, share read/write but not delete.
                    foreach (string part in parent.Substring(root.Length).Split('\\'))
                    {
                        if (part.Length == 0) continue;
                        cursor = Path.Combine(cursor, part);
                        parents.Add(Open(cursor, 0x80, 3));
                    }
                    Information info;
                    file = Open(source, 0x80010000, 1, out info); // GENERIC_READ | DELETE, share read only.
                    if (!IsStagingFile(info))
                        throw new IOException("PlayerSharedStageType: " + source + " expected=regular single-link file attributes="
                            + info.Attributes + " links=" + info.Links);
                    string actualIdentity = FormatIdentity(info);
                    if (!String.Equals(identity, actualIdentity, StringComparison.Ordinal))
                        throw new IOException("PlayerSharedStageChanged: " + staged + " expectedIdentity=" + identity + " observedIdentity=" + actualIdentity);
                    stream = new FileStream(file, FileAccess.Read);
                    using (var digest = System.Security.Cryptography.SHA256.Create())
                    {
                        string actual = BitConverter.ToString(digest.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                        if (!String.Equals(expected, actual, StringComparison.Ordinal))
                            throw new IOException("PlayerSharedStageChanged: " + staged + " expectedSha256=" + expected + " observedSha256=" + actual);
                    }
                }
                catch { Dispose(); throw; }
            }

            /// <summary>Rename the verified handle to its protected sibling, failing if that name already exists.</summary>
            /// <exception cref="Win32Exception">Windows refused the rename; includes the original error and destination.</exception>
            public void Publish()
            {
                // Read/write directory sharing permits ordinary sibling activity. Recheck link metadata
                // on our retained handles after preflight; neither a pathname nor a new hash selects the source.
                string parent = Path.GetDirectoryName(target);
                Information info;
                for (int i = parents.Count - 1; i >= 0; --i)
                {
                    if (!GetFileInformationByHandle(parents[i], out info)) throw Error("PlayerSharedParentInformation", parent);
                    if ((info.Attributes & (0x10 | 0x400)) != 0x10)
                        throw new IOException("PlayerSharedParentType: " + parent + " expected=non-reparse directory attributes=" + info.Attributes);
                    parent = Path.GetDirectoryName(parent);
                }
                if (!GetFileInformationByHandle(file, out info)) throw Error("PlayerSharedStageInformation", source);
                if (!IsStagingFile(info))
                    throw new IOException("PlayerSharedStageType: " + source + " expected=regular single-link file attributes="
                        + info.Attributes + " links=" + info.Links);
                // FILE_RENAME_INFO starts with a zero flag/union, then an aligned null HANDLE.
                // Its DWORD length counts UTF-16 bytes only; the buffer includes a trailing wide NUL.
                int lengthOffset = 2 * IntPtr.Size;
                int nameOffset = lengthOffset + sizeof(int);
                int nameLength = checked(target.Length * sizeof(char));
                byte[] data = new byte[checked(nameOffset + nameLength + sizeof(char))];
                Buffer.BlockCopy(BitConverter.GetBytes(nameLength), 0, data, lengthOffset, sizeof(int));
                Buffer.BlockCopy(target.ToCharArray(), 0, data, nameOffset, nameLength);
                if (!SetFileInformationByHandle(file, 3, data, (uint)data.Length))
                    throw Error("PlayerSharedPublish", target);
            }

            /// <summary>Release the source before independent path readback, then release the directory leases.</summary>
            public void Dispose()
            {
                try { if (stream != null) stream.Dispose(); }
                finally
                {
                    if (file != null) file.Dispose();
                    for (int i = parents.Count - 1; i >= 0; --i) parents[i].Dispose();
                    parents.Clear();
                }
            }
        }

        /// <summary>Determine whether the still-opened entry is a single-link regular file.</summary>
        /// <param name="info">Attributes and link count observed on the opened entry.</param>
        /// <returns>True for a single non-directory, non-device, non-reparse entry.</returns>
        private static bool IsStagingFile(Information info)
        { return (info.Attributes & (0x10 | 0x40 | 0x400)) == 0 && info.Links == 1; }

        /// <summary>Check which staging entry remains after a failure for the operation summary only.</summary>
        /// <param name="path">Local staging path with checked ancestors.</param>
        /// <param name="identity">Identity from actual file creation or the matching operation proof.</param>
        /// <returns>True only if the regular staging file with that identity is present. No ownership action is taken.</returns>
        public static bool HasStagingIdentity(string path, string identity)
        {
            if (Attributes(path) == -1) return false;
            Information info;
            using (Open(path, 0x80, 7, out info)) // READ_ATTRIBUTES; diagnosis does not constrain another writer.
                return IsStagingFile(info) && String.Equals(FormatIdentity(info), identity, StringComparison.Ordinal);
        }
        /// <summary>Unlink a single-link regular entry only while its open handle still identifies the expected bytes.</summary>
        /// <param name="path">A transaction-owned path whose ancestors have been validated.</param>
        /// <param name="expected">The lowercase SHA-256 from the applicable journal transition.</param>
        /// <remarks>The same exclusive handle identifies the file, verifies its single link and digest,
        /// and requests deletion on close. The calling transaction checks the destination after this method returns.</remarks>
        /// <exception cref="IOException">The handle identifies a reparse point or a file with multiple links,
        /// the digest differs from <paramref name="expected"/>, or reading the file fails.</exception>
        /// <exception cref="Win32Exception">Windows refused the open, metadata query or disposition on the guarded file.</exception>
        public static void DeleteMatching(string path, string expected)
        {
            DeleteMatching(path, expected, null);
        }

        /// <summary>Requests deletion of the verified journal image through the handle used to read it.</summary>
        /// <param name="path">Regular file under the transaction's validated parent directories.</param>
        /// <param name="expected">Lowercase SHA-256 of the published bytes that may be removed.</param>
        /// <param name="expectedIdentity">Volume and file index of the published locator, or null or empty
        /// when the applicable journal authorizes a single-link file by its exact digest.</param>
        /// <remarks>The handle excludes concurrent opens until the disposition request completes.
        /// The caller independently verifies the resulting directory entry after the handle closes.</remarks>
        /// <exception cref="IOException">The entry is redirected, has multiple links, differs from the required
        /// file identity or digest, or cannot be read.</exception>
        /// <exception cref="Win32Exception">Windows rejects the open, identity query or disposition request.</exception>
        public static void DeleteMatching(string path, string expected, string expectedIdentity)
        {
            using (var handle = Open(path, 0x80010000, 0)) // GENERIC_READ | DELETE, exclusive.
            using (var stream = new FileStream(handle, FileAccess.Read))
            using (var digest = System.Security.Cryptography.SHA256.Create())
            {
                string actualIdentity = Identity(stream, true);
                if (!String.IsNullOrEmpty(expectedIdentity) && !String.Equals(actualIdentity, expectedIdentity, StringComparison.Ordinal))
                    throw new IOException("PlayerDeleteIdentityDrift: " + path + " expected=" + expectedIdentity + " observed=" + actualIdentity);
                string actual = BitConverter.ToString(digest.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                if (!String.Equals(actual, expected, StringComparison.Ordinal))
                    throw new IOException("PlayerDeleteDrift: " + path + " expected=" + expected + " observed=" + actual);
                var disposition = new Disposition { Delete = 1 };
                if (!SetFileInformationByHandle(handle, 4, ref disposition, 1))
                    throw Error("PlayerDeleteMatching", path);
            }
        }

        /// <summary>Checks whether this token may create a file or directory without writing a probe.</summary>
        /// <param name="path">Existing parent directory that would receive the new entry.</param>
        /// <param name="createDirectory">True to probe permission to create a subdirectory; false to probe permission to create a file.</param>
        public static void ProbeDirectory(string path, bool createDirectory)
        {
            // Opening a directory with ADD_FILE / ADD_SUBDIRECTORY checks the
            // current token without creating a probe file or changing ACLs.
            using (Open(path, createDirectory ? 4u : 2u, 3)) { }
        }
        /// <summary>Checks one fixed removal destination under the root. Returns false for absence and, when requested, deletes the validated entry.</summary>
        /// <param name="root">Verified game installation root.</param>
        /// <param name="relative">Forward-slash relative destination from the fixed removal policy.</param>
        /// <param name="delete">True to unlink the verified entry; false to check the same access without deleting.</param>
        /// <returns>True for a verified existing file, or false when the target or a parent is absent.</returns>
        /// <exception cref="IOException">The relative path, leaf or parent cannot safely represent the listed file, or deletion failed readback.</exception>
        /// <exception cref="Win32Exception">A native open, information query or disposition operation failed.</exception>
        public static bool ListedFile(string root, string relative, bool delete)
        {
            if (Path.IsPathRooted(relative) || relative.IndexOf('\\') >= 0)
                throw new IOException("PlayerRemovalRelativePath: " + relative);
            foreach (string part in relative.Split('/'))
                if (part.Length == 0 || part == "." || part == "..")
                    throw new IOException("PlayerRemovalPathSegment: " + relative);
            string target = Path.GetFullPath(Path.Combine(root, relative));
            string prefix = Path.GetFullPath(root).TrimEnd('\\', '/') + "\\";
            if (!target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                throw new IOException("PlayerRemovalPathEscape: " + target);
            var leases = new List<SafeFileHandle>();
            try
            {
                string parent = Path.GetDirectoryName(target);
                string volumeRoot = Path.GetPathRoot(parent);
                string cursor = volumeRoot;
                // Lock each ancestor against rename/deletion. Open each link
                // object itself, inspect it, and refuse reparse points before
                // resolving the next component. No directory scan or recursion.
                leases.Add(Open(cursor, 0x80, 3));
                foreach (string part in parent.Substring(volumeRoot.Length).Split('\\'))
                {
                    if (part.Length == 0) continue;
                    cursor = Path.Combine(cursor, part);
                    long attributes = Attributes(cursor);
                    if (attributes == -1) return false;
                    if ((attributes & 0x400) != 0) throw new IOException("PlayerReparsePoint: " + cursor);
                    if ((attributes & 0x10) == 0) throw new IOException("PlayerRemovalParentNotDirectory: " + cursor);
                    leases.Add(Open(cursor, 0x80, 3));
                }
                // Check the leaf only after each ancestor has a live lease.
                long observed = Attributes(target);
                if (observed == -1) return false;
                if ((observed & 0x400) != 0) throw new IOException("PlayerReparsePoint: " + target);
                if ((observed & 0x10) != 0) throw new IOException("PlayerRemovalFileIsDirectory: " + target);
                using (var file = Open(target, 0x10000 | 0x80, 7)) // DELETE | READ_ATTRIBUTES
                {
                    Information info;
                    if (!GetFileInformationByHandle(file, out info)) throw Error("PlayerRemovalInformation", target);
                    if ((info.Attributes & (0x10 | 0x400)) != 0) throw new IOException("PlayerRemovalUnsafeObject: " + target);
                    if (delete)
                    {
                        // Deletes this opened directory entry, never its content
                        // target. Hard links need no content/ownership validation.
                        var data = new Disposition { Delete = 1 };
                        if (!SetFileInformationByHandle(file, 4, ref data, 1)) throw Error("PlayerDeleteListedFile", target);
                    }
                }
                if (delete && Attributes(target) != -1) throw new IOException("PlayerRemoveReadback: " + target);
                return true;
            }
            finally { for (int at = leases.Count - 1; at >= 0; --at) leases[at].Dispose(); }
        }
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
        /// <summary>Returns the volume/file identifier of a single-link transaction input.</summary>
        /// <param name="file">Already-open stream whose Windows handle identifies the transaction input.</param>
        /// <returns>Volume serial and file index as one ordinal hexadecimal identity.</returns>
        /// <exception cref="IOException">The requested single-link protection is not satisfied.</exception>
        /// <exception cref="Win32Exception">The kernel could not inspect the stream handle.</exception>
        public static string Identity(FileStream file)
        { return Identity(file, true); }
        /// <summary>Returns a stable handle identity and enforces single-link ownership when the operation requires it.</summary>
        /// <param name="file">Already-open stream whose Windows handle identifies the transaction input.</param>
        /// <param name="requireSingleLink">Require one link for a file that will be changed; shared read-only observation may allow multiple links.</param>
        /// <returns>Volume serial and file index as one ordinal hexadecimal identity.</returns>
        /// <exception cref="IOException">The requested single-link protection is not satisfied.</exception>
        /// <exception cref="Win32Exception">The kernel could not inspect the stream handle.</exception>
        public static string Identity(FileStream file, bool requireSingleLink)
        {
            Information info; if (!GetFileInformationByHandle(file.SafeFileHandle, out info)) throw Error("PlayerFileIdentity", file.Name);
            if (requireSingleLink && info.Links != 1) throw new IOException("PlayerHardLinkRefused:path=" + file.Name + " expectedLinks=1 observedLinks=" + info.Links);
            return FormatIdentity(info);
        }
        /// <summary>Format a volume serial and file index identically for journal creation, publication and readback.</summary>
        /// <param name="info">Metadata read from the specific file handle being identified.</param>
        /// <returns>The stable lowercase volume and file index used by player transactions.</returns>
        private static string FormatIdentity(Information info)
        {
            return info.Volume.ToString("x8") + ":" + info.IndexHigh.ToString("x8") + info.IndexLow.ToString("x8");
        }
    }
}
