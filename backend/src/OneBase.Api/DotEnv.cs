namespace OneBase.Api;

/// <summary>
/// Для локального запуска: подхватывает ближайший .env в переменные окружения.
/// Поиск идёт от каталога самого приложения (bin/… внутри этого репозитория) вверх — до корня репозитория (каталог с .git),
/// а не от текущего каталога: так `dotnet run` из любого места находит backend/.env, и чужой .env (например, OneBase №1
/// в соседнем каталоге) не подхватится. Уже заданные переменные не перезаписываются. В Docker переменные приходят из docker-compose.
/// </summary>
internal static class DotEnv
{
    public static void Load()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, ".env");
            if (File.Exists(path))
            {
                Apply(path);
                return;
            }

            // Корень репозитория — выше не поднимаемся.
            if (Directory.Exists(Path.Combine(dir.FullName, ".git")) || File.Exists(Path.Combine(dir.FullName, ".git")))
            {
                return;
            }
        }
    }

    private static void Apply(string path)
    {
        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Trim();
            var eq = line.IndexOf('=');
            if (line.Length == 0 || line.StartsWith('#') || eq <= 0)
            {
                continue;
            }

            var key = line[..eq].Trim();
            var value = line[(eq + 1)..].Trim().Trim('"');
            if (Environment.GetEnvironmentVariable(key) is null)
            {
                Environment.SetEnvironmentVariable(key, value);
            }
        }
    }
}
