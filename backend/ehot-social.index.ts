// EHOT Launcher — ehot-social (Supabase Edge Function, Deno)
// Социальный слой экосистемы: друзья и личные сообщения.
//
// Роуты (JSON), авторизация — тот же session token, что выдаёт ehot-auth:
//   GET  /ehot-social/friends                       -> {friends:[PlayerDto+since]}
//   GET  /ehot-social/requests                      -> {incoming:[ReqDto], outgoing:[ReqDto]}
//   POST /ehot-social/requests        {nick}        -> {request} | {friend} (взаимность = авто-принятие)
//   POST /ehot-social/requests/respond {id, action} -> {friend?} | {ok:true}
//   POST /ehot-social/friends/remove  {nick}        -> {ok:true}
//   GET  /ehot-social/messages?with=nick&limit=50&before=<id> -> {messages:[MsgDto]}
//   POST /ehot-social/messages        {to, body}    -> {message}
//   POST /ehot-social/messages/read   {with}        -> {updated}
//   GET  /ehot-social/messages/unread               -> {items:[{nick, count}]}
//   GET  /ehot-social/rooms                         -> {rooms:[RoomDto]} (свои + друзей, активные)
//   POST /ehot-social/rooms        {address, name?, mcVersion?} -> {room}
//   POST /ehot-social/rooms/heartbeat               -> {ok:true} | 404 (нет активной комнаты)
//   POST /ehot-social/rooms/close                   -> {ok:true}
//   POST /ehot-social/presence      {state, game?, server?}   -> {ok:true} (state: 'launcher' | 'in_game' | null)
//   POST /ehot-social/friends/rate  {nick, stars}    -> {ok:true, reputation:{avg,count}}
//   GET  /ehot-social/achievements?nick=nick         -> {achievements:[{id, unlockedAt}]}
//   POST /ehot-social/achievements   {ids:[...]}      -> {ok:true, saved:N}
// друзья в ответе /friends: + presence/presenceGame/presenceServer/heartbeatAt,
//   reputation{avg,count}, activeDays (дней в игре за 90д), myRating, streakDays (🔥 совместных дней подряд)

import { createClient } from "npm:@supabase/supabase-js@2";

const SUPABASE_URL = Deno.env.get("SUPABASE_URL")!;
const SERVICE_KEY = Deno.env.get("SUPABASE_SERVICE_ROLE_KEY")!;
const BUCKET = "skins";

const admin = createClient(SUPABASE_URL, SERVICE_KEY, {
  auth: { persistSession: false, autoRefreshToken: false },
});

const jsonHeaders = {
  "content-type": "application/json; charset=utf-8",
  "access-control-allow-origin": "*",
  "access-control-allow-headers": "authorization, content-type",
  "access-control-allow-methods": "GET, POST, OPTIONS",
};
const ok = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: jsonHeaders });
const fail = (message: string, status = 400) =>
  ok({ ok: false, error: message }, status);

const sha256Hex = async (s: string) => {
  const d = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(s));
  return [...new Uint8Array(d)].map((b) => b.toString(16).padStart(2, "0")).join("");
};

const publicSkinUrl = (path: string | null, version: string) =>
  path ? `${SUPABASE_URL}/storage/v1/object/public/${BUCKET}/${path}?v=${encodeURIComponent(version)}` : null;

const profileDto = (p: any) => ({
  nick: p.nick,
  uuid: p.uuid,
  verifiedMojang: p.verified_mojang === true,
  mojangName: p.mojang_name ?? null,
  skinUrl: publicSkinUrl(p.skin_path, p.updated_at ?? p.created_at),
  skinSource: p.skin_source,
  createdAt: p.created_at,
});

const requestDto = (row: any, player: any) => ({
  id: row.id,
  status: row.status,
  createdAt: row.created_at,
  player: profileDto(player),
});

