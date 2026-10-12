using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Unity.Collections;
using Unity.Jobs;
using Unity.Networking.Transport;
using Unity.Networking.Transport.Relay;

namespace Lockyaw.VoiceChat {

    // An independent voice connection over Unity Transport, such as its own Relay allocation. The driver is created on
    // the main thread once the route is known and is then serviced only by the voice delivery thread, so voice never
    // waits for game frames. Sends run in a job because the driver needs job-thread memory to begin a send.
    public sealed class TransportVoiceCarrier : IVoiceIndependentCarrier {

        private sealed class Peer {
            internal readonly ulong PeerId;
            internal readonly VoiceConnectionAuthentication Authentication;
            internal NetworkConnection Connection;
            internal bool IsBound;

            internal Peer(ulong peerId, VoiceConnectionAuthentication authentication) {
                PeerId = peerId;
                Authentication = authentication;
            }
        }

        private readonly struct BindingChange {
            internal readonly ulong PeerId;
            internal readonly byte[] Secret;

            internal BindingChange(ulong peerId, byte[] secret) {
                PeerId = peerId;
                Secret = secret;
            }
        }

        private struct OutgoingMessage {
            public NetworkConnection Connection;
            public int Offset;
            public int Length;
        }

        private struct SendJob : IJob {
            public NetworkDriver.Concurrent Driver;
            [ReadOnly] public NativeArray<byte> Bytes;
            [ReadOnly] public NativeArray<OutgoingMessage> Messages;
            public int Count;

            public void Execute() {
                for (int i = 0; i < Count; i++) {
                    OutgoingMessage message = Messages[i];
                    if (Driver.BeginSend(NetworkPipeline.Null, message.Connection, out DataStreamWriter writer, message.Length) != 0) { continue; }
                    writer.WriteBytes(Bytes.GetSubArray(message.Offset, message.Length));
                    Driver.EndSend(writer);
                }
            }
        }

        public VoiceTransportCapability Capability => VoiceTransportCapability.Independent;
        public VoiceTransportState State => state;
        public string FailureReason => failureReason;
        public ushort BoundPort => (ushort)Volatile.Read(ref boundPort);
        public string AdvertisedAddress => advertisedAddress;

        private const int MAXIMUM_MESSAGES = 128;

        private readonly VoiceCarrierConfiguration configuration;
        private readonly Task<TransportVoiceRoute> route;
        private readonly Dictionary<ulong, Peer> peers = new();
        private readonly Queue<BindingChange> bindings = new();
        private readonly object bindingSynchronization = new();
        private readonly VoicePacketQueue incoming = new();
        private readonly VoicePacketQueue outgoing = new();
        private readonly byte[] sendBuffer = new byte[VoiceConnectionAuthentication.MAXIMUM_MESSAGE_BYTES];
        private readonly byte[] receiveBuffer = new byte[VoiceConnectionAuthentication.MAXIMUM_MESSAGE_BYTES];
        private NativeArray<byte> sendBytes;
        private NativeArray<OutgoingMessage> sendMessages;
        private NativeArray<byte> receiveBytes;
        private NetworkDriver driver;
        private NetworkEndpoint remoteEndpoint;
        private NetworkConnection authorityConnection;
        private volatile VoiceTransportState state = VoiceTransportState.Connecting;
        private volatile string failureReason = string.Empty;
        private volatile string advertisedAddress = string.Empty;
        private volatile bool opened;
        private volatile bool disposed;
        private int boundPort;
        private bool usesRelay;
        private bool authorityConnected;
        private int sendCount;
        private int sendOffset;
        private long nextHelloAt;
        private long nextReconnectAt;

