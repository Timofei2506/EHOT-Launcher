// EHOT Launcher — ehot-auth (Supabase Edge Function, Deno)
//
// Маршруты (POST/GET, JSON):
//   POST /ehot-auth/register     {nick, password}           -> {token, player}
//   POST /ehot-auth/login        {nick, password}           -> {token, player}
//   GET  /ehot-auth/profile      (Bearer token)             -> {player}
//   POST /ehot-auth/skin/upload  (Bearer token, multipart)  -> {player}
//   POST /ehot-auth/skin/refresh (Bearer token)             -> {player}
//   POST /ehot-auth/link-mojang  (Bearer token, {accessToken}) -> {player}
//
// Что делает, а что принципиально нет:
//   * register: выдаёт НАШ uuid (не uuid лицензионного владельца ника!),
//     по желанию подтягивает ПУБЛИЧНЫЙ скин с Mojang по нику (как любое
//     зеркало скинов). Это НЕ проверка владения ником.
//   * link-mojang: игрок входит своим лицензионным Mojang-аккаунтом —
//     только здесь настоящая проверка: mojang_uuid/mojang_name и verified=true.
//     Если у игрока уже загружен свой скин (custom), мы его НЕ затираем.
//   * skin/upload: игрок в любой момент заменяет скин своим PNG (валидируем
//     сигнатуру PNG и размеры 64×64 / 64×32).
//   * skin/refresh: перетирает скин актуальным публичным скином по нику.
//   * UUID лицензионного игрока нигде не хранится и не выдаётся. Никогда.
//
// Mojang дёргаем строго один раз на действие игрока (register / refresh /
// link), результаты кэшируем у себя (таблица + Storage). Никакого
// поллинга и массовой выгрузки.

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

// ── крипто ──
const b64encode = (bytes: Uint8Array) =>
  btoa(String.fromCharCode(...bytes));
const sha256Hex = async (s: string) => {
  const d = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(s));
  return [...new Uint8Array(d)].map((b) => b.toString(16).padStart(2, "0")).join("");
};
const PBKDF2_ITER = 100_000;
async function hashPassword(password: string, salt?: Uint8Array) {
  const s = salt ?? crypto.getRandomValues(new Uint8Array(16));
  const key = await crypto.subtle.importKey(
    "raw", new TextEncoder().encode(password), "PBKDF2", false, ["deriveBits"],
  );
  const bits = await crypto.subtle.deriveBits(
    { name: "PBKDF2", hash: "SHA-256", salt: s, iterations: PBKDF2_ITER },
    key, 256,
  );
  return `pbkdf2-sha256$${PBKDF2_ITER}$${b64encode(s)}$${b64encode(new Uint8Array(bits))}`;
}
async function verifyPassword(password: string, stored: string) {
  const [scheme, iterStr, saltB64, hashB64] = stored.split("$");
  if (scheme !== "pbkdf2-sha256") return false;
  const salt = Uint8Array.from(atob(saltB64), (c) => c.charCodeAt(0));
  const expected = await hashPassword(password, salt);
  return timingSafeEqual(expected, stored);
}
const timingSafeEqual = (a: string, b: string) => {
  if (a.length !== b.length) return false;
  let diff = 0;
  for (let i = 0; i < a.length; i++) diff |= a.charCodeAt(i) ^ b.charCodeAt(i);
  return diff === 0;
};

// ── валидация скина ──
function pngInfo(buf: Uint8Array): { w: number; h: number } | null {
  const sig = [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a];
  for (let i = 0; i < 8; i++) if (buf[i] !== sig[i]) return null;
  // IHDR: bytes 8..16 = length+type, width/height big-endian at 16 and 20
  const dv = new DataView(buf.buffer, buf.byteOffset, buf.byteLength);
  if (String.fromCharCode(...buf.slice(12, 16)) !== "IHDR") return null;
  const w = dv.getUint32(16), h = dv.getUint32(20);
  return { w, h };
}

