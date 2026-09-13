using FBE.Scripts.Monsters;
using Godot;
using System.Reflection;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;

namespace FBE.Scripts.Visuals;

/// <summary>教条两个阶段的动画与实时失真效果。</summary>
public sealed partial class DogmaVisuals : DogmaEffectVisuals
{
	private const float StageTwoHealthBarWidthMultiplier = 1.5f;
	private const float StageTwoHitboxHeightMultiplier = 1.5f;
	// 二阶段意图额外上移；需要继续调整时只改此数值（战斗场景像素）。
	private const float StageTwoIntentUpwardOffset = 48f;
	private const string StageOneIdleTimelinePath = "res://FBE/animations/Dogma/dogma_idle/timeline.json";
	private const string GodheadAttackTimelinePath = "res://FBE/animations/Dogma/dogma_godhead_attack/timeline.json";
	private const string BrimstoneAttackTimelinePath = "res://FBE/animations/Dogma/dogma_brimstone_attack/timeline.json";
	private const string ScreamTimelinePath = "res://FBE/animations/Dogma/dogma_scream/timeline.json";
	private const string StageTwoSinkTimelinePath = "res://FBE/animations/Dogma/dogma_stage_two_sink/timeline.json";
	private const string StageTwoAppearTimelinePath = "res://FBE/animations/Dogma/dogma_stage_two_appear/timeline.json";
	private const string StageTwoIdleTimelinePath = "res://FBE/animations/Dogma/dogma_stage_two_idle/timeline.json";
	private const string StageTwoFeatherAttackTimelinePath = "res://FBE/animations/Dogma/dogma_stage_two_feather_attack/timeline.json";
	private const string StageTwoNukeAttackTimelinePath = "res://FBE/animations/Dogma/dogma_stage_two_nuke_attack/timeline.json";
	private const string StageTwoRingStartTimelinePath = "res://FBE/animations/Dogma/dogma_stage_two_ring_start/timeline.json";
	private const string StageTwoRingLoopTimelinePath = "res://FBE/animations/Dogma/dogma_stage_two_ring_loop/timeline.json";
	private const string StageTwoRingEndTimelinePath = "res://FBE/animations/Dogma/dogma_stage_two_ring_end/timeline.json";
	private const string StageTwoDeathTimelinePath = "res://FBE/animations/Dogma/dogma_stage_two_death/timeline.json";
	private const string StageTwoDeathFlashTimelinePath = "res://FBE/animations/Dogma/dogma_stage_two_death_flash/timeline.json";
	private const int StageTwoDeathStaticStartFrame = 40;
	private const int StageTwoDeathJingleFrame = 80;
	private const int StageTwoDeathFrameCount = 141;
	private const float RingAcceleration = 600f;
	// 二阶段转圈的最大水平速度（屏幕像素/秒）；只需调整这个数值即可改变最高速度。
	private const float RingMaximumSpeed = 1800f;
	private const float RingOffscreenPadding = 4f;
	private const float RingMovementTimeoutSeconds = 30f;
	private bool _isStageTwo;
	private bool _stageTwoBoundsAdjusted;
	private bool _stageTwoIntentAdjusted;
	private bool _isStageTwoDeathStaticFading;
	private double _stageTwoDeathStaticElapsed;
	private bool _stageTwoDeathAudioFinished;
	private DogmaDeathFullscreenFlash? _stageTwoDeathFlash;
	private DogmaNukeOrb? _stageTwoNukeOrb;
	private bool _isRingRecoveryActive;
	private Vector2 _ringRecoveryTargetPosition;
	// 两个支持版本均通过此原版方法同步碰撞框、选择外框、血条、能力和意图布局。
	private static readonly MethodInfo RefreshCreatureBoundsMethod =
		typeof(NCreature).GetMethod("UpdateBounds", BindingFlags.Instance | BindingFlags.NonPublic,
			null, [typeof(Node)], null)
		?? throw new MissingMethodException(typeof(NCreature).FullName, "UpdateBounds(Node)");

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

	/// <summary>按时间线事件映射一阶段死亡、二阶段复活、Idle 翅膀及羽毛攻击音效。</summary>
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

		if (timelinePath.Equals(StageTwoIdleTimelinePath, StringComparison.OrdinalIgnoreCase) &&
		    frame == 10 && eventName.Equals("Shoot", StringComparison.OrdinalIgnoreCase))
			DogmaBattleAudio.PlayStageTwoWingFlap();

