using Unity.Netcode;

namespace Lockyaw.VoiceChat {

    public sealed class VoiceCarrierConfiguration {

        public readonly NetworkManager NetworkManager;
        public readonly VoiceNetworkOptions Options;
        public readonly ulong LocalPeerId;
        public readonly ulong AuthorityPeerId;
        public readonly ulong Epoch;
        public readonly string RemoteAddress;
        public readonly ushort RemotePort;
        public bool IsAuthority => LocalPeerId == AuthorityPeerId;

        public VoiceCarrierConfiguration(NetworkManager networkManager, VoiceNetworkOptions options, ulong authorityPeerId, ulong epoch, string remoteAddress, ushort remotePort)
            : this(networkManager, options, networkManager.LocalClientId, authorityPeerId, epoch, remoteAddress, remotePort) { }

        // For carriers that do not need the game connection, such as tests of an independent connection.
        internal VoiceCarrierConfiguration(NetworkManager networkManager, VoiceNetworkOptions options, ulong localPeerId, ulong authorityPeerId, ulong epoch, string remoteAddress, ushort remotePort) {
            NetworkManager = networkManager;
            Options = options;
            LocalPeerId = localPeerId;
            AuthorityPeerId = authorityPeerId;
            Epoch = epoch;
            RemoteAddress = remoteAddress;
            RemotePort = remotePort;
        }

    }

}
