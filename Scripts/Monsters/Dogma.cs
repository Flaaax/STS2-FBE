using FBE.Scripts.Afflictions;
using FBE.Scripts.MonsterMoves.Intents;
using FBE.Scripts.Powers;
using FBE.Scripts.Visuals;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.ValueProps;
using STS2RitsuLib.Interop.AutoRegistration;
using STS2RitsuLib.Scaffolding.Content;

namespace FBE.Scripts.Monsters;

/// <summary>教条一阶段本体：Godhead、硫磺火与哭喊三段循环。</summary>
[RegisterMonster]
public sealed class Dogma : ModMonsterTemplate
{
	private const int BrimstoneAttackDamage = 2;
	private const int BrimstoneAttackRepeat = 6;
	private const int GodheadAttackDamage = 6;
	private const int GodheadAttackRepeat = 3;
	private const int ScreamFrailAmount = 1;

	private const int ScreamWeakAmount = 1;

	// 与原版 Waterfall Giant 的无限生命阶段一致；界面使用无数字的无限符号显示。
	private const int StageOneHp = 999999999;
	private const int StageTwoHp = 300;
	private const int StageTwoNukeAttackDamage = 17;
	private const int StageTwoNukeStrengthAmount = 3;
	private const int StageTwoSpinAttackDamage = 7;
	private const int StageTwoSpinAttackRepeat = 3;
	private const float StageTwoSpinAnimationTimeoutSeconds = 35f;
	private const int StageTwoSinkFrameCount = 82;
	private const int StageTwoDeathFrameCount = 141;
	private const int FeatherAttackSignalAddictionAmount = 1;

	private const float AnmFramesPerSecond = 30f;

	// Brimstone 于第 40 tick 射出、第 72 tick 进入压缩；6 发在原有 40..66 命中窗口内等距取整。
	private static readonly int[] BrimstoneImpactTicks = [40, 45, 50, 56, 61, 66];

	// GodheadShoot 的 EventId 0 分别位于拼接动作的第 30、47、64 个 30 FPS tick。
	private static readonly int[] GodheadImpactTicks = [30, 47, 64];

	// Scream 的 Shoot Trigger 位于原始 ANM2 的第 13 tick，代表哭喊发生。
	private const int ScreamCryTick = 13;

	// 二阶段羽毛攻击（SpreadAttack）的 Shoot Trigger 位于第 14 tick。
	private const int FeatherAttackImpactTick = 14;
	private MoveState _stageOneTransitionState = null!;
	private MoveState _reviveState = null!;
	private TaskCompletionSource<bool>? _stageOneTransitionReady;
	private bool _isStageTwo;

	private bool _isStageTwoDeathAnimating;

	// 九亿生命必须在加入战斗后设置；若作为初始值参与多人倍率，原版转 int 时可能溢出。
	public override int MinInitialHp => 1;
	public override int MaxInitialHp => 1;
	public override bool HasDeathSfx => false;
	public override float DeathAnimLengthOverride => _isStageTwo ? StageTwoDeathFrameCount / AnmFramesPerSecond : 0f;

	protected override NCreatureVisuals TryCreateCreatureVisuals()
	{
		// 在血条节点读取 Creature 前设置，避免首帧短暂显示九亿生命数字。
		Creature.HpDisplay = _isStageTwo ? HpDisplay.Normal : HpDisplay.InfiniteWithoutNumbers;
		return new DogmaVisuals();
	}

	public override async Task AfterAddedToRoom()
	{
		Creature.HpDisplay = _isStageTwo ? HpDisplay.Normal : HpDisplay.InfiniteWithoutNumbers;
		await base.AfterAddedToRoom();
		if (!_isStageTwo)
			await CreatureCmd.SetMaxAndCurrentHp(Creature, StageOneHp);
		DogmaBattleAudio.Start(CombatState.RunState.Act);
		// 信号源副本只展示与电视的关系；实际保护由电视身上的同类能力执行。
		await PowerCmd.Apply<SignalSourcePower>(new ThrowingPlayerChoiceContext(), Creature, 1m, Creature, null);
		await PowerCmd.Apply<DogmaPower>(new ThrowingPlayerChoiceContext(), Creature, 1m, Creature, null);
	}

