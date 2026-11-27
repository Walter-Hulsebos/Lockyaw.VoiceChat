using System;
using System.Collections.Generic;
using Unity.WebRTC;
using UnityEngine;

namespace Lockyaw.VoiceChat {

    public sealed class NativeVoicePeerConnection : BaseVoicePeerConnection {

        public override bool IsOpen => !disposed && channel != null && channel.ReadyState == RTCDataChannelState.Open;
        public override string FailureReason => failureReason;

        private static bool runtimeReady;
        private readonly RTCPeerConnection connection;
        private readonly Queue<VoiceIceCandidate> remoteCandidates = new();
        private RTCDataChannel channel;
        private RTCSessionDescriptionAsyncOperation creation;
        private RTCSetSessionDescriptionAsyncOperation setting;
        private bool settingRemote;
        private bool answering;
        private bool remoteDescriptionReady;
        private bool localIsOffer;
        private bool disposed;
        private string failureReason = string.Empty;

        public NativeVoicePeerConnection(VoiceIceServer[] servers) {
            if (!runtimeReady) { throw new InvalidOperationException("Native voice starts after scene initialization. Restart Play mode after recompiling scripts."); }
            VoiceIceServer[] copiedServers = VoiceIceServer.Copy(servers);
            RTCIceServer[] nativeServers = new RTCIceServer[copiedServers.Length];
            for (int i = 0; i < copiedServers.Length; i++) {
                nativeServers[i] = new RTCIceServer { urls = copiedServers[i].urls, username = copiedServers[i].username, credential = copiedServers[i].credential };
            }
            RTCConfiguration configuration = new() { iceServers = nativeServers, iceTransportPolicy = RTCIceTransportPolicy.All };
            connection = new RTCPeerConnection(ref configuration);
            connection.OnDataChannel = HandleDataChannelReceived;
            connection.OnIceCandidate = HandleCandidateDiscovered;
            connection.OnConnectionStateChange = HandleConnectionChanged;
        }

        public override void BeginOffer() {
            if (disposed) { return; }
            BindChannel(connection.CreateDataChannel("lockyaw-voice", new RTCDataChannelInit { ordered = false, maxRetransmits = 0 }));
            localIsOffer = true;
            creation = connection.CreateOffer();
        }

        public override void AcceptDescription(string description, bool isOffer) {
            if (disposed || creation != null || setting != null) { return; }
            RTCSessionDescription remote = new() { type = isOffer ? RTCSdpType.Offer : RTCSdpType.Answer, sdp = description };
            settingRemote = true;
            answering = isOffer;
            setting = connection.SetRemoteDescription(ref remote);
        }

        public override void AcceptCandidate(VoiceIceCandidate candidate) {
            if (disposed || candidate == null || remoteCandidates.Count >= 256) { return; }
            remoteCandidates.Enqueue(candidate);
        }

        public override void Pump() {
            if (disposed) { return; }
            WebRTC.ExecutePendingTasks(0);
            if (creation != null && creation.IsDone) {
                RTCSessionDescriptionAsyncOperation completed = creation;
                creation = null;
                if (completed.IsError) { failureReason = completed.Error.message; return; }
                RTCSessionDescription description = completed.Desc;
                settingRemote = false;
                setting = connection.SetLocalDescription(ref description);
            }
            if (setting != null && setting.IsDone) {
                RTCSetSessionDescriptionAsyncOperation completed = setting;
                setting = null;
                if (completed.IsError) { failureReason = completed.Error.message; return; }
                if (settingRemote) {
                    remoteDescriptionReady = true;
                    if (answering) { localIsOffer = false; creation = connection.CreateAnswer(); }
                } else { PublishDescription(connection.LocalDescription.sdp, localIsOffer); }
            }
            while (remoteDescriptionReady && remoteCandidates.TryDequeue(out VoiceIceCandidate candidate)) {
                try {
                    using RTCIceCandidate nativeCandidate = new(new RTCIceCandidateInit {
                        candidate = candidate.candidate, sdpMid = candidate.sdpMid, sdpMLineIndex = candidate.sdpMLineIndex
                    });
                    connection.AddIceCandidate(nativeCandidate);
                } catch (ArgumentException) { }
                catch (InvalidOperationException) { }
            }
        }

        public override void Dispose() {
            if (disposed) { return; }
            disposed = true;
            if (channel != null) { channel.Close(); channel.Dispose(); channel = null; }
            connection.Close();
            connection.Dispose();
        }

        public override bool TrySend(byte[] packet, int length) {
            if (!IsOpen || channel.BufferedAmount > 8192 || length <= 0 || length > VoicePacketCodec.MAXIMUM_PACKET_BYTES) { return false; }
            byte[] message = new byte[length];
            Buffer.BlockCopy(packet, 0, message, 0, length);
            try { channel.Send(message); return true; }
            catch (Exception exception) { failureReason = exception.Message; return false; }
        }

        private void HandleDataChannelReceived(RTCDataChannel received) => BindChannel(received);

        private void HandleCandidateDiscovered(RTCIceCandidate candidate) {
            if (disposed || candidate == null) { return; }
            PublishCandidate(new VoiceIceCandidate { candidate = candidate.Candidate, sdpMid = candidate.SdpMid, sdpMLineIndex = candidate.SdpMLineIndex.GetValueOrDefault() });
        }

        private void HandleConnectionChanged(RTCPeerConnectionState state) {
            if (!disposed && (state == RTCPeerConnectionState.Failed || state == RTCPeerConnectionState.Closed)) {
                failureReason = "Voice connection failed. Check LAN/firewall access or the configured voice TURN server.";
            }
        }

        private void HandleChannelClosed() {
            if (!disposed) { failureReason = "The voice data channel closed."; }
        }

        private void BindChannel(RTCDataChannel received) {
            if (disposed || channel != null || received.Label != "lockyaw-voice") { received.Close(); received.Dispose(); return; }
            channel = received;
            channel.OnMessage = ReceivePacket;
            channel.OnClose = HandleChannelClosed;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { runtimeReady = false; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register() {
            runtimeReady = true;
            WebRtcVoiceProvider.RegisterBackend(servers => new NativeVoicePeerConnection(servers));
        }

    }
}
