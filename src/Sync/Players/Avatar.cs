using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UnityEngine;

namespace UltrakillFullMP.Sync.Players
{
    public sealed class AvatarSyncManager : IDisposable
    {
        private const int AvatarSize = 64;
        private const long MaxRawFileBytes = 25L * 1024L * 1024L;
        private const int MaxPngBytes = 49152;
        private const int MaxNetworkPngBytes = 65536;

        private readonly SessionManager _session;
        private readonly Dictionary<byte, byte[]> _pngByPeer = new Dictionary<byte, byte[]>();
        private readonly Dictionary<byte, Texture2D> _texByPeer = new Dictionary<byte, Texture2D>();
        private readonly Dictionary<byte, Sprite> _spriteByPeer = new Dictionary<byte, Sprite>();

        private byte[] _localPng;
        private Texture2D _localTex;
        private Sprite _localSprite;

        private readonly object _dialogLock = new object();
        private string _pendingPickedPath;
        private bool _hasPendingPickedPath;
        private volatile bool _dialogOpen;

        private bool _wasConnected;
        private byte _lastSentLocalId = 255;

        public int AvatarVersion { get; private set; }
        public string LastAvatarPath { get; private set; } = "";
        public bool IsDialogOpen => _dialogOpen;
        public bool HasLocalAvatar => _localSprite != null;

        public Sprite LocalAvatarSprite => _localSprite;

        public AvatarSyncManager(SessionManager session)
        {
            _session = session;
            _session.RegisterHandler(PacketType.PlayerAvatar, OnAvatarReceived);
            _session.OnPlayerLeft += HandlePlayerLeft;
            _session.OnSessionChanged += HandleSessionChanged;

            if (Plugin.ModCfg != null && !string.IsNullOrEmpty(Plugin.ModCfg.AvatarPath.Value))
            {
                string saved = Plugin.ModCfg.AvatarPath.Value;
                if (File.Exists(saved))
                {
                    SetLocalAvatarFromFile(saved, false);
                }
            }
        }

        public Sprite GetAvatarSprite(byte peerId)
        {
            if (_session.IsConnected && peerId == _session.LocalPlayerId)
            {
                if (_localSprite != null) return _localSprite;
            }
            if (_spriteByPeer.TryGetValue(peerId, out Sprite sp) && sp != null)
            {
                return sp;
            }
            return null;
        }

        public bool HasAvatar(byte peerId)
        {
            return GetAvatarSprite(peerId) != null;
        }

        public void Update()
        {
            string picked = null;
            bool gotPick = false;
            lock (_dialogLock)
            {
                if (_hasPendingPickedPath)
                {
                    _hasPendingPickedPath = false;
                    picked = _pendingPickedPath;
                    _pendingPickedPath = null;
                    gotPick = true;
                }
            }
            if (gotPick && !string.IsNullOrEmpty(picked))
            {
                SetLocalAvatarFromFile(picked, true);
            }

            bool connected = _session.IsConnected;
            if (connected)
            {
                byte myId = _session.LocalPlayerId;
                if (!_wasConnected || _lastSentLocalId != myId)
                {
                    _wasConnected = true;
                    _lastSentLocalId = myId;
                    if (_localPng != null && _localPng.Length > 0)
                    {
                        CachePeerAvatar(myId, _localPng, _localTex, _localSprite, false);
                        BroadcastLocalAvatar();
                    }
                }
            }
            else if (_wasConnected)
            {
                _wasConnected = false;
                _lastSentLocalId = 255;
                ClearRemoteCaches();
            }
        }

