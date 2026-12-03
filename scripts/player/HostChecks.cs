// Read-only loader inspection, shared by the engineering and Windows PowerShell 5.1 player tools.
using System;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace HF1TW.Player
{
    /// <summary>Checks existing host files without mapping a DLL or invoking any of its code.</summary>
    public static class InstalledLoader
    {
        /// <summary>Use the same Unicode Windows profile reader as the supported Doorstop implementation.</summary>
        /// <param name="section">INI section whose setting is requested.</param>
        /// <param name="key">Setting name passed to the Windows profile reader.</param>
        /// <param name="fallback">Value returned by Windows for an omitted setting.</param>
        /// <param name="buffer">Receives the decoded setting as interpreted by Windows.</param>
        /// <param name="size">Capacity of the destination in wide characters, including its terminator.</param>
        /// <param name="path">Full path of the selected installation's INI file.</param>
        /// <returns>Number of wide characters copied, excluding the terminator.</returns>
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern uint GetPrivateProfileStringW(string section, string key, string fallback,
            StringBuilder buffer, uint size, string path);

        /// <summary>Normalize the target path through the API used by Doorstop's Windows get_full_path.</summary>
        /// <param name="path">Absolute target constructed against the selected game directory.</param>
        /// <param name="size">Destination capacity in wide characters, or zero to query required space.</param>
        /// <param name="buffer">Receives the normalized path; null for the initial size query.</param>
        /// <param name="filePart">Unused pointer to the file-name component.</param>
        /// <returns>Required capacity for a size query, characters written on success, or zero on error.</returns>
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern uint GetFullPathNameW(string path, uint size, StringBuilder buffer, IntPtr filePart);

        /// <summary>Read the alternate path Windows has assigned to an existing protected file.</summary>
        /// <param name="path">Absolute path of the known preloader.</param>
        /// <param name="buffer">Destination for its actual short spelling.</param>
        /// <param name="capacity">Destination capacity including the terminator.</param>
        /// <returns>Characters copied, required capacity, or zero when the Windows call fails.</returns>
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern uint GetShortPathNameW(string path, StringBuilder buffer, uint capacity);

        /// <summary>Expand any short components already present in the protected installation path.</summary>
        /// <param name="path">Absolute path of the known preloader.</param>
        /// <param name="buffer">Destination for its long spelling.</param>
        /// <param name="capacity">Destination capacity including the terminator.</param>
        /// <returns>Characters copied, required capacity, or zero when the Windows call fails.</returns>
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern uint GetLongPathNameW(string path, StringBuilder buffer, uint capacity);

        /// <summary>Read one Windows spelling from the trusted path, never from an unchecked redirected target.</summary>
        /// <param name="expected">Protected local preloader path with its ancestors already checked.</param>
        /// <param name="shortForm">True to obtain the assigned short components; false for their long forms.</param>
        /// <returns>The exact spelling reported by Windows, which can be unchanged on volumes without short names.</returns>
        /// <exception cref="Win32Exception">Windows could not resolve the protected entry name.</exception>
        private static string ExistingName(string expected, bool shortForm)
        {
            int capacity = Math.Max(261, expected.Length + 1);
            while (true)
            {
                var buffer = new StringBuilder(capacity);
                uint count = shortForm ? GetShortPathNameW(expected, buffer, (uint)capacity) : GetLongPathNameW(expected, buffer, (uint)capacity);
                if (count == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
                if (count < capacity) return buffer.ToString();
                capacity = checked((int)count);
            }
        }

        /// <summary>Accept only components actually belonging to the protected entry, in long or Windows-assigned short form.</summary>
        /// <param name="expected">Protected local path checked by the installation guard.</param>
        /// <param name="resolved">Configured absolute path normalized by Doorstop's Windows API.</param>
        /// <returns>True when every component names its corresponding protected component; actual file identity is checked separately.</returns>
        /// <remarks>Queries only the protected path. A safe mix of long and short components is allowed.
        /// An unrelated hard link or another tree cannot acquire authorization through a common digest or file index.</remarks>
        public static bool IsProtectedSpelling(string expected, string resolved)
        {
            if (string.Equals(expected, resolved, StringComparison.OrdinalIgnoreCase)) return true;
            string[] protectedParts = expected.Split('\\');
            string[] requested = resolved.Split('\\');
            if (requested.Length != protectedParts.Length || !string.Equals(protectedParts[0], requested[0], StringComparison.OrdinalIgnoreCase)) return false;
            string[] shortParts = ExistingName(expected, true).Split('\\');
            string[] longParts = ExistingName(expected, false).Split('\\');
            if (shortParts.Length != requested.Length || longParts.Length != requested.Length) return false;
            for (int i = 1; i < requested.Length; i++)
            {
                if (!string.Equals(requested[i], longParts[i], StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(requested[i], shortParts[i], StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }

        /// <summary>Read the effective INI string; grow the buffer when Windows reports truncation.</summary>
        /// <param name="path">Existing Doorstop configuration file.</param>
        /// <param name="key">General-section key selected by the upstream reader.</param>
        /// <param name="fallback">Doorstop default for an omitted key.</param>
        /// <param name="capacity">Initial Windows API buffer capacity in characters.</param>
        /// <param name="grow">Whether to enlarge a truncated buffer, as for the variable-length target path.</param>
        /// <returns>Effective Windows profile value, including any applicable upstream default.</returns>
        private static string Profile(string path, string key, string fallback, int capacity, bool grow)
        {
            while (true)
            {
                var buffer = new StringBuilder(capacity);
                uint count = GetPrivateProfileStringW("General", key, fallback, buffer, (uint)capacity, path);
                if (!grow || count != capacity - 1) return buffer.ToString();
                capacity = checked(capacity * 2);
            }
        }

        /// <summary>Check Doorstop's enabled switch and resolve its selected path from the game directory.</summary>
        /// <remarks>The upstream entry sets the working directory to the game executable's directory
        /// before opening this INI. Manifest path and alias checks guard the actual preloader separately.</remarks>
        /// <param name="path">Full path of the selected game's doorstop_config.ini.</param>
        /// <param name="enabled">Effective Windows profile value for the enable switch, for diagnostics at the ownership boundary.</param>
        /// <param name="target">Effective target_assembly text before Windows path resolution.</param>
        /// <returns>The normalized target for the caller's protected-name, reparse and same-file checks.</returns>
        /// <exception cref="InvalidDataException">The observed enabled setting disables Doorstop.</exception>
        /// <exception cref="ArgumentException">The configured target cannot be resolved against this game directory.</exception>
        /// <exception cref="Win32Exception">Windows could not resolve the configured target; its error code and profile context are retained.</exception>
        public static string ValidateProfile(string path, out string enabled, out string target)
        {
            enabled = Profile(path, "enabled", "true", 256, false);
            target = Profile(path, "target_assembly", "Doorstop.dll", 261, true);
            string root = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.Equals(enabled, "true", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Doorstop is disabled: path=" + path + " enabled=" + enabled + " target=" + target);

            string resolved;
            try
            {
                // The selected game directory supplies the working directory on its own drive.
                // On another drive, a drive-relative path cannot identify this protected target.
                string value = target.Replace('/', '\\');
                if (value.Length >= 2 && value[1] == ':' && (value.Length == 2 || value[2] != '\\'))
                {
                    if (!root.StartsWith(value.Substring(0, 2), StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException("Drive-relative target belongs to a different game volume.");
                    value = value.Substring(2);
                }
                if (value.StartsWith("\\", StringComparison.Ordinal) && !value.StartsWith("\\\\", StringComparison.Ordinal))
                    value = Path.Combine(Path.GetPathRoot(root), value.TrimStart('\\'));
                string absolute = Path.Combine(root, value);
                uint size = GetFullPathNameW(absolute, 0, null, IntPtr.Zero);
                if (size == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
                var buffer = new StringBuilder(checked((int)size));
                uint written = GetFullPathNameW(absolute, size, buffer, IntPtr.Zero);
                if (written == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
                if (written >= size) throw new IOException("Doorstop path readback exceeded its buffer: capacity=" + size + " required=" + written);
                resolved = buffer.ToString();
            }
            catch (Exception error)
            {
                error.Data["profilePath"] = path;
                error.Data["target_assembly"] = target;
                error.Data["gameDirectory"] = root;
                throw;
            }
            return resolved;
        }

        /// <summary>Create a refusal at the exact file field that failed verification.</summary>
        /// <param name="path">Existing native DLL being inspected.</param>
        /// <param name="field">Header or section field that is structurally invalid.</param>
        /// <param name="expected">Allowed value or bounds derived from the file.</param>
        /// <param name="observed">Actual numeric value at that field.</param>
        /// <returns>A format error carrying the path, field, expected bounds and observation.</returns>
        private static InvalidDataException Invalid(string path, string field, string expected, long observed)
        {
            return new InvalidDataException("Invalid Windows loader: path=" + path + " field=" + field +
                " expected=" + expected + " observed=" + observed.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>Verify a PE32+ executable DLL's complete headers, section table and backed section ranges.</summary>
        /// <remarks>Only structure is checked. The loader's version, complete file hash and future
        /// API behavior are independent of these structural bounds.</remarks>
        /// <param name="path">Path to the borrowed winhttp.dll, opened only for reading.</param>
        /// <exception cref="InvalidDataException">The image is not a structurally complete x64 PE32+ DLL with file-backed section data.</exception>
        /// <exception cref="IOException">The file could not be opened or its bytes could not be read.</exception>
        public static void ValidateImage(string path)
        {
            using (var stream = File.OpenRead(path))
            using (var reader = new BinaryReader(stream))
            {
                long length = stream.Length;
                if (length < 64) throw Invalid(path, "DOS header length", "at least 64", length);
                ushort magic = reader.ReadUInt16();
                if (magic != 0x5a4d) throw Invalid(path, "DOS magic", "MZ", magic);
                stream.Position = 0x3c;
                long pe = reader.ReadInt32();
                if (pe < 64 || pe > length - 24) throw Invalid(path, "PE header offset", "complete COFF header inside length " + length, pe);
                stream.Position = pe;
                uint signature = reader.ReadUInt32();
                if (signature != 0x4550) throw Invalid(path, "PE signature", "PE", signature);
                ushort machine = reader.ReadUInt16();
                if (machine != 0x8664) throw Invalid(path, "machine", "AMD64", machine);
                ushort sections = reader.ReadUInt16();
                if (sections == 0 || sections > 96) throw Invalid(path, "section count", "1 through 96", sections);
                stream.Position = pe + 20;
                ushort optionalSize = reader.ReadUInt16();
                ushort flags = reader.ReadUInt16();
                if ((flags & 0x2002) != 0x2002) throw Invalid(path, "COFF characteristics", "executable image and DLL flags", flags);

                // PE32+ has 112 fixed optional-header bytes before its data-directory array.
                long optional = stream.Position;
                long table = optional + optionalSize;
                long tableEnd = table + 40L * sections;
                if (optionalSize < 112 || table > length) throw Invalid(path, "optional header length", "PE32+ header within file length " + length, optionalSize);
                if (tableEnd > length) throw Invalid(path, "section table end", "at most " + length, tableEnd);
                magic = reader.ReadUInt16();
                if (magic != 0x20b) throw Invalid(path, "optional header magic", "PE32+", magic);
                stream.Position = optional + 56;
                uint imageSize = reader.ReadUInt32();
                uint headersSize = reader.ReadUInt32();
                if (headersSize < tableEnd || headersSize > length || headersSize > imageSize)
                    throw Invalid(path, "SizeOfHeaders", "contains table ending at " + tableEnd + ", within file " + length + " and image " + imageSize, headersSize);
                stream.Position = optional + 108;
                uint directories = reader.ReadUInt32();
                if (112L + 8L * directories > optionalSize) throw Invalid(path, "directory count", "fits optional header size " + optionalSize, directories);
                bool hasFileData = false;
                for (int i = 0; i < sections; i++)
                {
                    // Offsets are promoted to 64 bits before addition; an uninitialized section
                    // can legally occupy virtual address space without any bytes in the file.
                    stream.Position = table + i * 40L + 8;
                    uint virtualSize = reader.ReadUInt32();
                    long address = reader.ReadUInt32();
                    uint rawSize = reader.ReadUInt32();
                    long start = reader.ReadUInt32();
                    if (rawSize != 0 && (start < headersSize || start + rawSize > length))
                        throw Invalid(path, "section[" + i + "].rawOffset", "data of length " + rawSize + " between " + headersSize + " and " + length, start);
                    if (address + Math.Max(virtualSize, rawSize) > imageSize)
                        throw Invalid(path, "section[" + i + "].virtualAddress", "extent fits image size " + imageSize, address);
                    hasFileData |= rawSize != 0;
                }
                if (!hasFileData) throw Invalid(path, "section data", "a native loader with file-backed sections", 0);
            }
        }
    }
}
