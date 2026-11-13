using FBE.Scripts.Afflictions;
using FBE.Scripts.MonsterMoves.Intents;
using FBE.Scripts.Patches;
using FBE.Scripts.Powers;
using FBE.Scripts.Visuals;
using FBECore.Audio;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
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

/// <summary>教条电视：维持教条存活，并在意图触发时侵蚀抽牌堆与弃牌堆各两张牌。</summary>
[RegisterMonster]
public sealed class DogmaTv : ModMonsterTemplate
{
	private const float DeathAnimationSeconds = 16f / 30f;
	private const int InitialArtifactAmount = 2;
	private const string NoSignalSoundPath = "res://FBE/audio/Dogma/ClickerStatic.wav";
	private MoveState _deadState = null!;
	public override int MinInitialHp => 250;
	public override int MaxInitialHp => 250;
	public override bool HasDeathSfx => false;
	public override bool ShouldFadeAfterDeath => false;
	public override float DeathAnimLengthOverride => DeathAnimationSeconds;

	protected override NCreatureVisuals TryCreateCreatureVisuals() => new DogmaTvVisuals();

	protected override MonsterMoveStateMachine GenerateMoveStateMachine()
	{
		var noSignal = new MoveState("NO_SIGNAL", NoSignalMove, new NoSignalIntent());
		var empowerDogma = new MoveState("EMPOWER_DOGMA", EmpowerDogmaMove, new BuffIntent());
		_deadState = new MoveState("DEAD_MOVE", _ => Task.CompletedTask);
		noSignal.FollowUpState = empowerDogma;
		empowerDogma.FollowUpState = noSignal;
		_deadState.FollowUpState = _deadState;
		return new MonsterMoveStateMachine([noSignal, empowerDogma, _deadState], noSignal);
	}

	public override async Task AfterAddedToRoom()
	{
		await base.AfterAddedToRoom();
		await PowerCmd.Apply<SignalSourcePower>(new ThrowingPlayerChoiceContext(), Creature, 1m, Creature, null);
		await PowerCmd.Apply<ArtifactPower>(
			new ThrowingPlayerChoiceContext(), Creature, InitialArtifactAmount, Creature, null);
	}

	public override async Task AfterDeath(PlayerChoiceContext choiceContext, Creature creature,
#if STS2_Beta
		CardModel? source,
#endif
		bool wasRemovalPrevented, float deathAnimLength)
	{
		if (creature != Creature || wasRemovalPrevented)
			return;

		var dogma = CombatState.Enemies.FirstOrDefault(enemy => enemy.IsAlive && enemy.Monster is Dogma);
		if (dogma != null)
			await CreatureCmd.Kill(dogma, force: true);
	}

	public override Task BeforeDeath(Creature creature)
	{
		if (creature != Creature)
			return Task.CompletedTask;

		// 结束回合可能与死亡流程并发；即使敌方循环已取得 TV，也只能执行这个空动作。
		SetMoveImmediate(_deadState, forceTransition: true);
		DogmaTvDeathScreenShakePatch.ClearPending();
		(NCombatRoom.Instance?.GetCreatureNode(Creature)?.Visuals as DogmaTvVisuals)?.SpawnDeathRemnant();
		return Task.CompletedTask;
	}

	private void AddRandomAfflictableCard(IEnumerable<CardModel> primaryPile, IEnumerable<CardModel> fallbackPile,
		ICollection<CardModel> targets)
	{
		var candidates = primaryPile.Where(card => card.Affliction == null && !targets.Contains(card)).ToList();
		if (candidates.Count == 0)
			candidates = fallbackPile.Where(card => card.Affliction == null && !targets.Contains(card)).ToList();
		if (candidates.Count > 0)
			targets.Add(candidates[Rng.NextInt(candidates.Count)]);
	}

	private async Task NoSignalMove(IReadOnlyList<Creature> targets)
	{
		NoSignal.CacheOverlayForCombat();
		FbeAudio.PlayOneShot(NoSignalSoundPath);
		foreach (var player in CombatState.Players)
		{
			var state = player.PlayerCombatState;
			if (state == null)
				continue;

			var pileTargets = new List<CardModel>(4);
			for (var index = 0; index < 2; index++)
				AddRandomAfflictableCard(state.DrawPile.Cards, state.DiscardPile.Cards, pileTargets);
			for (var index = 0; index < 2; index++)
				AddRandomAfflictableCard(state.DiscardPile.Cards, state.DrawPile.Cards, pileTargets);
			await CardCmd.AfflictAndPreview<NoSignal>(pileTargets, 1m);
		}
	}

	private Task EmpowerDogmaMove(IReadOnlyList<Creature> targets)
	{
		var dogma = CombatState.Enemies.FirstOrDefault(enemy => enemy.IsAlive && enemy.Monster is Dogma);
		return dogma == null
			? Task.CompletedTask
			: PowerCmd.Apply<DogmaStrengthPower>(new ThrowingPlayerChoiceContext(), dogma, 1m, Creature, null);
	}

	public override Task AfterDamageReceived(PlayerChoiceContext choiceContext, Creature target, DamageResult result,
		ValueProp props, Creature? dealer, CardModel? cardSource)
	{
		if (target == Creature)
			(NCombatRoom.Instance?.GetCreatureNode(Creature)?.Visuals as DogmaEffectVisuals)?.TriggerHitDistortion();
		return Task.CompletedTask;
	}
}
