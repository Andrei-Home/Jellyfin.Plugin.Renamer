using System.Reflection;
using System.Runtime.Loader;

if (args.Length == 0 || args[0] is "-h" or "--help")
{
    Console.WriteLine("Usage:");
    Console.WriteLine("  tools/asm-inspect search <Pattern> [dll_dir]");
    Console.WriteLine("  tools/asm-inspect type <TypeNameOrFullName> [memberFilter] [dll_dir]");
    return 1;
}

string mode = args[0];
string query = args.Length > 1 ? args[1] : "";
string? filter = mode == "type" && args.Length > 2 && !Directory.Exists(args[2]) ? args[2] : null;
string? explicitDir = args.LastOrDefault(a => Directory.Exists(a));

string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", ".."));
string defaultDir = explicitDir ?? FindBestDllDir(repoRoot);

var searchDirs = new List<string> { defaultDir };
string nugetRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
foreach (var pkg in new[] { "jellyfin.controller", "jellyfin.model", "jellyfin.common", "jellyfin.data", "jellyfin.naming", "jellyfin.extensions" })
{
    string pkgDir = Path.Combine(nugetRoot, pkg, "12.4.0", "lib", "net10.0");
    if (Directory.Exists(pkgDir) && !searchDirs.Contains(pkgDir))
        searchDirs.Add(pkgDir);
}

var alc = new AssemblyLoadContext("Inspector", isCollectible: true);
alc.Resolving += (ctx, name) =>
{
    foreach (var dir in searchDirs)
    {
        string candidate = Path.Combine(dir, $"{name.Name}.dll");
        if (File.Exists(candidate))
            return ctx.LoadFromAssemblyPath(candidate);
    }
    return null;
};

var dllPaths = searchDirs
    .Where(Directory.Exists)
    .SelectMany(d => Directory.EnumerateFiles(d, "*.dll"))
    .Where(p =>
    {
        string fn = Path.GetFileName(p);
        return fn.StartsWith("MediaBrowser.", StringComparison.OrdinalIgnoreCase)
            || fn.StartsWith("Jellyfin.", StringComparison.OrdinalIgnoreCase)
            || fn.StartsWith("Emby.", StringComparison.OrdinalIgnoreCase);
    })
    .DistinctBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase)
    .ToList();

var assemblies = new List<Assembly>();
foreach (var dll in dllPaths)
{
    try { assemblies.Add(alc.LoadFromAssemblyPath(dll)); }
    catch { /* skip unloadable */ }
}

var allTypes = assemblies.SelectMany(GetLoadableTypes).ToList();