        public void OpenAvatarFileDialog()
        {
            if (_dialogOpen) return;
            _dialogOpen = true;

            Thread t = new Thread(() =>
            {
                string result = null;
                try
                {
                    if (PlatformDetector.IsLinux && !PlatformDetector.IsWine)
                    {
                        result = OpenLinuxFileDialog();
                    }
                    else
                    {
                        result = OpenWindowsFileDialog();
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log?.LogWarning($"[Avatar] File dialog error: {ex.Message}");
                }
                finally
                {
                    lock (_dialogLock)
                    {
                        if (!string.IsNullOrEmpty(result))
                        {
                            _pendingPickedPath = result;
                            _hasPendingPickedPath = true;
                        }
                    }
                    _dialogOpen = false;
                }
            });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        public bool SetLocalAvatarFromFile(string path, bool persistAndBroadcast = true)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
            try
            {
                FileInfo fi = new FileInfo(path);
                if (fi.Length <= 0 || fi.Length > MaxRawFileBytes)
                {
                    Plugin.Log?.LogWarning($"[Avatar] File rejected due to size: {fi.Length} bytes ({path})");
                    return false;
                }

                byte[] raw = File.ReadAllBytes(path);
                Texture2D src = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                src.hideFlags = HideFlags.HideAndDontSave;
                if (!ImageConversion.LoadImage(src, raw, false) || src.width <= 0 || src.height <= 0)
                {
                    UnityEngine.Object.Destroy(src);
                    Plugin.Log?.LogWarning($"[Avatar] Failed to decode image: {path}");
                    return false;
                }

                byte[] png = ResizeCenterCropToPng(src, AvatarSize);
                UnityEngine.Object.Destroy(src);

                if (png == null || png.Length == 0 || png.Length > MaxPngBytes)
                {
                    Plugin.Log?.LogWarning($"[Avatar] Encoded PNG invalid or too large ({png?.Length ?? 0} bytes).");
                    return false;
                }

                if (!TryCreateTextureAndSprite(png, out Texture2D tex, out Sprite sp))
                {
                    return false;
                }

                DestroyLocalAssets();
                _localPng = png;
                _localTex = tex;
                _localSprite = sp;
                LastAvatarPath = path;

                if (_session.IsConnected)
                {
                    CachePeerAvatar(_session.LocalPlayerId, _localPng, _localTex, _localSprite, false);
                }

                AvatarVersion++;

                if (persistAndBroadcast)
                {
                    if (Plugin.ModCfg != null) Plugin.ModCfg.AvatarPath.Value = path;
                    BroadcastLocalAvatar();
                }

                Plugin.Log?.LogInfo($"[Avatar] Loaded local avatar '{Path.GetFileName(path)}' ({png.Length} bytes, {AvatarSize}x{AvatarSize}).");
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[Avatar] Failed loading '{path}': {ex.Message}");
                return false;
            }
        }

        public void ClearLocalAvatar()
        {
            DestroyLocalAssets();
            _localPng = null;
            LastAvatarPath = "";
            if (Plugin.ModCfg != null) Plugin.ModCfg.AvatarPath.Value = "";
            if (_session.IsConnected)
            {
                byte myId = _session.LocalPlayerId;
                _pngByPeer.Remove(myId);
                _texByPeer.Remove(myId);
                _spriteByPeer.Remove(myId);
                BroadcastLocalAvatar();
            }
            AvatarVersion++;
            Plugin.Log?.LogInfo("[Avatar] Cleared local avatar.");
        }

        public void SendAllAvatarsToPeer(byte peerId)
        {
            if (!_session.IsHost) return;
            foreach (var kv in _pngByPeer)
            {
                byte id = kv.Key;
                byte[] data = kv.Value;
                if (data == null || data.Length == 0 || id == peerId) continue;
                byte[] copy = data;
                _session.SendPacket(peerId, PacketType.PlayerAvatar, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte(id);
                    w.WriteBytes(copy);
                });
            }
            if (_localPng != null && _localPng.Length > 0 && !_pngByPeer.ContainsKey(0))
            {
                byte[] copy = _localPng;
                _session.SendPacket(peerId, PacketType.PlayerAvatar, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte(0);
                    w.WriteBytes(copy);
                });
            }
        }

        private void BroadcastLocalAvatar()
        {
            if (!_session.IsConnected) return;
            byte myId = _session.LocalPlayerId;
            byte[] payload = _localPng ?? Array.Empty<byte>();
            _session.Broadcast(PacketType.PlayerAvatar, DeliveryChannel.ReliableOrdered, w =>
            {
                w.WriteByte(myId);
                w.WriteBytes(payload);
            });
        }

        private void OnAvatarReceived(byte fromPeer, NetReader r)
        {
            byte senderId = r.ReadByte();
            byte[] png = r.ReadBytes();

            if (_session.IsHost)
            {
                senderId = fromPeer;
            }

            if (png.Length > MaxNetworkPngBytes)
            {
                Plugin.Log?.LogWarning($"[Avatar] Rejected oversized avatar from peer {fromPeer}: {png.Length} bytes.");
                return;
            }

            if (png.Length == 0)
            {
                RemovePeerAvatar(senderId);
                AvatarVersion++;
                if (_session.IsHost)
                {
                    _session.SendToAllClients(PacketType.PlayerAvatar, DeliveryChannel.ReliableOrdered, w =>
                    {
                        w.WriteByte(senderId);
                        w.WriteBytes(Array.Empty<byte>());
                    }, fromPeer);
                }
                return;
            }

            if (!TryCreateTextureAndSprite(png, out Texture2D tex, out Sprite sp))
            {
                Plugin.Log?.LogWarning($"[Avatar] Rejected invalid PNG from peer {fromPeer}.");
                return;
            }

            CachePeerAvatar(senderId, png, tex, sp, true);
            AvatarVersion++;
            Plugin.Log?.LogInfo($"[Avatar] Received avatar for peer {senderId} ({png.Length} bytes).");

            if (_session.IsHost)
            {
                byte[] relay = png;
                _session.SendToAllClients(PacketType.PlayerAvatar, DeliveryChannel.ReliableOrdered, w =>
                {
                    w.WriteByte(senderId);
                    w.WriteBytes(relay);
                }, fromPeer);
            }
        }

