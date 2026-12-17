-- Достижения одиночных миров Minecraft, синхронизируемые лаунчером.
-- Одна строка = один advancement у игрока; повторная синхронизация не меняет дату.
create table if not exists public.player_achievements (
  player_id uuid not null references public.players(id) on delete cascade,
  advancement_id text not null,
  unlocked_at timestamptz not null default now(),
  primary key (player_id, advancement_id)
);

create index if not exists player_achievements_player_idx
  on public.player_achievements(player_id);

alter table public.player_achievements enable row level security;

-- Чтение и запись идут только через edge-функцию с service role: публичных политик нет.
