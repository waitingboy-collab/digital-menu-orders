-- „Аз администратор ли съм?“ — за api/translate.js, който пуска само администратори.
--
-- Същото правило като при таблиците (private.is_admin, списъкът е в private.admins), но схемата
-- private не се вижда през API-то. Всеки научава само за себе си — от собствения си токен.
-- Файлът може да се пусне повторно без вреда.

create or replace function public.is_admin()
returns boolean
language sql
stable
security invoker
set search_path = ''
as $$ select private.is_admin() $$;

revoke execute on function public.is_admin() from public, anon;
grant execute on function public.is_admin() to authenticated;
