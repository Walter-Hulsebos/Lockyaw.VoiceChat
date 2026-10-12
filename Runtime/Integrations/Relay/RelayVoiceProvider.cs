using System;
using System.Threading.Tasks;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Relay;
using Unity.Services.Relay.Models;
using UnityEngine;

namespace Lockyaw.VoiceChat {

    // Voice for games that connect through Unity Relay. The authority allocates a separate, encrypted Relay connection
    // for voice and shares its join code in the voice binding, so voice never waits for the game's frame-driven sends.
    public sealed class RelayVoiceProvider : IVoiceCarrierProvider {

        // A Relay allocation accepts at most 100 connections.
        private const int MAXIMUM_CONNECTIONS = 100;
        private const string CONNECTION_TYPE = "dtls";

        public VoiceDeliveryMode Mode => VoiceDeliveryMode.RelayIndependent;

        public bool CanUse(NetworkManager networkManager) {
            return networkManager != null && networkManager.NetworkConfig.NetworkTransport is UnityTransport transport &&
                   transport.Protocol == UnityTransport.ProtocolType.RelayUnityTransport && !transport.UseWebSockets && !networkManager.CMBServiceConnection &&
                   UnityServices.State == ServicesInitializationState.Initialized && AuthenticationService.Instance.IsSignedIn;
        }

        public IVoiceIndependentCarrier Create(VoiceCarrierConfiguration configuration) => new TransportVoiceCarrier(configuration, CreateRouteAsync);

        private static async Task<TransportVoiceRoute> CreateRouteAsync(VoiceCarrierConfiguration configuration) {
            if (configuration.IsAuthority) {
                Allocation allocation = await RelayService.Instance.CreateAllocationAsync(Math.Clamp(configuration.Options.MaxPeers, 1, MAXIMUM_CONNECTIONS));
                string joinCode = await RelayService.Instance.GetJoinCodeAsync(allocation.AllocationId);
                return TransportVoiceRoute.ThroughRelay(allocation.ToRelayServerData(CONNECTION_TYPE), joinCode);
            }
            JoinAllocation joined = await RelayService.Instance.JoinAllocationAsync(configuration.RemoteAddress);
            return TransportVoiceRoute.ThroughRelay(joined.ToRelayServerData(CONNECTION_TYPE));
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register() {
            VoiceCarrierProviders.Register(new RelayVoiceProvider());
        }

    }

}
