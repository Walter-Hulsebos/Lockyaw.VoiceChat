using System;
using System.Collections.Generic;
using System.Threading;

namespace Lockyaw.VoiceChat {

    internal sealed class MicrophoneDeviceCatalog {

        internal delegate IReadOnlyList<VoiceDeviceDescriptor> EnumerateDevices(string libraryPath, out VoiceCaptureState state);

        internal sealed class Snapshot {

            internal readonly IReadOnlyList<VoiceDeviceDescriptor> Devices;
            internal readonly VoiceCaptureState State;
            internal readonly bool HasRefreshed;

            internal Snapshot(IReadOnlyList<VoiceDeviceDescriptor> devices, VoiceCaptureState state, bool hasRefreshed) {
                Devices = devices;
                State = state;
                HasRefreshed = hasRefreshed;
            }

        }

        private sealed class RefreshRequest {

            internal readonly string LibraryPath;
            internal readonly long Generation;

            internal RefreshRequest(string libraryPath, long generation) {
                LibraryPath = libraryPath;
                Generation = generation;
            }

        }

        internal Snapshot Current => Volatile.Read(ref current);
        internal bool IsRefreshing {
            get {
                lock (stateLock) { return activeRequest != null; }
            }
        }

        private readonly Snapshot empty = new(Array.Empty<VoiceDeviceDescriptor>(), VoiceCaptureState.Disabled, false);
        private readonly object stateLock = new();
        private readonly object enumerationLock = new();
        private readonly EnumerateDevices enumerate;
        private Snapshot current;
        private RefreshRequest activeRequest;
        private RefreshRequest pendingRequest;
        private long generation;

        internal MicrophoneDeviceCatalog(EnumerateDevices enumerate) {
            this.enumerate = enumerate;
            current = empty;
        }

        internal bool Refresh(string libraryPath) {
            long refreshGeneration;
            lock (stateLock) {
                refreshGeneration = ++generation;
                pendingRequest = null;
            }
            lock (enumerationLock) {
                IReadOnlyList<VoiceDeviceDescriptor> devices = enumerate(libraryPath, out VoiceCaptureState state);
                lock (stateLock) { return Publish(devices, state, refreshGeneration); }
            }
        }

        internal bool RequestRefresh(string libraryPath) {
            lock (stateLock) {
                if (activeRequest != null) {
                    if (activeRequest.Generation == generation || pendingRequest != null) { return false; }
                    pendingRequest = new(libraryPath, generation);
                    return true;
                }
                activeRequest = new(libraryPath, generation);
                try {
                    if (ThreadPool.QueueUserWorkItem(ProcessRefresh, activeRequest)) { return true; }
                }
                catch {
                    activeRequest = null;
                    throw;
                }
                activeRequest = null;
                return false;
            }
        }

        internal void Reset() {
            lock (stateLock) {
                generation++;
                pendingRequest = null;
                Volatile.Write(ref current, empty);
            }
        }

        private void ProcessRefresh(object state) {
            RefreshRequest request = (RefreshRequest)state;
            while (request != null) {
                try {
                    lock (enumerationLock) {
                        bool isCurrent;
                        lock (stateLock) { isCurrent = request.Generation == generation; }
                        if (isCurrent) {
                            IReadOnlyList<VoiceDeviceDescriptor> devices;
                            VoiceCaptureState refreshedState;
                            try { devices = enumerate(request.LibraryPath, out refreshedState); }
                            catch (Exception) {
                                devices = Array.Empty<VoiceDeviceDescriptor>();
                                refreshedState = VoiceCaptureState.BackendUnavailable;
                            }
                            lock (stateLock) { Publish(devices, refreshedState, request.Generation); }
                        }
                    }
                }
                finally {
                    lock (stateLock) {
                        activeRequest = pendingRequest;
                        pendingRequest = null;
                        request = activeRequest;
                    }
                }
            }
        }

        private bool Publish(IReadOnlyList<VoiceDeviceDescriptor> devices, VoiceCaptureState state, long refreshGeneration) {
            if (refreshGeneration != generation) { return false; }
            Snapshot previous = current;
            bool changed = !previous.HasRefreshed || previous.State != state || !HaveSameDevices(previous.Devices, devices);
            if (changed) { Volatile.Write(ref current, new Snapshot(devices, state, true)); }
            return changed;
        }

        private static bool HaveSameDevices(IReadOnlyList<VoiceDeviceDescriptor> previous, IReadOnlyList<VoiceDeviceDescriptor> current) {
            if (previous.Count != current.Count) { return false; }
            for (int i = 0; i < previous.Count; i++) {
                VoiceDeviceDescriptor previousDevice = previous[i];
                VoiceDeviceDescriptor currentDevice = current[i];
                if (previousDevice.Id != currentDevice.Id || previousDevice.DisplayName != currentDevice.DisplayName || previousDevice.IsDefault != currentDevice.IsDefault) { return false; }
            }
            return true;
        }

    }

}
