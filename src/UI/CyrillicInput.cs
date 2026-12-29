using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using HarmonyLib;
using TMPro;
using UltrakillFullMP.Core;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

namespace UltrakillFullMP.UI
{
    public static class WineCyrillicInput
    {
        private static TMP_FontAsset _cyrillicFallback;
        private static bool _fallbackAttempted;

        // Queue physical key presses during Update() so Wine Cyrillic recovery handles fast typing
        // & key rollover in TMP_InputField.LateUpdate() without dropping characters.
        private struct TrackedKeyPress
        {
            public KeyCode Key;
            public bool Shift;
            public float Time;
        }

        private static readonly Queue<TrackedKeyPress> _trackedKeys = new Queue<TrackedKeyPress>(16);

        // Pending KeyDown observed inside TMP_InputField.KeyPressed with character=='\0' (Wine swallowed WM_CHAR).
        // If no WM_CHAR arrives by the next frame, we recover and insert the character cleanly with zero duplicates.
        private static TMP_InputField _pendingWineField;
        private static KeyCode _pendingWineKey = KeyCode.None;
        private static bool _pendingWineShift;
        private static int _pendingWineFrame = -10;
        private static bool _pendingWineConsumed = true;

        private const string PreloadCyrillicChars =
            "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789 " +
            "!\"#$%&'()*+,-./:;<=>?@[\\]^_`{|}~" +
            "АБВГДЕЁЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯ" +
            "абвгдеёжзийклмнопрстуфхцчшщъыьэюя" +
            "ІіЇїЄєҐґЎў№—–«»…•°±×÷₽₴€£";

        private static readonly (KeyCode Key, char Lower, char Upper)[] RussianJcukenMap =
        {
            (KeyCode.Q, 'й', 'Й'),
            (KeyCode.W, 'ц', 'Ц'),
            (KeyCode.E, 'у', 'У'),
            (KeyCode.R, 'к', 'К'),
            (KeyCode.T, 'е', 'Е'),
            (KeyCode.Y, 'н', 'Н'),
            (KeyCode.U, 'г', 'Г'),
            (KeyCode.I, 'ш', 'Ш'),
            (KeyCode.O, 'щ', 'Щ'),
            (KeyCode.P, 'з', 'З'),
            (KeyCode.LeftBracket, 'х', 'Х'),
            (KeyCode.RightBracket, 'ъ', 'Ъ'),
            (KeyCode.A, 'ф', 'Ф'),
            (KeyCode.S, 'ы', 'Ы'),
            (KeyCode.D, 'в', 'В'),
            (KeyCode.F, 'а', 'А'),
            (KeyCode.G, 'п', 'П'),
            (KeyCode.H, 'р', 'Р'),
            (KeyCode.J, 'о', 'О'),
            (KeyCode.K, 'л', 'Л'),
            (KeyCode.L, 'д', 'Д'),
            (KeyCode.Semicolon, 'ж', 'Ж'),
            (KeyCode.Quote, 'э', 'Э'),
            (KeyCode.Z, 'я', 'Я'),
            (KeyCode.X, 'ч', 'Ч'),
            (KeyCode.C, 'с', 'С'),
            (KeyCode.V, 'м', 'М'),
            (KeyCode.B, 'и', 'И'),
            (KeyCode.N, 'т', 'Т'),
            (KeyCode.M, 'ь', 'Ь'),
            (KeyCode.Comma, 'б', 'Б'),
            (KeyCode.Period, 'ю', 'Ю'),
            (KeyCode.BackQuote, 'ё', 'Ё')
        };

