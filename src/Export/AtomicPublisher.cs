using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using DjStudio.Core.Common;

namespace DjStudio.Core.Export
{
    public static class AtomicPublisher
    {
        public static void Publish(string stagingPath, string destinationPath)
        {
            if (string.IsNullOrWhiteSpace(stagingPath)) throw new ArgumentNullException(nameof(stagingPath));
            if (string.IsNullOrWhiteSpace(destinationPath)) throw new ArgumentNullException(nameof(destinationPath));

            string fullStaging = Path.GetFullPath(stagingPath);
            string fullDest = Path.GetFullPath(destinationPath);

            if (!File.Exists(fullStaging))
            {
                throw new FileNotFoundException($"Staged file not found: {fullStaging}");
            }

            if (File.Exists(fullDest))
            {
                throw new IOException($"Target file already exists (collision protection): {fullDest}");
            }

            string destDir = Path.GetDirectoryName(fullDest);
            if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
            {
                Directory.CreateDirectory(destDir);
            }

            // Flush staging file buffers
            using (var fs = new FileStream(fullStaging, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
            {
                NativeMethods.FlushFileBuffers(fs.SafeFileHandle.DangerousGetHandle());
            }

            // Atomic move without replace (MOVEFILE_WRITE_THROUGH)
            bool success = NativeMethods.MoveFileExW(fullStaging, fullDest, NativeMethods.MOVEFILE_WRITE_THROUGH);
            if (!success)
            {
                int error = Marshal.GetLastWin32Error();
                throw new Win32Exception(error, $"Atomic move failed from '{fullStaging}' to '{fullDest}' with error code {error}.");
            }
        }
    }
}
