using System;
using System.Diagnostics;
using System.Threading;
using Debug = UnityEngine.Debug;

namespace Lockyaw.VoiceChat {

    internal sealed class VoiceCaptureProcessor : IVoiceProcessor, IVoiceWaitSource {

        internal VoiceCaptureState State => (VoiceCaptureState)Volatile.Read(ref state);
        internal bool IsSpeaking => Volatile.Read(ref speaking) != 0;
        internal byte Level => (byte)Volatile.Read(ref level);
        internal VoiceCaptureDiagnostics Diagnostics => Volatile.Read(ref diagnostics);
        internal string Fault => Volatile.Read(ref fault);

        // The first frames of each talk spurt carry the marker, so one lost packet does not hide the spurt boundary.
        private const int TALK_SPURT_MARKED_FRAMES = 3;
        // Frames shorter than the device period would leave in bursts without lowering delay, so capture falls back to this length.
        private const int DEVICE_FALLBACK_FRAME_SAMPLES = (int)VoiceFrameLength.TenMilliseconds;
        private const int MAXIMUM_FRAMES_PER_PASS = 16;
        private const int MAXIMUM_CAPTURE_BATCH_SAMPLES = 4800;
#if UNITY_WEBGL && !UNITY_EDITOR
        private const int STALE_BACKLOG_SAMPLES = 4800;
#endif

        private readonly IVoiceCaptureSource capture;
        private readonly IVoiceCaptureSignal signal;
        private readonly IVoiceFrameSink network;
        private readonly VoiceRouteId routeId;
        private readonly VoiceCodecConfiguration configuration;
        private readonly TransmissionMode transmissionMode;
        private readonly float activationThreshold;
        private readonly float activationRelease;
        private readonly float reconnectInterval;
        private float[] frameSamples;
        private readonly float[] readSamples = new float[MAXIMUM_CAPTURE_BATCH_SAMPLES];
        private VoiceCaptureControl control;
        private VoiceEncoderSession encoder;
        private VoiceDeviceId activeDevice;
        private VoiceDeviceId reportedDevice;
        private bool hasReportedDevice;
        private VoiceCaptureDiagnostics diagnostics = new();
        private string fault = "";
        private double retryAt;
        private double releaseAt;
        private double nextDiagnosticsAt;
        private long observedDiscontinuities;
        private long capturedFrames;
        private long encodedFrames;
        private long suppressedFrames;
        private long submittedFrames;
        private long staleSamples;
        private uint sequence;
        private int frameLength;
        private int sampleCount;
        private int maximumFramesPerPass;
        private int talkSpurtFramesRemaining;
        private int state;
        private int speaking;
        private int level;
        private int stopped;
        private bool captureStarted;
        private bool wasTransmitting;

        internal VoiceCaptureProcessor(IVoiceFrameSink network, VoiceRouteId routeId, VoiceCodecConfiguration configuration, TransmissionMode transmissionMode, float activationThreshold, float activationRelease, float reconnectInterval, IVoiceCaptureSource capture = null) {
#if UNITY_WEBGL && !UNITY_EDITOR
            this.capture = capture == null ? new BrowserVoiceCapture() : capture;
#else
            this.capture = capture == null ? new NativeVoiceCapture() : capture;
#endif
            signal = this.capture as IVoiceCaptureSignal;
            this.network = network;
            this.routeId = routeId;
            this.configuration = configuration;
            this.transmissionMode = transmissionMode;
            this.activationThreshold = activationThreshold;
            this.activationRelease = activationRelease;
            this.reconnectInterval = reconnectInterval;
            frameLength = configuration.SamplesPerFrame;
            frameSamples = new float[frameLength];
        }

        public void Dispose() {
            Interlocked.Exchange(ref stopped, 1);
            try { StopResources(); }
            finally { capture.Dispose(); }
        }

        public bool WaitForWork(int timeoutMilliseconds) {
            if (signal == null || encoder == null || Volatile.Read(ref stopped) != 0) { return false; }
            return capture.QueuedSamples >= frameLength - sampleCount || signal.WaitForSamples(timeoutMilliseconds);
        }

        public void InterruptWait() {
            if (signal != null) { signal.InterruptWait(); }
        }

