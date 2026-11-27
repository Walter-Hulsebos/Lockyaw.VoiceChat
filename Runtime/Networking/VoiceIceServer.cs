using System;

namespace Lockyaw.VoiceChat {

    [Serializable]
    public sealed class VoiceIceServer {

        public string[] urls = Array.Empty<string>();
        public string username = string.Empty;
        public string credential = string.Empty;

        public static VoiceIceServer[] Copy(VoiceIceServer[] servers) {
            if (servers == null) { return Array.Empty<VoiceIceServer>(); }
            VoiceIceServer[] copy = new VoiceIceServer[servers.Length];
            for (int i = 0; i < copy.Length; i++) {
                VoiceIceServer server = servers[i];
                copy[i] = server == null ? new() : new() {
                    urls = server.urls == null ? Array.Empty<string>() : (string[])server.urls.Clone(),
                    username = server.username,
                    credential = server.credential
                };
            }
            return copy;
        }

    }
}
