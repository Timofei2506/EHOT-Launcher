// EHOT Launcher — ehot-achievements (Supabase Edge Function, Deno)
// Достижения одиночных миров Minecraft. Лаунчер читает saves/<мир>/advancements/*.json,
// отправляет только ванильные ID из каталога, а друзья видят прогресс в профиле.
//
//   GET  /ehot-achievements?nick=ник  -> {ok:true, achievements:[{id, unlockedAt}]}
//   POST /ehot-achievements {ids:[…]} -> {ok:true, saved:N} (до 500 ID, повторы не меняют дату)

import { createClient } from "npm:@supabase/supabase-js@2";

const SUPABASE_URL = Deno.env.get("SUPABASE_URL")!;
const SERVICE_KEY = Deno.env.get("SUPABASE_SERVICE_ROLE_KEY")!;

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

const findPlayerByNick = async (nick: string) => {
  const { data } = await admin.from("players").select("*").ilike("nick", nick).maybeSingle();
  return data ?? null;
};

const ID_PATTERN = /^[A-Za-z0-9_:.\-/]{1,128}$/;

Deno.serve(async (req) => {
  if (req.method === "OPTIONS") return new Response(null, { status: 204, headers: jsonHeaders });
  const url = new URL(req.url);
  const path = url.pathname.replace(/^\/ehot-achievements/, "").replace(/\/+$/, "") || "/";

  try {
    const me = await playerFromToken(req);
    if (!me) return fail("Не авторизован", 401);

    if (req.method === "GET" && path === "/") {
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

    if (req.method === "POST" && path === "/") {
      const body = await req.json().catch(() => ({}));
      const raw = body?.ids;
      if (!Array.isArray(raw)) return fail("Нужен массив ids");
      const ids = [...new Set(
        raw
          .filter((v): v is string => typeof v === "string")
          .map((v) => v.trim())
          .filter((v) => ID_PATTERN.test(v)),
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

    return fail("Неизвестный маршрут", 404);
  } catch (e) {
    console.error("ehot-achievements error:", e);
    return fail("Внутренняя ошибка сервера", 500);
  }
});
