using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace OneBase.Application.Recruitment;

/// <summary>Намерение кандидата в переписке (журнал — коды <see cref="CandidateIntents.Code"/>).</summary>
public enum CandidateIntent
{
    None,

    /// <summary>Не заинтересован (в текущей вакансии).</summary>
    NotInterested,

    /// <summary>Просит больше не писать — глобальный запрет связи.</summary>
    DoNotContact,

    /// <summary>Отказался от участия в подборе.</summary>
    CandidateWithdrew,

    FoundAnotherJob,
    SalaryMismatch,
    PositionNotSuitable,
    InterviewDeclined,

    /// <summary>Не прошёл собеседование — только по решению HR (итоги собеседования), из сообщения кандидата не распознаётся.</summary>
    InterviewFailed,

    /// <summary>Не пришёл на собеседование — отметка HR.</summary>
    InterviewNoShow,

    /// <summary>Просит связаться позже («напишите через месяц»).</summary>
    PausedByCandidate,

    /// <summary>Хочет общаться с человеком.</summary>
    HumanRequired,
}

/// <summary>Контекст для неоднозначных ответов: сегодня (Ташкент), последнее сообщение компании кандидату, идёт ли собеседование, есть ли отклик.</summary>
public sealed record IntentContext(DateOnly Today, string? LastOutgoing = null, bool InterviewPending = false, bool HasApplication = false);

/// <summary>Одно совпадение правила: намерение, уверенность, нужно ли понимать контекст, фрагмент-основание.</summary>
public sealed record IntentHit(CandidateIntent Intent, double Confidence, bool NeedsContext, string Evidence);

/// <summary>
/// Итог распознавания: главное намерение (по приоритету среди уверенных совпадений), уверенность, нужен ли контекст (неоднозначно), основание,
/// дата повторного обращения (для паузы; null — не названа), все совпадения (составное сообщение).
/// </summary>
public sealed record IntentDetection(CandidateIntent Intent, double Confidence, bool NeedsContext, string? Evidence, DateOnly? ResumeOn, IReadOnlyList<IntentHit> Hits)
{
    public static readonly IntentDetection None = new(CandidateIntent.None, 0, false, null, null, []);

    /// <summary>Однозначно и уверенно: действовать без модели.</summary>
    public bool Explicit => Intent != CandidateIntent.None && !NeedsContext && Confidence >= CandidateIntents.ExplicitThreshold;
}

/// <summary>
/// Распознавание намерений кандидата без модели (русский; узбекский латиницей и кириллицей): нормализация (регистр, ё, апострофы o'/g',
/// растянутые буквы «нееет», узбекская кириллица → латиница, q/k и x/h), фразы-шаблоны по основам слов с допуском опечатки (одна правка у основ
/// от 5 букв), отрицания («ещё не нашёл работу» — не намерение), двойное отрицание («не то чтобы не интересно») и вопрос («почему не пишете?») —
/// неоднозначно, смена канала («не пишите сюда, пишите в WhatsApp») и время («не пишите ночью») — не запрет связи. Составное сообщение — все
/// совпадения, главное — по приоритету (запрет связи важнее всего). Короткие «не нужно», «керак эмас», «нет, спасибо» понимаются по последнему
/// сообщению компании: было предложение вакансии или собеседования — отказ; иначе — неоднозначно (решает модель с перепиской или HR).
/// Модель (AI-рекрутер) дополняет правила смыслом: сарказм, перефразы, длинные ответы (RecruiterAgent, поле intent).
/// </summary>
public static partial class CandidateIntents
{
    /// <summary>Правило уверено настолько, чтобы действовать без модели.</summary>
    public const double ExplicitThreshold = 0.85;

    /// <summary>Модель: действовать (закрыть отклик, отменить собеседование, пауза) — от этой уверенности.</summary>
    public const double ActThreshold = 0.8;

    /// <summary>Модель: ниже ActThreshold, но от этой — один уточняющий вопрос, статусы не меняются, новых приглашений нет.</summary>
    public const double ClarifyThreshold = 0.5;

    /// <summary>Модель: глобальный запрет связи — только от этой уверенности (ниже — HR, без запрета и без сообщений).</summary>
    public const double DoNotContactModelThreshold = 0.9;

    /// <summary>Пауза без названной даты — повторное обращение через столько дней.</summary>
    public const int DefaultPauseDays = 14;

