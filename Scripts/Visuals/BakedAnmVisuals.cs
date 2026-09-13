using System.Text.Json;
using Godot;
using MegaCrit.Sts2.Core.Nodes.Combat;
using FileAccess = Godot.FileAccess;

namespace FBE.Scripts.Visuals;

/// <summary>
/// 播放由 ANM2 离线转换器生成的透明序列帧与 timeline.json。
/// 运行时不读取原始 ANM2；所有插值、裁切和图层摆放均已在转换阶段解析。
/// </summary>
public abstract partial class BakedAnmVisuals : NCreatureVisuals
{
	private const float IntentGap = 40f;
	private BakedAnmTimeline? _timeline;
	private string _activeTimelinePath = string.Empty;
	private readonly List<Sprite2D> _layerSprites = [];
	private readonly List<Texture2D[]> _layerFrames = [];
	private readonly List<ShaderMaterial> _layerMaterials = [];
	private readonly Dictionary<string, (BakedAnmTimeline Timeline, List<Texture2D[]> Frames)> _timelineCache = [];
	private Node2D? _visualRoot;
	private double _elapsed;
	private int _frameIndex;
	private bool _isPlayingOneShot;
	private bool _restoreIdleAfterOneShot;
	private bool _isTimelinePaused;
	private TaskCompletionSource<bool>? _oneShotCompletion;

	protected abstract string TimelinePath { get; }
	protected virtual float VisualScale => 1f;
	/// <summary>只偏移动画贴图，不影响遭遇站位、碰撞范围或战斗 UI。</summary>
	protected virtual Vector2 SpriteOffset => Vector2.Zero;
	/// <summary>意图锚点的额外偏移，使用战斗场景坐标。</summary>
	protected virtual Vector2 IntentOffset => Vector2.Zero;
	protected IReadOnlyList<ShaderMaterial> LayerMaterials => _layerMaterials;
	/// <summary>仅包含动画贴图的根节点；移动它不会带走意图、血条锚点或选择范围。</summary>
	protected Node2D? VisualRoot => _visualRoot;

	public override void _Ready()
	{
		LoadAndCreateVisuals();
		base._Ready();
	}

	public override void _ExitTree()
	{
		// 战斗结束或怪物被移除时，不能让等待单次动作的战斗命令永久悬挂。
		_oneShotCompletion?.TrySetResult(false);
		_oneShotCompletion = null;
		base._ExitTree();
	}

	public override void _Process(double delta)
	{
		base._Process(delta);
		if (_timeline == null)
			return;
		if (_isTimelinePaused)
		{
			UpdateLayerEffects(delta);
			return;
		}

		_elapsed += delta;
		var frameDuration = 1.0 / _timeline.Fps;
		while (_elapsed >= frameDuration)
		{
			_elapsed -= frameDuration;
			if (_isPlayingOneShot && _frameIndex >= _timeline.FrameCount - 1)
			{
				var completedTimelinePath = _activeTimelinePath;
				_isPlayingOneShot = false;
				OnOneShotCompleted(completedTimelinePath);
				if (_restoreIdleAfterOneShot)
					RestoreIdleTimeline();
				else
					_isTimelinePaused = true;
				_oneShotCompletion?.TrySetResult(true);
				_oneShotCompletion = null;
				break;
			}

			_frameIndex = (_frameIndex + 1) % _timeline.FrameCount;
			ApplyFrame(_frameIndex);
		}

		UpdateLayerEffects(delta);
	}

	/// <summary>为每个 ANM 图层创建独立材质；需要运行时特效的子类可重写。</summary>
	protected virtual ShaderMaterial? CreateLayerMaterial(int layerIndex)
	{
		return null;
	}

	/// <summary>在每帧更新由子类管理的运行时材质参数。</summary>
	protected virtual void UpdateLayerEffects(double delta)
	{
	}

	/// <summary>在时间线到达由 ANM2 导出的事件帧时通知子类。</summary>
	protected virtual void OnTimelineEvent(string timelinePath, string eventName, int frame)
	{
	}

