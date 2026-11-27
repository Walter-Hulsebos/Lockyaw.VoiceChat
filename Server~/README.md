# Cloudflare TURN credential helper

`cloudflare-turn.ts` is server-only TypeScript for a Worker or another backend with the Fetch API. Unity ignores the `Server~` directory, so this code and backend secrets are never included in a player.

After authenticating the caller and authorizing their room membership, call `getTurnCredentials(environment, playerId)` and return its JSON result with `Cache-Control: no-store`. Apply your normal origin policy and service rate limits. Never trust a client-supplied player ID without authentication.

Set `CLOUDFLARE_TURN_KEY_ID` and `CLOUDFLARE_TURN_API_TOKEN` in the backend's secret store. The helper generates one-hour credentials, caches them until five minutes before expiry, deduplicates requests, limits concurrent minting, rejects provider redirects and malformed responses, and omits browser-blocked TURN port 53. Its cache and concurrency limit are per server isolate.

The response is `{ "iceServers": [...], "expiresAt": <Unix seconds> }`, accepted by `VoiceIceServerClient`. Refresh it five minutes before expiration and pass the new server list to `VoiceSession.SetIceServers`. Keep valid credentials during temporary outages and retry with bounded backoff.

Deploy this helper with the application's authenticated route. Room authentication and endpoint hosting are application responsibilities; installing the Unity package does not deploy a server. Existing PunchStream deployments already use the same helper. When changing this file, update and test the deployed backend's copy as part of that release.
