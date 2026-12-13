using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OneBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Company2_RemoveProduction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Данные удалённого производства и цифрового двойника вне схем production/twin. Каждый запрос защищён проверкой таблицы
            // и условием WHERE, поэтому миграция проходит и на базе, где этих данных никогда не было.
            migrationBuilder.Sql("""
                DO $$
                DECLARE
                    prod_codes text[] := ARRAY['production.read', 'production.manage', 'production.recipes', 'production.operate'];
                    prod_roles text[] := ARRAY['Производство', 'Технолог', 'Оператор производства', 'Лаборатория'];
                    prod_agents text[] := ARRAY['production', 'analyst.production'];
                    code text;
                BEGIN
                    -- Права производства у ролей; системные роли производства и лаборатории удаляются, только если на них нет
                    -- сотрудников (назначенная роль остаётся со своими остальными правами).
                    IF to_regclass('public."RolePermission"') IS NOT NULL THEN
                        DELETE FROM public."RolePermission" WHERE "Code" = ANY (prod_codes);
                    END IF;
                    IF to_regclass('public."Roles"') IS NOT NULL AND to_regclass('public."UserRole"') IS NOT NULL THEN
                        DELETE FROM public."Roles" r
                        WHERE r."Name" = ANY (prod_roles)
                          AND NOT EXISTS (SELECT 1 FROM public."UserRole" ur WHERE ur."RoleId" = r."Id");
                    END IF;
                    -- Разделы «Производство» и «Цифровой двойник», отключённые уведомления и отмеченные права производства у сотрудников.
                    -- Пустой список разделов и прав остаётся пустым (null — «как у роли» — дал бы больше прав).
                    IF to_regclass('public."Users"') IS NOT NULL THEN
                        FOREACH code IN ARRAY ARRAY['production', 'twin'] LOOP
                            UPDATE public."Users" SET "Sections" = array_remove("Sections", code)
                            WHERE "Sections" IS NOT NULL AND code = ANY ("Sections");
                            UPDATE public."Users" SET "NotificationMutes" = NULLIF(array_remove("NotificationMutes", code), '{}')
                            WHERE "NotificationMutes" IS NOT NULL AND code = ANY ("NotificationMutes");
                        END LOOP;
                        FOREACH code IN ARRAY prod_codes || ARRAY['production'] LOOP
                            UPDATE public."Users" SET "Rights" = array_remove("Rights", code)
                            WHERE "Rights" IS NOT NULL AND code = ANY ("Rights");
                        END LOOP;
                    END IF;
                    -- Уведомлений «своего» вида у производства не было; ссылки уведомлений на удалённые страницы убираются.
                    IF to_regclass('work."Notifications"') IS NOT NULL THEN
                        UPDATE work."Notifications" SET "Link" = NULL
                        WHERE "Link" ~ '^/(production|twin)([/?#]|$)';
                    END IF;
                    -- AI-сотрудник «Производство» и аналитик производства: инструменты (вместе с delegate_to_agent производства),
                    -- источники знаний и сами агенты.
                    IF to_regclass('public."AgentToolGrants"') IS NOT NULL THEN
                        DELETE FROM public."AgentToolGrants"
                        WHERE "AgentCode" = ANY (prod_agents) OR "ToolName" = 'analytik_production';
                    END IF;
                    IF to_regclass('ai."AgentKnowledgeSources"') IS NOT NULL THEN
                        DELETE FROM ai."AgentKnowledgeSources" WHERE "AgentCode" = ANY (prod_agents);
                    END IF;
                    IF to_regclass('ai."Agents"') IS NOT NULL THEN
                        DELETE FROM ai."Agents" WHERE "Code" = ANY (prod_agents);
                    END IF;
                    -- Складские документы и движения производства (выдача в производство, возврат, выход). Не удаляются — остатки и
                    -- партии на них уже посчитаны, а на документы ссылаются партии и сторно: вид становится обычным (минус — выдача,
                    -- плюс — приход), количества и номера не меняются.
                    IF to_regclass('procurement."StockMovements"') IS NOT NULL THEN
                        UPDATE procurement."StockMovements" SET "Kind" = 'Issue' WHERE "Kind" = 'ProductionIssue';
                        UPDATE procurement."StockMovements" SET "Kind" = 'Receipt' WHERE "Kind" IN ('ProductionReturn', 'ProductionOutput');
                    END IF;
                    IF to_regclass('procurement."StockDocuments"') IS NOT NULL THEN
                        UPDATE procurement."StockDocuments" SET "Kind" = 'Issue' WHERE "Kind" = 'ProductionIssue';
                        UPDATE procurement."StockDocuments" SET "Kind" = 'Receipt' WHERE "Kind" IN ('ProductionReturn', 'ProductionOutput');
                    END IF;
                    -- История заданий на выпуск, смен и импорта техкарт в журнале снабжения: самих документов больше нет.
                    IF to_regclass('procurement."AuditLog"') IS NOT NULL THEN
                        DELETE FROM procurement."AuditLog" WHERE "DocType" IN ('production_order', 'production_shift', 'recipe_import');
                    END IF;
                    -- Сигналы аналитика и AI по производству.
                    IF to_regclass('analytik."Insights"') IS NOT NULL THEN
                        DELETE FROM analytik."Insights"
                        WHERE "Module" = 'production'
                           OR "Rule" LIKE 'production.%'
                           OR "RequiredPermission" = ANY (prod_codes);
                    END IF;
                    IF to_regclass('ai."Alerts"') IS NOT NULL THEN
                        DELETE FROM ai."Alerts"
                        WHERE "Category" = 'production' OR "RequiredPermission" = ANY (prod_codes);
                    END IF;
                    -- Каталог таблиц аналитика: таблицы и связи удаляемых схем (столбцы — каскадом).
                    IF to_regclass('analytik."CatalogRelations"') IS NOT NULL THEN
                        DELETE FROM analytik."CatalogRelations"
                        WHERE "FromSchema" IN ('production', 'twin') OR "ToSchema" IN ('production', 'twin');
                    END IF;
                    IF to_regclass('analytik."CatalogTables"') IS NOT NULL THEN
                        DELETE FROM analytik."CatalogTables" WHERE "Schema" IN ('production', 'twin');
                    END IF;
                END $$;
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_ProcurementStockDocuments_ProductionOrders_ProductionOrderId",
                schema: "procurement",
                table: "StockDocuments");

            migrationBuilder.DropTable(
                name: "ObjectLinks",
                schema: "twin");

            migrationBuilder.DropTable(
                name: "OrderLines",
                schema: "production");

            migrationBuilder.DropTable(
                name: "RecipeImportItemMaps",
                schema: "production");

            migrationBuilder.DropTable(
                name: "RecipeImportLines",
                schema: "production");

            migrationBuilder.DropTable(
                name: "RecipeLines",
                schema: "production");

            migrationBuilder.DropTable(
                name: "RecipePhotos",
                schema: "production");

            migrationBuilder.DropTable(
                name: "ShiftBatches",
                schema: "production");

            migrationBuilder.DropTable(
                name: "ShiftDefects",
                schema: "production");

            migrationBuilder.DropTable(
                name: "ShiftMaterials",
                schema: "production");

            migrationBuilder.DropTable(
                name: "ShiftStages",
                schema: "production");

            migrationBuilder.DropTable(
                name: "Objects",
                schema: "twin");

            migrationBuilder.DropTable(
                name: "RecipeImportRecipes",
                schema: "production");

            migrationBuilder.DropTable(
                name: "DefectTypes",
                schema: "production");

            migrationBuilder.DropTable(
                name: "Shifts",
                schema: "production");

            migrationBuilder.DropTable(
                name: "RecipeImports",
                schema: "production");

            migrationBuilder.DropTable(
                name: "RecipeStages",
                schema: "production");

            migrationBuilder.DropTable(
                name: "Orders",
                schema: "production");

            migrationBuilder.DropTable(
                name: "Recipes",
                schema: "production");

            migrationBuilder.DropIndex(
                name: "IX_ProcurementStockDocuments_ProductionOrderId",
                schema: "procurement",
                table: "StockDocuments");

            migrationBuilder.DropIndex(
                name: "IX_ProcurementStockDocuments_ProductionOrderId_Output",
                schema: "procurement",
                table: "StockDocuments");

            migrationBuilder.DropColumn(
                name: "ProductionOrderId",
                schema: "procurement",
                table: "StockDocuments");

            migrationBuilder.DropColumn(
                name: "OverconsumptionPercent",
                schema: "procurement",
                table: "Settings");

            // Схемы удаляются без CASCADE и только пустыми: если в них осталось что-то, чего нет в модели, миграция их не трогает.
            migrationBuilder.Sql("""
                DO $$
                DECLARE
                    s text;
                BEGIN
                    FOREACH s IN ARRAY ARRAY['production', 'twin'] LOOP
                        IF EXISTS (SELECT 1 FROM pg_namespace WHERE nspname = s)
                           AND NOT EXISTS (SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace WHERE n.nspname = s)
                           AND NOT EXISTS (SELECT 1 FROM pg_type t JOIN pg_namespace n ON n.oid = t.typnamespace WHERE n.nspname = s)
                           AND NOT EXISTS (SELECT 1 FROM pg_proc f JOIN pg_namespace n ON n.oid = f.pronamespace WHERE n.nspname = s) THEN
                            EXECUTE format('DROP SCHEMA %I', s);
                        END IF;
                    END LOOP;
                END $$;
                """);
        }

        /// <summary>Производство и цифровой двойник удалены вместе с данными; откат не поддерживается — восстановите базу из резервной копии.</summary>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Company2_RemoveProduction: удалённые производство и цифровой двойник не восстанавливаются. Восстановите базу из резервной копии.");
        }
    }
}