	/// <summary>在单次时间线结束、切换回默认时间线之前通知子类。</summary>
	protected virtual void OnOneShotCompleted(string timelinePath)
	{
	}

	/// <summary>播放单次时间线，结束后自动回到默认 Idle。</summary>
	protected Task PlayOneShotAndReturnAsync(string timelinePath)
	{
		return TryPlayOneShotAsync(timelinePath, restoreIdle: true, out var playback)
			? playback
			: Task.CompletedTask;
	}

	/// <summary>播放单次时间线并停在最后一帧。</summary>
	protected Task PlayOneShotAndHoldAsync(string timelinePath)
	{
		return TryPlayOneShotAsync(timelinePath, restoreIdle: false, out var playback)
			? playback
			: Task.CompletedTask;
	}

	/// <summary>尝试播放单次时间线，并允许调用方区分“播放结束”和“资源无法启动”。</summary>
	protected bool TryPlayOneShotAsync(string timelinePath, bool restoreIdle, out Task playback)
	{
		if (!TryActivateTimeline(timelinePath))
		{
			playback = Task.CompletedTask;
			return false;
		}

		_oneShotCompletion?.TrySetResult(false);
		_isPlayingOneShot = true;
		_restoreIdleAfterOneShot = restoreIdle;
		_oneShotCompletion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		playback = _oneShotCompletion.Task;
		return true;
	}

	/// <summary>切换到一条持续循环的时间线，直到其它时间线取代它。</summary>
	protected bool TryPlayLoop(string timelinePath)
	{
		if (!TryActivateTimeline(timelinePath))
			return false;

		_oneShotCompletion?.TrySetResult(false);
		_oneShotCompletion = null;
		_isPlayingOneShot = false;
		_restoreIdleAfterOneShot = false;
		return true;
	}

	/// <summary>取得时间线按当前播放器语义完整播放一次所需的秒数。</summary>
	protected bool TryGetTimelinePlaybackDuration(string timelinePath, out float duration)
	{
		if (!TryLoadTimeline(timelinePath, out var timeline, out _))
		{
			duration = 0f;
			return false;
		}

		// 第 0 帧会立即显示；播放器在经过 FrameCount 个 tick 后结束单次播放。
		duration = (float)timeline.FrameCount / timeline.Fps;
		return true;
	}

	/// <summary>立即恢复当前形态的默认 Idle 时间线。</summary>
	protected void RestoreIdleImmediately()
	{
		_oneShotCompletion?.TrySetResult(false);
		_oneShotCompletion = null;
		_isPlayingOneShot = false;
		_restoreIdleAfterOneShot = false;
		RestoreIdleTimeline();
	}

	/// <summary>取得当前时间线所有帧可见像素并集在画布全局坐标中的范围。</summary>
	protected bool TryGetCurrentVisualGlobalBounds(out Rect2 globalBounds)
	{
		if (_timeline == null || _visualRoot == null || !GodotObject.IsInstanceValid(_visualRoot))
		{
			globalBounds = default;
			return false;
		}

		var bounds = _timeline.Bounds;
		var localPosition = new Vector2(
			bounds.X - _timeline.OriginX + SpriteOffset.X,
			bounds.Y - _timeline.OriginY + SpriteOffset.Y);
		var localEnd = localPosition + new Vector2(bounds.Width, bounds.Height);
		var corners = new[]
		{
			_visualRoot.ToGlobal(localPosition),
			_visualRoot.ToGlobal(new Vector2(localEnd.X, localPosition.Y)),
			_visualRoot.ToGlobal(localEnd),
			_visualRoot.ToGlobal(new Vector2(localPosition.X, localEnd.Y)),
		};
		var minimum = corners[0];
		var maximum = corners[0];
		foreach (var corner in corners.Skip(1))
		{
			minimum = new Vector2(MathF.Min(minimum.X, corner.X), MathF.Min(minimum.Y, corner.Y));
			maximum = new Vector2(MathF.Max(maximum.X, corner.X), MathF.Max(maximum.Y, corner.Y));
		}

		globalBounds = new Rect2(minimum, maximum - minimum);
		return true;
	}

