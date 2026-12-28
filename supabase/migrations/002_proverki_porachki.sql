-- Проверки при нова поръчка и защита на наличностите.
-- Файлът може да се пусне повторно без вреда. Съществуващите редове не се променят.

-- 1. Нова поръчка: маса 1-999, реални артикули, цените се вземат от менюто
create or replace function public.check_order()
returns trigger
language plpgsql
set search_path = ''
as $$
declare
  v_line  jsonb;
  v_qty   integer;
  v_item  record;
  v_items jsonb := '[]'::jsonb;
  v_total numeric := 0;
begin
  new.table_number := btrim(new.table_number);
  if new.table_number is null or new.table_number !~ '^[1-9][0-9]{0,2}$' then
    raise exception 'Номерът на маса трябва да е от 1 до 999.' using errcode = 'check_violation';
  end if;

  if new.items is null or jsonb_typeof(new.items) <> 'array' then
    raise exception 'Поръчката е празна.' using errcode = 'check_violation';
  end if;
  if jsonb_array_length(new.items) not between 1 and 100 then
    raise exception 'Поръчката трябва да има от 1 до 100 артикула.' using errcode = 'check_violation';
  end if;

  for v_line in select value from jsonb_array_elements(new.items) loop
    if coalesce(v_line->>'id', '') !~ '^[0-9]{1,18}$'
       or coalesce(v_line->>'qty', '') !~ '^[1-9][0-9]?$' then
      raise exception 'Невалиден артикул или количество.' using errcode = 'check_violation';
    end if;
    v_qty := (v_line->>'qty')::integer;

    select m.id, m.name, m.price, m.quantity, m.is_available into v_item
    from public.menu_items m where m.id = (v_line->>'id')::bigint;

    if not found or v_item.is_available is not true or v_item.price is null then
      raise exception 'Артикул от поръчката вече не се предлага.' using errcode = 'check_violation';
    end if;
    if v_item.quantity is not null and v_item.quantity < v_qty then
      raise exception 'Няма достатъчна наличност от „%“.', v_item.name using errcode = 'check_violation';
    end if;

    v_items := v_items || jsonb_build_array(jsonb_build_object(
      'id', v_item.id, 'name', v_item.name,
      'price', round(v_item.price::numeric, 2), 'qty', v_qty));
    v_total := v_total + round(v_item.price::numeric, 2) * v_qty;
  end loop;

  new.items := v_items;
  new.total := v_total;
  new.status := 'new';
  new.created_at := now();
  return new;
end;
$$;

create or replace trigger check_order
  before insert on public.orders
  for each row execute function public.check_order();

-- 2. Наличността в менюто намалява само чрез истинска поръчка
create or replace function public.apply_menu_stock()
returns trigger
language plpgsql
security definer
set search_path = ''
as $$
begin
  update public.menu_items m
  set quantity = greatest(m.quantity - s.qty, 0)
  from (select (i->>'id')::bigint as id, sum((i->>'qty')::integer)::integer as qty
        from jsonb_array_elements(new.items) i group by 1) s
  where m.id = s.id and m.quantity is not null;
  return new;
end;
$$;

create or replace trigger apply_menu_stock
  after insert on public.orders
  for each row execute function public.apply_menu_stock();

-- Сайтът още вика тази функция след поръчка. Вече не прави нищо:
-- така никой не може да промени наличност отвън и нищо не се брои два пъти.
create or replace function public.decrement_menu_stock(item_id bigint, qty integer)
returns void
language plpgsql
security invoker
set search_path = ''
as $$ begin return; end; $$;

-- 3. Складът се намалява и при поръчка от гост
alter function public.fn_apply_stock_sale() security definer set search_path = public, pg_temp;

revoke execute on function public.apply_menu_stock() from public, anon, authenticated;
revoke execute on function public.fn_apply_stock_sale() from public, anon, authenticated;

-- 4. Гост не може да си потвърди резервацията сам
create or replace function public.reservation_defaults()
returns trigger
language plpgsql
set search_path = ''
as $$
begin
  if char_length(new.customer_name) > 100 or char_length(new.notes) > 1000 then
    raise exception 'Името или бележката е твърде дълга.' using errcode = 'check_violation';
  end if;
  new.status := 'pending';
  new.table_number := null;
  new.created_at := now();
  return new;
end;
$$;

create or replace trigger reservation_defaults
  before insert on public.reservations
  for each row execute function public.reservation_defaults();
