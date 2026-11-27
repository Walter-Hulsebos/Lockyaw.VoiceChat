#if UNITY_WEBGL && !UNITY_EDITOR
using System;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

namespace Lockyaw.VoiceChat {

    internal sealed class BrowserVoicePeerConnection : BaseVoicePeerConnection {

        [Serializable]
        private sealed class Configuration {
            public VoiceIceServer[] iceServers;
        }

        public override bool IsOpen => handle != 0 && LockyawVoiceRtc_State(handle) == 2;
        public override string FailureReason {
            get {
                if (handle == 0) { return "Browser WebRTC is unavailable."; }
                int length = LockyawVoiceRtc_Error(handle, buffer, buffer.Length);
                return length > 0 ? Encoding.UTF8.GetString(buffer, 0, length) : string.Empty;
            }
        }

        private readonly byte[] buffer = new byte[32768];
        private int handle;
        private bool isOffer;

        internal BrowserVoicePeerConnection(VoiceIceServer[] servers) {
            handle = LockyawVoiceRtc_Create(JsonUtility.ToJson(new Configuration { iceServers = servers }));
        }

        public override void BeginOffer() {
            isOffer = true;
            LockyawVoiceRtc_Offer(handle);
        }

        public override void AcceptDescription(string description, bool offer) {
            LockyawVoiceRtc_Accept(handle, description, offer ? 1 : 0);
        }

        public override void AcceptCandidate(VoiceIceCandidate candidate) {
            if (handle != 0) { LockyawVoiceRtc_AddCandidate(handle, JsonUtility.ToJson(candidate)); }
        }

        public override void Pump() {
            if (handle == 0) { return; }
            int length = LockyawVoiceRtc_Description(handle, buffer, buffer.Length);
            if (length > 0) { PublishDescription(Encoding.UTF8.GetString(buffer, 0, length), isOffer); }
            for (int i = 0; i < 256; i++) {
                length = LockyawVoiceRtc_Candidate(handle, buffer, buffer.Length);
                if (length <= 0) { break; }
                PublishCandidate(JsonUtility.FromJson<VoiceIceCandidate>(Encoding.UTF8.GetString(buffer, 0, length)));
            }
            for (int i = 0; i < 128; i++) {
                length = LockyawVoiceRtc_Receive(handle, buffer, buffer.Length);
                if (length <= 0) { break; }
                byte[] packet = new byte[length];
                Buffer.BlockCopy(buffer, 0, packet, 0, length);
                ReceivePacket(packet);
            }
        }

        public override void Dispose() {
            if (handle == 0) { return; }
            LockyawVoiceRtc_Destroy(handle);
            handle = 0;
        }

        public override bool TrySend(byte[] packet, int length) => handle != 0 && LockyawVoiceRtc_Send(handle, packet, length) != 0;

        [DllImport("__Internal")] private static extern int LockyawVoiceRtc_Create(string configuration);
        [DllImport("__Internal")] private static extern void LockyawVoiceRtc_Destroy(int handle);
        [DllImport("__Internal")] private static extern void LockyawVoiceRtc_Offer(int handle);
        [DllImport("__Internal")] private static extern void LockyawVoiceRtc_Accept(int handle, string description, int isOffer);
        [DllImport("__Internal")] private static extern void LockyawVoiceRtc_AddCandidate(int handle, string candidate);
        [DllImport("__Internal")] private static extern int LockyawVoiceRtc_Candidate(int handle, [Out] byte[] buffer, int capacity);
        [DllImport("__Internal")] private static extern int LockyawVoiceRtc_State(int handle);
        [DllImport("__Internal")] private static extern int LockyawVoiceRtc_Error(int handle, [Out] byte[] buffer, int capacity);
        [DllImport("__Internal")] private static extern int LockyawVoiceRtc_Description(int handle, [Out] byte[] buffer, int capacity);
        [DllImport("__Internal")] private static extern int LockyawVoiceRtc_Receive(int handle, [Out] byte[] buffer, int capacity);
        [DllImport("__Internal")] private static extern int LockyawVoiceRtc_Send(int handle, byte[] packet, int length);

    }
}
#endif