        // The route source runs on the main thread; Relay allocations complete asynchronously.
        public TransportVoiceCarrier(VoiceCarrierConfiguration configuration, Func<VoiceCarrierConfiguration, Task<TransportVoiceRoute>> routeSource) {
            this.configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
            if (routeSource == null) { throw new ArgumentNullException(nameof(routeSource)); }
            sendBytes = new NativeArray<byte>(MAXIMUM_MESSAGES * VoiceConnectionAuthentication.MAXIMUM_MESSAGE_BYTES, Allocator.Persistent);
            sendMessages = new NativeArray<OutgoingMessage>(MAXIMUM_MESSAGES, Allocator.Persistent);
            receiveBytes = new NativeArray<byte>(VoiceConnectionAuthentication.MAXIMUM_MESSAGE_BYTES, Allocator.Persistent);
            try { route = routeSource(configuration); }
            catch (Exception exception) {
                Fail(exception);
                return;
            }
            PumpMainThread();
        }

        public void BindPeer(ulong peerId, byte[] secret) {
            if (secret == null || secret.Length != UdpVoicePacketCarrier.SECRET_BYTES) { throw new ArgumentException("A 32-byte session binding secret is required.", nameof(secret)); }
            if (peerId == configuration.LocalPeerId) { return; }
            lock (bindingSynchronization) {
                if (!disposed && bindings.Count < configuration.Options.MaxPeers * 2) { bindings.Enqueue(new BindingChange(peerId, (byte[])secret.Clone())); }
            }
        }

        public void RemovePeer(ulong peerId) {
            lock (bindingSynchronization) {
                if (!disposed && bindings.Count < configuration.Options.MaxPeers * 2) { bindings.Enqueue(new BindingChange(peerId, null)); }
            }
        }

        // Main thread. Creating and binding a driver needs main-thread memory, so it happens here once the route is known.
        public void PumpMainThread() {
            if (disposed || opened || route == null || !route.IsCompleted || state == VoiceTransportState.Unavailable) { return; }
            if (!route.IsCompletedSuccessfully) {
                Fail(route.Exception == null ? new OperationCanceledException("The voice route was cancelled.") : route.Exception.GetBaseException());
                return;
            }
            try { Open(route.Result); }
            catch (Exception exception) { Fail(exception); }
        }

        public bool TrySend(ulong peerId, VoicePacket packet) {
            if (disposed || packet.Epoch != configuration.Epoch || !packet.IsValid || !packet.CanTransmit) { return false; }
            outgoing.Enqueue(peerId, packet);
            return true;
        }

        public bool TryReceive(out ulong peerId, out VoicePacket packet) => incoming.TryDequeue(out peerId, out packet);

        // Delivery thread only.
        public void Service() {
            if (disposed || !opened || state == VoiceTransportState.Unavailable) { return; }
            ApplyBindings();
            driver.ScheduleUpdate().Complete();
            if (usesRelay && driver.GetRelayConnectionStatus() == RelayConnectionStatus.AllocationInvalid) {
                Fail(new InvalidOperationException("The voice Relay allocation is no longer valid."));
                return;
            }
            if (configuration.IsAuthority) {
                // Accepted connections are matched to peers by their authenticated hello.
                while (driver.Accept().IsCreated) { }
                if (state == VoiceTransportState.Connecting && (!usesRelay || driver.GetRelayConnectionStatus() == RelayConnectionStatus.Established)) { state = VoiceTransportState.Ready; }
            }
            Receive();
            if (!configuration.IsAuthority) { UpdateAuthorityConnection(); }
            for (int i = 0; i < 256 && outgoing.TryDequeue(out ulong peerId, out VoicePacket packet); i++) {
                if (peers.TryGetValue(peerId, out Peer peer) && peer.IsBound) { Queue(peer, VoiceConnectionAuthentication.MEDIA, packet); }
            }
            Flush();
        }

        // Main thread, after the delivery thread has stopped.
        public void Dispose() {
            lock (bindingSynchronization) {
                if (disposed) { return; }
                disposed = true;
                while (bindings.Count > 0) {
                    byte[] secret = bindings.Dequeue().Secret;
                    if (secret != null) { CryptographicOperations.ZeroMemory(secret); }
                }
            }
            foreach (Peer peer in peers.Values) { peer.Authentication.Dispose(); }
            peers.Clear();
            if (driver.IsCreated) { driver.Dispose(); }
            if (sendBytes.IsCreated) { sendBytes.Dispose(); }
            if (sendMessages.IsCreated) { sendMessages.Dispose(); }
            if (receiveBytes.IsCreated) { receiveBytes.Dispose(); }
            incoming.Clear();
            outgoing.Clear();
            state = VoiceTransportState.Stopped;
        }

