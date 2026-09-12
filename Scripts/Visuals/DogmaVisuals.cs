using FBE.Scripts.Monsters;
using Godot;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace FBE.Scripts.Visuals;

/// <summary>教条两个阶段的动画与实时失真效果。</summary>
public sealed partial class DogmaVisuals : DogmaEffectVisuals
{
	private const float StageTwoHealthBarWidthMultiplier = 1.5f;
	// 二阶段意图额外上移；需要继续调整时只改此数值（战斗场景像素）。
	private const float StageTwoIntentUpwardOffset = 24f;
	private const string StageOneIdleTimelinePath = "res://FBE/animations/Dogma/dogma_idle/timeline.json";
	private const string GodheadAttackTimelinePath = "res://FBE/animations/Dogma/dogma_godhead_attack/timeline.json";
	private const string BrimstoneAttackTimelinePath = "res://FBE/animations/Dogma/dogma_brimstone_attack/timeline.json";
	private const string ScreamTimelinePath = "res://FBE/animations/Dogma/dogma_scream/timeline.json";
	private const string StageTwoSinkTimelinePath = "res://FBE/animations/Dogma/dogma_stage_two_sink/timeline.json";
	private const string StageTwoAppearTimelinePath = "res://FBE/animations/Dogma/dogma_stage_two_appear/timeline.json";
	private const string StageTwoIdleTimelinePath = "res://FBE/animations/Dogma/dogma_stage_two_idle/timeline.json";
	private const string StageTwoFeatherAttackTimelinePath = "res://FBE/animations/Dogma/dogma_stage_two_feather_attack/timeline.json";
	private const string StageTwoDeathTimelinePath = "res://FBE/animations/Dogma/dogma_stage_two_death/timeline.json";
	private const string StageTwoDeathFlashTimelinePath = "res://FBE/animations/Dogma/dogma_stage_two_death_flash/timeline.json";
	private const int StageTwoDeathStaticStartFrame = 40;
	private const int StageTwoDeathJingleFrame = 80;
	private const int StageTwoDeathFrameCount = 141;
	private bool _isStageTwo;
	private bool _stageTwoHealthBarAdjusted;
	private bool _stageTwoIntentAdjusted;
	private bool _isStageTwoDeathStaticFading;
	private double _stageTwoDeathStaticElapsed;
	private bool _stageTwoDeathAudioFinished;
	private DogmaDeathFullscreenFlash? _stageTwoDeathFlash;

	protected override string TimelinePath => _isStageTwo ? StageTwoIdleTimelinePath : StageOneIdleTimelinePath;
	protected override float VisualScale => 4f;
	// 教条本体的单独贴图微调；需要继续上下或左右调整时只改此处。
	protected override Godot.Vector2 SpriteOffset => new(0f, -12f);
	// SpriteOffset 位于缩放后的 Visuals 子树内，意图锚点需乘相同缩放才会保持同一屏幕位移。
	protected override Godot.Vector2 IntentOffset => SpriteOffset * VisualScale;
	protected override float GlitchIntervalMin => 3f;
	protected override float GlitchIntervalMax => 5f;
	protected override float GlitchDurationMin => 0.5f;
	protected override float GlitchDurationMax => 1.5f;
	protected override float ActiveGlitchStrength => 80f / 255f;
	// 参考渲染中的嘴部锚点，使用未缩放的 Dogma 动画坐标；光束须随本体的视觉缩放和贴图微调同步。
	private static readonly Godot.Vector2 BrimstoneMouthInAnimationSpace = new(10f, -28.75f);
	internal Godot.Vector2 BrimstoneBeamAnchor => (BrimstoneMouthInAnimationSpace + SpriteOffset) * VisualScale;

	/// <summary>按时间线事件映射一阶段死亡、二阶段复活与羽毛攻击音效。</summary>
	protected override void OnTimelineEvent(string timelinePath, string eventName, int frame)
	{
		if (timelinePath.Equals(StageTwoDeathTimelinePath, StringComparison.OrdinalIgnoreCase))
		{
			if (frame == StageTwoDeathStaticStartFrame && eventName.Equals("Sound", StringComparison.OrdinalIgnoreCase))
			{
				_stageTwoDeathStaticElapsed = 0;
				_isStageTwoDeathStaticFading = true;
				DogmaBattleAudio.StartStageTwoDeathStatic();
			}
			else if (frame == StageTwoDeathJingleFrame && eventName.Equals("Shoot", StringComparison.OrdinalIgnoreCase))
			{
				PlayStageTwoDeathFullscreenFlash();
				FinishStageTwoDeathAudio();
			}
			return;
		}

		if (timelinePath.Equals(StageTwoSinkTimelinePath, StringComparison.OrdinalIgnoreCase))
		{
			if (frame == 48 && eventName.Equals("Splat", StringComparison.OrdinalIgnoreCase))
				DogmaBattleAudio.PlayStageOneTransitionSplat();
			return;
		}

		if (timelinePath.Equals(StageTwoAppearTimelinePath, StringComparison.OrdinalIgnoreCase) &&
		    frame == 45 && eventName.Equals("Shoot", StringComparison.OrdinalIgnoreCase))
			DogmaBattleAudio.PlayStageTwoTransformEnd();

		if (timelinePath.Equals(StageTwoFeatherAttackTimelinePath, StringComparison.OrdinalIgnoreCase) &&
		    eventName.Equals("Sound", StringComparison.OrdinalIgnoreCase))
			DogmaBattleAudio.PlayFeatherAttack();
	}

