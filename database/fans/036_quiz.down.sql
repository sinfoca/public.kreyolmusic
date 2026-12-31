-- Rollback of 036_quiz.sql: removes the quiz with its questions, fans' answers and translations.
-- Deploy the site's previous version first. Then run 027_translation.sql again: it puts back the four functions that
-- 036 replaced (they read fans.quiz_question, so automatic translation fails until you do).
begin;
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and (p.proname like 'fn\_public\_quiz\_%' or p.proname like 'fn\_public\_admin\_quiz\_%')
    loop
        execute format('drop function %s', f.sig);
    end loop;
end $$;
delete from fans.translation where kind = 'quiz';
alter table fans.translation drop constraint if exists translation_kind_check;
alter table fans.translation add constraint translation_kind_check check (kind in ('news', 'event', 'artist', 'contributor', 'thread'));
alter table fans.translation_setting alter column kinds set default array['news', 'event', 'artist', 'contributor', 'thread'];
update fans.translation_setting set kinds = array_remove(kinds, 'quiz');
drop table if exists fans.quiz_source, fans.quiz_answer, fans.quiz_question;
commit;
