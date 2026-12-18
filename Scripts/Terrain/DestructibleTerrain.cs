using System;
using System.Collections.Generic;
using DraftWarfare.Core;
using Godot;

namespace DraftWarfare.Terrain;

/// <summary>
/// Destructible watercolor terrain featuring:
/// - 4-chunk horizontal collision polygon partitioning for rock-solid 60 FPS rebuilds (A2-03)
/// - Fast BFS Flood Fill floating-island detection & physical collapse via FallingTerrainChunk (A2-03)
/// - Multi-stage terrain templates via TerrainGenerator & grid-aligned Washi Tape patching (A2-02)
/// </summary>
public partial class DestructibleTerrain : Node2D
{
    [Signal]
    public delegate void TerrainCarvedEventHandler(Vector2 worldCenter, float radius);

    [Signal]
    public delegate void IslandCollapsedEventHandler(Vector2 worldCenter, float approxRadius, int cellCount);

    [Signal]
    public delegate void FallingChunkShatteredEventHandler(Vector2 impactPos, float approxRadius);

    [Export] public GameConfig? Config { get; set; }
    [Export] public int CollisionDownscale { get; set; } = 4;
    [Export] public int CollisionChunkCount { get; set; } = 6;
    [Export] public int SideMarginPx { get; set; } = 680;
    [Export] public float PolygonEpsilon { get; set; } = 1.25f;
    [Export] public float MinPolygonAreaPx { get; set; } = 48.0f;
    [Export] public int MinFallingIslandCells { get; set; } = 14;

    private Sprite2D _terrainSprite = null!;
    private StaticBody2D _collisionBody = null!;
    private Node2D _fallingChunksContainer = null!;
    private List<CollisionPolygon2D>[] _chunkPolygons = Array.Empty<List<CollisionPolygon2D>>();
    private bool[] _dirtyChunks = Array.Empty<bool>();

    private int _playableWidth = 1920;
    private int _width = 1920;
    private int _height = 1080;
    private int _bitmapWidth;
    private int _bitmapHeight;

    private byte[] _rgbaBuffer = Array.Empty<byte>();
    private Image _maskImage = null!;
    private ImageTexture? _maskTexture;
    private Bitmap _collisionBitMap = null!;
    private Bitmap[] _chunkBitMaps = Array.Empty<Bitmap>();
    private int _chunkBitmapWidth;

    // Preallocated BFS buffers for zero-GC Flood Fill floating-island detection
    private bool[] _bfsAnchored = Array.Empty<bool>();
    private int[] _bfsComponentId = Array.Empty<int>();
    private int[] _bfsQueue = Array.Empty<int>();

    private bool _textureDirty;
    private bool _collisionRebuildScheduled;
    private bool _islandCheckScheduled;

    public int TerrainWidth => _width;
    public int TerrainHeight => _height;
    public bool HasActiveFallingChunks => _fallingChunksContainer != null && _fallingChunksContainer.GetChildCount() > 0;

    public override void _Ready()
    {
        Config ??= GameConfig.CreateDefault();
        _playableWidth = Mathf.Max(64, Config.TerrainWidth);
        SideMarginPx = Mathf.Max(0, SideMarginPx);
        _width = _playableWidth + SideMarginPx * 2;
        _height = Mathf.Max(64, Config.TerrainHeight);
        // Offset node left by SideMarginPx so world X=[0..1920] stays exact while hills extend seamlessly off-screen!
        Position = new Vector2(-SideMarginPx, 0.0f);

        CollisionDownscale = Mathf.Clamp(CollisionDownscale, 1, 8);
        CollisionChunkCount = Mathf.Clamp(CollisionChunkCount, 1, 8);
        _bitmapWidth = Mathf.CeilToInt((float)_width / CollisionDownscale);
        _bitmapHeight = Mathf.CeilToInt((float)_height / CollisionDownscale);

        int cellCount = _bitmapWidth * _bitmapHeight;
        _bfsAnchored = new bool[cellCount];
        _bfsComponentId = new int[cellCount];
        _bfsQueue = new int[cellCount];

        _chunkPolygons = new List<CollisionPolygon2D>[CollisionChunkCount];
        _chunkBitMaps = new Bitmap[CollisionChunkCount];
        _dirtyChunks = new bool[CollisionChunkCount];
        _chunkBitmapWidth = Mathf.CeilToInt((float)_bitmapWidth / CollisionChunkCount);
        for (int c = 0; c < CollisionChunkCount; c++)
        {
            _chunkPolygons[c] = new List<CollisionPolygon2D>();
        }

        EnsureChildNodes();
        ResetTerrain(0);
    }

