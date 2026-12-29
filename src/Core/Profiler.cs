using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using UltrakillFullMP.Net;
using UnityEngine;

namespace UltrakillFullMP.Core
{
    public struct PerfSummary
    {
        public float AvgFps;
        public float AvgModMs;
        public float WorstFrameMs;
        public float WorstModMs;
        public int StutterFrames50ms;
        public int GcCount;
        public int Frames;
        public float WindowSec;
        public string SlowestSection;
        public float SlowestSectionWorstMs;
    }

    public static class PerfProfiler
    {
        private sealed class SectionStat
        {
            public double TotalMs;
            public double WorstMs;
        }

        private static readonly Stopwatch Watch = Stopwatch.StartNew();
        private static readonly Dictionary<string, SectionStat> Sections = new Dictionary<string, SectionStat>(16);
        private static readonly List<KeyValuePair<string, SectionStat>> SortList = new List<KeyValuePair<string, SectionStat>>(16);

        private static long _frameStartTicks;
        private static long _frameExternalTicks;
        private static long _totalExternalTicks;
        private static long _externalEnterTicks;
        private static int _externalDepth;
        private static double _modThisFrameMs;
        private static double _totalModMs;
        private static double _worstModMs;
        private static double _worstFrameMs;
        private static double _modInWorstFrameMs;
        private static int _frames;
        private static int _stutterFrames33;
        private static int _stutterFrames50;
        private static float _windowSec;
        private static float _ignoreUntilRealtime;
        private static int _gcBaseline = -1;
        private static long _memBaseline;
        private static float _nextPeriodicLogAt;

        public readonly struct ExternalScope : IDisposable
        {
            private readonly bool _active;
            internal ExternalScope(bool active) { _active = active; }
            public void Dispose()
            {
                if (!_active) return;
                _externalDepth--;
                if (_externalDepth <= 0)
                {
                    _externalDepth = 0;
                    long dt = Watch.ElapsedTicks - _externalEnterTicks;
                    if (dt > 0)
                    {
                        _totalExternalTicks += dt;
                        _frameExternalTicks += dt;
                    }
                }
            }
        }

        public static ExternalScope EnterExternalGameCall()
        {
            if (_externalDepth == 0)
            {
                _externalEnterTicks = Watch.ElapsedTicks;
            }
            _externalDepth++;
            return new ExternalScope(true);
        }

        public static long NowTicks()
        {
            return Watch.ElapsedTicks;
        }

        public static long NowExternalTicks()
        {
            return _totalExternalTicks;
        }

        public static void OnSceneLoaded()
        {
            _ignoreUntilRealtime = Time.realtimeSinceStartup + 3.0f;
            ResetWindow();
            _nextPeriodicLogAt = Time.realtimeSinceStartup + 30.0f;
        }

        public static void ResetWindow()
        {
            Sections.Clear();
            _frameExternalTicks = 0L;
            _modThisFrameMs = 0.0;
            _totalModMs = 0.0;
            _worstModMs = 0.0;
            _worstFrameMs = 0.0;
            _modInWorstFrameMs = 0.0;
            _frames = 0;
            _stutterFrames33 = 0;
            _stutterFrames50 = 0;
            _windowSec = 0f;
            _gcBaseline = GC.CollectionCount(0);
            _memBaseline = GC.GetTotalMemory(false);
        }

        public static void BeginFrame()
        {
            _frameStartTicks = Watch.ElapsedTicks;
            _frameExternalTicks = 0L;
        }

        public static void RecordSection(string name, long startTicks, long startExternalTicks = -1)
        {
            if (Time.realtimeSinceStartup < _ignoreUntilRealtime) return;
            long extDelta = startExternalTicks >= 0 ? (_totalExternalTicks - startExternalTicks) : 0L;
            long elapsedTicks = Math.Max(0L, (Watch.ElapsedTicks - startTicks) - extDelta);
            double ms = elapsedTicks * 1000.0 / Stopwatch.Frequency;
            if (!Sections.TryGetValue(name, out SectionStat st))
            {
                st = new SectionStat();
                Sections[name] = st;
            }
            st.TotalMs += ms;
            if (ms > st.WorstMs) st.WorstMs = ms;
        }

