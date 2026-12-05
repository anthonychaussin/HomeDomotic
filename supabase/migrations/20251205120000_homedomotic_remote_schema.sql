-- Schéma distant Home Domotics (RLS + files commandes / sync).
-- Appliqué via: supabase db push [--remote] ou supabase db reset (local).
-- Exécuter dans l'éditeur SQL du projet Supabase. La clé secrète reste sur le Raspberry Pi.
create table if not exists public.homes (
  id uuid primary key default gen_random_uuid(),
  name text not null,
  owner_user_id uuid not null references auth.users(id)
);
create table if not exists public.devices (
  home_id uuid not null references public.homes(id) on delete cascade,
  id text not null,
  name text not null,
  state jsonb not null default '{}'::jsonb,
  capabilities jsonb not null default '[]'::jsonb,
  availability text not null default 'unknown',
  state_fresh boolean not null default true,
  power_probably_cut boolean not null default false,
  updated_at timestamptz not null default now(),
  primary key(home_id,id)
);
alter table public.devices add column if not exists availability text not null default 'unknown';
alter table public.devices add column if not exists state_fresh boolean not null default true;
alter table public.devices add column if not exists power_probably_cut boolean not null default false;
alter table public.devices add column if not exists capabilities jsonb not null default '[]'::jsonb;
create table if not exists public.commands (
  id uuid primary key default gen_random_uuid(),
  home_id uuid not null references public.homes(id) on delete cascade,
  device_id text not null,
  property text not null,
  value jsonb not null,
  status text not null default 'pending' check(status in ('pending','processing','done','failed')),
  error text,
  created_at timestamptz not null default now(),
  claimed_at timestamptz,
  completed_at timestamptz,
  attempt_count integer not null default 0 check(attempt_count between 0 and 3),
  claim_token uuid
);
alter table public.commands add column if not exists attempt_count integer not null default 0;
alter table public.commands add column if not exists claim_token uuid;
create schema if not exists homedomotic_private;
create or replace function homedomotic_private.count_command_claim()
returns trigger language plpgsql set search_path = '' as $$
begin
  if new.status = 'processing' and new.claim_token is distinct from old.claim_token then
    new.attempt_count := old.attempt_count + 1;
  end if;
  return new;
end $$;
drop trigger if exists command_claim_count on public.commands;
create trigger command_claim_count before update on public.commands
for each row execute function homedomotic_private.count_command_claim();
revoke all on function homedomotic_private.count_command_claim() from public,anon,authenticated;
grant execute on function homedomotic_private.count_command_claim() to service_role;
-- Un résumé par heure et par mesure ; les changements détaillés restent sur le Pi.
create table if not exists public.metric_hourly (
  home_id uuid not null,
  device_id text not null,
  property text not null,
  bucket_start timestamptz not null,
  change_count bigint not null default 0,
  min_value double precision,
  max_value double precision,
  last_value double precision,
  activation_count bigint not null default 0,
  updated_at timestamptz not null default now(),
  primary key(home_id,device_id,property,bucket_start),
  foreign key(home_id,device_id) references public.devices(home_id,id) on delete cascade
);
create table if not exists public.config_items (
  home_id uuid not null references public.homes(id) on delete cascade,
  id uuid not null,kind text not null,data jsonb not null,
  edited_at timestamptz not null,deleted boolean not null default false,
  origin text not null,primary key(home_id,id)
);
create index if not exists config_items_home_kind_idx on public.config_items(home_id,kind) where not deleted;
create table if not exists public.simulation_requests (
  id uuid primary key default gen_random_uuid(),
  home_id uuid not null references public.homes(id) on delete cascade,
  scenario jsonb not null,event jsonb not null,
  status text not null default 'pending' check(status in ('pending','done','failed')),
  result jsonb,created_at timestamptz not null default now(),
  completed_at timestamptz
);
create index if not exists simulation_pending_idx on public.simulation_requests(home_id,created_at) where status='pending';
create table if not exists public.scenario_run_requests (
  id uuid primary key default gen_random_uuid(),
  home_id uuid not null references public.homes(id) on delete cascade,
  scenario_id uuid not null,
  expected_edited_at timestamptz not null,
  status text not null default 'pending' check(status in ('pending','processing','published','failed','cancelled','uncertain')),
  error text,
  created_at timestamptz not null default now(),
  claimed_at timestamptz,
  completed_at timestamptz
);
create index if not exists scenario_run_pending_idx on public.scenario_run_requests(home_id,created_at) where status='pending';
create table if not exists public.presets (
  id text primary key,title text not null,description text not null,
  parameters jsonb not null,template jsonb not null,version integer not null default 1
);
create table if not exists public.runtime_facts (
  home_id uuid not null references public.homes(id) on delete cascade,
  key text not null,value jsonb not null,updated_at timestamptz not null default now(),
  primary key(home_id,key)
);
create schema if not exists homedomotic_private;
create or replace function homedomotic_private.keep_latest_config()
returns trigger language plpgsql set search_path = '' as $$
begin
  if old.deleted or
     (new.edited_at < old.edited_at and not new.deleted) or
     (new.edited_at = old.edited_at and new.origin <= old.origin and not new.deleted)
  then return null;
  end if;
  return new;
