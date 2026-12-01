// SPDX-License-Identifier: LGPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace EMUI.Bridge {
    /// <summary>
    /// 프로세스 전역 창 제공자 레지스트리. 모드와 Host의 로드 순서와 무관하게 동작하도록,
    /// 등록은 Host 연결 전에도 받아 두고 Host가 연결되면 전달합니다.
    /// </summary>
    public static class EmuiRegistry {
        private static readonly object Gate = new object();
        private static readonly List<IEmuiWindowProvider> ProvidersList = new List<IEmuiWindowProvider>();
        private static IEmuiHostSink? _host;

        /// <summary>등록된 제공자 스냅샷.</summary>
        public static IReadOnlyList<IEmuiWindowProvider> Providers {
            get { lock (Gate) return ProvidersList.ToArray(); }
        }

        /// <summary>연결된 Host의 버전 문자열 (없으면 null).</summary>
        public static string? HostVersion { get; private set; }

        public static bool IsHostAttached {
            get { lock (Gate) return _host != null; }
        }

        /// <summary>
        /// 창 제공자를 등록합니다. 같은 ModId가 이미 있으면 교체합니다.
        /// 모드의 활성화 시점(OnInitializeMelon 등)에 호출하고, 비활성화 시 <see cref="Unregister"/>와 짝을 맞춥니다.
        /// </summary>
        public static void Register(IEmuiWindowProvider provider) {
            if (provider == null) throw new ArgumentNullException(nameof(provider));
            IEmuiHostSink? host;
            IEmuiWindowProvider? replaced = null;
            lock (Gate) {
                int i = IndexOf(provider.Descriptor.ModId);
                if (i >= 0) { replaced = ProvidersList[i]; ProvidersList[i] = provider; }
                else ProvidersList.Add(provider);
                host = _host;
            }
            if (host != null) {
                if (replaced != null) host.OnUnregistered(replaced);
                host.OnRegistered(provider);
            }
        }

        /// <summary>ModId로 등록을 해제합니다. 열린 창은 Host가 닫습니다.</summary>
        public static bool Unregister(string modId) {
            IEmuiHostSink? host;
            IEmuiWindowProvider removed;
            lock (Gate) {
                int i = IndexOf(modId);
                if (i < 0) return false;
                removed = ProvidersList[i];
                ProvidersList.RemoveAt(i);
                host = _host;
            }
            host?.OnUnregistered(removed);
            return true;
        }

        /// <summary>Host 전용: 프로세스당 하나의 Host만 연결됩니다. 이미 등록된 제공자를 모두 전달합니다.</summary>
        public static bool AttachHost(IEmuiHostSink host, string hostVersion) {
            if (host == null) throw new ArgumentNullException(nameof(host));
            IEmuiWindowProvider[] existing;
            lock (Gate) {
                if (_host != null) return false;
                _host = host;
                HostVersion = hostVersion;
                existing = ProvidersList.ToArray();
            }
            foreach (var p in existing) host.OnRegistered(p);
            return true;
        }

        /// <summary>Host 전용: 연결 해제.</summary>
        public static void DetachHost(IEmuiHostSink host) {
            lock (Gate) {
                if (_host != host) return;
                _host = null;
                HostVersion = null;
            }
        }

        private static int IndexOf(string modId) {
            for (int i = 0; i < ProvidersList.Count; i++)
                if (string.Equals(ProvidersList[i].Descriptor.ModId, modId, StringComparison.Ordinal)) return i;
            return -1;
        }
    }

    /// <summary>Host가 구현하는 수신 인터페이스.</summary>
    public interface IEmuiHostSink {
        void OnRegistered(IEmuiWindowProvider provider);
        void OnUnregistered(IEmuiWindowProvider provider);
    }
}
