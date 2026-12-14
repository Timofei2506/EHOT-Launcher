-- Applied as migration ehot_room_relay_rate_limits. Only service_role may take tickets.
create table if not exists public.ehot_relay_rate_limits (
  player_id uuid primary key references public.players(id) on delete cascade,
  window_started_at timestamptz not null default now(),
  hits integer not null default 0 check (hits >= 0)
);
alter table public.ehot_relay_rate_limits enable row level security;
revoke all on public.ehot_relay_rate_limits from public, anon, authenticated;
create or replace function public.ehot_relay_take_ticket(p_player uuid)
returns boolean language plpgsql security definer set search_path = '' as $$
declare n integer;
begin
  insert into public.ehot_relay_rate_limits as r(player_id, window_started_at, hits)
  values (p_player, pg_catalog.now(), 1)
  on conflict(player_id) do update set
    window_started_at = case when r.window_started_at < pg_catalog.now() - interval '1 minute' then pg_catalog.now() else r.window_started_at end,
    hits = case when r.window_started_at < pg_catalog.now() - interval '1 minute' then 1 else least(r.hits + 1, 1000000) end
  returning hits into n;
  return n <= 40;
end;
$$;
revoke all on function public.ehot_relay_take_ticket(uuid) from public, anon, authenticated;
grant execute on function public.ehot_relay_take_ticket(uuid) to service_role;