end $$;
drop trigger if exists config_latest on public.config_items;
create trigger config_latest before update on public.config_items
for each row execute function homedomotic_private.keep_latest_config();
create index if not exists metric_hourly_home_time_idx on public.metric_hourly(home_id,bucket_start desc);
create index if not exists commands_pending_idx on public.commands(home_id,created_at) where status='pending';
alter table public.homes enable row level security;
alter table public.devices enable row level security;
alter table public.commands enable row level security;
alter table public.metric_hourly enable row level security;
alter table public.config_items enable row level security;
alter table public.simulation_requests enable row level security;
alter table public.scenario_run_requests enable row level security;
alter table public.presets enable row level security;
alter table public.runtime_facts enable row level security;
drop policy if exists "owner reads homes" on public.homes;
drop policy if exists "owner reads devices" on public.devices;
drop policy if exists "owner reads commands" on public.commands;
drop policy if exists "owner reads hourly metrics" on public.metric_hourly;
drop policy if exists "owner creates commands" on public.commands;
drop policy if exists "owner reads config" on public.config_items;
drop policy if exists "owner inserts config" on public.config_items;
drop policy if exists "owner updates config" on public.config_items;
drop policy if exists "owner reads simulations" on public.simulation_requests;
drop policy if exists "owner creates simulations" on public.simulation_requests;
drop policy if exists "owner reads scenario runs" on public.scenario_run_requests;
drop policy if exists "owner creates scenario runs" on public.scenario_run_requests;
drop policy if exists "owner cancels pending scenario runs" on public.scenario_run_requests;
drop policy if exists "authenticated reads presets" on public.presets;
drop policy if exists "owner reads facts" on public.runtime_facts;
create policy "owner reads homes" on public.homes for select to authenticated using(owner_user_id=auth.uid());
create policy "owner reads devices" on public.devices for select to authenticated using(exists(select 1 from public.homes h where h.id=home_id and h.owner_user_id=auth.uid()));
create policy "owner reads commands" on public.commands for select to authenticated using(exists(select 1 from public.homes h where h.id=home_id and h.owner_user_id=auth.uid()));
create policy "owner reads hourly metrics" on public.metric_hourly for select to authenticated using(exists(select 1 from public.homes h where h.id=home_id and h.owner_user_id=(select auth.uid())));
create policy "owner reads config" on public.config_items for select to authenticated using(exists(select 1 from public.homes h where h.id=home_id and h.owner_user_id=(select auth.uid())));
create policy "owner inserts config" on public.config_items for insert to authenticated with check(
  exists(select 1 from public.homes h where h.id=home_id and h.owner_user_id=auth.uid())
  and kind in ('automation','room','assignment','network_device','settings','mode','schedule_exception','learning_decision')
  and pg_column_size(data)<32768 and edited_at<=now()+interval '5 minutes');
