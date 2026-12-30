using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using HarmonyLib;
using TMPro;
using UltrakillFullMP.Core;
using UltrakillFullMP.Net;
using UnityEngine;
using UnityEngine.UI;

namespace UltrakillFullMP.Sync.Combat
{
    public sealed class PlayerLevelStat
    {
        public byte Id;
        public string Name;
        public Color32 WingColor;
        public int Kills;
        public int Style;
        public int Deaths;
    }

    public sealed class StyleAndStatsSync
    {
        private readonly SessionManager _session;
        private readonly List<PlayerLevelStat> _lastBreakdown = new List<PlayerLevelStat>();
        private float _nextSendTime;
        private float _nextDirtySendTime;
        private int _pendingClientStyleDelta;
        private float _nextClientStyleFlushAt;
        private bool _dirty;

        private int _teamKills;
        private int _lastObservedSmKills;
        private int _teamStyle;
        private float _teamSeconds;
        private int _teamRestarts;
        private bool _teamTookDamage;
        private readonly HashSet<uint> _countedEnemyIds = new HashSet<uint>();
        private readonly HashSet<uint> _checkpointCountedEnemyIds = new HashSet<uint>();
        private readonly Dictionary<byte, int> _checkpointPlayerKills = new Dictionary<byte, int>();

        private sealed class PlayerCardWidgets
        {
            public GameObject Root;
            public LayoutElement RootLe;
            public GameObject HeaderGo;
            public LayoutElement HeaderLe;
            public Image AccentBar;
            public TextMeshProUGUI NameText;
            public TextMeshProUGUI BadgeText;
            public GameObject KillsRowGo;
            public LayoutElement KillsRowLe;
            public TextMeshProUGUI KillsValText;
            public GameObject StyleRowGo;
            public LayoutElement StyleRowLe;
            public TextMeshProUGUI StyleValText;
            public GameObject DeathsRowGo;
            public LayoutElement DeathsRowLe;
            public TextMeshProUGUI DeathsValText;
        }

        private sealed class CompactRowWidgets
        {
            public GameObject Root;
            public LayoutElement RootLe;
            public Image AccentBar;
            public TextMeshProUGUI NameText;
            public TextMeshProUGUI KillsText;
            public TextMeshProUGUI StyleText;
            public TextMeshProUGUI DeathsText;
        }

        private GameObject _finalRankPanelGo;
        private Transform _rowsContainer;
        private TextMeshProUGUI _headerSubText;
        private GameObject _compactHeaderGo;
        private readonly List<PlayerCardWidgets> _cardPool = new List<PlayerCardWidgets>(4);
        private readonly List<CompactRowWidgets> _compactPool = new List<CompactRowWidgets>(8);
        private Sprite _rowBgSprite;
        private Image.Type _rowBgType = Image.Type.Simple;
        private Color _rowBgColor = new Color(0f, 0f, 0f, 0.72f);
        private float _rowBgPpu = 1f;
        private Material _rowBgMat;
        private Material _cachedFrFontMat;
        private float _nextFrCheckTime;
        private FinalRank _shiftedFr;
        private TMP_FontAsset _cachedFrFont;

        private static readonly AccessTools.FieldRef<FinalRank, int> FrSavedKillsRef = AccessTools.FieldRefAccess<FinalRank, int>("savedKills");
        private static readonly AccessTools.FieldRef<FinalRank, int> FrSavedStyleRef = AccessTools.FieldRefAccess<FinalRank, int>("savedStyle");

        public int TeamStyle => _teamStyle;
        public int TeamKills => _teamKills;
        public bool ReceivedFinalStats { get; private set; }
        public bool IsFinalRankPanelVisible => _finalRankPanelGo != null && _finalRankPanelGo.activeInHierarchy;
        public bool IsFinalRankMiniClone { get; private set; }

        public bool HasZeroOverlapWithFinalRank()
        {
            FinalRank fr = MonoSingleton<FinalRank>.Instance;
            if (fr == null || _finalRankPanelGo == null || !_finalRankPanelGo.activeInHierarchy) return false;
            RectTransform frRt = fr.GetComponent<RectTransform>();
            RectTransform coopRt = _finalRankPanelGo.GetComponent<RectTransform>();
            if (frRt == null || coopRt == null || fr.transform.parent == null) return false;
            Canvas.ForceUpdateCanvases();
            Vector3[] frCorners = new Vector3[4];
            Vector3[] coopCorners = new Vector3[4];
            frRt.GetWorldCorners(frCorners);
            coopRt.GetWorldCorners(coopCorners);
            Transform space = fr.transform.parent;
            float frMaxX = float.MinValue;
            float coopMinX = float.MaxValue;
            for (int i = 0; i < 4; i++)
            {
                float fx = space.InverseTransformPoint(frCorners[i]).x;
                float cx = space.InverseTransformPoint(coopCorners[i]).x;
                if (fx > frMaxX) frMaxX = fx;
                if (cx < coopMinX) coopMinX = cx;
            }
            return coopMinX >= frMaxX - 1f;
        }

        public StyleAndStatsSync(SessionManager session)
        {
            _session = session;
            _session.RegisterHandler(PacketType.StatsSync, OnStatsSyncReceived);
            _session.RegisterHandler(PacketType.SecretFound, OnSecretFoundReceived);
            _session.RegisterHandler(PacketType.StyleEvent, OnStyleEventReceived);
        }

        public void OnSceneLoaded()
        {
            _teamKills = 0;
            _lastObservedSmKills = 0;
            _teamStyle = 0;
            _teamSeconds = 0f;
            _teamRestarts = 0;
            _teamTookDamage = false;
            _dirty = false;
            _pendingClientStyleDelta = 0;
            _nextClientStyleFlushAt = 0f;
            _nextDirtySendTime = 0f;
            ReceivedFinalStats = false;
            _lastBreakdown.Clear();
            _countedEnemyIds.Clear();
            _checkpointCountedEnemyIds.Clear();
            _checkpointPlayerKills.Clear();
            foreach (var kv in _session.Players)
            {
                kv.Value.Kills = 0;
                kv.Value.StylePoints = 0;
                kv.Value.Deaths = 0;
            }
            HideAndResetFinalRankPanel();
        }

        public void HideAndResetFinalRankPanel()
        {
            if (_finalRankPanelGo != null)
            {
                UnityEngine.Object.Destroy(_finalRankPanelGo);
                _finalRankPanelGo = null;
            }
            _rowsContainer = null;
            _headerSubText = null;
            _compactHeaderGo = null;
            _cardPool.Clear();
            _compactPool.Clear();
            _rowBgSprite = null;
            _rowBgMat = null;
            _cachedFrFontMat = null;
            _shiftedFr = null;
            IsFinalRankMiniClone = false;
        }

        public void MarkDirty()
        {
            _dirty = true;
        }

        public void RecordHostEnemyKill(byte attackerPeerId, EnemyIdentifier eid = null, uint netId = 0u)
        {
            if (!_session.IsHost) return;
            if (eid != null && (eid.puppet || eid.dontCountAsKills || eid.GetComponent<MinosArm>() != null)) return;
            if (netId != 0u && !_countedEnemyIds.Add(netId)) return;

            StatsManager sm = MonoSingleton<StatsManager>.Instance;
            int delta = 1;
            if (sm != null)
            {
                if (sm.kills < _lastObservedSmKills)
                    _lastObservedSmKills = sm.kills;
                delta = sm.kills - _lastObservedSmKills;
                if (delta <= 0) return;
                _lastObservedSmKills = sm.kills;
            }

            if (!_session.Players.TryGetValue(attackerPeerId, out PlayerInfo p))
            {
                if (!_session.Players.TryGetValue(0, out p)) return;
            }
            p.Kills += delta;
            _dirty = true;
        }

        public void OnCheckpointActivated()
        {
            if (!_session.IsHost) return;
            _checkpointCountedEnemyIds.Clear();
            foreach (uint id in _countedEnemyIds) _checkpointCountedEnemyIds.Add(id);
            _checkpointPlayerKills.Clear();
            foreach (var kv in _session.Players)
                _checkpointPlayerKills[kv.Key] = kv.Value.Kills;
        }

        public void OnCheckpointRestored()
        {
            if (!_session.IsHost) return;
            _countedEnemyIds.Clear();
            foreach (uint id in _checkpointCountedEnemyIds) _countedEnemyIds.Add(id);
            foreach (var kv in _session.Players)
            {
                kv.Value.Kills = _checkpointPlayerKills.TryGetValue(kv.Key, out int savedK) ? savedK : 0;
            }
            StatsManager sm = MonoSingleton<StatsManager>.Instance;
            _teamKills = sm != null ? sm.kills : 0;
            _lastObservedSmKills = _teamKills;
            _dirty = true;
        }