        private static readonly string[] PriorityFontFiles =
        {
            @"Z:\usr\share\fonts\TTF\DejaVuSansMono.ttf",
            @"Z:\usr\share\fonts\TTF\DejaVuSans.ttf",
            @"Z:\usr\share\fonts\truetype\dejavu\DejaVuSansMono.ttf",
            @"Z:\usr\share\fonts\truetype\dejavu\DejaVuSans.ttf",
            @"Z:\usr\share\fonts\truetype\liberation\LiberationMono-Regular.ttf",
            @"Z:\usr\share\fonts\truetype\liberation\LiberationSans-Regular.ttf",
            @"Z:\usr\share\fonts\liberation\LiberationMono-Regular.ttf",
            @"Z:\usr\share\fonts\liberation\LiberationSans-Regular.ttf",
            @"Z:\usr\share\fonts\noto\NotoSans-Regular.ttf",
            "/usr/share/fonts/TTF/DejaVuSansMono.ttf",
            "/usr/share/fonts/TTF/DejaVuSans.ttf",
            "/usr/share/fonts/truetype/dejavu/DejaVuSansMono.ttf",
            "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",
            "/usr/share/fonts/truetype/liberation/LiberationSans-Regular.ttf",
            @"C:\Windows\Fonts\consola.ttf",
            @"C:\Windows\Fonts\arial.ttf",
            @"C:\Windows\Fonts\tahoma.ttf",
            @"C:\Windows\Fonts\segoeui.ttf"
        };

        private static readonly string[] PreferredOsFonts =
        {
            "DejaVu Sans Mono",
            "Liberation Mono",
            "Consolas",
            "DejaVu Sans",
            "Liberation Sans",
            "Noto Sans",
            "Ubuntu",
            "Segoe UI",
            "Tahoma",
            "Arial",
            "FreeSans"
        };

        private static readonly string[] FontFileHints =
        {
            "dejavu", "liberation", "noto", "ubuntu", "freesans", "consola", "cour", "arial", "tahoma", "segoe"
        };

        public static TMP_FontAsset CyrillicFallback => _cyrillicFallback;

        public static void TrackFrameKey()
        {
            if (!PlatformDetector.IsWine) return;
            FlushDroppedWineKey();

            float now = Time.realtimeSinceStartup;
            while (_trackedKeys.Count > 0 && now - _trackedKeys.Peek().Time > 0.30f)
                _trackedKeys.Dequeue();

            bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            for (int i = 0; i < RussianJcukenMap.Length; i++)
            {
                KeyCode k = RussianJcukenMap[i].Key;
                if (Input.GetKeyDown(k))
                {
                    if (_trackedKeys.Count >= 16) _trackedKeys.Dequeue();
                    _trackedKeys.Enqueue(new TrackedKeyPress { Key = k, Shift = shift, Time = now });
                }
            }
        }

        internal static void OnTmpKeyPressed(TMP_InputField field, Event evt)
        {
            if (!PlatformDetector.IsWine || field == null || evt == null || evt.type != EventType.KeyDown)
                return;
            if (evt.control || evt.alt || evt.command)
                return;

            char c = evt.character;
            KeyCode kc = evt.keyCode;

            // Case 1: Wine sent WM_KEYDOWN with character=='\0' for a printable letter/punctuation key.
            // Record it; if WM_CHAR arrives right after, Case 2 marks it consumed. If Wine dropped WM_CHAR,
            // FlushDroppedWineKey() will insert the character 1 frame later!
            if (c == '\0' && IsPrintableLetterOrPunct(kc))
            {
                // If an earlier key was already waiting and never got WM_CHAR, flush it first before overwriting.
                if (!_pendingWineConsumed && _pendingWineKey != KeyCode.None && _pendingWineKey != kc)
                    FlushDroppedWineKey(forceNow: true);

                _pendingWineField = field;
                _pendingWineKey = kc;
                _pendingWineShift = evt.shift;
                _pendingWineFrame = Time.frameCount;
                _pendingWineConsumed = false;
                return;
            }

            // Case 2: Wine sent a character event (WM_CHAR).
            if (c != '\0')
            {
                KeyCode matchKey = kc != KeyCode.None ? kc : (!_pendingWineConsumed ? _pendingWineKey : KeyCode.None);
                bool shift = evt.shift || (!_pendingWineConsumed && _pendingWineShift);
                _pendingWineConsumed = true;

                // If Wine mangled Cyrillic into '?', recover exact character directly from matchKey (zero rollover ambiguity!)
                if (c == '?' && matchKey != KeyCode.None && matchKey != KeyCode.Slash && matchKey != KeyCode.Question &&
                    !(shift && matchKey == KeyCode.Alpha7))
                {
                    char mapped = MapRussianJcuken(matchKey, shift);
                    if (mapped != '\0')
                    {
                        evt.character = mapped;
                    }
                }
            }
        }

