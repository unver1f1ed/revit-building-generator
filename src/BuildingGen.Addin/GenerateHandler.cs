using System.Diagnostics;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BuildingGen.Core;

namespace BuildingGen.Addin;

/// <summary>Runs build and clear requests in Revit's API context through an ExternalEvent.</summary>
internal sealed class GenerateHandler : IExternalEventHandler, IBuildingService
{
    private readonly object _lock = new();
    private ExternalEvent? _event;
    private Request? _pending;

    public event Action<BuildResult>? Completed;

    internal void Attach(ExternalEvent externalEvent) => _event = externalEvent;

    public void RequestBuild(BuildingParameters parameters, DisplayOptions display) =>
        Enqueue(new Request(BuildAction.Build, parameters, display));

    /// <summary>
    /// The latest request wins, but recoloring never replaces a pending build or clear:
    /// it joins a pending build and is dropped after a pending clear.
    /// </summary>
    public void RequestDisplay(DisplayOptions display)
    {
        lock (_lock)
        {
            switch (_pending?.Action)
            {
                case BuildAction.Build:
                    _pending = _pending with { Display = display };
                    return;
                case BuildAction.Clear:
                    return;
                default:
                    _pending = new Request(BuildAction.Display, null, display);
                    break;
            }
        }

        _event?.Raise();
    }

    public void RequestClear() => Enqueue(new Request(BuildAction.Clear, null, null));

    public string GetName() => "BuildingGen.GenerateHandler";

    public void Execute(UIApplication app)
    {
        Request? request;
        lock (_lock)
        {
            request = _pending;
            _pending = null;
        }

        if (request is null)
        {
            return;
        }

        var watch = Stopwatch.StartNew();
        BuildResult result;
        try
        {
            result = Run(app, request);
        }
        catch (Exception ex)
        {
            result = Failure(request.Action, ex is BuildFailure ? ex.Message : "Помилка Revit: " + ex.Message);
        }

        watch.Stop();
        Publish(result with { ElapsedMs = watch.ElapsedMilliseconds });

        // A request that arrived while this one ran must not be lost, even if Raise was coalesced.
        bool again;
        lock (_lock)
        {
            again = _pending is not null;
        }

        if (again)
        {
            _event?.Raise();
        }
    }

    private void Enqueue(Request request)
    {
        lock (_lock)
        {
            _pending = request;
        }

        _event?.Raise();
    }

    private void Publish(BuildResult result)
    {
        try
        {
            Completed?.Invoke(result);
        }
        catch (Exception)
        {
            // A faulty subscriber must not break the handler.
        }
    }

    private static BuildResult Run(UIApplication app, Request request)
    {
        var uiDoc = app.ActiveUIDocument ?? throw new BuildFailure("Немає відкритого проєкту. Відкрий проєкт Revit.");
        var doc = uiDoc.Document;
        if (doc.IsFamilyDocument)
        {
            throw new BuildFailure("Відкрито редактор сімейств. Відкрий проєкт Revit.");
        }

        if (doc.IsReadOnly)
        {
            throw new BuildFailure("Документ доступний лише для читання. Модель змінити не можна.");
        }

        if (request.Action == BuildAction.Clear)
        {
            var deleted = RevitBuilder.Clear(uiDoc);
            return new BuildResult(BuildAction.Clear, null, [], 0, 0, deleted, 0);
        }

        if (request.Action == BuildAction.Display)
        {
            var colored = RevitBuilder.Recolor(doc, request.Display!);
            // Revit changes fill colors on a dark canvas. The theme is a setting of the user, so it is only a hint.
            string[] hints = request.Display!.Mode != ColorMode.None && UIThemeManager.CurrentCanvasTheme == UITheme.Dark
                ? ["На темному полотні Revit змінює відтінки. Точні кольори: вкладка View, кнопка Canvas Theme."]
                : [];
            return new BuildResult(BuildAction.Display, null, hints, 0, 0, colored, 0);
        }

        var parameters = request.Parameters!;
        var errors = ParameterValidator.Validate(parameters);
        if (errors.Count > 0)
        {
            throw new BuildFailure(string.Join("\n", errors));
        }

        var layout = LayoutCalculator.Calculate(parameters);
        var outcome = RevitBuilder.Build(uiDoc, parameters, layout, request.Display!);
        return new BuildResult(BuildAction.Build, null, outcome.Warnings, parameters.Floors, layout.TotalArea,
            outcome.ElementCount, 0);
    }

    private static BuildResult Failure(BuildAction action, string error) =>
        new(action, error, [], 0, 0, 0, 0);

    private sealed record Request(BuildAction Action, BuildingParameters? Parameters, DisplayOptions? Display);
}
