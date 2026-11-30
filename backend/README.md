# Экосистема EHOT — edge-функции (Supabase)

- `ehot-social.index.ts` — копия исходника edge-функции **ehot-social** ( друзья, сообщения, комнаты, presence/рейтинг/серия ) из проекта `rhrtkrxpgamqegijhcwx`.
- Деплой: Supabase MCP `update_edge_function` (slug `ehot-social`, verify_jwt=false) с телом этого файла целиком.
- Локальный `/home/user/ehot-social/index.ts` — рабочая копия; здесь — бэкап, чтобы не потерять исходник вне рабочей директории сессии.
- Схема и миграции: применяются через Supabase MCP `create_migration` (применённые: presence_ratings_activity, presence_server).