        public void OnLocalStyleEarned(int delta)
        {
            if (!_session.IsConnected || delta <= 0) return;
            byte myId = _session.LocalPlayerId;
            if (_session.Players.TryGetValue(myId, out PlayerInfo me))
            {
                me.StylePoints += delta;
            }
            if (_session.IsHost)
            {
                RecomputeTeamStyleFromPlayers();
                StatsManager sm = MonoSingleton<StatsManager>.Instance;
                if (sm != null) sm.stylePoints = _teamStyle;
                _dirty = true;
            }
            else
            {
                // Batch rapid StyleHUD.AddPoints deltas at 5Hz so heavy combat doesn't flood ReliableUnordered (30+ packets/sec)
                _pendingClientStyleDelta += delta;
                StatsManager sm = MonoSingleton<StatsManager>.Instance;
                if (sm != null)
                {
                    sm.stylePoints = Mathf.Max(sm.stylePoints, _teamStyle + _pendingClientStyleDelta);
                }
            }
        }

        public void FlushPendingClientStyle()
        {
            if (!_session.IsClient || !_session.IsConnected || _pendingClientStyleDelta <= 0) return;
            int toSend = _pendingClientStyleDelta;
            _pendingClientStyleDelta = 0;
            _session.SendToHost(PacketType.StyleEvent, DeliveryChannel.ReliableUnordered, w =>
            {
                w.WriteInt(toSend);
            });
        }

        private void RecomputeTeamStyleFromPlayers()
        {
            int sum = 0;
            foreach (var kv in _session.Players)
            {
                sum += Mathf.Max(0, kv.Value.StylePoints);
            }
            _teamStyle = sum;
        }

        public void ApplyTeamTotalsToStatsManager(StatsManager sm)
        {
            if (sm == null || !_session.IsConnected) return;
            if (_session.IsHost)
            {
                RecomputeTeamStyleFromPlayers();
                _teamKills = sm.kills;
                _teamSeconds = sm.seconds;
                _teamRestarts = sm.restarts;
                _teamTookDamage = sm.tookDamage;
                sm.stylePoints = _teamStyle;
            }
            else
            {
                sm.kills = _teamKills;
                sm.stylePoints = _teamStyle;
                if (_teamSeconds > 0f) sm.seconds = _teamSeconds;
                sm.restarts = _teamRestarts;
            }
        }

