using System.Collections.Generic;
using DraftWarfare.Combat;
using DraftWarfare.Core;
using Godot;

namespace DraftWarfare.Terrain;

/// <summary>
/// A disconnected floating watercolor terrain island torn free by Flood Fill (A2-03).
/// Falls under gravity with gentle tumble, crushes tanks below if heavy, and shatters into dust on impact.
/// </summary>
public partial class FallingTerrainChunk : Node2D
{
    [Signal]
    public delegate void ChunkShatteredEventHandler(Vector2 impactPos, float approxRadius);

    private Sprite2D _sprite = null!;
    private DestructibleTerrain? _terrain;
    private GameConfig _config = GameConfig.CreateDefault();
    private Vector2 _velocity;
    private float _angularSpeed;
    private float _approxRadius = 24.0f;
    private int _crushDamage;
    private float _age;
    private readonly HashSet<ulong> _hitTankIds = new();
    private bool _shattered;

    public void Initialize(
        Image chunkImage,
        Vector2 worldCenter,
        float approxRadius,
        int cellCount,
        DestructibleTerrain terrain,
        Material? watercolorMaterial,
        GameConfig? config = null)
    {
        _config = config ?? GameConfig.CreateDefault();
        _terrain = terrain;
        _approxRadius = Mathf.Clamp(approxRadius, 14.0f, 95.0f);
        _crushDamage = cellCount >= 55 ? Mathf.Clamp(Mathf.RoundToInt(cellCount * 0.12f), 8, 18) : 0;

        GlobalPosition = worldCenter;
        _velocity = new Vector2((float)GD.RandRange(-18.0, 18.0), 10.0f);
        _angularSpeed = (float)GD.RandRange(-1.1, 1.1);
        ZIndex = 6;

        ImageTexture tex = ImageTexture.CreateFromImage(chunkImage);
        _sprite = new Sprite2D
        {
            Name = "ChunkSprite",
            Texture = tex,
            Centered = true,
            Material = watercolorMaterial
        };
        AddChild(_sprite);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_shattered)
        {
            return;
        }

        float dt = (float)delta;
        _age += dt;
        _velocity.Y += _config.Gravity * 0.92f * dt;
        GlobalPosition += _velocity * dt;
        Rotation += _angularSpeed * dt;

        // Check crush collision against tanks underneath once chunk has picked up fall speed
        if (_crushDamage > 0 && _age > 0.14f)
        {
            Godot.Collections.Array<Node> tankNodes = GetTree().GetNodesInGroup(TankBase.TanksGroupName);
            foreach (Node node in tankNodes)
            {
                if (node is not TankBase tank || tank.IsDead)
                {
                    continue;
                }

                ulong id = tank.GetInstanceId();
                if (_hitTankIds.Contains(id))
                {
                    continue;
                }

                if (GlobalPosition.DistanceTo(tank.GetHitboxCenterGlobal()) <= _approxRadius * 0.72f + tank.BlastHitboxRadius)
                {
                    _hitTankIds.Add(id);
                    tank.TakeDamage(_crushDamage, "CRUSH", $"↓ 崩塌 -{ _crushDamage }!");
                }
            }
        }

        // Shatter when slamming into lower solid terrain (after brief grace time so it clears its own cutout)
        if (_age > 0.24f && _terrain != null)
        {
            Vector2 bottomProbe = GlobalPosition + new Vector2(0.0f, _approxRadius * 0.55f);
            if (_terrain.IsSolidAt(bottomProbe))
            {
                Shatter(bottomProbe);
                return;
            }
        }

        // Exit cleanly if fallen off bottom of battlefield
        if (GlobalPosition.Y > _config.KillFloorY + 120.0f)
        {
            Shatter(new Vector2(GlobalPosition.X, _config.TerrainHeight - 20.0f));
        }
    }

    private void Shatter(Vector2 pos)
    {
        if (_shattered)
        {
            return;
        }

        _shattered = true;
        EmitSignal(SignalName.ChunkShattered, pos, _approxRadius);
        QueueFree();
    }
}
