// One active host and one active guest per room. TLS terminates at Cloudflare.
const MAX_FRAME = 16385;
const MAX_SESSION_BYTES = 512 * 1024 * 1024;
const MAX_CONNECTION_MS = 2 * 60 * 60 * 1000;

// Ticket issuer is a separate, authenticated and rate-limited EHOT service.
const decode = (s) => Uint8Array.from(atob(s.replace(/-/g, '+').replace(/_/g, '/')), c => c.charCodeAt(0));
export async function verifyTicket(ticket, keyText, role, now = Math.floor(Date.now() / 1000)) {
  try {
    if (typeof keyText !== 'string' || keyText.length < 43 || typeof ticket !== 'string' || ticket.length > 2048) return null;
    const parts = ticket.split('.');
    if (parts.length !== 2 || !/^[A-Za-z0-9_-]+$/.test(parts[0]) || !/^[A-Za-z0-9_-]{43}$/.test(parts[1])) return null;
    const key = await crypto.subtle.importKey('raw', new TextEncoder().encode(keyText), { name: 'HMAC', hash: 'SHA-256' }, false, ['verify']);
    if (!await crypto.subtle.verify('HMAC', key, decode(parts[1]), new TextEncoder().encode(parts[0]))) return null;
    const claims = JSON.parse(new TextDecoder().decode(decode(parts[0])));
    if (claims.v !== 1 || !/^[a-f0-9]{64}$/.test(claims.room) || claims.role !== role ||
        !Number.isSafeInteger(claims.iat) || !Number.isSafeInteger(claims.exp) ||
        claims.iat > now + 10 || claims.exp <= now || claims.exp - claims.iat > 600 || claims.exp <= claims.iat) return null;
    return claims;
  } catch { return null; }
}

export default {
  async fetch(request, env) {
    if (request.method !== 'GET' || request.headers.get('Upgrade')?.toLowerCase() !== 'websocket')
      return new Response('WebSocket required', { status: 426 });
    const match = /^Bearer ([A-Za-z0-9_.-]{1,2048})$/.exec(request.headers.get('Authorization') || '');
    const role = new URL(request.url).searchParams.get('role');
    if (!match || (role !== 'host' && role !== 'guest')) return new Response('Forbidden', { status: 403 });
    const claims = await verifyTicket(match[1], env.RELAY_SIGNING_SECRET, role);
    if (!claims) return new Response('Forbidden', { status: 403 });
    return env.ROOMS.get(env.ROOMS.idFromName(claims.room)).fetch(request);
  }
};

export class RoomRelay {
  constructor() { this.host = null; this.guest = null; this.pending = { host: false, guest: false }; this.timers = {host:null, guest:null}; this.bytes = 0; }
  async fetch(request) {
    const role = new URL(request.url).searchParams.get('role');
    if ((role !== 'host' && role !== 'guest') || this[role]) return new Response('Role unavailable', { status: 409 });
    const pair = new WebSocketPair();
    const [client, server] = Object.values(pair);
    server.accept();
    this[role] = server;
    const other = role === 'host' ? 'guest' : 'host';
    const closeBoth = () => {
      // A delayed close event from an old socket must never close a new pair.
      if (this[role] !== server) return;
      this[role] = null;
      this.pending.host = false; this.pending.guest = false;
      clearTimeout(this.timers.host); clearTimeout(this.timers.guest);
      this.timers.host = null; this.timers.guest = null; this.bytes = 0;
      try { server.close(1000, 'Disconnected'); } catch {}
      const peer = this[other];
      if (peer) { this[other] = null; try { peer.close(1000, 'Peer disconnected'); } catch {} }
    };
    this.timers[role] = setTimeout(closeBoth, MAX_CONNECTION_MS);
    if (typeof this.timers[role]?.unref === 'function') this.timers[role].unref();
    server.addEventListener('message', e => {
      const peer = this[other];
      if (!(e.data instanceof ArrayBuffer) || e.data.byteLength > MAX_FRAME || !peer) {
        closeBoth(); return;
      }
      const bytes = new Uint8Array(e.data);
      if (bytes.length > 1 && bytes[0] === 0 && !this.pending[role]) {
        this.bytes += bytes.length - 1;
        if (this.bytes > MAX_SESSION_BYTES) { closeBoth(); return; }
        this.pending[role] = true;
      } else if (bytes.length === 1 && bytes[0] === 1 && this.pending[other]) {
        this.pending[other] = false;
      } else { closeBoth(); return; }
      try { peer.send(e.data); } catch { closeBoth(); }
    });
    server.addEventListener('close', closeBoth);
    server.addEventListener('error', closeBoth);
    if (this[other]) {
      try { this[other].send('ready'); server.send('ready'); }
      catch { closeBoth(); }
    }
    return new Response(null, { status: 101, webSocket: client });
  }
}
