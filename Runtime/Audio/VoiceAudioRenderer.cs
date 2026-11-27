using System;
using System.Threading;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Lockyaw.VoiceChat {

    [AddComponentMenu("")]
    [DisallowMultipleComponent]
    internal sealed class VoiceAudioRenderer : MonoBehaviour {

        private VoicePlaybackOutput output;
        private AudioSource audioSource;
#if UNITY_WEBGL && !UNITY_EDITOR
        private readonly float[] browserSamples = new float[960];
        private int browserPlaybackId;
        private int browserGeneration;
#else
        private AudioClip silenceClip;
        private int outputSampleRate;
#endif

        private void Awake() {
#if !UNITY_WEBGL || UNITY_EDITOR
            outputSampleRate = AudioSettings.outputSampleRate;
            AudioSettings.OnAudioConfigurationChanged += HandleAudioConfigurationChanged;
#endif
        }

        private void OnDestroy() {
#if !UNITY_WEBGL || UNITY_EDITOR
            AudioSettings.OnAudioConfigurationChanged -= HandleAudioConfigurationChanged;
#endif
            Detach();
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        private void Update() {
            VoicePlaybackOutput current = output;
            if (browserPlaybackId == 0 || current == null || audioSource == null) { return; }
            if (browserGeneration != current.Generation || !current.IsReady || !audioSource.enabled) {
                BrowserVoiceAudio.ClearPlayback(browserPlaybackId);
                browserGeneration = current.Generation;
                if (!current.IsReady || !audioSource.enabled) { return; }
            }
            float queuedSeconds = BrowserVoiceAudio.GetPlaybackSeconds(browserPlaybackId);
            if (queuedSeconds < 0f) { return; }
            float gain = audioSource.mute || AudioListener.pause && !audioSource.ignoreListenerPause ? 0f : audioSource.volume;
            if (!audioSource.ignoreListenerVolume) { gain *= AudioListener.volume; }
            float targetSeconds = Mathf.Clamp(Time.unscaledDeltaTime + .02f, .06f, .12f);
            for (int i = 0; i < 6 && queuedSeconds < targetSeconds; i++) {
                current.Render(browserSamples, 1, BrowserVoiceAudio.SAMPLE_RATE);
                BrowserVoiceAudio.PlaySamples(browserPlaybackId, browserSamples, gain);
                queuedSeconds = BrowserVoiceAudio.GetPlaybackSeconds(browserPlaybackId);
                if (queuedSeconds < 0f) { break; }
            }
        }
#else
        private void OnAudioFilterRead(float[] samples, int channels) {
            VoicePlaybackOutput current = Volatile.Read(ref output);
            if (current == null) {
                Array.Clear(samples, 0, samples.Length);
                return;
            }
            current.Render(samples, channels, Volatile.Read(ref outputSampleRate));
        }
#endif

        internal static VoiceAudioRenderer Ensure(AudioSource source) {
            if (source == null) { return null; }
            if (source.TryGetComponent(out VoiceAudioRenderer renderer)) { return renderer; }
#if UNITY_EDITOR
            renderer = Application.isPlaying ? source.gameObject.AddComponent<VoiceAudioRenderer>() : Undo.AddComponent<VoiceAudioRenderer>(source.gameObject);
#else
            renderer = source.gameObject.AddComponent<VoiceAudioRenderer>();
#endif
            renderer.hideFlags = HideFlags.HideInInspector;
            return renderer;
        }

        internal void Attach(AudioSource source, VoicePlaybackOutput playbackOutput) {
            Detach();
            if (source == null || playbackOutput == null) { return; }
            audioSource = source;
#if UNITY_WEBGL && !UNITY_EDITOR
            browserPlaybackId = BrowserVoiceAudio.CreatePlayback();
            browserGeneration = playbackOutput.Generation;
            output = playbackOutput;
#else
            outputSampleRate = Math.Max(8000, AudioSettings.outputSampleRate);
            silenceClip = AudioClip.Create("Voice Output", outputSampleRate, 1, outputSampleRate, false);
            audioSource.clip = silenceClip;
            audioSource.loop = true;
            audioSource.playOnAwake = false;
            audioSource.pitch = 1f;
            Volatile.Write(ref output, playbackOutput);
            audioSource.Play();
#endif
        }

        internal void Detach() {
            Volatile.Write(ref output, null);
#if UNITY_WEBGL && !UNITY_EDITOR
            BrowserVoiceAudio.DestroyPlayback(browserPlaybackId);
            browserPlaybackId = 0;
            audioSource = null;
#else
            if (audioSource != null && audioSource.clip == silenceClip) {
                audioSource.Stop();
                audioSource.clip = null;
            }
            audioSource = null;
            if (silenceClip == null) { return; }
            if (Application.isPlaying) { Destroy(silenceClip); }
            else { DestroyImmediate(silenceClip); }
            silenceClip = null;
#endif
        }

#if !UNITY_WEBGL || UNITY_EDITOR
        private void HandleAudioConfigurationChanged(bool deviceWasChanged) {
            Volatile.Write(ref outputSampleRate, AudioSettings.outputSampleRate);
        }
#endif

    }

}