	protected override MonsterMoveStateMachine GenerateMoveStateMachine()
	{
		_stageOneTransitionState = new MoveState("STAGE_ONE_TRANSITION", StageOneTransitionMove);
		_reviveState = new MoveState("REVIVE_MOVE", ReviveMove, new HealIntent())
		{
			MustPerformOnceBeforeTransitioning = true
		};
		var stageTwoNukeAttack = new MoveState("STAGE_TWO_NUKE_ATTACK", StageTwoNukeAttack,
			new SingleAttackIntent(StageTwoNukeAttackDamage), new BuffIntent());
		var featherAttack = new MoveState("FEATHER_ATTACK", FeatherAttack,
			new CardDebuffIntent());
		var stageTwoSpinAttack = new MoveState("STAGE_TWO_SPIN_ATTACK", StageTwoSpinAttack,
			new MultiAttackIntent(StageTwoSpinAttackDamage, StageTwoSpinAttackRepeat));
		var brimstoneAttack = new MoveState("BRIMSTONE_ATTACK", BrimstoneAttack,
			new MultiAttackIntent(BrimstoneAttackDamage, BrimstoneAttackRepeat));
		var godheadAttack = new MoveState("GODHEAD_ATTACK", GodheadAttack,
			new MultiAttackIntent(GodheadAttackDamage, GodheadAttackRepeat), new NoSignalIntent());
		var scream = new MoveState("SCREAM", Scream, new DebuffIntent());
		godheadAttack.FollowUpState = brimstoneAttack;
		brimstoneAttack.FollowUpState = scream;
		scream.FollowUpState = godheadAttack;
		_stageOneTransitionState.FollowUpState = _reviveState;
		_reviveState.FollowUpState = stageTwoSpinAttack;
		stageTwoNukeAttack.FollowUpState = featherAttack;
		featherAttack.FollowUpState = stageTwoSpinAttack;
		stageTwoSpinAttack.FollowUpState = stageTwoNukeAttack;
		return new MonsterMoveStateMachine(
			[
				_stageOneTransitionState, _reviveState, stageTwoNukeAttack, featherAttack, stageTwoSpinAttack,
				godheadAttack, brimstoneAttack, scream
			],
			godheadAttack);
	}

	/// <summary>一阶段死亡后播放下沉动作，并切换到下回合执行的复活动作。</summary>
	public async Task TriggerRevivingState()
	{
		if (NCombatRoom.Instance?.GetCreatureNode(Creature)?.Visuals is DogmaVisuals visuals)
			await visuals.PlayStageTwoSinkAsync();
		else
			await Cmd.Wait(StageTwoSinkFrameCount / AnmFramesPerSecond);
		SetMoveImmediate(_reviveState, forceTransition: true);
		_stageOneTransitionReady?.TrySetResult(true);
		_stageOneTransitionReady = null;
	}

	/// <summary>提前开始的敌方回合在下沉结束后，于同一回合继续执行复活。</summary>
	private async Task StageOneTransitionMove(IReadOnlyList<Creature> targets)
	{
		var transitionReady = _stageOneTransitionReady;
		if (transitionReady != null && !await transitionReady.Task)
			return;

		// 通过 MoveState 执行，以正确记录 REVIVE_MOVE 已执行并允许后续切入二阶段攻击。
		await _reviveState.PerformMove(targets);
	}

	private async Task ReviveMove(IReadOnlyList<Creature> targets)
	{
		_isStageTwo = true;
		Creature.HpDisplay = HpDisplay.Normal;
		var scaledHp = Creature.ScaleHpForMultiplayer(
			StageTwoHp,
			CombatState.Encounter,
			CombatState.Players.Count,
			CombatState.RunState.CurrentActIndex);
		await CreatureCmd.SetMaxHp(Creature, scaledHp);
		await CreatureCmd.Heal(Creature, scaledHp, playAnim: false);
		NCombatRoom.Instance?.GetCreatureNode(Creature)?.StartReviveAnim();

		if (NCombatRoom.Instance?.GetCreatureNode(Creature)?.Visuals is DogmaVisuals visuals)
			await visuals.PlayStageTwoAppearAsync();

		await PowerCmd.Remove<DogmaPower>(Creature);
	}

