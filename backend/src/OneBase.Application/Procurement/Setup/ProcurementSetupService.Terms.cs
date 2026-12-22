using Microsoft.EntityFrameworkCore;
using OneBase.Application.Field;
using OneBase.Domain.Procurement;

namespace OneBase.Application.Procurement.Setup;

/// <summary>Шаблоны условий оплаты, условия клиентов и поставщиков в закупках.</summary>
public sealed partial class ProcurementSetupService
{
    // ---------- Шаблоны условий оплаты ----------

    public async Task<List<ProcurementTermRow>> TermsAsync(ProcurementSetupContext ctx, bool archived, CancellationToken ct)
    {
        NeedRead(ctx);
        var terms = await db.ProcurementPaymentTerms.AsNoTracking().Include(t => t.Parts).Where(t => archived || t.IsActive)
            .OrderBy(t => t.Party).ThenBy(t => t.Name).ToListAsync(ct);
        var ids = terms.Select(t => t.Id).ToList();
        var uses = new Dictionary<Guid, int>();
        void Count(IEnumerable<Guid?> refs)
        {
            foreach (var id in refs.OfType<Guid>())
            {
                uses[id] = uses.GetValueOrDefault(id) + 1;
            }
        }

        var types = await db.ProcurementTypes.Select(t => new { t.SupplierTermId, t.ClientTermId, t.WarrantyClientTermId }).ToListAsync(ct);
        Count(types.SelectMany(t => new[] { t.SupplierTermId, t.ClientTermId, t.WarrantyClientTermId }));
        Count(await db.ProcurementSuppliers.Where(s => s.PaymentTermId != null && ids.Contains(s.PaymentTermId.Value)).Select(s => s.PaymentTermId).ToListAsync(ct));
        Count(await db.ProcurementClientTerms.Where(c => c.PaymentTermId != null && ids.Contains(c.PaymentTermId.Value)).Select(c => c.PaymentTermId).ToListAsync(ct));
        return terms.Select(t =>
        {
            var input = ToInput(t);
            return new ProcurementTermRow(t.Id, t.Name, t.Party.ToString(), t.Currency, t.DayKind.ToString(), t.Individual, t.IsActive, t.Note, input.Parts!,
                ProcurementSetupRules.TermSummary(input), uses.GetValueOrDefault(t.Id), t.UpdatedAt ?? t.CreatedAt, t.Version);
        }).ToList();
    }

    public Task<Guid> CreateTermAsync(ProcurementSetupContext ctx, ProcurementTermInput input, CancellationToken ct)
    {
        NeedTerms(ctx);
        return CreateTermCoreAsync(ctx.UserId, input, null, ct);
    }

    private async Task<Guid> CreateTermCoreAsync(Guid actor, ProcurementTermInput input, string? comment, CancellationToken ct)
    {
        input = Normalize(input);
        Fail(ProcurementSetupRules.TermError(input));
        await CheckTermNameAsync(input, null, ct);
        var term = new ProcurementPaymentTerm { Name = input.Name, CreatedById = actor };
        Apply(term, input);
        db.ProcurementPaymentTerms.Add(term);
        AddParts(term.Id, input);
        Journal(TermEntity, term.Id, "created", term.Name, null, input, actor, comment);
        await db.SaveChangesAsync(ct);
        return term.Id;
    }

    public Task UpdateTermAsync(ProcurementSetupContext ctx, Guid id, ProcurementTermInput input, CancellationToken ct)
    {
        NeedTerms(ctx);
        return UpdateTermCoreAsync(ctx.UserId, id, input, "updated", true, ct);
    }

    /// <summary>
    /// Правка шаблона меняет условия только для новых закупок: начатые хранят снимок условий. Сторону (поставщик или клиент) у шаблона,
    /// который уже выбран у типов, поставщиков или клиентов, сменить нельзя.
    /// </summary>
    private async Task UpdateTermCoreAsync(Guid actor, Guid id, ProcurementTermInput input, string action, bool check, CancellationToken ct)
    {
        var term = await db.ProcurementPaymentTerms.Include(t => t.Parts).FirstOrDefaultAsync(t => t.Id == id, ct)
            ?? throw new FieldNotFoundException("Условия оплаты не найдены.");
        if (check)
        {
            Seen(input.Version, term.Version);
        }

        input = Normalize(input);
        Fail(ProcurementSetupRules.TermError(input));
        await CheckTermNameAsync(input, id, ct);
        if (input.Party != term.Party.ToString() && await TermUsedAsync(id, ct))
        {
            throw new FieldValidationException("Условия уже выбраны у типов, поставщиков или клиентов — сторону менять нельзя. Создайте новые.");
        }

        var before = ToInput(term);
        Apply(term, input);
        term.UpdatedAt = DateTimeOffset.UtcNow;
        term.UpdatedById = actor;
        db.ProcurementPaymentTermParts.RemoveRange(term.Parts);
        AddParts(term.Id, input);
        Journal(TermEntity, id, action, term.Name, before, input, actor);
        await db.SaveChangesAsync(ct);
    }

