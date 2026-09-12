using System.Text.Json;
using Godot;
using FileAccess = Godot.FileAccess;

namespace FBE.Scripts.Visuals;

/// <summary>按 ANM2 原始图层数据播放 Dogma 死亡时的全屏闪光。</summary>
public sealed partial class DogmaDeathFullscreenFlash : Node2D
{
	private const string SchemaName = "FBE.BakedAnmFullscreenTimeline/v1";
	private readonly float _visualScale;
	private readonly Vector2 _spriteOffset;
	private readonly Sprite2D _sprite = new() { Centered = false, TextureFilter = TextureFilterEnum.Nearest };
	private FullscreenTimeline? _timeline;
	private double _elapsed;
	private int _frameIndex;

	public DogmaDeathFullscreenFlash(float visualScale, Vector2 spriteOffset)
	{
		_visualScale = visualScale;
		_spriteOffset = spriteOffset;
		Name = "DogmaDeathFullscreenFlash";
		ZAsRelative = false;
		ZIndex = 100;
	}

	public bool Start(string timelinePath)
	{
		var json = FileAccess.GetFileAsString(timelinePath);
		_timeline = JsonSerializer.Deserialize<FullscreenTimeline>(json,
			new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
		if (_timeline is not { Schema: SchemaName, Fps: > 0 } || _timeline.Frames.Length == 0)
		{
			GD.PushError($"[FBE][Dogma] Invalid fullscreen timeline: {timelinePath}");
			QueueFree();
			return false;
		}

		Position = _spriteOffset * _visualScale;
		Scale = Vector2.One * _visualScale;
		AddChild(_sprite);
		ApplyFrame(0);
		return true;
	}

	public override void _Process(double delta)
	{
		if (_timeline == null)
			return;

		_elapsed += delta;
		var frameDuration = 1.0 / _timeline.Fps;
		while (_elapsed >= frameDuration)
		{
			_elapsed -= frameDuration;
			_frameIndex++;
			if (_frameIndex >= _timeline.Frames.Length)
			{
				QueueFree();
				return;
			}
			ApplyFrame(_frameIndex);
		}
	}

	private void ApplyFrame(int frameIndex)
	{
		var frame = _timeline!.Frames[frameIndex];
		_sprite.Visible = frame.Visible;
		if (!frame.Visible || string.IsNullOrEmpty(frame.Texture))
			return;

		var texture = GD.Load<Texture2D>(frame.Texture);
		if (texture == null)
		{
			GD.PushError($"[FBE][Dogma] Missing fullscreen flash texture: {frame.Texture}");
			_sprite.Visible = false;
			return;
		}

		var xScale = frame.XScale;
		var yScale = frame.YScale;
		var left = frame.XPosition - (xScale >= 0f
			? frame.XPivot * xScale
			: (frame.Width - frame.XPivot) * -xScale);
		var top = frame.YPosition - (yScale >= 0f
			? frame.YPivot * yScale
			: (frame.Height - frame.YPivot) * -yScale);
		_sprite.Texture = texture;
		_sprite.Position = new Vector2(left, top);
		_sprite.Scale = new Vector2(MathF.Abs(xScale), MathF.Abs(yScale));
		_sprite.Rotation = Mathf.DegToRad(-frame.Rotation);
	}

	private sealed class FullscreenTimeline
	{
		public string Schema { get; init; } = string.Empty;
		public int Fps { get; init; }
		public FullscreenFrame[] Frames { get; init; } = [];
	}

	private sealed class FullscreenFrame
	{
		public bool Visible { get; init; }
		public string? Texture { get; init; }
		public float XPosition { get; init; }
		public float YPosition { get; init; }
		public float XPivot { get; init; }
		public float YPivot { get; init; }
		public float XScale { get; init; }
		public float YScale { get; init; }
		public float Rotation { get; init; }
		public float Width { get; init; }
		public float Height { get; init; }
	}
}