	public override async Task BeforeDeath(Creature creature)
	{
		if (creature != Creature)
			return;

		// 正常流程由电视先死再强杀教条；若任何其它效果令教条先死，立即反向清除电视。
		var television = CombatState.Enemies.FirstOrDefault(enemy => enemy.IsAlive && enemy.Monster is DogmaTv);
		if (television != null)
			await CreatureCmd.Kill(television, force: true);

		if (!_isStageTwo)
		{
			_stageOneTransitionReady?.TrySetResult(false);
			_stageOneTransitionReady = new TaskCompletionSource<bool>(
				TaskCreationOptions.RunContinuationsAsynchronously);
			// 防止提前结束回合时，敌方循环执行死亡前遗留的攻击意图。
			SetMoveImmediate(_stageOneTransitionState, forceTransition: true);
			return;
		}

		_isStageTwoDeathAnimating = true;
		// 此次死亡保留怪物节点以阻止结算，原版不会替我们隐藏意图。
		NCombatRoom.Instance?.GetCreatureNode(Creature)?.IntentContainer.Hide();
		var playback = NCombatRoom.Instance?.GetCreatureNode(Creature)?.Visuals is DogmaVisuals visuals
			? visuals.PlayStageTwoDeathAsync()
			: Cmd.Wait(StageTwoDeathFrameCount / AnmFramesPerSecond);
		_ = TaskHelper.RunSafely(CompleteStageTwoDeathAfterAnimation(playback));
	}

	public override bool ShouldCreatureBeRemovedFromCombatAfterDeath(Creature creature) =>
		creature != Creature || !_isStageTwoDeathAnimating;

	public override bool ShouldStopCombatFromEnding() => _isStageTwoDeathAnimating;

	private async Task CompleteStageTwoDeathAfterAnimation(Task playback)
	{
		await playback;
		_isStageTwoDeathAnimating = false;
		// 死亡动画在玩家回合内结束时，回合循环不会自动再次检查胜利条件。
		await CombatManager.Instance.CheckWinCondition();
	}

	private async Task StageTwoNukeAttack(IReadOnlyList<Creature> targets)
	{
		var impactSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		Task? visualPlayback = null;
		var damageResolved = false;

		if (NCombatRoom.Instance?.GetCreatureNode(Creature)?.Visuals is DogmaVisuals visuals)
		{
			try
			{
				visualPlayback = visuals.PlayStageTwoNukeAttackAsync(() => impactSignal.TrySetResult(true));
			}
			catch (Exception exception)
			{
				LogStageTwoNukeVisualFailure(exception);
			}

			if (visualPlayback != null)
			{
				await Task.WhenAny(impactSignal.Task, visualPlayback);
				if (impactSignal.Task.IsCompletedSuccessfully && CanFinishStageTwoNukeAttack())
				{
					// 伤害异常沿用游戏原生错误路径，不能作为视觉故障被捕获后重复结算。
					await ResolveStageTwoNukeHit();
					damageResolved = true;
				}

				try
				{
					await visualPlayback;
				}
				catch (Exception exception)
				{
					LogStageTwoNukeVisualFailure(exception);
				}
			}
		}

		if (!damageResolved && CanFinishStageTwoNukeAttack())
			await ResolveStageTwoNukeHit();
	}

	private async Task ResolveStageTwoNukeHit()
	{
		DogmaBattleAudio.PlayStageTwoLightRayFire();
		await DamageCmd.Attack(StageTwoNukeAttackDamage).FromMonster(this).WithNoAttackerAnim().Execute(null);
		await PowerCmd.Apply<StrengthPower>(
			new ThrowingPlayerChoiceContext(), Creature, StageTwoNukeStrengthAmount, Creature, null);
	}

	private bool CanFinishStageTwoNukeAttack() =>
		Creature.IsAlive && CombatManager.Instance.IsInProgress && Creature.CombatState?.IsLiveCombat() == true;

	private static void LogStageTwoNukeVisualFailure(Exception exception) =>
		GD.PushError($"[FBE][Dogma] Stage-two nuke animation failed; finishing gameplay fallback.\n{exception}");

