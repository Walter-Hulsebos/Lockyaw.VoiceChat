using System;

namespace Lockyaw.VoiceChat {

    [Serializable]
    public sealed class VoiceIceCandidate {

        public string candidate;
        public string sdpMid;
        public int sdpMLineIndex;

    }
}
