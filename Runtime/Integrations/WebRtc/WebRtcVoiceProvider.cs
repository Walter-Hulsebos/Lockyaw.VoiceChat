using System;
using Unity.Netcode;
using UnityEngine;

namespace Lockyaw.VoiceChat {

    public sealed class WebRtcVoiceProvider : IVoiceCarrierProvider {

        public VoiceDeliveryMode Mode => VoiceDeliveryMode.WebRtcIndependent;

        private static Func<VoiceIceServer[], BaseVoicePeerConnection> factory;

        public static void RegisterBackend(Func<VoiceIceServer[], BaseVoicePeerConnection> createConnection) {
            factory = createConnection;
        }

        public IVoiceIndependentCarrier Create(VoiceCarrierConfiguration configuration) {
            if (factory == null) { throw new InvalidOperationException("Install a WebRTC voice backend for this platform."); }
            return new WebRtcVoiceCarrier(configuration, factory);
        }

        public bool CanUse(NetworkManager networkManager) => factory != null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { factory = null; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register() {
#if UNITY_WEBGL && !UNITY_EDITOR
            factory = servers => new BrowserVoicePeerConnection(servers);
#endif
            VoiceCarrierProviders.Register(new WebRtcVoiceProvider());
        }

    }
}
