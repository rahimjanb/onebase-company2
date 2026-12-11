using OneBase.Application.Field;
using OneBase.Application.Recruitment.Hh;
using Xunit;

namespace OneBase.AI.Tests;

/// <summary>Свежесть резюме и статус поиска работы (07.12.2026): кому можно открывать платные контакты HH.</summary>
public class HhResumeFreshnessTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Only_fresh_resumes_of_people_looking_for_a_job_pass()
    {
        var allowed = HhResumeFreshness.DefaultAllowed.ToList();
        Assert.True(HhResumeFreshness.Check(Now.AddDays(-30), "active_search", Now, 60, allowed).Ok); // месяц назад — да
        Assert.True(HhResumeFreshness.Check(Now.AddDays(-60), "looking_for_offers", Now, 60, allowed).Ok); // ровно 2 месяца — ещё да
        Assert.True(HhResumeFreshness.Check(Now.AddDays(-10), null, Now, 60, allowed).Ok); // статус HH не прислал — решает дата

        var stale = HhResumeFreshness.Check(Now.AddDays(-150), "active_search", Now, 60, allowed);
        Assert.Equal((HhResumeFreshness.Stale, 150), (stale.State, stale.AgeDays!.Value));
        Assert.Contains("150 дн. назад", stale.Reason);
        Assert.Contains("не старше 60 дн.", stale.Reason);
        Assert.Equal(HhResumeFreshness.Stale, HhResumeFreshness.Check(Now.AddDays(-61), "active_search", Now, 60, allowed).State);

        // «Не ищет работу» и «вышел на новое место» — нельзя даже со свежим резюме; «предложили, решает» — по настройке.
        var notLooking = HhResumeFreshness.Check(Now.AddDays(-1), "not_looking_for_job", Now, 60, allowed);
        Assert.Equal(HhResumeFreshness.NotLooking, notLooking.State);
        Assert.Contains("«Не ищет работу»", notLooking.Reason);
        Assert.False(HhResumeFreshness.Check(Now.AddDays(-1), "accepted_job_offer", Now, 60, allowed).Ok);
        Assert.True(HhResumeFreshness.Check(Now.AddDays(-1), "has_job_offer", Now, 60, allowed).Ok);
        Assert.False(HhResumeFreshness.Check(Now.AddDays(-1), "has_job_offer", Now, 60, ["active_search"]).Ok);

        // Дата неизвестна — не открываем; будущая дата (часы HH) — свежее.
        Assert.Equal(HhResumeFreshness.NoDate, HhResumeFreshness.Check(null, "active_search", Now, 60, allowed).State);
        Assert.Equal(0, HhResumeFreshness.Check(Now.AddHours(3), "active_search", Now, 60, allowed).AgeDays);
    }

    [Fact]
    public void Settings_keep_only_statuses_of_people_looking_for_a_job()
    {
        Assert.Equal(["active_search", "looking_for_offers", "has_job_offer"], HhResumeFreshness.Parse(null));
        Assert.Equal(["active_search"], HhResumeFreshness.Parse("active_search, junk"));
        Assert.Equal(HhResumeFreshness.DefaultAllowed, HhResumeFreshness.Parse("not_looking_for_job"));
        Assert.Equal("active_search,has_job_offer", HhResumeFreshness.Normalize(["has_job_offer", "active_search"]));
        Assert.Throws<FieldValidationException>(() => HhResumeFreshness.Normalize(["active_search", "accepted_job_offer"]));
        Assert.Throws<FieldValidationException>(() => HhResumeFreshness.Normalize([]));
        Assert.Equal("Не ищет работу", HhResumeFreshness.Label("not_looking_for_job"));
        Assert.Equal("статус не указан", HhResumeFreshness.Label(null));
    }
}