        public void Process(double currentTime) {
            VoiceCaptureControl current = Volatile.Read(ref control);
            if (Volatile.Read(ref stopped) != 0 || current == null || !current.Enabled || current.DeviceId.IsNone) {
                StopResources();
                retryAt = 0d;
                PublishDiagnostics(currentTime);
                return;
            }
            try {
                if (activeDevice != current.DeviceId) {
                    StopResources();
                    activeDevice = current.DeviceId;
                    retryAt = 0d;
                    nextDiagnosticsAt = 0d;
                }
                if (encoder == null) {
                    if (currentTime < retryAt) { return; }
                    activeDevice = current.DeviceId;
                    if (signal != null) { signal.SetPreferredPeriod(Math.Min(configuration.SamplesPerFrame, DEVICE_FALLBACK_FRAME_SAMPLES)); }
                    VoiceCaptureState captureState = capture.Start(activeDevice);
                    Volatile.Write(ref state, (int)captureState);
#if UNITY_WEBGL && !UNITY_EDITOR
                    if (captureState == VoiceCaptureState.Opening) { captureStarted = true; }
#endif
                    if (captureState != VoiceCaptureState.Running) {
#if UNITY_WEBGL && !UNITY_EDITOR
                        retryAt = currentTime + (captureState == VoiceCaptureState.Opening ? .05d : reconnectInterval);
#else
                        retryAt = currentTime + reconnectInterval;
#endif
                        PublishDiagnostics(currentTime);
                        return;
                    }
                    captureStarted = true;
                    StartEncoder();
                    ReportDevicePeriod();
                    Volatile.Write(ref fault, "");
                    observedDiscontinuities = capture.DiscontinuityCount;
                }
                if (capture.State != VoiceCaptureState.Running) {
                    VoiceCaptureState captureState = capture.State;
                    StopResources();
                    Volatile.Write(ref state, (int)captureState);
                    retryAt = currentTime + reconnectInterval;
                    PublishDiagnostics(currentTime);
                    return;
                }
#if UNITY_WEBGL && !UNITY_EDITOR
                DiscardStaleSamples();
#endif
                int maximumSamples = Math.Min(readSamples.Length, frameLength * MAXIMUM_FRAMES_PER_PASS - sampleCount);
                int received = capture.Read(readSamples, maximumSamples);
                long discontinuities = capture.DiscontinuityCount;
                if (discontinuities != observedDiscontinuities) {
                    observedDiscontinuities = discontinuities;
                    encoder.Dispose();
                    StartEncoder();
                }

                int processed = 0;
                if (received > 0) {
                    long batchStartTicks = GetFirstSampleTicks(received);
                    int offset = 0;
                    while (offset < received) {
                        int copied = Math.Min(frameLength - sampleCount, received - offset);
                        Array.Copy(readSamples, offset, frameSamples, sampleCount, copied);
                        sampleCount += copied;
                        offset += copied;
                        if (sampleCount != frameLength) { continue; }
                        sampleCount = 0;
                        long frameStartTicks = batchStartTicks + (long)(offset - frameLength) * Stopwatch.Frequency / VoiceEncoderSession.SAMPLE_RATE;
                        ProcessFrame(current, currentTime, frameStartTicks);
                        processed++;
                    }
                }
                maximumFramesPerPass = Math.Max(maximumFramesPerPass, processed);
                PublishDiagnostics(currentTime);
            }
            catch (Exception exception) {
                Volatile.Write(ref fault, exception.Message);
                StopResources();
                Volatile.Write(ref state, (int)VoiceCaptureState.BackendUnavailable);
                retryAt = currentTime + reconnectInterval;
                PublishDiagnostics(currentTime);
            }
        }

        internal void Configure(bool enabled, VoiceDeviceId deviceId, bool transmissionHeld, bool muted, ConversationMembership membership, ulong sourceClientId, float microphoneVolume) {
            microphoneVolume = float.IsNaN(microphoneVolume) || float.IsInfinity(microphoneVolume) ? 0f : Math.Clamp(microphoneVolume, 0f, 4f);
            VoiceCaptureControl current = Volatile.Read(ref control);
            if (current != null && current.Enabled == enabled && current.DeviceId == deviceId && current.TransmissionHeld == transmissionHeld &&
                current.Muted == muted && current.Membership == membership && current.SourceClientId == sourceClientId && current.MicrophoneVolume == microphoneVolume) { return; }
            Configure(new VoiceCaptureControl(enabled, deviceId, transmissionHeld, muted, membership, sourceClientId, microphoneVolume));
        }

        internal void Configure(VoiceCaptureControl nextControl) {
            Volatile.Write(ref control, nextControl);
        }

        internal void Stop() {
            Interlocked.Exchange(ref stopped, 1);
            InterruptWait();
        }

        internal void ResetDiagnostics() {
            capturedFrames = 0;
            encodedFrames = 0;
            suppressedFrames = 0;
            submittedFrames = 0;
            staleSamples = 0;
            maximumFramesPerPass = 0;
            nextDiagnosticsAt = 0d;
        }

        // Starts a new stream with the frame length that matches how often the device delivers audio.
        private void StartEncoder() {
            frameLength = SelectFrameLength();
            if (frameSamples.Length != frameLength) {
                frameSamples = new float[frameLength];
            }
            encoder = new(frameLength == configuration.SamplesPerFrame ? configuration : new VoiceCodecConfiguration((VoiceFrameLength)frameLength, configuration.BitRate, configuration.Complexity, configuration.ExpectedPacketLossPercent, configuration.UseVariableBitRate, configuration.UseForwardErrorCorrection, configuration.UseDiscontinuousTransmission, configuration.Application));
            sampleCount = 0;
            sequence = 0;
            wasTransmitting = false;
        }

