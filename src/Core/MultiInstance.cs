using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace UltrakillFullMP.Core
{
    public static class InstanceIsolation
    {
        public static string OverridePrefsDir;
        public static string OverrideSavesDir;
        public static bool ForceNoSteam;
        public static bool IsSecondaryProcess;
        public static int? SessionDifficultyOverride;

        private static string _resolvedPrefsDir;
        private static string _resolvedSavesDir;
        private static bool _prefsInitialized;
        private static bool _savesInitialized;

        public static void DetectMultiProcess()
        {
            try
            {
                Process[] procs = Process.GetProcessesByName("ULTRAKILL");
                IsSecondaryProcess = procs.Length > 1;
            }
            catch
            {
                IsSecondaryProcess = false;
            }
        }

        public static string GetIsolatedPrefsPath()
        {
            if (_prefsInitialized && !string.IsNullOrEmpty(_resolvedPrefsDir))
                return _resolvedPrefsDir;

            _prefsInitialized = true;
            string defaultDir = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Preferences");

            if (!string.IsNullOrEmpty(OverridePrefsDir))
            {
                _resolvedPrefsDir = OverridePrefsDir;
                EnsureCopiedPrefs(defaultDir, _resolvedPrefsDir);
                return _resolvedPrefsDir;
            }

            // Probe whether Preferences/Prefs.json is locked by another ULTRAKILL window.
            if (IsSecondaryProcess || IsFileLocked(Path.Combine(defaultDir, "Prefs.json")) || IsFileLocked(Path.Combine(defaultDir, "LocalPrefs.json")))
            {
                string tmp = Path.Combine(Path.GetTempPath(), "UltrakillFullMP_Prefs_" + Process.GetCurrentProcess().Id);
                _resolvedPrefsDir = tmp;
                EnsureCopiedPrefs(defaultDir, _resolvedPrefsDir);
                Plugin.Log?.LogInfo($"[Isolation] Using isolated PrefsPath: {_resolvedPrefsDir}");
                return _resolvedPrefsDir;
            }

            _resolvedPrefsDir = defaultDir;
            return _resolvedPrefsDir;
        }

        public static string GetIsolatedSavesPath()
        {
            if (_savesInitialized && !string.IsNullOrEmpty(_resolvedSavesDir))
                return _resolvedSavesDir;

            _savesInitialized = true;
            string defaultDir = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Saves");
            if (!string.IsNullOrEmpty(OverrideSavesDir))
            {
                _resolvedSavesDir = OverrideSavesDir;
                CopyDirectoryOnce(defaultDir, _resolvedSavesDir);
                Plugin.Log?.LogInfo($"[Isolation] Using isolated BaseSavePath: {_resolvedSavesDir}");
                return _resolvedSavesDir;
            }
            _resolvedSavesDir = defaultDir;
            return _resolvedSavesDir;
        }

        private static bool IsFileLocked(string path)
        {
            if (!File.Exists(path)) return false;
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    return false;
                }
            }
            catch (IOException)
            {
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void EnsureCopiedPrefs(string srcDir, string dstDir)
        {
            try
            {
                Directory.CreateDirectory(dstDir);
                string[] files = { "Prefs.json", "LocalPrefs.json", "Playlist.json" };
                for (int i = 0; i < files.Length; i++)
                {
                    string src = Path.Combine(srcDir, files[i]);
                    string dst = Path.Combine(dstDir, files[i]);
                    if (File.Exists(src) && !File.Exists(dst))
                    {
                        try
                        {
                            using (FileStream inFs = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                            using (FileStream outFs = new FileStream(dst, FileMode.Create, FileAccess.Write, FileShare.None))
                            {
                                inFs.CopyTo(outFs);
                            }
                        }
                        catch
                        {
                            // Fallback: leave absent so PrefsManager writes clean defaults.
                        }
                    }
                }
            }
            catch { }
        }

        private static void CopyDirectoryOnce(string srcDir, string dstDir)
        {
            try
            {
                if (Directory.Exists(dstDir) && Directory.GetFiles(dstDir, "*", SearchOption.AllDirectories).Length > 0)
                    return;
                Directory.CreateDirectory(dstDir);
                if (!Directory.Exists(srcDir)) return;
                foreach (string dir in Directory.GetDirectories(srcDir, "*", SearchOption.AllDirectories))
                {
                    string rel = dir.Substring(srcDir.Length).TrimStart('\\', '/');
                    Directory.CreateDirectory(Path.Combine(dstDir, rel));
                }
                foreach (string file in Directory.GetFiles(srcDir, "*", SearchOption.AllDirectories))
                {
                    string rel = file.Substring(srcDir.Length).TrimStart('\\', '/');
                    string target = Path.Combine(dstDir, rel);
                    if (File.Exists(target)) continue;
                    try
                    {
                        using (FileStream inFs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        using (FileStream outFs = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None))
                        {
                            inFs.CopyTo(outFs);
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }
    }

    [HarmonyPatch(typeof(PrefsManager), nameof(PrefsManager.PrefsPath), MethodType.Getter)]
    internal static class Patch_PrefsManager_PrefsPath
    {
        private static bool Prefix(ref string __result)
        {
            __result = InstanceIsolation.GetIsolatedPrefsPath();
            return false;
        }
    }

    [HarmonyPatch(typeof(PrefsManager), nameof(PrefsManager.GetInt))]
    internal static class Patch_PrefsManager_GetInt_Difficulty
    {
        private static bool Prefix(string key, ref int __result)
        {
            if (key == "difficulty" && InstanceIsolation.SessionDifficultyOverride.HasValue)
            {
                __result = Mathf.Clamp(InstanceIsolation.SessionDifficultyOverride.Value, 0, 5);
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(GameProgressSaver), nameof(GameProgressSaver.BaseSavePath), MethodType.Getter)]
    internal static class Patch_GameProgressSaver_BaseSavePath
    {
        private static bool Prefix(ref string __result)
        {
            if (!string.IsNullOrEmpty(InstanceIsolation.OverrideSavesDir))
            {
                __result = InstanceIsolation.GetIsolatedSavesPath();
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(SteamController), "Awake")]
    internal static class Patch_SteamController_Awake
    {
        private static bool Prefix(SteamController __instance)
        {
            if (!InstanceIsolation.ForceNoSteam && !InstanceIsolation.IsSecondaryProcess)
                return true;

            if (SteamController.Instance != null)
            {
                UnityEngine.Object.Destroy(__instance);
                return false;
            }
            SteamController.Instance = __instance;
            __instance.transform.SetParent(null);
            UnityEngine.Object.DontDestroyOnLoad(__instance.gameObject);
            Plugin.Log?.LogInfo("[Isolation] Skipped SteamClient.Init for secondary/no-steam instance.");
            return false;
        }
    }

    [HarmonyPatch(typeof(LeaderboardController), nameof(LeaderboardController.CanSubmitScores), MethodType.Getter)]
    internal static class Patch_LeaderboardController_CanSubmitScores
    {
        private static bool Prefix(ref bool __result)
        {
            if (MpRuntime.Instance != null && MpRuntime.Instance.Session.IsActive)
            {
                __result = false;
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(OptionsManager), nameof(OptionsManager.Pause))]
    internal static class Patch_OptionsManager_Pause
    {
        private static void Postfix(OptionsManager __instance)
        {
            if (MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsActive || __instance.mainMenu)
                return;
            // Keep world running and audio active in multiplayer.
            Time.timeScale = 1f;
            if (MonoSingleton<AudioMixerController>.Instance != null)
            {
                MonoSingleton<AudioMixerController>.Instance.allSound.SetFloat("allPitch", 1f);
                MonoSingleton<AudioMixerController>.Instance.doorSound.SetFloat("allPitch", 1f);
            }
        }
    }

    [HarmonyPatch(typeof(OptionsManager), "LateUpdate")]
    internal static class Patch_OptionsManager_LateUpdate
    {
        private static void Postfix(OptionsManager __instance)
        {
            if (MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsActive)
                return;
            if (__instance.paused && !__instance.mainMenu && Time.timeScale == 0f && string.IsNullOrEmpty(SceneHelper.PendingScene))
            {
                Time.timeScale = 1f;
            }
        }
    }

    // Note: TimeController.ParryFlash() is intentionally NOT patched so each player gets
    // authentic local parry hitstop (TrueStop 0.25s + flash + audio) without freezing other players.

    [HarmonyPatch(typeof(TimeController), nameof(TimeController.SlowDown))]
    internal static class Patch_TimeController_SlowDown
    {
        private static void Prefix(ref float amount)
        {
            if (MpRuntime.Instance != null && MpRuntime.Instance.Session.IsActive)
            {
                // Keep subtle local slow-motion feel without stalling simulation
                amount = Mathf.Max(amount, 0.25f);
            }
        }
    }
}
