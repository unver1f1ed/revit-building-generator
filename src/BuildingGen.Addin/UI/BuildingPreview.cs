using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using BuildingGen.Core;

namespace BuildingGen.Addin.UI;

/// <summary>What the preview shows.</summary>
/// <param name="Colors">[floor][wall] like FloorPlan.Walls, null for plain materials.</param>
/// <param name="Sun">Unit vector towards the sun: east, north, up.</param>
public sealed record PreviewScene(
    BuildingParameters Parameters,
    BuildingLayout Layout,
    IReadOnlyList<DetailGroup> Details,
    IReadOnlyList<IReadOnlyList<Rgb>>? Colors,
    Neighbor? Neighbor,
    (double East, double North, double Up) Sun);

/// <summary>A light 3D picture of the building, drawn without Revit. Drag to turn, wheel to zoom, double click to reset.</summary>
public sealed class BuildingPreview : Border
{
    public static readonly DependencyProperty SceneProperty = DependencyProperty.Register(
        nameof(Scene), typeof(PreviewScene), typeof(BuildingPreview),
        new PropertyMetadata(null, (d, e) => ((BuildingPreview)d).OnSceneChanged(e.OldValue as PreviewScene)));

    /// <summary>Every change of this number plays the floor by floor growth once.</summary>
    public static readonly DependencyProperty GrowthProperty = DependencyProperty.Register(
        nameof(Growth), typeof(int), typeof(BuildingPreview),
        new PropertyMetadata(0, (d, _) => ((BuildingPreview)d).StartGrowth()));

    private const double DefaultYaw = -58;
    private const double DefaultPitch = 22;
    private const double NeighborYaw = -18;
    private const double NeighborPitch = 28;
    private const double FieldOfView = 32;
    private const double GrowthSeconds = 1.8;

    /// <summary>The sun is never drawn lower than this, otherwise the shadow would be endless.</summary>
    private const double MinShadowTan = 0.12;

    // Small steps that keep faces lying on each other from flickering, meters.
    private const double OpeningOffset = 0.08;
    private const double BandOffset = 0.12;
    private const double BandHeight = 0.3;

    /// <summary>The preview draws walls without thickness. Details start just outside the painted windows.</summary>
    internal static readonly DetailSizes Sizes = new(WallHalf: 0.06);

    /// <summary>With more bodies than this only the large ones are drawn.</summary>
    private const int MaxPrisms = 5000;

    private static readonly Material BandMaterial = Paint(250, 250, 248);
    private static readonly Material SlabMaterial = Paint(214, 218, 224);
    private static readonly Material GlassMaterial = Paint(104, 163, 206);
    private static readonly Material MullionMaterial = Paint(225, 236, 245);
    private static readonly Material WindowMaterial = Paint(52, 74, 102);
    private static readonly Material DoorMaterial = Paint(110, 66, 38);
    private static readonly Material NeighborMaterial = Paint(176, 184, 196);
    private static readonly Material GroundMaterial = Flat(224, 231, 224);
    private static readonly Color ShadowColor = Color.FromRgb(170, 180, 178);
    private static readonly Material NorthMaterial = Flat(179, 38, 30);

    private static readonly Dictionary<DetailMaterial, Material> DetailMaterials = new()
    {
        [DetailMaterial.Metal] = Paint(66, 73, 82),
        [DetailMaterial.Aluminium] = MullionMaterial,
        [DetailMaterial.Railing] = Paint(176, 208, 224),
        [DetailMaterial.Roof] = Paint(140, 144, 150),
        [DetailMaterial.Deck] = Paint(158, 124, 92),
        [DetailMaterial.Paving] = Paint(206, 206, 202),
        [DetailMaterial.Foliage] = Paint(98, 146, 84),
        [DetailMaterial.Bark] = Paint(112, 84, 62),
    };

    private static readonly Dictionary<FacadeTone, (Material Wall, Material Ground, Material Trim)> ToneMaterials =
        Enum.GetValues<FacadeTone>().ToDictionary(t => t, t =>
        {
            var colors = ToneColors.Of(t);
            return (Paint(colors.Wall), Paint(colors.Ground), Paint(colors.Trim));
        });

