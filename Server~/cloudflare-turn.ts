export interface TurnEnvironment {
  CLOUDFLARE_TURN_KEY_ID?: string;
  CLOUDFLARE_TURN_API_TOKEN?: string;
}

export interface IceServer { urls: string[]; username?: string; credential?: string }
export interface IceServerLease { iceServers: IceServer[]; expiresAt: number }

const CREDENTIAL_SECONDS = 3600;
const REFRESH_SECONDS = 300;
const MAXIMUM_CACHED_PLAYERS = 512;
const leases = new Map<string, IceServerLease>();
const requests = new Map<string, Promise<IceServerLease>>();

export class TurnUnavailable extends Error {
  constructor(public status: number, message: string) { super(message); }
}

export async function getTurnCredentials(environment: TurnEnvironment, playerId: string,
  fetchRemote: typeof fetch = fetch, now: number = Math.floor(Date.now() / 1000)): Promise<IceServerLease> {
  const keyId = environment.CLOUDFLARE_TURN_KEY_ID;
  const apiToken = environment.CLOUDFLARE_TURN_API_TOKEN;
  if (!keyId || !apiToken) throw new TurnUnavailable(503, "Voice relay is not configured. Direct voice remains available.");
  if (!/^[a-zA-Z0-9_-]{1,128}$/.test(keyId) || !playerId) throw new TurnUnavailable(503, "Voice relay configuration is invalid.");
  const cacheKey = `${keyId}:${playerId}`;
  const cached = leases.get(cacheKey);
  if (cached && cached.expiresAt > now + REFRESH_SECONDS) return cached;
  const pending = requests.get(cacheKey);
  if (pending) return pending;
  if (requests.size >= 32) throw new TurnUnavailable(429, "Voice relay is busy. Please retry shortly.");
  const request = generateCredentials(keyId, apiToken, fetchRemote, now);
  requests.set(cacheKey, request);
  try {
    const lease = await request;
    for (const [key, entry] of leases) if (entry.expiresAt <= now + REFRESH_SECONDS) leases.delete(key);
    if (leases.size >= MAXIMUM_CACHED_PLAYERS) leases.delete(leases.keys().next().value as string);
    leases.set(cacheKey, lease);
    return lease;
  } finally { requests.delete(cacheKey); }
}

async function generateCredentials(keyId: string, apiToken: string, fetchRemote: typeof fetch, now: number): Promise<IceServerLease> {
  let response: Response;
  try {
    response = await fetchRemote(`https://rtc.live.cloudflare.com/v1/turn/keys/${encodeURIComponent(keyId)}/credentials/generate-ice-servers`, {
      method: "POST", headers: { Authorization: `Bearer ${apiToken}`, "Content-Type": "application/json" },
      body: JSON.stringify({ ttl: CREDENTIAL_SECONDS }), signal: AbortSignal.timeout(10_000), redirect: "manual",
    });
  } catch { throw new TurnUnavailable(503, "Voice relay is temporarily unavailable."); }
  if (!response.ok) throw new TurnUnavailable(response.status === 429 ? 429 : 503, "Voice relay is temporarily unavailable.");
  const content = await response.text();
  if (content.length > 65536) throw new TurnUnavailable(502, "Voice relay returned invalid credentials.");
  let result: { iceServers?: IceServer[] };
  try { result = JSON.parse(content); }
  catch { throw new TurnUnavailable(502, "Voice relay returned invalid credentials."); }
  if (!result || !Array.isArray(result.iceServers) || result.iceServers.length > 8) throw new TurnUnavailable(502, "Voice relay returned invalid credentials.");
  const iceServers: IceServer[] = [{ urls: ["stun:stun.cloudflare.com:3478"] }];
  for (const server of result.iceServers) {
    if (!server || !Array.isArray(server.urls) || server.urls.length > 16) continue;
    const urls = server.urls.filter((address) => typeof address === "string" &&
      /^(turn:turn\.cloudflare\.com:(3478|443)\?transport=udp|turn:turn\.cloudflare\.com:(3478|80)\?transport=tcp|turns:turn\.cloudflare\.com:(5349|443)\?transport=tcp)$/.test(address));
    if (urls.length === 0 || typeof server.username !== "string" || !server.username || server.username.length > 2048 ||
      typeof server.credential !== "string" || !server.credential || server.credential.length > 2048) continue;
    iceServers.push({ urls, username: server.username, credential: server.credential });
  }
  if (iceServers.length === 1) throw new TurnUnavailable(502, "Voice relay returned invalid credentials.");
  return { iceServers, expiresAt: now + CREDENTIAL_SECONDS };
}
