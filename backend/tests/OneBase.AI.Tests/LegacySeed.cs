using Microsoft.EntityFrameworkCore;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>
/// company2: данные, которые в исходном OneBase вставляли миграции (акция, расписания дилеров, оргструктура). В рабочей базе company2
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

    /// <summary>Штатное расписание коммерческого блока, имена обезличены (бывш. Hr_OrgStructure).</summary>
    public const string HrOrgStructure = @"
INSERT INTO hr.""OrgNodes"" (""Id"", ""ParentId"", ""Kind"", ""Title"", ""Tag"", ""PersonName"", ""Meta"", ""Tone"", ""Positions"", ""Filled"", ""Vacancies"", ""SortOrder"", ""DepartmentId"", ""CreatedAt"") VALUES
('66edf542-12c3-5c09-878b-6e94b702ce3c', NULL, 'director', 'Финансовый директор', NULL, 'Сотрудник 1', NULL, NULL, 0, 0, 0, 10, (SELECT ""Id"" FROM public.""Departments"" WHERE ""Code"" = 'finance'), now()),
('f79bacb7-ea38-5866-a513-d3f80c86ff2c', NULL, 'director', 'Директор маркетинга', NULL, 'Сотрудник 2', NULL, NULL, 0, 0, 0, 20, (SELECT ""Id"" FROM public.""Departments"" WHERE ""Code"" = 'marketing'), now()),
('828fed4d-d4aa-5633-bbeb-d5f06687d3b0', NULL, 'director', 'Коммерческий директор', NULL, 'Сотрудник 3', 'Продажи · аналитика · экспорт', NULL, 0, 0, 0, 30, (SELECT ""Id"" FROM public.""Departments"" WHERE ""Code"" = 'sales'), now()),
('755dc5be-dae9-5358-966f-5d6d5d6fcdcd', NULL, 'director', 'Директор производства', NULL, 'Сотрудник 4', NULL, NULL, 0, 0, 0, 40, (SELECT ""Id"" FROM public.""Departments"" WHERE ""Code"" = 'production'), now()),
('82989a96-4404-58f5-ad42-6f8d4a40a788', NULL, 'director', 'HR-директор', NULL, 'Сотрудник 5', NULL, NULL, 0, 0, 0, 50, (SELECT ""Id"" FROM public.""Departments"" WHERE ""Code"" = 'hr'), now()),
('6377abfd-6df8-59b7-ae2b-ae00325f0eeb', '828fed4d-d4aa-5633-bbeb-d5f06687d3b0', 'head', 'РОП · руководитель отдела продаж', NULL, 'Сотрудник 6', 'сети, логистика, RITM', NULL, 1, 1, 0, 10, NULL, now()),
('5501fc9c-2a34-55c8-b184-3cca98fadbb5', '828fed4d-d4aa-5633-bbeb-d5f06687d3b0', 'role', 'Аналитик-сверщик', NULL, 'Сотрудник 7', 'Скрипт, оплаты, сверка', 'success', 1, 1, 0, 20, NULL, now()),
('1e79ae89-8e34-5896-960c-4da2c61b66f4', '828fed4d-d4aa-5633-bbeb-d5f06687d3b0', 'head', 'РОП экспорта', NULL, 'Сотрудник 8', 'Экспортные продажи', 'violet', 1, 1, 0, 30, NULL, now()),
('80068aab-c4c6-5a99-a820-6a45701466d4', '1e79ae89-8e34-5896-960c-4da2c61b66f4', 'role', 'Менеджер экспорта', NULL, 'Сотрудник 9', NULL, 'violet', 1, 1, 0, 10, NULL, now()),
('f9c7e668-1ed2-57d7-bfc2-f6ba74a78b11', '1e79ae89-8e34-5896-960c-4da2c61b66f4', 'role', 'Менеджер экспорта', NULL, 'Сотрудник 10', NULL, 'violet', 1, 1, 0, 20, NULL, now()),
('0300c686-23d9-548d-a68d-7018ca24d4cc', '6377abfd-6df8-59b7-ae2b-ae00325f0eeb', 'pm', 'PM 1', 'PM1', 'Сотрудник 11', 'Ташкент · Ташобласть · Сырдарья', NULL, 1, 1, 0, 10, NULL, now()),
('7fdd7d3e-e9c1-5873-a1f9-5685e6cde82a', '0300c686-23d9-548d-a68d-7018ca24d4cc', 'region', 'Ташкент город', NULL, 'Сотрудник 12', NULL, NULL, 27, 14, 4, 10, NULL, now()),
('bd1a8022-398d-515a-8094-c6347de33586', '0300c686-23d9-548d-a68d-7018ca24d4cc', 'region', 'Чирчик', NULL, NULL, NULL, NULL, 8, 0, 6, 20, NULL, now()),
('fd8a0844-c7eb-5d46-8d7d-657a7b6d8090', '0300c686-23d9-548d-a68d-7018ca24d4cc', 'region', 'Кибрай', NULL, NULL, NULL, NULL, 1, 1, 0, 30, NULL, now()),
('d34b1ea3-41f8-5f99-9fd9-f7045198987e', '0300c686-23d9-548d-a68d-7018ca24d4cc', 'region', 'Алмалык · Ахангаран · Ангрен', NULL, NULL, NULL, NULL, 7, 2, 3, 40, NULL, now()),
('26b264a1-2620-5bd1-bc99-46bcff268661', '0300c686-23d9-548d-a68d-7018ca24d4cc', 'region', 'Пискент · Бука · Нурафшон', NULL, NULL, NULL, NULL, 4, 1, 2, 50, NULL, now()),
('33db257e-26d0-589b-9ec3-479afca0b98c', '0300c686-23d9-548d-a68d-7018ca24d4cc', 'region', 'Бекабад · Зафар · Ширин', NULL, NULL, NULL, NULL, 4, 3, 1, 60, NULL, now()),
('03060e13-288a-5900-9f6f-69fc45bd7adb', '0300c686-23d9-548d-a68d-7018ca24d4cc', 'region', 'Янгиюль · Зангиота · Назарбек · Килес', NULL, NULL, NULL, NULL, 13, 0, 6, 70, NULL, now()),
('353d3929-8b79-5827-aafe-5734e5c54062', '0300c686-23d9-548d-a68d-7018ca24d4cc', 'region', 'Сырдарья', NULL, 'Сотрудник 13', NULL, NULL, 4, 4, 0, 80, NULL, now()),
('4ced1017-3184-5b58-8a9a-eda53dac3b55', '6377abfd-6df8-59b7-ae2b-ae00325f0eeb', 'pm', 'PM 2', 'PM2', 'Сотрудник 14', 'Долина', NULL, 1, 1, 0, 20, NULL, now()),
('469421b1-6110-5043-9a79-d7606bf973f0', '4ced1017-3184-5b58-8a9a-eda53dac3b55', 'region', 'Коканд', NULL, 'Сотрудник 15', NULL, NULL, 11, 7, 1, 10, NULL, now()),
('257aeb23-2278-5e8b-b5c5-5f4e4f6b5c3b', '4ced1017-3184-5b58-8a9a-eda53dac3b55', 'region', 'Фергана · Маргилан', NULL, 'Сотрудник 16', NULL, NULL, 11, 7, 0, 20, NULL, now()),
('b75a3551-c787-5b77-b8d9-4c694e0edb83', '4ced1017-3184-5b58-8a9a-eda53dac3b55', 'region', 'Наманган', NULL, 'Сотрудник 17', NULL, NULL, 11, 9, 0, 30, NULL, now()),
('caa4a0c6-4dc3-55e1-ab85-9f8824a65108', '4ced1017-3184-5b58-8a9a-eda53dac3b55', 'region', 'Андижан', NULL, 'Сотрудник 18', NULL, NULL, 7, 7, 0, 40, NULL, now()),
('a56ada18-1549-5fda-969e-5f2b8de3fcb3', '6377abfd-6df8-59b7-ae2b-ae00325f0eeb', 'pm', 'PM 3', 'PM3', NULL, 'Юг', NULL, 1, 1, 0, 30, NULL, now()),
('848607f3-1cd7-5049-bee9-98c4a95e8998', 'a56ada18-1549-5fda-969e-5f2b8de3fcb3', 'region', 'Термез', NULL, NULL, NULL, NULL, 13, 9, 2, 10, NULL, now()),
('3bb12a91-3c4b-50f4-87cf-7d75d7767ff1', 'a56ada18-1549-5fda-969e-5f2b8de3fcb3', 'region', 'Денау', NULL, 'Сотрудник 19', NULL, NULL, 9, 7, 0, 20, NULL, now()),
('d7a59c4d-b342-55e0-aa87-15c5882a7653', 'a56ada18-1549-5fda-969e-5f2b8de3fcb3', 'region', 'Карши', NULL, 'Сотрудник 20', NULL, NULL, 8, 6, 0, 30, NULL, now()),
('39f3b9e9-fed6-5b52-9121-5e010beea651', 'a56ada18-1549-5fda-969e-5f2b8de3fcb3', 'region', 'Шахрисабз', NULL, 'Сотрудник 21', NULL, NULL, 7, 5, 0, 40, NULL, now()),
('0a90d9f5-a401-5111-9c8f-b68578e18f7e', 'a56ada18-1549-5fda-969e-5f2b8de3fcb3', 'region', 'Самарканд', NULL, 'Сотрудник 22', NULL, NULL, 18, 14, 0, 50, NULL, now()),
('5d0dc822-3b7d-57d9-bde0-8f2b13ff609a', 'a56ada18-1549-5fda-969e-5f2b8de3fcb3', 'region', 'Джизак', NULL, 'Сотрудник 23', NULL, NULL, 6, 6, 0, 60, NULL, now()),
('3728dc5a-79cd-58b3-a8f0-e8730498d280', '6377abfd-6df8-59b7-ae2b-ae00325f0eeb', 'pm', 'PM 4', 'PM4', 'Сотрудник 24', 'Запад', NULL, 1, 1, 0, 40, NULL, now()),
('302ae2d1-bbea-5710-9f4d-81143bd2969b', '3728dc5a-79cd-58b3-a8f0-e8730498d280', 'region', 'Нукус', NULL, 'Сотрудник 25', NULL, NULL, 9, 5, 2, 10, NULL, now()),
('6fc2f8fb-a420-556e-96da-45e736244e5f', '3728dc5a-79cd-58b3-a8f0-e8730498d280', 'region', 'Хорезм', NULL, 'Сотрудник 26', NULL, NULL, 12, 9, 0, 20, NULL, now()),
('4c1edb05-0f72-5f31-b05b-849795e5def1', '3728dc5a-79cd-58b3-a8f0-e8730498d280', 'region', 'Бухара', NULL, 'Сотрудник 27', NULL, NULL, 12, 9, 0, 30, NULL, now()),
('9c7c3f91-b18f-5af4-985e-f50451574406', '3728dc5a-79cd-58b3-a8f0-e8730498d280', 'region', 'Навои', NULL, 'Сотрудник 28', NULL, NULL, 10, 8, 0, 40, NULL, now()),
('d297d984-958c-5f95-81fd-613462b6336b', '6377abfd-6df8-59b7-ae2b-ae00325f0eeb', 'group', 'Сети и операции', NULL, NULL, 'Прямое подчинение РОП', 'warning', 0, 0, 0, 50, NULL, now()),
('6530dba8-28f6-52f6-857c-bc07a8f03e91', 'd297d984-958c-5f95-81fd-613462b6336b', 'role', 'КАМ — сети', NULL, NULL, 'Корзинка, Макро, Хавас', 'warning', 1, 1, 0, 10, NULL, now()),
('c13f8917-16d4-5571-b039-0e1a26f0aa77', '6530dba8-28f6-52f6-857c-bc07a8f03e91', 'role', 'Мерчендайзеры', NULL, NULL, NULL, 'warning', 4, 0, 4, 10, NULL, now()),
('40ec6dcf-2268-589d-94ca-ce4c9b77940d', 'd297d984-958c-5f95-81fd-613462b6336b', 'role', 'Логист-байер', NULL, 'Сотрудник 29', 'Отгрузка, первичка', 'success', 1, 1, 0, 20, NULL, now()),
('aafda246-43f8-5650-a8f6-19ecb791f022', 'd297d984-958c-5f95-81fd-613462b6336b', 'role', 'Администратор RITM', NULL, 'Сотрудник 30', 'Операторы, акции', 'success', 1, 1, 0, 30, NULL, now());
";

    public static async Task ApplyAsync(OneBaseDbContext db)
    {
        // Как migrationBuilder.Sql — текст без подстановок: ExecuteSqlRaw принял бы фигурные скобки JSON за параметры.
        var connection = db.Database.GetDbConnection();
        await connection.OpenAsync();
        try
        {
            foreach (var sql in new[] { IncentiveProgram, IncentiveNovemberPromos, IncentiveRouteGoals, IncentiveBestEnd, DealerSchedules, HrOrgStructure })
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
