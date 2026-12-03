using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

/// <summary>Windows-only name observation for an isolated, newly created preloader fixture.</summary>
public static class ShortNameFixture
{
    /// <summary>Read Windows' actual short representation of the existing fixture path.</summary>
    /// <param name="path">Full path to the test file.</param>
    /// <param name="buffer">Buffer receiving the name supplied by Windows.</param>
    /// <param name="capacity">Buffer size including space for the terminator.</param>
    /// <returns>Characters copied, required capacity, or zero on error.</returns>
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern uint GetShortPathNameW(string path, StringBuilder buffer, uint capacity);

    /// <summary>Open the existing fixture itself with the access required for a per-file short name.</summary>
    /// <param name="path">Private fixture entry to open.</param>
    /// <param name="access">Native access mask including DELETE.</param>
    /// <param name="share">Sharing mode, zero for the temporary exclusive observation.</param>
    /// <param name="security">Null selects the default security attributes.</param>
    /// <param name="creation">OPEN_EXISTING prevents creation by this call.</param>
    /// <param name="flags">Backup semantics and open-reparse-point flags.</param>
    /// <param name="template">Unused template handle.</param>
    /// <returns>Owned handle, or an invalid handle with the original Win32 error.</returns>
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    /// <summary>Ask the filesystem to assign an actual alternate name to this single file.</summary>
    /// <param name="handle">Exclusive handle to the newly created fixture file.</param>
    /// <param name="shortName">Requested alternate name in the same directory.</param>
    /// <returns>True when Windows accepts the registration; otherwise inspect its native error.</returns>
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool SetFileShortNameW(SafeFileHandle handle, string shortName);

    /// <summary>Obtain the filesystem's spelling independently of the production admission code.</summary>
    /// <param name="path">Existing fixture path.</param>
    /// <returns>Actual name of the entry, possibly identical to its long spelling.</returns>
    /// <exception cref="Win32Exception">Windows could not read the file's name.</exception>
    public static string Read(string path)
    {
        int capacity = Math.Max(261, path.Length + 1);
        while (true)
        {
            var buffer = new StringBuilder(capacity);
            uint n = GetShortPathNameW(path, buffer, (uint)capacity);
            if (n == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
            if (n < capacity) return buffer.ToString();
            capacity = checked((int)n);
        }
    }

    /// <summary>Request an alternate name on a privately owned regular test file; no volume or process privileges are changed.</summary>
    /// <param name="path">Single fixture preloader whose ownership and local ancestry the caller verified.</param>
    /// <exception cref="InvalidDataException">The entry is linked, a directory, or not the prepared preloader.</exception>
    /// <exception cref="Win32Exception">The current token or filesystem does not support this per-file request.</exception>
    public static void Register(string path)
    {
        if (Path.GetFileName(path) != "BepInEx.Preloader.dll" || (File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new InvalidDataException("Expected an ordinary new preloader fixture: " + path);
        using (var h = CreateFileW(path, 0x10080, 0, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero))
        {
            if (h.IsInvalid || !SetFileShortNameW(h, "HFPROBE.DLL")) throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }
}
