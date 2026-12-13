using Microsoft.EntityFrameworkCore;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>
/// company2: данные, которые в исходном OneBase вставляли миграции (акция, расписания дилеров). В рабочей базе company2
/// их нет — миграции больше ничего не вставляют; тесты модулей по-прежнему проверяют логику на этих наборах, поэтому фикстура
/// <see cref="DataManagerDb"/> применяет их сразу после миграций, в том же порядке. Имена людей обезличены.
/// </summary>
public static class LegacySeed
{
    /// <summary>Акция «накопительная» (бывш. миграция Incentive1_Programs).</summary>
    public const string IncentiveProgram = """
                INSERT INTO incentive."Programs" ("Id", "Code", "Name", "Product", "ProductTypeIds", "StartDate", "EndDate", "TiersJson", "MonthsJson",
                    "StoreSetsJson", "WholesaleAgentIds", "SeparateWholesale", "SvCopies", "SvSummary", "RmMode", "StaleData", "Enabled", "CreatedAt")
                VALUES ('019a54f0-5a00-7000-8000-000000000001', 'twizos-2026q4', 'Накопительная акция Twizos', 'Twizos', ARRAY[22]::bigint[],
                    DATE '2026-10-01', DATE '2026-12-31',
                    '[{"kg":1500,"prize":"Планшет Samsung","short":"планшет","of":"планшета","image":"tablet","prizeUz":"Samsung planshet","shortUz":"planshet"},
                      {"kg":2400,"prize":"Smart TV 55″","short":"телевизор","of":"телевизора","image":"tv","prizeUz":"Smart TV 55″","shortUz":"televizor"},
                      {"kg":4000,"prize":"iPhone 17","short":"iPhone","of":"iPhone","image":"phone","prizeUz":"iPhone 17","shortUz":"iPhone"}]'::jsonb,
                    '[{"year":2026,"month":10,"share":0.20},{"year":2026,"month":11,"share":0.35},{"year":2026,"month":12,"share":0.45}]'::jsonb,
                    '[{"minAvg":5000000,"contents":"140 г + 200 г","kg":7.64,"prize":"чайник Tefal","level":"600","contentsUz":"140 g + 200 g","prizeUz":"Tefal choynagi"},
                      {"minAvg":1500000,"contents":"140 г + 35 г","kg":4.62,"prize":"термос","level":"400","contentsUz":"140 g + 35 g","prizeUz":"termos"},
                      {"minAvg":500000,"contents":"140 г × 1 кор.","kg":3.64,"prize":"кружка","level":"300","contentsUz":"140 g × 1 quti","prizeUz":"krujka"},
                      {"minAvg":0,"contents":"35 г × 1 кор.","kg":0.98,"contentsUz":"35 g × 1 quti"}]'::jsonb,
                    ARRAY[583, 234, 370, 380, 361, 588, 589, 348, 403, 527, 511, 471, 479, 534, 437, 332]::bigint[],
                    true, true, true, 'summary', 'stamp', false, now())
                ON CONFLICT ("Code") DO NOTHING;
                """;