	/// <summary>仅隐藏动画贴图；意图、中心点和对话锚点保持可用。</summary>
	protected void SetLayerVisualsVisible(bool visible)
	{
		if (_visualRoot != null)
			_visualRoot.Visible = visible;
	}

	private void LoadAndCreateVisuals()
	{
		if (!TryLoadTimeline(TimelinePath, out var timeline, out var frames))
			return;
		_timeline = timeline;
		_activeTimelinePath = TimelinePath;
		_isTimelinePaused = false;
		_visualRoot = new Node2D
		{
			Name = "Visuals",
			UniqueNameInOwner = true,
			TextureFilter = TextureFilterEnum.Nearest,
			Scale = Vector2.One * VisualScale
		};
		AddOwnedChild(_visualRoot);
		RebuildLayerSprites(_timeline, frames);

		var bounds = _timeline.Bounds;
		var boundsPosition = new Vector2(bounds.X - _timeline.OriginX, bounds.Y - _timeline.OriginY) * VisualScale;
		var boundsSize = new Vector2(bounds.Width, bounds.Height) * VisualScale;
		AddOwnedChild(new Control
		{
			Name = "Bounds",
			UniqueNameInOwner = true,
			Position = boundsPosition,
			Size = boundsSize
		});
		AddOwnedChild(new Marker2D
		{
			Name = "IntentPos",
			UniqueNameInOwner = true,
			Position = new Vector2(boundsPosition.X + boundsSize.X / 2f, boundsPosition.Y - IntentGap) + IntentOffset
		});
		AddOwnedChild(new Marker2D
		{
			Name = "CenterPos",
			UniqueNameInOwner = true,
			Position = boundsPosition + boundsSize / 2f
		});
		AddOwnedChild(new Marker2D
		{
			Name = "TalkPos",
			UniqueNameInOwner = true,
			Position = boundsPosition + new Vector2(12f, 20f)
		});
	}

	private bool TryActivateTimeline(string timelinePath)
	{
		if (!TryLoadTimeline(timelinePath, out var timeline, out var frames))
		{
			return false;
		}

		_timeline = timeline;
		_activeTimelinePath = timelinePath;
		_isTimelinePaused = false;
		if (frames.Count != _layerSprites.Count)
			RebuildLayerSprites(timeline, frames);
		else
		{
			_layerFrames.Clear();
			_layerFrames.AddRange(frames);
			UpdateLayerPositions(timeline);
		}
		_frameIndex = 0;
		_elapsed = 0;
		ApplyFrame(0);
		return true;
	}

	private void RebuildLayerSprites(BakedAnmTimeline timeline, List<Texture2D[]> frames)
	{
		if (_visualRoot == null)
			return;

		foreach (var sprite in _layerSprites)
		{
			_visualRoot.RemoveChild(sprite);
			sprite.QueueFree();
		}
		_layerSprites.Clear();
		_layerMaterials.Clear();
		_layerFrames.Clear();
		_layerFrames.AddRange(frames);

		for (var layerIndex = 0; layerIndex < timeline.Layers.Length; layerIndex++)
		{
			var sprite = new Sprite2D
			{
				Name = $"Layer{layerIndex:D2}",
				Centered = false,
				TextureFilter = TextureFilterEnum.Nearest,
				Texture = frames[layerIndex][0]
			};
			var material = CreateLayerMaterial(layerIndex);
			if (material != null)
			{
				sprite.Material = material;
				_layerMaterials.Add(material);
			}
			_visualRoot.AddChild(sprite);
			sprite.Owner = this;
			_layerSprites.Add(sprite);
		}
		UpdateLayerPositions(timeline);
	}