    public Task ArchiveTermAsync(ProcurementSetupContext ctx, Guid id, bool archived, CancellationToken ct)
    {
        NeedTerms(ctx);
        return ArchiveTermCoreAsync(ctx.UserId, id, archived, ct);
    }

    /// <summary>Архив: шаблон больше не предлагается; там, где уже выбран, остаётся до замены.</summary>
    private async Task ArchiveTermCoreAsync(Guid actor, Guid id, bool archived, CancellationToken ct)
    {
        var term = await db.ProcurementPaymentTerms.FirstOrDefaultAsync(t => t.Id == id, ct) ?? throw new FieldNotFoundException("Условия оплаты не найдены.");
        if (term.IsActive != archived)
        {
            return;
        }

        term.IsActive = !archived;
        term.UpdatedAt = DateTimeOffset.UtcNow;
        term.UpdatedById = actor;
        Journal(TermEntity, id, archived ? "archived" : "unarchived", term.Name, null, null, actor);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Удаление — только невыбранного шаблона (иначе — в архив). Из журнала его можно создать заново.</summary>
    public async Task DeleteTermAsync(ProcurementSetupContext ctx, Guid id, CancellationToken ct)
    {
        NeedTerms(ctx);
        var term = await db.ProcurementPaymentTerms.Include(t => t.Parts).FirstOrDefaultAsync(t => t.Id == id, ct)
            ?? throw new FieldNotFoundException("Условия оплаты не найдены.");
        if (await TermUsedAsync(id, ct))
        {
            throw new FieldValidationException("Условия выбраны у типов, поставщиков или клиентов — переведите их в архив.");
        }

        db.ProcurementPaymentTerms.Remove(term);
        Journal(TermEntity, id, "deleted", term.Name, ToInput(term), null, ctx.UserId);
        await db.SaveChangesAsync(ct);
    }

    private async Task<bool> TermUsedAsync(Guid id, CancellationToken ct) =>
        await db.ProcurementTypes.AnyAsync(t => t.SupplierTermId == id || t.ClientTermId == id || t.WarrantyClientTermId == id, ct)
        || await db.ProcurementSuppliers.AnyAsync(s => s.PaymentTermId == id, ct)
        || await db.ProcurementClientTerms.AnyAsync(c => c.PaymentTermId == id, ct);

    private async Task CheckTermNameAsync(ProcurementTermInput input, Guid? id, CancellationToken ct)
    {
        var party = Enum.Parse<ProcurementTermParty>(input.Party);
        var name = input.Name.ToLower();
        if (await db.ProcurementPaymentTerms.AnyAsync(t => t.Id != id && t.Party == party && t.Name.ToLower() == name, ct))
        {
            throw new FieldValidationException("Условия с таким названием уже есть.");
        }
    }

    private static ProcurementTermInput Normalize(ProcurementTermInput input) => input with
    {
        Name = input.Name?.Trim() ?? "",
        Currency = Clean(input.Currency)?.ToUpperInvariant(),
        Note = Clean(input.Note),
        Parts = (input.Parts ?? []).Select(p => p with { Note = Clean(p.Note) }).ToList(),
    };

    private static void Apply(ProcurementPaymentTerm term, ProcurementTermInput input)
    {
        term.Name = input.Name;
        term.Party = Enum.Parse<ProcurementTermParty>(input.Party);
        term.Currency = input.Currency;
        term.DayKind = Enum.Parse<ProcurementDayKind>(input.DayKind);
        term.Individual = input.Individual;
        term.Note = input.Note;
    }

    /// <summary>Части добавляются явно (у новой строки ключ уже задан — через навигацию EF приняла бы её за существующую).</summary>
    private void AddParts(Guid termId, ProcurementTermInput input)
    {
        var parts = input.Parts ?? [];
        for (var i = 0; i < parts.Count; i++)
        {
            db.ProcurementPaymentTermParts.Add(new ProcurementPaymentTermPart
            {
                TermId = termId,
                SortOrder = i,
                Percent = parts[i].Percent,
                Amount = parts[i].Amount,
                Base = Enum.Parse<ProcurementPaymentBase>(parts[i].Base),
                OffsetDays = parts[i].OffsetDays,
                Note = parts[i].Note,
            });
        }
    }

    private static ProcurementTermInput ToInput(ProcurementPaymentTerm t) => new(t.Name, t.Party.ToString(), t.Currency, t.DayKind.ToString(), t.Individual,
        t.Note, t.Parts.OrderBy(p => p.SortOrder).Select(p => new ProcurementTermPartInput(p.Percent, p.Amount, p.Base.ToString(), p.OffsetDays, p.Note)).ToList());

    // ---------- Условия клиента ----------

    private static readonly ProcurementClientTermsInput NoClientTerms = new(null, null, false, true, null, null, false, null, null);

    /// <summary>Клиенты, у которых заданы свои условия в закупках.</summary>
    public async Task<List<ProcurementClientTermsView>> ClientTermsListAsync(ProcurementSetupContext ctx, CancellationToken ct)
    {
        NeedRead(ctx);
        var rows = await (from t in db.ProcurementClientTerms.AsNoTracking()
                          join c in db.CrmClients on t.ClientId equals c.Id
                          orderby c.Name
                          select new { Terms = t, c.Name, c.PaymentTermDays }).ToListAsync(ct);
        return rows.Select(r => new ProcurementClientTermsView(r.Terms.ClientId, r.Name, r.PaymentTermDays, true, ToInput(r.Terms), r.Terms.UpdatedAt,
            r.Terms.Version)).ToList();
    }

    public async Task<ProcurementClientTermsView> ClientTermsAsync(ProcurementSetupContext ctx, Guid clientId, CancellationToken ct)
    {
        NeedRead(ctx);
        var client = await db.CrmClients.AsNoTracking().Where(c => c.Id == clientId).Select(c => new { c.Name, c.PaymentTermDays }).FirstOrDefaultAsync(ct)
            ?? throw new FieldNotFoundException("Клиент не найден.");
        var terms = await db.ProcurementClientTerms.AsNoTracking().FirstOrDefaultAsync(t => t.ClientId == clientId, ct);
        return new ProcurementClientTermsView(clientId, client.Name, client.PaymentTermDays, terms is not null, terms is null ? NoClientTerms : ToInput(terms),
            terms?.UpdatedAt, terms?.Version ?? 0);
    }

    public Task SaveClientTermsAsync(ProcurementSetupContext ctx, Guid clientId, ProcurementClientTermsInput input, CancellationToken ct)
    {
        NeedTerms(ctx);
        return SaveClientTermsCoreAsync(ctx.UserId, clientId, input, "updated", true, ct);
    }

    /// <summary>Сохранить условия клиента (первое сохранение создаёт их; Version тогда пустая).</summary>
    private async Task SaveClientTermsCoreAsync(Guid actor, Guid clientId, ProcurementClientTermsInput input, string action, bool check, CancellationToken ct)
    {
        var name = await db.CrmClients.Where(c => c.Id == clientId).Select(c => c.Name).FirstOrDefaultAsync(ct)
            ?? throw new FieldNotFoundException("Клиент не найден.");
        input = input with { Note = Clean(input.Note), PrepaymentPercent = input.RequirePrepayment == true ? input.PrepaymentPercent : null };
        Fail(ProcurementSetupRules.ClientTermsError(input));
        var terms = await db.ProcurementClientTerms.FirstOrDefaultAsync(t => t.ClientId == clientId, ct);
        if (check)
        {
            if (terms is null && input.Version is not null)
            {
                throw new FieldConflictException("Условия клиента уже удалили — обновите страницу.");
            }

            if (terms is not null && input.Version is null)
            {
                throw new FieldConflictException("Условия клиента уже задали одновременно с вами — обновите страницу.");
            }

            if (terms is not null)
            {
                Seen(input.Version, terms.Version);
            }
        }

        await CheckTermAsync(input.PaymentTermId, terms?.PaymentTermId, ProcurementTermParty.Client, ct);
        var before = terms is null ? null : ToInput(terms);
        if (terms is null)
        {
            terms = new ProcurementClientTerms { ClientId = clientId };
            db.ProcurementClientTerms.Add(terms);
        }

        terms.RequirePrepayment = input.RequirePrepayment;
        terms.PrepaymentPercent = input.PrepaymentPercent;
        terms.AllowWithoutPrepayment = input.AllowWithoutPrepayment;
        terms.WarrantyWithoutPrepayment = input.WarrantyWithoutPrepayment;
        terms.MinOrderAmount = input.MinOrderAmount;
        terms.DebtLimit = input.DebtLimit;
        terms.Overrides = input.Overrides;
        terms.PaymentTermId = input.PaymentTermId;
        terms.Note = input.Note;
        terms.UpdatedAt = DateTimeOffset.UtcNow;
        terms.UpdatedById = actor;
        Journal(ClientEntity, clientId, before is null && action == "updated" ? "created" : action, name, before, ToInput(terms), actor);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Убрать свои условия клиента: дальше действуют условия типа закупки. Из журнала их можно вернуть.</summary>
    public async Task DeleteClientTermsAsync(ProcurementSetupContext ctx, Guid clientId, uint? version, CancellationToken ct)
    {
        NeedTerms(ctx);
        var terms = await db.ProcurementClientTerms.FirstOrDefaultAsync(t => t.ClientId == clientId, ct) ?? throw new FieldNotFoundException("У клиента нет своих условий.");
        Seen(version, terms.Version);
        var name = await db.CrmClients.Where(c => c.Id == clientId).Select(c => c.Name).FirstOrDefaultAsync(ct);
        db.ProcurementClientTerms.Remove(terms);
        Journal(ClientEntity, clientId, "deleted", name, ToInput(terms), null, ctx.UserId);
        await db.SaveChangesAsync(ct);
    }

    private static ProcurementClientTermsInput ToInput(ProcurementClientTerms t) => new(t.RequirePrepayment, t.PrepaymentPercent, t.AllowWithoutPrepayment,
        t.WarrantyWithoutPrepayment, t.MinOrderAmount, t.DebtLimit, t.Overrides, t.PaymentTermId, t.Note);

    // ---------- Условия поставщика ----------

    public async Task<ProcurementSupplierTermsView> SupplierTermsAsync(ProcurementSetupContext ctx, Guid supplierId, CancellationToken ct)
    {
        NeedRead(ctx);
        var s = await db.ProcurementSuppliers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == supplierId, ct) ?? throw new FieldNotFoundException("Поставщик не найден.");
        return new ProcurementSupplierTermsView(s.Id, s.Name, s.PaymentTerms, ToInput(s), s.UpdatedAt);
    }

    public Task SaveSupplierTermsAsync(ProcurementSetupContext ctx, Guid supplierId, ProcurementSupplierTermsInput input, CancellationToken ct)
    {
        NeedTerms(ctx);
        return SaveSupplierTermsCoreAsync(ctx.UserId, supplierId, input, "updated", true, ct);
    }

    private async Task SaveSupplierTermsCoreAsync(Guid actor, Guid supplierId, ProcurementSupplierTermsInput input, string action, bool check, CancellationToken ct)
    {
        var s = await db.ProcurementSuppliers.FirstOrDefaultAsync(x => x.Id == supplierId, ct) ?? throw new FieldNotFoundException("Поставщик не найден.");
        if (check)
        {
            SeenAt(input.Seen, s.UpdatedAt);
        }

        input = input with
        {
            Currency = Clean(input.Currency)?.ToUpperInvariant(),
            DeliveryTerms = Clean(input.DeliveryTerms),
            Agreements = Clean(input.Agreements),
        };
        Fail(ProcurementSetupRules.SupplierTermsError(input));
        await CheckTermAsync(input.PaymentTermId, s.PaymentTermId, ProcurementTermParty.Supplier, ct);
        if (input.ManagerId is { } manager && manager != s.ManagerId && !await db.Users.AnyAsync(u => u.Id == manager && u.IsActive, ct))
        {
            throw new FieldValidationException("Менеджер не найден или отключён — выберите другого.");
        }

        var before = ToInput(s);
        s.PaymentTermId = input.PaymentTermId;
        s.Currency = input.Currency;
        s.MinOrderAmount = input.MinOrderAmount;
        s.DeliveryTerms = input.DeliveryTerms;
        s.ManagerId = input.ManagerId;
        s.Agreements = input.Agreements;
        s.UpdatedAt = DateTimeOffset.UtcNow;
        Journal(SupplierEntity, supplierId, action, s.Name, before, ToInput(s), actor);
        await db.SaveChangesAsync(ct);
    }

    private static ProcurementSupplierTermsInput ToInput(ProcurementSupplier s) =>
        new(s.PaymentTermId, s.Currency, s.MinOrderAmount, s.DeliveryTerms, s.ManagerId, s.Agreements);
}
