using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using UltrakillFullMP.Core;
using UltrakillFullMP.UI.FireNet;
using UnityEngine;

namespace UltrakillFullMP.Sync.World
{
    /// <summary>
    /// Soft-dependency reflection bridge for AngryLevelLoader (com.eternalUnion.angryLevelLoader).
    /// Core FireNet only syncs already-installed custom levels locally (zero external downloads).
    /// Optional companion addons (e.g. FireNet.AngryAddon.dll) may register AddonMissingLevelHandler
    /// and AddonPrepareAndLoadHandler to add automatic bundle/script downloading.
    /// </summary>
    public static class AngryLevelBridge
    {
        public const string Prefix = "ANGRY|";

        /// <summary>
        /// Optional addon hook for preparing/loading a locally installed LevelContainer.
        /// Args: (levelContainer, displayBundle, invokeLoadAction). Return true if handled.
        /// </summary>
        public static Func<object, string, Action<object, bool>, bool> AddonPrepareAndLoadHandler;

        /// <summary>
        /// Optional addon hook for handling a custom level not installed locally.
        /// Args: (bundleGuid, levelId, displayBundle, displayLevel). Return true if handled.
        /// </summary>
        public static Func<string, string, string, string, bool> AddonMissingLevelHandler;

        private static bool _probed;
        private static bool _available;
        private static bool _patched;

        private static Assembly _angryAsm;
        private static Type _tPlugin;
        private static Type _tSceneManager;
        private static Type _tBundleContainer;
        private static Type _tLevelContainer;

        private static PropertyInfo _pIsInCustomLevel;
        private static PropertyInfo _pCurrentBundle;
        private static PropertyInfo _pCurrentLevel;

        private static MethodInfo _mTryGetAngryLevel;
        private static MethodInfo _mTryGetBundleByGuid;
        private static MethodInfo _mLoadLevel2;
        private static MethodInfo _mLevelButtonPressed;
        private static PropertyInfo _pBundleUpdating;
        private static MethodInfo _mBundleTryGetLevel;
        private static MethodInfo _mBundleGetAllLevels;

        private static FieldInfo _fBundleGuid;
        private static PropertyInfo _pBundleName;
        private static FieldInfo _fLevelId;
        private static PropertyInfo _pLevelName;
        private static FieldInfo _fLevelBundleContainer;

        private static string _cachedScenePath;
        private static bool _cachedIsCustom;
        private static string _cachedDisplayName;

        public static Assembly AngryAssembly
        {
            get
            {
                if (!_probed) TryInit(null);
                return _angryAsm;
            }
        }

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

                _angryAsm = angryAsm;
                _tPlugin = angryAsm.GetType("AngryLevelLoader.Plugin");
                _tSceneManager = angryAsm.GetType("AngryLevelLoader.Managers.AngrySceneManager");
                _tBundleContainer = angryAsm.GetType("AngryLevelLoader.Containers.BundleContainer");
                _tLevelContainer = angryAsm.GetType("AngryLevelLoader.Containers.LevelContainer");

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
                _mLoadLevel2 = _tSceneManager.GetMethod("LoadLevel", BindingFlags.Public | BindingFlags.Static, null, new[] { _tLevelContainer, typeof(bool) }, null);
                _mLevelButtonPressed = _tSceneManager.GetMethod("LevelButtonPressed", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, new[] { _tLevelContainer }, null);
                _pBundleUpdating = _tBundleContainer.GetProperty("Updating", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                _mBundleTryGetLevel = _tBundleContainer.GetMethod("TryGetLevelContainer", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                _mBundleGetAllLevels = _tBundleContainer.GetMethod("GetAllLevelContainers", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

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

        public static object GetBundleContainerForLevel(object levelContainer)
        {
            if (levelContainer == null || _fLevelBundleContainer == null) return null;
            try { return _fLevelBundleContainer.GetValue(levelContainer); }
            catch { return null; }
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
                var prepareHandler = AddonPrepareAndLoadHandler;
                if (prepareHandler != null && prepareHandler(localLevel, displayBundle, InvokeLoadLevel))
                    return;
                InvokeLoadLevel(localLevel, directLoad: false);
                return;
            }

            var missingHandler = AddonMissingLevelHandler;
            if (missingHandler != null && missingHandler(guid, lid, displayBundle, displayLevel))
                return;

            SayChat($"[red]Missing custom level: [yellow]{displayBundle}[] — install it in AngryLevelLoader.");
        }

        public static bool TryFindLocalLevel(string levelId, out object levelContainer)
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

        public static void InvokeLoadLevel(object levelContainer, bool directLoad = false)
        {
            if (levelContainer == null) return;
            try
            {
                LevelSyncManager.ClearStalePlayerPosInfo();
                MpRuntime.Instance?.UI?.SetPanelOpen(false);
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

        public static bool TryFindLevelInBundle(string bundleGuid, string levelId, string displayLevel, out object levelContainer)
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

        public static void SayChat(string msg)
        {
            Plugin.Log?.LogInfo($"[AngryBridge] {msg}");
            FireNetUI.Chat?.ReceiveSystem(msg);
        }
    }
}
