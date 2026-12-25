using System.Collections;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using HarmonyLib;

// args: Game2 folder, SE2GridLink.dll, number of the first refused change of code (0: none), how many are refused in a row
internal static class Program
{
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static int _first, _count, _calls;
    private static bool _armed;

    // In the place of Windows: the same exception at the same place, before anything is changed.
    private static void Refuse()
    {
        if (_armed && ++_calls >= _first && _first > 0 && _calls < _first + _count)
            throw new Win32Exception(0);
    }

    private static int Main(string[] a)
    {
        string game = a[0], plugin = a[1];
        _first = int.Parse(a[2]);
        _count = int.Parse(a[3]);
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
        {
            var name = new AssemblyName(e.Name).Name;
            if (name == "0Harmony") return typeof(Harmony).Assembly;
            var file = Path.Combine(game, name + ".dll");
            return File.Exists(file) ? Assembly.LoadFrom(file) : null;
        };
        new Harmony("test.refuse").Patch(typeof(Harmony).Assembly.GetType("MonoMod.Core.Platforms.Systems.WindowsSystem", true).GetMethod("PatchData", Any),
            prefix: new HarmonyMethod(typeof(Program).GetMethod(nameof(Refuse), Any)));
        var ours = Assembly.LoadFrom(plugin);
        var feature = ours.GetType("SE2Core.Feature", true);
        var step = ours.GetType("SE2GridLink.HookRetry")?.GetMethod("Step", Any);
        var harmony = new Harmony("se2.gridlink");

        _armed = true;
        feature.GetMethod("InstallAll", Any).Invoke(null, [harmony]);
        int tries = 0;
        while (step != null && !(bool)step.Invoke(null, [harmony]))
            if (++tries > 50) { Console.WriteLine("FAIL it never ends"); return 1; }
        _armed = false;

        var wrong = new List<string>();
        var features = ((IEnumerable)feature.GetProperty("All", Any).GetValue(null)).Cast<object>().ToList();
        int on = features.Count(f => (bool)feature.GetProperty("On", Any).GetValue(f));
        var expected = features.SelectMany(f => ((IEnumerable)feature.GetField("_applied", Any).GetValue(f)).Cast<(MethodBase, MethodInfo)>()).ToList();
        var guard = feature.GetMethod("Guard", Any);
        var detours = (IDictionary)typeof(Harmony).Assembly.GetType("HarmonyLib.PatchTools", true).GetField("detours", Any).GetValue(null);
        int hooks = 0;
        foreach (var target in Harmony.GetAllPatchedMethods().ToList())
        {
            var info = Harmony.GetPatchInfo(target);
            var mine = info.Prefixes.Concat(info.Postfixes).Where(p => p.owner == harmony.Id).ToList();
            var guards = info.Finalizers.Count(p => p.owner == harmony.Id && p.PatchMethod == guard);
            hooks += mine.Count;
            if (mine.Count == 0) continue;
            if (mine.GroupBy(p => p.PatchMethod).Any(g => g.Count() > 1)) wrong.Add($"{target.Name}: hooked twice");
            if (guards != 1) wrong.Add($"{target.Name}: {guards} guards");
            if (!(bool)detours[target].GetType().GetProperty("IsApplied", Any).GetValue(detours[target])) wrong.Add($"{target.Name}: listed, not active");
        }
        foreach (var (target, patch) in expected)
            if (Harmony.GetPatchInfo(target) is not { } info || !info.Prefixes.Concat(info.Postfixes).Any(p => p.owner == harmony.Id && p.PatchMethod == patch))
                wrong.Add($"{target.Name}: feature is on, hook is missing");
        if (step != null && on != features.Count && tries < 10) wrong.Add("gave up early");
        if (hooks != expected.Count) wrong.Add($"{hooks} hooks for {expected.Count} wanted");
        Console.WriteLine($"{(wrong.Count == 0 ? "OK" : "FAIL")} refused {_first}+{_count}: {on} of {features.Count} on, {hooks} hooks, {tries} tries, {_calls} changes {string.Join("; ", wrong)}");
        return wrong.Count == 0 ? 0 : 1;
    }
}
