using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using UltrakillFullMP.Core;
using UltrakillFullMP.UI.FireNet;
using UnityEngine;

namespace UltrakillFullMP.Sync.World
{
    /// <summary>
    /// Soft-dependency reflection bridge for AngryLevelLoader (com.eternalUnion.angryLevelLoader).
    /// Zero hard reference to AngryLevelLoader.dll: FireNet runs normally without it, and automatically
    /// syncs custom level loading, late-join, mission restart, and auto-download when installed.
    /// </summary>
    public static class AngryLevelBridge
    {
        public const string Prefix = "ANGRY|";

        private static bool _probed;
        private static bool _available;
        private static bool _patched;

        private static Type _tPlugin;
        private static Type _tSceneManager;
        private static Type _tOnlineLevelsList;
        private static Type _tOnlineLevelField;
        private static Type _tBundleContainer;
        private static Type _tLevelContainer;
        private static Type _tScriptManager;
        private static Type _tAngryPaths;

        private static PropertyInfo _pIsInCustomLevel;
        private static PropertyInfo _pCurrentBundle;
        private static PropertyInfo _pCurrentLevel;

        private static MethodInfo _mTryGetAngryLevel;
        private static MethodInfo _mTryGetBundleByGuid;
        private static MethodInfo _mScanForLevels;
        private static MethodInfo _mLoadLevel2;
        private static MethodInfo _mLevelButtonPressed;
        private static PropertyInfo _pBundleUpdating;
        private static MethodInfo _mBundleTryGetLevel;
        private static MethodInfo _mBundleGetAllLevels;

        private static FieldInfo _fWorkingDir;
        private static MethodInfo _mGetRequiredScripts;
        private static MethodInfo _mScriptExists;
        private static MethodInfo _mScriptLoaded;
        private static MethodInfo _mAttemptLoadScript;
        private static MethodInfo _mGetGithubUrl;
        private static object _repoAngryLevelsEnum;

        private static MethodInfo _mOnlineRefreshAsync;
        private static MethodInfo _mTryGetOnlineLevel;
        private static MethodInfo _mFieldDownload;
        private static PropertyInfo _pFieldDownloading;
        private static PropertyInfo _pFieldProgress;
        private static PropertyInfo _pFieldErrorStatus;

        private static FieldInfo _fBundleGuid;
        private static PropertyInfo _pBundleName;
        private static FieldInfo _fLevelId;
        private static PropertyInfo _pLevelName;
        private static FieldInfo _fLevelBundleContainer;

        private static Coroutine _activeDownloadCoroutine;
        private static float _allowClientLoadUntil;
        private static string _cachedScenePath;
        private static bool _cachedIsCustom;
        private static string _cachedDisplayName;

        public static bool IsAvailable
        {
            get
            {
                if (!_probed) TryInit(null);
                return _available;
            }
        }

