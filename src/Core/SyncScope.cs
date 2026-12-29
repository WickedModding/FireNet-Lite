using System;

namespace UltrakillFullMP.Core
{
    // Main-thread scoped guard preventing incoming network state application from echoing back out via Harmony hooks.
    public static class SyncScope
    {
        [ThreadStatic]
        private static int _depth;

        public static bool IsApplyingRemote => _depth > 0;

        public static ScopeToken EnterRemote()
        {
            _depth++;
            return new ScopeToken(true);
        }

        public struct ScopeToken : IDisposable
        {
            private bool _active;

            internal ScopeToken(bool active)
            {
                _active = active;
            }

            public void Dispose()
            {
                if (_active)
                {
                    _active = false;
                    if (_depth > 0) _depth--;
                }
            }
        }
    }
}