    public void ResetTerrain(int stageVariant = 0)
    {
        ClearFallingChunks();

        _rgbaBuffer = new byte[_width * _height * 4];
        _collisionBitMap = new Bitmap();
        _collisionBitMap.Create(new Vector2I(_bitmapWidth, _bitmapHeight));

        for (int c = 0; c < CollisionChunkCount; c++)
        {
            int startX = c * _chunkBitmapWidth;
            int sliceW = Mathf.Max(1, Mathf.Min(_bitmapWidth, startX + _chunkBitmapWidth) - startX);
            _chunkBitMaps[c] = new Bitmap();
            _chunkBitMaps[c].Create(new Vector2I(sliceW, _bitmapHeight));
        }

        TerrainTemplateKind template = (TerrainTemplateKind)Mathf.Clamp(stageVariant, 0, 2);
        TerrainGenerator.GenerateStageMask(_rgbaBuffer, _width, _height, template, _playableWidth, SideMarginPx);
        SyncFullCollisionBitMapFromBuffer();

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
        _collisionRebuildScheduled = false;
        _islandCheckScheduled = false;

        for (int c = 0; c < CollisionChunkCount; c++)
        {
            _dirtyChunks[c] = true;
        }
        RebuildDirtyChunksImmediate();
    }

    public void ClearFallingChunks()
    {
        if (_fallingChunksContainer == null)
        {
            return;
        }

        foreach (Node child in _fallingChunksContainer.GetChildren())
        {
            child.QueueFree();
        }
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
                    int pixOffset = rowOffset + x * 4;
                    // Indestructible Sculpted Bedrock (MaterialBedrock) is never erased by blasts!
                    if (_rgbaBuffer[pixOffset + 3] != 0 && _rgbaBuffer[pixOffset + 2] != TerrainGenerator.MaterialBedrock)
                    {
                        _rgbaBuffer[pixOffset + 3] = 0;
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
            int samplePy = Mathf.Clamp(by * CollisionDownscale + CollisionDownscale / 2, 0, _height - 1);
            int rowOffset = samplePy * _width * 4;
            for (int bx = bMinX; bx <= bMaxX; bx++)
            {
                int samplePx = Mathf.Clamp(bx * CollisionDownscale + CollisionDownscale / 2, 0, _width - 1);
                bool stillSolid = _rgbaBuffer[rowOffset + samplePx * 4 + 3] >= 128;
                SetCollisionBit(bx, by, stillSolid);
            }
        }

        MarkChunksDirtyForBitmapRange(bMinX, bMaxX);
        ScheduleMaskAndCollisionRefresh(checkFloatingIslands: true);
        EmitSignal(SignalName.TerrainCarved, worldPosition, radius);
    }

    /// <summary>
    /// Adds a flat-topped rounded-underside Washi Tape support platform strictly BELOW centerTopWorldPos,
    /// aligned to CollisionDownscale so standing tanks never clip or jitter.
    /// </summary>
    public void AddFlatSupportPlatform(Vector2 centerTopWorldPos, float halfWidth, float thickness)
    {
        if (halfWidth <= 4.0f || thickness <= 4.0f)
        {
            return;
        }

        Vector2 localTop = ToLocal(centerTopWorldPos);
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
            float edgeProfile = Mathf.Sqrt(Mathf.Clamp(1.0f - normX * normX * 0.78f, 0.12f, 1.0f));
            int colBottomY = Mathf.Clamp(alignedTopY + Mathf.RoundToInt(thickness * edgeProfile), minY + CollisionDownscale, bottomLimitY);

            for (int y = minY; y <= colBottomY; y++)
            {
                int idx = (y * _width + x) * 4;
                if (_rgbaBuffer[idx + 3] != 255)
                {
                    _rgbaBuffer[idx] = 255;
                    _rgbaBuffer[idx + 1] = 255;
                    _rgbaBuffer[idx + 2] = TerrainGenerator.MaterialWashiTape;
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
                    SetCollisionBit(bx, by, true);
                }
            }
        }