        public static void TryInit(Harmony harmony)
        {
            if (_probed && (_patched || harmony == null || !_available)) return;
            _probed = true;

            try
            {
                Assembly angryAsm = null;
                Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < loaded.Length; i++)
                {
                    string n = loaded[i].GetName().Name;
                    if (string.Equals(n, "AngryLevelLoader", StringComparison.OrdinalIgnoreCase))
                    {
                        angryAsm = loaded[i];
                        break;
                    }
                }
                if (angryAsm == null)
                {
                    _available = false;
                    return;
                }

                _tPlugin = angryAsm.GetType("AngryLevelLoader.Plugin");
                _tSceneManager = angryAsm.GetType("AngryLevelLoader.Managers.AngrySceneManager");
                _tOnlineLevelsList = angryAsm.GetType("AngryLevelLoader.UserInterface.OnlineLevelsList");
                _tOnlineLevelField = angryAsm.GetType("AngryLevelLoader.Fields.OnlineLevelField");
                _tBundleContainer = angryAsm.GetType("AngryLevelLoader.Containers.BundleContainer");
                _tLevelContainer = angryAsm.GetType("AngryLevelLoader.Containers.LevelContainer");
                _tScriptManager = angryAsm.GetType("AngryLevelLoader.Managers.ScriptManager");
                _tAngryPaths = angryAsm.GetType("AngryLevelLoader.AngryPaths");

                if (_tPlugin == null || _tSceneManager == null || _tBundleContainer == null || _tLevelContainer == null)
                {
                    _available = false;
                    return;
                }

                _pIsInCustomLevel = _tSceneManager.GetProperty("isInCustomLevel", BindingFlags.Public | BindingFlags.Static);
                _pCurrentBundle = _tSceneManager.GetProperty("currentBundleContainer", BindingFlags.Public | BindingFlags.Static);
                _pCurrentLevel = _tSceneManager.GetProperty("currentLevelContainer", BindingFlags.Public | BindingFlags.Static);

                _mTryGetAngryLevel = _tPlugin.GetMethod("TryGetAngryLevel", BindingFlags.Public | BindingFlags.Static);
                _mTryGetBundleByGuid = _tPlugin.GetMethod("TryGetAngryBundleByGuid", BindingFlags.Public | BindingFlags.Static);
                _mScanForLevels = _tPlugin.GetMethod("ScanForLevels", BindingFlags.Public | BindingFlags.Static);
                _fWorkingDir = _tPlugin.GetField("workingDir", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                _mLoadLevel2 = _tSceneManager.GetMethod("LoadLevel", BindingFlags.Public | BindingFlags.Static, null, new[] { _tLevelContainer, typeof(bool) }, null);
                _mLevelButtonPressed = _tSceneManager.GetMethod("LevelButtonPressed", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, new[] { _tLevelContainer }, null);
                _pBundleUpdating = _tBundleContainer.GetProperty("Updating", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                _mBundleTryGetLevel = _tBundleContainer.GetMethod("TryGetLevelContainer", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                _mBundleGetAllLevels = _tBundleContainer.GetMethod("GetAllLevelContainers", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

                if (_tScriptManager != null)
                {
                    _mGetRequiredScripts = _tScriptManager.GetMethod("GetRequiredScriptsFromBundle", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                    _mScriptExists = _tScriptManager.GetMethod("ScriptExists", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                    _mScriptLoaded = _tScriptManager.GetMethod("ScriptLoaded", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                    _mAttemptLoadScript = _tScriptManager.GetMethod("AttemptLoadScriptWithCertificate", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                }
                if (_tAngryPaths != null)
                {
                    Type repoEnum = _tAngryPaths.GetNestedType("Repo", BindingFlags.Public | BindingFlags.NonPublic);
                    if (repoEnum != null)
                    {
                        try { _repoAngryLevelsEnum = Enum.Parse(repoEnum, "AngryLevels"); } catch { }
                        _mGetGithubUrl = _tAngryPaths.GetMethod("GetGithubURL", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, new[] { repoEnum, typeof(string) }, null);
                    }
                }

                if (_tOnlineLevelsList != null)
                {
                    _mOnlineRefreshAsync = _tOnlineLevelsList.GetMethod("RefreshAsync", BindingFlags.Public | BindingFlags.Static);
                    _mTryGetOnlineLevel = _tOnlineLevelsList.GetMethod("TryGetOnlineLevel", BindingFlags.Public | BindingFlags.Static);
                }
                if (_tOnlineLevelField != null)
                {
                    _mFieldDownload = _tOnlineLevelField.GetMethod("Download", BindingFlags.Public | BindingFlags.Instance);
                    _pFieldDownloading = _tOnlineLevelField.GetProperty("Downloading", BindingFlags.Public | BindingFlags.Instance);
                    _pFieldProgress = _tOnlineLevelField.GetProperty("DownloadProgress", BindingFlags.Public | BindingFlags.Instance);
                    _pFieldErrorStatus = _tOnlineLevelField.GetProperty("ErrorStatus", BindingFlags.Public | BindingFlags.Instance);
                }

                _fBundleGuid = _tBundleContainer.GetField("bundleGuid", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                _pBundleName = _tBundleContainer.GetProperty("BundleName", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                _fLevelId = _tLevelContainer.GetField("levelId", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                _pLevelName = _tLevelContainer.GetProperty("LevelName", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                _fLevelBundleContainer = _tLevelContainer.GetField("bundleContainer", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

                _available = _mTryGetAngryLevel != null && _mLoadLevel2 != null;

                if (_available && harmony != null && !_patched)
                {
                    MethodInfo prefix = typeof(AngryLevelBridge).GetMethod(nameof(Prefix_AngryLoadLevel), BindingFlags.NonPublic | BindingFlags.Static);
                    harmony.Patch(_mLoadLevel2, prefix: new HarmonyMethod(prefix));
                    _patched = true;
                    Plugin.Log?.LogInfo("[AngryBridge] AngryLevelLoader detected and hooked for multiplayer custom levels!");
                }
            }
            catch (Exception ex)
            {
                _available = false;
                Plugin.Log?.LogWarning($"[AngryBridge] Failed to initialize AngryLevelLoader bridge: {ex.Message}");
            }
        }

        public static string EncodePayload(string bundleGuid, string levelId, string bundleName, string levelName)
        {
            static string Clean(string s) => (s ?? "").Replace("|", "/").Trim();
            return $"{Prefix}{Clean(bundleGuid)}|{Clean(levelId)}|{Clean(bundleName)}|{Clean(levelName)}";
        }

        public static bool TryDecodePayload(string payload, out string bundleGuid, out string levelId, out string bundleName, out string levelName)
        {
            bundleGuid = levelId = bundleName = levelName = "";
            if (string.IsNullOrEmpty(payload) || !payload.StartsWith(Prefix, StringComparison.Ordinal))
                return false;
            string[] parts = payload.Split('|');
            if (parts.Length < 3) return false;
            bundleGuid = parts[1];
            levelId = parts[2];
            bundleName = parts.Length > 3 ? parts[3] : "";
            levelName = parts.Length > 4 ? parts[4] : "";
            return !string.IsNullOrEmpty(levelId);
        }

        public static bool IsInCustomLevel()
        {
            if (!IsAvailable || _pIsInCustomLevel == null) return false;
            try { return (bool)_pIsInCustomLevel.GetValue(null); }
            catch { return false; }
        }

        public static bool TryGetCurrentLevelDisplayName(out string displayName)
        {
            displayName = null;
            if (!_available || _pIsInCustomLevel == null) return false;
            string scenePath = UnityEngine.SceneManagement.SceneManager.GetActiveScene().path ?? "";
            if (scenePath == _cachedScenePath)
            {
                if (_cachedIsCustom && !string.IsNullOrEmpty(_cachedDisplayName))
                {
                    displayName = _cachedDisplayName;
                    return true;
                }
                return false;
            }

            _cachedScenePath = scenePath;
            _cachedIsCustom = false;
            _cachedDisplayName = null;

            if (!IsInCustomLevel()) return false;
            try
            {
                object lc = _pCurrentLevel?.GetValue(null);
                string rawName = lc != null && _pLevelName != null ? (_pLevelName.GetValue(lc) as string) : null;
                if (!string.IsNullOrEmpty(rawName))
                {
                    // Strip Unity rich-text tags like <color=...>
                    rawName = System.Text.RegularExpressions.Regex.Replace(rawName, "<.*?>", string.Empty).Trim();
                }
                if (string.IsNullOrEmpty(rawName))
                    rawName = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
                if (!string.IsNullOrEmpty(rawName))
                {
                    _cachedIsCustom = true;
                    _cachedDisplayName = rawName;
                    displayName = rawName;
                    return true;
                }
            }
            catch { }
            return false;
        }

        public static bool TryGetCurrentPayload(out string payload)
        {
            payload = null;
            if (!IsInCustomLevel()) return false;
            try
            {
                object bc = _pCurrentBundle?.GetValue(null);
                object lc = _pCurrentLevel?.GetValue(null);
                if (lc == null) return false;
                ExtractLevelMeta(lc, bc, out string guid, out string lid, out string bName, out string lName);
                if (string.IsNullOrEmpty(lid)) return false;
                payload = EncodePayload(guid, lid, bName, lName);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void ExtractLevelMeta(object levelContainer, object bundleContainer, out string bundleGuid, out string levelId, out string bundleName, out string levelName)
        {
            bundleGuid = "";
            levelId = "";
            bundleName = "";
            levelName = "";
            if (levelContainer == null) return;
            try
            {
                if (bundleContainer == null && _fLevelBundleContainer != null)
                    bundleContainer = _fLevelBundleContainer.GetValue(levelContainer);

                if (_fLevelId != null) levelId = _fLevelId.GetValue(levelContainer) as string ?? "";
                if (_pLevelName != null) levelName = _pLevelName.GetValue(levelContainer) as string ?? "";
                if (bundleContainer != null)
                {
                    if (_fBundleGuid != null) bundleGuid = _fBundleGuid.GetValue(bundleContainer) as string ?? "";
                    if (_pBundleName != null) bundleName = _pBundleName.GetValue(bundleContainer) as string ?? "";
                }
            }
            catch { }
        }

        private static bool Prefix_AngryLoadLevel(object levelContainer)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected || levelContainer == null)
                return true;

            if (MpRuntime.Instance.Session.IsClient)
            {
                // Allow guests to enter custom levels freely (e.g. rejoining a custom level the host is already playing).
                return true;
            }

            ExtractLevelMeta(levelContainer, null, out string guid, out string lid, out string bName, out string lName);
            if (!string.IsNullOrEmpty(lid))
            {
                string payload = EncodePayload(guid, lid, bName, lName);
                MpRuntime.Instance.Levels.HostBroadcastSceneLoadOnly(payload);
                Plugin.Log?.LogInfo($"[AngryBridge] Host loading custom level '{lName}' (bundle='{bName}', guid={guid}, id={lid})");
            }
            return true;
        }

        public static void LoadOrDownloadForClient(string payload)
        {
            if (!TryDecodePayload(payload, out string guid, out string lid, out string bName, out string lName))
                return;

            string displayLevel = string.IsNullOrEmpty(lName) ? lid : lName;
            string displayBundle = string.IsNullOrEmpty(bName) ? guid : bName;

            if (!IsAvailable)
            {
                SayChat($"[red]AngryLevelLoader required: [yellow]{displayBundle}[]");
                return;
            }

            if (TryFindLocalLevel(lid, out object localLevel) ||
                TryFindLevelInBundle(guid, lid, displayLevel, out localLevel))
            {
                if (MpRuntime.Instance != null)
                    MpRuntime.Instance.StartCoroutine(EnsureScriptsAndLoadRoutine(localLevel, displayBundle));
                else
                    InvokeLoadLevel(localLevel, directLoad: false);
                return;
            }

            if (MpRuntime.Instance != null)
            {
                if (_activeDownloadCoroutine != null)
                {
                    try { MpRuntime.Instance.StopCoroutine(_activeDownloadCoroutine); } catch { }
                    _activeDownloadCoroutine = null;
                }
                _activeDownloadCoroutine = MpRuntime.Instance.StartCoroutine(DownloadAndLoadRoutine(guid, lid, displayBundle, displayLevel));
            }
        }

        private static bool TryFindLocalLevel(string levelId, out object levelContainer)
        {
            levelContainer = null;
            if (!IsAvailable || _mTryGetAngryLevel == null || string.IsNullOrEmpty(levelId)) return false;
            try
            {
                object[] args = { levelId, null };
                bool found = (bool)_mTryGetAngryLevel.Invoke(null, args);
                if (found && args[1] != null)
                {
                    levelContainer = args[1];
                    return true;
                }
            }
            catch { }
            return false;
        }

        private static void InvokeLoadLevel(object levelContainer, bool directLoad = false)
        {
            if (levelContainer == null) return;
            try
            {
                LevelSyncManager.ClearStalePlayerPosInfo();
                MpRuntime.Instance?.UI?.SetPanelOpen(false);
                _allowClientLoadUntil = Time.realtimeSinceStartup + 20f;
                using (SyncScope.EnterRemote())
                {
                    if (directLoad && _mLoadLevel2 != null)
                        _mLoadLevel2.Invoke(null, new object[] { levelContainer, true });
                    else if (_mLevelButtonPressed != null)
                        _mLevelButtonPressed.Invoke(null, new[] { levelContainer });
                    else
                        _mLoadLevel2?.Invoke(null, new object[] { levelContainer, true });
                }
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[AngryBridge] Failed to load custom level: {ex.Message}");
            }
        }

        private static IEnumerator EnsureScriptsAndLoadRoutine(object levelContainer, string displayBundle)
        {
            if (levelContainer == null) yield break;

            object bc = null;
            try { bc = _fLevelBundleContainer?.GetValue(levelContainer); } catch { }
            List<string> required = null;
            if (bc != null && _mGetRequiredScripts != null)
            {
                try { required = _mGetRequiredScripts.Invoke(null, new[] { bc }) as List<string>; } catch { }
            }

            bool allLoaded = true;
            if (required != null && required.Count > 0)
            {
                string workDir = null;
                try { workDir = _fWorkingDir?.GetValue(null) as string; } catch { }
                string scriptsDir = !string.IsNullOrEmpty(workDir) ? Path.Combine(workDir, "Scripts") : null;
                if (!string.IsNullOrEmpty(scriptsDir) && !Directory.Exists(scriptsDir))
                {
                    try { Directory.CreateDirectory(scriptsDir); } catch { }
                }

                for (int i = 0; i < required.Count; i++)
                {
                    string scriptName = required[i];
                    if (string.IsNullOrEmpty(scriptName)) continue;

                    bool loaded = false;
                    try { loaded = _mScriptLoaded != null && (bool)_mScriptLoaded.Invoke(null, new object[] { scriptName }); } catch { }
                    if (loaded) continue;

                    bool exists = false;
                    try { exists = _mScriptExists != null && (bool)_mScriptExists.Invoke(null, new object[] { scriptName }); } catch { }

                    if (!exists && !string.IsNullOrEmpty(scriptsDir))
                    {
                        SayChat($"[orange]Downloading script [yellow]{scriptName}[]...[]");
                        string dllUrl = BuildScriptUrl($"Scripts/{scriptName}");
                        string certUrl = BuildScriptUrl($"Scripts/{scriptName}.cert");
                        string dstDll = Path.Combine(scriptsDir, scriptName);
                        string dstCert = Path.Combine(scriptsDir, scriptName + ".cert");

                        Task<bool> dlTask = Task.Run(() =>
                        {
                            try
                            {
                                using (WebClient wc = new WebClient())
                                {
                                    wc.Headers.Add("User-Agent", "FireNet");
                                    wc.DownloadFile(dllUrl, dstDll);
                                    wc.DownloadFile(certUrl, dstCert);
                                }
                                return File.Exists(dstDll) && File.Exists(dstCert);
                            }
                            catch
                            {
                                try { if (File.Exists(dstDll)) File.Delete(dstDll); } catch { }
                                try { if (File.Exists(dstCert)) File.Delete(dstCert); } catch { }
                                return false;
                            }
                        });

                        float t0 = Time.realtimeSinceStartup;
                        while (!dlTask.IsCompleted && Time.realtimeSinceStartup - t0 < 60f)
                            yield return null;

                        if (!dlTask.IsCompleted || !dlTask.Result)
                        {
                            Plugin.Log?.LogWarning($"[AngryBridge] Script download failed for {scriptName}");
                            allLoaded = false;
                            continue;
                        }
                        exists = true;
                    }

                    if (exists && _mAttemptLoadScript != null)
                    {
                        try
                        {
                            object res = _mAttemptLoadScript.Invoke(null, new object[] { scriptName });
                            if (res == null || !string.Equals(res.ToString(), "Loaded", StringComparison.OrdinalIgnoreCase))
                                allLoaded = false;
                        }
                        catch { allLoaded = false; }
                    }
                    else
                    {
                        allLoaded = false;
                    }
                }
            }

            InvokeLoadLevel(levelContainer, directLoad: allLoaded);
        }

        private static string BuildScriptUrl(string relativePath)
        {
            if (_mGetGithubUrl != null && _repoAngryLevelsEnum != null)
            {
                try
                {
                    string u = _mGetGithubUrl.Invoke(null, new[] { _repoAngryLevelsEnum, relativePath }) as string;
                    if (!string.IsNullOrEmpty(u)) return u;
                }
                catch { }
            }
            return $"https://raw.githubusercontent.com/eternalUnion/AngryLevels/release/{relativePath}";
        }

        private static IEnumerator DownloadAndLoadRoutine(string bundleGuid, string levelId, string displayBundle, string displayLevel)
        {
            if (_mTryGetOnlineLevel == null || _mFieldDownload == null || string.IsNullOrEmpty(bundleGuid))
            {
                SayChat($"[red]Missing custom level: [yellow]{displayBundle}[]");
                yield break;
            }

            object onlineField = TryGetOnlineField(bundleGuid);
            if (onlineField == null && _mOnlineRefreshAsync != null)
            {
                Task refreshTask = null;
                try
                {
                    ParameterInfo[] ps = _mOnlineRefreshAsync.GetParameters();
                    refreshTask = (ps.Length == 1
                        ? _mOnlineRefreshAsync.Invoke(null, new object[] { CancellationToken.None })
                        : _mOnlineRefreshAsync.Invoke(null, null)) as Task;
                }
                catch { }

                float startT = Time.realtimeSinceStartup;
                while (refreshTask != null && !refreshTask.IsCompleted && Time.realtimeSinceStartup - startT < 20f)
                {
                    yield return null;
                }
                onlineField = TryGetOnlineField(bundleGuid);
            }

            if (onlineField == null)
            {
                SayChat($"[red]Not found in Angry catalog: [yellow]{displayBundle}[]");
                yield break;
            }

            SayChat($"[orange]Downloading [yellow]{displayBundle}[]...[]");
            try
            {
                _mFieldDownload.Invoke(onlineField, null);
            }
            catch
            {
                SayChat($"[red]Download failed: [yellow]{displayBundle}[]");
                yield break;
            }

            float dlStart = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - dlStart < 180f)
            {
                bool downloading = false;
                try
                {
                    if (_pFieldDownloading != null) downloading = (bool)_pFieldDownloading.GetValue(onlineField);
                }
                catch { break; }

                if (!downloading) break;
                yield return null;
            }

            string errStr = "";
            try { errStr = _pFieldErrorStatus?.GetValue(onlineField)?.ToString() ?? ""; } catch { }
            bool hasErr = !string.IsNullOrEmpty(errStr) && !string.Equals(errStr, "NoError", StringComparison.OrdinalIgnoreCase);

            object downloadedLevel = null;
            if (!hasErr)
            {
                int scanAttempts = 0;
                float waitStart = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - waitStart < 25f)
                {
                    if (TryFindLocalLevel(levelId, out downloadedLevel) ||
                        TryFindLevelInBundle(bundleGuid, levelId, displayLevel, out downloadedLevel))
                    {
                        break;
                    }
                    float elapsed = Time.realtimeSinceStartup - waitStart;
                    if ((scanAttempts == 0 && elapsed >= 0.4f) ||
                        (scanAttempts == 1 && elapsed >= 2.5f) ||
                        (scanAttempts == 2 && elapsed >= 6.0f))
                    {
                        scanAttempts++;
                        try { _mScanForLevels?.Invoke(null, null); } catch { }
                    }
                    yield return new WaitForSecondsRealtime(0.25f);
                }
            }

            if (downloadedLevel != null)
            {
                SayChat($"[green]Downloaded [yellow]{displayBundle}[] — loading...[]");
                yield return EnsureScriptsAndLoadRoutine(downloadedLevel, displayBundle);
            }
            else if (hasErr)
            {
                SayChat($"[red]Download failed: [yellow]{displayBundle}[] ({errStr})");
            }
            else
            {
                SayChat($"[red]Could not load [yellow]{displayBundle}[] — open it in AngryLevelLoader.");
            }

            _activeDownloadCoroutine = null;
        }

        private static bool TryFindLevelInBundle(string bundleGuid, string levelId, string displayLevel, out object levelContainer)
        {
            levelContainer = null;
            if (!IsAvailable || _mTryGetBundleByGuid == null || string.IsNullOrEmpty(bundleGuid))
                return false;
            try
            {
                object[] bArgs = { bundleGuid, null };
                if (!(bool)_mTryGetBundleByGuid.Invoke(null, bArgs) || bArgs[1] == null)
                    return false;
                object bc = bArgs[1];
                if (_pBundleUpdating != null && (bool)_pBundleUpdating.GetValue(bc))
                    return false;

                if (_mBundleTryGetLevel != null && !string.IsNullOrEmpty(levelId))
                {
                    object[] lArgs = { levelId, null };
                    if ((bool)_mBundleTryGetLevel.Invoke(bc, lArgs) && lArgs[1] != null)
                    {
                        levelContainer = lArgs[1];
                        return true;
                    }
                }

                if (_mBundleGetAllLevels != null && _mBundleGetAllLevels.Invoke(bc, null) is IEnumerable levels)
                {
                    object first = null;
                    int count = 0;
                    foreach (object lc in levels)
                    {
                        if (lc == null) continue;
                        count++;
                        if (first == null) first = lc;
                        string lid = _fLevelId?.GetValue(lc) as string;
                        string lname = _pLevelName?.GetValue(lc) as string;
                        if ((!string.IsNullOrEmpty(levelId) && lid == levelId) ||
                            (!string.IsNullOrEmpty(displayLevel) && string.Equals(lname, displayLevel, StringComparison.OrdinalIgnoreCase)))
                        {
                            levelContainer = lc;
                            return true;
                        }
                    }
                    if (count == 1 && first != null)
                    {
                        levelContainer = first;
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private static object TryGetOnlineField(string bundleGuid)
        {
            if (_mTryGetOnlineLevel == null || string.IsNullOrEmpty(bundleGuid)) return null;
            try
            {
                object[] args = { bundleGuid, null };
                bool ok = (bool)_mTryGetOnlineLevel.Invoke(null, args);
                return ok ? args[1] : null;
            }
            catch
            {
                return null;
            }
        }

        private static void SayChat(string msg)
        {
            Plugin.Log?.LogInfo($"[AngryBridge] {msg}");
            FireNetUI.Chat?.ReceiveSystem(msg);
        }
    }
}
