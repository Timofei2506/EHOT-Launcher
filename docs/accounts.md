# Аккаунты EHOT Launcher (Supabase + Edge Function)

Схема: лаунчер ↔ Edge Function `ehot-auth` ↔ Postgres (players / sessions / skin_history) + Storage (бакет `skins`, публичный на чтение).

## Честная модель идентичности

| Вопрос | Ответ |
|---|---|
| Чей UUID получает игрок? | **Наш собственный** (`gen_random_uuid()`), стабильный навсегда. Не UUID лицензионного игрока с тем же ником — такого никогда не выдаём. |
| Что значит «ник уже занят лицензионным игроком»? | Ничего. Сервер берёт **публичный PNG скина** по этому нику (как NameMC или любой другой скин-мироер) и кэширует у нас. Это не проверка владения и не чужой UUID. |
| Как получить настоящую проверку («это действительно я, владелец ника»)? | Вход лицензионным Mojang-аккаунтом → `POST /ehot-auth/link-mojang {accessToken}`. Только тогда `verifiedMojang=true`, `mojangName`/`mojangUuid` заполняются реальными данными из `api.minecraftservices.com/minecraft/profile`. |
| Может ли игрок сменить скин? | Да, в любой момент: `skin/upload` (свой PNG 64×64 или 64×32) или `skin/refresh` (актуальный публичный скин по нику). Свой загруженный скин при `link-mojang` **не затирается**. |
| Где физически лежат скины? | В нашем Supabase Storage, бакет `skins`, публичные URL: `{SUPABASE_URL}/storage/v1/object/public/skins/<player_id>.png?v=<updated_at>`. Mojang дёргается только на register/refresh/link — один раз на действие. |

## API

| Метод и путь | Авторизация | Тело → Ответ |
|---|---|---|
| `POST /register` | — | `{nick, password}` → `{token, player}` |
| `POST /login` | — | `{nick, password}` → `{token, player}` |
| `GET /profile` | Bearer | — → `{player}` |
| `POST /skin/upload` | Bearer | multipart, поле `skin` (PNG 64×64/64×32, ≤256 КБ) → `{player}` |
| `POST /skin/refresh` | Bearer | — → `{player}` |
| `POST /link-mojang` | Bearer | `{accessToken}` → `{player}` |

`player`: `{ nick, uuid, verifiedMojang, mojangName, skinUrl, skinSource, createdAt }` — `uuid` наш, не Mojang-овый.

Ники: `^[A-Za-z0-9_]{3,16}$`, уникальность без учёта регистра. Пароль: PBKDF2-SHA256, 100 000 итераций, соль 16 байт. Токены сессий: случайные, в БД хранится sha256 от токена, срок 30 дней. RLS везде включён, публичных политик нет — доступ только из функции под service role.

## Почему так, а не «как Minehut и прочем»

Выдавать UUID чужого лицензионного игрока нельзя ни юридически, ни технически — его подделать не может никто, потому что UUID бессмысленен без подписи Mojang. «Кража» UUID — миф в контексте сетевых протоколов (сервер всё равно проверяет подпись через sessionserver), а вот подмена **видуальной** идентичности (скин) — вопрос личной совести игрока, как и выбор скина руками. Поэтому:

- UUID — только наши;
- скины — публичные данные, кэшируем по желанию игрока, игрок всегда может заменить;
- «проверено» = игрок реально вошёл лицензионным аккаунтом, и никак иначе.

## Как развернуть

1. Миграция `supabase/migrations/0001_players_sessions.sql` (через SQL editor в дашборде или `tools/create_migration`) — создаёт таблицы, индексы, триггер, RLS и публичный бакет `skins`.
2. Функция `supabase/functions/ehot-auth` — `supabase functions deploy ehot-auth` или через коннектор (`create_edge_function`). Секреты `SUPABASE_URL` и `SUPABASE_SERVICE_ROLE_KEY` функция получает из окружения проекта сама.
3. Проверка: `curl -X POST $URL/functions/v1/ehot-auth/register -H 'content-type: application/json' -d '{"nick":"EhotPlay","password":"..."}'`.

## Чего пока нет (честно)

- Rate limiting и капча на регистрацию — обязательны до публичного запуска.
- Сброс пароля, смена ника.
- Подключение лаунчера: экран входа/регистрации в QML и переход с встроенных скинов на серверные — следующий шаг после бэкенда.
