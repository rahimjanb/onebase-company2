using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Procurement;
using OneBase.Domain.Crm;

namespace OneBase.Application.Crm;

/// <summary>
/// Каталог запчастей завода (отдельная таблица): модели, детали по артикулу и применяемость «модель → узел → позиция → деталь, сколько на
/// машину». 40 тыс. строк — без сопоставлений по строкам: модель узнаётся по производителю и названию, деталь — по производителю и
/// артикулу, строка применяемости — по модели, узлу, позиции, детали и номеру повтора. Чего в файле больше нет — остаётся, в отчёт.
/// </summary>
internal sealed partial class SheetsImportSession
{
    public const string CatalogSheet = "Каталог запчастей";

    public async Task ReadCatalogAsync(ReportDocument doc, CancellationToken ct)
    {
        var modelSection = Open("catalog-models", "Модели оборудования", CatalogSheet);
        var partSection = Open("catalog-parts", "Детали (артикулы завода)", CatalogSheet);
        var usageSection = Open("catalog-usages", "Применяемость: деталь в модели, узле и позиции", CatalogSheet);
        if (SheetGrid.Find(doc, CatalogSheet, "Производитель") is not { HeaderRow: > 0 } g)
        {
            Errors.Add(new SheetsImportIssue(CatalogSheet, 0, $"Нет листа «{CatalogSheet}» со столбцом «Производитель» — каталог не загружен."));
            return;
        }

        int maker = g.Col("Производитель"), model = g.Col("Модель"), node = g.Col("Узел"), position = g.Col("Поз"), article = g.Col("Артикул"),
            name = g.Col("Наименование"), nameRu = g.Col("Наименование по-русски"), qty = g.Col("Кол-во на машину"), type = g.Col("Тип детали"),
            source = g.Col("Источник"), comment = g.Col("Комментарий");
        if (article < 0 || model < 0)
        {
            Errors.Add(new SheetsImportIssue(CatalogSheet, g.HeaderRow, "Нет столбцов «Модель» и «Артикул завода» — каталог не загружен."));
            return;
        }

        var models = (await db.CrmCatalogModels.ToListAsync(ct)).ToDictionary(m => (m.ManufacturerId, TableImport.Norm(m.Model)));
        var parts = (await db.CrmCatalogParts.ToListAsync(ct)).ToDictionary(p => (p.ManufacturerId, p.ArticleKey));
        var usages = (await db.CrmCatalogUsages.ToListAsync(ct)).ToDictionary(u => (u.ModelId, u.Node, u.Position, u.PartId, u.Seq));
        var seenModels = new HashSet<Guid>();
        var seenParts = new HashSet<Guid>();
        var seenUsages = new HashSet<Guid>();
        var seq = new Dictionary<(Guid, string, string, Guid), int>();
        foreach (var row in g.DataRows())
        {
            var modelText = Text(g.Cell(row, model), 200);
            var articleText = Text(g.Cell(row, article), 100);
            if (modelText is null && articleText is null)
            {
                continue;
            }

            usageSection.Rows++;
            var key = ArticleKey(articleText);
            if (modelText is null || key.Length == 0)
            {
                usageSection.Skipped++;
                Errors.Add(new SheetsImportIssue(g.Name, row, modelText is null ? $"Деталь {articleText}: не указана модель — строка пропущена." : $"Модель {modelText}: нет артикула — строка пропущена."));
                continue;
            }

            var makerId = Dict(CrmDictionaryKind.Manufacturer, g.Cell(row, maker));
            if (!models.TryGetValue((makerId, TableImport.Norm(modelText)), out var m))
            {
                m = new CrmCatalogModel { ManufacturerId = makerId, Model = modelText };
                models[(makerId, TableImport.Norm(modelText))] = m;
                if (apply)
                {
                    db.CrmCatalogModels.Add(m);
                }

                modelSection.Rows++;
                modelSection.New++;
                seenModels.Add(m.Id);
            }
            else if (seenModels.Add(m.Id))
            {
                modelSection.Rows++;
                modelSection.Same++;
            }

            var partName = Text(g.Cell(row, name), 500);
            var partRu = Text(g.Cell(row, nameRu), 500);
            var partType = Text(g.Cell(row, type), 100);
            if (!parts.TryGetValue((makerId, key), out var p))
            {
                p = new CrmCatalogPart { ManufacturerId = makerId, Article = articleText!, ArticleKey = key, Name = partName, NameRu = partRu, PartType = partType };
                parts[(makerId, key)] = p;
                if (apply)
                {
                    db.CrmCatalogParts.Add(p);
                }

                partSection.Rows++;
                partSection.New++;
                seenParts.Add(p.Id);
            }
            else if (seenParts.Add(p.Id))
            {
                partSection.Rows++;
                // Деталь уже есть: дополняются пустые поля, ничего не перезаписывается (у одного артикула в разных моделях бывают разные названия).
                if ((p.Name is null && partName is not null) || (p.NameRu is null && partRu is not null) || (p.PartType is null && partType is not null))
                {
                    partSection.Changed++;
                    if (apply)
                    {
                        p.Name ??= partName;
                        p.NameRu ??= partRu;
                        p.PartType ??= partType;
                        p.UpdatedAt = now;
                    }
                }
                else
                {
                    partSection.Same++;
                }
            }

            var nodeText = Text(g.Cell(row, node), 300) ?? "";
            var positionText = Text(g.Cell(row, position), 50) ?? "";
            var n = seq[(m.Id, nodeText, positionText, p.Id)] = seq.GetValueOrDefault((m.Id, nodeText, positionText, p.Id)) + 1;
            var quantity = Number(g.Cell(row, qty));
            var sourceText = Text(g.Cell(row, source), 500);
            var commentText = Text(g.Cell(row, comment), 2000);
            if (usages.TryGetValue((m.Id, nodeText, positionText, p.Id, n), out var u))
            {
                seenUsages.Add(u.Id);
                if (u.Quantity == quantity && u.Name == partName && u.NameRu == partRu && u.PartType == partType && u.Source == sourceText && u.Comment == commentText)
                {
                    usageSection.Same++;
                    continue;
                }

                usageSection.Changed++;
                if (apply)
                {
                    (u.Quantity, u.Name, u.NameRu, u.PartType, u.Source, u.Comment, u.UpdatedAt) = (quantity, partName, partRu, partType, sourceText, commentText, now);
                }

                continue;
            }

            usageSection.New++;
            if (n > 1)
            {
                Notes.Add(new SheetsImportIssue(g.Name, row, $"{modelText}, узел «{nodeText}»{(positionText.Length > 0 ? $", поз. {positionText}" : "")}: деталь {articleText} в узле повторяется — перенесена отдельной строкой ({n}-я)."));
            }

            if (apply)
            {
                db.CrmCatalogUsages.Add(new CrmCatalogUsage
                {
                    ModelId = m.Id, PartId = p.Id, Node = nodeText, Position = positionText, Seq = n, Quantity = quantity, Name = partName, NameRu = partRu,
                    PartType = partType, Source = sourceText, Comment = commentText,
                });
            }
        }

        ProductsFound = seenParts.Count;
        foreach (var group in usages.Values.Where(x => seenModels.Contains(x.ModelId) && !seenUsages.Contains(x.Id)).GroupBy(x => x.ModelId))
        {
            var title = models.Values.First(x => x.Id == group.Key).Model;
            Missing.Add(new SheetsImportIssue(g.Name, 0, $"{title}: {group.Count()} строк применяемости есть в OneBase, но нет в файле — оставлены, проверьте."));
        }
    }

    /// <summary>Артикул для сопоставления: заглавными, только буквы и цифры («8PK-000 92» → «8PK00092»).</summary>
    public static string ArticleKey(string? article) => new((article ?? "").ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());
}