	private void UpdateLayerPositions(BakedAnmTimeline timeline)
	{
		var position = new Vector2(-timeline.OriginX, -timeline.OriginY) + SpriteOffset;
		foreach (var sprite in _layerSprites)
			sprite.Position = position;
	}

	private void RestoreIdleTimeline()
	{
		if (!TryActivateTimeline(TimelinePath))
			return;
	}

	private bool TryLoadTimeline(string timelinePath, out BakedAnmTimeline timeline, out List<Texture2D[]> frames)
	{
		if (_timelineCache.TryGetValue(timelinePath, out var cached))
		{
			timeline = cached.Timeline;
			frames = cached.Frames;
			return true;
		}

		var json = FileAccess.GetFileAsString(timelinePath);
		var loadedTimeline = JsonSerializer.Deserialize<BakedAnmTimeline>(json,
			new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
		if (loadedTimeline is not { Schema: BakedAnmTimeline.SchemaName } ||
			loadedTimeline.Fps <= 0 || loadedTimeline.FrameCount <= 0 || loadedTimeline.Layers.Length == 0)
		{
			GD.PushError($"[FBE][BakedAnm] Invalid timeline: {timelinePath}");
			timeline = null!;
			frames = null!;
			return false;
		}

		var loadedFrames = new List<Texture2D[]>(loadedTimeline.Layers.Length);
		for (var layerIndex = 0; layerIndex < loadedTimeline.Layers.Length; layerIndex++)
		{
			var layer = loadedTimeline.Layers[layerIndex];
			if (layer.Frames.Length != loadedTimeline.FrameCount)
			{
				GD.PushError($"[FBE][BakedAnm] Layer {layerIndex} has an invalid frame count: {timelinePath}");
				timeline = null!;
				frames = null!;
				return false;
			}

			var textures = layer.Frames.Select(path => GD.Load<Texture2D>(path)).ToArray();
			if (textures.Any(texture => texture == null))
			{
				GD.PushError($"[FBE][BakedAnm] Missing frame texture in: {timelinePath}");
				timeline = null!;
				frames = null!;
				return false;
			}
			loadedFrames.Add(textures.Select(texture => texture!).ToArray());
		}

		timeline = loadedTimeline;
		frames = loadedFrames;
		_timelineCache.Add(timelinePath, (timeline, frames));
		return true;
	}

	private void ApplyFrame(int frameIndex)
	{
		for (var layerIndex = 0; layerIndex < _layerSprites.Count; layerIndex++)
			_layerSprites[layerIndex].Texture = _layerFrames[layerIndex][frameIndex];
		foreach (var animationEvent in _timeline?.Events ?? [])
		{
			if (animationEvent.Frame == frameIndex)
				OnTimelineEvent(_activeTimelinePath, animationEvent.Name, frameIndex);
		}
	}

	private void AddOwnedChild(Node node)
	{
		AddChild(node);
		node.Owner = this;
	}

	private sealed class BakedAnmTimeline
	{
		public const string SchemaName = "FBE.BakedAnmTimeline/v1";
		public string Schema { get; init; } = string.Empty;
		public int Fps { get; init; }
		public int FrameCount { get; init; }
		public int CanvasWidth { get; init; }
		public int CanvasHeight { get; init; }
		public float OriginX { get; init; }
		public float OriginY { get; init; }
		public BakedAnmBounds Bounds { get; init; } = new();
		public BakedAnmEvent[] Events { get; init; } = [];
		public BakedAnmLayer[] Layers { get; init; } = [];
	}

	private sealed class BakedAnmEvent
	{
		public string Name { get; init; } = string.Empty;
		public int Frame { get; init; }
	}

	private sealed class BakedAnmBounds
	{
		public float X { get; init; }
		public float Y { get; init; }
		public float Width { get; init; }
		public float Height { get; init; }
	}

	private sealed class BakedAnmLayer
	{
		public int LayerId { get; init; }
		public string[] Frames { get; init; } = [];
	}
}
