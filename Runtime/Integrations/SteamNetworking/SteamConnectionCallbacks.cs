#if UNITY_6000_5_OR_NEWER
using NoAutoStaticsCleanup = Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanupAttribute;
#endif

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using AOT;
using Steamworks;

namespace Lockyaw.VoiceChat {

#if UNITY_6000_5_OR_NEWER
    [NoAutoStaticsCleanup]
#endif
    internal sealed class SteamConnectionCallbacks : IDisposable {

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void ConnectionStatusChanged(IntPtr callbackData);

        internal readonly SteamNetworkingConfigValue_t[] Options;

        private static readonly Dictionary<long, SteamConnectionCallbacks> registrations = new();
        private static readonly object registrationSynchronization = new();
        private static readonly ConnectionStatusChanged connectionStatusChanged = HandleConnectionStatusChanged;
        private static long nextRegistrationId;
        private readonly Queue<SteamNetConnectionStatusChangedCallback_t> pendingChanges = new();
        private readonly long registrationId;
        private readonly int capacity;

        internal SteamConnectionCallbacks(int capacity) {
            this.capacity = Math.Max(1, capacity);
            lock (registrationSynchronization) {
                registrationId = ++nextRegistrationId;
                Options = new[] {
                    new SteamNetworkingConfigValue_t {
                        m_eValue = ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_Callback_ConnectionStatusChanged,
                        m_eDataType = ESteamNetworkingConfigDataType.k_ESteamNetworkingConfig_Ptr,
                        m_val = new SteamNetworkingConfigValue_t.OptionValue { m_functionPtr = Marshal.GetFunctionPointerForDelegate(connectionStatusChanged) }
                    },
                    new SteamNetworkingConfigValue_t {
                        m_eValue = ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_ConnectionUserData,
                        m_eDataType = ESteamNetworkingConfigDataType.k_ESteamNetworkingConfig_Int64,
                        m_val = new SteamNetworkingConfigValue_t.OptionValue { m_int64 = registrationId }
                    }
                };
                registrations.Add(registrationId, this);
            }
        }

        public void Dispose() {
            lock (registrationSynchronization) {
                registrations.Remove(registrationId);
                pendingChanges.Clear();
            }
        }

        internal bool TryDequeue(out SteamNetConnectionStatusChangedCallback_t change) {
            lock (registrationSynchronization) {
                if (pendingChanges.Count > 0) {
                    change = pendingChanges.Dequeue();
                    return true;
                }
            }
            change = default;
            return false;
        }

        [MonoPInvokeCallback(typeof(ConnectionStatusChanged))]
        private static void HandleConnectionStatusChanged(IntPtr callbackData) {
            SteamNetConnectionStatusChangedCallback_t change = Marshal.PtrToStructure<SteamNetConnectionStatusChangedCallback_t>(callbackData);
            lock (registrationSynchronization) {
                if (registrations.TryGetValue(change.m_info.m_nUserData, out SteamConnectionCallbacks registration) &&
                    registration.pendingChanges.Count < registration.capacity) {
                    registration.pendingChanges.Enqueue(change);
                }
            }
        }

    }

}