        private void CachePeerAvatar(byte peerId, byte[] png, Texture2D tex, Sprite sp, bool ownsAssets)
        {
            if (ownsAssets)
            {
                RemovePeerAvatar(peerId);
            }
            else
            {
                _pngByPeer.Remove(peerId);
                _texByPeer.Remove(peerId);
                _spriteByPeer.Remove(peerId);
            }
            _pngByPeer[peerId] = png;
            _texByPeer[peerId] = tex;
            _spriteByPeer[peerId] = sp;
        }

        private void RemovePeerAvatar(byte peerId)
        {
            _pngByPeer.Remove(peerId);
            if (_spriteByPeer.TryGetValue(peerId, out Sprite oldSp))
            {
                _spriteByPeer.Remove(peerId);
                if (oldSp != null && oldSp != _localSprite) UnityEngine.Object.Destroy(oldSp);
            }
            if (_texByPeer.TryGetValue(peerId, out Texture2D oldTex))
            {
                _texByPeer.Remove(peerId);
                if (oldTex != null && oldTex != _localTex) UnityEngine.Object.Destroy(oldTex);
            }
        }

        private void ClearRemoteCaches()
        {
            var keys = new List<byte>(_pngByPeer.Keys);
            for (int i = 0; i < keys.Count; i++) RemovePeerAvatar(keys[i]);
            _pngByPeer.Clear();
            _texByPeer.Clear();
            _spriteByPeer.Clear();
            AvatarVersion++;
        }

        private void DestroyLocalAssets()
        {
            if (_localSprite != null)
            {
                UnityEngine.Object.Destroy(_localSprite);
                _localSprite = null;
            }
            if (_localTex != null)
            {
                UnityEngine.Object.Destroy(_localTex);
                _localTex = null;
            }
        }

        private void HandlePlayerLeft(byte peerId, string reason)
        {
            if (!_session.IsConnected || peerId != _session.LocalPlayerId)
            {
                RemovePeerAvatar(peerId);
                AvatarVersion++;
            }
        }

        private void HandleSessionChanged()
        {
            if (!_session.IsConnected)
            {
                _wasConnected = false;
                _lastSentLocalId = 255;
                ClearRemoteCaches();
            }
        }

        public void Dispose()
        {
            _session.OnPlayerLeft -= HandlePlayerLeft;
            _session.OnSessionChanged -= HandleSessionChanged;
            ClearRemoteCaches();
            DestroyLocalAssets();
        }

