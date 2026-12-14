// Issues role-specific relay tickets only for the room owner or a current EHOT friend.
// Requires EHOT_RELAY_SIGNING_SECRET and the rate-limit SQL migration.
import { createClient } from 'npm:@supabase/supabase-js@2';
const db = createClient(Deno.env.get('SUPABASE_URL')!, Deno.env.get('SUPABASE_SERVICE_ROLE_KEY')!, {auth:{persistSession:false,autoRefreshToken:false}});
const marker = 'relay.ehot.invalid:25565';
const enc = new TextEncoder();
const b64url = (b: Uint8Array) => btoa(String.fromCharCode(...b)).replaceAll('+','-').replaceAll('/','_').replace(/=+$/,'');
const hex = (b: ArrayBuffer) => [...new Uint8Array(b)].map(x=>x.toString(16).padStart(2,'0')).join('');
const reply = (status: number, data: unknown) => new Response(JSON.stringify(data), {status,headers:{'content-type':'application/json','cache-control':'no-store'}});
Deno.serve(async req => {
  if (req.method !== 'POST') return reply(405,{ok:false});
  const secret = Deno.env.get('EHOT_RELAY_SIGNING_SECRET');
  if (!secret || secret.length < 43) return reply(503,{ok:false,error:'Реле не настроено'});
  const match = /^Bearer (\S{1,1024})$/.exec(req.headers.get('authorization') ?? '');
  if (!match) return reply(401,{ok:false,error:'Необходим вход'});
  const tokenHash = hex(await crypto.subtle.digest('SHA-256',enc.encode(match[1])));
  const {data:session,error:sessionError} = await db.from('sessions').select('player_id,expires_at').eq('token_hash',tokenHash).maybeSingle();
  if (sessionError) return reply(503,{ok:false,error:'Ошибка проверки сессии'});
  if (!session || new Date(session.expires_at).getTime() <= Date.now()) return reply(401,{ok:false,error:'Сессия истекла'});
  const body = await req.json().catch(()=>null);
  if (!body || (body.role !== 'host' && body.role !== 'guest')) return reply(400,{ok:false,error:'Неверная роль'});
  let hostId = session.player_id;
  if (body.role === 'guest') {
    if (typeof body.hostNick !== 'string' || body.hostNick.length < 1 || body.hostNick.length > 64) return reply(400,{ok:false});
    // Exact value from the room DTO, not an ilike pattern that accepts wildcards.
    const {data:host,error:hostError} = await db.from('players').select('id').eq('nick',body.hostNick).maybeSingle();
    if (hostError) return reply(503,{ok:false});
    if (!host || host.id === session.player_id) return reply(403,{ok:false});
    hostId = host.id;
    const [a,b] = [hostId,session.player_id].sort();
    const {data:friend,error:friendError} = await db.from('friendships').select('player_a').eq('player_a',a).eq('player_b',b).maybeSingle();
    if (friendError) return reply(503,{ok:false});
    if (!friend) return reply(403,{ok:false,error:'Комната доступна только друзьям'});
  }
  const {data:room,error:roomError} = await db.from('rooms').select('host_id,address,started_at,last_seen,closed_at').eq('host_id',hostId).maybeSingle();
  if (roomError) return reply(503,{ok:false});
  if (!room || room.closed_at || room.address !== marker || !room.started_at || Date.now()-new Date(room.last_seen).getTime()>180000) return reply(404,{ok:false,error:'Комната закрыта'});
  const {data:allowed,error:limitError} = await db.rpc('ehot_relay_take_ticket', {p_player:session.player_id});
  if (limitError) return reply(503,{ok:false,error:'Сервис реле временно недоступен'});
  if (allowed !== true) return reply(429,{ok:false,error:'Слишком много попыток. Подождите минуту.'});
  const roomId = hex(await crypto.subtle.digest('SHA-256',enc.encode(`ehot-relay-v1:${hostId}:${room.started_at}`)));
  const now = Math.floor(Date.now()/1000);
  const claims = {v:1,room:roomId,role:body.role,iat:now,exp:now+300};
  const payload = b64url(enc.encode(JSON.stringify(claims)));
  const key = await crypto.subtle.importKey('raw',enc.encode(secret),{name:'HMAC',hash:'SHA-256'},false,['sign']);
  const signature = b64url(new Uint8Array(await crypto.subtle.sign('HMAC',key,enc.encode(payload))));
  return reply(200,{ok:true,ticket:payload+'.'+signature,expiresAt:claims.exp});
});
