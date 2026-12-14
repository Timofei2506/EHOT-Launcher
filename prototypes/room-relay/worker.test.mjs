import { test } from 'node:test';
import { strict as assert } from 'node:assert';
import { webcrypto } from 'node:crypto';
import worker, { RoomRelay, verifyTicket } from './worker.mjs';
globalThis.crypto ??= webcrypto;
const secret = 's'.repeat(64);
const now = Math.floor(Date.now() / 1000);
async function ticket(claims, keyText = secret) {
  const payload = Buffer.from(JSON.stringify(claims)).toString('base64url');
  const key = await crypto.subtle.importKey('raw', new TextEncoder().encode(keyText), { name: 'HMAC', hash: 'SHA-256' }, false, ['sign']);
  const sig = await crypto.subtle.sign('HMAC', key, new TextEncoder().encode(payload));
  return payload + '.' + Buffer.from(sig).toString('base64url');
}
const claims = (role = 'host') => ({v:1, room:'a'.repeat(64), role, iat:now, exp:now+60});
test('rejects non-WebSocket requests', async () => assert.equal((await worker.fetch(new Request('https://relay.invalid/'), {})).status, 426));
test('rejects missing and malformed credentials', async () => {
  for (const auth of ['', 'Bearer bad']) {
    const r = await worker.fetch(new Request('https://relay.invalid/?role=host', { headers: { Upgrade:'websocket', Authorization:auth } }), {});
    assert.equal(r.status, 403);
  }
});
test('tickets verify signature, role, lifetime and expiry', async () => {
  const valid = await ticket(claims());
  assert.ok(await verifyTicket(valid, secret, 'host', now));
  assert.equal(await verifyTicket(valid, secret, 'guest', now), null);
  assert.equal(await verifyTicket(valid, 'x'.repeat(64), 'host', now), null);
  assert.equal(await verifyTicket(valid, secret, 'host', now+60), null);
  assert.equal(await verifyTicket(await ticket({...claims(), exp:now+601}), secret, 'host', now), null);
  assert.equal(await verifyTicket(await ticket({...claims(), room:'bad'}), secret, 'host', now), null);
});
test('both signed roles route to the same room', async () => {
  const names=[];
  const env={RELAY_SIGNING_SECRET:secret,ROOMS:{idFromName:n=>(names.push(n),n),get:()=>({fetch:()=>new Response('ok')})}};
  for (const role of ['host','guest']) {
    const auth=await ticket(claims(role));
    const r=await worker.fetch(new Request('https://relay.invalid/?role='+role,{headers:{Upgrade:'websocket',Authorization:'Bearer '+auth}}),env);
    assert.equal(r.status,200);
  }
  assert.deepEqual(names,['a'.repeat(64),'a'.repeat(64)]);
});
test('same role cannot take an occupied slot', async () => { const relay=new RoomRelay(); relay.host={}; assert.equal((await relay.fetch(new Request('https://relay.invalid/?role=host'))).status,409); });
test('pairing forwards data and stale close cannot kill a new pair', async () => {
  const RealResponse=globalThis.Response; const servers=[];
  class FakeSocket { constructor(){this.handlers={};this.sent=[];this.closed=false;} accept(){} addEventListener(t,h){this.handlers[t]=h;} send(d){this.sent.push(d);} close(){this.closed=true;} emit(t,e={}){this.handlers[t]?.(e);} }
  globalThis.WebSocketPair=class {constructor(){const server=new FakeSocket();servers.push(server);return {0:new FakeSocket(),1:server};}};
  globalThis.Response=class extends RealResponse {constructor(body,options){super(body,options?.status===101?{status:200}:options);}};
  try {
    const room=new RoomRelay(), req=role=>new Request('https://relay.invalid/?role='+role);
    await room.fetch(req('host'));await room.fetch(req('guest'));
    const [oldHost,oldGuest]=servers; assert.deepEqual(oldHost.sent,['ready']);assert.deepEqual(oldGuest.sent,['ready']);
    const frame=new Uint8Array([0,255,3]).buffer;oldHost.emit('message',{data:frame});assert.equal(oldGuest.sent[1],frame);
    oldHost.emit('close');assert.equal(oldGuest.closed,true);
    await room.fetch(req('host'));await room.fetch(req('guest'));oldGuest.emit('close');
    assert.equal(servers[2].closed,false);assert.equal(servers[3].closed,false);
    servers[3].emit('message',{data:'not binary'});assert.equal(servers[2].closed,true);assert.equal(servers[3].closed,true);
  } finally {globalThis.Response=RealResponse;delete globalThis.WebSocketPair;}
});
