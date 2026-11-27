#if UNITY_6000_5_OR_NEWER
using NoAutoStaticsCleanup = Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanupAttribute;
#endif

using System;
using System.Collections.Generic;
using System.Text;
using Unity.Profiling;

namespace Lockyaw.VoiceChat {

    #if UNITY_6000_5_OR_NEWER
    [NoAutoStaticsCleanup]
    #endif
    public static class MicrophoneDevices {

        public static VoiceCaptureState State => catalog.Current.State;
        public static bool IsRefreshPending => catalog.IsRefreshing;
        internal static bool HasRefreshed => catalog.Current.HasRefreshed;

        private static readonly MicrophoneDeviceCatalog catalog = new(Enumerate);
        private static readonly ProfilerMarker refreshMarker = new("Lockyaw.VoiceDevices.Refresh");
        private static readonly ProfilerMarker enumerateMarker = new("Lockyaw.VoiceDevices.Enumerate");
        private static readonly ProfilerMarker loadLibraryMarker = new("Lockyaw.VoiceDevices.LoadLibrary");
        private static readonly ProfilerMarker createContextMarker = new("Lockyaw.VoiceDevices.CreateContext");
        private static readonly ProfilerMarker getDevicesMarker = new("Lockyaw.VoiceDevices.GetDevices");
        private static readonly ProfilerMarker destroyContextMarker = new("Lockyaw.VoiceDevices.DestroyContext");

        public static bool Refresh() {
            using ProfilerMarker.AutoScope refreshScope = refreshMarker.Auto();
            return catalog.Refresh(NativeCapturePlatform.LibraryPath);
        }

        public static bool RequestRefresh() {
#if UNITY_WEBGL && !UNITY_EDITOR
            return Refresh();
#else
            return catalog.RequestRefresh(NativeCapturePlatform.LibraryPath);
#endif
        }

        internal static void ResetCache() {
            catalog.Reset();
        }

        public static IReadOnlyList<VoiceDeviceDescriptor> GetAvailableDevices() {
            if (!catalog.Current.HasRefreshed) { Refresh(); }
            return catalog.Current.Devices;
        }

        public static IReadOnlyList<VoiceDeviceDescriptor> GetCachedDevices(out VoiceCaptureState state) {
            MicrophoneDeviceCatalog.Snapshot snapshot = catalog.Current;
            state = snapshot.State;
            return snapshot.Devices;
        }

        internal static string ReadUtf8(byte[] bytes) {
            int length = Array.IndexOf(bytes, (byte)0);
            return Encoding.UTF8.GetString(bytes, 0, length < 0 ? bytes.Length : length);
        }

        private static IReadOnlyList<VoiceDeviceDescriptor> Enumerate(string libraryPath, out VoiceCaptureState state) {
            using ProfilerMarker.AutoScope enumerateScope = enumerateMarker.Auto();
#if UNITY_WEBGL && !UNITY_EDITOR
            bool supported = BrowserVoiceAudio.IsSupported;
            state = supported ? BrowserVoiceAudio.CaptureState : VoiceCaptureState.BackendUnavailable;
            return supported ? new[] { new VoiceDeviceDescriptor(VoiceDeviceId.Default, "Browser microphone", true) } : Array.Empty<VoiceDeviceDescriptor>();
#else
            state = VoiceCaptureState.BackendUnavailable;
            NativeCaptureLibrary library;
            bool loaded;
            using (loadLibraryMarker.Auto()) { loaded = NativeCaptureLibrary.TryLoad(libraryPath, out library); }
            if (!loaded) { return Array.Empty<VoiceDeviceDescriptor>(); }
            using (library) {
                IntPtr context;
                using (createContextMarker.Auto()) { state = (VoiceCaptureState)library.Create(out context); }
                if (context == IntPtr.Zero) { return Array.Empty<VoiceDeviceDescriptor>(); }
                try {
                    int count;
                    using (getDevicesMarker.Auto()) { state = (VoiceCaptureState)library.Refresh(context, out count); }
                    if (count == 0) { return Array.Empty<VoiceDeviceDescriptor>(); }
                    List<VoiceDeviceDescriptor> available = new(Math.Min(count, 256));
                    byte[] identity = new byte[512];
                    byte[] name = new byte[1024];
                    for (int i = 0; i < count && i < 256; i++) {
                        if (library.Device(context, i, identity, identity.Length, name, name.Length, out int isDefault) != 0) { continue; }
                        available.Add(new(VoiceDeviceId.FromValue(ReadUtf8(identity)), ReadUtf8(name), isDefault != 0));
                    }
                    state = available.Count == 0 ? VoiceCaptureState.NoDevice : VoiceCaptureState.Disabled;
                    return available.AsReadOnly();
                }
                finally {
                    using (destroyContextMarker.Auto()) { library.Destroy(context); }
                }
            }
#endif
        }

    }

}
