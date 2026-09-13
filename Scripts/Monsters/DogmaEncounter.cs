using System.Collections.Generic;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;
using STS2RitsuLib.Interop.AutoRegistration;
using STS2RitsuLib.Scaffolding.Content;

namespace FBE.Scripts.Monsters;

/// <summary>教条首领遭遇，仅在第三幕自然生成。</summary>
[RegisterGlobalEncounter]
public sealed class DogmaEncounter : ModEncounterTemplate
{
	private const string TvSlot = "dogmaTv";
	private const string DogmaSlot = "dogma";

	public override RoomType RoomType => RoomType.Boss;

	public override IEnumerable<MonsterModel> AllPossibleMonsters =>
		[ModelDb.Monster<DogmaTv>(), ModelDb.Monster<Dogma>()];

	public override IReadOnlyList<string> Slots => [TvSlot, DogmaSlot];
	public override bool IsValidForAct(ActModel act) => act.Index == 2;
	public override string? CustomEncounterScenePath => "res://FBE/scenes/encounters/dogma_encounter.tscn";
	protected override bool UseActCombatBackground => false;
	public override string? CustomBackgroundScenePath =>
		"res://FBE/scenes/backgrounds/dogma/dogma_background.tscn";
	public override string? CustomBackgroundLayersDirectoryPath =>
		"res://FBE/scenes/backgrounds/dogma/layers";
	// 与原版 PNG 型首领一致：基础路径由地图节点补全 .png 与 _outline.png。
	public override string BossNodePath => "res://FBE/images/map/placeholder/fbe_encounter_dogma_encounter_icon";
	public override MegaSkeletonDataResource? BossNodeSpineResource => null;
	public override string? CustomRunHistoryIconPath => "res://FBE/images/ui/run_history/fbe_encounter_dogma_encounter.png";
	public override string? CustomRunHistoryIconOutlinePath =>
		"res://FBE/images/ui/run_history/fbe_encounter_dogma_encounter_outline.png";

	protected override IReadOnlyList<(MonsterModel, string?)> GenerateMonsters()
	{
		return [(ModelDb.Monster<DogmaTv>().ToMutable(), TvSlot), (ModelDb.Monster<Dogma>().ToMutable(), DogmaSlot)];
	}
}
