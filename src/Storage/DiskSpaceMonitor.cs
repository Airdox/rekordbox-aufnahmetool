using System;
using System.IO;
using DjStudio.Core.Common;

namespace DjStudio.Core.Storage
{
    public sealed class DiskSpaceInfo
    {
        public ulong FreeBytesAvailable { get; }
        public ulong TotalBytes { get; }
        public ulong TotalFreeBytes { get; }

        public double FreeGigabytes => (double)FreeBytesAvailable / (1024 * 1024 * 1024);
        public double TotalGigabytes => (double)TotalBytes / (1024 * 1024 * 1024);
        public double FreePercentage => TotalBytes == 0 ? 0 : ((double)FreeBytesAvailable / TotalBytes) * 100.0;

        public DiskSpaceInfo(ulong freeToCaller, ulong total, ulong totalFree)
        {
            FreeBytesAvailable = freeToCaller;
            TotalBytes = total;
            TotalFreeBytes = totalFree;
        }
    }

    public static class DiskSpaceMonitor
    {
        public static DiskSpaceInfo Check(string directoryPath)
        {
            if (string.IsNullOrWhiteSpace(directoryPath))
            {
                directoryPath = Directory.GetCurrentDirectory();
            }

            string fullPath = Path.GetFullPath(directoryPath);
            string root = Path.GetPathRoot(fullPath);

            if (!NativeMethods.GetDiskFreeSpaceExW(root, out ulong freeCaller, out ulong total, out ulong totalFree))
            {
                var drive = new DriveInfo(root);
                return new DiskSpaceInfo((ulong)drive.AvailableFreeSpace, (ulong)drive.TotalSize, (ulong)drive.TotalFreeSpace);
            }

            return new DiskSpaceInfo(freeCaller, total, totalFree);
        }

        public static bool HasSufficientSpace(string directoryPath, double requiredGigabytes = 2.0)
        {
            var info = Check(directoryPath);
            return info.FreeGigabytes >= requiredGigabytes;
        }
    }
}
