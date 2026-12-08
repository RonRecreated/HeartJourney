begin;

-- Independent journal entries survive reflection and milestone restarts.
create table public.milestone_notes (
    id uuid primary key default gen_random_uuid(),
    user_id uuid not null references auth.users(id) on delete cascade,
    journey_slug text not null check (length(btrim(journey_slug)) between 1 and 200),
    milestone_slug text not null check (length(btrim(milestone_slug)) between 1 and 200),
    title text check (title is null or length(title) <= 160),
    body text not null check (length(body) <= 20000 and body ~ '[^[:space:]]'),
    created_at timestamptz not null default now(),
    updated_at timestamptz not null default now()
);

create index milestone_notes_owner_milestone_created
    on public.milestone_notes (user_id, journey_slug, milestone_slug, created_at desc, id desc);

create function public.set_milestone_note_updated_at()
returns trigger language plpgsql set search_path = '' as $$
begin
    new.updated_at = now();
    return new;
end;
$$;

create trigger milestone_notes_updated_at
    before update on public.milestone_notes
    for each row execute function public.set_milestone_note_updated_at();

alter table public.milestone_notes enable row level security;

revoke all on public.milestone_notes from public, anon, authenticated;
grant select, delete on public.milestone_notes to authenticated;
grant insert (user_id, journey_slug, milestone_slug, title, body)
    on public.milestone_notes to authenticated;
grant update (title, body) on public.milestone_notes to authenticated;
grant all on public.milestone_notes to service_role;
revoke all on function public.set_milestone_note_updated_at() from public, anon, authenticated;

create policy milestone_notes_select_own on public.milestone_notes
    for select to authenticated using ((select auth.uid()) = user_id);

create policy milestone_notes_insert_own on public.milestone_notes
    for insert to authenticated with check ((select auth.uid()) = user_id);

create policy milestone_notes_update_own on public.milestone_notes
    for update to authenticated
    using ((select auth.uid()) = user_id)
    with check ((select auth.uid()) = user_id);

create policy milestone_notes_delete_own on public.milestone_notes
    for delete to authenticated using ((select auth.uid()) = user_id);

commit;
