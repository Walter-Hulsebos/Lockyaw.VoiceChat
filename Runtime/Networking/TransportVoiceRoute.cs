using Unity.Networking.Transport.Relay;

namespace Lockyaw.VoiceChat {

    // How a Unity Transport voice connection reaches the authority: through a Relay allocation or a direct endpoint.
    public readonly struct TransportVoiceRoute {

        public readonly RelayServerData Relay;
        public readonly bool UsesRelay;
        public readonly string Address;
        public readonly ushort Port;
        // Given to clients by the authority, such as the voice allocation's Relay join code.
        public readonly string AdvertisedAddress;

        private TransportVoiceRoute(RelayServerData relay, bool usesRelay, string address, ushort port, string advertisedAddress) {
            Relay = relay;
            UsesRelay = usesRelay;
            Address = address == null ? string.Empty : address;
            Port = port;
            AdvertisedAddress = advertisedAddress == null ? string.Empty : advertisedAddress;
        }

        public static TransportVoiceRoute ThroughRelay(RelayServerData relay, string advertisedAddress = "") => new(relay, true, string.Empty, 0, advertisedAddress);

        // The authority listens on the endpoint, where port zero selects a free port; clients connect to it.
        public static TransportVoiceRoute Direct(string address, ushort port) => new(default, false, address, port, string.Empty);

    }

}
