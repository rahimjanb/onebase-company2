using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OneBase.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Список спящих YM-01 акции twizos-2026q4 — «Приложение 1» ТЗ (10 587 ТТ на 04.11: лист «Спящие — план визитов» файла «Расчёт целей ТП —
    /// утверждённые акции ноябрь.xlsx», колонки «ID ТТ» и «Приоритет»). Раньше список считался по Linko по дню оформления заказа: точки с заказом
    /// Могула 30.09, принятым 01.10, попали в спящие, а скидку 7% Linko им не даёт; часть
    /// точек Приложения 1 в список не попала. Схема не меняется.
    /// <para>
    /// Применяется, только если у акции уже есть снимок списка (прод, dev): в базе без снимка (тесты, новая установка) ничего не делает. Точки
    /// Приложения 1 — в списке с начала Yamelly (06.11), приоритет из файла — в FilePriority (это и признак «список из файла»: по Linko он не
    /// пересчитывается); разбуженные остаются. Остальные точки — RemovedOn = ListedOn (в списке не были ни дня): кешбек Могула по ним журнал
    /// отменит. Прежние значения строк — в incentive."SleepingAppendix1Undo": Down возвращает их и удаляет добавленные строки.
    /// </para>
    /// </summary>
    public partial class Incentive6_SleepingAppendix1 : Migration
    {
        /// <summary>Акция, список которой заменяется.</summary>
        public const string Program = "twizos-2026q4";

        /// <summary>Подписи приоритета из файла (колонка «Приоритет»).</summary>
        public const string Route = "1 — в маршруте, берёт другое", Recent = "2 — спит недавно (авг–сен)", Long = "3 — спит давно";

        /// <summary>
        /// SQL замены списка спящих акции code на точки из priority1..3 (ID Linko через запятую). Повторный запуск ничего не меняет: прежние значения
        /// записываются один раз.
        /// </summary>
        public static string Apply(string code, string priority1, string priority2, string priority3)
        {
            Check(code);
            return $$"""
                CREATE TABLE IF NOT EXISTS incentive."SleepingAppendix1Undo" (
                    "Id" uuid PRIMARY KEY,
                    "ProgramId" uuid NOT NULL,
                    "Inserted" boolean NOT NULL,
                    "ListedOn" date,
                    "RemovedOn" date,
                    "FilePriority" character varying(100),
                    "UpdatedAt" timestamp with time zone
                );

                DROP TABLE IF EXISTS incentive."SleepingAppendix1Load";
                CREATE TABLE incentive."SleepingAppendix1Load" ("MarketId" bigint PRIMARY KEY, "Priority" character varying(100) NOT NULL);
                INSERT INTO incentive."SleepingAppendix1Load"
                SELECT x.id, x.priority
                FROM (
                    SELECT unnest(string_to_array(regexp_replace('{{priority1}}', '\s', '', 'g'), ','))::bigint AS id, '{{Route}}' AS priority
                    UNION ALL
                    SELECT unnest(string_to_array(regexp_replace('{{priority2}}', '\s', '', 'g'), ','))::bigint, '{{Recent}}'
                    UNION ALL
                    SELECT unnest(string_to_array(regexp_replace('{{priority3}}', '\s', '', 'g'), ','))::bigint, '{{Long}}'
                ) x
                ON CONFLICT ("MarketId") DO NOTHING;

                -- Прежние значения строк акции (один раз на строку).
                INSERT INTO incentive."SleepingAppendix1Undo"
                SELECT s."Id", s."ProgramId", FALSE, s."ListedOn", s."RemovedOn", s."FilePriority", s."UpdatedAt"
                FROM incentive."SleepingMarkets" s
                JOIN ({{Target(code)}}) p ON p."Id" = s."ProgramId"
                ON CONFLICT ("Id") DO NOTHING;

                -- Точки Приложения 1 — в списке с начала Yamelly, с приоритетом из файла.
                UPDATE incentive."SleepingMarkets" s
                SET "ListedOn" = p.start, "RemovedOn" = NULL, "FilePriority" = l."Priority", "UpdatedAt" = now()
                FROM ({{Target(code)}}) p, incentive."SleepingAppendix1Load" l
                WHERE s."ProgramId" = p."Id" AND s."MarketId" = l."MarketId"
                  AND (s."ListedOn" <> p.start OR s."RemovedOn" IS NOT NULL OR s."FilePriority" IS DISTINCT FROM l."Priority");

                -- Остальные — не были в списке ни дня.
                UPDATE incentive."SleepingMarkets" s
                SET "RemovedOn" = s."ListedOn", "FilePriority" = NULL, "UpdatedAt" = now()
                FROM ({{Target(code)}}) p
                WHERE s."ProgramId" = p."Id"
                  AND NOT EXISTS (SELECT 1 FROM incentive."SleepingAppendix1Load" l WHERE l."MarketId" = s."MarketId")
                  AND (s."RemovedOn" IS DISTINCT FROM s."ListedOn" OR s."FilePriority" IS NOT NULL);

                -- Точки Приложения 1, которых в снимке не было.
                INSERT INTO incentive."SleepingMarkets" ("Id", "ProgramId", "MarketId", "ListedOn", "RemovedOn", "FilePriority", "UploadedById", "CreatedAt", "UpdatedAt")
                SELECT gen_random_uuid(), p."Id", l."MarketId", p.start, NULL, l."Priority", NULL, now(), NULL
                FROM ({{Target(code)}}) p
                CROSS JOIN incentive."SleepingAppendix1Load" l
                WHERE NOT EXISTS (SELECT 1 FROM incentive."SleepingMarkets" s WHERE s."ProgramId" = p."Id" AND s."MarketId" = l."MarketId");

                INSERT INTO incentive."SleepingAppendix1Undo" ("Id", "ProgramId", "Inserted")
                SELECT s."Id", s."ProgramId", TRUE
                FROM incentive."SleepingMarkets" s
                JOIN ({{Target(code)}}) p ON p."Id" = s."ProgramId"
                WHERE NOT EXISTS (SELECT 1 FROM incentive."SleepingAppendix1Undo" u WHERE u."Id" = s."Id");

                DROP TABLE incentive."SleepingAppendix1Load";
                """;
        }

        /// <summary>SQL отката для акции code: удалить добавленные строки, вернуть прежние значения, забыть записи отката акции.</summary>
        public static string Revert(string code)
        {
            Check(code);
            return $$"""
                DELETE FROM incentive."SleepingMarkets" s
                USING incentive."SleepingAppendix1Undo" u, incentive."Programs" p
                WHERE u."Id" = s."Id" AND u."Inserted" AND p."Id" = s."ProgramId" AND p."Code" = '{{code}}';

                UPDATE incentive."SleepingMarkets" s
                SET "ListedOn" = u."ListedOn", "RemovedOn" = u."RemovedOn", "FilePriority" = u."FilePriority", "UpdatedAt" = u."UpdatedAt"
                FROM incentive."SleepingAppendix1Undo" u, incentive."Programs" p
                WHERE u."Id" = s."Id" AND NOT u."Inserted" AND p."Id" = s."ProgramId" AND p."Code" = '{{code}}';

                DELETE FROM incentive."SleepingAppendix1Undo" u
                USING incentive."Programs" p
                WHERE p."Id" = u."ProgramId" AND p."Code" = '{{code}}';
                """;
        }

        /// <summary>Акция code, если у неё уже есть снимок списка спящих, и начало Yamelly (по умолчанию 06.11.2026).</summary>
        private static string Target(string code) => $$"""
            SELECT g."Id", COALESCE((g."PromosJson" -> 'yamelly' ->> 'start')::date, DATE '2026-11-06') AS start
            FROM incentive."Programs" g
            WHERE g."Code" = '{{code}}' AND EXISTS (SELECT 1 FROM incentive."SleepingMarkets" x WHERE x."ProgramId" = g."Id")
            """;

        private static void Check(string code)
        {
            if (!Regex.IsMatch(code, "^[a-z0-9-]{1,64}$"))
            {
                throw new ArgumentException("Код акции — латиница, цифры и дефис.", nameof(code));
            }
        }

        /// <inheritdoc />
        // company2: список торговых точек первой компании не переносится — Apply с пустыми списками только создаёт служебные таблицы,
        // как и раньше (в базе без акции ничего не меняет).
        protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(Apply(Program, "", "", ""));

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(Revert(Program));
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF NOT EXISTS (SELECT 1 FROM incentive."SleepingAppendix1Undo") THEN
                        DROP TABLE incentive."SleepingAppendix1Undo";
                    END IF;
                END $$;
                """);
        }
    }
}
