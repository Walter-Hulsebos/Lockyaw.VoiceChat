using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Steamworks;
#if UNITY_SERVER
using SteamMessages = Steamworks.SteamGameServerNetworkingMessages;
#else
using SteamMessages = Steamworks.SteamNetworkingMessages;
#endif

namespace Lockyaw.VoiceChat {

    internal sealed class SteamVoiceCarrier : IVoiceIndependentCarrier {

        private sealed class Peer {
            internal readonly ulong PeerId;
            internal readonly ulong SteamId;
            internal readonly VoiceConnectionAuthentication Authentication;
            internal bool IsBound;

            internal Peer(ulong peerId, ulong steamId, VoiceConnectionAuthentication authentication) {
                PeerId = peerId;
                SteamId = steamId;
                Authentication = authentication;
            }
        }

        private readonly struct BindingChange {
            internal readonly ulong PeerId;
            internal readonly ulong SteamId;
            internal readonly byte[] Secret;

            internal BindingChange(ulong peerId, ulong steamId, byte[] secret) {
                PeerId = peerId;
                SteamId = steamId;
                Secret = secret;
            }
        }

        private readonly struct SessionChange {
            internal readonly ulong SteamId;
            internal readonly bool Failed;

            internal SessionChange(ulong steamId, bool failed) {
                SteamId = steamId;
                Failed = failed;
            }
        }

        public ushort BoundPort { get; }
        public string AdvertisedAddress { get; }
        public VoiceTransportCapability Capability => VoiceTransportCapability.Independent;
        public VoiceTransportState State => state;
        public string FailureReason => failureReason;

        private readonly VoiceCarrierConfiguration configuration;
        private readonly Callback<SteamNetworkingMessagesSessionRequest_t> sessionRequestCallback;
        private readonly Callback<SteamNetworkingMessagesSessionFailed_t> sessionFailedCallback;
        private readonly Dictionary<ulong, Peer> peers = new();
        private readonly Dictionary<ulong, Peer> steamPeers = new();
        private readonly Queue<BindingChange> bindings = new();
        private readonly Queue<SessionChange> sessionChanges = new();
        private readonly object bindingSynchronization = new();
        private readonly object sessionSynchronization = new();
        private readonly VoicePacketQueue incoming = new();
        private readonly VoicePacketQueue outgoing = new();
        private readonly byte[] sendBuffer = new byte[VoiceConnectionAuthentication.MAXIMUM_MESSAGE_BYTES];
        private readonly byte[] receiveBuffer = new byte[VoiceConnectionAuthentication.MAXIMUM_MESSAGE_BYTES];
        private readonly IntPtr[] receivedPointers = new IntPtr[32];
        private GCHandle pinnedSendBuffer;
        private volatile VoiceTransportState state;
        private volatile string failureReason = string.Empty;
        private volatile bool disposed;
        private long nextHelloAt;

        internal SteamVoiceCarrier(VoiceCarrierConfiguration configuration) {
            this.configuration = configuration;
            BoundPort = configuration.IsAuthority ? configuration.Options.SteamVirtualPort : configuration.RemotePort;
            if (BoundPort == 0) { throw new ArgumentException("A dedicated nonzero Steam voice channel is required."); }
            try {
#if UNITY_SERVER
                AdvertisedAddress = SteamGameServer.GetSteamID().m_SteamID.ToString(CultureInfo.InvariantCulture);
                sessionRequestCallback = Callback<SteamNetworkingMessagesSessionRequest_t>.CreateGameServer(HandleSessionRequested);
                sessionFailedCallback = Callback<SteamNetworkingMessagesSessionFailed_t>.CreateGameServer(HandleSessionFailed);
#else
                AdvertisedAddress = SteamUser.GetSteamID().m_SteamID.ToString(CultureInfo.InvariantCulture);
                sessionRequestCallback = Callback<SteamNetworkingMessagesSessionRequest_t>.Create(HandleSessionRequested);
                sessionFailedCallback = Callback<SteamNetworkingMessagesSessionFailed_t>.Create(HandleSessionFailed);
#endif
                pinnedSendBuffer = GCHandle.Alloc(sendBuffer, GCHandleType.Pinned);
                state = configuration.IsAuthority ? VoiceTransportState.Ready : VoiceTransportState.Connecting;
            } catch {
                Dispose();
                throw;
            }
        }

