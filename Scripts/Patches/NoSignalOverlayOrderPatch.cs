using System.Runtime.CompilerServices;
using FBE.Scripts.Afflictions;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Cards;

namespace FBE.Scripts.Patches;

/// <summary>让“无信号”遮住整张卡牌，但不通过全局 Z 层级越过外部 UI。</summary>
[HarmonyPatch(typeof(NCard), "ReloadOverlay")]
internal static class NoSignalOverlayOrderPatch
{
	private sealed class OriginalOrder(int index)
	{
		public int Index { get; } = index;
	}

	private static readonly ConditionalWeakTable<NCard, OriginalOrder?> OriginalOrders = new();

	private static void Postfix(NCard __instance)
	{
		Node overlayContainer = __instance.OverlayContainer;
		Control cardBody = __instance.Body;
		if (overlayContainer.GetParent() != cardBody)
			return;

		if (__instance.Model?.Affliction is NoSignal)
		{
			if (!OriginalOrders.TryGetValue(__instance, out _))
				OriginalOrders.Add(__instance, new OriginalOrder(overlayContainer.GetIndex()));

			// 保持 ZIndex 为零，仅在卡牌自己的子节点中最后绘制。
			int lastIndex = cardBody.GetChildCount() - 1;
			if (overlayContainer.GetIndex() != lastIndex)
				cardBody.MoveChild(overlayContainer, lastIndex);
			return;
		}

		if (!OriginalOrders.TryGetValue(__instance, out OriginalOrder? originalOrder))
			return;

		if (originalOrder is null)
		{
			return;
		}

		// 恢复原版顺序，避免影响这张 NCard 后续显示的其他内置遮罩。
		int restoredIndex = Math.Min(originalOrder.Index, cardBody.GetChildCount() - 1);
		if (overlayContainer.GetIndex() != restoredIndex)
			cardBody.MoveChild(overlayContainer, restoredIndex);
		OriginalOrders.Remove(__instance);
	}
}