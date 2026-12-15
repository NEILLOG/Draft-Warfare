using System;
using System.Collections.Generic;
using DraftWarfare.Core;
using Godot;

namespace DraftWarfare.Terrain;

public partial class DestructibleTerrain : Node2D
{
    [Signal]
    public delegate void TerrainCarvedEventHandler(Vector2 worldCenter, float radius);

    [Export] public GameConfig? Config { get; set; }
    [Export] public int CollisionDownscale { get; set; } = 4;
    [Export] public float PolygonEpsilon { get; set; } = 1.25f;
    [Export] public float MinPolygonAreaPx { get; set; } = 48.0f;

    private Sprite2D _terrainSprite = null!;
    private StaticBody2D _collisionBody = null!;
    private readonly List<CollisionPolygon2D> _collisionPolygons = new();

    private int _width = 1920;
    private int _height = 1080;
    private int _bitmapWidth;
    private int _bitmapHeight;

    private byte[] _rgbaBuffer = Array.Empty<byte>();
    private Image _maskImage = null!;
    private ImageTexture? _maskTexture;
    private Bitmap _collisionBitMap = null!;

    private bool _textureDirty;
    private bool _collisionDirty;

    public int TerrainWidth => _width;
    public int TerrainHeight => _height;

    public override void _Ready()
    {
        Config ??= GameConfig.CreateDefault();
        _width = Mathf.Max(64, Config.TerrainWidth);
        _height = Mathf.Max(64, Config.TerrainHeight);
        CollisionDownscale = Mathf.Clamp(CollisionDownscale, 1, 8);
        _bitmapWidth = Mathf.CeilToInt((float)_width / CollisionDownscale);
        _bitmapHeight = Mathf.CeilToInt((float)_height / CollisionDownscale);

        EnsureChildNodes();
        ResetTerrain();
    }

    public void ResetTerrain()
    {
        _rgbaBuffer = new byte[_width * _height * 4];
        _collisionBitMap = new Bitmap();
        _collisionBitMap.Create(new Vector2I(_bitmapWidth, _bitmapHeight));

        GenerateDefaultHighlandsAndValleyMask();

        _maskImage = Image.CreateFromData(_width, _height, false, Image.Format.Rgba8, _rgbaBuffer);
        if (_maskTexture == null)
        {
            _maskTexture = ImageTexture.CreateFromImage(_maskImage);
        }
        else
        {
            _maskTexture.SetImage(_maskImage);
        }

        _terrainSprite.Texture = _maskTexture;
        _textureDirty = false;
        _collisionDirty = false;

        RebuildCollisionImmediate();
    }

    public void CarveCircle(Vector2 worldPosition, float radius)
    {
        if (radius <= 0.5f)
        {
            return;
        }

        Vector2 localPos = ToLocal(worldPosition);
        int cx = Mathf.RoundToInt(localPos.X);
        int cy = Mathf.RoundToInt(localPos.Y);
        int rInt = Mathf.CeilToInt(radius);
        float rSq = radius * radius;

        int minX = Mathf.Clamp(cx - rInt, 0, _width - 1);
        int maxX = Mathf.Clamp(cx + rInt, 0, _width - 1);
        int minY = Mathf.Clamp(cy - rInt, 0, _height - 1);
        int maxY = Mathf.Clamp(cy + rInt, 0, _height - 1);

        if (minX > maxX || minY > maxY)
        {
            return;
        }

        bool anyChanged = false;
        for (int y = minY; y <= maxY; y++)
        {
            float dy = y - localPos.Y;
            float dySq = dy * dy;
            int rowOffset = y * _width * 4;
            for (int x = minX; x <= maxX; x++)
            {
                float dx = x - localPos.X;
                if (dx * dx + dySq <= rSq)
                {
                    int alphaIdx = rowOffset + x * 4 + 3;
                    if (_rgbaBuffer[alphaIdx] != 0)
                    {
                        _rgbaBuffer[alphaIdx] = 0;
                        anyChanged = true;
                    }
                }
            }
        }

        if (!anyChanged)
        {
            return;
        }

        // Update downscaled collision bitmap within bounding box
        int bMinX = Mathf.Clamp(minX / CollisionDownscale, 0, _bitmapWidth - 1);
        int bMaxX = Mathf.Clamp(maxX / CollisionDownscale, 0, _bitmapWidth - 1);
        int bMinY = Mathf.Clamp(minY / CollisionDownscale, 0, _bitmapHeight - 1);
        int bMaxY = Mathf.Clamp(maxY / CollisionDownscale, 0, _bitmapHeight - 1);

        for (int by = bMinY; by <= bMaxY; by++)
        {
            float sampleY = (by + 0.5f) * CollisionDownscale;
            float dy = sampleY - localPos.Y;
            float dySq = dy * dy;
            for (int bx = bMinX; bx <= bMaxX; bx++)
            {
                float sampleX = (bx + 0.5f) * CollisionDownscale;
                float dx = sampleX - localPos.X;
                if (dx * dx + dySq <= rSq)
                {
                    _collisionBitMap.SetBit(bx, by, false);
                }
            }
        }

        ScheduleMaskAndCollisionRefresh();
        EmitSignal(SignalName.TerrainCarved, worldPosition, radius);
    }