    public static string Code(CandidateIntent intent) => intent switch
    {
        CandidateIntent.NotInterested => "NOT_INTERESTED",
        CandidateIntent.DoNotContact => "DO_NOT_CONTACT",
        CandidateIntent.CandidateWithdrew => "CANDIDATE_WITHDREW",
        CandidateIntent.FoundAnotherJob => "FOUND_ANOTHER_JOB",
        CandidateIntent.SalaryMismatch => "SALARY_MISMATCH",
        CandidateIntent.PositionNotSuitable => "POSITION_NOT_SUITABLE",
        CandidateIntent.InterviewDeclined => "INTERVIEW_DECLINED",
        CandidateIntent.InterviewFailed => "INTERVIEW_FAILED",
        CandidateIntent.InterviewNoShow => "INTERVIEW_NO_SHOW",
        CandidateIntent.PausedByCandidate => "PAUSED_BY_CANDIDATE",
        CandidateIntent.HumanRequired => "HUMAN_REQUIRED",
        _ => "NONE",
    };

    /// <summary>Код из ответа модели или журнала (регистр и дефисы не важны); неизвестный — null.</summary>
    public static CandidateIntent? Parse(string? code)
    {
        var c = code?.Trim().ToUpperInvariant().Replace('-', '_').Replace(' ', '_');
        return c switch
        {
            null or "" => null,
            "NONE" => CandidateIntent.None,
            _ => Enum.GetValues<CandidateIntent>().Where(i => i != CandidateIntent.None).Select(i => (CandidateIntent?)i).FirstOrDefault(i => Code(i!.Value) == c),
        };
    }

    /// <summary>Подпись для HR (журнал, карточка, причина закрытия отклика).</summary>
    public static string Label(string? code) => code switch
    {
        "NOT_INTERESTED" => "Не заинтересован",
        "DO_NOT_CONTACT" => "Просит больше не писать",
        "DO_NOT_CONTACT_LIFTED" => "Запрет связи снят",
        "CANDIDATE_WITHDREW" => "Отказался от участия",
        "FOUND_ANOTHER_JOB" => "Нашёл другую работу",
        "SALARY_MISMATCH" => "Не устраивает зарплата",
        "POSITION_NOT_SUITABLE" => "Не подходит должность",
        "INTERVIEW_DECLINED" => "Отказался от собеседования",
        "INTERVIEW_FAILED" => "Не прошёл собеседование (решение HR)",
        "INTERVIEW_NO_SHOW" => "Не пришёл на собеседование",
        "PAUSED_BY_CANDIDATE" => "Просит связаться позже",
        "HUMAN_REQUIRED" => "Хочет общаться с человеком",
        _ => code ?? "—",
    };

    /// <summary>Отказ, который закрывает текущий отклик (без глобального запрета связи).</summary>
    public static bool ClosesApplication(CandidateIntent intent) => intent is CandidateIntent.NotInterested or CandidateIntent.CandidateWithdrew
        or CandidateIntent.FoundAnotherJob or CandidateIntent.SalaryMismatch or CandidateIntent.PositionNotSuitable or CandidateIntent.InterviewDeclined;

    /// <summary>Приоритет в составном сообщении: запрет связи — всегда главный.</summary>
    public static int Priority(CandidateIntent intent) => intent switch
    {
        CandidateIntent.DoNotContact => 100,
        CandidateIntent.CandidateWithdrew => 80,
        CandidateIntent.FoundAnotherJob => 78,
        CandidateIntent.InterviewDeclined => 74,
        CandidateIntent.NotInterested => 72,
        CandidateIntent.SalaryMismatch => 66,
        CandidateIntent.PositionNotSuitable => 64,
        CandidateIntent.PausedByCandidate => 50,
        CandidateIntent.HumanRequired => 40,
        _ => 0,
    };

    // ---------- Просьба о человеке (её же использует AI-рекрутер: RecruiterRules.AsksForHuman) ----------

    // Только явные просьбы: «работал менеджером» или «оператор колл-центра» в рассказе об опыте — не просьба.
    private static readonly string[] HumanPhrases =
    [
        "позовите человека", "позовите сотрудника", "позовите менеджера", "соедините с", "живой человек", "живым человеком", "с живым",
        "поговорить с человеком", "поговорить с сотрудником", "поговорить с менеджером", "хочу к человеку",
        "inson bilan gaplash", "odam bilan gaplash", "jonli odam", "operator bilan gaplash", "xodim bilan gaplash",
        "инсон билан гаплаш", "одам билан гаплаш", "жонли одам", "оператор билан гаплаш", "ходим билан гаплаш",
    ];

    public static bool AsksForHuman(string? text)
    {
        var lower = (text ?? string.Empty).ToLowerInvariant();
        return HumanPhrases.Any(p => lower.Contains(p, StringComparison.Ordinal));
    }

    // ---------- Шаблоны ----------

    /// <summary>
    /// Шаблон: основы слов по порядку (между соседними — не больше Gap других слов); «a|b» — любая из основ; «=не» — слово целиком. Uz — по
    /// латинизированному тексту. Negatable — утверждение («нашёл работу»), перед которым «не» (за 1–2 слова) отменяет намерение.
    /// </summary>
    private sealed record Pattern(CandidateIntent Intent, double Confidence, string[] Specs, bool Uz = false, bool NeedsContext = false, int Gap = 2,
        bool Negatable = false);

