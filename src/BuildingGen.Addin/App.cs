using System.Reflection;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Autodesk.Revit.UI;
using BuildingGen.Addin.UI;

namespace BuildingGen.Addin;

public sealed class App : IExternalApplication
{
    private const string TabName = "AEC";
    private const string PanelName = "Генератор";

    private static GenerateHandler? _handler;
    private static ExternalEvent? _event;
    private static GeneratorWindow? _window;

    public Result OnStartup(UIControlledApplication application)
    {
        try
        {
            try
            {
                application.CreateRibbonTab(TabName);
            }
            catch (Exception)
            {
                // The tab already exists, for example from another add-in.
            }

            var panel = application.GetRibbonPanels(TabName).FirstOrDefault(p => p.Name == PanelName)
                        ?? application.CreateRibbonPanel(TabName, PanelName);

            var data = new PushButtonData(
                "BuildingGen.Show",
                "Генератор\nбудівлі",
                Assembly.GetExecutingAssembly().Location,
                typeof(ShowWindowCommand).FullName)
            {
                ToolTip = "Генератор будівлі за параметрами",
                LongDescription = "Відкриває вікно, де задаються поверхи, контур і крок колон. "
                                  + "Revit будує рівні, стіни, перекриття, осі та колони.",
                LargeImage = DrawIcon(32),
                Image = DrawIcon(16)
            };
            panel.AddItem(data);
            return Result.Succeeded;
        }
        catch (Exception ex)
        {
            TaskDialog.Show("Генератор будівлі", "Не вдалося створити кнопку на стрічці: " + ex.Message);
            return Result.Failed;
        }
    }

    public Result OnShutdown(UIControlledApplication application)
    {
        try
        {
            _window?.Close();
        }
        catch (Exception)
        {
            // Revit is closing anyway.
        }

        _window = null;
        _event?.Dispose();
        _event = null;
        _handler = null;
        return Result.Succeeded;
    }

    /// <summary>Called from an external command, which is a valid API context for creating the ExternalEvent.</summary>
    internal static void ShowWindow(UIApplication uiApp)
    {
        if (_window is not null)
        {
            if (_window.WindowState == WindowState.Minimized)
            {
                _window.WindowState = WindowState.Normal;
            }

            _window.Activate();
            return;
        }

        if (_handler is null || _event is null)
        {
            _handler = new GenerateHandler();
            _event = ExternalEvent.Create(_handler);
            _handler.Attach(_event);
        }

        var window = new GeneratorWindow(_handler);
        _ = new WindowInteropHelper(window) { Owner = uiApp.MainWindowHandle };
        window.Closed += (_, _) => _window = null;
        _window = window;
        window.Show();
    }

    private static BitmapSource DrawIcon(int size)
    {
        var s = size / 32.0;
        var body = new SolidColorBrush(Color.FromRgb(0x2F, 0x6D, 0xB5));
        var window = new SolidColorBrush(Color.FromRgb(0xE8, 0xF1, 0xFA));
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(body, null, new Rect(5 * s, 3 * s, 22 * s, 26 * s));
            for (var row = 0; row < 4; row++)
            {
                for (var col = 0; col < 3; col++)
                {
                    dc.DrawRectangle(window, null, new Rect((8 + col * 6) * s, (6 + row * 6) * s, 4 * s, 4 * s));
                }
            }
        }

        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }
}