    /// <summary>Акции ноября в той же строке (бывш. Incentive3_NovemberPromos).</summary>
    public const string IncentiveNovemberPromos = """
                UPDATE incentive."Programs" SET
                    "PromosJson" = '{"twizos":{"gifts":[{"minSum":288600,"gift":"mug","name":"кружка","nameUz":"krujka","productIds":[297],"stock":2000},{"minSum":392200,"gift":"thermos","name":"термос","nameUz":"termos","productIds":[136],"stock":2000},{"minSum":584600,"gift":"kettle","name":"чайник","nameUz":"choynak","productIds":[333],"stock":1000}],"pairs":[{"maxCheck":600000,"sets":["T","K140"]},{"maxCheck":1200000,"sets":["C","K140"]},{"maxCheck":null,"sets":["C","T"]}],"startSet":"K140","smallStartSet":"K35","smallCheck":250000,"minCheck":60000,"pairNewMinCheck":300000,"reserve":1.3,"conversion":0.4,"extraMax":5,"checkDays":90,"topDays":90,"targetPrize":"phone","extraPairs":[{"maxCheck":1200000,"sets":["T","K140"]},{"maxCheck":null,"sets":["C","K140"]}]},"yamelly":{"start":"2026-11-06","end":"2026-11-30","productTypeIds":[8],"packings":[{"unitKg":0.42,"perBox":8,"name":"420 г"},{"unitKg":1,"perBox":4,"name":"1 кг"}],"product":"Yamelly","discountPercent":7,"cashbackPercent":10,"minBoxes":2,"wakeShare":0.3,"minCashback":26338},"best":{"start":"2026-11-06","end":"2026-11-30","retailMinKg":6,"wholesaleMinKg":30,"prize":500000},"territory":{"start":"2026-11-01","end":"2026-11-30","territories":[{"name":"Самарканд","branches":["Самарканд"],"planKg":22500},{"name":"Кибрай","branches":["Кибрай"],"planKg":600},{"name":"Олмалык","branches":["Олмалик","AAA"],"planKg":730},{"name":"Пскент","branches":["Пскент"],"planKg":600}],"productTypeIds":[4,5,6,7,8,9,10],"threshold":0.85,"agentMinKg":50,"agentPrize":1000000,"supervisorPrize":2000000},"budget":{"cashback":0,"best":0,"territory":0}}'::jsonb,
                    "StoreSetsJson" = '[{"minAvg":0,"contents":"35 г × 3 кор.","kg":2.94,"prize":"кружка","contentsUz":"35 g × 3 quti","prizeUz":"krujka","code":"K35","sum":310800,"gift":"mug"},{"minAvg":0,"contents":"140 г × 1 кор.","kg":3.64,"prize":"кружка","contentsUz":"140 g × 1 quti","prizeUz":"krujka","code":"K140","sum":288600,"gift":"mug"},{"minAvg":0,"contents":"140 г ×1 + 35 г ×1","kg":4.62,"prize":"термос","contentsUz":"140 g ×1 + 35 g ×1","prizeUz":"termos","code":"T","sum":392200,"gift":"thermos"},{"minAvg":0,"contents":"140 г ×1 + 35 г ×3","kg":6.58,"prize":"чайник","contentsUz":"140 g ×1 + 35 g ×3","prizeUz":"choynak","code":"C","sum":599400,"gift":"kettle"}]'::jsonb,
                    "TiersJson" = (SELECT jsonb_agg(CASE t->>'image'
                            WHEN 'tablet' THEN t || '{"wholesaleKg":1600}'::jsonb
                            WHEN 'tv' THEN t || '{"wholesaleKg":2500}'::jsonb
                            WHEN 'phone' THEN t || '{"wholesaleKg":4100}'::jsonb
                            ELSE t END ORDER BY (t->>'kg')::numeric)
                        FROM jsonb_array_elements("TiersJson") t)
                WHERE "Code" = 'twizos-2026q4';
                """;

