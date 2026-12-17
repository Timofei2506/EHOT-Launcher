# Экосистема EHOT — edge-функции (Supabase)

Проект Supabase: `rhrtkrxpgamqegijhcwx` (ehot-launcher, eu-west-1). Здесь — бэкапы исходников,
чтобы они не потерялись вне рабочей директории сессии (песочница уже дважды стирала файлы).

| Файл | Функция | Что делает |
| --- | --- | --- |
| `ehot-social.index.ts` | **ehot-social** | Друзья, сообщения, комнаты, presence, рейтинг, серия 🔥 |
| `ehot-skins.index.ts` | **ehot-skins** | Публичная выдача PNG-скина по нику (для Fabric-мода `skins-mod/`) |
| `ehot-sysinfo.index.ts` | **ehot-sysinfo** | Приём отчётов о ПК: характеристики, полный лог сессии, моды |
| `ehot-achievements.index.ts` | **ehot-achievements** | Достижения одиночных миров: чтение и синхронизация |
| `ehot-achievements.sql` | схема | Таблица `player_achievements` |

Общее для всех функций:

- Авторизация — собственный session token (sha256 → `sessions.token_hash` → `players`), не Supabase JWT,
  поэтому деплоятся с `verify_jwt=false`.
- Секреты окружения: `SUPABASE_URL`, `SUPABASE_SERVICE_ROLE_KEY` (уже заданы в проекте).
- Ответы — единый конверт: `{ok:true, ...}` или `{ok:false, error:"..."}`.
- Preflight `OPTIONS` обязан отвечать `204` **без тела**: ответ с телом на 204 роняет рантайм в 500.

Деплой: Supabase MCP `create_edge_function` / `update_edge_function` (slug = имя файла без `.index.ts`)
с телом файла целиком. Схема и миграции — через `create_migration`
(применённые: presence_ratings_activity, presence_server, create_player_system_specs, player_achievements).

## Достижения

- `GET /ehot-achievements?nick=ник` — достижения любого игрока EHOT (нужна авторизация).
- `POST /ehot-achievements {ids:[...]}` — пакетная синхронизация; до 500 ID за запрос,
  повторная отправка не меняет дату первого открытия.
- Лаунчер читает `saves/<мир>/advancements/*.json`, отправляет только ванильные ID из каталога.
  Достижения модов остаются локальными и в профиль не попадают.

## ehot-sysinfo

- `POST /ehot-sysinfo/report` — принимает `{specs, logText?, logTruncated?, trigger?}` и пишет строку
  в `public.player_system_specs` (одна последняя запись на игрока, `report_count` растёт).
  IP пользователя берётся из заголовков на сервере (`x-forwarded-for`), а не со слов клиента.
- `GET /ehot-sysinfo/report` — последний отчёт текущего игрока.
- Таблица под RLS без политик: чтение/запись только через service role внутри функции.
- Пределы: тело ≤ 4 МБ, лог ≤ ~1.2 МБ символов (режется с конца), моды ≤ 500, массивы GPU/Java ≤ 64/32.
- Клиент: `SystemSpecsCollector` (Platform) → `SystemReportService` (UI) → `EhotAccountService.SendSystemReportAsync`.
  Автоотправка — при старте лаунчера и после запуска игры, но только если сменилось железо/версия
  или прошло ≥ 6 часов (`SystemReportPolicy`); вручную — кнопка в Настройки → О лаунчере → Диагностика.
