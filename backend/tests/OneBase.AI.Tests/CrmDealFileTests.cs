using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Crm;
using OneBase.Application.Field;
using OneBase.Domain.Identity;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>Подпись формата файла договора: по началу файла, у PDF — в первом килобайте.</summary>
public class CrmDealFileSignatureTests
{
    [Fact]
    public void Signature_is_checked_at_the_start_and_for_pdf_within_the_first_kilobyte()
    {
        byte[][] pdf = ["%PDF"u8.ToArray()];
        Assert.True(CrmService.HasSignature("%PDF-1.7\n"u8, pdf));
        Assert.False(CrmService.HasSignature("\n\n%PDF-1.7"u8, pdf));
        Assert.True(CrmService.HasSignature("\n\n%PDF-1.7"u8, pdf, anywhereInFirstKb: true));
        var late = new byte[2000];
        "%PDF"u8.CopyTo(late.AsSpan(1500));
        Assert.False(CrmService.HasSignature(late, pdf, anywhereInFirstKb: true));
        Assert.False(CrmService.HasSignature("%PD"u8, pdf));
    }
}

/// <summary>
/// Файлы договора сделки на настоящем PostgreSQL (ONEBASE_TEST_POSTGRES, иначе пропускается) с хранилищем в памяти: кто загружает и удаляет,
/// размер до 5 МБ, формат по расширению и содержимому, не больше 10 файлов, удаление вместе со сделкой.
/// </summary>
public class CrmDealFileTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private static readonly byte[] Pdf = "%PDF-1.7\n1 0 obj << /Type /Catalog >> endobj\n%%EOF"u8.ToArray();
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13];
    private static readonly byte[] Docx = [0x50, 0x4B, 0x03, 0x04, 20, 0, 6, 0];

    private static MemoryStream Bytes(byte[] data) => new(data);

    [PostgresFact]
    public async Task Manager_attaches_contract_files_others_only_download_and_files_go_away_with_the_deal()
    {
        fixture.Clock.Now = new DateTimeOffset(2026, 12, 23, 5, 0, 0, TimeSpan.Zero);
        var s = Guid.NewGuid().ToString("N")[..6];
        User Person(string login, string name) => new() { Login = $"{login}-{s}", FullName = $"{name} {s}" };
        var (head, anna, boris) = (Person("df-head", "Руководитель"), Person("df-anna", "Анна"), Person("df-boris", "Борис"));
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        db.Users.AddRange(head, anna, boris);
        await db.SaveChangesAsync();
        var crm = scope.ServiceProvider.GetRequiredService<CrmService>();
        CrmContext Head = new(head.Id, true), Anna = new(anna.Id, false), Boris = new(boris.Id, false);
        await crm.SeedDefaultsAsync(Head, default);
        var storage = new MemoryStorage();

        var client = await crm.CreateClientAsync(Anna, new CrmClientInput($"Колбасный цех {s}", null, null, null, null, null, null, null, null, null, null, null, null,
            null, null, null), default);
        var deal = await crm.CreateDealAsync(Anna, new CrmDealInput(client, "Шприц-наполнитель", null, null, "Contract", null, 48_000, "EUR", null, null, null, null,
            null, null, null, null, null, null, null, null, null), default);

        // Менеджер сделки прикрепляет договор: тип — по расширению, в карточке — кто загрузил, размер — по содержимому.
        var contract = await crm.AddDealFileAsync(Anna, deal, "C:\\Сканы\\Договор № 15.pdf", Bytes(Pdf), storage, default);
        var files = await crm.DealFilesAsync(deal, default);
        var row = Assert.Single(files);
        Assert.Equal((contract, "Договор № 15.pdf", (long)Pdf.Length, anna.FullName), (row.Id, row.FileName, row.SizeBytes, row.UploadedBy));
        var download = await crm.DealFileAsync(contract, default);
        Assert.Equal("application/pdf", download.ContentType);
        using (var copy = new MemoryStream())
        {
            await storage.DownloadAsync(download.ObjectKey, copy);
            Assert.Equal(Pdf, copy.ToArray());
        }

        // Чужой менеджер видит и скачивает, но не загружает и не удаляет; руководитель продаж — может.
        Assert.Single(await crm.DealFilesAsync(deal, default));
        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.AddDealFileAsync(Boris, deal, "Договор.pdf", Bytes(Pdf), storage, default));
        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.DeleteDealFileAsync(Boris, contract, storage, default));
        await crm.AddDealFileAsync(Head, deal, "Приложение 1.docx", Bytes(Docx), storage, default);

        // Размер — до 5 МБ, пустой файл не принимается; формат — PDF, Word, JPG, PNG, и содержимое должно ему соответствовать.
        var big = new byte[CrmService.MaxDealFileBytes + 1];
        Pdf.CopyTo(big, 0);
        var tooBig = await Assert.ThrowsAsync<FieldValidationException>(() => crm.AddDealFileAsync(Anna, deal, "Скан.pdf", Bytes(big), storage, default));
        Assert.Contains("5 МБ", tooBig.Message);
        var exact = new byte[CrmService.MaxDealFileBytes];
        Pdf.CopyTo(exact, 0);
        await crm.AddDealFileAsync(Anna, deal, "Скан ровно 5 МБ.pdf", Bytes(exact), storage, default);
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.AddDealFileAsync(Anna, deal, "Пустой.pdf", Bytes([]), storage, default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.AddDealFileAsync(Anna, deal, "setup.exe", Bytes(Pdf), storage, default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.AddDealFileAsync(Anna, deal, "Договор.xlsx", Bytes(Docx), storage, default));
        var renamed = await Assert.ThrowsAsync<FieldValidationException>(() => crm.AddDealFileAsync(Anna, deal, "Договор.pdf", Bytes(Png), storage, default));
        Assert.Contains("PDF", renamed.Message);
        await crm.AddDealFileAsync(Anna, deal, "Подписи.PNG", Bytes(Png), storage, default);
        Assert.Equal(4, (await crm.DealFilesAsync(deal, default)).Count);

        // Не больше 10 файлов у сделки.
        for (var i = 0; i < CrmService.MaxDealFiles - 4; i++)
        {
            await crm.AddDealFileAsync(Anna, deal, $"Допсоглашение {i + 1}.pdf", Bytes(Pdf), storage, default);
        }

        await Assert.ThrowsAsync<FieldValidationException>(() => crm.AddDealFileAsync(Anna, deal, "Лишний.pdf", Bytes(Pdf), storage, default));

        // Удаление — запись, объект в хранилище и запись в аудите.
        await crm.DeleteDealFileAsync(Anna, contract, storage, default);
        Assert.DoesNotContain(await crm.DealFilesAsync(deal, default), f => f.Id == contract);
        Assert.DoesNotContain(download.ObjectKey, await storage.ListKeysAsync().ToListAsync());
        await Assert.ThrowsAsync<FieldNotFoundException>(() => crm.DealFileAsync(contract, default));

        // Сделку удаляет руководитель — уходят и все её файлы, из базы и из хранилища.
        await crm.DeleteDealWithFilesAsync(Head, deal, storage, default);
        Assert.Empty(await storage.ListKeysAsync().ToListAsync());
        await Assert.ThrowsAsync<FieldNotFoundException>(() => crm.DealFilesAsync(deal, default));

        using var check = fixture.Services.CreateScope();
        var checkDb = check.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        Assert.False(await checkDb.CrmDealFiles.AnyAsync(f => f.DealId == deal));
        Assert.True(await checkDb.AuditLogs.AnyAsync(a => a.Action == "crm.deal.file.add" && a.EntityId == deal.ToString() && a.ActorId == anna.Id.ToString()));
        Assert.True(await checkDb.AuditLogs.AnyAsync(a => a.Action == "crm.deal.file.delete" && a.EntityId == deal.ToString()));
    }
}