    /// <summary>Цели на маршрут (бывш. Incentive5_RouteGoalsV2).</summary>
    public const string IncentiveRouteGoals = """
                UPDATE incentive."Programs" SET
                    "PromosJson" = "PromosJson" || jsonb_build_object('goals', '{"start":"2026-11-23","end":"2026-11-30","mogulGrowth":0.2,"mogulBoxes":[{"name":"420 г","unitKg":0.42,"perBox":8,"price":141600,"nameUz":"420 g"},{"name":"1 кг","unitKg":1,"perBox":4,"price":160000,"nameUz":"1 kg"}],"mogulExcludedBranches":["Самарканд","Кибрай","Олмалик","AAA","Пскент"],"mogulName":"Могул","twizosGrowth":0.3,"minCheck":60000,"thermosCheck":250000,"standCheck":600000,"existingPercent":5,"newPercent":8,"standPercent":10,"boxes":[{"code":"35","name":"35 г","price":103600,"kg":0.98,"nameUz":"35 g"},{"code":"140","name":"140 г","price":288600,"kg":3.64,"nameUz":"140 g"},{"code":"200","name":"200 г","price":296000,"kg":4,"nameUz":"200 g"}],"smallSet":"35x3","mediumSet":"140x1+35x1","standSet":"35x1+140x1+200x1","bigSet":"140x1+35x3","ladder":["140x1","140x1+35x1","140x1+35x3","140x2+35x1","140x2+35x3","140x3+35x1","140x3+35x3","140x4+35x1","140x4+35x3","140x5+35x2","140x6+35x2","140x8+35x2","140x10+35x2"],"ladderTail":"35x2","ladderMode":"first","standProductIds":[315],"standZeroTarget":40,"standStock":null,"twizosSince":"2026-08-01","checkDays":90,"standStockRegions":{"AAA":"Олмалик"}}'::jsonb)
                WHERE "Code" = 'twizos-2026q4' AND NOT ("PromosJson" ? 'goals');
                """;

    /// <summary>Срок «лучшего агента дня» (бывш. Incentive5_RouteGoalsV2).</summary>
    public const string IncentiveBestEnd = """
                UPDATE incentive."Programs" SET "PromosJson" = jsonb_set("PromosJson", '{best,end}', '"2026-11-21"'::jsonb)
                WHERE "Code" = 'twizos-2026q4' AND "PromosJson" #>> '{best,end}' = '2026-11-30';
                """;

