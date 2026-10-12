#if UNITY_6000_5_OR_NEWER
using NoAutoStaticsCleanup = Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanupAttribute;
#endif

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;

namespace Lockyaw.VoiceChat {

    // NGO sends its batched messages once, at the very end of the frame. Pumping GameTransport voice again immediately
    // before that send lets audio queued after Update leave in the same frame instead of waiting for the next one.
    #if UNITY_6000_5_OR_NEWER
    [NoAutoStaticsCleanup]
    #endif
    internal static class GameTransportVoicePump {

        private struct BeforeNetworkSend { }

        private const string NETWORK_SEND_SYSTEM = "Unity.Netcode.NetworkUpdateLoop+NetworkPostLateUpdate";

        // Main thread only.
        private static readonly List<NgoVoicePacketCarrier> carriers = new();

        internal static void Add(NgoVoicePacketCarrier carrier) {
            if (!carriers.Contains(carrier)) { carriers.Add(carrier); }
            Install();
        }

        internal static void Remove(NgoVoicePacketCarrier carrier) {
            carriers.Remove(carrier);
            if (carriers.Count == 0) { Uninstall(); }
        }

        // Whether the pump runs immediately before NGO's end-of-frame system in the current player loop.
        internal static bool PrecedesNetworkSend() {
            PlayerLoopSystem[] systems = GetPostLateUpdateSystems(PlayerLoop.GetCurrentPlayerLoop(), out _);
            if (systems == null) { return false; }
            for (int i = 0; i + 1 < systems.Length; i++) {
                if (systems[i].type == typeof(BeforeNetworkSend)) { return systems[i + 1].type != null && systems[i + 1].type.FullName == NETWORK_SEND_SYSTEM; }
            }
            return false;
        }

        private static void Pump() {
            for (int i = carriers.Count - 1; i >= 0; i--) { carriers[i].Pump(); }
        }

        private static PlayerLoopSystem[] GetPostLateUpdateSystems(PlayerLoopSystem root, out int index) {
            index = -1;
            if (root.subSystemList == null) { return null; }
            for (int i = 0; i < root.subSystemList.Length; i++) {
                if (root.subSystemList[i].type != typeof(PostLateUpdate)) { continue; }
                index = i;
                return root.subSystemList[i].subSystemList;
            }
            return null;
        }

        // Inserts the pump directly before NGO's end-of-frame system. Without that system the pump stays in Update only.
        private static void Install() {
            PlayerLoopSystem root = PlayerLoop.GetCurrentPlayerLoop();
            PlayerLoopSystem[] systems = GetPostLateUpdateSystems(root, out int index);
            if (systems == null) { return; }
            int sendIndex = -1;
            int pumpIndex = -1;
            int pumpCount = 0;
            for (int i = 0; i < systems.Length; i++) {
                if (systems[i].type == typeof(BeforeNetworkSend)) {
                    pumpIndex = i;
                    pumpCount++;
                }
                if (systems[i].type != null && systems[i].type.FullName == NETWORK_SEND_SYSTEM) { sendIndex = i; }
            }
            if (sendIndex < 0 || pumpCount == 1 && pumpIndex + 1 == sendIndex) { return; }
            List<PlayerLoopSystem> installed = new(systems.Length + 1);
            for (int i = 0; i < systems.Length; i++) {
                if (systems[i].type == typeof(BeforeNetworkSend)) { continue; }
                if (i == sendIndex) { installed.Add(new() { type = typeof(BeforeNetworkSend), updateDelegate = Pump }); }
                installed.Add(systems[i]);
            }
            root.subSystemList[index].subSystemList = installed.ToArray();
            PlayerLoop.SetPlayerLoop(root);
        }

        private static void Uninstall() {
            PlayerLoopSystem root = PlayerLoop.GetCurrentPlayerLoop();
            PlayerLoopSystem[] systems = GetPostLateUpdateSystems(root, out int index);
            if (systems == null) { return; }
            List<PlayerLoopSystem> installed = new(systems);
            if (installed.RemoveAll(system => system.type == typeof(BeforeNetworkSend)) == 0) { return; }
            root.subSystemList[index].subSystemList = installed.ToArray();
            PlayerLoop.SetPlayerLoop(root);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() {
            carriers.Clear();
            Uninstall();
        }

    }

}