        public void BindPeer(ulong peerId, byte[] secret) {
            if (secret == null || secret.Length != 32) { throw new ArgumentException("A voice peer secret is required.", nameof(secret)); }
            ulong steamId = configuration.IsAuthority
                ? configuration.NetworkManager.GetTransportIdFromClientId(peerId)
                : ulong.Parse(configuration.RemoteAddress, CultureInfo.InvariantCulture);
            if (steamId == 0 || steamId == ulong.MaxValue) { throw new InvalidOperationException("The game peer has no authenticated Steam transport identity."); }
            lock (bindingSynchronization) {
                if (!disposed && bindings.Count < configuration.Options.MaxPeers * 2) { bindings.Enqueue(new BindingChange(peerId, steamId, (byte[])secret.Clone())); }
            }
        }

        public void RemovePeer(ulong peerId) {
            lock (bindingSynchronization) {
                if (!disposed && bindings.Count < configuration.Options.MaxPeers * 2) { bindings.Enqueue(new BindingChange(peerId, 0, null)); }
            }
        }

        public void PumpMainThread() { }

        public bool TrySend(ulong peerId, VoicePacket packet) {
            if (disposed || !packet.IsValid || !packet.CanTransmit) { return false; }
            outgoing.Enqueue(peerId, packet);
            return true;
        }

        public void Service() {
            if (disposed) { return; }
            ApplyBindings();
            ProcessSessions();
            Receive();
            if (!configuration.IsAuthority && peers.TryGetValue(configuration.AuthorityPeerId, out Peer authority) &&
                !authority.IsBound && Stopwatch.GetTimestamp() >= nextHelloAt) {
                nextHelloAt = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 2;
                Send(authority, VoiceConnectionAuthentication.HELLO, default);
            }
            for (int i = 0; i < 256 && outgoing.TryDequeue(out ulong peerId, out VoicePacket packet); i++) {
                if (peers.TryGetValue(peerId, out Peer peer) && peer.IsBound) { Send(peer, VoiceConnectionAuthentication.MEDIA, packet); }
            }
        }

        public void Dispose() {
            if (disposed) { return; }
            disposed = true;
            try {
                if (sessionRequestCallback != null) { sessionRequestCallback.Dispose(); }
                if (sessionFailedCallback != null) { sessionFailedCallback.Dispose(); }
                foreach (Peer peer in peers.Values) {
                    peer.Authentication.Dispose();
                    CloseChannel(peer.SteamId);
                }
            } catch (Exception exception) {
                failureReason = exception.GetType().Name + ": " + exception.Message;
            } finally {
                if (pinnedSendBuffer.IsAllocated) { pinnedSendBuffer.Free(); }
                peers.Clear();
                steamPeers.Clear();
                lock (bindingSynchronization) {
                    while (bindings.Count > 0) {
                        byte[] secret = bindings.Dequeue().Secret;
                        if (secret != null) { CryptographicOperations.ZeroMemory(secret); }
                    }
                }
                lock (sessionSynchronization) { sessionChanges.Clear(); }
                incoming.Clear();
                outgoing.Clear();
                state = VoiceTransportState.Stopped;
            }
        }

        public bool TryReceive(out ulong peerId, out VoicePacket packet) => incoming.TryDequeue(out peerId, out packet);

        private void HandleSessionRequested(SteamNetworkingMessagesSessionRequest_t e) {
            EnqueueSessionChange(e.m_identityRemote.GetSteamID64(), false);
        }

        private void HandleSessionFailed(SteamNetworkingMessagesSessionFailed_t e) {
            EnqueueSessionChange(e.m_info.m_identityRemote.GetSteamID64(), true);
        }

        private void EnqueueSessionChange(ulong steamId, bool failed) {
            lock (sessionSynchronization) {
                if (!disposed && sessionChanges.Count < configuration.Options.MaxPeers * 4) { sessionChanges.Enqueue(new SessionChange(steamId, failed)); }
            }
        }

        private void ApplyBindings() {
            lock (bindingSynchronization) {
                while (bindings.Count > 0) {
                    BindingChange change = bindings.Dequeue();
                    if (peers.TryGetValue(change.PeerId, out Peer previous)) {
                        previous.Authentication.Dispose();
                        CloseChannel(previous.SteamId);
                        peers.Remove(change.PeerId);
                        steamPeers.Remove(previous.SteamId);
                    }
                    if (change.Secret == null) { continue; }
                    if (peers.Count < configuration.Options.MaxPeers) {
                        Peer peer = new(change.PeerId, change.SteamId, new VoiceConnectionAuthentication(configuration.Epoch, configuration.LocalPeerId, change.PeerId, change.Secret));
                        peers.Add(change.PeerId, peer);
                        steamPeers[change.SteamId] = peer;
                    }
                    CryptographicOperations.ZeroMemory(change.Secret);
                }
            }
        }

