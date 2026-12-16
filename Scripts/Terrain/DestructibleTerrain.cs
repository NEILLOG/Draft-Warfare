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
    private int _currentStageVariant;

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
        ResetTerrain(0);
    }

    public void ResetTerrain(int stageVariant = 0)
    {
        _currentStageVariant = stageVariant;
        _rgbaBuffer = new byte[_width * _height * 4];
        _collisionBitMap = new Bitmap();
        _collisionBitMap.Create(new Vector2I(_bitmapWidth, _bitmapHeight));

        GenerateStageTerrainMask(stageVariant);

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

    /// <summary>
    /// Adds a flat-topped rounded-underside washi-tape support platform strictly BELOW topSurfaceWorldY,
    /// aligned to the collision downscale grid so a tank standing above never clips or jitters.
    /// </summary>
    public void AddFlatSupportPlatform(Vector2 centerTopWorldPos, float halfWidth, float thickness)
    {
        if (halfWidth <= 4.0f || thickness <= 4.0f)
        {
            return;
        }

        Vector2 localTop = ToLocal(centerTopWorldPos);
        // Align top edge strictly to CollisionDownscale grid so downscaled physics polygon never pokes upward
        int alignedTopY = Mathf.CeilToInt(localTop.Y / CollisionDownscale) * CollisionDownscale;
        int bottomLimitY = Mathf.Clamp(alignedTopY + Mathf.CeilToInt(thickness), alignedTopY + CollisionDownscale, _height - 25);

        int minX = Mathf.Clamp(Mathf.RoundToInt(localTop.X - halfWidth), 24, _width - 25);
        int maxX = Mathf.Clamp(Mathf.RoundToInt(localTop.X + halfWidth), 24, _width - 25);
        int minY = Mathf.Clamp(alignedTopY, 140, _height - 25);

        if (minX > maxX || minY >= bottomLimitY)
        {
            return;
        }

        bool anyChanged = false;
        for (int x = minX; x <= maxX; x++)
        {
            float normX = (x - localTop.X) / Mathf.Max(1.0f, halfWidth);
            // Smooth rounded tape underside: full thickness in center, tapering gracefully near edges
            float edgeProfile = Mathf.Sqrt(Mathf.Clamp(1.0f - normX * normX * 0.78f, 0.12f, 1.0f));
            int colBottomY = Mathf.Clamp(alignedTopY + Mathf.RoundToInt(thickness * edgeProfile), minY + CollisionDownscale, bottomLimitY);

            for (int y = minY; y <= colBottomY; y++)
            {
                int idx = (y * _width + x) * 4;
                if (_rgbaBuffer[idx + 3] != 255)
                {
                    _rgbaBuffer[idx] = 255;
                    _rgbaBuffer[idx + 1] = 255;
                    _rgbaBuffer[idx + 2] = 255;
                    _rgbaBuffer[idx + 3] = 255;
                    anyChanged = true;
                }
            }
        }

        if (!anyChanged)
        {
            return;
        }

        int bMinX = Mathf.Clamp(minX / CollisionDownscale, 0, _bitmapWidth - 1);
        int bMaxX = Mathf.Clamp(maxX / CollisionDownscale, 0, _bitmapWidth - 1);
        int bMinY = Mathf.Clamp(minY / CollisionDownscale, 0, _bitmapHeight - 1);
        int bMaxY = Mathf.Clamp(bottomLimitY / CollisionDownscale, 0, _bitmapHeight - 1);

        for (int bx = bMinX; bx <= bMaxX; bx++)
        {
            float sampleX = (bx + 0.5f) * CollisionDownscale;
            float normX = (sampleX - localTop.X) / Mathf.Max(1.0f, halfWidth);
            if (Mathf.Abs(normX) > 1.0f)
            {
                continue;
            }

            float edgeProfile = Mathf.Sqrt(Mathf.Clamp(1.0f - normX * normX * 0.78f, 0.12f, 1.0f));
            float colBottomWorldY = alignedTopY + thickness * edgeProfile;

            for (int by = bMinY; by <= bMaxY; by++)
            {
                float cellTopY = by * CollisionDownscale;
                float cellCenterY = (by + 0.5f) * CollisionDownscale;
                if (cellTopY >= alignedTopY && cellCenterY <= colBottomWorldY)
                {
                    _collisionBitMap.SetBit(bx, by, true);
                }
            }
        }

        ScheduleMaskAndCollisionRefresh();
    }

    /// <summary>
    /// Adds solid watercolor/washi-tape terrain back into the mask (used by WashiTapeRepair card).
    /// </summary>
    public void AddTerrainCircle(Vector2 worldPosition, float radius)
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

        int minX = Mathf.Clamp(cx - rInt, 24, _width - 25);
        int maxX = Mathf.Clamp(cx + rInt, 24, _width - 25);
        int minY = Mathf.Clamp(cy - rInt, 140, _height - 25);
        int maxY = Mathf.Clamp(cy + rInt, 140, _height - 25);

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
                    int idx = rowOffset + x * 4;
                    if (_rgbaBuffer[idx + 3] != 255)
                    {
                        _rgbaBuffer[idx] = 255;
                        _rgbaBuffer[idx + 1] = 255;
                        _rgbaBuffer[idx + 2] = 255;
                        _rgbaBuffer[idx + 3] = 255;
                        anyChanged = true;
                    }
                }
            }
        }

        if (!anyChanged)
        {
            return;
        }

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
                    _collisionBitMap.SetBit(bx, by, true);
                }
            }
        }

        ScheduleMaskAndCollisionRefresh();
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

    private void GenerateStageTerrainMask(int stageVariant)
    {
        for (int x = 0; x < _width; x++)
        {
            float nx = x / (float)_width;
            float topY = EvaluateTopSurfaceY(nx, stageVariant);
            float bottomY = EvaluateBottomUndersideY(nx, stageVariant);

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

    private static float EvaluateTopSurfaceY(float nx, int stageVariant)
    {
        if (stageVariant == 1)
        {
            // Stage 2 (Elite): Twin steep highlands with a tall central tactical peak (rewards high-arc shots!)
            float y2 = 815.0f;
            y2 -= 240.0f * Gaussian(nx, 0.16f, 0.12f);
            y2 -= 225.0f * Gaussian(nx, 0.48f, 0.085f);
            y2 -= 270.0f * Gaussian(nx, 0.80f, 0.15f);
            y2 += Mathf.Sin(nx * Mathf.Tau * 6.0f) * 9.0f;
            return y2;
        }

        if (stageVariant >= 2)
        {
            // Stage 3 (Exam Boss): Player ridge vs. elevated fortress plateau over a deep central chasm
            float y3 = 835.0f;
            y3 -= 250.0f * Gaussian(nx, 0.16f, 0.13f);
            y3 -= 110.0f * Gaussian(nx, 0.44f, 0.06f);
            y3 -= 295.0f * Gaussian(nx, 0.78f, 0.17f);
            y3 += Mathf.Cos(nx * Mathf.Tau * 8.0f) * 7.0f;
            return y3;
        }

        // Stage 1 (Default): Left highland, gentle central valley, right highland
        float y = 795.0f;
        y -= 235.0f * Gaussian(nx, 0.17f, 0.14f);
        y -= 65.0f * Gaussian(nx, 0.33f, 0.08f);
        y -= 60.0f * Gaussian(nx, 0.51f, 0.075f);
        y -= 255.0f * Gaussian(nx, 0.82f, 0.145f);
        y += Mathf.Sin(nx * Mathf.Tau * 5.0f) * 10.0f;
        y += Mathf.Cos(nx * Mathf.Tau * 11.0f + 0.7f) * 5.0f;
        return y;
    }

    private static float EvaluateBottomUndersideY(float nx, int stageVariant)
    {
        float thinBridge = stageVariant >= 1 ? 55.0f * Gaussian(nx, 0.68f, 0.08f) : 28.0f * Gaussian(nx, 0.76f, 0.09f);
        return 1005.0f
            - thinBridge
            + Mathf.Sin(nx * Mathf.Tau * 3.0f + 0.4f) * 14.0f
            + Mathf.Cos(nx * Mathf.Tau * 7.0f) * 6.0f;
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