// ── Mojang (публичные эндпоинты, один вызов на действие) ──
async function mojangLookupByNick(nick: string): Promise<{ id: string; name: string } | null> {
  const r = await fetch(
    `https://api.minecraftservices.com/minecraft/profile/lookup/name/${encodeURIComponent(nick)}`,
    { headers: { "user-agent": "EHOT-Launcher/0.7 (+https://ehot-launcher-site.vercel.app)" } },
  );
  if (r.status === 404) return null;
  if (!r.ok) throw new Error(`mojang lookup failed: ${r.status}`);
  return await r.json();
}
async function mojangSkinUrlByNick(nick: string): Promise<string | null> {
  const prof = await mojangLookupByNick(nick);
  if (!prof) return null;
  const r = await fetch(
    `https://sessionserver.mojang.com/session/minecraft/profile/${prof.id}`,
    { headers: { "user-agent": "EHOT-Launcher/0.7" } },
  );
  if (!r.ok) return null;
  const body = await r.json();
  const textures = (body.properties ?? []).find((p: { name: string }) => p.name === "textures");
  if (!textures) return null;
  const parsed = JSON.parse(atob(textures.value));
  return parsed?.textures?.SKIN?.url ?? null;
}
async function fetchSkinBytes(url: string): Promise<Uint8Array> {
  const r = await fetch(url);
  if (!r.ok) throw new Error(`skin download failed: ${r.status}`);
  const buf = new Uint8Array(await r.arrayBuffer());
  if (buf.length > 512 * 1024) throw new Error("skin too large");
  return buf;
}

// ── работа со скином игрока ──
async function storeSkin(playerId: string, bytes: Uint8Array, source: "mojang" | "custom") {
  const path = `${playerId}.png`;
  const { error } = await admin.storage
    .from(BUCKET)
    .upload(path, bytes, { contentType: "image/png", upsert: true });
  if (error) throw new Error(`storage upload failed: ${error.message}`);
  await admin.from("players").update({ skin_path: path, skin_source: source }).eq("id", playerId);
  await admin.from("skin_history").insert({ player_id: playerId, skin_path: path, source });
  return path;
}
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

async function issueSession(playerId: string): Promise<string> {
  const token = crypto.randomUUID() + "-" + crypto.randomUUID();
  const token_hash = await sha256Hex(token);
  const expires = new Date(Date.now() + 30 * 24 * 3600 * 1000).toISOString();
  const { error } = await admin.from("sessions").insert({ player_id: playerId, token_hash, expires_at: expires });
  if (error) throw new Error(`session issue failed: ${error.message}`);
  return token;
}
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

