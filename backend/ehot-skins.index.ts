// EHOT Launcher — ehot-skins (Supabase Edge Function, Deno)
// Публичный skin API для клиента Minecraft / модов / сайта: ник → PNG скина.
//
// Роуты (GET), авторизация НЕ требуется (скины публичны, как у Mojang):
//   GET /ehot-skins/skin/<nick>   -> image/png | 404
//   GET /ehot-skins/<nick>        -> то же самое (короткая форма)
//   GET /ehot-skins/              -> 200 {ok:true, usage:[...]} (проверка живости)
//
// Особенности:
//   - ник ищется без учёта регистра (как в Minecraft);
//   - модель (classic/slim) на сервере не хранится — отдаём classic по умолчанию
//     и заголовком x-ehot-skin-model; мод может спросить ?model=slim|classic как
//     желаемую модель отображения, это значение уходит обратно в заголовке;
//   - кэш у клиентов: cache-control max-age=300 (скин меняется редко);
//   - nexus-db-core-v1 НЕ используется, проект — ehot-launcher.

import { createClient } from "npm:@supabase/supabase-js@2";

const SUPABASE_URL = Deno.env.get("SUPABASE_URL")!;
const SERVICE_KEY = Deno.env.get("SUPABASE_SERVICE_ROLE_KEY")!;
const BUCKET = "skins";

const admin = createClient(SUPABASE_URL, SERVICE_KEY, {
  auth: { persistSession: false, autoRefreshToken: false },
});

const cors = {
  "access-control-allow-origin": "*",
  "access-control-allow-headers": "authorization, content-type",
  "access-control-allow-methods": "GET, HEAD, OPTIONS",
};

const okJson = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), {
    status,
    headers: { ...cors, "content-type": "application/json; charset=utf-8" },
  });

const notFound = () =>
  okJson({ ok: false, error: "skin_not_found" }, 404);

// Ник: 1..32 символа без управляющих и слешей; wildcard-ы LIKE (%/_) экранируем,
// чтобы запрос «%» не вернул произвольного игрока.
const sanitizeNick = (raw: string): string | null => {
  const nick = raw.trim();
  if (nick.length < 1 || nick.length > 32) return null;
  if (/[/\\\u0000-\u001f]/.test(nick)) return null;
  return nick;
};
const escapeLike = (s: string) => s.replace(/[%_\\]/g, (c) => "\\" + c);

Deno.serve(async (req) => {
  if (req.method === "OPTIONS") {
    return new Response(null, { status: 204, headers: cors });
  }
  if (req.method !== "GET" && req.method !== "HEAD") {
    return okJson({ ok: false, error: "method_not_allowed" }, 405);
  }

  const url = new URL(req.url);
  const parts = url.pathname.split("/").filter(Boolean);
  // parts: ["ehot-skins", "skin", <nick>] или ["ehot-skins", <nick>]
  const first = parts[0] === "ehot-skins" ? parts.slice(1) : parts;
  const segment = first[first.length - 1];

  // Корень функции — проверка живости и справка.
  if (!segment) {
    return okJson({
      ok: true,
      usage: ["GET /ehot-skins/skin/<nick>", "GET /ehot-skins/<nick>"],
      model: "classic",
    });
  }

  const nick = sanitizeNick(decodeURIComponent(segment));
  if (!nick) {
    return okJson({ ok: false, error: "bad_nick" }, 400);
  }

  const model = (url.searchParams.get("model") ?? "classic").toLowerCase() === "slim"
    ? "slim"
    : "classic";

  const { data: player, error } = await admin
    .from("players")
    .select("skin_path, updated_at, created_at")
    .ilike("nick", escapeLike(nick))
    .maybeSingle();

  if (error) {
    console.error("players lookup failed", error);
    return okJson({ ok: false, error: "lookup_failed" }, 500);
  }
  if (!player?.skin_path) {
    return notFound();
  }

  const version = player.updated_at ?? player.created_at;
  const target = `${SUPABASE_URL}/storage/v1/object/public/${BUCKET}/${player.skin_path}`
    + (version ? `?v=${encodeURIComponent(version)}` : "");

  const upstream = await fetch(target);
  if (!upstream.ok) {
    console.error("skin fetch failed", upstream.status, target);
    return okJson({ ok: false, error: "skin_unavailable" }, 502);
  }

  const headers = {
    ...cors,
    "content-type": "image/png",
    "cache-control": "public, max-age=300, s-maxage=300",
    "x-ehot-skin-model": model,
    "x-ehot-skin-source": "ehot",
  };
  return new Response(req.method === "HEAD" ? null : upstream.body, { status: 200, headers });
});
