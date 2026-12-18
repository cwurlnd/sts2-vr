using System;
using Godot;
using MegaCrit.Sts2.Core.Modding;

namespace Sts2Vr;

[ModInitializer(nameof(Initialize))]
public static class ModEntry
{
	private static bool _started;

	public static void Initialize()
	{
		VrLog.Info("Mod loaded, waiting for the scene tree.");
		if (Engine.GetMainLoop() is not SceneTree tree)
		{
			VrLog.Error("No SceneTree available; VR disabled.");
			return;
		}
		Action? start = null;
		start = () =>
		{
			tree.ProcessFrame -= start;
			if (_started)
			{
				return;
			}
			_started = true;
			try
			{
				VrRig.TryStart(tree);
			}
			catch (Exception e)
			{
				VrLog.Error("VR startup failed; the game continues in flat mode.", e);
			}
		};
		tree.ProcessFrame += start;
	}
}