    public bool IsSolidAt(Vector2 worldPosition)
    {
        Vector2 localPos = ToLocal(worldPosition);
        int x = Mathf.RoundToInt(localPos.X);
        int y = Mathf.RoundToInt(localPos.Y);

        if (x < 0 || x >= _width || y < 0 || y >= _height)
        {
            return false;
        }

        return _rgbaBuffer[(y * _width + x) * 4 + 3] >= 128;
    }

    public float GetSurfaceY(float worldX, float startWorldY = 0.0f)
    {
        Vector2 localStart = ToLocal(new Vector2(worldX, startWorldY));
        int x = Mathf.Clamp(Mathf.RoundToInt(localStart.X), 0, _width - 1);
        int startY = Mathf.Clamp(Mathf.RoundToInt(localStart.Y), 0, _height - 1);

        for (int y = startY; y < _height; y++)
        {
            if (_rgbaBuffer[(y * _width + x) * 4 + 3] >= 128)
            {
                return ToGlobal(new Vector2(x, y)).Y;
            }
        }

        return ToGlobal(new Vector2(x, _height - 1)).Y;
    }

    private void EnsureChildNodes()
    {
        _terrainSprite = GetNodeOrNull<Sprite2D>("TerrainSprite") ?? new Sprite2D { Name = "TerrainSprite" };
        if (_terrainSprite.GetParent() == null)
        {
            AddChild(_terrainSprite);
        }

        _terrainSprite.Centered = false;
        _terrainSprite.Position = Vector2.Zero;

        if (_terrainSprite.Material == null)
        {
            Shader? watercolorShader = ResourceLoader.Load<Shader>("res://Shaders/watercolor_terrain.gdshader");
            if (watercolorShader != null)
            {
                _terrainSprite.Material = new ShaderMaterial { Shader = watercolorShader };
            }
        }

        _collisionBody = GetNodeOrNull<StaticBody2D>("CollisionBody") ?? new StaticBody2D { Name = "CollisionBody" };
        if (_collisionBody.GetParent() == null)
        {
            AddChild(_collisionBody);
        }

        _collisionBody.CollisionLayer = 1; // Layer 1: Terrain
        _collisionBody.CollisionMask = 0;
    }

    private void GenerateDefaultHighlandsAndValleyMask()
    {
        // Classic 1920x1080 artillery silhouette:
        // Left highland (player start), central valley with gentle hillock, right highland (target/enemy ledge),
        // with natural cut-out paper bottom edge (~y=990..1025) so deep craters can open into the abyss.
        for (int x = 0; x < _width; x++)
        {
            float nx = x / (float)_width;
            float topY = EvaluateTopSurfaceY(nx);
            float bottomY = EvaluateBottomUndersideY(nx);

            int yStart = Mathf.Clamp(Mathf.RoundToInt(topY), 160, _height - 60);
            int yEnd = Mathf.Clamp(Mathf.RoundToInt(bottomY), yStart + 40, _height - 20);

            // Leave slim page margins on far left/right so watercolor island has clean ink borders
            if (x < 24 || x > _width - 25)
            {
                continue;
            }

            for (int y = yStart; y <= yEnd; y++)
            {
                int idx = (y * _width + x) * 4;
                _rgbaBuffer[idx] = 255;
                _rgbaBuffer[idx + 1] = 255;
                _rgbaBuffer[idx + 2] = 255;
                _rgbaBuffer[idx + 3] = 255;
            }
        }

        // Sync initial collision bitmap from pixel buffer
        for (int by = 0; by < _bitmapHeight; by++)
        {
            int sy = Mathf.Clamp((int)((by + 0.5f) * CollisionDownscale), 0, _height - 1);
            int rowOffset = sy * _width * 4;
            for (int bx = 0; bx < _bitmapWidth; bx++)
            {
                int sx = Mathf.Clamp((int)((bx + 0.5f) * CollisionDownscale), 0, _width - 1);
                bool solid = _rgbaBuffer[rowOffset + sx * 4 + 3] >= 128;
                _collisionBitMap.SetBit(bx, by, solid);
            }
        }
    }