        public bool CheckMiniCloneIntegrity(out string detail)
        {
            detail = "missing";
            if (_finalRankPanelGo == null || !_finalRankPanelGo.activeInHierarchy)
            {
                return false;
            }
            bool titleOk = true;
            bool rowsOk = true;
            bool noFooter = true;
            bool noTimeLeak = true;
            var issues = new List<string>();

            Transform titleTr = _finalRankPanelGo.transform.Find("Title");
            if (titleTr == null || Mathf.Abs(titleTr.localScale.x) < 0.9f || Mathf.Abs(titleTr.localScale.y) < 0.9f)
            {
                titleOk = false;
                issues.Add($"TitleScale={titleTr?.localScale}");
            }
            Transform footerTr = _finalRankPanelGo.transform.Find("UKMP_TeamTotal");
            if (footerTr != null)
            {
                noFooter = false;
                issues.Add("UnexpectedTeamTotalFooter");
            }
            if (_rowsContainer != null)
            {
                Transform firstRow = _rowsContainer.Find("CoopCard_0") ?? _rowsContainer.Find("CoopCompact_0");
                if (firstRow == null || Mathf.Abs(firstRow.localScale.x) < 0.9f || Mathf.Abs(firstRow.localScale.y) < 0.9f)
                {
                    rowsOk = false;
                    issues.Add($"Row0Scale={firstRow?.localScale}");
                }
            }
            TMP_Text[] allTmp = _finalRankPanelGo.GetComponentsInChildren<TMP_Text>(false);
            for (int i = 0; i < allTmp.Length; i++)
            {
                if (allTmp[i] != null && !string.IsNullOrEmpty(allTmp[i].text) &&
                    (allTmp[i].text.IndexOf("TIME:", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     allTmp[i].text.IndexOf("TEAM KILLS", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     allTmp[i].text.IndexOf("TEAM STYLE", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    noTimeLeak = false;
                    issues.Add($"UnexpectedText='{allTmp[i].name}:{allTmp[i].text}'");
                }
            }
            bool ok = titleOk && rowsOk && noFooter && noTimeLeak;
            detail = ok ? "ok" : string.Join(",", issues);
            return ok;
        }

        private static bool ShouldShowFinalRank(FinalRank fr)
        {
            return fr != null && fr.gameObject.activeInHierarchy &&
                   string.IsNullOrEmpty(SceneHelper.PendingScene) &&
                   MonoSingleton<StatsManager>.Instance != null &&
                   MonoSingleton<StatsManager>.Instance.infoSent;
        }

        public void Update()
        {
            float now = Time.realtimeSinceStartup;
            if (now >= _nextFrCheckTime)
            {
                _nextFrCheckTime = now + 0.25f;
                if (_session.IsConnected)
                {
                    FinalRank fr = MonoSingleton<FinalRank>.Instance;
                    if (ShouldShowFinalRank(fr))
                    {
                        ShowOrRefreshFinalRankPanel(fr);
                    }
                    else if (_finalRankPanelGo != null && _finalRankPanelGo.activeSelf)
                    {
                        _finalRankPanelGo.SetActive(false);
                    }
                }
                else if (_finalRankPanelGo != null && _finalRankPanelGo.activeSelf)
                {
                    _finalRankPanelGo.SetActive(false);
                }
            }

            if (_session.IsClient && _pendingClientStyleDelta > 0 && now >= _nextClientStyleFlushAt)
            {
                _nextClientStyleFlushAt = now + 0.12f;
                FlushPendingClientStyle();
            }

            if (!_session.IsHost || _session.Transport.ConnectedPeerCount == 0) return;
            bool dirtyDue = _dirty && now >= _nextDirtySendTime;
            if (!dirtyDue && now < _nextSendTime) return;
            bool wasDirty = _dirty;
            _dirty = false;
            _nextDirtySendTime = now + 0.20f;
            _nextSendTime = now + 1.0f;
            BroadcastStats(wasDirty, false);
        }

        public void BroadcastStats(bool forceReliable, bool isFinal)
        {
            if (!_session.IsHost) return;
            StatsManager sm = MonoSingleton<StatsManager>.Instance;
            if (sm != null)
            {
                RecomputeTeamStyleFromPlayers();
                // Reconcile any environmental/pit kills not attributed via RecordHostEnemyKill so sum(p.Kills) == sm.kills
                if (sm.kills > _lastObservedSmKills)
                {
                    int diff = sm.kills - _lastObservedSmKills;
                    _lastObservedSmKills = sm.kills;
                    if (_session.Players.TryGetValue(0, out PlayerInfo hp))
                        hp.Kills += diff;
                }
                else if (sm.kills < _lastObservedSmKills)
                {
                    _lastObservedSmKills = sm.kills;
                }
                _teamKills = sm.kills;
                _teamSeconds = sm.seconds;
                _teamRestarts = sm.restarts;
                _teamTookDamage = sm.tookDamage;
                sm.stylePoints = _teamStyle;
            }

            _lastBreakdown.Clear();
            foreach (var kv in _session.Players)
            {
                PlayerInfo p = kv.Value;
                _lastBreakdown.Add(new PlayerLevelStat
                {
                    Id = p.Id,
                    Name = p.Name ?? $"P{p.Id}",
                    WingColor = p.WingColor,
                    Kills = p.Kills,
                    Style = p.StylePoints,
                    Deaths = p.Deaths
                });
            }

            DeliveryChannel ch = (forceReliable || isFinal) ? DeliveryChannel.ReliableOrdered : DeliveryChannel.UnreliableSequenced;
            _session.SendToAllClients(PacketType.StatsSync, ch, w =>
            {
                w.WriteInt(_teamKills);
                w.WriteInt(_teamStyle);
                w.WriteFloat(_teamSeconds);
                w.WriteInt(_teamRestarts);
                w.WriteBool(_teamTookDamage);
                w.WriteBool(isFinal);
                w.WriteByte((byte)Mathf.Min(255, _lastBreakdown.Count));
                for (int i = 0; i < _lastBreakdown.Count; i++)
                {
                    PlayerLevelStat st = _lastBreakdown[i];
                    w.WriteByte(st.Id);
                    w.WriteString(st.Name ?? "Player");
                    w.WriteNetColor32(st.WingColor);
                    w.WriteInt(st.Kills);
                    w.WriteInt(st.Style);
                    w.WriteInt(st.Deaths);
                }
            });
        }

        public void BroadcastSecretFound(int index)
        {
            if (!_session.IsConnected || SyncScope.IsApplyingRemote) return;
            _session.Broadcast(PacketType.SecretFound, DeliveryChannel.ReliableOrdered, w => w.WriteInt(index));
        }

        private void OnStyleEventReceived(byte fromPeer, NetReader r)
        {
            if (!_session.IsHost) return;
            int delta = r.ReadInt();
            if (delta <= 0) return;
            if (!_session.Players.TryGetValue(fromPeer, out PlayerInfo p))
            {
                p = new PlayerInfo { Id = fromPeer, Name = $"P{fromPeer}", WingColor = SessionManager.PickDefaultColor(fromPeer) };
                _session.Players[fromPeer] = p;
            }
            p.StylePoints += delta;
            RecomputeTeamStyleFromPlayers();
            StatsManager sm = MonoSingleton<StatsManager>.Instance;
            if (sm != null) sm.stylePoints = _teamStyle;
            _dirty = true;
        }

        private void OnStatsSyncReceived(byte fromPeer, NetReader r)
        {
            if (_session.IsHost) return;
            _teamKills = r.ReadInt();
            _teamStyle = r.ReadInt();
            _teamSeconds = r.ReadFloat();
            _teamRestarts = r.ReadInt();
            if (r.Remaining >= 2)
            {
                _teamTookDamage = r.ReadBool();
                bool isFinal = r.ReadBool();
                if (isFinal) ReceivedFinalStats = true;
            }
            if (r.Remaining >= 1)
            {
                int count = r.ReadByte();
                _lastBreakdown.Clear();
                for (int i = 0; i < count && r.Remaining > 0; i++)
                {
                    byte id = r.ReadByte();
                    string name = r.ReadString();
                    Color32 col = r.ReadColor32();
                    int kills = r.ReadInt();
                    int style = r.ReadInt();
                    int deaths = r.ReadInt();
                    _lastBreakdown.Add(new PlayerLevelStat
                    {
                        Id = id,
                        Name = name,
                        WingColor = col,
                        Kills = kills,
                        Style = style,
                        Deaths = deaths
                    });
                    if (_session.Players.TryGetValue(id, out PlayerInfo pi))
                    {
                        pi.Kills = kills;
                        pi.StylePoints = style;
                        pi.Deaths = deaths;
                    }
                }
            }

            StatsManager sm = MonoSingleton<StatsManager>.Instance;
            if (sm != null)
            {
                sm.kills = _teamKills;
                sm.stylePoints = _teamStyle + _pendingClientStyleDelta;
                sm.seconds = _teamSeconds;
                sm.restarts = _teamRestarts;
            }

            FinalRank fr = MonoSingleton<FinalRank>.Instance;
            if (fr != null && fr.gameObject.activeInHierarchy)
            {
                try
                {
                    FrSavedKillsRef(fr) = _teamKills;
                    FrSavedStyleRef(fr) = _teamStyle;
                    if (fr.kills != null) fr.kills.text = _teamKills.ToString();
                    if (fr.style != null) fr.style.text = _teamStyle.ToString();
                }
                catch { }
                ShowOrRefreshFinalRankPanel(fr);
            }
        }

        private void OnSecretFoundReceived(byte fromPeer, NetReader r)
        {
            int idx = r.ReadInt();
            if (_session.IsHost)
            {
                _session.SendToAllClients(PacketType.SecretFound, DeliveryChannel.ReliableOrdered, w => w.WriteInt(idx), fromPeer);
            }
            if (MonoSingleton<StatsManager>.Instance != null)
            {
                using (SyncScope.EnterRemote())
                {
                    MonoSingleton<StatsManager>.Instance.SecretFound(idx);
                }
            }
        }

        public void ShowOrRefreshFinalRankPanel(FinalRank fr)
        {
            if (!_session.IsConnected || !ShouldShowFinalRank(fr)) return;
            EnsureFinalRankPanelBuilt(fr);
            if (_finalRankPanelGo == null) return;

            _finalRankPanelGo.SetActive(true);

            var rows = new List<PlayerLevelStat>(_lastBreakdown);
            if (rows.Count == 0)
            {
                foreach (var kv in _session.Players)
                {
                    PlayerInfo p = kv.Value;
                    rows.Add(new PlayerLevelStat
                    {
                        Id = p.Id,
                        Name = p.Name ?? $"P{p.Id}",
                        WingColor = p.WingColor,
                        Kills = p.Kills,
                        Style = p.StylePoints,
                        Deaths = p.Deaths
                    });
                }
            }
            rows.Sort((a, b) =>
            {
                int cmp = b.Style.CompareTo(a.Style);
                return cmp != 0 ? cmp : b.Kills.CompareTo(a.Kills);
            });

            if (_headerSubText != null)
            {
                _headerSubText.text = rows.Count == 1 ? "-- CO-OP SQUAD --" : $"-- TEAM ({rows.Count}) --";
            }

            var inv = CultureInfo.InvariantCulture;
            StatsManager sm = MonoSingleton<StatsManager>.Instance;
            bool soloHostFallback = rows.Count == 1 && sm != null;
            bool useCards = rows.Count <= 3;

            if (_compactHeaderGo != null) _compactHeaderGo.SetActive(!useCards);

            if (useCards)
            {
                bool threePlayers = rows.Count == 3;
                float hdrH = threePlayers ? 40f : 50f;
                float statH = threePlayers ? 36f : 46f;
                float cardGap = threePlayers ? 3f : 4f;
                float totalCardH = hdrH + statH * 3f + cardGap * 3f;
                float hdrFont = threePlayers ? 22f : 26f;
                float statFont = threePlayers ? 21f : 25f;

                VerticalLayoutGroup vlg = _rowsContainer != null ? _rowsContainer.GetComponent<VerticalLayoutGroup>() : null;
                if (vlg != null) vlg.spacing = threePlayers ? 12f : 18f;

                for (int i = 0; i < _compactPool.Count; i++)
                {
                    if (_compactPool[i]?.Root != null) _compactPool[i].Root.SetActive(false);
                }

                for (int i = 0; i < rows.Count; i++)
                {
                    PlayerLevelStat s = rows[i];
                    int showK = soloHostFallback ? Mathf.Max(s.Kills, sm.kills) : s.Kills;
                    int showS = soloHostFallback ? Mathf.Max(s.Style, sm.stylePoints) : s.Style;

                    PlayerCardWidgets cw = EnsureCardSlot(i);
                    if (cw == null || cw.Root == null) continue;
                    cw.Root.SetActive(true);
                    cw.RootLe.minHeight = totalCardH;
                    cw.RootLe.preferredHeight = totalCardH;
                    cw.HeaderLe.minHeight = hdrH;
                    cw.HeaderLe.preferredHeight = hdrH;
                    cw.KillsRowLe.minHeight = statH;
                    cw.KillsRowLe.preferredHeight = statH;
                    cw.StyleRowLe.minHeight = statH;
                    cw.StyleRowLe.preferredHeight = statH;
                    cw.DeathsRowLe.minHeight = statH;
                    cw.DeathsRowLe.preferredHeight = statH;
                    if (cw.Root.transform is RectTransform cardRt) cardRt.sizeDelta = new Vector2(cardRt.sizeDelta.x, totalCardH);
                    if (cw.HeaderGo.transform is RectTransform hdrRt) hdrRt.sizeDelta = new Vector2(hdrRt.sizeDelta.x, hdrH);
                    if (cw.KillsRowGo.transform is RectTransform kRt) kRt.sizeDelta = new Vector2(kRt.sizeDelta.x, statH);
                    if (cw.StyleRowGo.transform is RectTransform sRt) sRt.sizeDelta = new Vector2(sRt.sizeDelta.x, statH);
                    if (cw.DeathsRowGo.transform is RectTransform dRt) dRt.sizeDelta = new Vector2(dRt.sizeDelta.x, statH);

                    VerticalLayoutGroup cardVlg = cw.Root.GetComponent<VerticalLayoutGroup>();
                    if (cardVlg != null) cardVlg.spacing = cardGap;

                    Color wingCol = s.WingColor;
                    if (cw.AccentBar != null) cw.AccentBar.color = wingCol;

                    string nm = s.Name ?? $"P{s.Id}";
                    if (nm.Length > 14) nm = nm.Substring(0, 14);
                    if (cw.NameText != null)
                    {
                        cw.NameText.fontSizeMax = hdrFont;
                        cw.NameText.color = wingCol;
                        cw.NameText.text = nm;
                    }
                    if (cw.BadgeText != null)
                    {
                        cw.BadgeText.fontSizeMax = hdrFont - 4f;
                        if (i == 0 && rows.Count > 1)
                        {
                            cw.BadgeText.color = new Color(1f, 0.77f, 0f, 1f);
                            cw.BadgeText.text = "MVP";
                        }
                        else
                        {
                            cw.BadgeText.color = new Color(0.68f, 0.68f, 0.68f, 1f);
                            cw.BadgeText.text = $"#{i + 1}";
                        }
                    }

                    if (cw.KillsValText != null)
                    {
                        cw.KillsValText.fontSizeMax = statFont;
                        cw.KillsValText.text = showK.ToString("N0", inv);
                    }
                    if (cw.StyleValText != null)
                    {
                        cw.StyleValText.fontSizeMax = statFont;
                        cw.StyleValText.text = showS.ToString("N0", inv);
                    }
                    if (cw.DeathsValText != null)
                    {
                        cw.DeathsValText.fontSizeMax = statFont;
                        cw.DeathsValText.color = s.Deaths == 0
                            ? new Color(0.30f, 1f, 0.48f, 1f)
                            : new Color(1f, 0.34f, 0.32f, 1f);
                        cw.DeathsValText.text = s.Deaths.ToString("N0", inv);
                    }
                }
                for (int i = rows.Count; i < _cardPool.Count; i++)
                {
                    if (_cardPool[i]?.Root != null) _cardPool[i].Root.SetActive(false);
                }
            }
            else
            {
                float rowH = rows.Count <= 6 ? 54f : 44f;
                float fontSz = rows.Count <= 6 ? 22f : 19f;

                VerticalLayoutGroup vlg = _rowsContainer != null ? _rowsContainer.GetComponent<VerticalLayoutGroup>() : null;
                if (vlg != null) vlg.spacing = 6f;

                for (int i = 0; i < _cardPool.Count; i++)
                {
                    if (_cardPool[i]?.Root != null) _cardPool[i].Root.SetActive(false);
                }

                for (int i = 0; i < rows.Count; i++)
                {
                    PlayerLevelStat s = rows[i];
                    int showK = soloHostFallback ? Mathf.Max(s.Kills, sm.kills) : s.Kills;
                    int showS = soloHostFallback ? Mathf.Max(s.Style, sm.stylePoints) : s.Style;

                    CompactRowWidgets rw = EnsureCompactRowSlot(i);
                    if (rw == null || rw.Root == null) continue;
                    rw.Root.SetActive(true);
                    rw.RootLe.minHeight = rowH;
                    rw.RootLe.preferredHeight = rowH;
                    if (rw.Root.transform is RectTransform compactRt) compactRt.sizeDelta = new Vector2(compactRt.sizeDelta.x, rowH);
                    if (rw.AccentBar != null) rw.AccentBar.color = s.WingColor;

                    string nm = s.Name ?? $"P{s.Id}";
                    if (nm.Length > 12) nm = nm.Substring(0, 12);
                    string prefix = i == 0 ? "<color=#FFC400>*</color>" : "";
                    if (rw.NameText != null)
                    {
                        rw.NameText.fontSizeMax = fontSz;
                        rw.NameText.color = s.WingColor;
                        rw.NameText.text = $"{prefix}{nm}";
                    }
                    if (rw.KillsText != null)
                    {
                        rw.KillsText.fontSizeMax = fontSz;
                        rw.KillsText.text = showK.ToString("N0", inv);
                    }
                    if (rw.StyleText != null)
                    {
                        rw.StyleText.fontSizeMax = fontSz;
                        rw.StyleText.text = showS.ToString("N0", inv);
                    }
                    if (rw.DeathsText != null)
                    {
                        rw.DeathsText.fontSizeMax = fontSz;
                        rw.DeathsText.color = s.Deaths == 0
                            ? new Color(0.30f, 1f, 0.48f, 1f)
                            : new Color(1f, 0.34f, 0.32f, 1f);
                        rw.DeathsText.text = s.Deaths.ToString("N0", inv);
                    }
                }
                for (int i = rows.Count; i < _compactPool.Count; i++)
                {
                    if (_compactPool[i]?.Root != null) _compactPool[i].Root.SetActive(false);
                }
            }

            if (_rowsContainer is RectTransform rcRt)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(rcRt);
            }
        }

        private void ApplyVanillaRowImage(Image img, float alphaOverride = -1f)
        {
            if (img == null) return;
            if (_rowBgSprite != null)
            {
                img.sprite = _rowBgSprite;
                img.type = _rowBgType;
                img.pixelsPerUnitMultiplier = _rowBgPpu;
                img.material = _rowBgMat;
            }
            Color c = _rowBgColor;
            if (alphaOverride >= 0f) c.a = alphaOverride;
            img.color = c;
            img.raycastTarget = false;
        }

        private PlayerCardWidgets EnsureCardSlot(int idx)
        {
            while (_cardPool.Count <= idx)
            {
                if (_rowsContainer == null) return null;
                int slotIdx = _cardPool.Count;

                GameObject cardGo = new GameObject($"CoopCard_{slotIdx}", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
                cardGo.transform.SetParent(_rowsContainer, false);
                cardGo.transform.localScale = Vector3.one;
                VerticalLayoutGroup cardVlg = cardGo.GetComponent<VerticalLayoutGroup>();
                cardVlg.spacing = 4f;
                cardVlg.childAlignment = TextAnchor.UpperCenter;
                cardVlg.childControlWidth = true;
                cardVlg.childControlHeight = true;
                cardVlg.childForceExpandWidth = true;
                cardVlg.childForceExpandHeight = false;
                LayoutElement cardLe = cardGo.GetComponent<LayoutElement>();
                cardLe.flexibleHeight = 0f;

                // Player Header Row
                GameObject hdrGo = new GameObject("Header", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
                hdrGo.transform.SetParent(cardGo.transform, false);
                ApplyVanillaRowImage(hdrGo.GetComponent<Image>(), Mathf.Clamp01(_rowBgColor.a + 0.14f));
                LayoutElement hdrLe = hdrGo.GetComponent<LayoutElement>();
                hdrLe.flexibleHeight = 0f;

                // Left player color stripe
                GameObject accentGo = new GameObject("Accent", typeof(RectTransform), typeof(Image));
                accentGo.transform.SetParent(hdrGo.transform, false);
                RectTransform accRt = accentGo.GetComponent<RectTransform>();
                accRt.anchorMin = new Vector2(0f, 0.12f);
                accRt.anchorMax = new Vector2(0f, 0.88f);
                accRt.offsetMin = new Vector2(4f, 0f);
                accRt.offsetMax = new Vector2(10f, 0f);
                Image accImg = accentGo.GetComponent<Image>();
                accImg.raycastTarget = false;

                TextMeshProUGUI nameT = MakeText(hdrGo.transform, "", _cachedFrFont, 26f, Color.white, TextAlignmentOptions.MidlineLeft);
                nameT.gameObject.name = "PlayerName";
                if (_cachedFrFontMat != null) nameT.fontSharedMaterial = _cachedFrFontMat;
                ConfigureRowText(nameT, 0.05f, 0.72f);

                TextMeshProUGUI badgeT = MakeText(hdrGo.transform, "", _cachedFrFont, 22f, Color.white, TextAlignmentOptions.MidlineRight);
                badgeT.gameObject.name = "PlayerBadge";
                if (_cachedFrFontMat != null) badgeT.fontSharedMaterial = _cachedFrFontMat;
                ConfigureRowText(badgeT, 0.72f, 0.95f);

                // 3 Native Stat Rows matching vanilla FinalRank (LABEL: left, value right)
                GameObject killsRow = CreateNativeStatSubRow(cardGo.transform, "KillsRow", "KILLS:", out LayoutElement killsLe, out TextMeshProUGUI killsVal);
                GameObject styleRow = CreateNativeStatSubRow(cardGo.transform, "StyleRow", "STYLE:", out LayoutElement styleLe, out TextMeshProUGUI styleVal);
                GameObject deathsRow = CreateNativeStatSubRow(cardGo.transform, "DeathsRow", "DEATHS:", out LayoutElement deathsLe, out TextMeshProUGUI deathsVal);

                _cardPool.Add(new PlayerCardWidgets
                {
                    Root = cardGo,
                    RootLe = cardLe,
                    HeaderGo = hdrGo,
                    HeaderLe = hdrLe,
                    AccentBar = accImg,
                    NameText = nameT,
                    BadgeText = badgeT,
                    KillsRowGo = killsRow,
                    KillsRowLe = killsLe,
                    KillsValText = killsVal,
                    StyleRowGo = styleRow,
                    StyleRowLe = styleLe,
                    StyleValText = styleVal,
                    DeathsRowGo = deathsRow,
                    DeathsRowLe = deathsLe,
                    DeathsValText = deathsVal
                });
            }
            return _cardPool[idx];
        }

        private GameObject CreateNativeStatSubRow(Transform parent, string name, string label, out LayoutElement le, out TextMeshProUGUI valueText)
        {
            GameObject rowGo = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            rowGo.transform.SetParent(parent, false);
            ApplyVanillaRowImage(rowGo.GetComponent<Image>());
            le = rowGo.GetComponent<LayoutElement>();
            le.flexibleHeight = 0f;

            TextMeshProUGUI lbl = MakeText(rowGo.transform, label, _cachedFrFont, 23f, new Color(0.84f, 0.84f, 0.84f, 1f), TextAlignmentOptions.MidlineLeft);
            lbl.gameObject.name = "Label";
            if (_cachedFrFontMat != null) lbl.fontSharedMaterial = _cachedFrFontMat;
            ConfigureRowText(lbl, 0.06f, 0.50f);

            valueText = MakeText(rowGo.transform, "0", _cachedFrFont, 25f, Color.white, TextAlignmentOptions.MidlineRight);
            valueText.gameObject.name = "Value";
            if (_cachedFrFontMat != null) valueText.fontSharedMaterial = _cachedFrFontMat;
            ConfigureRowText(valueText, 0.50f, 0.94f);
            return rowGo;
        }

        private CompactRowWidgets EnsureCompactRowSlot(int idx)
        {
            while (_compactPool.Count <= idx)
            {
                if (_rowsContainer == null) return null;
                int slotIdx = _compactPool.Count;

                GameObject rowGo = new GameObject($"CoopCompact_{slotIdx}", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
                rowGo.transform.SetParent(_rowsContainer, false);
                rowGo.transform.localScale = Vector3.one;
                ApplyVanillaRowImage(rowGo.GetComponent<Image>());
                LayoutElement le = rowGo.GetComponent<LayoutElement>();
                le.flexibleHeight = 0f;

                GameObject accentGo = new GameObject("Accent", typeof(RectTransform), typeof(Image));
                accentGo.transform.SetParent(rowGo.transform, false);
                RectTransform accRt = accentGo.GetComponent<RectTransform>();
                accRt.anchorMin = new Vector2(0f, 0.14f);
                accRt.anchorMax = new Vector2(0f, 0.86f);
                accRt.offsetMin = new Vector2(3f, 0f);
                accRt.offsetMax = new Vector2(8f, 0f);
                Image accImg = accentGo.GetComponent<Image>();
                accImg.raycastTarget = false;

                TextMeshProUGUI nameT = MakeText(rowGo.transform, "", _cachedFrFont, 22f, Color.white, TextAlignmentOptions.MidlineLeft);
                if (_cachedFrFontMat != null) nameT.fontSharedMaterial = _cachedFrFontMat;
                ConfigureRowText(nameT, 0.04f, 0.44f);

                TextMeshProUGUI killsT = MakeText(rowGo.transform, "0", _cachedFrFont, 22f, Color.white, TextAlignmentOptions.MidlineRight);
                if (_cachedFrFontMat != null) killsT.fontSharedMaterial = _cachedFrFontMat;
                ConfigureRowText(killsT, 0.45f, 0.60f);

                TextMeshProUGUI styleT = MakeText(rowGo.transform, "0", _cachedFrFont, 22f, Color.white, TextAlignmentOptions.MidlineRight);
                if (_cachedFrFontMat != null) styleT.fontSharedMaterial = _cachedFrFontMat;
                ConfigureRowText(styleT, 0.61f, 0.82f);

                TextMeshProUGUI deathsT = MakeText(rowGo.transform, "0", _cachedFrFont, 22f, Color.white, TextAlignmentOptions.MidlineRight);
                if (_cachedFrFontMat != null) deathsT.fontSharedMaterial = _cachedFrFontMat;
                ConfigureRowText(deathsT, 0.83f, 0.96f);

                _compactPool.Add(new CompactRowWidgets
                {
                    Root = rowGo,
                    RootLe = le,
                    AccentBar = accImg,
                    NameText = nameT,
                    KillsText = killsT,
                    StyleText = styleT,
                    DeathsText = deathsT
                });
            }
            return _compactPool[idx];
        }

        private void EnsureFinalRankPanelBuilt(FinalRank fr)
        {
            RectTransform frRt = fr.GetComponent<RectTransform>();
            Transform siblingParent = fr.transform.parent != null ? fr.transform.parent : fr.transform;

            if (_finalRankPanelGo != null)
            {
                if (_finalRankPanelGo.transform.parent == siblingParent) return;
                HideAndResetFinalRankPanel();
            }

            _cachedFrFont = (fr.kills != null && fr.kills.font != null) ? fr.kills.font
                : ((fr.time != null && fr.time.font != null) ? fr.time.font : FindVcrFont());
            _cachedFrFontMat = fr.kills != null ? fr.kills.fontSharedMaterial
                : (fr.time != null ? fr.time.fontSharedMaterial : null);

            Canvas.ForceUpdateCanvases();
            float frW = (frRt != null && frRt.rect.width > 10f) ? frRt.rect.width : 880f;
            float frH = (frRt != null && frRt.rect.height > 10f) ? frRt.rect.height : 800f;
            Vector3 baseFrScale = frRt != null ? frRt.localScale : Vector3.one;
            float frSx = Mathf.Abs(baseFrScale.x) > 0.001f ? Mathf.Abs(baseFrScale.x) : 1f;
            float frVisW = frW * frSx;

            // Match vanilla FinalRank scale 1:1 so typography, cards, and top/bottom edges align cleanly
            // while keeping comfortably left of the right-edge StyleHUD.
            float fit = 0.80f;
            float panelW = Mathf.Clamp(frW * 0.525f, 430f, 490f);
            float frFitW = frVisW * fit;
            float coopFitW = panelW * frSx * fit;
            float gapFit = 28f * frSx;
            float pairW = frFitW + gapFit + coopFitW;
            float frCenterY = frRt != null ? frRt.anchoredPosition.y : 0f;
            float centerBiasX = -22f * frSx;

            if (frRt != null && _shiftedFr != fr)
            {
                _shiftedFr = fr;
                frRt.localScale = baseFrScale * fit;
                frRt.anchoredPosition = new Vector2(centerBiasX - pairW * 0.5f + frFitW * 0.5f, frCenterY);
            }

            // Sample exact vanilla panel styling from Title and killsRow
            GameObject killsRow = FindStatRowContainer(fr.transform, fr.kills, fr.time, fr.style, fr.pointsText, fr.totalRank);
            Image srcRowImg = killsRow != null ? killsRow.GetComponent<Image>() : null;
            if (srcRowImg != null && srcRowImg.color.a > 0.05f)
            {
                _rowBgSprite = srcRowImg.sprite;
                _rowBgType = srcRowImg.type;
                _rowBgColor = srcRowImg.color;
                _rowBgPpu = srcRowImg.pixelsPerUnitMultiplier;
                _rowBgMat = srcRowImg.material;
            }
            else
            {
                _rowBgSprite = null;
                _rowBgType = Image.Type.Simple;
                _rowBgColor = new Color(0f, 0f, 0f, 0.72f);
                _rowBgPpu = 1f;
                _rowBgMat = null;
            }

            Transform srcTitle = FindHeaderDirectChild(fr.transform, frH, fr.time, fr.kills, fr.style, fr.totalRank, fr.pointsText, allowInactive: true);
            Image srcTitleImg = srcTitle != null ? srcTitle.GetComponent<Image>() : null;
            if (_rowBgSprite == null && srcTitleImg != null)
            {
                _rowBgSprite = srcTitleImg.sprite;
                _rowBgType = srcTitleImg.type;
                _rowBgPpu = srcTitleImg.pixelsPerUnitMultiplier;
                _rowBgMat = srcTitleImg.material;
            }

            GameObject panel = new GameObject("UKMP_FinalRankMiniClone", typeof(RectTransform));
            panel.transform.SetParent(siblingParent, false);
            RectTransform rt = panel.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(panelW, frH);
            rt.localRotation = fr.transform.localRotation;
            rt.localScale = baseFrScale * fit;
            rt.anchoredPosition = new Vector2(centerBiasX + pairW * 0.5f - coopFitW * 0.5f, frCenterY);

            // 1. Top Title Header (exact same height & native box styling as vanilla FinalRank Title)
            float headerH = 100f;
            if (srcTitle is RectTransform stRt && stRt.rect.height > 40f && stRt.rect.height < 140f)
                headerH = stRt.rect.height;

            GameObject headerGo = new GameObject("Title", typeof(RectTransform), typeof(Image));
            headerGo.transform.SetParent(panel.transform, false);
            RectTransform hRt = headerGo.GetComponent<RectTransform>();
            hRt.anchorMin = new Vector2(0f, 1f);
            hRt.anchorMax = new Vector2(1f, 1f);
            hRt.pivot = new Vector2(0.5f, 1f);
            hRt.sizeDelta = new Vector2(0f, headerH);
            hRt.anchoredPosition = Vector2.zero;
            Image hBg = headerGo.GetComponent<Image>();
            if (srcTitleImg != null && srcTitleImg.color.a > 0.05f)
            {
                hBg.sprite = srcTitleImg.sprite;
                hBg.type = srcTitleImg.type;
                hBg.color = srcTitleImg.color;
                hBg.pixelsPerUnitMultiplier = srcTitleImg.pixelsPerUnitMultiplier;
                hBg.material = srcTitleImg.material;
            }
            else
            {
                ApplyVanillaRowImage(hBg);
            }
            hBg.raycastTarget = false;

            TextMeshProUGUI ht = MakeText(headerGo.transform, "CO-OP RESULTS", _cachedFrFont, 36f, Color.white, TextAlignmentOptions.Center);
            ht.gameObject.name = "TitleText";
            if (_cachedFrFontMat != null) ht.fontSharedMaterial = _cachedFrFontMat;
            ht.enableWordWrapping = false;
            ht.enableAutoSizing = true;
            ht.fontSizeMin = 22f;
            ht.fontSizeMax = 38f;
            ht.rectTransform.anchorMin = new Vector2(0.04f, 0.38f);
            ht.rectTransform.anchorMax = new Vector2(0.96f, 0.96f);
            ht.rectTransform.offsetMin = Vector2.zero;
            ht.rectTransform.offsetMax = Vector2.zero;

            _headerSubText = MakeText(headerGo.transform, "-- TEAM --", _cachedFrFont, 22f, new Color(0.82f, 0.82f, 0.82f, 1f), TextAlignmentOptions.Center);
            _headerSubText.gameObject.name = "SubTitleText";
            if (_cachedFrFontMat != null) _headerSubText.fontSharedMaterial = _cachedFrFontMat;
            _headerSubText.enableWordWrapping = false;
            _headerSubText.enableAutoSizing = true;
            _headerSubText.fontSizeMin = 15f;
            _headerSubText.fontSizeMax = 24f;
            _headerSubText.rectTransform.anchorMin = new Vector2(0.04f, 0.06f);
            _headerSubText.rectTransform.anchorMax = new Vector2(0.96f, 0.42f);
            _headerSubText.rectTransform.offsetMin = Vector2.zero;
            _headerSubText.rectTransform.offsetMax = Vector2.zero;

            // 2. Player Breakdown Container (full height below Title)
            GameObject rowsGo = new GameObject("UKMP_CoopPlayerRows", typeof(RectTransform), typeof(VerticalLayoutGroup));
            rowsGo.transform.SetParent(panel.transform, false);
            RectTransform rowsRt = rowsGo.GetComponent<RectTransform>();
            rowsRt.anchorMin = new Vector2(0f, 0f);
            rowsRt.anchorMax = new Vector2(1f, 1f);
            rowsRt.offsetMin = new Vector2(0f, 14f);
            rowsRt.offsetMax = new Vector2(0f, -(headerH + 14f));

            VerticalLayoutGroup vlg = rowsGo.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 16f;
            vlg.childAlignment = TextAnchor.UpperCenter;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            _rowsContainer = rowsGo.transform;

            // Optional table column header (only shown for 4+ players)
            _compactHeaderGo = new GameObject("UKMP_CompactHeader", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            _compactHeaderGo.transform.SetParent(_rowsContainer, false);
            ApplyVanillaRowImage(_compactHeaderGo.GetComponent<Image>(), Mathf.Clamp01(_rowBgColor.a + 0.14f));
            LayoutElement chLe = _compactHeaderGo.GetComponent<LayoutElement>();
            chLe.minHeight = 38f;
            chLe.preferredHeight = 38f;
            chLe.flexibleHeight = 0f;
            Color colHdrColor = new Color(0.76f, 0.76f, 0.76f, 1f);
            TextMeshProUGUI chP = MakeText(_compactHeaderGo.transform, "PLAYER", _cachedFrFont, 18f, colHdrColor, TextAlignmentOptions.MidlineLeft);
            ConfigureRowText(chP, 0.04f, 0.44f);
            TextMeshProUGUI chK = MakeText(_compactHeaderGo.transform, "KILLS", _cachedFrFont, 18f, colHdrColor, TextAlignmentOptions.MidlineRight);
            ConfigureRowText(chK, 0.45f, 0.60f);
            TextMeshProUGUI chS = MakeText(_compactHeaderGo.transform, "STYLE", _cachedFrFont, 18f, colHdrColor, TextAlignmentOptions.MidlineRight);
            ConfigureRowText(chS, 0.61f, 0.82f);
            TextMeshProUGUI chD = MakeText(_compactHeaderGo.transform, "DTH", _cachedFrFont, 18f, colHdrColor, TextAlignmentOptions.MidlineRight);
            ConfigureRowText(chD, 0.83f, 0.96f);
            _compactHeaderGo.SetActive(false);

            _finalRankPanelGo = panel;
            IsFinalRankMiniClone = true;

            Plugin.Log?.LogInfo($"[FinalRank] Built native-style Co-Op Results panel (parent='{siblingParent.name}', fr={frW:F0}x{frH:F0}, coop={panelW:F0}x{frH:F0}, fit={fit:F2}, frPos={frRt?.anchoredPosition}, coopPos={rt.anchoredPosition}, sprite={_rowBgSprite?.name ?? "solid"})");
        }

        private static void SetNonBlockingGraphics(GameObject root)
        {
            CanvasGroup[] cgs = root.GetComponentsInChildren<CanvasGroup>(true);
            for (int i = 0; i < cgs.Length; i++)
            {
                if (cgs[i] != null) { cgs[i].alpha = 1f; cgs[i].blocksRaycasts = false; cgs[i].interactable = false; }
            }
            Graphic[] gfx = root.GetComponentsInChildren<Graphic>(true);
            for (int i = 0; i < gfx.Length; i++)
            {
                if (gfx[i] != null) gfx[i].raycastTarget = false;
            }
        }

        private static int[] GetRelativeChildIndices(Transform ancestor, Transform descendant)
        {
            var stack = new List<int>(4);
            Transform cur = descendant;
            while (cur != null && cur != ancestor)
            {
                stack.Add(cur.GetSiblingIndex());
                cur = cur.parent;
            }
            if (cur != ancestor) return null;
            stack.Reverse();
            return stack.ToArray();
        }

        private static Transform FollowRelativeChildIndices(Transform root, int[] path)
        {
            if (root == null || path == null) return null;
            Transform cur = root;
            for (int i = 0; i < path.Length; i++)
            {
                int idx = path[i];
                if (idx < 0 || idx >= cur.childCount) return null;
                cur = cur.GetChild(idx);
            }
            return cur;
        }

        private static bool IsUnderAny(Transform t, HashSet<GameObject> roots)
        {
            if (t == null || roots == null || roots.Count == 0) return false;
            Transform cur = t;
            while (cur != null)
            {
                if (roots.Contains(cur.gameObject)) return true;
                cur = cur.parent;
            }
            return false;
        }

        private static HashSet<GameObject> StripNonUiComponentsRecursively(GameObject root)
        {
            HashSet<GameObject> excluded = new HashSet<GameObject>();
            // Hide vanilla Steamworks leaderboard panel before destroying scripts so it doesn't leak onto the co-op clone
            LevelEndLeaderboard[] lbs = root.GetComponentsInChildren<LevelEndLeaderboard>(true);
            for (int i = 0; i < lbs.Length; i++)
            {
                if (lbs[i] == null) continue;
                Transform cur = lbs[i].transform;
                while (cur.parent != null && cur.parent != root.transform) cur = cur.parent;
                cur.gameObject.SetActive(false);
                excluded.Add(cur.gameObject);
            }

            // Restore target scales/dimensions for any HudOpenEffect before destroying it (otherwise panels get stuck at 0.05x!)
            HudOpenEffect[] hoes = root.GetComponentsInChildren<HudOpenEffect>(true);
            for (int i = 0; i < hoes.Length; i++)
            {
                HudOpenEffect h = hoes[i];
                if (h == null) continue;
                RectTransform r = h.GetComponent<RectTransform>();
                if (r != null)
                {
                    if (h.dontUseScale)
                    {
                        if (h.gotValues && h.originalDimensions.x > 1f && h.originalDimensions.y > 1f)
                            r.sizeDelta = h.originalDimensions;
                    }
                    else
                    {
                        if (h.gotValues && h.originalDimensions.x > 0.1f && h.originalDimensions.y > 0.1f)
                            r.localScale = new Vector3(h.originalDimensions.x, h.originalDimensions.y, 1f);
                        else
                            r.localScale = Vector3.one;
                    }
                }
                UnityEngine.Object.DestroyImmediate(h);
            }

            NormalizeDescendantScales(root.transform);

            AudioSource[] auds = root.GetComponentsInChildren<AudioSource>(true);
            for (int i = 0; i < auds.Length; i++)
                if (auds[i] != null) UnityEngine.Object.DestroyImmediate(auds[i]);

            Animator[] anims = root.GetComponentsInChildren<Animator>(true);
            for (int i = 0; i < anims.Length; i++)
                if (anims[i] != null) UnityEngine.Object.DestroyImmediate(anims[i]);

            MonoBehaviour[] mbs = root.GetComponentsInChildren<MonoBehaviour>(true);
            for (int i = 0; i < mbs.Length; i++)
            {
                MonoBehaviour mb = mbs[i];
                if (mb == null) continue;
                if (mb is TMP_Text || mb is Image || mb is RawImage || mb is Mask || mb is RectMask2D ||
                    mb is LayoutGroup || mb is LayoutElement || mb is ContentSizeFitter ||
                    mb is Shadow || mb is Outline)
                {
                    continue;
                }
                UnityEngine.Object.DestroyImmediate(mb);
            }
            return excluded;
        }

        private static void NormalizeDescendantScales(Transform root)
        {
            if (root == null) return;
            RectTransform[] rects = root.GetComponentsInChildren<RectTransform>(true);
            for (int i = 0; i < rects.Length; i++)
            {
                RectTransform r = rects[i];
                if (r == null || r == root) continue;
                if (Mathf.Abs(r.localScale.x) < 0.9f || Mathf.Abs(r.localScale.y) < 0.9f)
                {
                    r.localScale = Vector3.one;
                }
            }
        }

        private static Transform FindHeaderDirectChild(
            Transform cloneRoot, float frH,
            TMP_Text o1, TMP_Text o2, TMP_Text o3, TMP_Text o4, TMP_Text o5,
            bool allowInactive = false)
        {
            Transform best = null;
            float bestY = float.MinValue;
            for (int i = 0; i < cloneRoot.childCount; i++)
            {
                Transform ch = cloneRoot.GetChild(i);
                if (ch == null || (!allowInactive && !ch.gameObject.activeSelf) || ContainsAny(ch, o1, o2, o3, o4, o5)) continue;
                string nm = ch.name ?? "";
                if (nm.IndexOf("Leaderboard", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    nm.IndexOf("Secret", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    nm.IndexOf("Challenge", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    nm.IndexOf("Extra", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    continue;
                }
                TMP_Text[] txts = ch.GetComponentsInChildren<TMP_Text>(true);
                for (int j = 0; j < txts.Length; j++)
                {
                    if (txts[j] == null || string.IsNullOrWhiteSpace(txts[j].text)) continue;
                    float y = cloneRoot.InverseTransformPoint(txts[j].transform.position).y;
                    if (y > frH * 0.15f && y > bestY)
                    {
                        bestY = y;
                        best = ch;
                    }
                }
            }
            return best;
        }

        private static void RenameHeaderTexts(Transform searchRoot, Transform cloneRoot, float frH)
        {
            TMP_Text[] texts = searchRoot.GetComponentsInChildren<TMP_Text>(true);
            TMP_Text title = null;
            TMP_Text sub = null;
            float bestTitleY = float.MinValue;
            float bestSubY = float.MinValue;
            var allTexts = new List<TMP_Text>(texts.Length);

            for (int i = 0; i < texts.Length; i++)
            {
                TMP_Text t = texts[i];
                if (t == null) continue;
                allTexts.Add(t);
                if (string.IsNullOrWhiteSpace(t.text)) continue;
                Vector3 localPos = cloneRoot.InverseTransformPoint(t.transform.position);
                if (localPos.y < frH * 0.15f) continue;

                string s = t.text.Trim();
                if (s.StartsWith("--") || s.Contains("STANDARD") || s.Contains("VIOLENT") || s.Contains("BRUTAL") ||
                    s.Contains("LENIENT") || s.Contains("HARMLESS") || s.Contains("UKMD"))
                {
                    if (localPos.y > bestSubY) { bestSubY = localPos.y; sub = t; }
                }
                else if (localPos.y > bestTitleY)
                {
                    bestTitleY = localPos.y;
                    title = t;
                }
            }

            if (title == null && allTexts.Count > 0)
            {
                allTexts.Sort((a, b) =>
                    cloneRoot.InverseTransformPoint(b.transform.position).y
                        .CompareTo(cloneRoot.InverseTransformPoint(a.transform.position).y));
                title = allTexts[0];
                if (sub == null && allTexts.Count > 1 && allTexts[1] != title)
                {
                    sub = allTexts[1];
                }
            }

            if (title != null)
            {
                title.gameObject.SetActive(true);
                title.text = "CO-OP RESULTS";
                title.color = Color.white;
                title.enableWordWrapping = false;
            }
            if (sub != null)
            {
                sub.gameObject.SetActive(true);
                sub.text = "-- TEAM --";
                sub.color = Color.white;
                sub.enableWordWrapping = false;
            }
        }

        private static GameObject FindStatRowContainer(
            Transform cloneRoot, TMP_Text target,
            TMP_Text other1, TMP_Text other2, TMP_Text other3, TMP_Text other4)
        {
            if (target == null) return null;
            Transform cur = target.transform;
            Transform best = cur;
            while (cur != null && cur.parent != null && cur.parent != cloneRoot)
            {
                Transform next = cur.parent;
                if (ContainsAny(next, other1, other2, other3, other4))
                {
                    break;
                }
                best = next;
                cur = next;
                if (best.GetComponent<Image>() != null && best.childCount >= 2)
                {
                    break;
                }
            }
            if (best == target.transform && target.transform.parent != null && target.transform.parent != cloneRoot &&
                !ContainsAny(target.transform.parent, other1, other2, other3, other4))
            {
                best = target.transform.parent;
            }
            return best != null ? best.gameObject : null;
        }

        private static void HideBadge(Transform cloneRoot, TMP_Text badge, TMP_Text o1, TMP_Text o2, TMP_Text o3, TMP_Text o4, TMP_Text o5)
        {
            if (badge == null) return;
            Transform cur = badge.transform;
            while (cur.parent != null && cur.parent != cloneRoot && !ContainsAny(cur.parent, o1, o2, o3, o4, o5))
            {
                cur = cur.parent;
            }
            cur.gameObject.SetActive(false);
        }

        private static void HideIsolatedContainer(Transform cloneRoot, Transform node, TMP_Text o1, TMP_Text o2, TMP_Text o3, TMP_Text o4, TMP_Text o5)
        {
            if (node == null) return;
            Transform cur = node;
            while (cur.parent != null && cur.parent != cloneRoot && !ContainsAny(cur.parent, o1, o2, o3, o4, o5))
            {
                cur = cur.parent;
            }
            cur.gameObject.SetActive(false);
        }

        private static bool ContainsAny(Transform container, params TMP_Text[] targets)
        {
            if (container == null || targets == null) return false;
            for (int i = 0; i < targets.Length; i++)
            {
                if (targets[i] != null && (targets[i].transform == container || targets[i].transform.IsChildOf(container)))
                    return true;
            }
            return false;
        }

        private void BuildRowTemplateTexts(GameObject rowTemplate, TMP_FontAsset fallbackFont)
        {
            TMP_Text[] existing = rowTemplate.GetComponentsInChildren<TMP_Text>(true);
            TMP_FontAsset font = fallbackFont != null ? fallbackFont : _cachedFrFont;
            float baseSz = 26f;
            Color col = Color.white;
            for (int i = 0; i < existing.Length; i++)
            {
                if (existing[i] == null) continue;
                if (existing[i].font != null) font = existing[i].font;
                if (existing[i].fontSize > 8f) baseSz = existing[i].fontSize;
                if (existing[i].color.a > 0.2f) col = existing[i].color;
            }
            // Strip any TMP_Text / legacy Text on rowTemplate itself and destroy ALL children so zero vanilla labels survive
            TMP_Text[] selfTmp = rowTemplate.GetComponents<TMP_Text>();
            for (int i = 0; i < selfTmp.Length; i++)
                if (selfTmp[i] != null) UnityEngine.Object.DestroyImmediate(selfTmp[i]);
            Text[] selfLegacy = rowTemplate.GetComponents<Text>();
            for (int i = 0; i < selfLegacy.Length; i++)
                if (selfLegacy[i] != null) UnityEngine.Object.DestroyImmediate(selfLegacy[i]);
            for (int i = rowTemplate.transform.childCount - 1; i >= 0; i--)
            {
                UnityEngine.Object.DestroyImmediate(rowTemplate.transform.GetChild(i).gameObject);
            }
            rowTemplate.transform.localScale = Vector3.one;

            float maxSz = Mathf.Clamp(baseSz, 20f, 32f);
            TextMeshProUGUI nameT = MakeText(rowTemplate.transform, "", font, maxSz, col, TextAlignmentOptions.MidlineLeft);
            nameT.gameObject.name = "UKMP_NameText";
            ConfigureRowText(nameT, 0.04f, 0.49f);

            TextMeshProUGUI statsT = MakeText(rowTemplate.transform, "", font, maxSz, col, TextAlignmentOptions.MidlineRight);
            statsT.gameObject.name = "UKMP_StatsText";
            ConfigureRowText(statsT, 0.49f, 0.96f);
        }

        private static void ConfigureRowText(TextMeshProUGUI t, float xMin, float xMax)
        {
            t.enableWordWrapping = false;
            t.enableAutoSizing = true;
            t.fontSizeMin = 14f;
            t.fontSizeMax = 32f;
            t.overflowMode = TextOverflowModes.Truncate;
            RectTransform rt = t.rectTransform;
            rt.anchorMin = new Vector2(xMin, 0f);
            rt.anchorMax = new Vector2(xMax, 1f);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        private static Bounds MeasureCombinedLocalBounds(RectTransform space, params GameObject[] objs)
        {
            bool any = false;
            Bounds combined = new Bounds(Vector3.zero, Vector3.zero);
            for (int i = 0; i < objs.Length; i++)
            {
                if (objs[i] == null) continue;
                RectTransform r = objs[i].GetComponent<RectTransform>();
                if (r == null) continue;
                Bounds b = MeasureLocalBounds(space, r);
                if (!any) { combined = b; any = true; }
                else combined.Encapsulate(b);
            }
            return combined;
        }

        private static Bounds MeasureLocalBounds(RectTransform space, RectTransform target)
        {
            if (space == null || target == null) return new Bounds(Vector3.zero, Vector3.zero);
            Vector3[] corners = new Vector3[4];
            target.GetWorldCorners(corners);
            Vector3 p0 = space.InverseTransformPoint(corners[0]);
            Bounds b = new Bounds(p0, Vector3.zero);
            for (int i = 1; i < 4; i++)
            {
                b.Encapsulate(space.InverseTransformPoint(corners[i]));
            }
            return b;
        }

        private static void AddBorderFrame(Transform parent, Color color, float thickness)
        {
            MakeBorderBar(parent, "BorderTop", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -thickness), Vector2.zero, color);
            MakeBorderBar(parent, "BorderBottom", new Vector2(0f, 0f), new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, thickness), color);
            MakeBorderBar(parent, "BorderLeft", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(thickness, 0f), color);
            MakeBorderBar(parent, "BorderRight", new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-thickness, 0f), Vector2.zero, color);
        }

        private static void MakeBorderBar(Transform parent, string name, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax, Color color)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchorMin = aMin;
            rt.anchorMax = aMax;
            rt.offsetMin = oMin;
            rt.offsetMax = oMax;
            Image img = go.GetComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
        }

        private static TMP_FontAsset FindVcrFont()
        {
            TMP_FontAsset[] fonts = Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
            TMP_FontAsset fb = null;
            for (int i = 0; i < fonts.Length; i++)
            {
                if (fonts[i] == null) continue;
                if (fb == null) fb = fonts[i];
                if (fonts[i].name != null && fonts[i].name.IndexOf("VCR", StringComparison.OrdinalIgnoreCase) >= 0)
                    return fonts[i];
            }
            return fb;
        }

        private static TextMeshProUGUI MakeText(Transform parent, string text, TMP_FontAsset font, float size, Color color, TextAlignmentOptions align)
        {
            GameObject go = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            TextMeshProUGUI t = go.GetComponent<TextMeshProUGUI>();
            if (font != null) t.font = font;
            t.text = text;
            t.fontSize = size;
            t.color = color;
            t.alignment = align;
            t.raycastTarget = false;
            return t;
        }

        private static void SetStretch(RectTransform rt, float left, float bottom, float right, float top)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(right, top);
        }
    }

    [HarmonyPatch(typeof(StatsManager), nameof(StatsManager.SecretFound))]
    internal static class Patch_StatsManager_SecretFound
    {
        private static void Postfix(int i)
        {
            if (SyncScope.IsApplyingRemote || MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.StatsSync.BroadcastSecretFound(i);
        }
    }

    [HarmonyPatch(typeof(StyleCalculator), nameof(StyleCalculator.HitCalculator))]
    internal static class Patch_StyleCalculator_HitCalculator
    {
        private static bool Prefix()
        {
            // Never award StyleHUD points or weapon kills locally when applying remote damage/deaths
            return !SyncScope.IsApplyingRemote;
        }
    }

    [HarmonyPatch(typeof(StyleHUD), nameof(StyleHUD.AddPoints))]
    internal static class Patch_StyleHUD_AddPoints
    {
        private static bool Prefix(out int __state)
        {
            if (SyncScope.IsApplyingRemote)
            {
                __state = 0;
                return false;
            }
            if (!SessionManager.IsConnectedFast)
            {
                __state = 0;
                return true;
            }
            __state = MonoSingleton<StatsManager>.Instance != null ? MonoSingleton<StatsManager>.Instance.stylePoints : 0;
            return true;
        }

        private static void Postfix(int __state, bool __runOriginal)
        {
            if (!SessionManager.IsConnectedFast || !__runOriginal || SyncScope.IsApplyingRemote || MpRuntime.Instance == null)
                return;
            StatsManager sm = MonoSingleton<StatsManager>.Instance;
            if (sm == null) return;
            int delta = sm.stylePoints - __state;
            if (delta > 0)
            {
                MpRuntime.Instance.StatsSync.OnLocalStyleEarned(delta);
            }
        }
    }

    [HarmonyPatch(typeof(StatsManager), nameof(StatsManager.SendInfo))]
    internal static class Patch_StatsManager_SendInfo
    {
        private static void Prefix(StatsManager __instance)
        {
            if (MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.StatsSync.FlushPendingClientStyle();
            MpRuntime.Instance.StatsSync.ApplyTeamTotalsToStatsManager(__instance);
            if (MpRuntime.Instance.Session.IsHost)
            {
                MpRuntime.Instance.StatsSync.BroadcastStats(true, true);
            }
        }

        private static void Postfix()
        {
            if (MpRuntime.Instance == null || !MpRuntime.Instance.Session.IsConnected) return;
            MpRuntime.Instance.StatsSync.ShowOrRefreshFinalRankPanel(MonoSingleton<FinalRank>.Instance);
        }
    }
}
