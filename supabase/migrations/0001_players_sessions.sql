-- EHOT Launcher — аккаунты и скины, v1
--
-- Честные принципы, зашитые в схему:
--   * players.uuid — НАШ uuid (gen_random_uuid), СТАБИЛЬНЫЙ для аккаунта.
--     Он никогда не является uuid лицензионного игрока с тем же ником.
--   * skin_path — публичный скин, который мы сами скачали у Mojang (или
--     который игрок загрузил). Это копия публичных данных, не личность.
--   * verified_mojang = true только после настоящего входа игрока
--     лицензионным Mojang-аккаунтом (link-mojang). Сам по себе ник,
--     «совпадающий» с лицензионным, проверкой НЕ является.
--   * UUID лицензионного игрока нигде не хранится и не выдаётся.

create table if not exists public.players (
    id              uuid primary key default gen_random_uuid(),
    nick            text not null,
    password_hash   text not null,          -- 'pbkdf2-sha256$100000$salt_b64$hash_b64'
    uuid            uuid not null default gen_random_uuid(),
    verified_mojang boolean not null default false,
    mojang_uuid     text,                   -- только после link-mojang (32-hex строка из профиля)
    mojang_name     text,
    skin_path       text,                   -- '<player_id>.png' в бакете skins
    skin_source     text not null default 'builtin',  -- mojang | custom | builtin
    created_at      timestamptz not null default now(),
    updated_at      timestamptz not null default now(),
    constraint players_nick_format check (nick ~ '^[A-Za-z0-9_]{3,16}$'),
    constraint players_skin_source check (skin_source in ('mojang', 'custom', 'builtin'))
);

-- ник уникален без учёта регистра
create unique index if not exists players_nick_lower_idx on public.players (lower(nick));
create unique index if not exists players_uuid_idx on public.players (uuid);

create table if not exists public.sessions (
    id         uuid primary key default gen_random_uuid(),
    player_id  uuid not null references public.players (id) on delete cascade,
    token_hash text not null,               -- sha256 hex от токена; сам токен мы не храним
    created_at timestamptz not null default now(),
    expires_at timestamptz not null
);

create unique index if not exists sessions_token_hash_idx on public.sessions (token_hash);
create index if not exists sessions_player_idx on public.sessions (player_id);

create table if not exists public.skin_history (
    id         uuid primary key default gen_random_uuid(),
    player_id  uuid not null references public.players (id) on delete cascade,
    skin_path  text not null,
    source     text not null check (source in ('mojang', 'custom')),
    created_at timestamptz not null default now()
);

create index if not exists skin_history_player_idx on public.skin_history (player_id, created_at desc);

-- updated_at руками не трогаем
create or replace function public.set_updated_at()
returns trigger
language plpgsql
as $$
begin
    new.updated_at := now();
    return new;
end;
$$;

drop trigger if exists players_set_updated_at on public.players;
create trigger players_set_updated_at
    before update on public.players
    for each row execute function public.set_updated_at();

-- RLS: никаких публичных политик. Доступ только из Edge Function под service role.
alter table public.players enable row level security;
alter table public.sessions enable row level security;
alter table public.skin_history enable row level security;

-- Публичный бакет для скинов (читать можно всем: это публичные PNG; писать — только service role)
insert into storage.buckets (id, name, public)
values ('skins', 'skins', true)
on conflict (id) do nothing;
