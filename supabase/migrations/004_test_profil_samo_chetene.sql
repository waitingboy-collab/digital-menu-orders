-- Тестов профил за QaInspector: вижда данните, но не може да променя нищо.
-- Файлът може да се пусне повторно без вреда. Правата на администратора и на гостите не се променят.
-- Името, телефонът и бележката на истински гости НЕ се виждат: от резервациите се показват само "QA-TEST".
-- Персонал, смени на персонала и доставчици остават скрити.

-- 1. Списък на профилите само за четене
create table if not exists private.readonly_users (
  user_id  uuid primary key references auth.users(id) on delete cascade,
  added_at timestamptz not null default now()
);
alter table private.readonly_users enable row level security;
revoke all on private.readonly_users from public, anon, authenticated;

create or replace function private.is_readonly()
returns boolean
language sql
stable
security definer
set search_path = ''
as $$ select exists (select 1 from private.readonly_users where user_id = (select auth.uid())) $$;

revoke execute on function private.is_readonly() from public;
grant execute on function private.is_readonly() to anon, authenticated;

-- 2. Четене: администратор или тестов профил
do $$
declare t text;
begin
  foreach t in array array['orders','inventory_items','stock_movements','stock_receipts','stock_receipt_items','cash_shifts'] loop
    execute format('alter policy only_admins_select on public.%I using ((select private.is_admin()) or (select private.is_readonly()))', t);
  end loop;
end $$;

alter policy only_admins_select on public.reservations
  using ((select private.is_admin()) or ((select private.is_readonly()) and customer_name = 'QA-TEST'));

-- 3. Забрана за запис: UPDATE и DELETE вече са само за администратор, остава INSERT
drop policy if exists readonly_no_insert on public.orders;
create policy readonly_no_insert on public.orders
  as restrictive for insert to authenticated
  with check (not (select private.is_readonly()));

drop policy if exists readonly_no_insert on public.reservations;
create policy readonly_no_insert on public.reservations
  as restrictive for insert to authenticated
  with check (not (select private.is_readonly()));

-- 4. Добавяне на профила. Администратор никога не се добавя.
insert into private.readonly_users (user_id)
select u.id from auth.users u
where u.email = 'qa-test@example.com'
  and not exists (select 1 from private.admins a where a.user_id = u.id)
on conflict do nothing;