	protected override void UpdateLayerEffects(double delta)
	{
		base.UpdateLayerEffects(delta);
		if (!_isStageTwoDeathStaticFading)
			return;

		_stageTwoDeathStaticElapsed += delta;
		var fadeDuration = (StageTwoDeathJingleFrame - StageTwoDeathStaticStartFrame) / 30f;
		DogmaBattleAudio.SetStageTwoDeathStaticProgress((float)(_stageTwoDeathStaticElapsed / fadeDuration));
	}

	/// <summary>播放一阶段沉入地板的动作，结束后只隐藏贴图。</summary>
	public async Task PlayStageTwoSinkAsync()
	{
		var playback = PlayOneShotAndHoldAsync(StageTwoSinkTimelinePath);
		// ID 30 在 Transition 第 0 帧播放；直接绑定动画启动，避免被通用 Sound 事件误映射。
		DogmaBattleAudio.PlayStageOneTransitionStart();
		await playback;
		SetLayerVisualsVisible(false);
	}

	/// <summary>显示并播放二阶段升起动作，结束后进入二阶段 Idle。</summary>
	public Task PlayStageTwoAppearAsync()
	{
		_isStageTwo = true;
		MoveStageTwoIntentUpward();
		ExpandStageTwoHealthBar();
		SetLayerVisualsVisible(true);
		var playback = PlayOneShotAndReturnAsync(StageTwoAppearTimelinePath);
		// 原游戏在 Appear 第 0 帧由复活逻辑直接播放，不依赖第 21 帧的 Sound 事件。
		DogmaBattleAudio.PlayStageTwoTransform();
		return playback;
	}

	private void MoveStageTwoIntentUpward()
	{
		if (_stageTwoIntentAdjusted)
			return;

		var intentPosition = GetNodeOrNull<Marker2D>("%IntentPos");
		if (intentPosition == null)
			return;

		_stageTwoIntentAdjusted = true;
		intentPosition.Position += Vector2.Up * StageTwoIntentUpwardOffset;
	}

	/// <summary>只扩展二阶段血条及其名称、能力布局，不改变本体碰撞范围和意图锚点。</summary>
	private void ExpandStageTwoHealthBar()
	{
		if (_stageTwoHealthBarAdjusted || GetParent() is not NCreature creatureNode)
			return;

		var stateDisplay = creatureNode.GetNodeOrNull<NCreatureStateDisplay>("%HealthBar");
		var hitbox = creatureNode.Hitbox;
		if (hitbox == null || stateDisplay == null)
			return;

		_stageTwoHealthBarAdjusted = true;
		var originalPosition = hitbox.GlobalPosition;
		var originalSize = hitbox.Size;
		var padding = (24f - creatureNode.Entity.Monster?.HpBarSizeReduction).GetValueOrDefault();
		var targetWidth = (originalSize.X + padding) * StageTwoHealthBarWidthMultiplier - padding;
		var widthIncrease = targetWidth - originalSize.X;
		hitbox.GlobalPosition = originalPosition - Vector2.Right * widthIncrease * 0.5f;
		hitbox.Size = new Vector2(targetWidth, originalSize.Y);
		stateDisplay.SetCreatureBounds(hitbox);
		hitbox.GlobalPosition = originalPosition;
		hitbox.Size = originalSize;
	}

	/// <summary>播放 Godhead 的 Start、三次 Shoot 与 End 拼接动作，并在结束后恢复 Idle。</summary>
	public Task PlayGodheadAttackAsync()
	{
		return PlayOneShotAndReturnAsync(GodheadAttackTimelinePath);
	}

	/// <summary>播放 Scream 单次动作，并在结束后恢复 Idle。</summary>
	public Task PlayScreamAsync()
	{
		return PlayOneShotAndReturnAsync(ScreamTimelinePath);
	}

	/// <summary>本体与独立硫磺火并行播放；光束压缩完毕后才视为动作视觉结束。</summary>
	public Task PlayBrimstoneAttackAsync()
	{
		DogmaBattleAudio.PlayBrimstoneCharge();
		var bodyPlayback = PlayOneShotAndReturnAsync(BrimstoneAttackTimelinePath);
		var beam = new DogmaBrimstoneBeam();
		AddChild(beam);
		beam.Start(EffectFrame, BrimstoneBeamAnchor);
		return Task.WhenAll(bodyPlayback, beam.Playback);
	}

	/// <summary>播放二阶段羽毛攻击单次动作，并在结束后恢复 Idle。</summary>
	public Task PlayStageTwoFeatherAttackAsync()
	{
		return PlayOneShotAndReturnAsync(StageTwoFeatherAttackTimelinePath);
	}

	/// <summary>播放二阶段最终死亡动作；收尾音效不作为战斗结算的等待条件。</summary>
	public async Task PlayStageTwoDeathAsync()
	{
		_isStageTwoDeathStaticFading = false;
		_stageTwoDeathStaticElapsed = 0;
		_stageTwoDeathAudioFinished = false;
		await PlayOneShotAndHoldAsync(StageTwoDeathTimelinePath);
		FinishStageTwoDeathAudio();
	}

	private void FinishStageTwoDeathAudio()
	{
		if (_stageTwoDeathAudioFinished)
			return;

		_stageTwoDeathAudioFinished = true;
		_isStageTwoDeathStaticFading = false;
		DogmaBattleAudio.FinishStageTwoDeathAudio();
	}

	private void PlayStageTwoDeathFullscreenFlash()
	{
		if (_stageTwoDeathFlash != null && GodotObject.IsInstanceValid(_stageTwoDeathFlash))
			return;

		_stageTwoDeathFlash = new DogmaDeathFullscreenFlash(VisualScale, SpriteOffset);
		AddChild(_stageTwoDeathFlash);
		if (!_stageTwoDeathFlash.Start(StageTwoDeathFlashTimelinePath))
			_stageTwoDeathFlash = null;
	}
}
