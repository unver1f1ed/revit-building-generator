using System.Diagnostics;

namespace BuildingGen.Addin;

/// <summary>
/// Cheap phase timing. Set the environment variable BUILDINGGEN_TRACE=1 before starting Revit,
/// then watch the output with DebugView or the Visual Studio output window.
/// </summary>
internal static class BuildTrace
{
    private static readonly bool Enabled = Environment.GetEnvironmentVariable("BUILDINGGEN_TRACE") == "1";

    public static Stopwatch Start() => Stopwatch.StartNew();

    /// <summary>Writes the time since the previous phase and restarts the stopwatch.</summary>
    public static void Phase(string name, Stopwatch watch)
    {
        if (Enabled)
        {
            Trace.WriteLine($"[BuildingGen] {name}: {watch.ElapsedMilliseconds} ms");
        }

        watch.Restart();
    }
}