        public static void EndFrame(bool isLateUpdate)
        {
            float now = Time.realtimeSinceStartup;
            long elapsedTicks = Math.Max(0L, (Watch.ElapsedTicks - _frameStartTicks) - _frameExternalTicks);
            _frameExternalTicks = 0L;
            if (now < _ignoreUntilRealtime)
            {
                _modThisFrameMs = 0.0;
                return;
            }
            double ms = elapsedTicks * 1000.0 / Stopwatch.Frequency;
            _modThisFrameMs += ms;
            if (!isLateUpdate) return;

            float dt = Time.unscaledDeltaTime;
            double frameMs = dt * 1000.0;

            if (dt > 0f && dt < 5f)
            {
                _frames++;
                _windowSec += dt;
                _totalModMs += _modThisFrameMs;
                if (_modThisFrameMs > _worstModMs) _worstModMs = _modThisFrameMs;
                if (frameMs > _worstFrameMs)
                {
                    _worstFrameMs = frameMs;
                    _modInWorstFrameMs = _modThisFrameMs;
                }
                if (frameMs > 33.3) _stutterFrames33++;
                if (frameMs > 50.0) _stutterFrames50++;
            }
            _modThisFrameMs = 0.0;

            if (now >= _nextPeriodicLogAt)
            {
                _nextPeriodicLogAt = now + 30.0f;
                string scene = SessionManager.GetSafeSceneName();
                if (!string.IsNullOrEmpty(scene) && scene != "Main Menu" && scene != "Bootstrap" && _frames > 10 && _windowSec > 1f)
                {
                    PerfSummary s = GetSummary();
                    long memMb = GC.GetTotalMemory(false) / 1048576L;
                    double memDelta = (GC.GetTotalMemory(false) - _memBaseline) / 1048576.0 / Mathf.Max(0.1f, _windowSec);
                    var sb = new StringBuilder(224);
                    var inv = CultureInfo.InvariantCulture;
                    int activeEnemies = EnemyTracker.Instance != null ? (EnemyTracker.Instance.GetCurrentEnemies()?.Count ?? 0) : 0;
                    sb.AppendFormat(inv, "[Perf] {0} | {1:F1} fps | >33ms:{2} >50ms:{3} | worstFrame:{4:F1}ms (mod:{5:F2}ms) | mod avg:{6:F2}ms max:{7:F2}ms | gc0:{8} mem:{9}MB ({10:+0.0;-0.0}MB/s) | enemies:{11}",
                        scene, s.AvgFps, _stutterFrames33, s.StutterFrames50ms, s.WorstFrameMs, _modInWorstFrameMs, s.AvgModMs, s.WorstModMs, s.GcCount, memMb, memDelta, activeEnemies);
                    if (Sections.Count > 0)
                    {
                        SortList.Clear();
                        foreach (var kv in Sections) SortList.Add(kv);
                        SortList.Sort((a, b) => b.Value.WorstMs.CompareTo(a.Value.WorstMs));
                        sb.Append(" | top:");
                        for (int i = 0; i < SortList.Count && i < 3; i++)
                        {
                            sb.AppendFormat(inv, " {0}={1:F2}/{2:F2}ms", SortList[i].Key, SortList[i].Value.TotalMs / Math.Max(1, _frames), SortList[i].Value.WorstMs);
                        }
                    }
                    Plugin.Log?.LogInfo(sb.ToString());
                }
                ResetWindow();
            }
        }

        public static PerfSummary GetSummary()
        {
            string slowest = "";
            double slowestWorst = 0.0;
            foreach (var kv in Sections)
            {
                if (kv.Value.WorstMs > slowestWorst)
                {
                    slowestWorst = kv.Value.WorstMs;
                    slowest = kv.Key;
                }
            }
            int gcNow = GC.CollectionCount(0);
            return new PerfSummary
            {
                AvgFps = _windowSec > 0.01f ? _frames / _windowSec : 0f,
                AvgModMs = _frames > 0 ? (float)(_totalModMs / _frames) : 0f,
                WorstFrameMs = (float)_worstFrameMs,
                WorstModMs = (float)_worstModMs,
                StutterFrames50ms = _stutterFrames50,
                GcCount = _gcBaseline >= 0 ? Math.Max(0, gcNow - _gcBaseline) : 0,
                Frames = _frames,
                WindowSec = _windowSec,
                SlowestSection = slowest,
                SlowestSectionWorstMs = (float)slowestWorst
            };
        }
    }
}