        private void ProcessSessions() {
            for (int i = 0; i < configuration.Options.MaxPeers * 4; i++) {
                SessionChange change;
                lock (sessionSynchronization) {
                    if (sessionChanges.Count == 0) { return; }
                    change = sessionChanges.Dequeue();
                }
                if (!steamPeers.TryGetValue(change.SteamId, out Peer peer)) { continue; }
                if (change.Failed) {
                    peer.IsBound = false;
                    if (!configuration.IsAuthority) { state = VoiceTransportState.ConnectionLost; }
                    continue;
                }
                SteamNetworkingIdentity identity = new();
                identity.SetSteamID(new CSteamID(change.SteamId));
                SteamMessages.AcceptSessionWithUser(ref identity);
            }
        }

        private void Receive() {
            for (int batch = 0; batch < 8; batch++) {
                int count = SteamMessages.ReceiveMessagesOnChannel(BoundPort, receivedPointers, receivedPointers.Length);
                if (count <= 0) { return; }
                try {
                    for (int i = 0; i < count; i++) {
                        SteamNetworkingMessage_t message = Marshal.PtrToStructure<SteamNetworkingMessage_t>(receivedPointers[i]);
                        if (message.m_cbSize < VoiceConnectionAuthentication.HEADER_BYTES + VoiceConnectionAuthentication.AUTHENTICATION_BYTES || message.m_cbSize > receiveBuffer.Length ||
                            !steamPeers.TryGetValue(message.m_identityPeer.GetSteamID64(), out Peer peer)) { continue; }
                        Marshal.Copy(message.m_pData, receiveBuffer, 0, message.m_cbSize);
                        if (!peer.Authentication.TryRead(receiveBuffer.AsSpan(0, message.m_cbSize), out byte kind, out VoicePacket packet)) { continue; }
                        if (kind == VoiceConnectionAuthentication.HELLO && configuration.IsAuthority) {
                            peer.IsBound = true;
                            Send(peer, VoiceConnectionAuthentication.ACKNOWLEDGMENT, default);
                        } else if (kind == VoiceConnectionAuthentication.ACKNOWLEDGMENT && peer.PeerId == configuration.AuthorityPeerId) {
                            peer.IsBound = true;
                            state = VoiceTransportState.Ready;
                        } else if (kind == VoiceConnectionAuthentication.MEDIA && peer.IsBound) {
                            incoming.Enqueue(peer.PeerId, packet);
                        }
                    }
                } finally {
                    for (int i = 0; i < count; i++) {
                        SteamNetworkingMessage_t.Release(receivedPointers[i]);
                        receivedPointers[i] = IntPtr.Zero;
                    }
                }
            }
        }

        private void Send(Peer peer, byte kind, VoicePacket packet) {
            if (!peer.Authentication.TryWrite(kind, packet, sendBuffer, out int length) || !packet.CanTransmit) { return; }
            SteamNetworkingIdentity identity = new();
            identity.SetSteamID(new CSteamID(peer.SteamId));
            int flags = kind == VoiceConnectionAuthentication.MEDIA ? Constants.k_nSteamNetworkingSend_UnreliableNoDelay : Constants.k_nSteamNetworkingSend_ReliableNoNagle;
            EResult result = SteamMessages.SendMessageToUser(ref identity, pinnedSendBuffer.AddrOfPinnedObject(), (uint)length,
                flags | Constants.k_nSteamNetworkingSend_AutoRestartBrokenSession, BoundPort);
            if (result == EResult.k_EResultNoConnection || result == EResult.k_EResultInvalidState) {
                peer.IsBound = false;
                if (!configuration.IsAuthority) { state = VoiceTransportState.ConnectionLost; }
            }
        }

        private void CloseChannel(ulong steamId) {
            SteamNetworkingIdentity identity = new();
            identity.SetSteamID(new CSteamID(steamId));
            SteamMessages.CloseChannelWithUser(ref identity, BoundPort);
        }

    }

}
