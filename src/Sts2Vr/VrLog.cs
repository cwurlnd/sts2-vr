using System;
using Godot;
using MegaCrit.Sts2.Core.Logging;

namespace Sts2Vr;

internal static class VrLog
{
	private const string Prefix = "[sts2vr] ";

	public static void Info(string text)
	{
		Log.Info(Prefix + text);
	}

	public static void Error(string text)
	{
		Log.Error(Prefix + text);
	}

	public static void Error(string text, Exception e)
	{
		Log.Error(Prefix + text + "\n" + e);
	}
}
