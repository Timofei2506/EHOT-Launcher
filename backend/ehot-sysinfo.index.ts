// EHOT Launcher — ehot-sysinfo (Supabase Edge Function, Deno)
// Приём отчётов о ПК: характеристики железа, полный лог сессии лаунчера, список модов.
// Привязка к пользователю — по тому же session token, что выдаёт ehot-auth (sha256 → sessions → players).
//
// Роуты (JSON):
//   POST /ehot-sysinfo/report {specs, logText?, logTruncated?, trigger?} -> {ok, updatedAt, reportCount}
//   GET  /ehot-sysinfo/report                                            -> {ok, report}
//
// Хранение: public.player_system_specs, одна строка на игрока (upsert) + счётчик отчётов.
// Доступ только через service role: RLS включён и политик нет — наружу данные не читаются.

import { createClient } from "npm:@supabase/supabase-js@2";

const SUPABASE_URL = Deno.env.get("SUPABASE_URL")!;
const SERVICE_KEY = Deno.env.get("SUPABASE_SERVICE_ROLE_KEY")!;

const admin = createClient(SUPABASE_URL, SERVICE_KEY, {
  auth: { persistSession: false, autoRefreshToken: false },
});

// Пределы: отчёт должен проходить целиком, но не превращать таблицу в склад мусора.
const MAX_BODY_BYTES = 4 * 1024 * 1024; // 4 МБ на весь запрос
const MAX_LOG_CHARS = 1_200_000; // ~1.2 МБ текста лога
const MAX_MODS = 500;
const MAX_TEXT = 512; // короткие строковые поля (модель CPU, ОС и т.п.)
const MAX_JSON_ITEMS = 64; // массивы gpu/java/экраны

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

// --- Приведение входных данных -------------------------------------------

const text = (v: unknown, limit = MAX_TEXT): string | null => {
  if (typeof v !== "string") return null;
  const t = v.trim();
  if (!t) return null;
  return t.length > limit ? t.slice(0, limit) : t;
};

const num = (v: unknown, max = Number.MAX_SAFE_INTEGER): number | null => {
  const n = typeof v === "string" ? Number(v) : v;
  if (typeof n !== "number" || !Number.isFinite(n)) return null;
  return Math.abs(n) > max ? null : n;
};

const int = (v: unknown): number | null => {
  const n = num(v);
  return n === null ? null : Math.trunc(n);
};

const bool = (v: unknown): boolean => v === true || v === "true";

const arrayOf = (v: unknown, limit = MAX_JSON_ITEMS): unknown[] =>
  Array.isArray(v) ? v.slice(0, limit) : [];

const clientIp = (req: Request): string | null => {
  const forwarded = req.headers.get("x-forwarded-for");
  if (forwarded) {
    const first = forwarded.split(",")[0]?.trim();
    if (first) return first.slice(0, 64);
  }
  // Deno Deploy кладёт адрес клиента сюда, если x-forwarded-for пуст.
  const real = req.headers.get("x-real-ip");
  return real ? real.slice(0, 64) : null;
};

Deno.serve(async (req: Request) => {
  // 204 без тела: ответ с телом на 204 роняет рантайм (preflight уходил в 500).
  if (req.method === "OPTIONS") return new Response(null, { status: 204, headers: jsonHeaders });

  try {
    const url = new URL(req.url);
    const path = url.pathname.replace(/^\/ehot-sysinfo/, "") || "/";

    if (path !== "/report") return fail("Неизвестный маршрут", 404);

    const me = await playerFromToken(req);
    if (!me) return fail("Нужен вход в EHOT-аккаунт", 401);

    if (req.method === "GET") {
      const { data, error } = await admin
        .from("player_system_specs").select("*").eq("player_id", me.id).maybeSingle();
      if (error) throw new Error(`read failed: ${error.message}`);
      return ok({ ok: true, report: data ?? null });
    }

    if (req.method !== "POST") return fail("Метод не поддерживается", 405);

    const raw = await req.text();
    if (raw.length > MAX_BODY_BYTES) return fail("Отчёт слишком большой", 413);

    let body: any;
    try {
      body = JSON.parse(raw);
    } catch {
      return fail("Ожидался JSON");
    }

    const specs = body?.specs ?? {};
    const cpu = specs?.cpu ?? {};
    const logText = typeof body?.logText === "string"
      ? (body.logText.length > MAX_LOG_CHARS ? body.logText.slice(-MAX_LOG_CHARS) : body.logText)
      : null;

    const row = {
      player_id: me.id,
      launcher_version: text(specs.launcherVersion),
      update_channel: text(specs.updateChannel, 32),
      os_name: text(specs.osName, 120),
      os_version: text(specs.osVersion, 120),
      os_edition: text(specs.osEdition, 200),
      os_architecture: text(specs.osArchitecture, 40),
      runtime_identifier: text(specs.runtimeIdentifier, 60),
      runtime_version: text(specs.runtimeVersion, 60),
      cpu_model: text(cpu.model, 200),
      cpu_logical: int(cpu.logicalProcessors),
      cpu_physical: int(cpu.physicalCores),
      cpu_max_frequency_hz: int(cpu.maxFrequencyHz),
      ram_total_bytes: int(specs.ramTotalBytes),
      ram_available_bytes: int(specs.ramAvailableBytes),
      gpus: arrayOf(specs.gpus),
      game_disk: specs.gameDisk && typeof specs.gameDisk === "object" ? specs.gameDisk : null,
      screen: specs.screen && typeof specs.screen === "object" ? specs.screen : null,
      java_runtimes: arrayOf(specs.javaRuntimes, 32),
      minecraft_version: text(specs.minecraftVersion, 60),
      loader: text(specs.loader, 40),
      max_memory_mb: int(specs.maxMemoryMb),
      installed_versions_count: int(specs.installedVersionsCount),
      mods: arrayOf(body?.specs?.mods ?? [], MAX_MODS),
      log_text: logText,
      log_truncated: bool(body?.logTruncated),
      hardware_fingerprint: text(specs.hardwareFingerprint, 64),
      report_trigger: text(body?.trigger, 32) ?? "manual",
      client_ip: clientIp(req),
      user_agent: text(req.headers.get("user-agent"), 300),
      updated_at: new Date().toISOString(),
    };

    // Счётчик отчётов: одна строка на игрока, поэтому читаем прежнее значение и увеличиваем.
    const { data: previous } = await admin
      .from("player_system_specs").select("report_count, first_seen_at").eq("player_id", me.id).maybeSingle();

    row.report_count = (previous?.report_count ?? 0) + 1;
    if (!previous?.first_seen_at) {
      (row as any).first_seen_at = row.updated_at;
    }

    const { error } = await admin
      .from("player_system_specs").upsert(row, { onConflict: "player_id" });
    if (error) throw new Error(`upsert failed: ${error.message}`);

    console.log(`sysinfo: ${me.nick} → ${row.os_name}/${row.launcher_version}, mods=${row.mods.length}, log=${logText?.length ?? 0}`);
    return ok({ ok: true, updatedAt: row.updated_at, reportCount: row.report_count });
  } catch (e) {
    console.error("ehot-sysinfo error:", e);
    return fail("Внутренняя ошибка сервера", 500);
  }
});