        private static byte[] ResizeCenterCropToPng(Texture2D src, int size)
        {
            float sw = src.width;
            float sh = src.height;
            Vector2 scale;
            Vector2 offset;
            if (sw > sh)
            {
                float frac = sh / sw;
                scale = new Vector2(frac, 1f);
                offset = new Vector2((1f - frac) * 0.5f, 0f);
            }
            else
            {
                float frac = sw / sh;
                scale = new Vector2(1f, frac);
                offset = new Vector2(0f, (1f - frac) * 0.5f);
            }

            RenderTexture rt = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
            RenderTexture prev = RenderTexture.active;
            try
            {
                Graphics.Blit(src, rt, scale, offset);
                RenderTexture.active = rt;
                Texture2D dst = new Texture2D(size, size, TextureFormat.RGBA32, false);
                dst.ReadPixels(new Rect(0, 0, size, size), 0, 0, false);
                dst.Apply(false, false);
                byte[] png = ImageConversion.EncodeToPNG(dst);
                UnityEngine.Object.Destroy(dst);
                return png;
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        private static bool TryCreateTextureAndSprite(byte[] png, out Texture2D tex, out Sprite sprite)
        {
            tex = null;
            sprite = null;
            if (png == null || png.Length == 0) return false;
            Texture2D t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            t.hideFlags = HideFlags.HideAndDontSave;
            if (!ImageConversion.LoadImage(t, png, false) || t.width <= 0 || t.height <= 0 || t.width > 256 || t.height > 256)
            {
                UnityEngine.Object.Destroy(t);
                return false;
            }
            t.wrapMode = TextureWrapMode.Clamp;
            t.filterMode = FilterMode.Bilinear;
            Sprite s = Sprite.Create(t, new Rect(0f, 0f, t.width, t.height), new Vector2(0.5f, 0.5f), 100f);
            s.hideFlags = HideFlags.HideAndDontSave;
            tex = t;
            sprite = s;
            return true;
        }

        private const int OFN_HIDEREADONLY = 0x00000004;
        private const int OFN_NOCHANGEDIR = 0x00000008;
        private const int OFN_PATHMUSTEXIST = 0x00000800;
        private const int OFN_FILEMUSTEXIST = 0x00001000;
        private const int OFN_EXPLORER = 0x00080000;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct OpenFileName
        {
            public int lStructSize;
            public IntPtr hwndOwner;
            public IntPtr hInstance;
            public IntPtr lpstrFilter;
            public IntPtr lpstrCustomFilter;
            public int nMaxCustFilter;
            public int nFilterIndex;
            public IntPtr lpstrFile;
            public int nMaxFile;
            public IntPtr lpstrFileTitle;
            public int nMaxFileTitle;
            public string lpstrInitialDir;
            public string lpstrTitle;
            public int Flags;
            public short nFileOffset;
            public short nFileExtension;
            public string lpstrDefExt;
            public IntPtr lCustData;
            public IntPtr lpfnHook;
            public string lpTemplateName;
            public IntPtr pvReserved;
            public int dwReserved;
            public int FlagsEx;
        }

        [DllImport("comdlg32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool GetOpenFileNameW(ref OpenFileName ofn);

        private static string OpenWindowsFileDialog()
        {
            const int maxChars = 1024;
            string filter = "Image Files (*.png;*.jpg;*.jpeg)\0*.png;*.jpg;*.jpeg\0All Files (*.*)\0*.*\0\0";
            byte[] filterBytes = System.Text.Encoding.Unicode.GetBytes(filter);

            IntPtr filterPtr = IntPtr.Zero;
            IntPtr filePtr = IntPtr.Zero;
            try
            {
                filterPtr = Marshal.AllocHGlobal(filterBytes.Length);
                Marshal.Copy(filterBytes, 0, filterPtr, filterBytes.Length);

                filePtr = Marshal.AllocHGlobal(maxChars * 2);
                byte[] zeros = new byte[maxChars * 2];
                Marshal.Copy(zeros, 0, filePtr, zeros.Length);

                OpenFileName ofn = new OpenFileName
                {
                    lStructSize = Marshal.SizeOf(typeof(OpenFileName)),
                    hwndOwner = IntPtr.Zero,
                    lpstrFilter = filterPtr,
                    nFilterIndex = 1,
                    lpstrFile = filePtr,
                    nMaxFile = maxChars,
                    lpstrTitle = "Select Avatar Image",
                    Flags = OFN_EXPLORER | OFN_FILEMUSTEXIST | OFN_PATHMUSTEXIST | OFN_NOCHANGEDIR | OFN_HIDEREADONLY
                };

                if (GetOpenFileNameW(ref ofn))
                {
                    return Marshal.PtrToStringUni(filePtr);
                }
                return null;
            }
            finally
            {
                if (filterPtr != IntPtr.Zero) Marshal.FreeHGlobal(filterPtr);
                if (filePtr != IntPtr.Zero) Marshal.FreeHGlobal(filePtr);
            }
        }

        private static string OpenLinuxFileDialog()
        {
            string outPath = RunDialogCommand("zenity", "--file-selection --title=\"Select Avatar Image\" --file-filter=\"Images | *.png *.jpg *.jpeg *.PNG *.JPG *.JPEG\"");
            if (!string.IsNullOrEmpty(outPath)) return outPath;
            return RunDialogCommand("kdialog", "--getopenfilename . \"*.png *.jpg *.jpeg | Images\"");
        }

        private static string RunDialogCommand(string exe, string args)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = args,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                using (Process p = Process.Start(psi))
                {
                    if (p == null) return null;
                    string stdout = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(120000);
                    if (p.ExitCode == 0 && !string.IsNullOrWhiteSpace(stdout))
                    {
                        string path = stdout.Trim();
                        if (File.Exists(path)) return path;
                    }
                }
            }
            catch { }
            return null;
        }
    }
}