	private async Task StageTwoSpinAttack(IReadOnlyList<Creature> targets)
	{
		var impactSignals = Enumerable.Range(0, StageTwoSpinAttackRepeat)
			.Select(_ => new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously))
			.ToArray();
		var completedHits = 0;
		Task? visualPlayback = null;

		if (NCombatRoom.Instance?.GetCreatureNode(Creature)?.Visuals is DogmaVisuals visuals)
		{
			var target = targets.FirstOrDefault(candidate => candidate.IsAlive);
			var targetNode = target == null ? null : NCombatRoom.Instance?.GetCreatureNode(target);
			var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(StageTwoSpinAnimationTimeoutSeconds));
			try
			{
				try
				{
					visualPlayback = visuals.PlayStageTwoRingAttackAsync(
						targetNode,
						hitIndex =>
						{
							if ((uint)hitIndex < (uint)impactSignals.Length)
								impactSignals[hitIndex].TrySetResult(true);
						},
						timeout.Token);
				}
				catch (Exception exception)
				{
					LogStageTwoSpinVisualFailure(exception);
				}

				if (visualPlayback != null)
				{
					for (var hitIndex = 0; hitIndex < impactSignals.Length; hitIndex++)
					{
						await Task.WhenAny(impactSignals[hitIndex].Task, visualPlayback);
						if (!impactSignals[hitIndex].Task.IsCompletedSuccessfully)
							break;

						// 伤害异常必须沿用游戏原生错误路径，不能被误判成动画故障后重复结算。
						await ResolveStageTwoSpinHit();
						completedHits++;
					}

					try
					{
						await visualPlayback;
					}
					catch (Exception exception)
					{
						// 动画、节点或超时故障只降级视觉；下方仍会补齐尚未结算的伤害。
						LogStageTwoSpinVisualFailure(exception);
					}
				}
			}
			finally
			{
				timeout.Cancel();
				timeout.Dispose();
			}
		}

		while (completedHits < StageTwoSpinAttackRepeat && CanFinishStageTwoSpinAttack())
		{
			await ResolveStageTwoSpinHit();
			completedHits++;
		}
	}

	private async Task ResolveStageTwoSpinHit()
	{
		DogmaBattleAudio.PlayStageTwoSpinImpact();
		await DamageCmd.Attack(StageTwoSpinAttackDamage).FromMonster(this).WithNoAttackerAnim().Execute(null);
	}

	private bool CanFinishStageTwoSpinAttack() =>
		Creature.IsAlive && CombatManager.Instance.IsInProgress && Creature.CombatState?.IsLiveCombat() == true;

	private static void LogStageTwoSpinVisualFailure(Exception exception) =>
		GD.PushError($"[FBE][Dogma] Stage-two spin animation failed; finishing gameplay fallback.\n{exception}");

	private async Task FeatherAttack(IReadOnlyList<Creature> targets)
	{
		var playback = PlayStageTwoFeatherAttackAnimation();
		var animationStartedMsec = Time.GetTicksMsec();
		await WaitUntilAnimationImpact(animationStartedMsec, FeatherAttackImpactTick);
		await PowerCmd.Apply<SignalAddictionPower>(
			new ThrowingPlayerChoiceContext(),
			targets,
			FeatherAttackSignalAddictionAmount,
			Creature,
			null);
		await playback;
	}

	private async Task BrimstoneAttack(IReadOnlyList<Creature> targets)
	{
		var playback = PlayBrimstoneAttackAnimation();
		var animationStartedMsec = Time.GetTicksMsec();
		foreach (var impactTick in BrimstoneImpactTicks)
		{
			await WaitUntilAnimationImpact(animationStartedMsec, impactTick);
			await DamageCmd.Attack(BrimstoneAttackDamage).FromMonster(this).WithNoAttackerAnim().Execute(null);
		}

		await playback;
	}

	private async Task Scream(IReadOnlyList<Creature> targets)
	{
		var playback = PlayScreamAnimation();
		var animationStartedMsec = Time.GetTicksMsec();
		await WaitUntilAnimationImpact(animationStartedMsec, ScreamCryTick);
		DogmaBattleAudio.PlayScream();
		await PowerCmd.Apply<FrailPower>(
			new ThrowingPlayerChoiceContext(),
			targets,
			ScreamFrailAmount,
			Creature,
			null);
		await PowerCmd.Apply<WeakPower>(
			new ThrowingPlayerChoiceContext(),
			targets,
			ScreamWeakAmount,
			Creature,
			null);
		await playback;
	}

	private async Task GodheadAttack(IReadOnlyList<Creature> targets)
	{
		var playback = PlayGodheadAttackAnimation();
		var animationStartedMsec = Time.GetTicksMsec();
		foreach (var impactTick in GodheadImpactTicks)
		{
			await WaitUntilAnimationImpact(animationStartedMsec, impactTick);
			DogmaBattleAudio.PlayGodheadTear();
			await DamageCmd.Attack(GodheadAttackDamage).FromMonster(this).WithNoAttackerAnim().Execute(null);
			await AfflictDrawPileCards(targets);
		}

		await playback;
	}

	/// <summary>以动画启动时刻为基准等待，避免上一发的伤害结算时间累加到下一发。</summary>
	private static Task WaitUntilAnimationImpact(ulong animationStartedMsec, int impactTick)
	{
		var dueMsec = animationStartedMsec + (ulong)MathF.Round(impactTick * 1000f / AnmFramesPerSecond);
		var nowMsec = Time.GetTicksMsec();
		return nowMsec >= dueMsec ? Task.CompletedTask : Cmd.Wait((dueMsec - nowMsec) / 1000f);
	}

	private async Task AfflictDrawPileCards(IEnumerable<Creature> targets)
	{
		NoSignal.CacheOverlayForCombat();
		foreach (var target in targets)
		{
			var player = target.Player ?? target.PetOwner;
			var state = player?.PlayerCombatState;
			if (state == null)
				continue;

			// Godhead 优先侵蚀抽牌堆；仅在抽牌堆完全为空时才回退到弃牌堆。
			var sourcePile = state.DrawPile.Cards.Count == 0
				? state.DiscardPile.Cards
				: state.DrawPile.Cards;
			var candidates = sourcePile.Where(card => card.Affliction == null).ToList();
			if (candidates.Count > 0)
			{
				var card = candidates[Rng.NextInt(candidates.Count)];
				if (await CardCmd.Afflict<NoSignal>(card, 1m) != null)
					// 与门怪物的卡牌展示路径相同：预览仅负责视觉反馈，不阻塞下一发 Godhead。
					CardCmd.Preview(card);
			}
		}
	}

	private Task PlayGodheadAttackAnimation()
	{
		if (NCombatRoom.Instance?.GetCreatureNode(Creature)?.Visuals is DogmaVisuals visuals)
			return visuals.PlayGodheadAttackAsync();

		return CreatureCmd.TriggerAnim(Creature, "GodheadAttack", 95f / AnmFramesPerSecond);
	}

	private Task PlayBrimstoneAttackAnimation()
	{
		if (NCombatRoom.Instance?.GetCreatureNode(Creature)?.Visuals is DogmaVisuals visuals)
			return visuals.PlayBrimstoneAttackAsync();

		return CreatureCmd.TriggerAnim(Creature, "BrimstoneAttack", 91f / AnmFramesPerSecond);
	}

	private Task PlayScreamAnimation()
	{
		if (NCombatRoom.Instance?.GetCreatureNode(Creature)?.Visuals is DogmaVisuals visuals)
			return visuals.PlayScreamAsync();

		return CreatureCmd.TriggerAnim(Creature, "Scream", 57f / AnmFramesPerSecond);
	}

	private Task PlayStageTwoFeatherAttackAnimation()
	{
		if (NCombatRoom.Instance?.GetCreatureNode(Creature)?.Visuals is DogmaVisuals visuals)
			return visuals.PlayStageTwoFeatherAttackAsync();

		return CreatureCmd.TriggerAnim(Creature, "StageTwoFeatherAttack", 37f / AnmFramesPerSecond);
	}

	public override Task AfterDamageReceived(PlayerChoiceContext choiceContext, Creature target, DamageResult result,
		ValueProp props, Creature? dealer, CardModel? cardSource)
	{
		if (target == Creature)
			(NCombatRoom.Instance?.GetCreatureNode(Creature)?.Visuals as DogmaEffectVisuals)?.TriggerHitDistortion();
		return Task.CompletedTask;
	}
}
