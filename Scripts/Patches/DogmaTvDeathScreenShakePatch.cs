using FBE.Scripts.Monsters;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Vfx.Utilities;
using MegaCrit.Sts2.Core.ValueProps;

namespace FBE.Scripts.Patches;

/// <summary>标记电视刚刚受到的致死生命伤害，只跳过紧随其后的默认屏幕震动。</summary>
[HarmonyPatch(typeof(Creature), nameof(Creature.LoseHpInternal))]
[HarmonyPatch([typeof(decimal), typeof(ValueProp)])]
public static class DogmaTvLethalDamagePatch
{
	private static int _pendingScreenShakes;

	private static void Prefix(Creature __instance, out bool __state)
	{
		__state = __instance.IsAlive && __instance.Monster is DogmaTv;
	}

	private static void Postfix(Creature __instance, bool __state)
	{
		if (__state && __instance.IsDead)
			_pendingScreenShakes++;
	}

	internal static bool ConsumePending()
	{
		if (_pendingScreenShakes <= 0)
			return false;

		_pendingScreenShakes--;
		return true;
	}

	internal static void ClearPending()
	{
		_pendingScreenShakes = 0;
	}
}

/// <summary>电视致死伤害之外的屏幕震动仍按游戏原逻辑播放。</summary>
[HarmonyPatch(typeof(NGame), nameof(NGame.ScreenShake))]
[HarmonyPatch([typeof(ShakeStrength), typeof(ShakeDuration), typeof(float)])]
public static class DogmaTvDeathScreenShakePatch
{
	private static bool Prefix() => !DogmaTvLethalDamagePatch.ConsumePending();

	internal static void ClearPending() => DogmaTvLethalDamagePatch.ClearPending();
}
