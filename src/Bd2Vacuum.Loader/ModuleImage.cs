using System.Reflection;
using Mono.Cecil;

namespace Bd2Vacuum.Loader;

internal static class ModuleImage
{
    // Mono 的默认域保留已加载的程序集。只重命名经过校验的内存副本，磁盘上的业务包保持原样。
    public static byte[] Prepare(Package package)
    {
        using var input = new MemoryStream(package.Image, false);
        using var module = ModuleDefinition.ReadModule(input);
        var name = module.Assembly.Name;
        var manifest = package.Manifest;
        var info = module.GetType("Bd2Vacuum.PluginInfo");
        if (name.Name != "Bd2Vacuum.Runtime" || name.Version.ToString(3) != manifest.Version ||
            module.Mvid.ToString("D") != manifest.BuildId ||
            info?.Fields.SingleOrDefault(f => f.Name == "GameMvid")?.Constant as string != manifest.GameMvid)
            throw new InvalidDataException("业务程序集与清单不匹配");
        name.Name += "_" + Guid.NewGuid().ToString("N");
        using var output = new MemoryStream();
        module.Write(output);
        return output.ToArray();
    }

    public static IRuntime Load(Package package)
    {
        var assembly = Assembly.Load(Prepare(package));
        if (assembly.ManifestModule.ModuleVersionId.ToString("D") != package.Manifest.BuildId)
            throw new InvalidDataException("已加载的业务程序集标识不符");
        var type = assembly.GetType("Bd2Vacuum.Plugin", true)!;
        return (IRuntime)Activator.CreateInstance(type)!;
    }
}
