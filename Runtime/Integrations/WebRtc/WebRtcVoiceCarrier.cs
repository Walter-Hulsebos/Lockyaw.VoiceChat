using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace Lockyaw.VoiceChat {

    public sealed class WebRtcVoiceCarrier : IVoiceIndependentCarrier {

        private sealed class Peer {
            internal BaseVoicePeerConnection Connection;
            internal long StartedAt;
            internal uint NegotiationId;
            internal long NextOfferAt;
            internal bool DescriptionSent;
            internal bool RestartPending;
        }

        public ushort BoundPort => 0;
        public string AdvertisedAddress => string.Empty;
        public VoiceTransportCapability Capability => VoiceTransportCapability.FrameDriven;
        public VoiceTransportState State => disposed ? VoiceTransportState.Stopped : configuration.IsAuthority ? VoiceTransportState.Ready : GetClientState();
        public string FailureReason => failureReason;

        private const string SIGNAL_MESSAGE = "Lockyaw.Voice.WebRTC.2";
        private const int HEADER_BYTES = 17;
        private const int MAXIMUM_DESCRIPTION_BYTES = 32768;
        private readonly VoiceCarrierConfiguration configuration;
        private readonly Func<VoiceIceServer[], BaseVoicePeerConnection> factory;
        private readonly Dictionary<ulong, Peer> peers = new();
        private readonly VoicePacketQueue incoming = new();
        private readonly byte[] packetBuffer = new byte[VoicePacketCodec.MAXIMUM_PACKET_BYTES];
        private readonly byte[] signalBuffer = new byte[HEADER_BYTES + MAXIMUM_DESCRIPTION_BYTES];
        private byte[] readBuffer = new byte[HEADER_BYTES + MAXIMUM_DESCRIPTION_BYTES];
        private readonly CustomMessagingManager messaging;
        private string failureReason = string.Empty;
        private bool disposed;
        private VoiceIceServer[] observedIceServers;

        public WebRtcVoiceCarrier(VoiceCarrierConfiguration configuration, Func<VoiceIceServer[], BaseVoicePeerConnection> factory) {
            this.configuration = configuration;
            this.factory = factory;
            observedIceServers = configuration.Options.IceServers;
            messaging = configuration.NetworkManager.CustomMessagingManager;
            messaging.RegisterNamedMessageHandler(SIGNAL_MESSAGE, HandleSignalReceived);
        }

        public void BindPeer(ulong peerId, byte[] secret) {
            if (disposed || peers.ContainsKey(peerId) || peers.Count >= configuration.Options.MaxPeers) { return; }
            Peer peer = new();
            peers.Add(peerId, peer);
            if (!configuration.IsAuthority) { BeginOffer(peer); }
        }

        public void RemovePeer(ulong peerId) {
            if (!peers.TryGetValue(peerId, out Peer peer)) { return; }
            if (peer.Connection != null) { peer.Connection.Dispose(); }
            peers.Remove(peerId);
        }

        public void PumpMainThread() {
            if (disposed) { return; }
            bool serversChanged = !ReferenceEquals(observedIceServers, configuration.Options.IceServers);
            observedIceServers = configuration.Options.IceServers;
            foreach (KeyValuePair<ulong, Peer> entry in peers) {
                Peer peer = entry.Value;
                if (serversChanged) {
                    if (configuration.IsAuthority) { SendSignal(entry.Key, peer.NegotiationId, string.Empty, 4); }
                    else { peer.RestartPending = true; }
                }
                if (!configuration.IsAuthority && peer.RestartPending && Stopwatch.GetTimestamp() - peer.StartedAt >= Stopwatch.Frequency * 4) { BeginOffer(peer); }
                BaseVoicePeerConnection connection = peer.Connection;
                if (connection == null) { continue; }
                connection.Pump();
                if (connection.TryTakeDescription(out string description, out bool isOffer)) {
                    SendSignal(entry.Key, peer.NegotiationId, description, isOffer ? (byte)1 : (byte)2);
                    peer.DescriptionSent = true;
                }
                while (peer.DescriptionSent && connection.TryTakeCandidate(out VoiceIceCandidate candidate)) {
                    SendSignal(entry.Key, peer.NegotiationId, JsonUtility.ToJson(candidate), 3);
                }
                while (connection.TryReceive(out byte[] data)) {
                    if (VoicePacketCodec.TryRead(data, out VoicePacket packet) && packet.Epoch == configuration.Epoch) { incoming.Enqueue(entry.Key, packet); }
                }
                if (configuration.IsAuthority) { continue; }
                long now = Stopwatch.GetTimestamp();
                bool timedOut = !connection.IsOpen && now - peer.StartedAt > Stopwatch.Frequency * 30;
                if (!string.IsNullOrEmpty(connection.FailureReason) || timedOut) {
                    failureReason = string.IsNullOrEmpty(connection.FailureReason)
                        ? "Voice could not connect. Check LAN/firewall access, or configure a voice TURN server for remote guests."
                        : connection.FailureReason;
                    if (now >= peer.NextOfferAt) { BeginOffer(peer); }
                } else if (connection.IsOpen) { failureReason = string.Empty; }
            }
        }

        public void Service() { }

        public void Dispose() {
            if (disposed) { return; }
            disposed = true;
            messaging.UnregisterNamedMessageHandler(SIGNAL_MESSAGE);
            foreach (Peer peer in peers.Values) { if (peer.Connection != null) { peer.Connection.Dispose(); } }
            peers.Clear();
            incoming.Clear();
        }

        public bool TrySend(ulong peerId, VoicePacket packet) {
            if (disposed || !peers.TryGetValue(peerId, out Peer peer) || peer.Connection == null || !peer.Connection.IsOpen ||
                !VoicePacketCodec.TryWrite(packet, packetBuffer, out int length)) { return false; }
            return peer.Connection.TrySend(packetBuffer, length);
        }

        public bool TryReceive(out ulong peerId, out VoicePacket packet) => incoming.TryDequeue(out peerId, out packet);

        private void HandleSignalReceived(ulong peerId, FastBufferReader reader) {
            int length = reader.Length - reader.Position;
            if (disposed || !peers.TryGetValue(peerId, out Peer peer) || length < HEADER_BYTES || length > readBuffer.Length || !reader.TryBeginRead(length)) { return; }
            reader.ReadBytesSafe(ref readBuffer, length);
            if (BinaryPrimitives.ReadUInt64LittleEndian(readBuffer) != configuration.Epoch ||
                BinaryPrimitives.ReadInt32LittleEndian(readBuffer.AsSpan(13)) != length - HEADER_BYTES) { return; }
            uint negotiationId = BinaryPrimitives.ReadUInt32LittleEndian(readBuffer.AsSpan(9));
            byte kind = readBuffer[8];
            if (kind == 4) {
                if (!configuration.IsAuthority && negotiationId == peer.NegotiationId && length == HEADER_BYTES) { peer.RestartPending = true; }
                return;
            }
            if (kind == 3) {
                if (negotiationId != peer.NegotiationId || peer.Connection == null || length - HEADER_BYTES > 8192) { return; }
                try {
                    VoiceIceCandidate candidate = JsonUtility.FromJson<VoiceIceCandidate>(Encoding.UTF8.GetString(readBuffer, HEADER_BYTES, length - HEADER_BYTES));
                    if (candidate != null && !string.IsNullOrEmpty(candidate.candidate) && candidate.candidate.Length <= 4096 &&
                        (candidate.sdpMid == null || candidate.sdpMid.Length <= 256) && candidate.sdpMLineIndex >= 0 && candidate.sdpMLineIndex < 32) { peer.Connection.AcceptCandidate(candidate); }
                } catch (ArgumentException) { }
                return;
            }
            bool isOffer = kind == 1;
            if (kind != 1 && kind != 2 || isOffer != configuration.IsAuthority || length == HEADER_BYTES) { return; }
            if (negotiationId == 0 || isOffer && negotiationId <= peer.NegotiationId || !isOffer && negotiationId != peer.NegotiationId) { return; }
            long now = Stopwatch.GetTimestamp();
            if (isOffer && now < peer.NextOfferAt) { return; }
            if (!isOffer && peer.Connection == null) { return; }
            try {
                if (isOffer) {
                    if (peer.Connection != null) { peer.Connection.Dispose(); }
                    peer.Connection = factory(configuration.Options.IceServers);
                    peer.DescriptionSent = false;
                    peer.StartedAt = now;
                    peer.NegotiationId = negotiationId;
                    peer.NextOfferAt = now + Stopwatch.Frequency * 3;
                }
                peer.Connection.AcceptDescription(Encoding.UTF8.GetString(readBuffer, HEADER_BYTES, length - HEADER_BYTES), isOffer);
            } catch (Exception exception) { failureReason = exception.Message; }
        }

        private void BeginOffer(Peer peer) {
            if (peer.Connection != null) { peer.Connection.Dispose(); }
            peer.Connection = factory(configuration.Options.IceServers);
            peer.DescriptionSent = false;
            peer.RestartPending = false;
            peer.NegotiationId++;
            if (peer.NegotiationId == 0) { peer.NegotiationId++; }
            peer.StartedAt = Stopwatch.GetTimestamp();
            peer.NextOfferAt = peer.StartedAt + Stopwatch.Frequency * 35;
            peer.Connection.BeginOffer();
        }

        private void SendSignal(ulong peerId, uint negotiationId, string description, byte kind) {
            int length = Encoding.UTF8.GetByteCount(description);
            if (length == 0 && kind != 4 || length > MAXIMUM_DESCRIPTION_BYTES) { failureReason = "Voice connection description exceeds its size limit."; return; }
            BinaryPrimitives.WriteUInt64LittleEndian(signalBuffer, configuration.Epoch);
            signalBuffer[8] = kind;
            BinaryPrimitives.WriteUInt32LittleEndian(signalBuffer.AsSpan(9), negotiationId);
            BinaryPrimitives.WriteInt32LittleEndian(signalBuffer.AsSpan(13), length);
            Encoding.UTF8.GetBytes(description, 0, description.Length, signalBuffer, HEADER_BYTES);
            using FastBufferWriter writer = new(HEADER_BYTES + length, Allocator.Temp);
            writer.WriteBytesSafe(signalBuffer, HEADER_BYTES + length);
            messaging.SendNamedMessage(SIGNAL_MESSAGE, peerId, writer, NetworkDelivery.ReliableFragmentedSequenced);
        }

        private VoiceTransportState GetClientState() {
            if (peers.TryGetValue(configuration.AuthorityPeerId, out Peer peer) && peer.Connection != null && peer.Connection.IsOpen) { return VoiceTransportState.Ready; }
            return failureReason.Length == 0 ? VoiceTransportState.Connecting : VoiceTransportState.ConnectionLost;
        }

    }
}
