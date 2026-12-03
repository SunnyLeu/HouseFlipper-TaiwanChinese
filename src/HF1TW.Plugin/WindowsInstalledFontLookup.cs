using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace HF1TW.Plugin
{
    /// <summary>A read-only observation of one user- or machine-scoped installed font registration.</summary>
    internal sealed class InstalledRegistryFont
    {
        /// <summary>Source registry hive label, registered family name and observed filename or absolute path.</summary>
        internal readonly string Scope, Name, Path;
        /// <summary>Records the hive, display name and value of an installed-font registry entry.</summary>
        /// <param name="scope">User or machine registration scope that determines path resolution.</param>
        /// <param name="name">Display name recorded under the Windows font registration key.</param>
        /// <param name="path">Filename or absolute path stored in the observed registration.</param>
        internal InstalledRegistryFont(string scope, string name, string path) { Scope = scope; Name = name; Path = path; }
    }
    /// <summary>Finds installed local sources through Windows registration and verifies family/face identity in the actual file.</summary>
    internal static class WindowsInstalledFontLookup
    {
        // Resolve only an OS installation record. No reference-folder or filename guessing.
        /// <summary>Resolves a requested family/style against installed face metadata, supporting both user and machine registrations.</summary>
        /// <param name="family">Native family name selected for the local registry and SFNT lookup.</param>
        /// <param name="style">Requested native style in the installed collection.</param>
        /// <param name="entries">Optional registry observations; null reads the supported installed-font registry keys.</param>
        /// <param name="userFonts">Optional per-user font directory used to resolve user registrations.</param>
        /// <param name="machineFonts">Optional machine font directory used to resolve system registrations.</param>
        /// <returns>Verified installed file and collection face, or null when no matching registration exists.</returns>
        /// <remarks>The registration name and filename identify candidates. Family/style/face validation is made against the actual file; installation records and system fonts remain read-only.</remarks>
        /// <exception cref="MissingRegisteredFontFilesException">Every matching candidate was located, but its file or directory was missing.</exception>
        /// <exception cref="System.AggregateException">No candidate supplied the requested face and at least one failed path resolution, access, reading or face validation for another reason.</exception>
        internal static InstalledFontLocation? Find(string family, string style, IEnumerable<InstalledRegistryFont>? entries = null, string? userFonts = null, string? machineFonts = null)
        {
            var definition = FontSourceCatalog.All.FirstOrDefault(source => source.Families.Contains(family, StringComparer.Ordinal));
            string[] installedFiles = definition == null ? Array.Empty<string>() : new[] { definition.File(style == "Bold" || style == "B" ? TaiwanFontWeight.Bold : style == "Light" || style == "L" ? TaiwanFontWeight.Light : TaiwanFontWeight.Regular) };
            var failures = new List<Exception>();
            bool allLocatedFilesMissing = true;
            foreach (var entry in entries ?? Entries())
            {
                string name = entry.Name;
                foreach (string suffix in new[] { " (TrueType)", " (OpenType)" })
                    if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - suffix.Length);
                // Localized registry display names are not the SFNT family. A known
                // filename only selects an OS installation record for exact face validation.
                if (!name.Split(new[] { " & " }, StringSplitOptions.None).Any(part => part.Equals(family, StringComparison.OrdinalIgnoreCase) || part.Equals(family + " " + style, StringComparison.OrdinalIgnoreCase)) &&
                    !installedFiles.Any(file => file.Length > 0 && Path.GetFileName(entry.Path).Equals(file, StringComparison.OrdinalIgnoreCase))) continue;
                string path = entry.Path;
                bool located = false;
                try
                {
                    path = ResolvePath(entry, userFonts, machineFonts);
                    located = true;
                    // Throw the actual OS error on missing or unreadable paths; Exists cannot distinguish them.
                    if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new IOException("FontSourceRegistryReparsePoint:" + path);
                    byte[] bytes;
                    using (var stream = File.OpenRead(path))
                    {
                        long length = stream.Length;
                        if (length <= 0 || length > FontTextPolicy.FontByteBudget)
                            throw new InvalidDataException("FontSourceRegistryByteBudgetOrEmpty: path=" + path + " length=" + length + " limit=" + FontTextPolicy.FontByteBudget);
                        bytes = new byte[checked((int)length)];
                        int actual = 0;
                        while (actual < bytes.Length)
                        {
                            int received = stream.Read(bytes, actual, bytes.Length - actual);
                            if (received == 0) throw new EndOfStreamException("Registered font read incomplete: path=" + path + " expected=" + length + " read=" + actual);
                            actual += received;
                        }
                    }
                    int count = SfntFace.FaceCount(bytes);
                    if (count < 1 || (long)count * 4 > bytes.LongLength) throw new InvalidDataException("FontSourceRegistryFaceCount:" + path);
                    var observed = new List<string>();
                    for (int index = 0; index < count; ++index)
                    {
                        var face = new SfntFace(bytes, index);
                        observed.Add("face" + index + ":" + face.Family + "/" + face.Style + "/" + face.Weight + ";legacy=" + face.LegacyFamily + "/" + face.LegacyStyle);
                        if ((face.Family == family || face.LegacyFamily == family) && (face.Style == style || face.LegacyStyle == style))
                            return new InstalledFontLocation(path, index, "WindowsRegistry" + entry.Scope + "AfterFontEngineLookupMiss");
                    }
                    var error = new InvalidDataException("FontSourceInstalledFaceUnresolved");
                    error.Data["source.path"] = path; error.Data["source.scope"] = entry.Scope; error.Data["expected"] = family + "/" + style;
                    error.Data["observed"] = string.Join("|", observed); throw error;
                }
                catch (Exception error)
                {
                    error.Data["source.path"] = path; error.Data["source.scope"] = entry.Scope; error.Data["source.registryName"] = entry.Name;
                    error.Data["expected"] = family + "/" + style; error.Data["requested.style"] = style;
                    error.Data["source.registryValue"] = entry.Path; error.Data["source.pathResolved"] = located; error.Data["outcome"] = "Candidate rejected; continue checking registrations";
                    if (error is FileNotFoundException missing) error.Data["FileName"] = missing.FileName;
                    if (!located || !(error is FileNotFoundException || error is DirectoryNotFoundException)) allLocatedFilesMissing = false;
                    failures.Add(error);
                    HF1TW.Core.DebugSafeException.ReportLocal(error, "FontSource.InstallationRecord");
                }
            }
            if (failures.Count > 0)
            {
                string message = "FontSourceInstalledRecordsUnusable family=" + family + " style=" + style;
                if (allLocatedFilesMissing) throw new MissingRegisteredFontFilesException(message, failures);
                throw new AggregateException(message, failures);
            }
            return null;
        }
        /// <summary>Resolves a relative registered filename only within the corresponding installed font directory.</summary>
        /// <param name="entry">One installed-font registration with its scope and raw path.</param>
        /// <param name="userFonts">Optional per-user font directory used to resolve user registrations.</param>
        /// <param name="machineFonts">Optional machine font directory used to resolve system registrations.</param>
        /// <returns>Full filename resolved from the actual registration and its applicable font directory.</returns>
        /// <exception cref="System.IO.InvalidDataException">A relative filename escapes its installation directory or uses an unknown scope.</exception>
        internal static string ResolvePath(InstalledRegistryFont entry, string? userFonts = null, string? machineFonts = null)
        {
            if (Path.IsPathRooted(entry.Path)) return Path.GetFullPath(entry.Path);
            string directory = entry.Scope == "User" ? userFonts ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Fonts") :
                entry.Scope == "Machine" ? machineFonts ?? Environment.GetFolderPath(Environment.SpecialFolder.Fonts) : throw new InvalidDataException("FontRegistryUnknownScope:" + entry.Scope);
            string root = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string path = Path.GetFullPath(Path.Combine(root, entry.Path));
            if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("FontRegistryRelativePathEscapesInstallationDirectory:" + entry.Path);
            return path;
        }
        /// <summary>Enumerates the supported local font registry keys without creating or changing any registration.</summary>
        /// <returns>Local per-user and machine font registrations with their scope and raw path.</returns>
        private static IEnumerable<InstalledRegistryFont> Entries()
        {
            var type = typeof(object).Assembly.GetType("Microsoft.Win32.Registry", false) ?? Type.GetType("Microsoft.Win32.Registry, Microsoft.Win32.Registry", false)
                ?? throw new PlatformNotSupportedException("FontInstalledRegistryApiUnavailable");
            foreach (string scope in new[] { "CurrentUser", "LocalMachine" })
            {
                object root = type.GetField(scope, BindingFlags.Public | BindingFlags.Static)?.GetValue(null) ?? throw new MissingFieldException(type.FullName, scope);
                var open = root.GetType().GetMethod("OpenSubKey", new[] { typeof(string), typeof(bool) }) ?? throw new MissingMethodException("Registry.OpenSubKey");
                object? key = open.Invoke(root, new object[] { @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts", false });
                if (key == null) continue;
                try
                {
                    var names = (string[])key.GetType().GetMethod("GetValueNames", Type.EmptyTypes)!.Invoke(key, null)!;
                    var value = key.GetType().GetMethod("GetValue", new[] { typeof(string) })!;
                    foreach (string name in names)
                        if (value.Invoke(key, new object[] { name }) is string path) yield return new InstalledRegistryFont(scope == "CurrentUser" ? "User" : "Machine", name, path);
                }
                finally { ((IDisposable)key).Dispose(); }
            }
        }
    }
}