    private static Pattern Ru(CandidateIntent i, double c, params string[] specs) => new(i, c, specs);

    private static Pattern RuCtx(CandidateIntent i, double c, params string[] specs) => new(i, c, specs, NeedsContext: true);

    private static Pattern RuFact(CandidateIntent i, double c, params string[] specs) => new(i, c, specs, Negatable: true);

    private static Pattern Uz(CandidateIntent i, double c, params string[] specs) => new(i, c, specs, Uz: true);

    private static Pattern UzCtx(CandidateIntent i, double c, params string[] specs) => new(i, c, specs, Uz: true, NeedsContext: true);

    private const CandidateIntent Dnc = CandidateIntent.DoNotContact;
    private const CandidateIntent NotInt = CandidateIntent.NotInterested;
    private const CandidateIntent Withdrew = CandidateIntent.CandidateWithdrew;
    private const CandidateIntent Job = CandidateIntent.FoundAnotherJob;
    private const CandidateIntent Salary = CandidateIntent.SalaryMismatch;
    private const CandidateIntent Position = CandidateIntent.PositionNotSuitable;
    private const CandidateIntent Interview = CandidateIntent.InterviewDeclined;
    private const CandidateIntent Pause = CandidateIntent.PausedByCandidate;

    private static readonly Pattern[] Patterns =
    [
        // ----- Русский: больше не писать -----
        Ru(Dnc, 0.95, "=не", "пиши|пешите|пишыте"),
        Ru(Dnc, 0.95, "=не", "беспоко|беспака"),
        Ru(Dnc, 0.95, "=не", "надо|нужно|стоит", "писа|связыва|беспоко"),
        Ru(Dnc, 0.95, "=не", "связыва|связывайтесь"),
        Ru(Dnc, 0.95, "перестань|прекрати", "писа|звони|беспоко|присыла"),
        Ru(Dnc, 0.9, "хватит", "писа|звони|спам|присыла"),
        Ru(Dnc, 0.9, "отстань|отвяжи"),
        Ru(Dnc, 0.9, "удали|сотри", "номер|данн|контакт|меня"),
        Ru(Dnc, 0.85, "отпиши", "меня"),
        Ru(Dnc, 0.85, "больше", "=не", "пиши|писа|связыв|беспоко"),
        RuCtx(Dnc, 0.6, "=не", "звони|позвони"),

        // ----- Русский: не интересно, не нужно -----
        Ru(NotInt, 0.9, "=не", "интерес|интирес|интерис"),
        Ru(NotInt, 0.9, "неинтерес|неинтирес"),
        Ru(NotInt, 0.9, "=не", "заинтересова"),
        Ru(NotInt, 0.75, "=не", "актуал"),
        Ru(NotInt, 0.75, "неактуал"),
        Ru(NotInt, 0.85, "=не", "хочу|хотим", "работа|устраива"),
        Ru(NotInt, 0.85, "работа|вакансия", "=не", "нужн|интерес"),
        Ru(NotInt, 0.85, "=не", "нужна|нужно|надо", "работа|вакансия"),
        RuCtx(NotInt, 0.5, "=не", "нужно|нужна|нужен|надо"),
        RuCtx(NotInt, 0.5, "=не", "хочу"),
        RuCtx(NotInt, 0.55, "=нет", "спасибо"),
        RuCtx(NotInt, 0.5, "=не", "подходит|подойдет"),

        // ----- Русский: отказался от участия -----
        Ru(Withdrew, 0.8, "передумал"),
        Ru(Withdrew, 0.9, "сним|отзыва|отзову", "кандидатур|отклик|резюме"),
        Ru(Withdrew, 0.9, "=не", "рассматрива", "меня|кандидатур"),
        Ru(Withdrew, 0.85, "=не", "буду", "участв|рассматр"),
        Ru(Withdrew, 0.8, "отказываюсь"),

        // ----- Русский: нашёл другую работу (утверждение: «ещё не нашёл» — не оно) -----
        RuFact(Job, 0.9, "нашел|нашла|нашли|нашол", "работ|место"),
        RuFact(Job, 0.9, "устроился|устроилась|трудоустроил"),
        new(Job, 0.6, ["уже", "работаю"], NeedsContext: true, Gap: 0),
        RuFact(Job, 0.8, "приняли|взяли|вышел|вышла", "работ"),

        // ----- Русский: зарплата -----
        Ru(Salary, 0.85, "зарплат|зп|оклад|оплат|деньг", "=не", "устраива|подход|устроит"),
        Ru(Salary, 0.85, "=не", "устраива|подход", "зарплат|зп|оклад|оплат"),
        Ru(Salary, 0.85, "маленьк|низк|мизер|копеечн", "зарплат|зп|оклад|оплат"),
        Ru(Salary, 0.85, "зарплат|зп|оклад|оплат", "маленьк|низк|мала|мизер|копе"),
        Ru(Salary, 0.8, "мало", "плат"),

        // ----- Русский: не подходит должность -----
        Ru(Position, 0.8, "должност|вакансия|позици|работа", "=не", "подход|мое|мой"),
        Ru(Position, 0.75, "=не", "мое|мой", "профил|направлен|сфер"),
        Ru(Position, 0.75, "это", "=не", "мое"),
        Ru(Position, 0.75, "=не", "по", "специальност|профил"),
        Ru(Position, 0.75, "график|место|условия", "=не", "подход|устраива"),

        // ----- Русский: собеседование -----
        Ru(Interview, 0.9, "=не", "хочу|буду|пойду|приду|поеду", "собесед"),
        Ru(Interview, 0.9, "отказыва", "собесед"),
        Ru(Interview, 0.9, "собесед", "=не", "хочу|буду|пойду|приду|надо|нужно"),
        RuCtx(Interview, 0.7, "=не", "смогу", "прийти|приехать|подойти|прийди"),
        RuCtx(Interview, 0.7, "=не", "приду"),

        // ----- Русский: напишите позже -----
        Ru(Pause, 0.85, "напиш|пиши|свяж|верне|обрати|позвон|набер", "позж|потом|попозж"),
        Ru(Pause, 0.85, "позж|потом|попозж", "напиш|свяж|пиши|верне|позвон"),
        RuCtx(Pause, 0.6, "давайте", "позж|потом"),
        RuCtx(Pause, 0.55, "сейчас", "=не", "могу|время|удобно|до"),

        // ----- Узбекский (латиницей; кириллица приводится к латинице) -----
        Uz(Dnc, 0.95, "yozmang|yozmanglar|yozmasangiz"),
        Uz(Dnc, 0.85, "=yozma"),
        Uz(Dnc, 0.95, "bezovta", "kilma|kilmang"),
        Uz(Dnc, 0.9, "boglanma|boglanmang"),
        Uz(Dnc, 0.9, "aloka|murojaat", "kilma|chikma"),
        Uz(Dnc, 0.9, "rakam|nomer|malumot", "ochir"),
        UzCtx(Dnc, 0.6, "kungirok|telefon|kongirok", "kilma"),

        Uz(NotInt, 0.9, "kizik|kiziq", "emas"),
        Uz(NotInt, 0.9, "kizikmay|kiziqmay"),
        Uz(NotInt, 0.85, "dolzarb", "emas"),
        Uz(NotInt, 0.85, "ish|vakansiya", "kerak", "emas"),
        Uz(NotInt, 0.85, "ishlash", "hohlamay|istamay"),
        UzCtx(NotInt, 0.5, "kerak", "emas"),
        UzCtx(NotInt, 0.5, "keragi", "yok"),
        UzCtx(NotInt, 0.5, "hohlamay|istamay"),
        UzCtx(NotInt, 0.5, "mos", "emas"),
        UzCtx(NotInt, 0.5, "togri|tugri", "kelma"),

        Uz(Withdrew, 0.85, "fikrim", "kayt"),
        Uz(Withdrew, 0.85, "nomzod", "kaytar|olib"),
        Uz(Withdrew, 0.75, "voz", "kech"),
        Uz(Withdrew, 0.75, "rad", "etaman"),

        new(Job, 0.9, ["ish|joy", "topdim|topib"], Uz: true),
        new(Job, 0.9, ["ishga", "kirdim|joylashdim|joylashib|kirib"], Uz: true),
        new(Job, 0.85, ["boshka", "joyda|joyga|kompaniya", "ishla"], Uz: true),

        Uz(Salary, 0.85, "maosh|oylik|haki", "kam|yetma|ozgina"),
        Uz(Salary, 0.85, "maosh|oylik|haki", "togri|tugri", "kelma"),
        Uz(Salary, 0.85, "maosh|oylik|haki", "mos", "emas"),

        Uz(Position, 0.8, "lavozim|vakansiya|ish", "togri|tugri", "kelma"),
        Uz(Position, 0.8, "lavozim|vakansiya|ish", "mos", "emas"),

        Uz(Interview, 0.85, "suhbat", "borolmay|bormay|kelolmay|kelmay|kelma|kela"),
        Uz(Interview, 0.9, "suhbat", "voz|rad"),
        UzCtx(Interview, 0.7, "borolmay|kelolmay"),

        Uz(Pause, 0.85, "keyinrok|keyinchalik|kechrok", "yoz|boglan|aloka|telefon|murojaat|kungirok"),
        new(Pause, 0.8, ["keyin|sung|song", "yozing|yozinglar|yozaman|boglaning|boglanaman"], Uz: true, Gap: 0),
        UzCtx(Pause, 0.55, "hozir", "emas|bandman|vaktim"),
    ];