        // Logs once per microphone when its device period forces longer frames, so player logs show which hardware adds delay.
        private void ReportDevicePeriod() {
            VoiceDeviceId device = capture.Device.Id;
            if (frameLength == configuration.SamplesPerFrame || hasReportedDevice && reportedDevice == device) { return; }
            hasReportedDevice = true;
            reportedDevice = device;
            Debug.Log($"Voice capture: '{capture.Device.DisplayName}' delivers audio every {signal.DevicePeriodSamples / 48f:0.##} ms, so voice frames are {frameLength / 48} ms instead of {configuration.SamplesPerFrame / 48} ms.");
        }

        private int SelectFrameLength() {
            int configured = configuration.SamplesPerFrame;
            int devicePeriod = signal == null ? 0 : signal.DevicePeriodSamples;
            return configured < DEVICE_FALLBACK_FRAME_SAMPLES && devicePeriod * 2 > configured * 3 ? DEVICE_FALLBACK_FRAME_SAMPLES : configured;
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        private void DiscardStaleSamples() {
            int queued = capture.QueuedSamples;
            if (queued <= Math.Max(STALE_BACKLOG_SAMPLES, frameLength * 2)) { return; }
            int remaining = queued - frameLength;
            while (remaining > 0) {
                int discarded = capture.Read(readSamples, Math.Min(readSamples.Length, remaining));
                if (discarded == 0) { break; }
                remaining -= discarded;
                staleSamples += discarded;
            }
            sampleCount = 0;
        }
#endif

        private long GetFirstSampleTicks(int samplesRead) {
            long samplesBehind = (long)capture.QueuedSamples + samplesRead;
            return Stopwatch.GetTimestamp() - samplesBehind * Stopwatch.Frequency / VoiceEncoderSession.SAMPLE_RATE;
        }

        private void ProcessFrame(VoiceCaptureControl current, double currentTime, long firstSampleTicks) {
            capturedFrames++;
            float[] samples = frameSamples;
            if (current.MicrophoneVolume != 1f) { AudioMath.ApplyGain(samples, samples, current.MicrophoneVolume); }
            float decibels = AudioMath.GetDecibels(samples);
            byte networkLevel = AudioMath.GetNetworkLevel(decibels);
            if (decibels >= activationThreshold) { releaseAt = currentTime + activationRelease; }
            bool active = decibels >= activationThreshold || currentTime < releaseAt;
            bool transmit = !current.Muted && (transmissionMode == TransmissionMode.Open || transmissionMode == TransmissionMode.PushToTalk && current.TransmissionHeld || transmissionMode == TransmissionMode.VoiceActivated && active);
            Volatile.Write(ref speaking, transmit && active ? 1 : 0);
            Volatile.Write(ref level, transmit ? networkLevel : 0);
            if (!transmit) {
                wasTransmitting = false;
                return;
            }
            if (!wasTransmitting) {
                wasTransmitting = true;
                talkSpurtFramesRemaining = TALK_SPURT_MARKED_FRAMES;
            }
            encodedFrames++;
            if (!encoder.TryEncode(samples, sequence, networkLevel, out VoiceFrame frame)) {
                suppressedFrames++;
                return;
            }
            sequence = unchecked(sequence + 1);
            frame.SourceClientId = current.SourceClientId;
            frame = frame.WithMembership(current.Membership);
            if (talkSpurtFramesRemaining > 0) {
                frame.StartsTalkSpurt = true;
                talkSpurtFramesRemaining--;
            }
            VoiceCaptureControl latest = Volatile.Read(ref control);
            if (Volatile.Read(ref stopped) != 0 || latest == null || !latest.Enabled || latest.Muted || latest.DeviceId != current.DeviceId || latest.SourceClientId != current.SourceClientId || latest.Membership != current.Membership || transmissionMode == TransmissionMode.PushToTalk && !latest.TransmissionHeld) { return; }
            VoiceLatencyProbe.RecordCapture(frame.StreamId, frame.Sequence, firstSampleTicks);
            if (network.Submit(routeId, frame)) { submittedFrames++; }
        }

        private void StopResources() {
            VoiceEncoderSession previousEncoder = encoder;
            encoder = null;
            try {
                if (previousEncoder != null) { previousEncoder.Dispose(); }
            }
            finally {
                if (captureStarted) {
                    captureStarted = false;
                    capture.Stop();
                }
                sampleCount = 0;
                releaseAt = 0d;
                wasTransmitting = false;
                Volatile.Write(ref speaking, 0);
                Volatile.Write(ref level, 0);
                Volatile.Write(ref state, (int)VoiceCaptureState.Disabled);
            }
        }

        private void PublishDiagnostics(double currentTime) {
            if (currentTime < nextDiagnosticsAt) { return; }
            nextDiagnosticsAt = currentTime + .05d;
            bool running = encoder != null;
            VoiceCaptureDiagnostics snapshot = new(capture.Device.DisplayName, State, capture.SampleRate, capture.QueuedSamples / 48f, (capture.DroppedSamples + staleSamples) / 48f, capturedFrames, encodedFrames, suppressedFrames, submittedFrames, maximumFramesPerPass, capture.Device.Id,
                running ? frameLength / 48f : 0f, running && signal != null ? signal.DevicePeriodSamples / 48f : 0f, running && signal != null && signal.CanSignal);
            Volatile.Write(ref diagnostics, snapshot);
        }

    }

}