        private void Open(TransportVoiceRoute selected) {
            NetworkSettings settings = new(Allocator.Temp);
            if (selected.UsesRelay) {
                RelayServerData relay = selected.Relay;
                settings.WithRelayParameters(ref relay);
            }
            driver = NetworkDriver.Create(settings);
            usesRelay = selected.UsesRelay;
            if (configuration.IsAuthority) {
                NetworkEndpoint local = usesRelay ? NetworkEndpoint.AnyIpv4 : ParseEndpoint(selected.Address, selected.Port);
                if (driver.Bind(local) != 0 || driver.Listen() != 0) { throw new InvalidOperationException("The voice connection could not listen."); }
                Volatile.Write(ref boundPort, usesRelay ? 0 : driver.GetLocalEndpoint().Port);
                advertisedAddress = selected.AdvertisedAddress;
            } else {
                remoteEndpoint = usesRelay ? selected.Relay.Endpoint : ParseEndpoint(selected.Address, selected.Port);
                if (driver.Bind(remoteEndpoint.Family == NetworkFamily.Ipv6 ? NetworkEndpoint.AnyIpv6 : NetworkEndpoint.AnyIpv4) != 0) { throw new InvalidOperationException("The voice connection could not bind."); }
                authorityConnection = driver.Connect(remoteEndpoint);
            }
            opened = true;
        }

        private void ApplyBindings() {
            lock (bindingSynchronization) {
                while (bindings.Count > 0) {
                    BindingChange change = bindings.Dequeue();
                    if (peers.TryGetValue(change.PeerId, out Peer previous)) {
                        previous.Authentication.Dispose();
                        if (configuration.IsAuthority && previous.Connection.IsCreated) { driver.Disconnect(previous.Connection); }
                        peers.Remove(change.PeerId);
                    }
                    if (change.Secret == null) { continue; }
                    if (peers.Count < configuration.Options.MaxPeers) {
                        Peer peer = new(change.PeerId, new VoiceConnectionAuthentication(configuration.Epoch, configuration.LocalPeerId, change.PeerId, change.Secret));
                        if (!configuration.IsAuthority) { peer.Connection = authorityConnection; }
                        peers.Add(change.PeerId, peer);
                    }
                    CryptographicOperations.ZeroMemory(change.Secret);
                }
            }
        }

        private void Receive() {
            NetworkEvent.Type type;
            for (int i = 0; i < 1024 && (type = driver.PopEvent(out NetworkConnection connection, out DataStreamReader reader)) != NetworkEvent.Type.Empty; i++) {
                if (type == NetworkEvent.Type.Data) {
                    int length = reader.Length;
                    if (length < VoiceConnectionAuthentication.HEADER_BYTES + VoiceConnectionAuthentication.AUTHENTICATION_BYTES || length > receiveBuffer.Length) { continue; }
                    reader.ReadBytes(receiveBytes.GetSubArray(0, length));
                    NativeArray<byte>.Copy(receiveBytes, 0, receiveBuffer, 0, length);
                    HandleMessage(connection, receiveBuffer.AsSpan(0, length));
                } else if (type == NetworkEvent.Type.Connect && connection == authorityConnection) {
                    authorityConnected = true;
                    nextHelloAt = 0;
                } else if (type == NetworkEvent.Type.Disconnect) {
                    HandleDisconnect(connection);
                }
            }
        }

