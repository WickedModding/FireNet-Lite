using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace UltrakillFullMP.UI.FireNet
{
    internal static class FireNetTheme
    {
        // Authentic ULTRAKILL terminal palette: pure pitch black, crisp white, crimson red, gold accent
        public static readonly Color BgObsidian   = new Color(0.00f, 0.00f, 0.00f, 0.82f);
        public static readonly Color BgInset      = new Color(0.00f, 0.00f, 0.00f, 0.68f);
        public static readonly Color BgCard       = new Color(0.05f, 0.05f, 0.05f, 0.86f);
        public static readonly Color BgButton     = new Color(0.00f, 0.00f, 0.00f, 0.72f);
        public static readonly Color BgHover      = new Color(1.00f, 1.00f, 1.00f, 0.16f);

        public static readonly Color AccentEmber  = new Color(0.86f, 0.23f, 0.20f, 1.00f); // ULTRAKILL crimson (#DB3A34)
        public static readonly Color AccentRed    = new Color(0.86f, 0.23f, 0.20f, 1.00f);
        public static readonly Color AccentGold   = new Color(1.00f, 0.80f, 0.16f, 1.00f);
        public static readonly Color AccentGreen  = new Color(0.32f, 0.92f, 0.50f, 1.00f);
        public static readonly Color AccentCyan   = new Color(0.28f, 0.84f, 1.00f, 1.00f);

        public static readonly Color BorderSubtle = new Color(1.00f, 1.00f, 1.00f, 0.32f);
        public static readonly Color BorderBright = new Color(1.00f, 1.00f, 1.00f, 0.95f);
        public static readonly Color BorderDim    = new Color(1.00f, 1.00f, 1.00f, 0.48f);

        public static readonly Color TextMain     = Color.white;
        public static readonly Color TextMuted    = new Color(0.72f, 0.72f, 0.74f, 1.00f);
        public static readonly Color TextDim      = new Color(0.46f, 0.46f, 0.48f, 1.00f);

        private static Sprite _solidSprite;
        private static Sprite _roundedBorderSprite;
        private static Sprite _roundedFillSprite;
        private static Sprite _sharpFrameSprite;
        private static TMP_FontAsset _cachedFont;

        public static Sprite SolidSprite
        {
            get
            {
                if (_solidSprite == null)
                {
                    Texture2D tex = new Texture2D(4, 4, TextureFormat.RGBA32, false);
                    Color32[] px = new Color32[16];
                    for (int i = 0; i < px.Length; i++) px[i] = new Color32(255, 255, 255, 255);
                    tex.SetPixels32(px);
                    tex.Apply(false, true);
                    _solidSprite = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 100f);
                }
                return _solidSprite;
            }
        }

        // Crisp 2px rounded-corner hollow outline (signature ULTRAKILL button/box border!)
        public static Sprite FrameSprite
        {
            get
            {
                if (_roundedBorderSprite == null)
                {
                    const int s = 32;
                    const float r = 8f;
                    const float thick = 2.2f;
                    Texture2D tex = new Texture2D(s, s, TextureFormat.RGBA32, false);
                    tex.filterMode = FilterMode.Bilinear;
                    tex.wrapMode = TextureWrapMode.Clamp;
                    Color32[] px = new Color32[s * s];
                    for (int y = 0; y < s; y++)
                    {
                        for (int x = 0; x < s; x++)
                        {
                            float dx = Math.Max(0f, Math.Max(r - x, x - (s - 1 - r)));
                            float dy = Math.Max(0f, Math.Max(r - y, y - (s - 1 - r)));
                            float d = Mathf.Sqrt(dx * dx + dy * dy);
                            float outer = Mathf.Clamp01(r + 0.5f - d);
                            float inner = Mathf.Clamp01((r - thick) + 0.5f - d);
                            float a = Mathf.Clamp01(outer - inner);
                            px[y * s + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                        }
                    }
                    tex.SetPixels32(px);
                    tex.Apply(false, true);
                    _roundedBorderSprite = Sprite.Create(tex, new Rect(0, 0, s, s), new Vector2(0.5f, 0.5f), 100f, 0u, SpriteMeshType.FullRect, new Vector4(11, 11, 11, 11));
                }
                return _roundedBorderSprite;
            }
        }

        // Rounded solid fill matching FrameSprite's exact corner radius
        public static Sprite PillSprite
        {
            get
            {
                if (_roundedFillSprite == null)
                {
                    const int s = 32;
                    const float r = 8f;
                    Texture2D tex = new Texture2D(s, s, TextureFormat.RGBA32, false);
                    tex.filterMode = FilterMode.Bilinear;
                    tex.wrapMode = TextureWrapMode.Clamp;
                    Color32[] px = new Color32[s * s];
                    for (int y = 0; y < s; y++)
                    {
                        for (int x = 0; x < s; x++)
                        {
                            float dx = Math.Max(0f, Math.Max(r - x, x - (s - 1 - r)));
                            float dy = Math.Max(0f, Math.Max(r - y, y - (s - 1 - r)));
                            float a = Mathf.Clamp01(r + 0.5f - Mathf.Sqrt(dx * dx + dy * dy));
                            px[y * s + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                        }
                    }
                    tex.SetPixels32(px);
                    tex.Apply(false, true);
                    _roundedFillSprite = Sprite.Create(tex, new Rect(0, 0, s, s), new Vector2(0.5f, 0.5f), 100f, 0u, SpriteMeshType.FullRect, new Vector4(11, 11, 11, 11));
                }
                return _roundedFillSprite;
            }
        }

        public static Sprite SharpFrameSprite
        {
            get
            {
                if (_sharpFrameSprite == null)
                {
                    const int s = 16;
                    Texture2D tex = new Texture2D(s, s, TextureFormat.RGBA32, false);
                    tex.filterMode = FilterMode.Point;
                    Color32[] px = new Color32[s * s];
                    for (int y = 0; y < s; y++)
                    {
                        for (int x = 0; x < s; x++)
                        {
                            bool edge = x <= 1 || y <= 1 || x >= s - 2 || y >= s - 2;
                            px[y * s + x] = edge ? new Color32(255, 255, 255, 255) : new Color32(0, 0, 0, 0);
                        }
                    }
                    tex.SetPixels32(px);
                    tex.Apply(false, true);
                    _sharpFrameSprite = Sprite.Create(tex, new Rect(0, 0, s, s), new Vector2(0.5f, 0.5f), 100f, 0u, SpriteMeshType.FullRect, new Vector4(3, 3, 3, 3));
                }
                return _sharpFrameSprite;
            }
        }

        public static TMP_FontAsset Font
        {
            get
            {
                if (_cachedFont != null) return _cachedFont;
                TMP_FontAsset fallback = null;
                TMP_FontAsset[] all = Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
                for (int i = 0; i < all.Length; i++)
                {
                    TMP_FontAsset f = all[i];
                    if (f == null) continue;
                    if (f.name.IndexOf("VCR", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        _cachedFont = f;
                        return _cachedFont;
                    }
                    if (fallback == null) fallback = f;
                }
                _cachedFont = TMP_Settings.defaultFontAsset != null ? TMP_Settings.defaultFontAsset : fallback;
                return _cachedFont;
            }
        }

        public static void SetStretch(RectTransform rt, float left = 0f, float bottom = 0f, float right = 0f, float top = 0f)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(right, top);
        }

        // Authentic ULTRAKILL card: pure dark translucent fill + crisp rounded white outline (NO orange stripe!)
        public static GameObject CreateCard(
            Transform parent, string name, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size,
            string dragKey = null, Color? borderColor = null)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = pivot;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;

            Image bg = go.GetComponent<Image>();
            bg.sprite = PillSprite;
            bg.type = Image.Type.Sliced;
            bg.color = BgObsidian;
            bg.raycastTarget = true;

            GameObject frame = new GameObject("Frame", typeof(RectTransform), typeof(Image));
            frame.transform.SetParent(go.transform, false);
            SetStretch(frame.GetComponent<RectTransform>());
            Image fImg = frame.GetComponent<Image>();
            fImg.sprite = FrameSprite;
            fImg.type = Image.Type.Sliced;
            fImg.color = borderColor ?? BorderBright;
            fImg.raycastTarget = false;

            if (!string.IsNullOrEmpty(dragKey))
            {
                FireNetDragger.Attach(go, dragKey, pos);
            }
            return go;
        }

        public static Transform AddVerticalBody(GameObject card, float padL = 16f, float padR = 16f, float padT = 14f, float padB = 14f, float spacing = 8f)
        {
            GameObject body = new GameObject("Body", typeof(RectTransform), typeof(VerticalLayoutGroup));
            body.transform.SetParent(card.transform, false);
            SetStretch(body.GetComponent<RectTransform>(), padL, padB, -padR, -padT);
            VerticalLayoutGroup vlg = body.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = spacing;
            vlg.childAlignment = TextAnchor.UpperCenter;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            return body.transform;
        }

        public static TextMeshProUGUI CreateText(
            Transform parent, string text, float size, Color color,
            TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft, bool wrap = false)
        {
            GameObject go = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            TextMeshProUGUI tmp = go.GetComponent<TextMeshProUGUI>();
            if (Font != null) tmp.font = Font;
            tmp.text = text ?? "";
            tmp.fontSize = size;
            tmp.color = color;
            tmp.alignment = align;
            tmp.enableWordWrapping = wrap;
            tmp.richText = true;
            tmp.raycastTarget = false;
            return tmp;
        }

        public static GameObject CreateRule(Transform parent, float height = 2f, Color? color = null)
        {
            GameObject line = new GameObject("Rule", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            line.transform.SetParent(parent, false);
            LayoutElement le = line.GetComponent<LayoutElement>();
            le.preferredHeight = height;
            le.minHeight = height;
            le.flexibleHeight = 0f;
            Image img = line.GetComponent<Image>();
            img.sprite = SolidSprite;
            img.color = color ?? Color.white;
            img.raycastTarget = false;
            return line;
        }

        public static TextMeshProUGUI AddSectionHeader(Transform parent, string title, string rightTag = null)
        {
            GameObject row = new GameObject("Header_" + title, typeof(RectTransform), typeof(LayoutElement));
            row.transform.SetParent(parent, false);
            LayoutElement le = row.GetComponent<LayoutElement>();
            le.preferredHeight = 28f;
            le.minHeight = 28f;

            TextMeshProUGUI lbl = CreateText(row.transform, $"-- {title} --", 17f, TextMain, TextAlignmentOptions.Center);
            SetStretch(lbl.rectTransform, 0f, 5f, 0f, 0f);

            GameObject line = new GameObject("Line", typeof(RectTransform), typeof(Image));
            line.transform.SetParent(row.transform, false);
            RectTransform lRt = line.GetComponent<RectTransform>();
            lRt.anchorMin = new Vector2(0f, 0f);
            lRt.anchorMax = new Vector2(1f, 0f);
            lRt.pivot = new Vector2(0.5f, 0f);
            lRt.anchoredPosition = Vector2.zero;
            lRt.sizeDelta = new Vector2(0f, 1.5f);
            Image lImg = line.GetComponent<Image>();
            lImg.sprite = SolidSprite;
            lImg.color = new Color(1f, 1f, 1f, 0.72f);
            lImg.raycastTarget = false;

            return lbl;
        }

        public static GameObject CreateHRow(Transform parent, string name, float height, float spacing = 8f)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            go.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, height);
            LayoutElement le = go.GetComponent<LayoutElement>();
            le.preferredHeight = height;
            le.minHeight = height;

            HorizontalLayoutGroup hlg = go.GetComponent<HorizontalLayoutGroup>();
            hlg.spacing = spacing;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;
            return go;
        }

        // Authentic ULTRAKILL outlined rounded button (white outline or crimson outline, crisp hover tint)
        public static Button CreateButton(
            Transform parent, string label, Action onClick, bool primary = false,
            float height = 38f, float fontSize = 16f, float fixedWidth = 0f, Color? customOutline = null)
        {
            GameObject go = new GameObject("Btn_" + label, typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            go.GetComponent<RectTransform>().sizeDelta = new Vector2(fixedWidth > 0f ? fixedWidth : 0f, height);

            LayoutElement le = go.GetComponent<LayoutElement>();
            le.preferredHeight = height;
            le.minHeight = height;
            if (fixedWidth > 0f) { le.preferredWidth = fixedWidth; le.minWidth = fixedWidth; le.flexibleWidth = 0f; }
            else le.flexibleWidth = 1f;

            Image bg = go.GetComponent<Image>();
            bg.sprite = PillSprite;
            bg.type = Image.Type.Sliced;
            bg.color = BgButton;

            Color borderCol = customOutline ?? (primary ? AccentRed : BorderBright);
            GameObject border = new GameObject("Border", typeof(RectTransform), typeof(Image));
            border.transform.SetParent(go.transform, false);
            SetStretch(border.GetComponent<RectTransform>());
            Image bImg = border.GetComponent<Image>();
            bImg.sprite = FrameSprite;
            bImg.type = Image.Type.Sliced;
            bImg.color = borderCol;
            bImg.raycastTarget = false;

            TextMeshProUGUI txt = CreateText(go.transform, label, fontSize, TextMain, TextAlignmentOptions.Center);
            SetStretch(txt.rectTransform, 8f, 0f, -8f, 0f);

            Button btn = go.GetComponent<Button>();
            btn.targetGraphic = bg;
            btn.transition = Selectable.Transition.None;
            btn.navigation = new Navigation { mode = Navigation.Mode.None };

            var hover = go.AddComponent<UkButtonHover>();
            hover.Bg = bg;
            hover.Border = bImg;
            hover.Label = txt;
            hover.OwnerButton = btn;
            hover.Primary = primary;
            hover.OutlineColor = borderCol;

            if (onClick != null) btn.onClick.AddListener(() => onClick());
            return btn;
        }

        // Authentic ULTRAKILL navigation tab button (solid white fill + black text when active, black + white border when inactive!)
        public static Button CreateNavTabButton(Transform parent, string label, Action onClick, float height = 44f, float fontSize = 16f)
        {
            Button btn = CreateButton(parent, label, onClick, false, height, fontSize);
            return btn;
        }

        public static void SetNavTabActive(Button btn, bool active)
        {
            if (btn == null) return;
            UkButtonHover h = btn.GetComponent<UkButtonHover>();
            if (h != null) h.SetActiveTab(active);
        }

        public static TMP_InputField CreateInput(
            Transform parent, string placeholder, string initial, Action<string> onChanged,
            float height = 36f, float fontSize = 15f, float fixedWidth = 0f, int charLimit = 64)
        {
            GameObject go = new GameObject("Input", typeof(RectTransform), typeof(Image), typeof(TMP_InputField), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            go.GetComponent<RectTransform>().sizeDelta = new Vector2(fixedWidth > 0f ? fixedWidth : 0f, height);

            LayoutElement le = go.GetComponent<LayoutElement>();
            le.preferredHeight = height;
            le.minHeight = height;
            if (fixedWidth > 0f) { le.preferredWidth = fixedWidth; le.minWidth = fixedWidth; le.flexibleWidth = 0f; }
            else le.flexibleWidth = 1f;

            Image bg = go.GetComponent<Image>();
            bg.sprite = PillSprite;
            bg.type = Image.Type.Sliced;
            bg.color = BgInset;

            GameObject border = new GameObject("Border", typeof(RectTransform), typeof(Image));
            border.transform.SetParent(go.transform, false);
            SetStretch(border.GetComponent<RectTransform>());
            Image bImg = border.GetComponent<Image>();
            bImg.sprite = FrameSprite;
            bImg.type = Image.Type.Sliced;
            bImg.color = BorderBright;
            bImg.raycastTarget = false;

            GameObject vp = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
            vp.transform.SetParent(go.transform, false);
            RectTransform vpRt = vp.GetComponent<RectTransform>();
            SetStretch(vpRt, 12f, 3f, -12f, -3f);

            TextMeshProUGUI ph = CreateText(vp.transform, placeholder, fontSize, TextDim, TextAlignmentOptions.MidlineLeft);
            SetStretch(ph.rectTransform);
            TextMeshProUGUI tx = CreateText(vp.transform, "", fontSize, TextMain, TextAlignmentOptions.MidlineLeft);
            SetStretch(tx.rectTransform);
            tx.richText = false;

            TMP_InputField field = go.GetComponent<TMP_InputField>();
            field.textViewport = vpRt;
            field.textComponent = tx;
            field.placeholder = ph;
            if (Font != null) field.fontAsset = Font;
            field.pointSize = fontSize;
            field.characterLimit = charLimit;
            field.lineType = TMP_InputField.LineType.SingleLine;
            field.caretColor = Color.white;
            field.selectionColor = new Color(1f, 1f, 1f, 0.25f);
            field.text = initial ?? "";
            if (onChanged != null) field.onValueChanged.AddListener(v => onChanged(v));
            return field;
        }

        // Authentic ULTRAKILL square rounded checkbox (white outline + crisp X / filled inner square when ON!)
        public static Toggle CreateToggleRow(Transform parent, string label, bool initial, Action<bool> onChanged, float height = 32f)
        {
            GameObject row = CreateHRow(parent, "Toggle_" + label, height, 8f);

            TextMeshProUGUI lbl = CreateText(row.transform, label, 15f, TextMain, TextAlignmentOptions.MidlineLeft);
            LayoutElement lLe = lbl.gameObject.AddComponent<LayoutElement>();
            lLe.flexibleWidth = 1f;
            lLe.preferredHeight = height;

            GameObject box = new GameObject("CheckBox", typeof(RectTransform), typeof(Image), typeof(Toggle), typeof(LayoutElement));
            box.transform.SetParent(row.transform, false);
            LayoutElement bLe = box.GetComponent<LayoutElement>();
            bLe.preferredWidth = 28f;
            bLe.minWidth = 28f;
            bLe.preferredHeight = 28f;
            bLe.minHeight = 28f;
            bLe.flexibleWidth = 0f;

            Image bgImg = box.GetComponent<Image>();
            bgImg.sprite = PillSprite;
            bgImg.type = Image.Type.Sliced;
            bgImg.color = BgInset;

            GameObject brd = new GameObject("Border", typeof(RectTransform), typeof(Image));
            brd.transform.SetParent(box.transform, false);
            SetStretch(brd.GetComponent<RectTransform>());
            Image brdImg = brd.GetComponent<Image>();
            brdImg.sprite = FrameSprite;
            brdImg.type = Image.Type.Sliced;
            brdImg.color = BorderBright;
            brdImg.raycastTarget = false;

            TextMeshProUGUI mark = CreateText(box.transform, "X", 17f, Color.white, TextAlignmentOptions.Center);
            mark.gameObject.name = "Mark";
            SetStretch(mark.rectTransform);
            mark.enabled = initial;

            Toggle tog = box.GetComponent<Toggle>();
            tog.targetGraphic = bgImg;
            tog.graphic = null;
            tog.navigation = new Navigation { mode = Navigation.Mode.None };
            tog.SetIsOnWithoutNotify(initial);
            tog.onValueChanged.AddListener(v =>
            {
                mark.enabled = v;
                onChanged?.Invoke(v);
            });
            return tog;
        }

        public static void SyncToggleVisual(Toggle tog, bool value)
        {
            if (tog == null) return;
            tog.SetIsOnWithoutNotify(value);
            Transform m = tog.transform.Find("Mark");
            if (m != null)
            {
                TextMeshProUGUI t = m.GetComponent<TextMeshProUGUI>();
                if (t != null) t.enabled = value;
            }
        }

        // Authentic ULTRAKILL clean white slider
        public static Slider CreateSliderRow(
            Transform parent, string label, float min, float max, float initial, bool wholeNumbers,
            Func<float, string> formatter, Action<float> onChanged, out TextMeshProUGUI valueText)
        {
            GameObject wrap = new GameObject("Slider_" + label, typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
            wrap.transform.SetParent(parent, false);
            LayoutElement wLe = wrap.GetComponent<LayoutElement>();
            wLe.preferredHeight = 46f;
            wLe.minHeight = 46f;
            VerticalLayoutGroup vlg = wrap.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 4f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            GameObject top = CreateHRow(wrap.transform, "Top", 20f, 4f);
            TextMeshProUGUI lbl = CreateText(top.transform, label, 14f, TextMain, TextAlignmentOptions.MidlineLeft);
            lbl.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            valueText = CreateText(top.transform, formatter != null ? formatter(initial) : initial.ToString("0"), 14f, Color.white, TextAlignmentOptions.MidlineRight);
            LayoutElement vLe = valueText.gameObject.AddComponent<LayoutElement>();
            vLe.preferredWidth = 72f;
            vLe.flexibleWidth = 0f;

            GameObject sGo = new GameObject("Bar", typeof(RectTransform), typeof(Slider), typeof(LayoutElement));
            sGo.transform.SetParent(wrap.transform, false);
            LayoutElement sLe = sGo.GetComponent<LayoutElement>();
            sLe.preferredHeight = 20f;
            sLe.minHeight = 20f;

            GameObject track = new GameObject("Track", typeof(RectTransform), typeof(Image));
            track.transform.SetParent(sGo.transform, false);
            SetStretch(track.GetComponent<RectTransform>(), 0f, 4f, 0f, -4f);
            Image tImg = track.GetComponent<Image>();
            tImg.sprite = FrameSprite;
            tImg.type = Image.Type.Sliced;
            tImg.color = BorderBright;

            GameObject fillArea = new GameObject("FillArea", typeof(RectTransform));
            fillArea.transform.SetParent(sGo.transform, false);
            SetStretch(fillArea.GetComponent<RectTransform>(), 2f, 6f, -2f, -6f);

            GameObject fill = new GameObject("Fill", typeof(RectTransform), typeof(Image));
            fill.transform.SetParent(fillArea.transform, false);
            RectTransform fRt = fill.GetComponent<RectTransform>();
            fRt.sizeDelta = Vector2.zero;
            Image fImg = fill.GetComponent<Image>();
            fImg.sprite = SolidSprite;
            fImg.color = new Color(1f, 1f, 1f, 0.35f);

            GameObject handleArea = new GameObject("HandleArea", typeof(RectTransform));
            handleArea.transform.SetParent(sGo.transform, false);
            SetStretch(handleArea.GetComponent<RectTransform>(), 7f, 0f, -7f, 0f);

            GameObject handle = new GameObject("Handle", typeof(RectTransform), typeof(Image));
            handle.transform.SetParent(handleArea.transform, false);
            RectTransform hRt = handle.GetComponent<RectTransform>();
            hRt.sizeDelta = new Vector2(12f, 18f);
            Image hImg = handle.GetComponent<Image>();
            hImg.sprite = SolidSprite;
            hImg.color = Color.white;

            Slider sl = sGo.GetComponent<Slider>();
            sl.fillRect = fRt;
            sl.handleRect = hRt;
            sl.targetGraphic = hImg;
            sl.minValue = min;
            sl.maxValue = max;
            sl.wholeNumbers = wholeNumbers;
            sl.navigation = new Navigation { mode = Navigation.Mode.None };
            sl.SetValueWithoutNotify(initial);

            TextMeshProUGUI valRef = valueText;
            sl.onValueChanged.AddListener(v =>
            {
                if (valRef != null) valRef.text = formatter != null ? formatter(v) : v.ToString("0");
                onChanged?.Invoke(v);
            });
            return sl;
        }

        public static Button CreateCycleRow(Transform parent, string label, string initialValue, Action onCycle, out TextMeshProUGUI valueLabel, float height = 34f, float btnWidth = 170f)
        {
            GameObject row = CreateHRow(parent, "Cycle_" + label, height, 8f);
            TextMeshProUGUI lbl = CreateText(row.transform, label, 14.5f, TextMain, TextAlignmentOptions.MidlineLeft);
            lbl.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            Button btn = CreateButton(row.transform, initialValue, onCycle, primary: false, height: height - 2f, fontSize: 14f, fixedWidth: btnWidth);
            valueLabel = btn.GetComponentInChildren<TextMeshProUGUI>();
            return btn;
        }

        public static ScrollRect CreateScrollList(Transform parent, string name, float height, out Transform content, float spacing = 8f, bool drawBorder = true)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(ScrollRect), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            go.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, height);
            LayoutElement le = go.GetComponent<LayoutElement>();
            le.preferredHeight = height;
            le.minHeight = Math.Min(height, 80f);
            le.flexibleHeight = 1f;

            Image bg = go.GetComponent<Image>();
            bg.sprite = PillSprite;
            bg.type = Image.Type.Sliced;
            bg.color = BgInset;

            if (drawBorder)
            {
                GameObject border = new GameObject("Border", typeof(RectTransform), typeof(Image));
                border.transform.SetParent(go.transform, false);
                SetStretch(border.GetComponent<RectTransform>());
                Image bImg = border.GetComponent<Image>();
                bImg.sprite = FrameSprite;
                bImg.type = Image.Type.Sliced;
                bImg.color = BorderBright;
                bImg.raycastTarget = false;
            }

            GameObject vp = new GameObject("Viewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D));
            vp.transform.SetParent(go.transform, false);
            RectTransform vpRt = vp.GetComponent<RectTransform>();
            SetStretch(vpRt, 10f, 10f, -10f, -10f);
            Image vpImg = vp.GetComponent<Image>();
            vpImg.color = new Color(0f, 0f, 0f, 0f);
            vpImg.raycastTarget = true;

            GameObject cont = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            cont.transform.SetParent(vp.transform, false);
            RectTransform cRt = cont.GetComponent<RectTransform>();
            cRt.anchorMin = new Vector2(0f, 1f);
            cRt.anchorMax = new Vector2(1f, 1f);
            cRt.pivot = new Vector2(0.5f, 1f);
            cRt.anchoredPosition = Vector2.zero;
            cRt.sizeDelta = Vector2.zero;

            VerticalLayoutGroup vlg = cont.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = spacing;
            vlg.childAlignment = TextAnchor.UpperCenter;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            ContentSizeFitter csf = cont.GetComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            ScrollRect sr = go.GetComponent<ScrollRect>();
            sr.viewport = vpRt;
            sr.content = cRt;
            sr.horizontal = false;
            sr.vertical = true;
            sr.inertia = false;
            sr.scrollSensitivity = 0f;
            sr.movementType = ScrollRect.MovementType.Clamped;

            UkScrollWheelHelper wheel = go.AddComponent<UkScrollWheelHelper>();
            wheel.Scroll = sr;
            wheel.HitArea = go.GetComponent<RectTransform>();
            wheel.PixelsPerNotch = 84f;

            content = cont.transform;
            return sr;
        }
    }

    internal sealed class UkButtonHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
    {
        public Image Bg;
        public Image Border;
        public TextMeshProUGUI Label;
        public Button OwnerButton;
        public bool Primary;
        public Color OutlineColor = Color.white;

        private bool _activeTab;
        private bool _hovered;
        private bool _pressed;

        public void SetActiveTab(bool active)
        {
            _activeTab = active;
            ApplyInstant();
        }

        public void OnPointerEnter(PointerEventData e) { _hovered = true; }
        public void OnPointerExit(PointerEventData e) { _hovered = false; _pressed = false; }
        public void OnPointerDown(PointerEventData e) { _pressed = true; }
        public void OnPointerUp(PointerEventData e) { _pressed = false; }

        private void OnDisable()
        {
            _hovered = false;
            _pressed = false;
            ApplyInstant();
        }

        private void ComputeTargets(out Color bg, out Color txt, out Color brd)
        {
            bool interactable = OwnerButton == null || OwnerButton.interactable;
            if (!interactable)
            {
                bg = new Color(0f, 0f, 0f, 0.45f);
                txt = new Color(1f, 1f, 1f, 0.38f);
                brd = new Color(OutlineColor.r, OutlineColor.g, OutlineColor.b, 0.38f);
                return;
            }
            if (_activeTab)
            {
                bg = Color.white;
                txt = Color.black;
                brd = Color.white;
                return;
            }
            if (_hovered || _pressed)
            {
                float mul = _pressed ? 0.78f : 1f;
                if (Primary)
                {
                    bg = new Color(FireNetTheme.AccentRed.r * mul, FireNetTheme.AccentRed.g * mul, FireNetTheme.AccentRed.b * mul, 0.96f);
                    txt = Color.white;
                    brd = FireNetTheme.AccentRed;
                }
                else
                {
                    bg = new Color(mul, mul, mul, 0.96f);
                    txt = Color.black;
                    brd = Color.white;
                }
                return;
            }
            bg = FireNetTheme.BgButton;
            txt = Color.white;
            brd = OutlineColor;
        }

        private void ApplyInstant()
        {
            if (Bg == null || Label == null) return;
            ComputeTargets(out Color bg, out Color txt, out Color brd);
            Bg.color = bg;
            Label.color = txt;
            if (Border != null) Border.color = brd;
        }

        private void Update()
        {
            if (Bg == null || Label == null) return;
            float dt = Mathf.Clamp01(Time.unscaledDeltaTime * 16f);
            ComputeTargets(out Color bg, out Color txt, out Color brd);
            Bg.color = Color.Lerp(Bg.color, bg, dt);
            Label.color = Color.Lerp(Label.color, txt, dt);
            if (Border != null) Border.color = Color.Lerp(Border.color, brd, dt);
        }
    }

    public sealed class FireNetDragger : MonoBehaviour, IPointerDownHandler, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        private static readonly List<FireNetDragger> All = new List<FireNetDragger>(16);

        private RectTransform _target;
        private Canvas _canvas;
        private string _prefKey;
        private Vector2 _defaultPos;
        private Vector2 _startAnchored;
        private Vector2 _startPointer;
        private bool _dragging;

        public static void Attach(GameObject panel, string key, Vector2 defaultPos)
        {
            if (panel == null) return;
            FireNetDragger d = panel.GetComponent<FireNetDragger>() ?? panel.AddComponent<FireNetDragger>();
            d._target = panel.GetComponent<RectTransform>();
            d._prefKey = "FireNet.CardPos." + key;
            d._defaultPos = defaultPos;
            if (!All.Contains(d)) All.Add(d);

            if (PlayerPrefs.HasKey(d._prefKey + ".x") && PlayerPrefs.HasKey(d._prefKey + ".y"))
            {
                d._target.anchoredPosition = new Vector2(
                    PlayerPrefs.GetFloat(d._prefKey + ".x", defaultPos.x),
                    PlayerPrefs.GetFloat(d._prefKey + ".y", defaultPos.y));
            }
        }

        public static void ResetAll()
        {
            for (int i = All.Count - 1; i >= 0; i--)
            {
                FireNetDragger d = All[i];
                if (d == null || d._target == null) { All.RemoveAt(i); continue; }
                PlayerPrefs.DeleteKey(d._prefKey + ".x");
                PlayerPrefs.DeleteKey(d._prefKey + ".y");
                d._target.anchoredPosition = d._defaultPos;
            }
            PlayerPrefs.Save();
        }

        private void OnDestroy() => All.Remove(this);

        public void OnPointerDown(PointerEventData eventData)
        {
            if (_target != null) _target.SetAsLastSibling();
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left || _target == null) return;
            _canvas = GetComponentInParent<Canvas>();
            if (_canvas == null) return;

            RectTransform parentRt = _target.parent as RectTransform;
            if (parentRt == null) return;
            Camera cam = _canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : _canvas.worldCamera;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(parentRt, eventData.position, cam, out _startPointer))
            {
                _startAnchored = _target.anchoredPosition;
                _dragging = true;
            }
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (!_dragging || _target == null || _canvas == null) return;
            RectTransform parentRt = _target.parent as RectTransform;
            if (parentRt == null) return;
            Camera cam = _canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : _canvas.worldCamera;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(parentRt, eventData.position, cam, out Vector2 cur))
            {
                _target.anchoredPosition = _startAnchored + (cur - _startPointer);
            }
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (!_dragging || _target == null) return;
            _dragging = false;
            PlayerPrefs.SetFloat(_prefKey + ".x", _target.anchoredPosition.x);
            PlayerPrefs.SetFloat(_prefKey + ".y", _target.anchoredPosition.y);
            PlayerPrefs.Save();
        }
    }

    public sealed class FireNetPanelFader : MonoBehaviour
    {
        public CanvasGroup Group;
        public Func<bool> TargetVisible;
        public float TargetAlpha;
        public float Speed = 12f;

        private void Update()
        {
            if (Group == null) return;
            float goal = TargetVisible != null ? (TargetVisible() ? 1f : 0f) : TargetAlpha;
            float diff = Mathf.Abs(Group.alpha - goal);
            if (diff <= 0.002f)
            {
                if (Group.alpha != goal) Group.alpha = goal;
                return;
            }
            Group.alpha = Mathf.Lerp(Group.alpha, goal, Mathf.Clamp01(Time.unscaledDeltaTime * Speed));
        }
    }

    public enum FireNetSurfaceKind : byte
    {
        Back = 0,
        BorderLarge = 1,
        BorderSmall = 2,
        Fill = 3,
        Mark = 4,
        Dash = 5
    }

    internal static class FireNetSurface
    {
        public static readonly Color White   = FireNetTheme.TextMain;
        public static readonly Color Light   = FireNetTheme.TextMuted;
        public static readonly Color Heavy   = FireNetTheme.TextDim;
        public static readonly Color Red     = FireNetTheme.AccentRed;
        public static readonly Color Semi    = FireNetTheme.BgObsidian;
        public static readonly Color Invi    = new Color(0f, 0f, 0f, 0.72f);
        public static readonly Color InputBg = FireNetTheme.BgInset;

        public const string YellowHex = "#FFCC29";
        public const string LightHex  = "#B8B8BC";
        public const string RedHex    = "#DB3A34";
        public const string GreenHex  = "#52EB80";
        public const string OrangeHex = "#FF8C24";
        public const string CoralHex  = "#FF6E5A";

        public static ColorBlock ButtonColors
        {
            get
            {
                ColorBlock cb = ColorBlock.defaultColorBlock;
                cb.normalColor = Color.white;
                cb.highlightedColor = new Color(1.15f, 1.15f, 1.15f, 1f);
                cb.pressedColor = new Color(0.80f, 0.80f, 0.80f, 1f);
                cb.selectedColor = Color.white;
                cb.disabledColor = new Color(0.45f, 0.45f, 0.45f, 0.60f);
                cb.fadeDuration = 0.06f;
                return cb;
            }
        }

        public static void Apply(Image img, FireNetSurfaceKind kind, Color color, float ppu = 1f)
        {
            if (img == null) return;
            switch (kind)
            {
                case FireNetSurfaceKind.BorderLarge:
                case FireNetSurfaceKind.BorderSmall:
                    img.sprite = FireNetTheme.FrameSprite;
                    img.type = Image.Type.Sliced;
                    break;
                case FireNetSurfaceKind.Fill:
                case FireNetSurfaceKind.Mark:
                    img.sprite = FireNetTheme.PillSprite;
                    img.type = Image.Type.Sliced;
                    break;
                default:
                    img.sprite = FireNetTheme.SolidSprite;
                    img.type = Image.Type.Simple;
                    break;
            }
            img.color = color;
        }
    }
}
