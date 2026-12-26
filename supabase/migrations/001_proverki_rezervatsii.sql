-- Проверки при нова резервация. Същите са и в app.js (reservationErrors) — променяй ги заедно.
--
-- Тригер, а не CHECK: старите резервации може да са с телефон в друг формат,
-- а CHECK би спрял персонала да ги потвърди или откаже (UPDATE на status).
-- Файлът може да се пусне повторно без вреда. Съществуващите редове не се променят.
--
-- hint е „поле:ключ“ — по него формата показва преведено съобщение до точното поле.

create or replace function public.check_reservation()
returns trigger
language plpgsql
set search_path = ''
as $$
declare
  -- Часът в заведението, до минута: резервация за текущата минута още се приема
  sofia_now timestamp := date_trunc('minute', now() at time zone 'Europe/Sofia');
begin
  new.phone := regexp_replace(new.phone, '\s+', '', 'g');

  if new.customer_name is null or new.customer_name !~ '\S' then
    raise exception 'Липсва име.' using errcode = 'check_violation', hint = 'name:rRequired';
  end if;

  if new.phone is null or new.phone = '' then
    raise exception 'Липсва телефон.' using errcode = 'check_violation', hint = 'phone:rRequired';
  elsif new.phone !~ '^08[0-9]{8}$' then
    raise exception 'Телефонът трябва да започва с 08 и да има точно 10 цифри.'
      using errcode = 'check_violation', hint = 'phone:rBadPhone';
  end if;

  if new.reservation_date is null then
    raise exception 'Липсва дата.' using errcode = 'check_violation', hint = 'date:rRequired';
  elsif new.reservation_date::date < sofia_now::date then
    raise exception 'Датата не може да е по-рано от днес.'
      using errcode = 'check_violation', hint = 'date:rPastDate';
  end if;

  if new.reservation_time is null then
    raise exception 'Липсва час.' using errcode = 'check_violation', hint = 'time:rRequired';
  elsif new.reservation_date::date = sofia_now::date and new.reservation_time::time < sofia_now::time then
    raise exception 'Този час вече е минал.' using errcode = 'check_violation', hint = 'time:rPastTime';
  end if;

  if new.party_size is null or new.party_size < 1 or new.party_size > 50 then
    raise exception 'Броят хора трябва да е от 1 до 50.'
      using errcode = 'check_violation', hint = 'party:rBadParty';
  end if;

  return new;
end;
$$;

create or replace trigger check_reservation
  before insert on public.reservations
  for each row execute function public.check_reservation();
