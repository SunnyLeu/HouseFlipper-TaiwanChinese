using System;
using System.Security.Cryptography;
using System.Text;

namespace HF1TW.Core
{
    /// <summary>Computes content identity without interpreting game or translation data.</summary>
    public static class Fingerprint
    {
        /// <summary>Return lower-case SHA-256 of the supplied bytes.</summary>
        /// <param name="value">Exact payload whose byte identity is required.</param>
        /// <returns>Lowercase hexadecimal SHA-256 of the payload.</returns>
        public static string Bytes(byte[] value) { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(value)).Replace("-", "").ToLowerInvariant(); }
        /// <summary>Hash the UTF-8 encoding without normalizing the string.</summary>
        /// <param name="value">Text to encode as UTF-8 for content identification.</param>
        /// <returns>Lowercase hexadecimal digest of the encoded text.</returns>
        public static string Text(string value) => Bytes(Encoding.UTF8.GetBytes(value));
        /// <summary>Stream a file into SHA-256 and release its handle even if reading fails.</summary>
        /// <param name="path">Local file to open for sequential reading.</param>
        /// <returns>Lowercase hexadecimal digest of all bytes read from the file.</returns>
        /// <exception cref="System.IO.IOException">The file could not be opened or read. The native file-system cause propagates.</exception>
        public static string File(string path) { using (var stream = System.IO.File.OpenRead(path)) using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant(); }
    }
}
