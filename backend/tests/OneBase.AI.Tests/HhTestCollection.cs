using Xunit;

namespace OneBase.AI.Tests;

/// <summary>
/// Тесты HH на PostgreSQL — по очереди, не параллельно: Quota Guard хранит паузы операций HH и кэш регионов статически (на процесс), и тест,
/// где HH отвечает «нет услуги», иначе приостанавливает поиск в соседнем тесте расписания.
/// </summary>
[CollectionDefinition(Name)]
public sealed class HhTestCollection
{
    public const string Name = "HH (общие статические паузы Quota Guard)";
}