        private static void FlushDroppedWineKey(bool forceNow = false)
        {
            if (_pendingWineConsumed || _pendingWineKey == KeyCode.None) return;
            if (!forceNow && Time.frameCount <= _pendingWineFrame + 1) return;

            TMP_InputField field = _pendingWineField;
            KeyCode kc = _pendingWineKey;
            bool shift = _pendingWineShift;
            _pendingWineConsumed = true;
            _pendingWineKey = KeyCode.None;
            _pendingWineField = null;

            if (field == null || !field.isFocused || !field.gameObject.activeInHierarchy) return;

            char recovered = RecoverCharForSpecificKey(kc, shift);
            if (recovered == '\0') return;
            if (field.characterLimit > 0 && field.text.Length >= field.characterLimit) return;

            int pos = Mathf.Clamp(field.stringPosition, 0, field.text.Length);
            int selStart = Mathf.Clamp(Mathf.Min(field.selectionStringAnchorPosition, field.selectionStringFocusPosition), 0, field.text.Length);
            int selEnd = Mathf.Clamp(Mathf.Max(field.selectionStringAnchorPosition, field.selectionStringFocusPosition), 0, field.text.Length);

            string cur = field.text ?? "";
            if (selEnd > selStart)
            {
                cur = cur.Remove(selStart, selEnd - selStart);
                pos = selStart;
            }
            if (field.onValidateInput != null)
            {
                recovered = field.onValidateInput(cur, pos, recovered);
                if (recovered == '\0') return;
            }
            field.text = cur.Insert(pos, recovered.ToString());
            int nextPos = pos + 1;
            field.caretPosition = nextPos;
            field.stringPosition = nextPos;
            field.selectionStringAnchorPosition = nextPos;
            field.selectionStringFocusPosition = nextPos;
        }

        private static bool IsPrintableLetterOrPunct(KeyCode kc)
        {
            if (kc >= KeyCode.A && kc <= KeyCode.Z) return true;
            return kc == KeyCode.LeftBracket || kc == KeyCode.RightBracket ||
                   kc == KeyCode.Semicolon || kc == KeyCode.Quote ||
                   kc == KeyCode.Comma || kc == KeyCode.Period ||
                   kc == KeyCode.BackQuote;
        }

        private static char MapRussianJcuken(KeyCode kc, bool shift)
        {
            bool capsLock = false;
            try { capsLock = (GetKeyState(0x14) & 0x0001) != 0; } catch { }
            for (int i = 0; i < RussianJcukenMap.Length; i++)
            {
                if (RussianJcukenMap[i].Key == kc)
                    return (shift ^ capsLock) ? RussianJcukenMap[i].Upper : RussianJcukenMap[i].Lower;
            }
            return '\0';
        }

        private static char RecoverCharForSpecificKey(KeyCode kc, bool shift)
        {
            uint vk = KeyCodeToVk(kc);
            if (vk != 0u)
            {
                try
                {
                    byte[] state = new byte[256];
                    if (shift) state[0x10] = 0x80; // VK_SHIFT
                    bool capsLock = (GetKeyState(0x14) & 0x0001) != 0;
                    if (capsLock) state[0x14] = 0x01;
                    IntPtr curHkl = GetKeyboardLayout(0);
                    uint scan = MapVirtualKeyExW(vk, 0, curHkl);
                    StringBuilder sb = new StringBuilder(4);
                    int count = ToUnicodeEx(vk, scan, state, sb, sb.Capacity, 4u, curHkl);
                    if (count > 0 && !char.IsControl(sb[0]) && sb[0] != '?')
                        return sb[0];
                }
                catch { }
            }
            // If Wine's active layout is Russian (0x0419) or ToUnicodeEx returned '?', map via JCUKEN
            try
            {
                int langId = (int)((long)GetKeyboardLayout(0) & 0xFFFF);
                if (langId == 0x0419 || langId == 0x0422 || langId == 0x0423)
                    return MapRussianJcuken(kc, shift);
            }
            catch { }
            if (kc >= KeyCode.A && kc <= KeyCode.Z)
            {
                bool caps = false;
                try { caps = (GetKeyState(0x14) & 0x0001) != 0; } catch { }
                char baseCh = (char)('a' + (kc - KeyCode.A));
                return (shift ^ caps) ? char.ToUpperInvariant(baseCh) : baseCh;
            }
            return '\0';
        }