		if (timelinePath.Equals(StageTwoNukeAttackTimelinePath, StringComparison.OrdinalIgnoreCase) &&
		    frame == 7 && eventName.Equals("Sound", StringComparison.OrdinalIgnoreCase))
			StartStageTwoNukeOrb();
	}

	protected override void OnOneShotCompleted(string timelinePath)
	{
		if (!_isRingRecoveryActive ||
		    !timelinePath.Equals(StageTwoRingEndTimelinePath, StringComparison.OrdinalIgnoreCase))
			return;

		var visualRoot = VisualRoot;
		if (visualRoot != null && GodotObject.IsInstanceValid(visualRoot) && visualRoot.IsInsideTree())
			visualRoot.GlobalPosition = _ringRecoveryTargetPosition;
		_isRingRecoveryActive = false;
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
		ExpandStageTwoBounds();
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

	/// <summary>二阶段横向范围以中心扩展，高度以底边为锚点向上扩展，并同步相关战斗 UI。</summary>
	private void ExpandStageTwoBounds()
	{
		if (_stageTwoBoundsAdjusted || GetParent() is not NCreature creatureNode)
			return;

		var hitbox = creatureNode.Hitbox;
		if (hitbox == null || Bounds.Size.X <= 0f || Bounds.Size.Y <= 0f || hitbox.Size.X <= 0f)
			return;

		var padding = (24f - creatureNode.Entity.Monster?.HpBarSizeReduction).GetValueOrDefault();
		var targetHitboxWidth = (hitbox.Size.X + padding) * StageTwoHealthBarWidthMultiplier - padding;
		var targetBoundsWidth = Bounds.Size.X * targetHitboxWidth / hitbox.Size.X;
		var boundsWidthIncrease = targetBoundsWidth - Bounds.Size.X;
		var targetBoundsHeight = Bounds.Size.Y * StageTwoHitboxHeightMultiplier;
		var boundsHeightIncrease = targetBoundsHeight - Bounds.Size.Y;
		Bounds.Position -= Vector2.Right * boundsWidthIncrease * 0.5f;
		Bounds.Position += Vector2.Up * boundsHeightIncrease;
		Bounds.Size = new Vector2(targetBoundsWidth, targetBoundsHeight);
		RefreshCreatureBoundsMethod.Invoke(creatureNode, [this]);
		_stageTwoBoundsAdjusted = true;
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

	/// <summary>播放缩短后的 Nuke 动作；光球独立 Open、Idle，并在本体结束时进入 Fizzle。</summary>
	public async Task PlayStageTwoNukeAttackAsync(Action onPrepareToDisappear)
	{
		ArgumentNullException.ThrowIfNull(onPrepareToDisappear);
		try
		{
			if (!TryPlayOneShotAsync(StageTwoNukeAttackTimelinePath, restoreIdle: true, out var bodyPlayback))
				throw new InvalidOperationException("Dogma Nuke timeline could not be started.");

			await bodyPlayback;
			// 资源事件异常时仍尝试补建光球；战斗模型会在视觉失败后执行伤害降级。
			StartStageTwoNukeOrb();
			if (_stageTwoNukeOrb == null)
				return;

			await _stageTwoNukeOrb.PlayFizzleAsync(onPrepareToDisappear);
		}
		finally
		{
			if (_stageTwoNukeOrb != null && GodotObject.IsInstanceValid(_stageTwoNukeOrb))
				_stageTwoNukeOrb.QueueFree();
			_stageTwoNukeOrb = null;
		}
	}

	private void StartStageTwoNukeOrb()
	{
		if (_stageTwoNukeOrb != null && GodotObject.IsInstanceValid(_stageTwoNukeOrb))
			return;

		var orb = new DogmaNukeOrb(VisualScale, SpriteOffset);
		AddChild(orb);
		if (!orb.Start())
			return;

		_stageTwoNukeOrb = orb;
		DogmaBattleAudio.PlayStageTwoLightAppear();
	}

	/// <summary>
	/// 播放二阶段转圈的起手、三次左向穿越，以及与减速归位末段同步的收尾。命中回调不等待伤害结算，
	/// 使视觉运动始终维持恒定加速度；战斗模型负责按回调顺序结算伤害。
	/// </summary>
	public async Task PlayStageTwoRingAttackAsync(NCreature? target, Action<int> onImpact,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(onImpact);
		var visualRoot = VisualRoot ?? throw new InvalidOperationException("Dogma visual root is unavailable.");
		var originalGlobalPosition = visualRoot.GlobalPosition;

		try
		{
			var fastMode = SaveManager.Instance.PrefsSave.FastMode;
			if (fastMode == FastModeType.Instant)
			{
				for (var hitIndex = 0; hitIndex < 3; hitIndex++)
					onImpact(hitIndex);
				return;
			}

			if (!TryPlayOneShotAsync(StageTwoRingStartTimelinePath, restoreIdle: false, out var startPlayback))
				throw new InvalidOperationException("Dogma RingStart timeline could not be started.");

			DogmaBattleAudio.StartStageTwoSpinAudio();
			await startPlayback.WaitAsync(cancellationToken);

			if (!GodotObject.IsInstanceValid(this) || !IsInsideTree())
				throw new InvalidOperationException("Dogma visuals left the scene during RingStart.");
			if (!TryPlayLoop(StageTwoRingLoopTimelinePath))
				throw new InvalidOperationException("Dogma RingLoop timeline could not be started.");

			DogmaBattleAudio.EnterStageTwoSpinLoop();
			await PlayRingMovementAsync(visualRoot, target, originalGlobalPosition, fastMode, onImpact, cancellationToken);
		}
		finally
		{
			DogmaBattleAudio.StopStageTwoSpinAudio();
			_isRingRecoveryActive = false;
			if (GodotObject.IsInstanceValid(this) && IsInsideTree() &&
			    GodotObject.IsInstanceValid(visualRoot) && visualRoot.IsInsideTree())
			{
				visualRoot.GlobalPosition = originalGlobalPosition;
				RestoreIdleImmediately();
			}
		}
	}

	private async Task PlayRingMovementAsync(Node2D visualRoot, NCreature? target, Vector2 originalGlobalPosition,
		FastModeType fastMode, Action<int> onImpact, CancellationToken cancellationToken)
	{
		var tree = GetTree();
		var viewportBounds = GetViewport().GetVisibleRect();
		var speedMultiplier = fastMode == FastModeType.Fast ? 2f : 1f;
		var acceleration = RingAcceleration * speedMultiplier * speedMultiplier;
		var maximumSpeed = RingMaximumSpeed * speedMultiplier;
		var speed = 0f;
		var totalElapsed = 0f;
		var impactX = GetImpactX(target, viewportBounds);

		for (var passIndex = 0; passIndex < 3; passIndex++)
		{
			var impactTriggered = false;
			while (true)
			{
				var delta = await WaitForMovementFrame(tree, visualRoot, cancellationToken);
				totalElapsed += delta;
				if (totalElapsed > RingMovementTimeoutSeconds)
					throw new TimeoutException("Dogma ring movement exceeded its safety timeout.");

				speed = MathF.Min(maximumSpeed, speed + acceleration * delta);
				visualRoot.GlobalPosition += Vector2.Left * speed * delta;
				var bounds = RequireCurrentVisualBounds();
				if (!impactTriggered && bounds.Position.X <= impactX)
				{
					impactTriggered = true;
					onImpact(passIndex);
				}

				if (bounds.End.X <= viewportBounds.Position.X - RingOffscreenPadding)
					break;
			}

			// 玩家节点异常时仍为该次穿越发出命中信号，确保游戏行为不依赖视觉坐标。
			if (!impactTriggered)
				onImpact(passIndex);
			TeleportBeyondRightEdge(visualRoot, viewportBounds);
		}

		await DecelerateToOriginalPosition(tree, visualRoot, originalGlobalPosition, speed, totalElapsed,
			cancellationToken);
	}

	private async Task DecelerateToOriginalPosition(SceneTree tree, Node2D visualRoot, Vector2 originalGlobalPosition,
		float initialSpeed, float elapsedBeforeReturn, CancellationToken cancellationToken)
	{
		if (!TryGetTimelinePlaybackDuration(StageTwoRingEndTimelinePath, out var recoveryDuration))
			throw new InvalidOperationException("Dogma RingEnd timeline duration could not be read.");

		var returnStart = visualRoot.GlobalPosition;
		var distance = returnStart.X - originalGlobalPosition.X;
		if (distance <= 0f || initialSpeed <= 0f)
		{
			visualRoot.GlobalPosition = originalGlobalPosition;
			DogmaBattleAudio.StopStageTwoSpinAudio();
			if (!TryStartRingRecovery(originalGlobalPosition, out var stationaryPlayback))
				throw new InvalidOperationException("Dogma RingEnd timeline could not be started.");
			await stationaryPlayback.WaitAsync(cancellationToken);
			return;
		}

		var deceleration = initialSpeed * initialSpeed / (2f * distance);
		var duration = initialSpeed / deceleration;
		// 正常轨迹的最后 recoveryDuration 秒与 RingEnd 同步；若回程本身更短，则从回程起点开始同步。
		var recoveryStartElapsed = MathF.Max(0f, duration - recoveryDuration);
		var elapsed = 0f;
		while (elapsed < recoveryStartElapsed)
		{
			var delta = await WaitForMovementFrame(tree, visualRoot, cancellationToken);
			elapsed = MathF.Min(recoveryStartElapsed, elapsed + delta);
			if (elapsedBeforeReturn + elapsed > RingMovementTimeoutSeconds)
				throw new TimeoutException("Dogma ring return exceeded its safety timeout.");

			var travelled = initialSpeed * elapsed - 0.5f * deceleration * elapsed * elapsed;
			visualRoot.GlobalPosition = new Vector2(returnStart.X - travelled, originalGlobalPosition.Y);
		}

		DogmaBattleAudio.StopStageTwoSpinAudio();
		if (!TryStartRingRecovery(originalGlobalPosition, out var recoveryPlayback))
			throw new InvalidOperationException("Dogma RingEnd timeline could not be started.");

		var recoveryElapsed = 0f;
		while (!recoveryPlayback.IsCompleted)
		{
			var delta = await WaitForMovementFrame(tree, visualRoot, cancellationToken);
			if (recoveryPlayback.IsCompleted)
				break;
			recoveryElapsed = MathF.Min(recoveryDuration, recoveryElapsed + delta);
			if (elapsedBeforeReturn + recoveryStartElapsed + recoveryElapsed > RingMovementTimeoutSeconds)
				throw new TimeoutException("Dogma ring recovery exceeded its safety timeout.");

			var recoveryProgress = recoveryDuration > 0f ? recoveryElapsed / recoveryDuration : 1f;
			var motionElapsed = Mathf.Lerp(recoveryStartElapsed, duration, recoveryProgress);
			var travelled = initialSpeed * motionElapsed - 0.5f * deceleration * motionElapsed * motionElapsed;
			visualRoot.GlobalPosition = new Vector2(returnStart.X - travelled, originalGlobalPosition.Y);
		}

		// RingEnd 完成的这一游戏帧强制归位；二次曲线在终点的速度也恰好为零。
		visualRoot.GlobalPosition = originalGlobalPosition;
		await recoveryPlayback.WaitAsync(cancellationToken);
	}

	private bool TryStartRingRecovery(Vector2 targetPosition, out Task playback)
	{
		_ringRecoveryTargetPosition = targetPosition;
		_isRingRecoveryActive = true;
		if (TryPlayOneShotAsync(StageTwoRingEndTimelinePath, restoreIdle: true, out playback))
			return true;

		_isRingRecoveryActive = false;
		return false;
	}

	private async Task<float> WaitForMovementFrame(SceneTree tree, Node2D visualRoot,
		CancellationToken cancellationToken)
	{
		cancellationToken.ThrowIfCancellationRequested();
		await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
		cancellationToken.ThrowIfCancellationRequested();
		if (!GodotObject.IsInstanceValid(this) || !IsInsideTree() ||
		    !GodotObject.IsInstanceValid(visualRoot) || !visualRoot.IsInsideTree())
			throw new InvalidOperationException("Dogma visuals left the scene during ring movement.");

		var delta = (float)GetProcessDeltaTime();
		if (!float.IsFinite(delta) || delta <= 0f)
			delta = 1f / 60f;
		return MathF.Min(delta, 0.1f);
	}

	private static float GetImpactX(NCreature? target, Rect2 viewportBounds)
	{
		if (target != null && GodotObject.IsInstanceValid(target) &&
		    GodotObject.IsInstanceValid(target.Hitbox))
			return target.Hitbox.GetGlobalRect().End.X;

		return viewportBounds.Position.X + viewportBounds.Size.X * 0.25f;
	}

	private Rect2 RequireCurrentVisualBounds()
	{
		if (!TryGetCurrentVisualGlobalBounds(out var bounds))
			throw new InvalidOperationException("Dogma ring visual bounds are unavailable.");
		return bounds;
	}

	private void TeleportBeyondRightEdge(Node2D visualRoot, Rect2 viewportBounds)
	{
		var bounds = RequireCurrentVisualBounds();
		var targetLeft = viewportBounds.End.X + RingOffscreenPadding;
		visualRoot.GlobalPosition += Vector2.Right * (targetLeft - bounds.Position.X);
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
