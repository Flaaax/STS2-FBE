using System.Text.Json;
using Godot;
using FileAccess = Godot.FileAccess;

namespace FBE.Scripts.Visuals;

/// <summary>独立重放 Dogma 二阶段核爆攻击的光球 Open、Idle 与 Fizzle。</summary>
public sealed partial class DogmaNukeOrb : Node2D
{
	private const string OpenTimelinePath =
		"res://FBE/animations/Dogma/dogma_stage_two_nuke_orb_open/timeline.json";

	private const string IdleTimelinePath =
		"res://FBE/animations/Dogma/dogma_stage_two_nuke_orb_idle/timeline.json";

	private const string FizzleTimelinePath =
		"res://FBE/animations/Dogma/dogma_stage_two_nuke_orb_fizzle/timeline.json";

	private readonly float _visualScale;
	private readonly Vector2 _spriteOffset;
	private readonly List<Sprite2D> _sprites = [];
	private readonly List<Texture2D[]> _frames = [];
	private readonly Dictionary<string, (OrbTimeline Timeline, List<Texture2D[]> Frames)> _cache = [];

	private readonly TaskCompletionSource<bool> _completion =
		new(TaskCreationOptions.RunContinuationsAsynchronously);

	private OrbTimeline? _timeline;
	private PlaybackMode _mode;
	private double _elapsed;
	private int _frameIndex;

	public DogmaNukeOrb(float visualScale, Vector2 spriteOffset)
	{
		_visualScale = visualScale;
		_spriteOffset = spriteOffset;
		Name = "DogmaNukeOrb";
		ZIndex = 1;
	}

	public override void _ExitTree()
	{
		_completion.TrySetResult(false);
		base._ExitTree();
	}

	/// <summary>在本体 NukeStart 的原始 Sound Trigger 到达时显示光球。</summary>
	public bool Start()
	{
		Position = _spriteOffset * _visualScale;
		Scale = Vector2.One * _visualScale;
		TextureFilter = TextureFilterEnum.Nearest;
		if (!TryActivate(OpenTimelinePath))
		{
			_completion.TrySetResult(false);
			QueueFree();
			return false;
		}

		_mode = PlaybackMode.Open;
		return true;
	}

	/// <summary>开始消散；调用方在这一瞬间同步播放开火音并结算伤害。</summary>
	public Task PlayFizzleAsync(Action onPrepareToDisappear)
	{
		ArgumentNullException.ThrowIfNull(onPrepareToDisappear);
		if (!TryActivate(FizzleTimelinePath))
		{
			_completion.TrySetResult(false);
			return _completion.Task;
		}

		_mode = PlaybackMode.Fizzle;
		onPrepareToDisappear();
		return _completion.Task;
	}

	public override void _Process(double delta)
	{
		if (_timeline == null || _mode == PlaybackMode.None)
			return;

		_elapsed += delta;
		var frameDuration = 1.0 / _timeline.Fps;
		while (_elapsed >= frameDuration)
		{
			_elapsed -= frameDuration;
			if (_mode == PlaybackMode.Open && _frameIndex >= _timeline.FrameCount - 1)
			{
				if (!TryActivate(IdleTimelinePath))
				{
					_completion.TrySetResult(false);
					QueueFree();
					return;
				}

				_mode = PlaybackMode.Idle;
				continue;
			}

			if (_mode == PlaybackMode.Fizzle && _frameIndex >= _timeline.FrameCount - 1)
			{
				_mode = PlaybackMode.None;
				_completion.TrySetResult(true);
				QueueFree();
				return;
			}

			_frameIndex = (_frameIndex + 1) % _timeline.FrameCount;
			ApplyFrame();
		}
	}

	private bool TryActivate(string timelinePath)
	{
		if (!TryLoad(timelinePath, out var timeline, out var frames))
			return false;

		_timeline = timeline;
		_elapsed = 0;
		_frameIndex = 0;
		RebuildSprites(frames);
		ApplyFrame();
		return true;
	}

	private bool TryLoad(string timelinePath, out OrbTimeline timeline, out List<Texture2D[]> frames)
	{
		if (_cache.TryGetValue(timelinePath, out var cached))
		{
			timeline = cached.Timeline;
			frames = cached.Frames;
			return true;
		}

		var loaded = JsonSerializer.Deserialize<OrbTimeline>(FileAccess.GetFileAsString(timelinePath),
			new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
		if (loaded is not { Schema: "FBE.BakedAnmTimeline/v1", Fps: > 0, FrameCount: > 0 } ||
		    loaded.Layers.Length == 0)
		{
			GD.PushError($"[FBE][Dogma] Invalid nuke orb timeline: {timelinePath}");
			timeline = null!;
			frames = null!;
			return false;
		}

		var loadedFrames = new List<Texture2D[]>(loaded.Layers.Length);
		foreach (var layer in loaded.Layers)
		{
			if (layer.Frames.Length != loaded.FrameCount)
			{
				GD.PushError($"[FBE][Dogma] Invalid nuke orb frame count: {timelinePath}");
				timeline = null!;
				frames = null!;
				return false;
			}

			var textures = layer.Frames.Select(GD.Load<Texture2D>).ToArray();
			if (textures.Any(texture => texture == null))
			{
				GD.PushError($"[FBE][Dogma] Missing nuke orb texture: {timelinePath}");
				timeline = null!;
				frames = null!;
				return false;
			}

			loadedFrames.Add(textures.Select(texture => texture!).ToArray());
		}

		timeline = loaded;
		frames = loadedFrames;
		_cache.Add(timelinePath, (loaded, loadedFrames));
		return true;
	}

	private void RebuildSprites(List<Texture2D[]> frames)
	{
		foreach (var sprite in _sprites)
		{
			RemoveChild(sprite);
			sprite.QueueFree();
		}

		_sprites.Clear();
		_frames.Clear();
		_frames.AddRange(frames);

		foreach (var layerFrames in frames)
		{
			var sprite = new Sprite2D
			{
				Centered = false,
				TextureFilter = TextureFilterEnum.Nearest,
				Position = new Vector2(-_timeline!.OriginX, -_timeline.OriginY),
				Texture = layerFrames[0]
			};
			AddChild(sprite);
			_sprites.Add(sprite);
		}
	}

	private void ApplyFrame()
	{
		for (var index = 0; index < _sprites.Count; index++)
			_sprites[index].Texture = _frames[index][_frameIndex];
	}

	private enum PlaybackMode
	{
		None,
		Open,
		Idle,
		Fizzle
	}

	private sealed class OrbTimeline
	{
		public string Schema { get; init; } = string.Empty;
		public int Fps { get; init; }
		public int FrameCount { get; init; }
		public float OriginX { get; init; }
		public float OriginY { get; init; }
		public OrbLayer[] Layers { get; init; } = [];
	}

	private sealed class OrbLayer
	{
		public string[] Frames { get; init; } = [];
	}
}