const messageDto = (row: any, mine: boolean) => ({
  id: row.id,
  fromNick: row.from_nick,
  toNick: row.to_nick,
  body: row.body,
  createdAt: row.created_at,
  mine,
});

const roomDto = (row: any, host: any, mine: boolean) => ({
  hostNick: host.nick,
  hostUuid: host.uuid,
  verifiedMojang: host.verified_mojang === true,
  skinUrl: publicSkinUrl(host.skin_path, host.updated_at ?? host.created_at),
  name: row.name,
  address: row.address,
  mcVersion: row.mc_version ?? null,
  startedAt: row.started_at,
  lastSeen: row.last_seen,
  mine,
});

// Адрес вида host[:port] (домен или IPv4), порт 1..65535, ":" без порта — ошибка.
const normalizeRoomAddress = (value: unknown): string | null => {
  if (typeof value !== "string") return null;
  const s = value.trim();
  if (s.length === 0 || s.length > 255) return null;
  const m = /^([A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?)(\.[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?)*(:[0-9]{1,5})?$/.exec(s);
  if (!m) return null;
  const port = s.includes(":") ? Number(s.split(":").pop()) : 25565;
  if (!Number.isInteger(port) || port < 1 || port > 65535) return null;
  return s;
};

const friendIdsOf = async (meId: string): Promise<string[]> => {
  const { data: rows } = await admin
    .from("friendships")
    .select("player_a, player_b")
    .or(`player_a.eq.${meId},player_b.eq.${meId}`);
  return (rows ?? []).map((r: any) => (r.player_a === meId ? r.player_b : r.player_a));
};

const ROOM_ACTIVE_MS = 3 * 60 * 1000;
const PRESENCE_FRESH_MS = 5 * 60 * 1000;
const ACTIVITY_WINDOW_DAYS = 90;

// Свежесть heartbeat: иначе presence считаем отсутствующим.
const isFresh = (heartbeatAt: string | null | undefined): boolean =>
  !!heartbeatAt && new Date(heartbeatAt).getTime() > Date.now() - PRESENCE_FRESH_MS;

const reputationFor = async (rateeIds: string[]) => {
  const map = new Map<string, { sum: number; count: number }>();
  if (rateeIds.length === 0) return map;
  const { data } = await admin.from("player_ratings").select("ratee_id, stars").in("ratee_id", rateeIds);
  for (const r of data ?? []) {
    const e = map.get(r.ratee_id) ?? { sum: 0, count: 0 };
    e.sum += r.stars; e.count += 1; map.set(r.ratee_id, e);
  }
  return map;
};

const activeDaysFor = async (playerIds: string[]) => {
  const map = new Map<string, number>();
  if (playerIds.length === 0) return map;
  const sinceDay = new Date(Date.now() - ACTIVITY_WINDOW_DAYS * 86400000).toISOString().slice(0, 10);
  const { data } = await admin.from("player_activity").select("player_id, day").in("player_id", playerIds).gte("day", sinceDay);
  for (const r of data ?? []) map.set(r.player_id, (map.get(r.player_id) ?? 0) + 1);
  return map;
};

const myRatingsFor = async (meId: string, rateeIds: string[]) => {
  const map = new Map<string, number>();
  if (rateeIds.length === 0) return map;
  const { data } = await admin.from("player_ratings").select("ratee_id, stars").eq("rater_id", meId).in("ratee_id", rateeIds);
  for (const r of data ?? []) map.set(r.ratee_id, r.stars);
  return map;
};

const ratingStats = (agg: { sum: number; count: number } | undefined) =>
  agg ? { avg: Math.round((agg.sum / agg.count) * 10) / 10, count: agg.count } : { avg: null, count: 0 };

// Огненная серия: сколько дней подряд МЫ С ДРУГОМ оба играли (in_game) — по player_activity.
// Если сегодня ещё не играли вдвоём, серия считается от вчера.
const streakFor = async (meId: string, otherIds: string[]) => {
  const map = new Map<string, number>();
  if (otherIds.length === 0) return map;
  const sinceDay = new Date(Date.now() - 120 * 86400000).toISOString().slice(0, 10);
  const { data } = await admin
    .from("player_activity").select("player_id, day")
    .in("player_id", [meId, ...otherIds]).gte("day", sinceDay);
  const byPlayer = new Map<string, Set<string>>();
  for (const r of data ?? []) {
    const s = byPlayer.get(r.player_id) ?? new Set<string>();
    s.add(r.day); byPlayer.set(r.player_id, s);
  }
  const mine = byPlayer.get(meId) ?? new Set<string>();
  const fmt = (d: Date) => d.toISOString().slice(0, 10);
  for (const id of otherIds) {
    const theirs = byPlayer.get(id) ?? new Set<string>();
    const bothOn = (d: Date) => mine.has(fmt(d)) && theirs.has(fmt(d));
    let streak = 0;
    const day = new Date();
    if (!bothOn(day)) day.setUTCDate(day.getUTCDate() - 1);
    while (bothOn(day)) { streak += 1; day.setUTCDate(day.getUTCDate() - 1); }
    map.set(id, streak);
  }
  return map;
};

async function playerFromToken(req: Request) {
  const auth = req.headers.get("authorization") ?? "";
  const token = auth.replace(/^Bearer\s+/i, "").trim();
  if (!token) return null;
  const token_hash = await sha256Hex(token);
  const { data: session } = await admin
    .from("sessions").select("player_id, expires_at").eq("token_hash", token_hash).maybeSingle();
  if (!session) return null;
  if (new Date(session.expires_at).getTime() < Date.now()) {
    await admin.from("sessions").delete().eq("token_hash", token_hash);
    return null;
  }
  const { data: player } = await admin.from("players").select("*").eq("id", session.player_id).maybeSingle();
  return player ?? null;
}

const pair = (a: string, b: string): [string, string] => (a < b ? [a, b] : [b, a]);

const findPlayerByNick = async (nick: string) => {
  const { data } = await admin.from("players").select("*").ilike("nick", nick).maybeSingle();
  return data ?? null;
};

const areFriends = async (a: string, b: string) => {
  const [x, y] = pair(a, b);
  const { data } = await admin.from("friendships").select("player_a").eq("player_a", x).eq("player_b", y).maybeSingle();
  return !!data;
};

Deno.serve(async (req) => {
  if (req.method === "OPTIONS") return new Response(null, { status: 204, headers: jsonHeaders });
  const url = new URL(req.url);
  const path = url.pathname.replace(/^\/ehot-social/, "").replace(/\/+$/, "") || "/";

  try {
    const me = await playerFromToken(req);
    if (!me) return fail("Не авторизован", 401);

    if (req.method === "GET" && path === "/friends") {
      const [a, b] = [me.id, me.id];
      const { data: rows } = await admin
        .from("friendships")
        .select("player_a, player_b, created_at")
        .or(`player_a.eq.${a},player_b.eq.${b}`);
      const ids = (rows ?? []).map((r: any) => (r.player_a === me.id ? r.player_b : r.player_a));
      if (ids.length === 0) return ok({ ok: true, friends: [] });
      const { data: players } = await admin.from("players").select("*").in("id", ids);
      const since = new Map((rows ?? []).map((r: any) => [r.player_a === me.id ? r.player_b : r.player_a, r.created_at]));
      const repMap = await reputationFor(ids);
      const daysMap = await activeDaysFor(ids);
      const mineMap = await myRatingsFor(me.id, ids);
      const streakMap = await streakFor(me.id, ids);
      const friends = (players ?? [])
        .map((p: any) => {
          const fresh = isFresh(p.heartbeat_at);
          return {
            ...profileDto(p),
            since: since.get(p.id),
            presence: fresh ? (p.presence ?? "launcher") : null,
            presenceGame: fresh ? (p.presence_game ?? null) : null,
            presenceServer: fresh ? (p.presence_server ?? null) : null,
            heartbeatAt: p.heartbeat_at ?? null,
            reputation: ratingStats(repMap.get(p.id)),
            activeDays: daysMap.get(p.id) ?? 0,
            myRating: mineMap.get(p.id) ?? null,
            streakDays: streakMap.get(p.id) ?? 0,
          };
        })
        .sort((x: any, y: any) => String(x.nick).localeCompare(String(y.nick)));
      return ok({ ok: true, friends });
    }

    if (req.method === "GET" && path === "/requests") {
      const { data: incomingRows } = await admin
        .from("friend_requests").select("*").eq("to_player", me.id).eq("status", "pending");
      const { data: outgoingRows } = await admin
        .from("friend_requests").select("*").eq("from_player", me.id).eq("status", "pending");
      const otherIds = [...new Set([...(incomingRows ?? []).map((r: any) => r.from_player), ...(outgoingRows ?? []).map((r: any) => r.to_player)])];
      const { data: others } = otherIds.length
        ? await admin.from("players").select("*").in("id", otherIds)
        : { data: [] as any[] };
      const byId = new Map((others ?? []).map((p: any) => [p.id, p]));
      return ok({
        ok: true,
        incoming: (incomingRows ?? []).map((r: any) => requestDto(r, byId.get(r.from_player))),
        outgoing: (outgoingRows ?? []).map((r: any) => requestDto(r, byId.get(r.to_player))),
      });
    }

    if (req.method === "POST" && path === "/requests") {
      const { nick } = await req.json().catch(() => ({}));
      if (typeof nick !== "string" || nick.trim().length === 0) return fail("Нужен ник (поле 'nick')");
      const target = await findPlayerByNick(nick.trim());
      if (!target) return fail("Игрок с таким ником не найден в EHOT", 404);
      if (target.id === me.id) return fail("Нельзя добавить в друзья самого себя", 409);
      if (await areFriends(me.id, target.id)) return fail("Вы уже друзья", 409);

      // Взаимная заявка = сразу дружба.
      const { data: mirror } = await admin
        .from("friend_requests").select("*")
        .eq("from_player", target.id).eq("to_player", me.id).eq("status", "pending").maybeSingle();
      if (mirror) {
        const [x, y] = pair(me.id, target.id);
        await admin.from("friend_requests").update({ status: "accepted" }).eq("id", mirror.id);
        await admin.from("friendships").upsert({ player_a: x, player_b: y });
        return ok({ ok: true, friend: profileDto(target) });
      }

      const { data: created, error } = await admin
        .from("friend_requests")
        .upsert({ from_player: me.id, to_player: target.id, status: "pending" }, { onConflict: "from_player,to_player" })
        .select().single();
      if (error) throw new Error(`request failed: ${error.message}`);
      return ok({ ok: true, request: requestDto(created, target) });
    }

    if (req.method === "POST" && path === "/requests/respond") {
      const { id, action } = await req.json().catch(() => ({}));
      if (typeof id !== "string" || (action !== "accept" && action !== "decline"))
        return fail("Нужны id и action ('accept' | 'decline')");
      const { data: row } = await admin
        .from("friend_requests").select("*").eq("id", id).eq("to_player", me.id).maybeSingle();
      if (!row) return fail("Заявка не найдена", 404);
      if (row.status !== "pending") {
        if (row.status === "accepted") return ok({ ok: true });
        return fail("Заявка уже обработана", 409);
      }
      if (action === "decline") {
        await admin.from("friend_requests").update({ status: "declined" }).eq("id", row.id);
        return ok({ ok: true });
      }
      const [x, y] = pair(me.id, row.from_player);
      await admin.from("friend_requests").update({ status: "accepted" }).eq("id", row.id);
      await admin.from("friendships").upsert({ player_a: x, player_b: y });
      const { data: friend } = await admin.from("players").select("*").eq("id", row.from_player).single();
      return ok({ ok: true, friend: profileDto(friend) });
    }

    if (req.method === "POST" && path === "/friends/remove") {
      const { nick } = await req.json().catch(() => ({}));
      if (typeof nick !== "string") return fail("Нужен ник (поле 'nick')");
      const target = await findPlayerByNick(nick.trim());
      if (!target) return fail("Игрок не найден", 404);
      const [x, y] = pair(me.id, target.id);
      await admin.from("friendships").delete().eq("player_a", x).eq("player_b", y);
      await admin.from("friend_requests").delete()
        .or(`and(from_player.eq.${me.id},to_player.eq.${target.id}),and(from_player.eq.${target.id},to_player.eq.${me.id})`);
      return ok({ ok: true });
    }

    if (req.method === "GET" && path === "/messages") {
      const withNick = (url.searchParams.get("with") ?? "").trim();
      if (!withNick) return fail("Нужен параметр ?with=nick");
      const target = await findPlayerByNick(withNick);
      if (!target) return fail("Игрок не найден", 404);
      if (!(await areFriends(me.id, target.id))) return fail("Можно переписываться только с друзьями", 403);
      const limit = Math.min(Math.max(Number(url.searchParams.get("limit") ?? 50) || 50, 1), 100);
      const before = url.searchParams.get("before");
      let query = admin
        .from("messages")
        .select("id, from_player, to_player, body, created_at")
        .or(`and(from_player.eq.${me.id},to_player.eq.${target.id}),and(from_player.eq.${target.id},to_player.eq.${me.id})`)
        .order("id", { ascending: false })
        .limit(limit);
      if (before && /^\d+$/.test(before)) query = query.lt("id", Number(before));
      const { data: rows, error } = await query;
      if (error) throw new Error(`messages failed: ${error.message}`);
      const messages = (rows ?? []).reverse().map((r: any) =>
        messageDto({ ...r, from_nick: r.from_player === me.id ? me.nick : target.nick, to_nick: r.to_player === me.id ? me.nick : target.nick }, r.from_player === me.id));
      return ok({ ok: true, messages });
    }

    if (req.method === "POST" && path === "/messages") {
      const { to, body } = await req.json().catch(() => ({}));
      if (typeof to !== "string" || typeof body !== "string") return fail("Нужны to и body");
      const text = body.trim();
      if (text.length === 0) return fail("Пустое сообщение");
      if (text.length > 2000) return fail("Сообщение длиннее 2000 символов");
      const target = await findPlayerByNick(to.trim());
      if (!target) return fail("Игрок не найден", 404);
      if (!(await areFriends(me.id, target.id))) return fail("Можно писать только друзьям", 403);
      const { data: row, error } = await admin
        .from("messages").insert({ from_player: me.id, to_player: target.id, body: text })
        .select("id, from_player, to_player, body, created_at").single();
      if (error) throw new Error(`send failed: ${error.message}`);
      return ok({ ok: true, message: messageDto({ ...row, from_nick: me.nick, to_nick: target.nick }, true) });
    }

    if (req.method === "POST" && path === "/messages/read") {
      const { with: withNick } = await req.json().catch(() => ({}));
      if (typeof withNick !== "string") return fail("Нужен with");
      const target = await findPlayerByNick(withNick.trim());
      if (!target) return fail("Игрок не найден", 404);
      const { data } = await admin
        .from("messages").update({ read_at: new Date().toISOString() })
        .eq("from_player", target.id).eq("to_player", me.id).is("read_at", null)
        .select("id");
      return ok({ ok: true, updated: (data ?? []).length });
    }

    if (req.method === "GET" && path === "/messages/unread") {
      const { data: rows } = await admin
        .from("messages").select("from_player").eq("to_player", me.id).is("read_at", null);
      const counts = new Map<string, number>();
      for (const r of rows ?? []) counts.set(r.from_player, (counts.get(r.from_player) ?? 0) + 1);
      const ids = [...counts.keys()];
      if (ids.length === 0) return ok({ ok: true, items: [] });
      const { data: players } = await admin.from("players").select("id, nick").in("id", ids);
      const items = (players ?? []).map((p: any) => ({ nick: p.nick, count: counts.get(p.id) }));
      return ok({ ok: true, items });
    }

    if (req.method === "GET" && path === "/rooms") {
      const since = new Date(Date.now() - ROOM_ACTIVE_MS).toISOString();
      const friendIds = await friendIdsOf(me.id);
      const ids = [...new Set([...friendIds, me.id])];
      const { data: rows } = await admin
        .from("rooms")
        .select("*")
        .in("host_id", ids)
        .is("closed_at", null)
        .gte("last_seen", since);
      const active = rows ?? [];
      if (active.length === 0) return ok({ ok: true, rooms: [] });
      const { data: hosts } = await admin.from("players").select("*").in("id", active.map((r: any) => r.host_id));
      const byId = new Map((hosts ?? []).map((p: any) => [p.id, p]));
      const rooms = active
        .map((r: any) => roomDto(r, byId.get(r.host_id), r.host_id === me.id))
        .sort((a: any, b: any) => Number(b.mine) - Number(a.mine) || String(a.hostNick).localeCompare(String(b.hostNick)));
      return ok({ ok: true, rooms });
    }

    if (req.method === "POST" && path === "/rooms") {
      const body = await req.json().catch(() => ({}));
      const address = normalizeRoomAddress(body?.address);
      if (!address) return fail("Адрес комнаты: host:port (например имя.gl.joinmc.link:25565)");
      const name = typeof body?.name === "string" && body.name.trim().length > 0
        ? body.name.trim().slice(0, 48)
        : `Мир ${me.nick}`;
      const mcVersion = typeof body?.mcVersion === "string" && body.mcVersion.trim().length > 0
        ? body.mcVersion.trim().slice(0, 32)
        : null;
      const now = new Date().toISOString();
      // Одна активная комната на хоста: upsert по host_id.
      const { data: existing } = await admin
        .from("rooms").select("*").eq("host_id", me.id).maybeSingle();
      const startedAt = existing && !existing.closed_at ? existing.started_at : now;
      const { data: room, error } = await admin
        .from("rooms")
        .upsert({ host_id: me.id, name, address, mc_version: mcVersion, started_at: startedAt, last_seen: now, closed_at: null })
        .select().single();
      if (error) throw new Error(`room save failed: ${error.message}`);
      return ok({ ok: true, room: roomDto(room, me, true) });
    }

    if (req.method === "POST" && path === "/rooms/heartbeat") {
      const now = new Date().toISOString();
      const { data: updated, error } = await admin
        .from("rooms").update({ last_seen: now })
        .eq("host_id", me.id).is("closed_at", null)
        .select("host_id");
      if (error) throw new Error(`room heartbeat failed: ${error.message}`);
      if (!updated || updated.length === 0) return fail("Нет активной комнаты", 404);
      return ok({ ok: true });
    }

    if (req.method === "POST" && path === "/rooms/close") {
      const now = new Date().toISOString();
      const { error } = await admin
        .from("rooms").update({ closed_at: now })
        .eq("host_id", me.id).is("closed_at", null);
      if (error) throw new Error(`room close failed: ${error.message}`);
      return ok({ ok: true });
    }

    if (req.method === "POST" && path === "/presence") {
      const body = await req.json().catch(() => ({}));
      const state = body?.state === "in_game" ? "in_game" : (body?.state === "launcher" ? "launcher" : null);
      const game = typeof body?.game === "string" && body.game.trim().length > 0
        ? body.game.trim().slice(0, 48)
        : null;
      const server = typeof body?.server === "string" && body.server.trim().length > 0
        ? body.server.trim().slice(0, 128)
        : null;
      const nowIso = new Date().toISOString();
      const { error } = await admin.from("players")
        .update({
          presence: state,
          presence_game: state === "in_game" ? game : null,
          presence_server: state === "in_game" ? server : null,
          heartbeat_at: nowIso,
        })
        .eq("id", me.id);
      if (error) throw new Error(`presence failed: ${error.message}`);
      // Активность — только за игровые дни (не за просто открытый лаунчер).
      if (state === "in_game") {
        await admin.from("player_activity").upsert({ player_id: me.id, day: nowIso.slice(0, 10) });
      }
      return ok({ ok: true });
    }

    if (req.method === "GET" && path === "/achievements") {
      const nick = (url.searchParams.get("nick") ?? "").trim();
      if (!nick) return fail("Нужен параметр ?nick=ник");
      const target = await findPlayerByNick(nick);
      if (!target) return fail("Игрок не найден", 404);
      const { data, error } = await admin
        .from("player_achievements")
        .select("advancement_id, unlocked_at")
        .eq("player_id", target.id)
        .order("unlocked_at", { ascending: true })
        .limit(500);
      if (error) throw new Error(`achievements failed: ${error.message}`);
      return ok({
        ok: true,
        achievements: (data ?? []).map((r: any) => ({ id: r.advancement_id, unlockedAt: r.unlocked_at })),
      });
    }

    if (req.method === "POST" && path === "/achievements") {
      const body = await req.json().catch(() => ({}));
      const raw = body?.ids;
      if (!Array.isArray(raw)) return fail("Нужен массив ids");
      const ids = [...new Set(
        raw
          .filter((v): v is string => typeof v === "string")
          .map((v) => v.trim())
          .filter((v) => /^[A-Za-z0-9_:.\-/]{1,128}$/.test(v)),
      )].slice(0, 500);
      if (ids.length === 0) return ok({ ok: true, saved: 0 });
      const nowIso = new Date().toISOString();
      const rows = ids.map((id) => ({ player_id: me.id, advancement_id: id, unlocked_at: nowIso }));
      // Уже открытые достижения не перезаписываем: дата первого открытия остаётся.
      const { error } = await admin
        .from("player_achievements")
        .upsert(rows, { onConflict: "player_id,advancement_id", ignoreDuplicates: true });
      if (error) throw new Error(`achievements save failed: ${error.message}`);
      return ok({ ok: true, saved: ids.length });
    }

    if (req.method === "POST" && path === "/friends/rate") {
      const body = await req.json().catch(() => ({}));
      const nick = typeof body?.nick === "string" ? body.nick.trim() : "";
      const stars = Math.round(Number(body?.stars));
      if (nick.length === 0) return fail("Нужен ник (поле 'nick')");
      if (!Number.isInteger(stars) || stars < 1 || stars > 5) return fail("Оценка — целое число от 1 до 5");
      const target = await findPlayerByNick(nick);
      if (!target) return fail("Игрок с таким ником не найден в EHOT", 404);
      if (target.id === me.id) return fail("Нельзя оценить самого себя", 409);
      if (!(await areFriends(me.id, target.id))) return fail("Оценить можно только друга", 403);
      const nowIso = new Date().toISOString();
      const { error } = await admin.from("player_ratings")
        .upsert({ rater_id: me.id, ratee_id: target.id, stars, updated_at: nowIso }, { onConflict: "rater_id,ratee_id" });
      if (error) throw new Error(`rating failed: ${error.message}`);
      const { data: rows } = await admin.from("player_ratings").select("stars").eq("ratee_id", target.id);
      const count = rows?.length ?? 0;
      const sum = (rows ?? []).reduce((acc: number, r: any) => acc + r.stars, 0);
      return ok({ ok: true, reputation: { avg: count ? Math.round((sum / count) * 10) / 10 : null, count } });
    }

    return fail("Неизвестный маршрут", 404);
  } catch (e) {
    console.error("ehot-social error:", e);
    return fail("Внутренняя ошибка сервера", 500);
  }
});
