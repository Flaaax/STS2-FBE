using FBE.Scripts.Monsters;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using STS2RitsuLib.Interop.AutoRegistration;

namespace FBE.Scripts.Powers;

/// <summary>令一阶段教条死亡后保留在场，并在下个回合进入二阶段。</summary>
[RegisterPower]
public sealed class DogmaPower : FBEPowerModel
{
	private sealed class Data
	{
		public bool IsReviving;
	}

	public override PowerType Type => PowerType.Buff;
	public override PowerStackType StackType => PowerStackType.Single;

	protected override object InitInternalData() => new Data();

	public override async Task AfterDeath(PlayerChoiceContext choiceContext, Creature creature,
#if STS2_Beta
		CardModel? source,
#endif
		bool wasRemovalPrevented, float deathAnimLength)
	{
		var data = GetInternalData<Data>();
		if (wasRemovalPrevented || data.IsReviving || creature != Owner || creature.Monster is not Dogma dogma)
			return;

		data.IsReviving = true;
		await dogma.TriggerRevivingState();
	}

	public override bool ShouldAllowHitting(Creature creature) =>
		creature != Owner || !GetInternalData<Data>().IsReviving;

	public override bool ShouldAllowTargeting(Creature target) =>
		target != Owner || !GetInternalData<Data>().IsReviving;

	public override bool ShouldStopCombatFromEnding() => true;

	public override bool ShouldCreatureBeRemovedFromCombatAfterDeath(Creature creature) => creature != Owner;

	public override bool ShouldPowerBeRemovedAfterOwnerDeath() => false;
}