    private static float EvaluateTopSurfaceY(float nx)
    {
        // Base height around y = 780 (valley floor)
        float y = 795.0f;

        // Left highland plateau (centered ~0.18)
        float leftPlateau = Gaussian(nx, 0.17f, 0.14f);
        y -= 235.0f * leftPlateau;

        // Gentle left shoulder slope into valley
        float leftShoulder = Gaussian(nx, 0.33f, 0.08f);
        y -= 65.0f * leftShoulder;

        // Subtle central hillock inside the valley
        float centerMound = Gaussian(nx, 0.51f, 0.075f);
        y -= 60.0f * centerMound;

        // Right highland ridge (centered ~0.82)
        float rightPlateau = Gaussian(nx, 0.82f, 0.145f);
        y -= 255.0f * rightPlateau;

        // Slight organic hand-drawn undulation
        y += Mathf.Sin(nx * Mathf.Tau * 5.0f) * 10.0f;
        y += Mathf.Cos(nx * Mathf.Tau * 11.0f + 0.7f) * 5.0f;

        return y;
    }

    private static float EvaluateBottomUndersideY(float nx)
    {
        // Floating draft-island underside around y = 985..1025
        // Slightly thinner under right cliff so big craters can punch through to the abyss!
        float underside = 1005.0f
            - 28.0f * Gaussian(nx, 0.76f, 0.09f)
            + Mathf.Sin(nx * Mathf.Tau * 3.0f + 0.4f) * 14.0f
            + Mathf.Cos(nx * Mathf.Tau * 7.0f) * 6.0f;
        return underside;
    }

    private static float Gaussian(float x, float mean, float sigma)
    {
        float d = (x - mean) / sigma;
        return Mathf.Exp(-0.5f * d * d);
    }

    private void ScheduleMaskAndCollisionRefresh()
    {
        if (!_textureDirty)
        {
            _textureDirty = true;
            CallDeferred(MethodName.FlushTextureUpdateDeferred);
        }

        if (!_collisionDirty)
        {
            _collisionDirty = true;
            CallDeferred(MethodName.RebuildCollisionDeferred);
        }
    }

    private void FlushTextureUpdateDeferred()
    {
        if (!_textureDirty)
        {
            return;
        }

        _textureDirty = false;
        _maskImage.SetData(_width, _height, false, Image.Format.Rgba8, _rgbaBuffer);
        _maskTexture?.Update(_maskImage);
    }

    private void RebuildCollisionDeferred()
    {
        if (!_collisionDirty)
        {
            return;
        }

        _collisionDirty = false;
        RebuildCollisionImmediate();
    }

    private void RebuildCollisionImmediate()
    {
        var rect = new Rect2I(0, 0, _bitmapWidth, _bitmapHeight);
        var rawPolygons = _collisionBitMap.OpaqueToPolygons(rect, PolygonEpsilon);

        int activeCount = 0;
        float scale = CollisionDownscale;

        foreach (Vector2[] rawPoly in rawPolygons)
        {
            if (rawPoly.Length < 3)
            {
                continue;
            }

            Vector2[] scaledPoly = new Vector2[rawPoly.Length];
            for (int i = 0; i < rawPoly.Length; i++)
            {
                scaledPoly[i] = rawPoly[i] * scale;
            }

            if (CalculatePolygonArea(scaledPoly) < MinPolygonAreaPx)
            {
                continue;
            }

            CollisionPolygon2D colPoly;
            if (activeCount < _collisionPolygons.Count)
            {
                colPoly = _collisionPolygons[activeCount];
            }
            else
            {
                colPoly = new CollisionPolygon2D
                {
                    BuildMode = CollisionPolygon2D.BuildModeEnum.Solids
                };
                _collisionBody.AddChild(colPoly);
                _collisionPolygons.Add(colPoly);
            }

            colPoly.Polygon = scaledPoly;
            colPoly.Disabled = false;
            activeCount++;
        }

        // Remove any surplus polygons from previous frames
        for (int i = _collisionPolygons.Count - 1; i >= activeCount; i--)
        {
            CollisionPolygon2D unused = _collisionPolygons[i];
            _collisionPolygons.RemoveAt(i);
            unused.QueueFree();
        }
    }

    private static float CalculatePolygonArea(Vector2[] points)
    {
        float area2 = 0.0f;
        int n = points.Length;
        for (int i = 0; i < n; i++)
        {
            Vector2 a = points[i];
            Vector2 b = points[(i + 1) % n];
            area2 += a.X * b.Y - b.X * a.Y;
        }

        return Mathf.Abs(area2) * 0.5f;
    }
}