        private void HandleMessage(NetworkConnection connection, ReadOnlySpan<byte> message) {
            if (!VoiceConnectionAuthentication.TryReadPeerId(message, out ulong peerId) || !peers.TryGetValue(peerId, out Peer peer)) { return; }
            bool fromBoundConnection = peer.Connection == connection;
            if (!fromBoundConnection && !configuration.IsAuthority) { return; }
            if (!peer.Authentication.TryRead(message, out byte kind, out VoicePacket packet)) { return; }
            if (kind == VoiceConnectionAuthentication.HELLO) {
                if (!configuration.IsAuthority) { return; }
                // An authenticated hello binds the peer to the connection it arrived on, replacing any earlier one.
                if (!fromBoundConnection) {
                    if (peer.Connection.IsCreated) { driver.Disconnect(peer.Connection); }
                    peer.Connection = connection;
                }
                peer.IsBound = true;
                Queue(peer, VoiceConnectionAuthentication.ACKNOWLEDGMENT, default);
            } else if (!fromBoundConnection) {
                return;
            } else if (kind == VoiceConnectionAuthentication.ACKNOWLEDGMENT && peer.PeerId == configuration.AuthorityPeerId) {
                peer.IsBound = true;
                state = VoiceTransportState.Ready;
            } else if (kind == VoiceConnectionAuthentication.MEDIA && peer.IsBound) {
                incoming.Enqueue(peer.PeerId, packet);
            }
        }

        private void HandleDisconnect(NetworkConnection connection) {
            foreach (Peer peer in peers.Values) {
                if (peer.Connection != connection) { continue; }
                peer.Connection = default;
                peer.IsBound = false;
            }
            if (configuration.IsAuthority || connection != authorityConnection) { return; }
            authorityConnection = default;
            authorityConnected = false;
            nextReconnectAt = Stopwatch.GetTimestamp() + Stopwatch.Frequency * 2;
            state = VoiceTransportState.ConnectionLost;
        }

        // Client: says hello until the authority acknowledges, and reconnects after the connection drops.
        private void UpdateAuthorityConnection() {
            long now = Stopwatch.GetTimestamp();
            if (!authorityConnection.IsCreated && now >= nextReconnectAt) {
                nextReconnectAt = now + Stopwatch.Frequency * 2;
                authorityConnection = driver.Connect(remoteEndpoint);
                if (peers.TryGetValue(configuration.AuthorityPeerId, out Peer reconnecting)) { reconnecting.Connection = authorityConnection; }
            }
            if (!authorityConnected || now < nextHelloAt || !peers.TryGetValue(configuration.AuthorityPeerId, out Peer authority) || authority.IsBound) { return; }
            nextHelloAt = now + Stopwatch.Frequency / 2;
            Queue(authority, VoiceConnectionAuthentication.HELLO, default);
        }

        private void Queue(Peer peer, byte kind, VoicePacket packet) {
            if (!peer.Connection.IsCreated || kind == VoiceConnectionAuthentication.MEDIA && !packet.CanTransmit) { return; }
            if (!peer.Authentication.TryWrite(kind, packet, sendBuffer, out int length)) { return; }
            if (sendCount == MAXIMUM_MESSAGES) { Flush(); }
            NativeArray<byte>.Copy(sendBuffer, 0, sendBytes, sendOffset, length);
            sendMessages[sendCount++] = new OutgoingMessage { Connection = peer.Connection, Offset = sendOffset, Length = length };
            sendOffset += length;
        }

        private void Flush() {
            if (sendCount == 0) { return; }
            JobHandle sent = new SendJob { Driver = driver.ToConcurrent(), Bytes = sendBytes, Messages = sendMessages, Count = sendCount }.Schedule();
            driver.ScheduleFlushSend(sent).Complete();
            sendCount = 0;
            sendOffset = 0;
        }

        private void Fail(Exception exception) {
            failureReason = exception.GetType().Name + ": " + exception.Message;
            state = VoiceTransportState.Unavailable;
        }

        private static NetworkEndpoint ParseEndpoint(string address, ushort port) {
            if (!NetworkEndpoint.TryParse(address, port, out NetworkEndpoint endpoint)) { throw new ArgumentException("A numeric voice address is required.", nameof(address)); }
            return endpoint;
        }

    }

}
