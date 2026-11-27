using System;

namespace Lockyaw.VoiceChat {

    [Serializable]
    public sealed class VoiceIceServerLease {

        public VoiceIceServer[] iceServers;
        public long expiresAt;

        public bool IsValid(long now) {
            if (expiresAt <= now + 60 || expiresAt > now + 172800 || iceServers == null || iceServers.Length == 0 || iceServers.Length > 8) { return false; }
            bool hasRelay = false;
            foreach (VoiceIceServer server in iceServers) {
                if (server == null || server.urls == null || server.urls.Length == 0 || server.urls.Length > 16) { return false; }
                foreach (string address in server.urls) {
                    if (string.IsNullOrWhiteSpace(address) || address.Length > 2048) { return false; }
                    bool relay = address.StartsWith("turn:", StringComparison.OrdinalIgnoreCase) || address.StartsWith("turns:", StringComparison.OrdinalIgnoreCase);
                    if (!relay && !address.StartsWith("stun:", StringComparison.OrdinalIgnoreCase) && !address.StartsWith("stuns:", StringComparison.OrdinalIgnoreCase)) { return false; }
                    if (!relay) { continue; }
                    if (string.IsNullOrWhiteSpace(server.username) || string.IsNullOrWhiteSpace(server.credential) ||
                        server.username.Length > 2048 || server.credential.Length > 2048) { return false; }
                    hasRelay = true;
                }
            }
            return hasRelay;
        }

    }
}
