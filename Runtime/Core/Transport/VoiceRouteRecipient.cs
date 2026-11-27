using System;

namespace Lockyaw.VoiceChat {

    public readonly struct VoiceRouteRecipient : IEquatable<VoiceRouteRecipient> {

        public readonly ulong PeerId;
        public readonly VoiceRouteId DestinationRouteId;
        public readonly bool HasBroadcastRoute;
        public readonly BroadcastRoute BroadcastRoute;

        public VoiceRouteRecipient(ulong peerId, VoiceRouteId destinationRouteId) {
            PeerId = peerId;
            DestinationRouteId = destinationRouteId;
            HasBroadcastRoute = false;
            BroadcastRoute = default;
        }

        public VoiceRouteRecipient(ulong peerId, VoiceRouteId destinationRouteId, BroadcastRoute broadcastRoute) {
            PeerId = peerId;
            DestinationRouteId = destinationRouteId;
            HasBroadcastRoute = true;
            BroadcastRoute = broadcastRoute;
        }

        public bool Equals(VoiceRouteRecipient other) => PeerId == other.PeerId && DestinationRouteId == other.DestinationRouteId &&
            HasBroadcastRoute == other.HasBroadcastRoute && BroadcastRoute == other.BroadcastRoute;

        public override bool Equals(object obj) => obj is VoiceRouteRecipient other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(PeerId, DestinationRouteId, HasBroadcastRoute, BroadcastRoute);

    }

}
