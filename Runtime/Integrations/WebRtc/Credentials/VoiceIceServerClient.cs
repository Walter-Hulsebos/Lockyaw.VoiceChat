using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace Lockyaw.VoiceChat {

    public static class VoiceIceServerClient {

        public static async Task<VoiceIceServerLease> FetchAsync(string address, string accessToken, CancellationToken cancellationToken) {
            if (!Uri.TryCreate(address, UriKind.Absolute, out Uri endpoint) || endpoint.Scheme != Uri.UriSchemeHttps ||
                !string.IsNullOrEmpty(endpoint.UserInfo) || string.IsNullOrWhiteSpace(accessToken)) {
                throw new ArgumentException("Voice credentials require an HTTPS endpoint and an access token.");
            }
            cancellationToken.ThrowIfCancellationRequested();
            using UnityWebRequest request = UnityWebRequest.Get(endpoint);
            request.timeout = 15;
            request.redirectLimit = 0;
            request.SetRequestHeader("Authorization", "Bearer " + accessToken);
            request.SetRequestHeader("Accept", "application/json");
            UnityWebRequestAsyncOperation operation = request.SendWebRequest();
            while (!operation.isDone) {
                if (cancellationToken.IsCancellationRequested) { request.Abort(); cancellationToken.ThrowIfCancellationRequested(); }
                if (request.downloadedBytes > 65536) { request.Abort(); throw new InvalidOperationException("The voice credential response was too large."); }
                await Task.Yield();
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (request.result != UnityWebRequest.Result.Success) { throw new InvalidOperationException($"Voice relay credentials are unavailable ({request.responseCode}). Direct voice remains available."); }
            if (request.downloadedBytes > 65536) { throw new InvalidOperationException("The voice credential response was too large."); }
            VoiceIceServerLease lease;
            try { lease = JsonUtility.FromJson<VoiceIceServerLease>(request.downloadHandler.text); }
            catch (ArgumentException) { throw new InvalidOperationException("The voice service returned invalid credentials."); }
            if (lease == null || !lease.IsValid(DateTimeOffset.UtcNow.ToUnixTimeSeconds())) { throw new InvalidOperationException("The voice service returned expired or invalid credentials."); }
            return lease;
        }

    }
}