if (mode == "search")
{
    var matches = allTypes
        .Where(t => t.IsPublic && (t.FullName?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
        .OrderBy(t => t.FullName)
        .Take(40)
        .ToList();

    foreach (var t in matches)
        Console.WriteLine($"{GetKind(t)} {t.FullName} [{t.Assembly.GetName().Name}]");

    if (matches.Count == 0)
        Console.WriteLine($"No public types matching '{query}'.");
    return 0;
}

if (mode == "type")
{
    var target = allTypes.FirstOrDefault(t => string.Equals(t.FullName, query, StringComparison.OrdinalIgnoreCase))
              ?? allTypes.FirstOrDefault(t => string.Equals(t.Name, query, StringComparison.OrdinalIgnoreCase)
                                           || string.Equals(t.Name.Split('`')[0], query, StringComparison.OrdinalIgnoreCase))
              ?? allTypes.FirstOrDefault(t => t.FullName?.EndsWith("." + query, StringComparison.OrdinalIgnoreCase) == true);

    if (target == null)
    {
        Console.WriteLine($"Type '{query}' not found.");
        return 2;
    }

    Console.WriteLine($"{GetKind(target)} {FormatType(target)} [{target.Assembly.GetName().Name}]");
    if (target.BaseType != null && target.BaseType != typeof(object) && target.BaseType != typeof(ValueType) && target.BaseType != typeof(Enum))
        Console.WriteLine($"  base: {FormatType(target.BaseType)}");

    var ifaces = target.GetInterfaces().Select(FormatType).Take(8).ToList();
    if (ifaces.Count > 0)
        Console.WriteLine($"  impl: {string.Join(", ", ifaces)}");

    if (target.IsEnum)
    {
        Console.WriteLine("  values: " + string.Join(", ", Enum.GetNames(target)));
        return 0;
    }

    var flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
    if (filter != null)
        flags &= ~BindingFlags.DeclaredOnly; // include inherited members when filtering

    foreach (var ctor in target.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
    {
        if (!ctor.IsPublic && !ctor.IsFamily) continue;
        string pars = string.Join(", ", ctor.GetParameters().Select(p => $"{FormatType(p.ParameterType)} {p.Name}"));
        Console.WriteLine($"  ctor({pars})");
    }

    foreach (var prop in target.GetProperties(flags).OrderBy(p => p.Name))
    {
        var getter = prop.GetMethod;
        if (getter == null || (!getter.IsPublic && !getter.IsFamily)) continue;
        if (filter != null && !prop.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
        string setStr = prop.SetMethod is { IsPublic: true } ? "get; set;" : "get;";
        Console.WriteLine($"  prop {FormatType(prop.PropertyType)} {prop.Name} {{ {setStr} }}");
    }

    foreach (var ev in target.GetEvents(flags).OrderBy(e => e.Name))
    {
        if (filter != null && !ev.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
        Console.WriteLine($"  event {FormatType(ev.EventHandlerType!)} {ev.Name}");
    }

    foreach (var m in target.GetMethods(flags).Where(m => !m.IsSpecialName).OrderBy(m => m.Name))
    {
        if (!m.IsPublic && !m.IsFamily) continue;
        if (filter != null && !m.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
        string pars = string.Join(", ", m.GetParameters().Select(p => $"{FormatType(p.ParameterType)} {p.Name}"));
        Console.WriteLine($"  {FormatType(m.ReturnType)} {m.Name}({pars})");
    }

    return 0;
}

return 1;

static string FindBestDllDir(string repoRoot)
{
    string testBin = Path.Combine(repoRoot, "tests", "Jellyfin.Plugin.Renamer.Tests", "bin", "Debug", "net10.0");
    if (Directory.Exists(testBin)) return testBin;
    string srcBin = Path.Combine(repoRoot, "src", "Jellyfin.Plugin.Renamer", "bin", "Debug", "net10.0");
    return srcBin;
}

static IEnumerable<Type> GetLoadableTypes(Assembly asm)
{
    try { return asm.GetTypes(); }
    catch (ReflectionTypeLoadException ex) { return ex.Types.Where(t => t != null)!; }
    catch { return Array.Empty<Type>(); }
}

static string GetKind(Type t)
{
    if (t.IsEnum) return "enum";
    if (t.IsInterface) return "interface";
    if (t.IsValueType) return "struct";
    if (t.IsAbstract && t.IsSealed) return "static class";
    if (t.IsAbstract) return "abstract class";
    return "class";
}

static string FormatType(Type t)
{
    if (t.IsByRef) return "ref " + FormatType(t.GetElementType()!);
    if (t.IsArray) return FormatType(t.GetElementType()!) + "[]";
    if (!t.IsGenericType)
    {
        return t.Name switch
        {
            "Void" => "void",
            "String" => "string",
            "Boolean" => "bool",
            "Int32" => "int",
            "Int64" => "long",
            "Double" => "double",
            "Object" => "object",
            "Guid" => "Guid",
            _ => t.FullName ?? t.Name
        };
    }
    string baseName = t.Name.Split('`')[0];
    string genArgs = string.Join(", ", t.GetGenericArguments().Select(FormatType));
    return $"{baseName}<{genArgs}>";
}
