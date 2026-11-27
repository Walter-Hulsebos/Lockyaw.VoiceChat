using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Lockyaw.VoiceChat {

    public abstract class BaseVoicePeerConnection : IDisposable {

        public abstract bool IsOpen { get; }
        public abstract string FailureReason { get; }

        private readonly Queue<(byte[] Packet, long ReceivedAt)> packets = new();
        private readonly Queue<VoiceIceCandidate> candidates = new();
        private string description;
        private bool descriptionIsOffer;

        public abstract void BeginOffer();
        public abstract void AcceptDescription(string description, bool isOffer);
        public abstract void AcceptCandidate(VoiceIceCandidate candidate);
        public abstract void Pump();
        public abstract bool TrySend(byte[] packet, int length);
        public abstract void Dispose();

        public bool TryTakeDescription(out string value, out bool isOffer) {
            value = description;
            isOffer = descriptionIsOffer;
            description = null;
            return value != null;
        }

        public bool TryTakeCandidate(out VoiceIceCandidate candidate) => candidates.TryDequeue(out candidate);

        public bool TryReceive(out byte[] packet) {
            while (packets.Count > 0) {
                (byte[] Packet, long ReceivedAt) entry = packets.Dequeue();
                if (Stopwatch.GetTimestamp() - entry.ReceivedAt > Stopwatch.Frequency / 10) { continue; }
                packet = entry.Packet;
                return true;
            }
            packet = null;
            return false;
        }

        protected void PublishDescription(string value, bool isOffer) {
            description = value;
            descriptionIsOffer = isOffer;
        }

        protected void PublishCandidate(VoiceIceCandidate candidate) {
            if (candidate == null || string.IsNullOrEmpty(candidate.candidate) || candidate.candidate.Length > 4096 || candidates.Count >= 256) { return; }
            candidates.Enqueue(candidate);
        }

        protected void ReceivePacket(byte[] packet) {
            if (packet == null || packet.Length > VoicePacketCodec.MAXIMUM_PACKET_BYTES) { return; }
            if (packets.Count >= 128) { packets.Dequeue(); }
            packets.Enqueue((packet, Stopwatch.GetTimestamp()));
        }

    }
}
