using System;
using System.Collections.Generic;

namespace Lockyaw.VoiceChat {

    public sealed class VoiceRouteSnapshot {

        public readonly VoiceRouteId RouteId;
        public readonly ulong SourcePeerId;
        public readonly ConversationMembership Membership;
        public readonly bool IsEnabled;
        public readonly int MaxFramesPerSecond;
        public IReadOnlyList<VoiceRouteRecipient> Recipients => recipients;

        private readonly VoiceRouteRecipient[] recipients;

        public VoiceRouteSnapshot(VoiceRouteId routeId, ulong sourcePeerId, ConversationMembership membership, bool isEnabled, int maxFramesPerSecond, VoiceRouteRecipient[] recipients)
            : this(routeId, sourcePeerId, membership, isEnabled, maxFramesPerSecond, (IReadOnlyList<VoiceRouteRecipient>)recipients) { }

        internal VoiceRouteSnapshot(VoiceRouteId routeId, ulong sourcePeerId, ConversationMembership membership, bool isEnabled, int maxFramesPerSecond, IReadOnlyList<VoiceRouteRecipient> recipients) {
            RouteId = routeId;
            SourcePeerId = sourcePeerId;
            Membership = membership;
            IsEnabled = isEnabled;
            MaxFramesPerSecond = Math.Max(1, Math.Min(maxFramesPerSecond, 120));
            this.recipients = recipients == null || recipients.Count == 0 ? Array.Empty<VoiceRouteRecipient>() : new VoiceRouteRecipient[recipients.Count];
            for (int i = 0; i < this.recipients.Length; i++) { this.recipients[i] = recipients[i]; }
        }

        internal bool Matches(VoiceRouteId routeId, ulong sourcePeerId, ConversationMembership membership, bool isEnabled, int maxFramesPerSecond, IReadOnlyList<VoiceRouteRecipient> candidates) {
            if (RouteId != routeId || SourcePeerId != sourcePeerId || Membership != membership || IsEnabled != isEnabled ||
                MaxFramesPerSecond != Math.Max(1, Math.Min(maxFramesPerSecond, 120)) || candidates == null || recipients.Length != candidates.Count) { return false; }
            for (int i = 0; i < recipients.Length; i++) { if (!recipients[i].Equals(candidates[i])) { return false; } }
            return true;
        }

    }

}
