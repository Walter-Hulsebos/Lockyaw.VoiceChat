namespace Lockyaw.VoiceChat {

    internal sealed class BrowserVoiceCapture : IVoiceCaptureSource {

        public VoiceDeviceDescriptor Device => new(VoiceDeviceId.Default, "Browser microphone", true);
        public int SampleRate => BrowserVoiceAudio.SAMPLE_RATE;
        public long DroppedSamples => BrowserVoiceAudio.GetDroppedCaptureSamples();
        public long DiscontinuityCount => BrowserVoiceAudio.GetCaptureDiscontinuities();
        public int QueuedSamples => BrowserVoiceAudio.GetQueuedCaptureSamples();
        public VoiceCaptureState State => isDisposed ? VoiceCaptureState.Disabled : BrowserVoiceAudio.CaptureState;

        private int generation = -1;
        private bool isDisposed;

        public void Dispose() {
            if (isDisposed) { return; }
            isDisposed = true;
            Stop();
        }

        public VoiceCaptureState Start(VoiceDeviceId deviceId) {
            if (isDisposed || deviceId.IsNone) { return VoiceCaptureState.Disabled; }
            if (BrowserVoiceAudio.IsMicrophoneRequested) { generation = BrowserVoiceAudio.GetCaptureGeneration(); }
            return State;
        }

        public void Stop() {
            if (generation == BrowserVoiceAudio.GetCaptureGeneration() && BrowserVoiceAudio.IsMicrophoneRequested) { BrowserVoiceAudio.StopMicrophone(); }
            generation = -1;
        }

        public int Read(float[] destination, int maximumSamples) {
            if (State != VoiceCaptureState.Running) { return 0; }
            generation = BrowserVoiceAudio.GetCaptureGeneration();
            return BrowserVoiceAudio.ReadCapture(destination, maximumSamples);
        }

    }

}