    private readonly PerspectiveCamera _camera = new() { FieldOfView = FieldOfView, UpDirection = new Vector3D(0, 0, 1) };
    private readonly ModelVisual3D _root = new();
    private readonly Viewport3D _viewport = new() { ClipToBounds = true };
    private readonly DispatcherTimer _growthTimer = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private DateTime _growthStart;
    private int _shownFloors = int.MaxValue;
    private double _yaw = DefaultYaw;
    private double _pitch = DefaultPitch;
    private double _zoom = 1;
    private Point3D _center;
    private double _radius = 30;
    private Point _lastMouse;

    public BuildingPreview()
    {
        Background = new LinearGradientBrush(Color.FromRgb(205, 222, 240), Color.FromRgb(244, 247, 250), 90);
        Cursor = Cursors.SizeAll;
        _viewport.Camera = _camera;
        _viewport.IsHitTestVisible = false;
        _viewport.Children.Add(_root);
        Child = _viewport;
        _growthTimer.Tick += OnGrowthTick;
        Unloaded += (_, _) => _growthTimer.Stop();
    }

    public PreviewScene? Scene
    {
        get => (PreviewScene?)GetValue(SceneProperty);
        set => SetValue(SceneProperty, value);
    }

    public int Growth
    {
        get => (int)GetValue(GrowthProperty);
        set => SetValue(GrowthProperty, value);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            ResetCamera();
            PlaceCamera();
        }
        _lastMouse = e.GetPosition(this);
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!IsMouseCaptured)
            return;
        var now = e.GetPosition(this);
        _yaw -= (now.X - _lastMouse.X) * 0.5;
        _pitch = Math.Clamp(_pitch + (now.Y - _lastMouse.Y) * 0.4, 3, 88);
        _lastMouse = now;
        PlaceCamera();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        _zoom = Math.Clamp(_zoom * (e.Delta > 0 ? 0.88 : 1.14), 0.35, 2.5);
        PlaceCamera();
        e.Handled = true;
    }

    private void OnSceneChanged(PreviewScene? old)
    {
        // Seen from the south the neighbor would hide the building.
        if (old is not null && (old.Neighbor is null) != (Scene?.Neighbor is null))
            ResetCamera();
        Rebuild();
    }

    private void ResetCamera() =>
        (_yaw, _pitch, _zoom) = Scene?.Neighbor is null ? (DefaultYaw, DefaultPitch, 1.0) : (NeighborYaw, NeighborPitch, 1.0);

    private void StartGrowth()
    {
        if (Scene is null)
            return;
        _growthStart = DateTime.UtcNow;
        _shownFloors = 0;
        Rebuild();
        _growthTimer.Start();
    }

    private void OnGrowthTick(object? sender, EventArgs e)
    {
        var total = Scene?.Layout.Floors.Count ?? 0;
        var floors = (int)((DateTime.UtcNow - _growthStart).TotalSeconds / GrowthSeconds * total);
        if (floors >= total)
        {
            _growthTimer.Stop();
            floors = int.MaxValue;
        }
        if (floors == _shownFloors)
            return;
        _shownFloors = floors;
        Rebuild();
    }

    private void Rebuild()
    {
        if (Scene is not { } scene || scene.Layout.Floors.Count == 0)
        {
            _root.Content = null;
            return;
        }

        var floors = scene.Layout.Floors;
        var points = floors.SelectMany(f => f.Outline).ToList();
        double left = points.Min(p => p.X), right = points.Max(p => p.X);
        double south = points.Min(p => p.Y), north = points.Max(p => p.Y);
        var height = floors[^1].Elevation + floors[^1].Height;
        var neighbor = scene.Neighbor?.Outline(scene.Layout);
        if (neighbor is not null)
            south = neighbor.Min(p => p.Y);

        double middleX = (left + right) / 2, middleY = (south + north) / 2;
        var plan = Math.Sqrt(Math.Pow(right - left, 2) + Math.Pow(north - south, 2)) / 2;
        var top = Math.Max(height, scene.Neighbor?.Height ?? 0);
        _center = new Point3D(middleX, middleY, top * 0.46);
        _radius = Math.Max(Math.Sqrt(plan * plan + top * top / 4), 16);

        var batches = new Dictionary<Material, Batch>();
        Batch Of(Material material)
        {
            if (!batches.TryGetValue(material, out var batch))
                batches[material] = batch = new Batch();
            return batch;
        }

        var groundRadius = plan * 1.35 + height * 0.45 + 6;
        var ground = Circle(middleX, middleY, groundRadius);
        var level = BuildingDetails.GroundLevel(scene.Parameters);
        Of(GroundMaterial).Fan(ground, level - 0.02);
        AddNorthArrow(Of(NorthMaterial), middleX, middleY + groundRadius * 0.86, groundRadius * 0.07, level + 0.06);

        var colorMaterials = new Dictionary<Rgb, Material>();
        var shown = Math.Min(floors.Count, _shownFloors);
        for (var i = 0; i < shown; i++)
            AddFloor(floors[i], i, scene, Of, colorMaterials, i == shown - 1);
        AddDetails(scene, shown, Of);

        if (neighbor is not null)
        {
            var box = Of(NeighborMaterial);
            for (var i = 0; i < neighbor.Length; i++)
                box.Wall(neighbor[i], neighbor[(i + 1) % neighbor.Length], level, scene.Neighbor!.Height, 0);
            box.Fan(neighbor, scene.Neighbor!.Height);
        }

        var group = new Model3DGroup();
        var light = AddLights(group, scene);
        if (scene.Sun.Up > 0)
            AddShadow(Of(ShadowMaterial(light)), scene, shown, neighbor, ground, level);
        foreach (var (material, batch) in batches)
        {
            if (batch.ToModel(material) is { } model)
                group.Children.Add(model);
        }
        group.Freeze();
        _root.Content = group;
        PlaceCamera();
    }

    private static void AddDetails(PreviewScene scene, int shown, Func<Material, Batch> of)
    {
        var tone = ToneMaterials[scene.Parameters.Tone];
        var many = scene.Details.Sum(g => g.Prisms.Count) > MaxPrisms;
        foreach (var group in scene.Details.Where(g => g.Floor < shown))
        foreach (var prism in group.Prisms)
        {
            // The round ground of the preview replaces the lawn.
            if (prism.Material == DetailMaterial.Lawn || (many && prism.Hole is null && group.Kind == DetailKind.Facade && group.Floor > 0))
                continue;
            var material = prism.Material switch
            {
                DetailMaterial.Wall => tone.Wall,
                DetailMaterial.Plinth => tone.Ground,
                DetailMaterial.Trim => tone.Trim,
                _ => DetailMaterials[prism.Material],
            };
            of(material).Prism(prism);
        }
    }

    private static void AddFloor(FloorPlan floor, int index, PreviewScene scene,
        Func<Material, Batch> of, Dictionary<Rgb, Material> colorMaterials, bool roof)
    {
        var colors = scene.Colors;
        var details = scene.Parameters.Details;
        var tone = ToneMaterials[scene.Parameters.Tone];
        double bottom = floor.Elevation, top = floor.Elevation + floor.Height;
        // While the sun is being counted the colors can belong to the previous shape.
        var floorColors = colors is not null && index < colors.Count && colors[index].Count == floor.Walls.Count
            ? colors[index]
            : null;
        for (var w = 0; w < floor.Walls.Count; w++)
        {
            var wall = floor.Walls[w];
            var glass = wall.Fill == WallFill.Glass;
            var material = glass ? GlassMaterial : index == 0 ? tone.Ground : tone.Wall;
            if (floorColors is not null)
            {
                var color = floorColors[w];
                if (!colorMaterials.TryGetValue(color, out material!))
                    colorMaterials[color] = material = Paint(color.R, color.G, color.B);
            }
            of(material).Wall(wall.Start, wall.End, bottom, top, 0);

            double dx = wall.End.X - wall.Start.X, dy = wall.End.Y - wall.Start.Y;
            var length = Math.Sqrt(dx * dx + dy * dy);
            if (length < 1e-6)
                continue;
            PlanPoint At(double offset) => new(wall.Start.X + dx * offset / length, wall.Start.Y + dy * offset / length);

            if (glass)
            {
                var parts = details ? 1 : BuildingDetails.PanelCount(length);
                for (var k = 1; k < parts; k++)
                {
                    var middle = length * k / parts;
                    of(MullionMaterial).Wall(At(middle - 0.1), At(middle + 0.1), bottom, top, OpeningOffset);
                }
            }
            foreach (var opening in wall.Openings)
            {
                var window = opening.Kind == OpeningKind.Window;
                var half = window ? BuildingMetrics.WindowWidth / 2 : 0.6;
                var low = window ? bottom + Math.Min(0.9, floor.Height - BuildingMetrics.WindowHeight - 0.2) : bottom;
                var high = window ? low + BuildingMetrics.WindowHeight : bottom + 2.2;
                of(opening.Kind == OpeningKind.Door ? DoorMaterial : WindowMaterial)
                    .Wall(At(opening.Offset - half), At(opening.Offset + half), low, high, OpeningOffset);
            }
            // The edge of the slab draws the line between floors.
            if (details)
                continue;
            if (index > 0)
                of(BandMaterial).Wall(wall.Start, wall.End, bottom, bottom + BandHeight, BandOffset);
            if (roof)
                of(BandMaterial).Wall(wall.Start, wall.End, top - BandHeight, top, BandOffset);
        }

        var triangles = Triangulation.Triangulate(floor.Outline);
        of(SlabMaterial).Polygon(floor.Outline, triangles, top);
        if (index > 0)
            of(SlabMaterial).Polygon(floor.Outline, triangles, bottom);
    }

    /// <summary>Drops every wall and slab onto the ground along the sun ray. Only the ground shows the shadow.</summary>
    private static void AddShadow(Batch shadow, PreviewScene scene, int shown, PlanPoint[]? neighbor, PlanPoint[] ground,
        double level)
    {
        var sun = scene.Sun;
        var horizontal = Math.Sqrt(sun.East * sun.East + sun.North * sun.North);
        if (horizontal < 1e-6)
            return;
        var perMeter = 1 / Math.Max(sun.Up / horizontal, MinShadowTan);
        double shiftX = -sun.East / horizontal * perMeter, shiftY = -sun.North / horizontal * perMeter;

        foreach (var floor in scene.Layout.Floors.Take(shown))
            Cast(floor.Outline, floor.Elevation, floor.Elevation + floor.Height);
        if (neighbor is not null)
            Cast(neighbor, 0, scene.Neighbor!.Height);
        foreach (var crown in scene.Details.Where(g => g.Kind == DetailKind.Trees).SelectMany(g => g.Prisms))
            Cast(crown.Outline, crown.Bottom, crown.Top);

        void Cast(IReadOnlyList<PlanPoint> outline, double bottom, double top)
        {
            for (var i = 0; i < outline.Count; i++)
            {
                PlanPoint a = outline[i], b = outline[(i + 1) % outline.Count];
                Add([Drop(a, bottom), Drop(b, bottom), Drop(b, top), Drop(a, top)]);
            }
            var t = Triangulation.Triangulate(outline);
            for (var i = 0; i < t.Count; i += 3)
                Add([Drop(outline[t[i]], top), Drop(outline[t[i + 1]], top), Drop(outline[t[i + 2]], top)]);
        }

        PlanPoint Drop(PlanPoint p, double z) => new(p.X + shiftX * (z - level), p.Y + shiftY * (z - level));

        void Add(PlanPoint[] polygon)
        {
            var clipped = ClipToConvex(polygon, ground);
            if (clipped.Count < 3)
                return;
            // All pieces must face up, or overlapping ones would be lit differently.
            if (SignedArea(clipped) < 0)
                clipped.Reverse();
            // Above the paving, which is the highest flat part of the ground.
            shadow.Fan(clipped, level + 0.08);
        }
    }

    private static double SignedArea(List<PlanPoint> polygon)
    {
        var sum = 0.0;
        for (var i = 0; i < polygon.Count; i++)
        {
            PlanPoint a = polygon[i], b = polygon[(i + 1) % polygon.Count];
            sum += a.X * b.Y - b.X * a.Y;
        }
        return sum / 2;
    }

    /// <summary>
    /// Shadow pieces overlap, so the paint must not glow. It is made brighter by as much as the light darkens it.
    /// </summary>
    private static Material ShadowMaterial(double light)
    {
        byte Boost(byte value) => (byte)Math.Min(255, value / light);
        return Paint(Boost(ShadowColor.R), Boost(ShadowColor.G), Boost(ShadowColor.B));
    }

    /// <summary>Keeps the part of a convex polygon inside a counter-clockwise convex one.</summary>
    private static List<PlanPoint> ClipToConvex(IReadOnlyList<PlanPoint> polygon, PlanPoint[] clip)
    {
        var result = polygon.ToList();
        for (var i = 0; i < clip.Length && result.Count > 0; i++)
        {
            PlanPoint a = clip[i], b = clip[(i + 1) % clip.Length];
            double Side(PlanPoint p) => (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);
            var input = result;
            result = [];
            for (var k = 0; k < input.Count; k++)
            {
                PlanPoint p = input[k], q = input[(k + 1) % input.Count];
                double sideP = Side(p), sideQ = Side(q);
                if (sideP >= 0)
                    result.Add(p);
                if (sideP >= 0 != sideQ >= 0)
                {
                    var t = sideP / (sideP - sideQ);
                    result.Add(new PlanPoint(p.X + (q.X - p.X) * t, p.Y + (q.Y - p.Y) * t));
                }
            }
        }
        return result;
    }

    /// <summary>Returns how bright a horizontal surface gets, 0..1.</summary>
    private static double AddLights(Model3DGroup group, PreviewScene scene)
    {
        var level = 0.0;
        if (scene.Colors is not null)
        {
            // Almost flat, so a wall can be compared with the legend.
            Ambient(215, 215, 215);
            Directional(40, 40, 40, new Vector3D(0.5, 1, -0.7));
            return level;
        }

        if (scene.Sun.Up > 0)
        {
            Ambient(140, 144, 152);
            Directional(118, 112, 100, new Vector3D(-scene.Sun.East, -scene.Sun.North, -Math.Max(scene.Sun.Up, 0.25)));
        }
        else
        {
            Ambient(92, 100, 124);
        }
        Directional(34, 36, 42, new Vector3D(-0.6, 1, -0.5));
        return level;

        void Ambient(byte r, byte g, byte b)
        {
            group.Children.Add(new AmbientLight(Color.FromRgb(r, g, b)));
            level += g / 255.0;
        }

        void Directional(byte r, byte g, byte b, Vector3D direction)
        {
            group.Children.Add(new DirectionalLight(Color.FromRgb(r, g, b), direction));
            level += g / 255.0 * -direction.Z / direction.Length;
        }
    }

    private static void AddNorthArrow(Batch batch, double x, double y, double size, double z)
    {
        var tip = new PlanPoint(x, y + size);
        var notch = new PlanPoint(x, y - size * 0.5);
        batch.Fan([tip, new(x - size * 0.7, y - size), notch], z);
        batch.Fan([tip, notch, new(x + size * 0.7, y - size)], z);
    }

    private static PlanPoint[] Circle(double x, double y, double radius) =>
        Enumerable.Range(0, 48).Select(i => i * Math.PI / 24)
            .Select(a => new PlanPoint(x + radius * Math.Cos(a), y + radius * Math.Sin(a))).ToArray();

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        PlaceCamera();
    }

    private void PlaceCamera()
    {
        double yaw = _yaw * Math.PI / 180, pitch = _pitch * Math.PI / 180;
        // The field of view is horizontal, so a wide low area needs more distance.
        var aspect = ActualWidth > 0 && ActualHeight > 0 ? ActualWidth / ActualHeight : 1;
        var distance = _radius / Math.Sin(FieldOfView / 2 * Math.PI / 180) * Math.Max(1, aspect) * 1.06 * _zoom;
        var back = new Vector3D(Math.Cos(pitch) * Math.Cos(yaw), Math.Cos(pitch) * Math.Sin(yaw), Math.Sin(pitch));
        _camera.Position = _center + back * distance;
        _camera.LookDirection = -back * distance;
        _camera.NearPlaneDistance = Math.Max(distance - _radius * 3, distance * 0.05);
        _camera.FarPlaneDistance = distance + _radius * 6;
    }

    private static Material Paint(Rgb color) => Paint(color.R, color.G, color.B);

    private static Material Paint(byte r, byte g, byte b)
    {
        var material = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(r, g, b)));
        material.Freeze();
        return material;
    }

    /// <summary>Looks the same in any light.</summary>
    private static Material Flat(byte r, byte g, byte b)
    {
        var material = new MaterialGroup
        {
            Children =
            {
                new DiffuseMaterial(Brushes.Black),
                new EmissiveMaterial(new SolidColorBrush(Color.FromRgb(r, g, b)))
            }
        };
        material.Freeze();
        return material;
    }

    /// <summary>Faces of one material. Each face has its own vertices, so the shading is flat.</summary>
    private sealed class Batch
    {
        private readonly Point3DCollection _points = [];
        private readonly Int32Collection _indices = [];

        /// <summary>Upright face over a plan line, moved outwards (to the right of the line) by the offset.</summary>
        public void Wall(PlanPoint a, PlanPoint b, double bottom, double top, double offset)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y;
            var length = Math.Sqrt(dx * dx + dy * dy);
            if (length < 1e-6)
                return;
            double ox = dy / length * offset, oy = -dx / length * offset;
            Add(new Point3D(a.X + ox, a.Y + oy, bottom), new Point3D(b.X + ox, b.Y + oy, bottom),
                new Point3D(b.X + ox, b.Y + oy, top), new Point3D(a.X + ox, a.Y + oy, top));
        }

        public void Polygon(IReadOnlyList<PlanPoint> outline, IReadOnlyList<int> triangles, double z)
        {
            var first = _points.Count;
            foreach (var p in outline)
                _points.Add(new Point3D(p.X, p.Y, z));
            foreach (var i in triangles)
                _indices.Add(first + i);
        }

        public void Prism(DetailPrism prism)
        {
            var bottom = prism.Outline;
            var top = prism.TopOutline;
            var count = bottom.Count;
            for (var i = 0; i < count; i++)
            {
                var k = (i + 1) % count;
                Add(At(bottom[i], prism.Bottom), At(bottom[k], prism.Bottom), At(top[k], prism.Top), At(top[i], prism.Top));
                if (prism.Hole is not { } hole)
                    continue;
                Add(At(hole[k], prism.Bottom), At(hole[i], prism.Bottom), At(hole[i], prism.Top), At(hole[k], prism.Top));
                Add(At(bottom[i], prism.Top), At(bottom[k], prism.Top), At(hole[k], prism.Top), At(hole[i], prism.Top));
                Add(At(hole[i], prism.Bottom), At(hole[k], prism.Bottom), At(bottom[k], prism.Bottom), At(bottom[i], prism.Bottom));
            }
            if (prism.Hole is not null)
                return;
            var triangles = Triangulation.Triangulate(bottom);
            Polygon(top, triangles, prism.Top);
            Polygon(bottom, triangles, prism.Bottom);
        }

        private static Point3D At(PlanPoint p, double z) => new(p.X, p.Y, z);

        /// <summary>Convex counter-clockwise polygon facing up.</summary>
        public void Fan(IReadOnlyList<PlanPoint> convex, double z) =>
            Add(convex.Select(p => new Point3D(p.X, p.Y, z)).ToArray());

        private void Add(params Point3D[] corners)
        {
            var first = _points.Count;
            foreach (var corner in corners)
                _points.Add(corner);
            for (var i = 2; i < corners.Length; i++)
            {
                _indices.Add(first);
                _indices.Add(first + i - 1);
                _indices.Add(first + i);
            }
        }

        public GeometryModel3D? ToModel(Material material) =>
            _indices.Count == 0
                ? null
                : new GeometryModel3D(new MeshGeometry3D { Positions = _points, TriangleIndices = _indices }, material)
                {
                    BackMaterial = material
                };
    }
}
