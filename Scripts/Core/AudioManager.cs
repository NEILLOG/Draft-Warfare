using System.Collections.Generic;
using Godot;

namespace DraftWarfare.Core;

/// <summary>
/// Centralized low-latency SFX manager with player pooling, tank tread loop control,
/// and master volume/mute controls (W3-03).
/// </summary>
public partial class AudioManager : Node
{
    [Signal]
    public delegate void VolumeChangedEventHandler(float volumeLinear, bool isMuted);

    private const int SfxPoolSize = 8;

    private AudioStream? _cannonFireStream;
    private AudioStream? _explosionStream;
    private AudioStream? _paperStampStream;
    private AudioStream? _treadMoveStream;

    private readonly List<AudioStreamPlayer> _sfxPool = new(SfxPoolSize);
    private int _poolCursor;
    private AudioStreamPlayer _treadPlayer = null!;
    private bool _treadActive;

    public float MasterVolumeLinear { get; private set; } = 0.80f;
    public bool IsMuted { get; private set; }

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;

        _cannonFireStream = ResourceLoader.Load<AudioStream>("res://Assets/SFX/cannon_fire.wav");
        _explosionStream = ResourceLoader.Load<AudioStream>("res://Assets/SFX/explosion.wav");
        _paperStampStream = ResourceLoader.Load<AudioStream>("res://Assets/SFX/paper_stamp.wav");
        _treadMoveStream = ResourceLoader.Load<AudioStream>("res://Assets/SFX/tread_move.wav");

        for (int i = 0; i < SfxPoolSize; i++)
        {
            var player = new AudioStreamPlayer { Name = $"SfxPlayer_{i}" };
            AddChild(player);
            _sfxPool.Add(player);
        }

        _treadPlayer = new AudioStreamPlayer
        {
            Name = "TreadLoopPlayer",
            Stream = _treadMoveStream,
            VolumeDb = -10.0f
        };
        _treadPlayer.Finished += OnTreadClipFinished;
        AddChild(_treadPlayer);

        ApplyMasterBusVolume();
    }

    public void PlayCannonFire(float powerRatio = 0.5f)
    {
        float pitch = Mathf.Lerp(1.06f, 0.90f, Mathf.Clamp(powerRatio, 0.0f, 1.0f))
            + (float)GD.RandRange(-0.03, 0.03);
        PlayOneShot(_cannonFireStream, volumeDb: -2.0f, pitchScale: pitch);
    }

    public void PlayExplosion(float blastRadius = 35.0f, bool isBigCrit = false)
    {
        bool isHugeCrater = blastRadius >= 70.0f;
        float pitch = isHugeCrater ? 0.76f : (isBigCrit ? 0.92f : 1.02f);
        pitch += (float)GD.RandRange(-0.04, 0.04);
        float volDb = isHugeCrater ? 0.0f : (isBigCrit ? -0.5f : -2.5f);
        PlayOneShot(_explosionStream, volumeDb: volDb, pitchScale: pitch);
    }

    public void PlayPaperStamp(bool isHeavyStamp = false)
    {
        float pitch = isHeavyStamp ? 0.86f : 1.14f;
        pitch += (float)GD.RandRange(-0.04, 0.04);
        PlayOneShot(_paperStampStream, volumeDb: isHeavyStamp ? -1.5f : -4.5f, pitchScale: pitch);
    }

    public void SetTreadMoving(bool isMoving)
    {
        if (_treadActive == isMoving)
        {
            return;
        }

        _treadActive = isMoving;
        if (_treadActive)
        {
            if (_treadMoveStream != null && !_treadPlayer.Playing)
            {
                _treadPlayer.PitchScale = (float)GD.RandRange(0.96, 1.04);
                _treadPlayer.Play();
            }
        }
        else if (_treadPlayer.Playing)
        {
            _treadPlayer.Stop();
        }
    }

    public void SetMasterVolumeLinear(float volumeLinear)
    {
        MasterVolumeLinear = Mathf.Clamp(volumeLinear, 0.0f, 1.0f);
        if (MasterVolumeLinear > 0.01f && IsMuted)
        {
            IsMuted = false;
        }

        ApplyMasterBusVolume();
        EmitSignal(SignalName.VolumeChanged, MasterVolumeLinear, IsMuted);
    }

    public void StepMasterVolume(float delta)
    {
        SetMasterVolumeLinear(Mathf.Snapped(MasterVolumeLinear + delta, 0.1f));
    }

    public void ToggleMute()
    {
        IsMuted = !IsMuted;
        ApplyMasterBusVolume();
        EmitSignal(SignalName.VolumeChanged, MasterVolumeLinear, IsMuted);
    }

    private void OnTreadClipFinished()
    {
        if (_treadActive && _treadMoveStream != null)
        {
            _treadPlayer.Play();
        }
    }

    private void PlayOneShot(AudioStream? stream, float volumeDb, float pitchScale)
    {
        if (stream == null || _sfxPool.Count == 0)
        {
            return;
        }

        AudioStreamPlayer player = _sfxPool[_poolCursor];
        _poolCursor = (_poolCursor + 1) % _sfxPool.Count;

        player.Stream = stream;
        player.VolumeDb = volumeDb;
        player.PitchScale = Mathf.Clamp(pitchScale, 0.5f, 1.8f);
        player.Play();
    }

    private void ApplyMasterBusVolume()
    {
        int masterIdx = AudioServer.GetBusIndex("Master");
        if (masterIdx < 0)
        {
            return;
        }

        AudioServer.SetBusMute(masterIdx, IsMuted || MasterVolumeLinear <= 0.001f);
        float db = MasterVolumeLinear <= 0.001f ? -60.0f : Mathf.LinearToDb(MasterVolumeLinear);
        AudioServer.SetBusVolumeDb(masterIdx, db);
    }
}
