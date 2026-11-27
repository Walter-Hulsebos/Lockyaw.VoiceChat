using System;
#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace Lockyaw.VoiceChat {

    public static class BrowserVoiceAudio {

        public static bool IsSupported => GetSupport();
        public static bool IsMicrophoneRequested => GetRequested();
        public static bool IsPermissionPending => CaptureState == VoiceCaptureState.Opening;
        public static VoiceCaptureState CaptureState => GetCaptureState();
        public static string Error => GetError();

        internal const int SAMPLE_RATE = 48000;

        public static void RequestMicrophone() {
#if UNITY_WEBGL && !UNITY_EDITOR
            LockyawVoice_RequestMicrophone();
#endif
        }

        public static void StopMicrophone() {
#if UNITY_WEBGL && !UNITY_EDITOR
            LockyawVoice_StopMicrophone();
#endif
        }

        public static void ResumePlayback() {
#if UNITY_WEBGL && !UNITY_EDITOR
            LockyawVoice_ResumePlayback();
#endif
        }

        internal static int CreatePlayback() {
#if UNITY_WEBGL && !UNITY_EDITOR
            return LockyawVoice_CreatePlayback();
#else
            return 0;
#endif
        }

        internal static void DestroyPlayback(int id) {
#if UNITY_WEBGL && !UNITY_EDITOR
            LockyawVoice_DestroyPlayback(id);
#endif
        }

        internal static void ClearPlayback(int id) {
#if UNITY_WEBGL && !UNITY_EDITOR
            LockyawVoice_ClearPlayback(id);
#endif
        }

        internal static void PlaySamples(int id, float[] samples, float gain) {
#if UNITY_WEBGL && !UNITY_EDITOR
            LockyawVoice_PlaySamples(id, samples, samples.Length, gain);
#endif
        }

        internal static int ReadCapture(float[] destination, int maximumSamples) {
            if (destination == null) { throw new ArgumentNullException(nameof(destination)); }
            if (maximumSamples < 0 || maximumSamples > destination.Length) { throw new ArgumentOutOfRangeException(nameof(maximumSamples)); }
#if UNITY_WEBGL && !UNITY_EDITOR
            return LockyawVoice_ReadCapture(destination, maximumSamples);
#else
            return 0;
#endif
        }

        internal static int GetQueuedCaptureSamples() {
#if UNITY_WEBGL && !UNITY_EDITOR
            return LockyawVoice_QueuedCaptureSamples();
#else
            return 0;
#endif
        }

        internal static long GetDroppedCaptureSamples() {
#if UNITY_WEBGL && !UNITY_EDITOR
            return (long)LockyawVoice_DroppedCaptureSamples();
#else
            return 0L;
#endif
        }

        internal static long GetCaptureDiscontinuities() {
#if UNITY_WEBGL && !UNITY_EDITOR
            return (long)LockyawVoice_CaptureDiscontinuities();
#else
            return 0L;
#endif
        }

        internal static int GetCaptureGeneration() {
#if UNITY_WEBGL && !UNITY_EDITOR
            return LockyawVoice_CaptureGeneration();
#else
            return 0;
#endif
        }

        internal static float GetPlaybackSeconds(int id) {
#if UNITY_WEBGL && !UNITY_EDITOR
            return LockyawVoice_PlaybackSeconds(id);
#else
            return -1f;
#endif
        }

        private static bool GetSupport() {
#if UNITY_WEBGL && !UNITY_EDITOR
            return LockyawVoice_IsSupported() != 0;
#else
            return false;
#endif
        }

        private static bool GetRequested() {
#if UNITY_WEBGL && !UNITY_EDITOR
            return LockyawVoice_IsMicrophoneRequested() != 0;
#else
            return false;
#endif
        }

        private static VoiceCaptureState GetCaptureState() {
#if UNITY_WEBGL && !UNITY_EDITOR
            return (VoiceCaptureState)LockyawVoice_CaptureState();
#else
            return VoiceCaptureState.Disabled;
#endif
        }

        private static string GetError() {
#if UNITY_WEBGL && !UNITY_EDITOR
            byte[] message = new byte[1024];
            LockyawVoice_GetError(message, message.Length);
            return MicrophoneDevices.ReadUtf8(message);
#else
            return "";
#endif
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] private static extern int LockyawVoice_IsSupported();
        [DllImport("__Internal")] private static extern int LockyawVoice_IsMicrophoneRequested();
        [DllImport("__Internal")] private static extern int LockyawVoice_CaptureState();
        [DllImport("__Internal")] private static extern void LockyawVoice_GetError([Out] byte[] destination, int capacity);
        [DllImport("__Internal")] private static extern void LockyawVoice_RequestMicrophone();
        [DllImport("__Internal")] private static extern void LockyawVoice_StopMicrophone();
        [DllImport("__Internal")] private static extern void LockyawVoice_ResumePlayback();
        [DllImport("__Internal")] private static extern int LockyawVoice_ReadCapture([Out] float[] destination, int capacity);
        [DllImport("__Internal")] private static extern int LockyawVoice_QueuedCaptureSamples();
        [DllImport("__Internal")] private static extern double LockyawVoice_DroppedCaptureSamples();
        [DllImport("__Internal")] private static extern double LockyawVoice_CaptureDiscontinuities();
        [DllImport("__Internal")] private static extern int LockyawVoice_CaptureGeneration();
        [DllImport("__Internal")] private static extern int LockyawVoice_CreatePlayback();
        [DllImport("__Internal")] private static extern void LockyawVoice_DestroyPlayback(int id);
        [DllImport("__Internal")] private static extern void LockyawVoice_ClearPlayback(int id);
        [DllImport("__Internal")] private static extern void LockyawVoice_PlaySamples(int id, float[] samples, int count, float gain);
        [DllImport("__Internal")] private static extern float LockyawVoice_PlaybackSeconds(int id);
#endif

    }

}
