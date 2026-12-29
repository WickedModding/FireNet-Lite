using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

namespace UltrakillFullMP.Core
{
    public static class PlatformDetector
    {
        public static bool IsLinux { get; private set; }
        public static bool IsWindows { get; private set; }
        public static bool IsWine { get; private set; }
        public static string PlatformName { get; private set; } = "Windows";

        private static bool _detected;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr GetModuleHandleW(string lpModuleName);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr hModule, string procName);

        public static void DetectAndLog()
        {
            if (!_detected)
            {
                _detected = true;

                bool nativeLinux =
                    Application.platform == RuntimePlatform.LinuxPlayer ||
                    Application.platform == RuntimePlatform.LinuxEditor ||
                    Environment.OSVersion.Platform == PlatformID.Unix ||
                    Path.DirectorySeparatorChar == '/';

                bool wineDetected = false;
                if (!nativeLinux)
                {
                    try
                    {
                        IntPtr ntdll = GetModuleHandleW("ntdll.dll");
                        if (ntdll != IntPtr.Zero && GetProcAddress(ntdll, "wine_get_version") != IntPtr.Zero)
                        {
                            wineDetected = true;
                        }
                    }
                    catch { }

                    if (!wineDetected)
                    {
                        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WINEPREFIX")) ||
                            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WINEFSYNC")) ||
                            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("STEAM_COMPAT_DATA_PATH")))
                        {
                            wineDetected = true;
                        }
                    }
                }

                IsWine = wineDetected;
                IsLinux = nativeLinux || wineDetected;
                IsWindows = !IsLinux;
                PlatformName = IsLinux ? "Linux" : "Windows";
            }

            Plugin.Log?.LogInfo($"[Platform] {PlatformName}");
        }
    }
}