    /// <summary>Расписания отгрузок дилерам, имена обезличены (бывш. Sales_DealerSchedules).</summary>
    public const string DealerSchedules = """
                INSERT INTO sales."DealerSchedules" ("Id", "Name", "Counterparty", "Slots", "TruckMinKg", "TruckMaxKg", "Car", "IsActive", "SortOrder", "UpdatedAt")
                VALUES
                (gen_random_uuid(), 'Дилер Хоразм', 'Хоразм', ARRAY[2,5,8,11,14,17,20,23]::integer[], NULL, NULL, 'Исузу 9 т', true, 0, '2026-11-25T00:00:00+05:00'),
                (gen_random_uuid(), 'Дилер Шахрисабз', 'Шахрисабз', ARRAY[0,3,6,9,12,15,18,21]::integer[], NULL, NULL, 'Исузу 5 т', true, 1, '2026-11-25T00:00:00+05:00'),
                (gen_random_uuid(), 'Дилер Шахар', 'Ташкент', ARRAY[1,4,7,10,13,16,19,22]::integer[], NULL, NULL, NULL, true, 2, '2026-11-25T00:00:00+05:00'),
                (gen_random_uuid(), 'Дилер ААА', 'AAA', ARRAY[1,7,13,19]::integer[], NULL, NULL, NULL, true, 3, '2026-11-25T00:00:00+05:00'),
                (gen_random_uuid(), 'Дилер Бекобод', 'Бекобод', ARRAY[1,7,13,19]::integer[], NULL, NULL, NULL, true, 4, '2026-11-25T00:00:00+05:00'),
                (gen_random_uuid(), 'Бахтиёр Наманган', 'Наманган', ARRAY[2,8,14,20]::integer[], NULL, NULL, 'Исузу 5 т', true, 5, '2026-11-25T00:00:00+05:00'),
                (gen_random_uuid(), 'Дилер Самарканд', 'Самарканд', ARRAY[1,3,5,7,9,11,13,15,17,19,21,23]::integer[], NULL, NULL, 'Исузу 9 т', true, 6, '2026-11-25T00:00:00+05:00'),
                (gen_random_uuid(), 'Жасур Карши', 'Карши', ARRAY[3,9,15,21]::integer[], NULL, NULL, 'Исузу 9 т', true, 7, '2026-11-25T00:00:00+05:00'),
                (gen_random_uuid(), 'Дилер Жиззах', 'Жиззах', ARRAY[2,8,14,20]::integer[], NULL, NULL, 'Исузу 5 т', true, 8, '2026-11-25T00:00:00+05:00'),
                (gen_random_uuid(), 'Дилер Андижон', 'Андижон', ARRAY[0,6,12,18]::integer[], NULL, NULL, 'Исузу 5 т', true, 9, '2026-11-25T00:00:00+05:00'),
                (gen_random_uuid(), 'Дилер Кукон', 'Коканд', ARRAY[2,5,8,11,14,17,20,23]::integer[], NULL, NULL, 'Исузу 5 т', true, 10, '2026-11-25T00:00:00+05:00'),
                (gen_random_uuid(), 'Кибрай Дилер', 'Кибрай', ARRAY[1,4,7,10,13,16,19,22]::integer[], NULL, NULL, NULL, true, 11, '2026-11-25T00:00:00+05:00'),
                (gen_random_uuid(), 'Дилер Бухоро', 'Бухоро', ARRAY[0,6,12,18]::integer[], NULL, NULL, 'Исузу 9 т', true, 12, '2026-11-25T00:00:00+05:00'),
                (gen_random_uuid(), 'Мурод бозор/Д63', 'Мурод бозор/Д63', ARRAY[0,2,4,6,8,10,12,14,16,18,20,22]::integer[], NULL, NULL, NULL, true, 13, '2026-11-25T00:00:00+05:00'),
                (gen_random_uuid(), 'Муса Нукус', 'Нукус', ARRAY[3,15]::integer[], NULL, NULL, 'Исузу 13 т', true, 14, '2026-11-25T00:00:00+05:00'),
                (gen_random_uuid(), 'Дилер Пискент', 'Пскент', ARRAY[1,7,13,19]::integer[], NULL, NULL, NULL, true, 15, '2026-11-25T00:00:00+05:00'),
                (gen_random_uuid(), 'Низомиддин', 'Низомиддин', ARRAY[1,7,13,19]::integer[], NULL, NULL, NULL, true, 16, '2026-11-25T00:00:00+05:00'),
                (gen_random_uuid(), 'Дилер Фаргона', 'Фаргона', ARRAY[1,4,7,10,13,16,19,22]::integer[], NULL, NULL, 'Исузу 5 т', true, 17, '2026-11-25T00:00:00+05:00'),
                (gen_random_uuid(), 'Дилер Навоий', 'Навои', ARRAY[0,6,12,18]::integer[], NULL, NULL, 'Исузу 9 т', true, 18, '2026-11-25T00:00:00+05:00'),
                (gen_random_uuid(), 'Сирдарё', 'Сырдарья', ARRAY[2,8,14,20]::integer[], NULL, NULL, 'Исузу 5 т', true, 19, '2026-11-25T00:00:00+05:00'),
                (gen_random_uuid(), 'Дилер Термиз', 'Термез', ARRAY[4,10,16,22]::integer[], NULL, NULL, 'Исузу 13 т', true, 20, '2026-11-25T00:00:00+05:00'),
                (gen_random_uuid(), 'Дилер Денов', 'Денов', ARRAY[5,11,17,23]::integer[], NULL, NULL, 'Исузу 8.2 т', true, 21, '2026-11-25T00:00:00+05:00')
                ON CONFLICT ("Counterparty") DO NOTHING;
                """;

    public static async Task ApplyAsync(OneBaseDbContext db)
    {
        // Как migrationBuilder.Sql — текст без подстановок: ExecuteSqlRaw принял бы фигурные скобки JSON за параметры.
        var connection = db.Database.GetDbConnection();
        await connection.OpenAsync();
        try
        {
            foreach (var sql in new[] { IncentiveProgram, IncentiveNovemberPromos, IncentiveRouteGoals, IncentiveBestEnd, DealerSchedules })
            {
                await using var command = connection.CreateCommand();
                command.CommandText = sql;
                await command.ExecuteNonQueryAsync();
            }
        }
        finally
        {
            await connection.CloseAsync();
        }
    }
}