    // ---------- Распознавание ----------

    public static IntentDetection Detect(string? text, IntentContext context)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return IntentDetection.None;
        }

        var ru = Tokens(Normalize(text));
        var uz = Tokens(Latin(Base(text)));
        var question = text.TrimEnd().EndsWith('?') && (ru.Any(t => t is "почему" or "зачем" or "разве" or "когда" or "нельзя") || uz.Any(t => t is "nega" or "nimaga" or "nima"));
        var hits = new List<IntentHit>();
        foreach (var p in Patterns)
        {
            var tokens = p.Uz ? uz : ru;
            if (Match(tokens, p) is not { } at)
            {
                continue;
            }

            var confidence = p.Confidence;
            var needsContext = p.NeedsContext;

            // «ещё не нашёл работу», «пока не устроился»: утверждение под отрицанием — не намерение.
            if (p.Negatable && at.Start > 0 && tokens.Skip(Math.Max(0, at.Start - 2)).Take(Math.Min(2, at.Start)).Contains("не"))
            {
                continue;
            }

            // Двойное отрицание: «не то чтобы не интересно», «не скажу, что не интересно» — неоднозначно. Перечисление запретов («не звоните и не
            // пишите», «не звоните, не пишите») — не двойное отрицание.
            if (!p.Uz && p.Specs[0] == "=не" && DoubleNegation(tokens, at.Start))
            {
                (confidence, needsContext) = (0.3, true);
            }

            // Вопрос («почему вы не пишете?», «нельзя не звонить?») — не утверждение.
            if (question)
            {
                (confidence, needsContext) = (Math.Min(confidence, 0.3), true);
            }

            if (p.Intent == Dnc && !needsContext && (OtherChannel(ru, uz) || TimeLimited(ru, uz)))
            {
                // «Не пишите сюда, пишите в WhatsApp», «не пишите ночью» — не запрет связи: решает HR.
                (confidence, needsContext) = (0.5, true);
            }

            hits.Add(new IntentHit(p.Intent, confidence, needsContext, string.Join(' ', tokens.Skip(at.Start).Take(at.End - at.Start + 1))));
        }

        // «Напишите через месяц», «свяжитесь после 15 декабря», «bir oydan keyin yozing»: просьба связаться и названный срок — пауза.
        // Без срока «через» и «после» — не пауза («напишите через Telegram», «пишите после 18:00»).
        if (!hits.Any(h => h.Intent == Pause && !h.NeedsContext) && !question
            && (Enumerable.Range(0, ru.Count).Any(i => ContactVerbs.Any(v => ru[i].StartsWith(v, StringComparison.Ordinal)) && (i == 0 || ru[i - 1] != "не"))
                || uz.Any(t => t.StartsWith("yozing", StringComparison.Ordinal) || t.StartsWith("boglaning", StringComparison.Ordinal)))
            && ResumeDate(text, context.Today) is not null)
        {
            hits.Add(new IntentHit(Pause, 0.85, false, "срок повторного обращения"));
        }

        if (hits.Count == 0)
        {
            return IntentDetection.None;
        }

        // «Отказываюсь от собеседования» — отказ от собеседования, а не от участия целиком.
        if (hits.Any(h => h.Intent == Interview && !h.NeedsContext))
        {
            hits.RemoveAll(h => h.Intent == Withdrew && h.Evidence == "отказываюсь");
        }

        // Одно намерение — лучшее совпадение (уверенное — с наибольшей уверенностью).
        var best = hits.GroupBy(h => h.Intent)
            .Select(g => g.OrderBy(h => h.NeedsContext).ThenByDescending(h => h.Confidence).First())
            .ToList();

        best = best.Select(h => h.NeedsContext ? Resolve(h, context) : h).ToList();

        // В разговоре о собеседовании «отказываюсь», «не смогу прийти» — отказ от собеседования, а не от вакансии целиком.
        if (context.InterviewPending)
        {
            best = best.Select(h => h.Intent == Withdrew && h.Evidence.Contains("отказываюсь", StringComparison.Ordinal) ? h with { Intent = Interview } : h).ToList();
        }

        var confident = best.Where(h => !h.NeedsContext && h.Confidence >= 0.7).ToList();
        var main = confident.Count > 0
            ? confident.OrderByDescending(h => Priority(h.Intent)).ThenByDescending(h => h.Confidence).First()
            : best.OrderByDescending(h => h.Confidence).ThenByDescending(h => Priority(h.Intent)).First();
        var resume = main.Intent == Pause || best.Any(h => h.Intent == Pause) ? ResumeDate(text, context.Today) : null;
        return new IntentDetection(main.Intent, main.Confidence, main.NeedsContext, main.Evidence, resume, best);
    }

    /// <summary>
    /// Короткий ответ («не нужно», «керак эмас», «нет, спасибо», «не подходит») по последнему сообщению компании: в нём предложение вакансии,
    /// работы или собеседования — это отказ от него; иначе остаётся неоднозначным.
    /// </summary>
    private static IntentHit Resolve(IntentHit hit, IntentContext context)
    {
        if (hit.Intent != NotInt && !(hit.Intent == Interview && context.InterviewPending))
        {
            return hit;
        }

        if (hit.Confidence < 0.45 || string.IsNullOrWhiteSpace(context.LastOutgoing))
        {
            return hit;
        }

        var last = Tokens(Normalize(context.LastOutgoing));
        var lastUz = Tokens(Latin(Base(context.LastOutgoing)));
        bool Has(IEnumerable<string> tokens, params string[] stems) => tokens.Any(t => stems.Any(s => t.StartsWith(s, StringComparison.Ordinal)));
        var aboutInterview = Has(last, "собесед", "встреч") || Has(lastUz, "suhbat", "uchrash");
        var aboutVacancy = Has(last, "ваканси", "работ", "должност", "интерес", "предлаг", "приглаш", "актуальн")
                           || Has(lastUz, "vakansiya", "ish", "lavozim", "kizik", "taklif", "dolzarb");
        var offer = last.Count > 0 && context.LastOutgoing.TrimEnd().EndsWith('?') || Has(last, "предлаг", "приглаш") || Has(lastUz, "taklif");
        if (!(aboutInterview || aboutVacancy) || !offer)
        {
            return hit;
        }

        return aboutInterview && context.InterviewPending
            ? hit with { Intent = Interview, Confidence = 0.8, NeedsContext = false }
            : hit with { Intent = NotInt, Confidence = 0.8, NeedsContext = false };
    }

    private static bool DoubleNegation(IReadOnlyList<string> tokens, int at)
    {
        for (var i = Math.Max(0, at - 3); i < at; i++)
        {
            if (tokens[i] != "не")
            {
                continue;
            }

            var between = tokens.Skip(i + 1).Take(at - i - 1).ToList();
            var parallel = between.Any(t => t is "и" or "или" or "ни" or "а")
                           || i + 1 < tokens.Count && ContactVerbs.Concat(["звони", "беспоко"]).Any(v => tokens[i + 1].StartsWith(v, StringComparison.Ordinal));
            if (!parallel)
            {
                return true;
            }
        }

        return false;
    }

    private static readonly string[] ContactVerbs = ["напиш", "пиши", "свяж", "верне", "обрати", "позвон", "набер"];

    private static readonly string[] Channels = ["whatsapp", "ватсап", "вацап", "вотсап", "почт", "email", "mail", "емейл", "имейл", "смс", "sms", "pochta", "imo"];

    /// <summary>Просит писать в другом месте («не пишите сюда, пишите в WhatsApp», «звоните, а не пишите») — не запрет связи.</summary>
    private static bool OtherChannel(IReadOnlyList<string> ru, IReadOnlyList<string> uz)
    {
        string[] verbs = ["пиши", "напиш", "звони", "позвон"];
        var positive = Enumerable.Range(0, ru.Count).Any(i => verbs.Any(v => ru[i].StartsWith(v, StringComparison.Ordinal)) && (i == 0 || ru[i - 1] != "не"));
        return positive || ru.Concat(uz).Any(t => Channels.Any(c => t.StartsWith(c, StringComparison.Ordinal)));
    }

    /// <summary>Ограничение по времени («не пишите ночью», «по выходным не беспокойте», «dam olish kunlari yozmang») — не запрет связи.</summary>
    private static bool TimeLimited(IReadOnlyList<string> ru, IReadOnlyList<string> uz)
    {
        string[] ruTime = ["выходн", "ноч", "поздн", "рано", "утр", "вечер", "обед", "рабоч"];
        return ru.Any(t => ruTime.Any(s => t.StartsWith(s, StringComparison.Ordinal)))
               || uz.Any(t => t is "kechasi" or "tunda" or "ertalab" or "kechkurun" or "kechki" || t.StartsWith("dam", StringComparison.Ordinal));
    }

    private readonly record struct Span(int Start, int End);

    /// <summary>Шаблон в словах: основы по порядку, между соседними — не больше Gap слов.</summary>
    private static Span? Match(IReadOnlyList<string> tokens, Pattern p)
    {
        for (var start = 0; start < tokens.Count; start++)
        {
            if (!Is(tokens[start], p.Specs[0]))
            {
                continue;
            }

            var at = start;
            var ok = true;
            for (var s = 1; s < p.Specs.Length && ok; s++)
            {
                var found = -1;
                for (var j = at + 1; j < tokens.Count && j <= at + 1 + p.Gap; j++)
                {
                    if (Is(tokens[j], p.Specs[s]))
                    {
                        found = j;
                        break;
                    }
                }

                ok = found >= 0;
                at = found;
            }

            if (ok)
            {
                return new Span(start, at);
            }
        }

        return null;
    }

    /// <summary>Слово подходит под основу: «=x» — целиком; иначе начинается с основы, у основ от 5 букв — с одной опечаткой.</summary>
    private static bool Is(string token, string spec)
    {
        foreach (var alt in spec.Split('|'))
        {
            if (alt.StartsWith('='))
            {
                if (token == alt[1..])
                {
                    return true;
                }

                continue;
            }

            if (token.StartsWith(alt, StringComparison.Ordinal))
            {
                return true;
            }

            if (alt.Length >= 5 && token.Length >= alt.Length - 1)
            {
                // Опечатка в основе: «интиресно», «бесспокойте», «нашол».
                for (var len = alt.Length - 1; len <= Math.Min(token.Length, alt.Length + 1); len++)
                {
                    if (Distance(token[..len], alt) <= 1)
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    /// <summary>Расстояние Дамерау — Левенштейна (перестановка соседних букв — одна правка).</summary>
    private static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++)
        {
            d[i, 0] = i;
        }

        for (var j = 0; j <= b.Length; j++)
        {
            d[0, j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                {
                    d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
                }
            }
        }

        return d[a.Length, b.Length];
    }

    // ---------- Нормализация ----------

    /// <summary>Нижний регистр, апострофы o'/g' к одному виду, растянутые буквы («нееет», «пишииите») — к одной.</summary>
    private static string Base(string text) => Stretched().Replace(Apostrophes().Replace(text.ToLowerInvariant(), "'"), "$1");

    /// <summary>Для русских шаблонов — ещё и ё → е.</summary>
    internal static string Normalize(string text) => Base(text).Replace('ё', 'е');

    private static List<string> Tokens(string text) =>
        Words().Matches(text).Select(m => m.Value.Replace("'", string.Empty)).Where(t => t.Length > 0).ToList();

    private static readonly Dictionary<char, string> UzCyrillic = new()
    {
        ['а'] = "a", ['б'] = "b", ['в'] = "v", ['г'] = "g", ['д'] = "d", ['е'] = "e", ['ж'] = "j", ['з'] = "z", ['и'] = "i", ['й'] = "y",
        ['к'] = "k", ['л'] = "l", ['м'] = "m", ['н'] = "n", ['о'] = "o", ['п'] = "p", ['р'] = "r", ['с'] = "s", ['т'] = "t", ['у'] = "u",
        ['ф'] = "f", ['х'] = "h", ['ц'] = "ts", ['ч'] = "ch", ['ш'] = "sh", ['щ'] = "sh", ['ъ'] = "", ['ь'] = "", ['ы'] = "i", ['э'] = "e",
        ['ю'] = "yu", ['я'] = "ya", ['ў'] = "o", ['қ'] = "k", ['ғ'] = "g", ['ҳ'] = "h",
    };

    /// <summary>
    /// Узбекский к одной латинице для шаблонов: кириллица → латиница (ё → yo, «е» в начале слова → ye), без апострофов (o' → o, g' → g),
    /// q → k, x → h — так «бошқа ёзманг», «boshqa yozmang» и «boshka yozmang» совпадают.
    /// </summary>
    internal static string Latin(string text)
    {
        var sb = new StringBuilder(text.Length + 8);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            var wordStart = i == 0 || !char.IsLetter(text[i - 1]);
            sb.Append(c switch
            {
                'ё' => "yo",
                'е' when wordStart => "ye",
                'q' => "k",
                'x' => "h",
                '\'' => string.Empty,
                _ => UzCyrillic.TryGetValue(c, out var latin) ? latin : c.ToString(),
            });
        }

        return sb.ToString();
    }

    [GeneratedRegex(@"[ʻ’‘`´ʼ‛]")]
    private static partial Regex Apostrophes();

    [GeneratedRegex(@"(\p{L})\1{2,}")]
    private static partial Regex Stretched();

    [GeneratedRegex(@"[\p{L}\p{N}']+")]
    private static partial Regex Words();

    // ---------- Дата повторного обращения ----------

    private static readonly string[] RuMonths = ["январ", "феврал", "март", "апрел", "ма", "июн", "июл", "август", "сентябр", "октябр", "ноябр", "декабр"];

    /// <summary>
    /// Когда написать снова: «через 3 дня / неделю / пару недель / месяц / 2 месяца», «завтра», «на следующей неделе», «в следующем месяце»,
    /// «после 15 декабря», «после 15.12», «в январе»; по-узбекски «bir oydan keyin», «2 haftadan keyin», «ertaga», «keyingi hafta / oy». Не названо —
    /// null (пауза по умолчанию).
    /// </summary>
    public static DateOnly? ResumeDate(string text, DateOnly today)
    {
        var ru = Tokens(Normalize(text));
        var uz = Tokens(Latin(Base(text)));
        int? Number(string t) => int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is > 0 and < 400 ? n
            : t switch
            {
                "один" or "одну" or "одного" or "bir" => 1,
                "два" or "две" or "пару" or "пара" or "ikki" => 2,
                "три" or "uch" => 3,
                "четыре" or "tort" => 4,
                "пять" or "besh" => 5,
                "шесть" or "olti" => 6,
                _ => null,
            };
        DateOnly? Add(int n, string unit) =>
            unit.StartsWith("дн", StringComparison.Ordinal) || unit.StartsWith("ден", StringComparison.Ordinal) || unit.StartsWith("kun", StringComparison.Ordinal) ? today.AddDays(n)
            : unit.StartsWith("недел", StringComparison.Ordinal) || unit.StartsWith("hafta", StringComparison.Ordinal) ? today.AddDays(7 * n)
            : unit.StartsWith("месяц", StringComparison.Ordinal) || unit.StartsWith("oy", StringComparison.Ordinal) ? today.AddMonths(n)
            : unit.StartsWith("год", StringComparison.Ordinal) || unit.StartsWith("yil", StringComparison.Ordinal) ? today.AddYears(n)
            : null;

        for (var i = 0; i < ru.Count; i++)
        {
            var t = ru[i];
            if (t == "через" && i + 1 < ru.Count)
            {
                // «через неделю», «через месяц» — 1; «через 2 недели», «через пару недель».
                if (Add(1, ru[i + 1]) is { } one && Number(ru[i + 1]) is null)
                {
                    return one;
                }

                if (Number(ru[i + 1]) is { } n && i + 2 < ru.Count && Add(n, ru[i + 2]) is { } d)
                {
                    return d;
                }
            }

            if (t == "завтра")
            {
                return today.AddDays(1);
            }

            if (t.StartsWith("следующ", StringComparison.Ordinal) && i + 1 < ru.Count)
            {
                if (ru[i + 1].StartsWith("недел", StringComparison.Ordinal))
                {
                    return today.AddDays(7);
                }

                if (ru[i + 1].StartsWith("месяц", StringComparison.Ordinal))
                {
                    return new DateOnly(today.Year, today.Month, 1).AddMonths(1);
                }
            }

            if (t is "после" or "с" && i + 1 < ru.Count && DayMonth(ru, i + 1, today) is { } after)
            {
                return after;
            }

            if (t == "в" && i + 1 < ru.Count && Month(ru[i + 1], RuMonths) is { } m && ru[i + 1].Length > 3)
            {
                return NextMonthStart(today, m);
            }
        }

        for (var i = 0; i < uz.Count; i++)
        {
            var t = uz[i];
            if (t == "ertaga")
            {
                return today.AddDays(1);
            }

            if (t == "keyingi" && i + 1 < uz.Count)
            {
                if (uz[i + 1].StartsWith("hafta", StringComparison.Ordinal))
                {
                    return today.AddDays(7);
                }

                if (uz[i + 1].StartsWith("oy", StringComparison.Ordinal))
                {
                    return new DateOnly(today.Year, today.Month, 1).AddMonths(1);
                }
            }

            // «bir oydan keyin», «2 haftadan keyin», «3 kundan keyin».
            if ((t.EndsWith("dan", StringComparison.Ordinal) || t.EndsWith("tan", StringComparison.Ordinal)) && i + 1 < uz.Count && uz[i + 1] == "keyin")
            {
                var unit = t[..^3];
                var n = i > 0 ? Number(uz[i - 1]) ?? 1 : 1;
                if (Add(n, unit) is { } d)
                {
                    return d;
                }
            }
        }

        return null;
    }

    private static DateOnly? DayMonth(IReadOnlyList<string> tokens, int at, DateOnly today)
    {
        // «15.12» склеено в одно слово? Токенизация делит по точке: «15», «12».
        if (int.TryParse(tokens[at], NumberStyles.None, CultureInfo.InvariantCulture, out var day) && day is >= 1 and <= 31 && at + 1 < tokens.Count)
        {
            var month = int.TryParse(tokens[at + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var mm) && mm is >= 1 and <= 12 ? mm
                : Month(tokens[at + 1], RuMonths) is { } m ? m + 1 : 0;
            if (month > 0)
            {
                var year = today.Year;
                var date = new DateOnly(year, month, Math.Min(day, DateTime.DaysInMonth(year, month)));
                return date < today ? date.AddYears(1) : date;
            }
        }

        return null;
    }

    private static int? Month(string token, string[] months)
    {
        for (var i = 0; i < months.Length; i++)
        {
            // «ма» — май: только «мая», «май», «мае».
            if (i == 4 ? token is "май" or "мая" or "мае" : token.StartsWith(months[i], StringComparison.Ordinal))
            {
                return i;
            }
        }

        return null;
    }

    private static DateOnly NextMonthStart(DateOnly today, int monthIndex)
    {
        var date = new DateOnly(today.Year, monthIndex + 1, 1);
        return date <= today ? date.AddYears(1) : date;
    }
}
