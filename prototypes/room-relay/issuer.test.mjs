// Integration-style test with an in-memory Supabase adapter. Build /tmp issuer with
// esbuild and replace its npm import with globalThis.fakeCreateClient before running.
import { test } from 'node:test';
import { strict as assert } from 'node:assert';
import { createHash, webcrypto } from 'node:crypto';
import { pathToFileURL } from 'node:url';
import { verifyTicket } from './worker.mjs';
globalThis.crypto ??= webcrypto;
const key = 'z'.repeat(64);
const hash = s => createHash('sha256').update(s).digest('hex');
const rows = {
  sessions:[{player_id:'a',token_hash:hash('owner'),expires_at:new Date(Date.now()+60000).toISOString()},
            {player_id:'b',token_hash:hash('friend'),expires_at:new Date(Date.now()+60000).toISOString()},
            {player_id:'c',token_hash:hash('stranger'),expires_at:new Date(Date.now()+60000).toISOString()}],
  players:[{id:'a',nick:'Owner'}], friendships:[{player_a:'a',player_b:'b'}],
  rooms:[{host_id:'a',address:'relay.ehot.invalid:25565',started_at:new Date().toISOString(),last_seen:new Date().toISOString(),closed_at:null}]
};
globalThis.fakeCreateClient = () => ({rpc:async()=>({data:true,error:null}),from(table) {
  const filters=[];
  const chain={select(){return chain;},eq(key,value){filters.push([key,value]);return chain;},async maybeSingle(){return {data:rows[table].find(row=>filters.every(([k,v])=>row[k]===v))??null,error:null};}};
  return chain;
}});
let handler;
globalThis.Deno={env:{get:name=>name==='EHOT_RELAY_SIGNING_SECRET'?key:'test'},serve:fn=>{handler=fn;}};
await import(pathToFileURL(process.env.EHOT_ISSUER_TEST_FILE || '/tmp/ehot-ticket-test.mjs').href);
const request = (token, body) => handler(new Request('https://example.invalid/',{method:'POST',headers:{authorization:'Bearer '+token,'content-type':'application/json'},body:JSON.stringify(body)}));

test('owner and friend receive different role tickets for same room', async () => {
  const host=await request('owner',{role:'host'}); const guest=await request('friend',{role:'guest',hostNick:'Owner'});
  assert.equal(host.status,200);assert.equal(guest.status,200);
  const h=await verifyTicket((await host.json()).ticket,key,'host'); const g=await verifyTicket((await guest.json()).ticket,key,'guest');
  assert.ok(h);assert.ok(g);assert.equal(h.room,g.room);assert.notEqual(h.role,g.role);
});
test('stranger, wrong session and wildcard host are denied', async () => {
  assert.equal((await request('stranger',{role:'guest',hostNick:'Owner'})).status,403);
  assert.equal((await request('wrong',{role:'host'})).status,401);
  assert.equal((await request('friend',{role:'guest',hostNick:'%'})).status,403);
});
test('friend cannot obtain access once room is closed', async () => {
  rows.rooms[0].closed_at=new Date().toISOString();
  try { assert.equal((await request('friend',{role:'guest',hostNick:'Owner'})).status,404); }
  finally { rows.rooms[0].closed_at=null; }
});
