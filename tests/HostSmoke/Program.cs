using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;

if (args.Length != 2)
{
    Console.Error.WriteLine("Usage: HostSmoke <PowerToys Run directory> <plugin directory>");
    return 2;
}

var hostDirectory = Path.GetFullPath(args[0]);
var pluginDirectory = Path.GetFullPath(args[1]);
AssemblyLoadContext.Default.Resolving += (context, name) =>
{
    foreach (var directory in new[] { hostDirectory, pluginDirectory })
    {
        var path = Path.Combine(directory, name.Name + ".dll");
        if (File.Exists(path))
        {
            return context.LoadFromAssemblyPath(path);
        }
    }

    return null;
};

try
{
    var host = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(hostDirectory, "Wox.Plugin.dll"));
    Console.WriteLine($"Host Wox.Plugin: {host.GetName().Version} at {host.Location}");

    using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(pluginDirectory, "plugin.json")));
    var root = manifest.RootElement;
    var metadataType = host.GetType("Wox.Plugin.PluginMetadata", true)!;
    var metadata = Activator.CreateInstance(metadataType)!;
    foreach (var name in new[] { "ID", "Name", "Version", "ExecuteFileName", "IcoPathDark", "IcoPathLight" })
    {
        metadataType.GetProperty(name)!.SetValue(metadata, root.GetProperty(name).GetString());
    }

    metadataType.GetProperty("DynamicLoading")!.SetValue(metadata, root.GetProperty("DynamicLoading").GetBoolean());
    metadataType.GetProperty("PluginDirectory")!.SetValue(metadata, pluginDirectory);
    var pairType = host.GetType("Wox.Plugin.PluginPair", true)!;
    var pair = Activator.CreateInstance(pairType, metadata)!;
    var plugin = pairType.GetProperty("Plugin")!.GetValue(pair);
    if (plugin is null)
    {
        throw new InvalidOperationException("PowerToys PluginPair could not load the plugin; inspect its Run log.");
    }

    var apiType = host.GetType("Wox.Plugin.IPublicAPI", true)!;
    var api = DispatchProxy.Create(apiType, typeof(TestApi));
    pairType.GetMethod("InitializePlugin")!.Invoke(pair, new[] { api });
    if (!(bool)pairType.GetProperty("IsPluginInitialized")!.GetValue(pair)!)
    {
        throw new InvalidOperationException("PowerToys PluginPair did not initialize the plugin; inspect its Run log.");
    }

    Console.WriteLine($"Initialized {plugin.GetType().FullName} from {plugin.GetType().Assembly.Location}");
    (plugin as IDisposable)?.Dispose();
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(error);
    return 1;
}

public class TestApi : DispatchProxy
{
    protected override object? Invoke(MethodInfo? method, object?[]? arguments)
    {
        if (method?.Name == "GetCurrentTheme")
        {
            return Enum.Parse(method.ReturnType, "Light");
        }

        if (method?.Name is "add_ThemeChanged" or "remove_ThemeChanged")
        {
            return null;
        }

        throw new NotSupportedException($"Unexpected PowerToys API call: {method?.Name}");
    }
}