        private static uint KeyCodeToVk(KeyCode kc)
        {
            if (kc >= KeyCode.A && kc <= KeyCode.Z) return (uint)(0x41 + (kc - KeyCode.A));
            return kc switch
            {
                KeyCode.Semicolon => 0xBAu,
                KeyCode.Comma => 0xBCu,
                KeyCode.Period => 0xBEu,
                KeyCode.BackQuote => 0xC0u,
                KeyCode.LeftBracket => 0xDBu,
                KeyCode.RightBracket => 0xDDu,
                KeyCode.Quote => 0xDEu,
                _ => 0u
            };
        }

        public static void EnsureCyrillicFallbackFont(TMP_FontAsset primaryFont)
        {
            if (_cyrillicFallback == null && _fallbackAttempted)
            {
                // Allow retry if fallback asset was somehow invalidated
                _fallbackAttempted = false;
            }
            if (!_fallbackAttempted)
            {
                _fallbackAttempted = true;
                try
                {
                    TMP_FontAsset built = BuildCyrillicTmpFallback(out string srcDesc);
                    if (built != null)
                    {
                        _cyrillicFallback = built;
                        Plugin.Log?.LogInfo($"[Font] Created Cyrillic TMP fallback '{built.name}' from {srcDesc}.");
                    }
                    else
                    {
                        Plugin.Log?.LogWarning("[Font] Could not locate a Cyrillic-capable OS/TTF font for TMP fallback.");
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log?.LogWarning($"[Font] Failed creating Cyrillic fallback font: {ex.Message}");
                }
            }

            if (_cyrillicFallback == null) return;
            ProtectFallbackLifetime(_cyrillicFallback);

            AddFallbackTo(primaryFont, _cyrillicFallback);
            try
            {
                AddFallbackTo(TMP_Settings.defaultFontAsset, _cyrillicFallback);
                if (TMP_Settings.fallbackFontAssets != null)
                {
                    int idx = TMP_Settings.fallbackFontAssets.IndexOf(_cyrillicFallback);
                    if (idx < 0) TMP_Settings.fallbackFontAssets.Insert(0, _cyrillicFallback);
                    else if (idx > 0)
                    {
                        TMP_Settings.fallbackFontAssets.RemoveAt(idx);
                        TMP_Settings.fallbackFontAssets.Insert(0, _cyrillicFallback);
                    }
                }
            }
            catch { }
        }

        private static void AddFallbackTo(TMP_FontAsset target, TMP_FontAsset fallback)
        {
            if (target == null || fallback == null || target == fallback) return;
            if (target.fallbackFontAssetTable == null)
            {
                target.fallbackFontAssetTable = new List<TMP_FontAsset>();
            }
            int idx = target.fallbackFontAssetTable.IndexOf(fallback);
            if (idx < 0)
            {
                target.fallbackFontAssetTable.Insert(0, fallback);
            }
            else if (idx > 0)
            {
                target.fallbackFontAssetTable.RemoveAt(idx);
                target.fallbackFontAssetTable.Insert(0, fallback);
            }
        }

        private static void ProtectFallbackLifetime(TMP_FontAsset fa)
        {
            if (fa == null) return;
            fa.hideFlags = HideFlags.HideAndDontSave;
            if (fa.material != null) fa.material.hideFlags = HideFlags.HideAndDontSave;
            if (fa.sourceFontFile != null) fa.sourceFontFile.hideFlags = HideFlags.HideAndDontSave;
            if (fa.atlasTexture != null) fa.atlasTexture.hideFlags = HideFlags.HideAndDontSave;
            Texture2D[] atlases = fa.atlasTextures;
            if (atlases != null)
            {
                for (int i = 0; i < atlases.Length; i++)
                {
                    if (atlases[i] != null) atlases[i].hideFlags = HideFlags.HideAndDontSave;
                }
            }
        }

        private static TMP_FontAsset BuildCyrillicTmpFallback(out string srcDesc)
        {
            srcDesc = "";
            var tried = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1. Direct TTF file paths (reliable on Arch Linux / Wine / Proton and Windows)
            for (int i = 0; i < PriorityFontFiles.Length; i++)
            {
                string path = PriorityFontFiles[i];
                if (!tried.Add(path)) continue;
                TMP_FontAsset built = TryCreateFromTtfPath(path);
                if (built != null)
                {
                    srcDesc = $"file:'{path}'";
                    return built;
                }
            }

            // 2. Scan system font directories for Cyrillic-capable TTFs
            string[] scanDirs =
            {
                @"Z:\usr\share\fonts",
                "/usr/share/fonts",
                Environment.GetFolderPath(Environment.SpecialFolder.Fonts)
            };
            int maxExtraTries = 25;
            for (int d = 0; d < scanDirs.Length && maxExtraTries > 0; d++)
            {
                string dir = scanDirs[d];
                if (string.IsNullOrEmpty(dir)) continue;
                try
                {
                    if (!Directory.Exists(dir)) continue;
                    string[] files = Directory.GetFiles(dir, "*.ttf", SearchOption.AllDirectories);
                    for (int i = 0; i < files.Length && maxExtraTries > 0; i++)
                    {
                        string path = files[i];
                        if (!tried.Add(path)) continue;
                        string fn = Path.GetFileName(path);
                        bool goodName = false;
                        for (int h = 0; h < FontFileHints.Length; h++)
                        {
                            if (fn.IndexOf(FontFileHints[h], StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                goodName = true;
                                break;
                            }
                        }
                        if (!goodName) continue;
                        maxExtraTries--;
                        TMP_FontAsset built = TryCreateFromTtfPath(path);
                        if (built != null)
                        {
                            srcDesc = $"scan:'{path}'";
                            return built;
                        }
                    }
                }
                catch { }
            }

            // 3. Fallback to OS-installed font names
            string[] installed = null;
            try { installed = Font.GetOSInstalledFontNames(); } catch { }
            if (installed != null && installed.Length > 0)
            {
                for (int p = 0; p < PreferredOsFonts.Length; p++)
                {
                    string want = PreferredOsFonts[p];
                    for (int i = 0; i < installed.Length; i++)
                    {
                        if (!string.Equals(installed[i], want, StringComparison.OrdinalIgnoreCase)) continue;
                        try
                        {
                            Font f = Font.CreateDynamicFontFromOSFont(installed[i], 24);
                            if (f == null) continue;
                            f.hideFlags = HideFlags.HideAndDontSave;
                            TMP_FontAsset built = TryWrapTmpFont(f);
                            if (built != null)
                            {
                                srcDesc = $"os:'{installed[i]}'";
                                return built;
                            }
                            UnityEngine.Object.Destroy(f);
                        }
                        catch { }
                    }
                }
            }

            return null;
        }

        private static TMP_FontAsset TryCreateFromTtfPath(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                Font f = new Font(path);
                f.hideFlags = HideFlags.HideAndDontSave;
                TMP_FontAsset built = TryWrapTmpFont(f);
                if (built == null)
                {
                    UnityEngine.Object.Destroy(f);
                }
                return built;
            }
            catch
            {
                return null;
            }
        }

        private static TMP_FontAsset TryWrapTmpFont(Font f)
        {
            if (f == null) return null;
            try
            {
                // Use 44pt SDF into a single 1024x1024 atlas (fits >350 glyphs cleanly with zero multi-atlas growth)
                TMP_FontAsset tmpFallback = TMP_FontAsset.CreateFontAsset(
                    f, 44, 5, GlyphRenderMode.SDFAA, 1024, 1024, AtlasPopulationMode.Dynamic, false);
                if (tmpFallback == null) return null;
                tmpFallback.name = "UKMP_CyrillicFallback_" + f.name;
                tmpFallback.isMultiAtlasTexturesEnabled = false;

                // Pre-bake full ASCII + Cyrillic + Ukrainian + symbol set while Dynamic
                tmpFallback.TryAddCharacters(PreloadCyrillicChars, out string missing);
                bool hasCyr = tmpFallback.characterLookupTable != null &&
                              tmpFallback.characterLookupTable.ContainsKey('\u042F') &&
                              tmpFallback.characterLookupTable.ContainsKey('\u044F') &&
                              tmpFallback.characterLookupTable.ContainsKey('\u0430');
                bool hasAtlas = tmpFallback.atlasTextures != null &&
                                tmpFallback.atlasTextures.Length > 0 &&
                                tmpFallback.atlasTextures[0] != null &&
                                tmpFallback.atlasTextures[0].width > 0;
                if (!hasCyr || !hasAtlas)
                {
                    UnityEngine.Object.Destroy(tmpFallback);
                    return null;
                }

                // CRITICAL: Lock to Static AFTER pre-baking!
                // Prevents Unity TMP from ever invoking TryAddCharacterInternal at runtime (which throws
                // NullReferenceException on Linux/Wine after scene loads / atlas ticks and blanks out TMP_Text).
                tmpFallback.atlasPopulationMode = AtlasPopulationMode.Static;
                ProtectFallbackLifetime(tmpFallback);
                Plugin.Log?.LogInfo($"[Font] Baked static Cyrillic fallback '{tmpFallback.name}' (glyphs={tmpFallback.characterTable.Count}, missing={missing?.Length ?? 0}, atlas={tmpFallback.atlasTextures[0].width}x{tmpFallback.atlasTextures[0].height}).");
                return tmpFallback;
            }
            catch
            {
                return null;
            }
        }

        public static void AttachLegacy(UnityEngine.UI.InputField field, Func<bool> ignoreCharPredicate = null)
        {
            if (field == null) return;
            UnityEngine.UI.InputField.OnValidateInput prev = field.onValidateInput;
            field.onValidateInput = (string text, int charIndex, char addedChar) =>
            {
                if (ignoreCharPredicate != null && ignoreCharPredicate())
                {
                    return '\0';
                }
                if (PlatformDetector.IsWine && addedChar == '?' &&
                    !Input.GetKey(KeyCode.Slash) && !Input.GetKey(KeyCode.Question))
                {
                    bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                    if (!(shift && Input.GetKey(KeyCode.Alpha7)))
                    {
                        char recovered = TryRecoverCyrillicChar();
                        if (recovered != '\0')
                        {
                            addedChar = recovered;
                        }
                    }
                }
                return prev != null ? prev(text, charIndex, addedChar) : addedChar;
            };
        }

        public static void Attach(TMP_InputField field, Func<bool> ignoreCharPredicate = null)
        {
            if (field == null) return;
            TMP_InputField.OnValidateInput prev = field.onValidateInput;
            field.onValidateInput = (string text, int charIndex, char addedChar) =>
            {
                if (ignoreCharPredicate != null && ignoreCharPredicate())
                {
                    return '\0';
                }
                if (PlatformDetector.IsWine && addedChar == '?' &&
                    !Input.GetKey(KeyCode.Slash) && !Input.GetKey(KeyCode.Question))
                {
                    bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                    // On Russian layout, Shift+7 is literally '?' — keep '?' unless a Cyrillic letter key was just pressed.
                    if (!(shift && Input.GetKey(KeyCode.Alpha7)))
                    {
                        char recovered = TryRecoverCyrillicChar();
                        if (recovered != '\0')
                        {
                            addedChar = recovered;
                        }
                    }
                }
                return prev != null ? prev(text, charIndex, addedChar) : addedChar;
            };
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetKeyboardLayout(uint idThread);

        [DllImport("user32.dll")]
        private static extern bool GetKeyboardState(byte[] lpKeyState);

        [DllImport("user32.dll")]
        private static extern short GetKeyState(int nVirtKey);

        [DllImport("user32.dll")]
        private static extern uint MapVirtualKeyExW(uint uCode, uint uMapType, IntPtr dwhkl);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int ToUnicodeEx(
            uint wVirtKey, uint wScanCode, byte[] lpKeyState,
            [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pwszBuff,
            int cchBuff, uint wFlags, IntPtr dwhkl);

        private static char TryRecoverCyrillicChar()
        {
            bool capsLock = false;
            try { capsLock = (GetKeyState(0x14) & 0x0001) != 0; } catch { }

            // 1. Prefer the exact FIFO-queued key press from Update() so fast typing / key rollover
            // never gets hijacked by an earlier still-held key in GetKeyboardState().
            float now = Time.realtimeSinceStartup;
            while (_trackedKeys.Count > 0)
            {
                TrackedKeyPress press = _trackedKeys.Dequeue();
                if (now - press.Time > 0.30f) continue;
                for (int i = 0; i < RussianJcukenMap.Length; i++)
                {
                    var entry = RussianJcukenMap[i];
                    if (entry.Key == press.Key)
                        return (press.Shift ^ capsLock) ? entry.Upper : entry.Lower;
                }
            }

            // 2. Fallback to Win32 ToUnicodeEx (wFlags=0x4: do not mutate Wine keyboard state)
            try
            {
                byte[] state = new byte[256];
                if (GetKeyboardState(state))
                {
                    IntPtr curHkl = GetKeyboardLayout(0);
                    char ch = ProbeStateWithHkl(state, curHkl);
                    if (ch != '\0') return ch;

                    IntPtr ruHkl = (IntPtr)0x04190419;
                    if (curHkl != ruHkl)
                    {
                        ch = ProbeStateWithHkl(state, ruHkl);
                        if (ch != '\0') return ch;
                    }
                }
            }
            catch { }

            // 3. Last-resort check of currently held physical KeyCode
            bool shiftNow = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            for (int i = 0; i < RussianJcukenMap.Length; i++)
            {
                var entry = RussianJcukenMap[i];
                if (Input.GetKeyDown(entry.Key) || Input.GetKey(entry.Key))
                {
                    return (shiftNow ^ capsLock) ? entry.Upper : entry.Lower;
                }
            }

            return '\0';
        }

        private static char ProbeStateWithHkl(byte[] state, IntPtr hkl)
        {
            for (uint vk = 0x41; vk <= 0x5A; vk++)
            {
                char ch = ProbeVk(vk, state, hkl);
                if (ch != '\0') return ch;
            }
            for (uint vk = 0xBA; vk <= 0xDE; vk++)
            {
                char ch = ProbeVk(vk, state, hkl);
                if (ch != '\0') return ch;
            }
            return ProbeVk(0xC0, state, hkl);
        }

        private static char ProbeVk(uint vk, byte[] state, IntPtr hkl)
        {
            if ((state[vk] & 0x80) == 0) return '\0';
            uint scan = MapVirtualKeyExW(vk, 0, hkl);
            StringBuilder sb = new StringBuilder(4);
            // wFlags = 0x4 prevents ToUnicodeEx from mutating Wine's internal dead-key / keyboard buffer state
            int count = ToUnicodeEx(vk, scan, state, sb, sb.Capacity, 4u, hkl);
            if (count > 0)
            {
                char ch = sb[0];
                if (ch >= '\u0400' && ch <= '\u04FF') return ch;
            }
            return '\0';
        }
    }

    [HarmonyPatch(typeof(TMP_InputField), "KeyPressed")]
    internal static class Patch_TMP_InputField_KeyPressed_Wine
    {
        private static void Prefix(TMP_InputField __instance, Event evt)
        {
            WineCyrillicInput.OnTmpKeyPressed(__instance, evt);
        }
    }

    // Prevent broken dynamic TMP_FontAsset fallbacks on Wine/Linux (or third-party mods) from throwing
    // NullReferenceException inside TryAddCharacterInternal and blanking out the entire TMP_Text mesh.
    [HarmonyPatch(typeof(TMP_FontAsset), "TryAddCharacterInternal")]
    internal static class Patch_TMP_FontAsset_TryAddCharacterInternal_Guard
    {
        private static Exception Finalizer(Exception __exception, ref bool __result, ref TMP_Character character)
        {
            if (__exception is NullReferenceException)
            {
                character = null;
                __result = false;
                return null;
            }
            return __exception;
        }
    }
}
