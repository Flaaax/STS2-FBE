using FBE.Scripts.Afflictions;
using FBE.Scripts.Monsters;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;
using STS2RitsuLib.Interop.AutoRegistration;


namespace FBE.Scripts.Powers;

/// <summary>每回合将玩家抽到的前若干张牌侵蚀为“无信号”。</summary>
[RegisterPower]
public sealed class SignalAddictionPower : FBEPowerModel
{
	private sealed class Data
	{
		public int ConvertedThisTurn;
	}

	public override PowerType Type => PowerType.Debuff;
	public override PowerStackType StackType => PowerStackType.Counter;

	protected override object InitInternalData() => new Data();

	protected override IEnumerable<IHoverTip> AdditionalHoverTips => HoverTipFactory.FromAffliction<NoSignal>();

	public override Task AfterSideTurnStart(CombatSide side, IReadOnlyList<Creature> participants,
		ICombatState combatState)
	{
		if (side == Owner.Side && participants.Contains(Owner))
		{
			GetInternalData<Data>().ConvertedThisTurn = 0;
			DogmaBattleAudio.PlayClickerStatic();
		}
		return Task.CompletedTask;
	}

	public override async Task AfterCardDrawn(PlayerChoiceContext choiceContext, CardModel card, bool fromHandDraw)
	{
		if (card.Owner.Creature != Owner)
			return;

		var data = GetInternalData<Data>();
		if (data.ConvertedThisTurn >= Amount)
			return;

		if (card.Affliction is NoSignal)
			return;

		NoSignal.CacheOverlayForCombat();
		if (await CardCmd.Afflict<NoSignal>(card, 1m) != null)
		{
			data.ConvertedThisTurn++;
			Flash();
		}
	}
}
