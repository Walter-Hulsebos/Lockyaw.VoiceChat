mergeInto(LibraryManager.library, {
  $LockyawVoiceRtc: {
    peers: {},
    nextHandle: 1,
    maximumPacketBytes: 1500,
    create: function(configuration) {
      if (typeof RTCPeerConnection === "undefined") { return 0; }
      const handle = LockyawVoiceRtc.nextHandle++;
      const peer = { connection: null, channel: null, description: null, error: "", packets: [], candidates: [], remoteCandidates: [], applyingCandidates: false, remoteReady: false, closed: false, busy: false };
      LockyawVoiceRtc.peers[handle] = peer;
      try {
        peer.connection = new RTCPeerConnection(configuration);
        peer.connection.onicecandidate = function(event) {
          if (!peer.closed && event.candidate && peer.candidates.length < 256) { peer.candidates.push(JSON.stringify(event.candidate.toJSON())); }
        };
        peer.connection.ondatachannel = function(event) { LockyawVoiceRtc.bind(peer, event.channel); };
        peer.connection.onconnectionstatechange = function() {
          if (peer.closed) { return; }
          if (peer.connection.connectionState === "failed" || peer.connection.connectionState === "closed") {
            peer.error = "Voice connection failed. Check LAN/firewall access or the configured voice TURN server.";
          }
        };
      } catch (error) { peer.error = error.message; }
      return handle;
    },
    bind: function(peer, channel) {
      if (peer.closed || peer.channel || channel.label !== "lockyaw-voice") { channel.close(); return; }
      peer.channel = channel;
      channel.binaryType = "arraybuffer";
      channel.onmessage = function(event) {
        if (peer.closed || !(event.data instanceof ArrayBuffer) || event.data.byteLength > LockyawVoiceRtc.maximumPacketBytes) { return; }
        if (peer.packets.length >= 128) { peer.packets.shift(); }
        peer.packets.push({ bytes: new Uint8Array(event.data), receivedAt: performance.now() });
      };
      channel.onerror = function() { if (!peer.closed) { peer.error = "The voice data channel failed."; } };
      channel.onclose = function() { if (!peer.closed) { peer.error = "The voice data channel closed."; } };
    },
    applyCandidates: async function(peer) {
      if (peer.closed || !peer.remoteReady || peer.applyingCandidates) { return; }
      peer.applyingCandidates = true;
      try {
        while (!peer.closed && peer.remoteCandidates.length > 0) {
          try { await peer.connection.addIceCandidate(peer.remoteCandidates.shift()); }
          catch (error) { }
        }
      } finally { peer.applyingCandidates = false; }
    },
    offer: async function(peer) {
      if (!peer || peer.closed || !peer.connection || peer.busy) { return; }
      peer.busy = true;
      try {
        LockyawVoiceRtc.bind(peer, peer.connection.createDataChannel("lockyaw-voice", { ordered: false, maxRetransmits: 0 }));
        const description = await peer.connection.createOffer();
        if (peer.closed) { return; }
        await peer.connection.setLocalDescription(description);
        if (!peer.closed) { peer.description = peer.connection.localDescription.sdp; }
      } catch (error) { if (!peer.closed) { peer.error = error.message; } }
      finally { peer.busy = false; }
    },
    accept: async function(peer, description, isOffer) {
      if (!peer || peer.closed || !peer.connection || peer.busy || description.length > 32768) { return; }
      peer.busy = true;
      try {
        await peer.connection.setRemoteDescription({ type: isOffer ? "offer" : "answer", sdp: description });
        peer.remoteReady = true;
        LockyawVoiceRtc.applyCandidates(peer);
        if (peer.closed || !isOffer) { return; }
        const answer = await peer.connection.createAnswer();
        if (peer.closed) { return; }
        await peer.connection.setLocalDescription(answer);
        if (!peer.closed) { peer.description = peer.connection.localDescription.sdp; }
      } catch (error) { if (!peer.closed) { peer.error = error.message; } }
      finally { peer.busy = false; }
    },
    copyText: function(value, pointer, capacity) {
      if (!value) { return 0; }
      const bytes = new TextEncoder().encode(value);
      if (bytes.length > capacity) { return -1; }
      HEAPU8.set(bytes, pointer);
      return bytes.length;
    },
    destroy: function(handle) {
      const peer = LockyawVoiceRtc.peers[handle];
      if (!peer) { return; }
      peer.closed = true;
      if (peer.channel) { peer.channel.close(); }
      if (peer.connection) { peer.connection.close(); }
      peer.packets.length = 0;
      delete LockyawVoiceRtc.peers[handle];
    }
  },
  LockyawVoiceRtc_AddCandidate__deps: ["$LockyawVoiceRtc"],
  LockyawVoiceRtc_AddCandidate: function(handle, candidate) {
    const peer = LockyawVoiceRtc.peers[handle];
    if (!peer || peer.closed || peer.remoteCandidates.length >= 256) { return; }
    try { peer.remoteCandidates.push(JSON.parse(UTF8ToString(candidate))); LockyawVoiceRtc.applyCandidates(peer); }
    catch (error) { peer.error = "Invalid voice connection candidate."; }
  },
  LockyawVoiceRtc_Candidate__deps: ["$LockyawVoiceRtc"],
  LockyawVoiceRtc_Candidate: function(handle, pointer, capacity) {
    const peer = LockyawVoiceRtc.peers[handle];
    if (!peer || peer.closed || peer.candidates.length === 0) { return 0; }
    return LockyawVoiceRtc.copyText(peer.candidates.shift(), pointer, capacity);
  },
  LockyawVoiceRtc_Create__deps: ['$LockyawVoiceRtc'],
  LockyawVoiceRtc_Create: function(configuration) { return LockyawVoiceRtc.create(JSON.parse(UTF8ToString(configuration))); },
  LockyawVoiceRtc_Destroy__deps: ['$LockyawVoiceRtc'],
  LockyawVoiceRtc_Destroy: function(handle) { LockyawVoiceRtc.destroy(handle); },
  LockyawVoiceRtc_Offer__deps: ['$LockyawVoiceRtc'],
  LockyawVoiceRtc_Offer: function(handle) { LockyawVoiceRtc.offer(LockyawVoiceRtc.peers[handle]); },
  LockyawVoiceRtc_Accept__deps: ['$LockyawVoiceRtc'],
  LockyawVoiceRtc_Accept: function(handle, description, isOffer) { LockyawVoiceRtc.accept(LockyawVoiceRtc.peers[handle], UTF8ToString(description), isOffer !== 0); },
  LockyawVoiceRtc_State__deps: ['$LockyawVoiceRtc'],
  LockyawVoiceRtc_State: function(handle) {
    const peer = LockyawVoiceRtc.peers[handle];
    return !peer ? 0 : peer.channel && peer.channel.readyState === "open" ? 2 : peer.error ? 3 : 1;
  },
  LockyawVoiceRtc_Error__deps: ['$LockyawVoiceRtc'],
  LockyawVoiceRtc_Error: function(handle, pointer, capacity) {
    const peer = LockyawVoiceRtc.peers[handle];
    return LockyawVoiceRtc.copyText(peer ? peer.error : "WebRTC unavailable.", pointer, capacity);
  },
  LockyawVoiceRtc_Description__deps: ['$LockyawVoiceRtc'],
  LockyawVoiceRtc_Description: function(handle, pointer, capacity) {
    const peer = LockyawVoiceRtc.peers[handle];
    if (!peer) { return 0; }
    const length = LockyawVoiceRtc.copyText(peer.description, pointer, capacity);
    if (length < 0) { peer.error = "Voice connection description exceeds its size limit."; }
    peer.description = null;
    return length;
  },
  LockyawVoiceRtc_Receive__deps: ['$LockyawVoiceRtc'],
  LockyawVoiceRtc_Receive: function(handle, pointer, capacity) {
    const peer = LockyawVoiceRtc.peers[handle];
    if (!peer) { return 0; }
    while (peer.packets.length) {
      const packet = peer.packets.shift();
      if (performance.now() - packet.receivedAt > 100 || packet.bytes.length > capacity) { continue; }
      HEAPU8.set(packet.bytes, pointer);
      return packet.bytes.length;
    }
    return 0;
  },
  LockyawVoiceRtc_Send__deps: ['$LockyawVoiceRtc'],
  LockyawVoiceRtc_Send: function(handle, pointer, length) {
    const peer = LockyawVoiceRtc.peers[handle];
    if (!peer || !peer.channel || peer.channel.readyState !== "open" || peer.channel.bufferedAmount > 8192 || length <= 0 || length > LockyawVoiceRtc.maximumPacketBytes) { return 0; }
    try { peer.channel.send(HEAPU8.slice(pointer, pointer + length)); return 1; }
    catch (error) { return 0; }
  }
});
