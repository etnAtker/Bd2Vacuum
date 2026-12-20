namespace Bd2Vacuum.Loader;

internal sealed class PackageStore
{
    public readonly string Root, Current, Backup, Pending, Applying;

    public PackageStore(string directory)
    {
        Root = directory;
        Current = Path.Combine(directory, "current.zip");
        Backup = Path.Combine(directory, "backup.zip");
        Pending = Path.Combine(directory, "pending.zip");
        Applying = Path.Combine(directory, "applying.zip");
    }

    public static void Put(string path, byte[] data, bool overwrite = true)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, data);
            if (overwrite && File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public Package Read(string file, bool? development = null)
    {
        using var input = File.OpenRead(file);
        return Package.Read(Package.ReadBounded(input, Package.MaxBytes), development);
    }

    // 领取后即使再次部署，正在验证的包也不会被覆盖。进程中断时 current 仍指向已确认版本。
    public void Claim()
    {
        if (File.Exists(Applying)) File.Replace(Pending, Applying, null);
        else File.Move(Pending, Applying);
    }

    public void Commit()
    {
        if (File.Exists(Current)) File.Replace(Applying, Current, Backup);
        else File.Move(Applying, Current);
    }

    public void Restore(Package package) => Put(Current, Package.Pack(package.Manifest, package.Image));
}
