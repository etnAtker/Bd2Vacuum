internal static class TestFiles
{
    public static string CreateDirectory(string purpose)
    {
        for (var repository = new DirectoryInfo(AppContext.BaseDirectory); repository != null; repository = repository.Parent)
        {
            if (!File.Exists(Path.Combine(repository.FullName, "Bd2Vacuum.slnx"))) continue;
            var path = Path.Combine(repository.FullName, "artifacts/agent/tests", purpose, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }
        throw new DirectoryNotFoundException("未找到项目根目录");
    }
}
