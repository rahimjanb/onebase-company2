using OneBase.Application.Recruitment;
using Xunit;

namespace OneBase.AI.Tests;

/// <summary>
/// Распознавание намерений кандидата без модели (CandidateIntents): обязательные фразы задачи на русском и узбекском (латиница и кириллица),
/// опечатки, отрицания, двойное отрицание, вопрос, смена канала и время (не запрет связи), сарказм (правила молчат — решает модель),
/// короткие «не нужно» по контексту, составные сообщения, дата «напишите через месяц».
/// </summary>
public class CandidateIntentRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 2);
    private static readonly IntentContext Plain = new(Today);

    private static IntentDetection Detect(string text, IntentContext? context = null) => CandidateIntents.Detect(text, context ?? Plain);

    [Theory]
    // Обязательные фразы задачи.
    [InlineData("Не интересно.", CandidateIntent.NotInterested)]
    [InlineData("Не пишите мне.", CandidateIntent.DoNotContact)]
    [InlineData("Больше не звоните и не пишите.", CandidateIntent.DoNotContact)]
    [InlineData("Я уже нашёл работу.", CandidateIntent.FoundAnotherJob)]
    [InlineData("Менга бошқа ёзманг.", CandidateIntent.DoNotContact)]
    [InlineData("Илтимос, безовта қилманг.", CandidateIntent.DoNotContact)]
    [InlineData("Мен бошқа иш топдим.", CandidateIntent.FoundAnotherJob)]
    [InlineData("Суҳбатга боролмайман.", CandidateIntent.InterviewDeclined)]
    [InlineData("Кейинроқ ёзинг.", CandidateIntent.PausedByCandidate)]
    // Узбекский латиницей, апострофы разного вида, без апострофов.
    [InlineData("Menga boshqa yozmang", CandidateIntent.DoNotContact)]
    [InlineData("iltimos bezovta qilmang", CandidateIntent.DoNotContact)]
    [InlineData("Men boshqa ish topdim", CandidateIntent.FoundAnotherJob)]
    [InlineData("Qiziq emas", CandidateIntent.NotInterested)]
    [InlineData("qiziqmayman rahmat", CandidateIntent.NotInterested)]
    [InlineData("suhbatga borolmayman", CandidateIntent.InterviewDeclined)]
    [InlineData("keyinroq yozing", CandidateIntent.PausedByCandidate)]
    [InlineData("Maosh to‘g‘ri kelmaydi", CandidateIntent.SalaryMismatch)]
    [InlineData("oylik kam ekan", CandidateIntent.SalaryMismatch)]
    [InlineData("ishga kirdim allaqachon", CandidateIntent.FoundAnotherJob)]
    // Русский: разговорное, опечатки, растянутые буквы.
    [InlineData("не пешите мне больше", CandidateIntent.DoNotContact)]
    [InlineData("Не беспокойте пожалуйста", CandidateIntent.DoNotContact)]
    [InlineData("Перестаньте мне писать!!!", CandidateIntent.DoNotContact)]
    [InlineData("Удалите мой номер из базы", CandidateIntent.DoNotContact)]
    [InlineData("Больше не связывайтесь со мной", CandidateIntent.DoNotContact)]
    [InlineData("мне не интиресно", CandidateIntent.NotInterested)]
    [InlineData("нееет, неинтересно", CandidateIntent.NotInterested)]
    [InlineData("Спасибо, я уже устроился", CandidateIntent.FoundAnotherJob)]
    [InlineData("Мне не подходит зарплата", CandidateIntent.SalaryMismatch)]
    [InlineData("зарплата маленькая", CandidateIntent.SalaryMismatch)]
    [InlineData("Не хочу проходить собеседование", CandidateIntent.InterviewDeclined)]
    [InlineData("Отказываюсь от собеседования", CandidateIntent.InterviewDeclined)]
    [InlineData("Напишите через месяц", CandidateIntent.PausedByCandidate)]
    [InlineData("свяжитесь позже, сейчас занят", CandidateIntent.PausedByCandidate)]
    [InlineData("Передумал, снимаю свою кандидатуру", CandidateIntent.CandidateWithdrew)]
    public void Explicit_phrases_are_recognized_in_russian_and_uzbek(string text, CandidateIntent expected)
    {
        var d = Detect(text);
        Assert.Equal(expected, d.Intent);
        Assert.False(d.NeedsContext, $"«{text}»: {d.Confidence}");
        Assert.True(d.Confidence >= 0.8, $"«{text}»: {d.Confidence}");
    }

    [Theory]
    [InlineData("Не пишите мне.")]
    [InlineData("Менга бошқа ёзманг.")]
    [InlineData("Илтимос, безовта қилманг.")]
    [InlineData("Больше не звоните и не пишите.")]
    public void Direct_requests_to_stop_are_explicit_enough_to_block_without_the_model(string text) =>
        Assert.True(Detect(text).Explicit);

    [Theory]
    // Отрицание утверждения — не намерение.
    [InlineData("Ещё не нашёл работу, поэтому пишу вам")]
    [InlineData("Пока не устроился, ищу")]
    [InlineData("Hali ish topmadim")]
    // Обычный разговор.
    [InlineData("Здравствуйте, расскажите про вакансию")]
    [InlineData("Работал водителем 5 лет, есть категория C")]
    [InlineData("Зарплата меня устраивает")]
    [InlineData("Меня бы это устроило")]
    [InlineData("Напишите через Telegram, пожалуйста, адрес")]
    [InlineData("Пишите после 18:00")]
    // Сарказм и ирония — правила не берутся судить (смысл понимает модель с перепиской).
    [InlineData("Ну конечно, очень интересно, всю жизнь мечтал")]
    public void Negations_ordinary_messages_and_sarcasm_are_not_a_confident_refusal(string text)
    {
        var d = Detect(text);
        Assert.True(d.Intent == CandidateIntent.None || d.NeedsContext || d.Confidence < CandidateIntents.ExplicitThreshold, $"«{text}» → {d.Intent} {d.Confidence}");
        Assert.NotEqual(CandidateIntent.DoNotContact, d.Explicit ? d.Intent : CandidateIntent.None);
    }

    [Theory]
    // Двойное отрицание, вопрос, другой канал, время — не запрет связи и не уверенный отказ.
    [InlineData("Не то чтобы не интересно, просто думаю")]
    [InlineData("Почему вы мне не пишете?")]
    [InlineData("Не пишите сюда, пишите в WhatsApp")]
    [InlineData("Не пишите мне ночью, пожалуйста")]
    [InlineData("Не звоните, лучше пишите")]
    [InlineData("Dam olish kunlari yozmang")]
    public void Ambiguous_stop_requests_never_become_a_global_block(string text)
    {
        var d = Detect(text);
        Assert.False(d.Explicit && d.Intent == CandidateIntent.DoNotContact, $"«{text}» → {d.Intent} {d.Confidence}");
        Assert.False(d.Explicit, $"«{text}» → {d.Intent} {d.Confidence}");
    }

    [Theory]
    [InlineData("Не нужно")]
    [InlineData("Менга керак эмас")]
    [InlineData("нет, спасибо")]
    public void Short_refusals_depend_on_what_the_company_wrote_last(string text)
    {
        // Без контекста — неоднозначно: решает модель с перепиской или HR.
        var alone = Detect(text);
        Assert.Equal(CandidateIntent.NotInterested, alone.Intent);
        Assert.True(alone.NeedsContext);
        Assert.False(alone.Explicit);

        // Ответ на «Прислать адрес офиса?» — не отказ от вакансии.
        var address = Detect(text, new IntentContext(Today, "Прислать вам адрес офиса?"));
        Assert.True(address.NeedsContext);

        // Ответ на предложение вакансии — отказ от неё (не запрет связи).
        var vacancy = Detect(text, new IntentContext(Today, "Вам интересна вакансия водителя-экспедитора?", HasApplication: true));
        Assert.Equal(CandidateIntent.NotInterested, vacancy.Intent);
        Assert.False(vacancy.NeedsContext);

        // Ответ на приглашение на собеседование — отказ от собеседования.
        var interview = Detect(text, new IntentContext(Today, "Приглашаем на собеседование — удобно в четверг?", InterviewPending: true, HasApplication: true));
        Assert.Equal(CandidateIntent.InterviewDeclined, interview.Intent);
    }

    [Fact]
    public void Compound_message_takes_the_strongest_intent_and_keeps_the_rest()
    {
        var d = Detect("Спасибо, но я уже нашёл работу. И больше не пишите мне, пожалуйста");
        Assert.Equal(CandidateIntent.DoNotContact, d.Intent);
        Assert.Contains(d.Hits, h => h.Intent == CandidateIntent.FoundAnotherJob);
    }

    [Theory]
    [InlineData("Напишите через месяц", "2027-01-02")]
    [InlineData("напишите через 2 недели", "2026-12-16")]
    [InlineData("свяжитесь через неделю", "2026-12-09")]
    [InlineData("Напишите после 15 декабря", "2026-12-15")]
    [InlineData("напишите после 10.01", "2027-01-10")]
    [InlineData("Свяжитесь в январе", "2027-01-01")]
    [InlineData("Bir oydan keyin yozing", "2027-01-02")]
    [InlineData("2 haftadan keyin yozing", "2026-12-16")]
    [InlineData("Кейинроқ ёзинг", null)]
    public void Pause_date_is_taken_from_the_message(string text, string? expected)
    {
        var d = Detect(text);
        Assert.Equal(CandidateIntent.PausedByCandidate, d.Intent);
        Assert.Equal(expected is null ? null : DateOnly.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), d.ResumeOn);
    }

    [Theory]
    [InlineData("not_interested", CandidateIntent.NotInterested)]
    [InlineData("DO-NOT-CONTACT", CandidateIntent.DoNotContact)]
    [InlineData("none", CandidateIntent.None)]
    [InlineData("что-то", null)]
    public void Codes_from_the_model_are_parsed(string code, CandidateIntent? expected) => Assert.Equal(expected, CandidateIntents.Parse(code));
}
