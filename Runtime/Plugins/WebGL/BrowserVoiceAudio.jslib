mergeInto(LibraryManager.library, {
    $LockyawVoice: {
        context: null,
        captureModule: null,
        stream: null,
        captureSource: null,
        captureNode: null,
        captureGain: null,
        requested: false,
        generation: 0,
        state: 0,
        error: "",
        samples: null,
        readPosition: 0,
        sampleCount: 0,
        droppedSamples: 0,
        discontinuities: 0,
        playbacks: {},
        nextPlaybackId: 1,
        listenersInstalled: false,

        ensureContext: function() {
            if (!LockyawVoice.listenersInstalled) {
                LockyawVoice.listenersInstalled = true;
                const resume = function() {
                    if (LockyawVoice.context && LockyawVoice.context.state !== "running") {
                        LockyawVoice.context.resume().catch(function() {});
                    }
                };
                window.addEventListener("pointerdown", resume, true);
                window.addEventListener("keydown", resume, true);
                window.addEventListener("touchend", resume, true);
                window.addEventListener("pagehide", function() {
                    LockyawVoice.stopMicrophone();
                    Object.keys(LockyawVoice.playbacks).forEach(function(id) { LockyawVoice.clearPlayback(id); });
                });
            }
            if (LockyawVoice.context && LockyawVoice.context.state !== "closed") { return LockyawVoice.context; }
            const Context = window.AudioContext || window.webkitAudioContext;
            if (!Context) { throw new Error("This browser does not support Web Audio."); }
            LockyawVoice.context = new Context({ latencyHint: "interactive" });
            LockyawVoice.captureModule = null;
            return LockyawVoice.context;
        },

        stopMicrophone: function() {
            LockyawVoice.generation++;
            LockyawVoice.requested = false;
            LockyawVoice.state = 0;
            if (LockyawVoice.captureSource) { LockyawVoice.captureSource.disconnect(); }
            if (LockyawVoice.captureNode) {
                LockyawVoice.captureNode.port.onmessage = null;
                LockyawVoice.captureNode.port.postMessage({ stop: true });
                LockyawVoice.captureNode.disconnect();
            }
            if (LockyawVoice.captureGain) { LockyawVoice.captureGain.disconnect(); }
            if (LockyawVoice.stream) {
                LockyawVoice.stream.getTracks().forEach(function(track) {
                    track.onended = null;
                    track.stop();
                });
            }
            LockyawVoice.stream = null;
            LockyawVoice.captureSource = null;
            LockyawVoice.captureNode = null;
            LockyawVoice.captureGain = null;
            LockyawVoice.readPosition = 0;
            LockyawVoice.sampleCount = 0;
        },

        failMicrophone: function(state, message) {
            LockyawVoice.stopMicrophone();
            LockyawVoice.state = state;
            LockyawVoice.error = message;
        },

        loadCaptureModule: function(context) {
            if (LockyawVoice.captureModule) { return LockyawVoice.captureModule; }
            const source = [
                "class LockyawCaptureProcessor extends AudioWorkletProcessor {",
                "constructor() {",
                "super(); this.previous = 0; this.position = 0; this.nextPosition = 0;",
                "this.block = new Float32Array(480); this.count = 0; this.pending = 0; this.dropped = 0; this.stopped = false;",
                "this.port.onmessage = (event) => { if (event.data.stop) { this.stopped = true; } else { this.pending = Math.max(0, this.pending - 1); } };",
                "}",
                "process(inputs) {",
                "if (this.stopped) { return false; }",
                "const channels = inputs[0]; if (!channels || channels.length === 0) { return true; }",
                "const ratio = sampleRate / 48000;",
                "for (let sampleIndex = 0; sampleIndex < channels[0].length; sampleIndex++) {",
                "let sample = 0; for (let channelIndex = 0; channelIndex < channels.length; channelIndex++) { sample += channels[channelIndex][sampleIndex]; }",
                "sample /= channels.length; if (this.position === 0) { this.previous = sample; }",
                "while (this.nextPosition <= this.position) {",
                "const fraction = Math.max(0, Math.min(1, this.nextPosition - this.position + 1));",
                "this.block[this.count++] = this.previous + (sample - this.previous) * fraction; this.nextPosition += ratio;",
                "if (this.count === this.block.length) {",
                "if (this.pending < 4) { const block = this.block; this.port.postMessage({ samples: block, dropped: this.dropped }, [block.buffer]); this.block = new Float32Array(480); this.pending++; this.dropped = 0; }",
                "else { this.dropped += this.block.length; }",
                "this.count = 0;",
                "}",
                "}",
                "this.previous = sample; this.position++;",
                "}",
                "return true;",
                "}",
                "}",
                "registerProcessor('lockyaw-voice-capture', LockyawCaptureProcessor);"
            ].join("\n");
            const address = URL.createObjectURL(new Blob([source], { type: "text/javascript" }));
            LockyawVoice.captureModule = context.audioWorklet.addModule(address).then(function() {
                URL.revokeObjectURL(address);
            }, function(exception) {
                URL.revokeObjectURL(address);
                LockyawVoice.captureModule = null;
                throw exception;
            });
            return LockyawVoice.captureModule;
        },

        queueCapture: function(message) {
            const samples = message.samples;
            if (!samples || !LockyawVoice.samples) { return; }
            const capacity = LockyawVoice.samples.length;
            const overflow = Math.max(0, LockyawVoice.sampleCount + samples.length - capacity);
            if (overflow > 0) {
                LockyawVoice.readPosition = (LockyawVoice.readPosition + overflow) % capacity;
                LockyawVoice.sampleCount -= overflow;
            }
            const dropped = overflow + message.dropped;
            if (dropped > 0) {
                LockyawVoice.droppedSamples += dropped;
                LockyawVoice.discontinuities++;
            }
            let writePosition = (LockyawVoice.readPosition + LockyawVoice.sampleCount) % capacity;
            for (let i = 0; i < samples.length; i++) {
                LockyawVoice.samples[writePosition] = samples[i];
                writePosition = (writePosition + 1) % capacity;
            }
            LockyawVoice.sampleCount += samples.length;
        },

        requestMicrophone: function() {
            if (LockyawVoice.requested) { return; }
            LockyawVoice.stopMicrophone();
            LockyawVoice.error = "";
            if (!window.isSecureContext) {
                LockyawVoice.failMicrophone(6, "Microphone access requires HTTPS or localhost.");
                return;
            }
            if (!navigator.mediaDevices || !navigator.mediaDevices.getUserMedia || typeof AudioWorkletNode === "undefined") {
                LockyawVoice.failMicrophone(6, "This browser does not support microphone voice chat.");
                return;
            }
            let context;
            try {
                context = LockyawVoice.ensureContext();
                if (!context.audioWorklet) { throw new Error("This browser does not support AudioWorklet microphone capture."); }
                context.resume().catch(function() {});
            }
            catch (exception) {
                LockyawVoice.failMicrophone(6, exception.message);
                return;
            }
            const generation = LockyawVoice.generation;
            LockyawVoice.requested = true;
            LockyawVoice.state = 3;
            LockyawVoice.samples = new Float32Array(9600);
            LockyawVoice.droppedSamples = 0;
            LockyawVoice.discontinuities++;
            navigator.mediaDevices.getUserMedia({ audio: { channelCount: 1, echoCancellation: true, noiseSuppression: true, autoGainControl: true }, video: false }).then(function(stream) {
                if (generation !== LockyawVoice.generation || !LockyawVoice.requested) {
                    stream.getTracks().forEach(function(track) { track.stop(); });
                    return;
                }
                LockyawVoice.stream = stream;
                stream.getAudioTracks().forEach(function(track) {
                    track.onended = function() {
                        if (generation === LockyawVoice.generation) {
                            LockyawVoice.failMicrophone(5, "Microphone disconnected or permission was revoked. Enable the microphone to reconnect.");
                        }
                    };
                });
                return LockyawVoice.loadCaptureModule(context).then(function() {
                    if (generation !== LockyawVoice.generation || !LockyawVoice.requested) { return; }
                    if (!stream.getAudioTracks().some(function(track) { return track.readyState === "live"; })) {
                        LockyawVoice.failMicrophone(5, "The microphone is no longer available.");
                        return;
                    }
                    const source = context.createMediaStreamSource(stream);
                    const node = new AudioWorkletNode(context, "lockyaw-voice-capture", { numberOfInputs: 1, numberOfOutputs: 1, outputChannelCount: [1] });
                    const gain = context.createGain();
                    gain.gain.value = 0;
                    LockyawVoice.captureSource = source;
                    LockyawVoice.captureNode = node;
                    LockyawVoice.captureGain = gain;
                    node.port.onmessage = function(event) {
                        if (generation !== LockyawVoice.generation || !LockyawVoice.requested) { return; }
                        LockyawVoice.queueCapture(event.data);
                        node.port.postMessage({ acknowledge: true });
                    };
                    node.onprocessorerror = function() {
                        if (generation === LockyawVoice.generation) {
                            LockyawVoice.failMicrophone(6, "Browser microphone processing stopped. Enable the microphone to retry.");
                        }
                    };
                    source.connect(node);
                    node.connect(gain);
                    gain.connect(context.destination);
                    LockyawVoice.state = 4;
                });
            }).catch(function(exception) {
                if (generation !== LockyawVoice.generation) { return; }
                if (exception.name === "NotAllowedError" || exception.name === "SecurityError") {
                    LockyawVoice.failMicrophone(2, "Microphone permission was denied. Allow the microphone in the browser site settings, then try again.");
                }
                else if (exception.name === "NotFoundError" || exception.name === "DevicesNotFoundError") {
                    LockyawVoice.failMicrophone(1, "No microphone was found. Connect a microphone, then try again.");
                }
                else {
                    LockyawVoice.failMicrophone(6, "Could not open the microphone: " + exception.message);
                }
            });
        },

        clearPlayback: function(id) {
            const playback = LockyawVoice.playbacks[id];
            if (!playback) { return; }
            playback.sources.forEach(function(source) {
                source.onended = null;
                try { source.stop(); } catch (exception) {}
                source.disconnect();
            });
            playback.sources.length = 0;
            playback.nextTime = 0;
        }
    },

    LockyawVoice_IsSupported__deps: ["$LockyawVoice"],
    LockyawVoice_IsSupported: function() {
        return window.isSecureContext && navigator.mediaDevices && navigator.mediaDevices.getUserMedia && typeof AudioWorkletNode !== "undefined" && (window.AudioContext || window.webkitAudioContext) ? 1 : 0;
    },

    LockyawVoice_IsMicrophoneRequested__deps: ["$LockyawVoice"],
    LockyawVoice_IsMicrophoneRequested: function() { return LockyawVoice.requested ? 1 : 0; },

    LockyawVoice_CaptureState__deps: ["$LockyawVoice"],
    LockyawVoice_CaptureState: function() { return LockyawVoice.state; },

    LockyawVoice_GetError__deps: ["$LockyawVoice", "$stringToUTF8"],
    LockyawVoice_GetError: function(destination, capacity) { stringToUTF8(LockyawVoice.error, destination, capacity); },

    LockyawVoice_RequestMicrophone__deps: ["$LockyawVoice"],
    LockyawVoice_RequestMicrophone: function() { LockyawVoice.requestMicrophone(); },

    LockyawVoice_StopMicrophone__deps: ["$LockyawVoice"],
    LockyawVoice_StopMicrophone: function() { LockyawVoice.stopMicrophone(); },

    LockyawVoice_ResumePlayback__deps: ["$LockyawVoice"],
    LockyawVoice_ResumePlayback: function() {
        try { LockyawVoice.ensureContext().resume().catch(function() {}); }
        catch (exception) { LockyawVoice.error = exception.message; }
    },

    LockyawVoice_ReadCapture__deps: ["$LockyawVoice"],
    LockyawVoice_ReadCapture: function(destination, capacity) {
        if (LockyawVoice.state !== 4 || !LockyawVoice.samples) { return 0; }
        const count = Math.min(capacity, LockyawVoice.sampleCount);
        for (let i = 0; i < count; i++) {
            HEAPF32[(destination >> 2) + i] = LockyawVoice.samples[LockyawVoice.readPosition];
            LockyawVoice.readPosition = (LockyawVoice.readPosition + 1) % LockyawVoice.samples.length;
        }
        LockyawVoice.sampleCount -= count;
        return count;
    },

    LockyawVoice_QueuedCaptureSamples__deps: ["$LockyawVoice"],
    LockyawVoice_QueuedCaptureSamples: function() { return LockyawVoice.sampleCount; },

    LockyawVoice_DroppedCaptureSamples__deps: ["$LockyawVoice"],
    LockyawVoice_DroppedCaptureSamples: function() { return LockyawVoice.droppedSamples; },

    LockyawVoice_CaptureDiscontinuities__deps: ["$LockyawVoice"],
    LockyawVoice_CaptureDiscontinuities: function() { return LockyawVoice.discontinuities; },

    LockyawVoice_CaptureGeneration__deps: ["$LockyawVoice"],
    LockyawVoice_CaptureGeneration: function() { return LockyawVoice.generation; },

    LockyawVoice_CreatePlayback__deps: ["$LockyawVoice"],
    LockyawVoice_CreatePlayback: function() {
        try {
            LockyawVoice.ensureContext();
            const id = LockyawVoice.nextPlaybackId++;
            LockyawVoice.playbacks[id] = { nextTime: 0, sources: [] };
            return id;
        }
        catch (exception) {
            LockyawVoice.error = exception.message;
            return 0;
        }
    },

    LockyawVoice_DestroyPlayback__deps: ["$LockyawVoice"],
    LockyawVoice_DestroyPlayback: function(id) {
        LockyawVoice.clearPlayback(id);
        delete LockyawVoice.playbacks[id];
    },

    LockyawVoice_ClearPlayback__deps: ["$LockyawVoice"],
    LockyawVoice_ClearPlayback: function(id) { LockyawVoice.clearPlayback(id); },

    LockyawVoice_PlaybackSeconds__deps: ["$LockyawVoice"],
    LockyawVoice_PlaybackSeconds: function(id) {
        const playback = LockyawVoice.playbacks[id];
        const context = LockyawVoice.context;
        if (!playback || !context || context.state !== "running") {
            LockyawVoice.clearPlayback(id);
            return -1;
        }
        return Math.max(0, playback.nextTime - context.currentTime);
    },

    LockyawVoice_PlaySamples__deps: ["$LockyawVoice"],
    LockyawVoice_PlaySamples: function(id, samples, count, gain) {
        const playback = LockyawVoice.playbacks[id];
        const context = LockyawVoice.context;
        if (!playback || !context || context.state !== "running" || count <= 0 || count > 4800) { return; }
        if (playback.nextTime - context.currentTime > 0.12 || playback.sources.length >= 12) { LockyawVoice.clearPlayback(id); }
        const buffer = context.createBuffer(1, count, 48000);
        const output = buffer.getChannelData(0);
        for (let i = 0; i < count; i++) { output[i] = HEAPF32[(samples >> 2) + i] * gain; }
        const source = context.createBufferSource();
        source.buffer = buffer;
        source.connect(context.destination);
        playback.sources.push(source);
        source.onended = function() {
            const index = playback.sources.indexOf(source);
            if (index >= 0) { playback.sources.splice(index, 1); }
            source.disconnect();
        };
        const startTime = Math.max(context.currentTime + 0.005, playback.nextTime);
        source.start(startTime);
        playback.nextTime = startTime + count / 48000;
    }
});