create policy "owner updates config" on public.config_items for update to authenticated
  using(exists(select 1 from public.homes h where h.id=home_id and h.owner_user_id=auth.uid()))
  with check(exists(select 1 from public.homes h where h.id=home_id and h.owner_user_id=auth.uid())
    and kind in ('automation','room','assignment','network_device','settings','mode','schedule_exception','learning_decision')
    and pg_column_size(data)<32768 and edited_at<=now()+interval '5 minutes');
create policy "owner reads simulations" on public.simulation_requests for select to authenticated using(exists(select 1 from public.homes h where h.id=home_id and h.owner_user_id=(select auth.uid())));
create policy "owner creates simulations" on public.simulation_requests for insert to authenticated with check(
  status='pending' and result is null and completed_at is null and pg_column_size(scenario)<32768 and pg_column_size(event)<8192
  and exists(select 1 from public.homes h where h.id=home_id and h.owner_user_id=auth.uid()));
create policy "owner reads scenario runs" on public.scenario_run_requests for select to authenticated using(
  exists(select 1 from public.homes h where h.id=home_id and h.owner_user_id=(select auth.uid())));
create policy "owner creates scenario runs" on public.scenario_run_requests for insert to authenticated with check(
  status='pending' and error is null and claimed_at is null and completed_at is null
  and exists(select 1 from public.homes h where h.id=home_id and h.owner_user_id=(select auth.uid()))
  and exists(select 1 from public.config_items c where c.home_id=scenario_run_requests.home_id
    and c.id=scenario_id and c.kind='automation' and not c.deleted and c.edited_at=expected_edited_at));
create policy "owner cancels pending scenario runs" on public.scenario_run_requests for update to authenticated
  using(status='pending' and exists(select 1 from public.homes h where h.id=home_id and h.owner_user_id=(select auth.uid())))
  with check(status='cancelled' and completed_at is null and claimed_at is null
    and exists(select 1 from public.homes h where h.id=home_id and h.owner_user_id=(select auth.uid())));
create policy "authenticated reads presets" on public.presets for select to authenticated using(true);
create policy "owner reads facts" on public.runtime_facts for select to authenticated using(exists(select 1 from public.homes h where h.id=home_id and h.owner_user_id=(select auth.uid())));
create policy "owner creates commands" on public.commands for insert to authenticated with check(
  status='pending' and error is null and claimed_at is null and completed_at is null
  and attempt_count=0 and claim_token is null
  and length(device_id) between 1 and 100 and device_id !~ '[/#+]'
  and property ~ '^[A-Za-z][A-Za-z0-9_]*$'
  and ((property <> 'color' and jsonb_typeof(value) in ('string','number','boolean','null'))
       or (property = 'color' and jsonb_typeof(value) = 'object'
           and value = jsonb_build_object('hex', value->>'hex')
           and value->>'hex' ~ '^#[0-9A-Fa-f]{6}$'))
  and exists(select 1 from public.homes h where h.id=home_id and h.owner_user_id=auth.uid())
  and exists(select 1 from public.devices d where d.home_id=commands.home_id and d.id=device_id));
grant usage on schema public to authenticated;
revoke all on public.metric_hourly from anon,authenticated;
revoke all on public.config_items,public.simulation_requests,public.presets,public.runtime_facts from anon,authenticated;
revoke all on public.scenario_run_requests from anon,authenticated;
grant select on public.homes,public.devices,public.commands,public.metric_hourly,public.config_items,public.simulation_requests,public.presets,public.runtime_facts to authenticated;
grant select on public.scenario_run_requests to authenticated;
grant insert on public.commands,public.config_items,public.simulation_requests to authenticated;
grant insert on public.scenario_run_requests to authenticated;
grant update(status) on public.scenario_run_requests to authenticated;
grant update on public.config_items to authenticated;
grant usage on schema public to service_role;
grant all on public.homes,public.devices,public.commands,public.metric_hourly,public.config_items,public.simulation_requests,public.presets,public.runtime_facts to service_role;
grant all on public.scenario_run_requests to service_role;
-- Une fois l'utilisateur créé via Supabase Auth :
-- insert into public.homes(name,owner_user_id) values('Appartement','<UUID_UTILISATEUR>') returning id;