// ── маршрутизация ──
Deno.serve(async (req) => {
  if (req.method === "OPTIONS") return new Response(null, { status: 204, headers: jsonHeaders });
  const url = new URL(req.url);
  const path = url.pathname.replace(/^\/ehot-auth/, "").replace(/\/+$/, "") || "/";

  try {
    // ── register ──
    if (req.method === "POST" && path === "/register") {
      const { nick, password } = await req.json().catch(() => ({}));
      if (typeof nick !== "string" || !/^[A-Za-z0-9_]{3,16}$/.test(nick))
        return fail("Ник: 3–16 символов, латиница, цифры и подчёркивание");
      if (typeof password !== "string" || password.length < 6)
        return fail("Пароль: минимум 6 символов");

      const password_hash = await hashPassword(password);
      const { data: player, error } = await admin
        .from("players").insert({ nick, password_hash }).select().single();
      if (error) {
        if (String(error.code) === "23505") return fail("Такой ник уже занят", 409);
        throw new Error(`register failed: ${error.message}`);
      }

      // Подтягиваем ПУБЛИЧНЫЙ скин по нику, если у владельца он есть.
      // Это не проверка владения и не чужой UUID — просто кэш публичных данных.
      try {
        const skinUrl = await mojangSkinUrlByNick(nick);
        if (skinUrl) {
          const bytes = await fetchSkinBytes(skinUrl);
          if (pngInfo(bytes)) await storeSkin(player.id, bytes, "mojang");
        }
      } catch (_e) {
        // Mojang недоступен — игрок зарегистрируется без скина, доберём позже
      }

      const { data: fresh } = await admin.from("players").select("*").eq("id", player.id).single();
      const token = await issueSession(player.id);
      return ok({ ok: true, token, player: profileDto(fresh) });
    }

    // ── login ──
    if (req.method === "POST" && path === "/login") {
      const { nick, password } = await req.json().catch(() => ({}));
      if (typeof nick !== "string" || typeof password !== "string") return fail("Нужны nick и password");
      const { data: player } = await admin
        .from("players").select("*").ilike("nick", nick).maybeSingle();
      if (!player || !(await verifyPassword(password, player.password_hash)))
        return fail("Неверный ник или пароль", 401);
      const token = await issueSession(player.id);
      return ok({ ok: true, token, player: profileDto(player) });
    }

    // ── profile ──
    if (req.method === "GET" && path === "/profile") {
      const player = await playerFromToken(req);
      if (!player) return fail("Не авторизован", 401);
      return ok({ ok: true, player: profileDto(player) });
    }

    // ── skin/upload (multipart/form-data, поле 'skin') ──
    if (req.method === "POST" && path === "/skin/upload") {
      const player = await playerFromToken(req);
      if (!player) return fail("Не авторизован", 401);
      const form = await req.formData().catch(() => null);
      const file = form?.get("skin");
      if (!(file instanceof File)) return fail("Файл скина не передан (поле 'skin')");
      const bytes = new Uint8Array(await file.arrayBuffer());
      if (bytes.length > 256 * 1024) return fail("Скин больше 256 КБ");
      const info = pngInfo(bytes);
      if (!info) return fail("Это не PNG-файл");
      if (!((info.w === 64 && info.h === 64) || (info.w === 64 && info.h === 32)))
        return fail(`Скин должен быть 64×64 или 64×32 (у вас ${info.w}×${info.h})`);
      await storeSkin(player.id, bytes, "custom");
      const { data: fresh } = await admin.from("players").select("*").eq("id", player.id).single();
      return ok({ ok: true, player: profileDto(fresh) });
    }

    // ── skin/refresh: перетереть актуальным публичным скином по нику ──
    if (req.method === "POST" && path === "/skin/refresh") {
      const player = await playerFromToken(req);
      if (!player) return fail("Не авторизован", 401);
      const skinUrl = await mojangSkinUrlByNick(player.nick);
      if (!skinUrl) return fail("У этого ника нет лицензионного профиля на Mojang — загрузите свой PNG (skin/upload)", 404);
      const bytes = await fetchSkinBytes(skinUrl);
      if (!pngInfo(bytes)) return fail("Mojang вернул невалидный PNG", 502);
      await storeSkin(player.id, bytes, "mojang");
      const { data: fresh } = await admin.from("players").select("*").eq("id", player.id).single();
      return ok({ ok: true, player: profileDto(fresh) });
    }

    // ── link-mojang: настоящая проверка владения ником ──
    if (req.method === "POST" && path === "/link-mojang") {
      const player = await playerFromToken(req);
      if (!player) return fail("Не авторизован", 401);
      const { accessToken } = await req.json().catch(() => ({}));
      if (typeof accessToken !== "string" || accessToken.length < 20)
        return fail("Нужен accessToken лицензионного Mojang-аккаунта игрока");
      const r = await fetch("https://api.minecraftservices.com/minecraft/profile", {
        headers: { authorization: `Bearer ${accessToken}`, "user-agent": "EHOT-Launcher/0.7" },
      });
      if (!r.ok) return fail(`Mojang не принял токен (${r.status}). Если это лицензионный аккаунт — попробуйте перелогиниться.`, 401);
      const mojang = await r.json(); // {id, name, skins:[{state, url, variant}]}
      const activeSkin = (mojang.skins ?? []).find((s: any) => s.state === "ACTIVE") ?? mojang.skins?.[0];
      const patch: Record<string, unknown> = {
        verified_mojang: true,
        mojang_uuid: mojang.id ?? null,     // 32-hex строка, как её отдаёт Mojang
        mojang_name: mojang.name ?? null,
      };
      await admin.from("players").update(patch).eq("id", player.id);
      // Свой лицензионный скин подтягиваем только если игрок сам не грузил PNG
      if (player.skin_source !== "custom" && activeSkin?.url) {
        try {
          const bytes = await fetchSkinBytes(activeSkin.url);
          if (pngInfo(bytes)) await storeSkin(player.id, bytes, "mojang");
        } catch (_e) { /* скин подтянется следующим refresh */ }
      }
      const { data: fresh } = await admin.from("players").select("*").eq("id", player.id).single();
      return ok({ ok: true, player: profileDto(fresh) });
    }

    return fail("Неизвестный маршрут", 404);
  } catch (e) {
    console.error("ehot-auth error:", e);
    return fail("Внутренняя ошибка сервера", 500);
  }
});