        MarkChunksDirtyForBitmapRange(bMinX, bMaxX);
        ScheduleMaskAndCollisionRefresh(checkFloatingIslands: false);
    }

    /// <summary>
    /// Washi Tape Assault Bridge (M4): lays a smooth, tank-safe horizontal strip extending FORWARD
    /// in facingDir across craters or cliff gaps, strictly starting below tank treads so it never clips.
    /// </summary>
    public void AddWashiAssaultBridge(Vector2 tankWorldPos, int facingDir, float forwardLengthPx = 210.0f, float thickness = 28.0f)
    {
        int dir = facingDir >= 0 ? 1 : -1;
        Vector2 localTank = ToLocal(tankWorldPos);
        int alignedTopY = Mathf.CeilToInt((localTank.Y + 17.0f) / CollisionDownscale) * CollisionDownscale;
        int minY = Mathf.Clamp(alignedTopY, 160, _height - 32);
        int maxY = Mathf.Clamp(minY + Mathf.CeilToInt(thickness), minY + CollisionDownscale, _height - 22);

        float rearExtent = 42.0f;
        float xA = localTank.X - dir * rearExtent;
        float xB = localTank.X + dir * forwardLengthPx;
        int minX = Mathf.Clamp(Mathf.RoundToInt(Mathf.Min(xA, xB)), 24, _width - 25);
        int maxX = Mathf.Clamp(Mathf.RoundToInt(Mathf.Max(xA, xB)), 24, _width - 25);

        if (minX >= maxX || minY >= maxY)
        {
            return;
        }

        bool anyChanged = false;
        for (int x = minX; x <= maxX; x++)
        {
            for (int y = minY; y <= maxY; y++)
            {
                int idx = (y * _width + x) * 4;
                if (_rgbaBuffer[idx + 3] == 0)
                {
                    _rgbaBuffer[idx] = 255;
                    _rgbaBuffer[idx + 1] = 255;
                    _rgbaBuffer[idx + 2] = TerrainGenerator.MaterialWashiTape;
                    _rgbaBuffer[idx + 3] = 255;
                    anyChanged = true;
                }
            }
        }

        if (!anyChanged)
        {
            return;
        }

        SyncCollisionRangeFromBuffer(minX, maxX, minY, maxY);
        MarkChunksDirtyForBitmapRange(
            Mathf.Clamp(minX / CollisionDownscale, 0, _bitmapWidth - 1),
            Mathf.Clamp(maxX / CollisionDownscale, 0, _bitmapWidth - 1));
        ScheduleMaskAndCollisionRefresh(checkFloatingIslands: false);
    }

    /// <summary>
    /// Washi Tape Parapet Wall (M4): raises a destructible barricade strictly 48px IN FRONT of the tank
    /// to block enemy flat-fire shots (Rock-Paper-Scissors fortification counter vs Rush/Direct-Fire).
    /// </summary>
    public void AddWashiParapetWall(Vector2 tankWorldPos, int facingDir, float wallHeight = 56.0f, float wallWidth = 28.0f)
    {
        int dir = facingDir >= 0 ? 1 : -1;
        Vector2 localTank = ToLocal(tankWorldPos);
        float centerX = localTank.X + dir * 56.0f;
        int minX = Mathf.Clamp(Mathf.RoundToInt(centerX - wallWidth * 0.5f), 28, _width - 29);
        int maxX = Mathf.Clamp(Mathf.RoundToInt(centerX + wallWidth * 0.5f), 28, _width - 29);

        int baseBottomY = Mathf.Clamp(Mathf.CeilToInt((localTank.Y + 42.0f) / CollisionDownscale) * CollisionDownscale, 180, _height - 24);
        int topY = Mathf.Clamp(Mathf.FloorToInt((localTank.Y - wallHeight + 16.0f) / CollisionDownscale) * CollisionDownscale, 140, baseBottomY - CollisionDownscale);

        if (minX >= maxX || topY >= baseBottomY)
        {
            return;
        }

        bool anyChanged = false;
        for (int x = minX; x <= maxX; x++)
        {
            for (int y = topY; y <= baseBottomY; y++)
            {
                int idx = (y * _width + x) * 4;
                if (_rgbaBuffer[idx + 3] == 0)
                {
                    _rgbaBuffer[idx] = 255;
                    _rgbaBuffer[idx + 1] = 255;
                    _rgbaBuffer[idx + 2] = TerrainGenerator.MaterialWashiTape;
                    _rgbaBuffer[idx + 3] = 255;
                    anyChanged = true;
                }
            }
        }

        if (!anyChanged)
        {
            return;
        }

        SyncCollisionRangeFromBuffer(minX, maxX, topY, baseBottomY);
        MarkChunksDirtyForBitmapRange(
            Mathf.Clamp(minX / CollisionDownscale, 0, _bitmapWidth - 1),
            Mathf.Clamp(maxX / CollisionDownscale, 0, _bitmapWidth - 1));
        ScheduleMaskAndCollisionRefresh(checkFloatingIslands: false);
    }

    private void SyncCollisionRangeFromBuffer(int minX, int maxX, int minY, int maxY)
    {
        int bMinX = Mathf.Clamp(minX / CollisionDownscale, 0, _bitmapWidth - 1);
        int bMaxX = Mathf.Clamp(maxX / CollisionDownscale, 0, _bitmapWidth - 1);
        int bMinY = Mathf.Clamp(minY / CollisionDownscale, 0, _bitmapHeight - 1);
        int bMaxY = Mathf.Clamp(maxY / CollisionDownscale, 0, _bitmapHeight - 1);

        for (int by = bMinY; by <= bMaxY; by++)
        {
            int py = Mathf.Clamp(by * CollisionDownscale + CollisionDownscale / 2, 0, _height - 1);
            int row = py * _width * 4;
            for (int bx = bMinX; bx <= bMaxX; bx++)
            {
                int px = Mathf.Clamp(bx * CollisionDownscale + CollisionDownscale / 2, 0, _width - 1);
                SetCollisionBit(bx, by, _rgbaBuffer[row + px * 4 + 3] >= 128);
            }
        }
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

        _fallingChunksContainer = GetNodeOrNull<Node2D>("FallingChunks") ?? new Node2D { Name = "FallingChunks" };
        if (_fallingChunksContainer.GetParent() == null)
        {
            AddChild(_fallingChunksContainer);
        }
    }

    private void SetCollisionBit(int bx, int by, bool solid)
    {
        _collisionBitMap.SetBit(bx, by, solid);
        int chunkIdx = Mathf.Clamp(bx / _chunkBitmapWidth, 0, CollisionChunkCount - 1);
        int localBx = bx - chunkIdx * _chunkBitmapWidth;
        _chunkBitMaps[chunkIdx].SetBit(localBx, by, solid);
    }

    private void SyncFullCollisionBitMapFromBuffer()
    {
        for (int by = 0; by < _bitmapHeight; by++)
        {
            int sy = Mathf.Clamp((int)((by + 0.5f) * CollisionDownscale), 0, _height - 1);
            int rowOffset = sy * _width * 4;
            for (int bx = 0; bx < _bitmapWidth; bx++)
            {
                int sx = Mathf.Clamp((int)((bx + 0.5f) * CollisionDownscale), 0, _width - 1);
                bool solid = _rgbaBuffer[rowOffset + sx * 4 + 3] >= 128;
                SetCollisionBit(bx, by, solid);
            }
        }
    }

    private void MarkChunksDirtyForBitmapRange(int bMinX, int bMaxX)
    {
        int startChunk = Mathf.Clamp(bMinX / _chunkBitmapWidth, 0, CollisionChunkCount - 1);
        int endChunk = Mathf.Clamp(bMaxX / _chunkBitmapWidth, 0, CollisionChunkCount - 1);
        for (int c = startChunk; c <= endChunk; c++)
        {
            _dirtyChunks[c] = true;
        }
    }

    private void ScheduleMaskAndCollisionRefresh(bool checkFloatingIslands)
    {
        if (checkFloatingIslands && !_islandCheckScheduled)
        {
            _islandCheckScheduled = true;
            CallDeferred(MethodName.CheckAndDetachFloatingIslandsDeferred);
        }

        if (!_textureDirty)
        {
            _textureDirty = true;
            CallDeferred(MethodName.FlushTextureUpdateDeferred);
        }

        if (!_collisionRebuildScheduled)
        {
            _collisionRebuildScheduled = true;
            CallDeferred(MethodName.RebuildDirtyChunksDeferred);
        }
    }

    /// <summary>
    /// Runs fast BFS Flood Fill on the 480x270 collision bitmap to find any disconnected floating islands
    /// no longer anchored to the left/right edges or deep bottom bedrock, and turns them into FallingTerrainChunks.
    /// </summary>
    private void CheckAndDetachFloatingIslandsDeferred()
    {
        if (!_islandCheckScheduled)
        {
            return;
        }

        _islandCheckScheduled = false;

        int w = _bitmapWidth;
        int h = _bitmapHeight;
        Array.Clear(_bfsAnchored, 0, _bfsAnchored.Length);
        Array.Clear(_bfsComponentId, 0, _bfsComponentId.Length);

        // 1. Seed BFS from anchored bedrock zones (left margin, right margin, and deep base bedrock)
        int qHead = 0;
        int qTail = 0;
        int bedrockMinY = h - 38; // y >= ~928px

        for (int by = 0; by < h; by++)
        {
            int samplePy = Mathf.Clamp(by * CollisionDownscale + CollisionDownscale / 2, 0, _height - 1);
            int rowOffset = samplePy * _width * 4;
            for (int bx = 0; bx < w; bx++)
            {
                if (!_collisionBitMap.GetBit(bx, by))
                {
                    continue;
                }

                int samplePx = Mathf.Clamp(bx * CollisionDownscale + CollisionDownscale / 2, 0, _width - 1);
                bool isBedrockCell = _rgbaBuffer[rowOffset + samplePx * 4 + 2] == TerrainGenerator.MaterialBedrock;
                bool isAnchorEdge = isBedrockCell || bx <= 8 || bx >= w - 9 || by >= bedrockMinY;
                if (!isAnchorEdge)
                {
                    continue;
                }

                int idx = by * w + bx;
                if (!_bfsAnchored[idx])
                {
                    _bfsAnchored[idx] = true;
                    _bfsQueue[qTail++] = idx;
                }
            }
        }

        // 2. Flood Fill all anchored terrain cells (4-connected)
        while (qHead < qTail)
        {
            int cur = _bfsQueue[qHead++];
            int cx = cur % w;
            int cy = cur / w;

            TryEnqueueAnchored(cx - 1, cy, w, h, ref qTail);
            TryEnqueueAnchored(cx + 1, cy, w, h, ref qTail);
            TryEnqueueAnchored(cx, cy - 1, w, h, ref qTail);
            TryEnqueueAnchored(cx, cy + 1, w, h, ref qTail);
        }

        // 3. Group remaining unanchored solid cells into disconnected floating island components
        int nextCompId = 1;
        bool detachedAny = false;

        for (int by = 0; by < h; by++)
        {
            for (int bx = 0; bx < w; bx++)
            {
                int startIdx = by * w + bx;
                if (_bfsAnchored[startIdx] || _bfsComponentId[startIdx] != 0 || !_collisionBitMap.GetBit(bx, by))
                {
                    continue;
                }

                int compId = nextCompId++;
                int compHead = 0;
                int compTail = 0;
                _bfsComponentId[startIdx] = compId;
                _bfsQueue[compTail++] = startIdx;

                int minBx = bx, maxBx = bx, minBy = by, maxBy = by;

                while (compHead < compTail)
                {
                    int cur = _bfsQueue[compHead++];
                    int cx = cur % w;
                    int cy = cur / w;

                    if (cx < minBx) minBx = cx;
                    if (cx > maxBx) maxBx = cx;
                    if (cy < minBy) minBy = cy;
                    if (cy > maxBy) maxBy = cy;

                    TryEnqueueDetached(cx - 1, cy, w, h, compId, ref compTail);
                    TryEnqueueDetached(cx + 1, cy, w, h, compId, ref compTail);
                    TryEnqueueDetached(cx, cy - 1, w, h, compId, ref compTail);
                    TryEnqueueDetached(cx, cy + 1, w, h, compId, ref compTail);
                }

                DetachFloatingIslandComponent(compId, compTail, minBx, maxBx, minBy, maxBy);
                MarkChunksDirtyForBitmapRange(minBx, maxBx);
                detachedAny = true;
            }
        }

        if (detachedAny)
        {
            _textureDirty = true;
            FlushTextureUpdateDeferred();
            RebuildDirtyChunksImmediate();
        }
    }

    private void TryEnqueueAnchored(int x, int y, int w, int h, ref int qTail)
    {
        if (x < 0 || x >= w || y < 0 || y >= h)
        {
            return;
        }

        int idx = y * w + x;
        if (!_bfsAnchored[idx] && _collisionBitMap.GetBit(x, y))
        {
            _bfsAnchored[idx] = true;
            _bfsQueue[qTail++] = idx;
        }
    }

    private void TryEnqueueDetached(int x, int y, int w, int h, int compId, ref int qTail)
    {
        if (x < 0 || x >= w || y < 0 || y >= h)
        {
            return;
        }

        int idx = y * w + x;
        if (!_bfsAnchored[idx] && _bfsComponentId[idx] == 0 && _collisionBitMap.GetBit(x, y))
        {
            _bfsComponentId[idx] = compId;
            _bfsQueue[qTail++] = idx;
        }
    }

    private void DetachFloatingIslandComponent(int compId, int cellCount, int minBx, int maxBx, int minBy, int maxBy)
    {
        int scale = CollisionDownscale;
        int pxMinX = Mathf.Clamp(minBx * scale, 0, _width - 1);
        int pxMaxX = Mathf.Clamp((maxBx + 1) * scale - 1, 0, _width - 1);
        int pxMinY = Mathf.Clamp(minBy * scale, 0, _height - 1);
        int pxMaxY = Mathf.Clamp((maxBy + 1) * scale - 1, 0, _height - 1);

        // Always clear detached cells from both master & chunk bitmaps
        for (int i = 0; i < cellCount; i++)
        {
            int idx = _bfsQueue[i];
            int bx = idx % _bitmapWidth;
            int by = idx / _bitmapWidth;
            SetCollisionBit(bx, by, false);
        }

        // Tiny floating crumbs: silently erase without spawning physics chunk
        if (cellCount < MinFallingIslandCells)
        {
            EraseComponentPixels(compId, pxMinX, pxMaxX, pxMinY, pxMaxY);
            return;
        }

        // Real floating island: extract cropped RGBA image with 6px padding so 3.5px ink outline renders cleanly!
        const int pad = 6;
        int imgW = (pxMaxX - pxMinX + 1) + pad * 2;
        int imgH = (pxMaxY - pxMinY + 1) + pad * 2;
        byte[] chunkBytes = new byte[imgW * imgH * 4];

        for (int y = pxMinY; y <= pxMaxY; y++)
        {
            int by = Mathf.Clamp(y / scale, 0, _bitmapHeight - 1);
            int srcRow = y * _width * 4;
            int dstRow = (y - pxMinY + pad) * imgW * 4;

            for (int x = pxMinX; x <= pxMaxX; x++)
            {
                int bx = Mathf.Clamp(x / scale, 0, _bitmapWidth - 1);
                if (_bfsComponentId[by * _bitmapWidth + bx] != compId)
                {
                    continue;
                }

                int srcIdx = srcRow + x * 4;
                if (_rgbaBuffer[srcIdx + 3] == 0)
                {
                    continue;
                }

                int dstIdx = dstRow + (x - pxMinX + pad) * 4;
                chunkBytes[dstIdx] = _rgbaBuffer[srcIdx];
                chunkBytes[dstIdx + 1] = _rgbaBuffer[srcIdx + 1];
                chunkBytes[dstIdx + 2] = _rgbaBuffer[srcIdx + 2];
                chunkBytes[dstIdx + 3] = _rgbaBuffer[srcIdx + 3];

                // Erase from static terrain buffer
                _rgbaBuffer[srcIdx + 3] = 0;
            }
        }

        Image chunkImage = Image.CreateFromData(imgW, imgH, false, Image.Format.Rgba8, chunkBytes);
        Vector2 localCenter = new Vector2((pxMinX + pxMaxX) * 0.5f, (pxMinY + pxMaxY) * 0.5f);
        Vector2 worldCenter = ToGlobal(localCenter);
        float approxRadius = Mathf.Sqrt(cellCount * scale * scale / Mathf.Pi);

        var fallingChunk = new FallingTerrainChunk { Name = $"FallingIsland_{compId}" };
        _fallingChunksContainer.AddChild(fallingChunk);
        fallingChunk.ChunkShattered += (pos, rad) => EmitSignal(SignalName.FallingChunkShattered, pos, rad);
        fallingChunk.Initialize(
            chunkImage,
            worldCenter,
            approxRadius,
            cellCount,
            this,
            _terrainSprite.Material,
            Config);

        EmitSignal(SignalName.IslandCollapsed, worldCenter, approxRadius, cellCount);
    }

    private void EraseComponentPixels(int compId, int pxMinX, int pxMaxX, int pxMinY, int pxMaxY)
    {
        int scale = CollisionDownscale;
        for (int y = pxMinY; y <= pxMaxY; y++)
        {
            int by = Mathf.Clamp(y / scale, 0, _bitmapHeight - 1);
            int row = y * _width * 4;
            for (int x = pxMinX; x <= pxMaxX; x++)
            {
                int bx = Mathf.Clamp(x / scale, 0, _bitmapWidth - 1);
                if (_bfsComponentId[by * _bitmapWidth + bx] == compId)
                {
                    _rgbaBuffer[row + x * 4 + 3] = 0;
                }
            }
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

    private void RebuildDirtyChunksDeferred()
    {
        if (!_collisionRebuildScheduled)
        {
            return;
        }

        _collisionRebuildScheduled = false;
        RebuildDirtyChunksImmediate();
    }

    private void RebuildDirtyChunksImmediate()
    {
        float scale = CollisionDownscale;

        for (int c = 0; c < CollisionChunkCount; c++)
        {
            if (!_dirtyChunks[c])
            {
                continue;
            }

            _dirtyChunks[c] = false;
            int startX = c * _chunkBitmapWidth;
            int endX = Mathf.Min(_bitmapWidth, startX + _chunkBitmapWidth);
            int sliceW = endX - startX;
            if (sliceW <= 0)
            {
                continue;
            }

            var rect = new Rect2I(0, 0, sliceW, _bitmapHeight);
            var rawPolygons = _chunkBitMaps[c].OpaqueToPolygons(rect, PolygonEpsilon);
            List<CollisionPolygon2D> pool = _chunkPolygons[c];

            int activeCount = 0;
            Vector2 chunkOffset = new Vector2(startX * scale, 0.0f);

            foreach (Vector2[] rawPoly in rawPolygons)
            {
                if (rawPoly.Length < 3)
                {
                    continue;
                }

                Vector2[] scaledPoly = new Vector2[rawPoly.Length];
                for (int i = 0; i < rawPoly.Length; i++)
                {
                    scaledPoly[i] = rawPoly[i] * scale + chunkOffset;
                }

                if (CalculatePolygonArea(scaledPoly) < MinPolygonAreaPx)
                {
                    continue;
                }

                CollisionPolygon2D colPoly;
                if (activeCount < pool.Count)
                {
                    colPoly = pool[activeCount];
                }
                else
                {
                    colPoly = new CollisionPolygon2D
                    {
                        BuildMode = CollisionPolygon2D.BuildModeEnum.Solids
                    };
                    _collisionBody.AddChild(colPoly);
                    pool.Add(colPoly);
                }

                colPoly.Polygon = scaledPoly;
                colPoly.Disabled = false;
                activeCount++;
            }

            for (int i = pool.Count - 1; i >= activeCount; i--)
            {
                CollisionPolygon2D unused = pool[i];
                pool.RemoveAt(i);
                unused.QueueFree();
            }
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
