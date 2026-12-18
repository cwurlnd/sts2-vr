using System;
using Godot;

namespace Sts2Vr;

/// <summary>
/// Bootstrap VR rig: renders a 3D room to the headset through a dedicated XR viewport and shows the
/// unmodified 2D game on a floating screen that either controller can point at and click.
/// </summary>
internal static class VrRig
{
	private const float ScreenHeightMeters = 2.2f;
	private const float ScreenDistanceMeters = 3.0f;
	private const float LaserLengthMeters = 6.0f;
	private const float TriggerPress = 0.6f;
	private const float TriggerRelease = 0.4f;

	private static SceneTree _tree = null!;
	private static Window _root = null!;
	private static OpenXRInterface _xr = null!;
	private static XRCamera3D _camera = null!;
	private static MeshInstance3D _screen = null!;
	private static QuadMesh _screenMesh = null!;
	private static MeshInstance3D _cursor = null!;
	private static readonly Hand[] _hands = new Hand[2];
	private static int _activeHand = 1;
	private static bool _screenPlaced;
	private static bool _mouseDown;
	private static Vector2 _lastMousePos;
	private static double _logTimer;
	private static int _logCount;

	private sealed class Hand
	{
		public required XRController3D Controller;
		public required MeshInstance3D Laser;
		public bool TriggerDown;
		public bool RecenterDown;
	}

	public static void TryStart(SceneTree tree)
	{
		_tree = tree;
		_root = tree.Root;
		if (XRServer.FindInterface("OpenXR") is not OpenXRInterface xr)
		{
			VrLog.Error("This build has no OpenXR interface; staying in flat mode.");
			return;
		}
		if (!xr.IsInitialized() && !xr.Initialize())
		{
			VrLog.Info("OpenXR did not initialize; staying in flat mode. Start the game with '--rendering-driver vulkan --xr-mode on' and a running OpenXR runtime to play in VR.");
			return;
		}
		_xr = xr;
		VrLog.Info($"OpenXR initialized. Renderer={RenderingServer.GetCurrentRenderingMethod()} driver={RenderingServer.GetCurrentRenderingDriverName()} system={xr.GetSystemInfo()}");

		xr.SessionBegun += () => VrLog.Info($"Session begun. Refresh={xr.DisplayRefreshRate} target={xr.GetRenderTargetSize()}");
		xr.SessionVisible += () => VrLog.Info("Session visible.");
		xr.SessionFocussed += () => VrLog.Info("Session focused.");
		xr.SessionStopping += () => VrLog.Info("Session stopping.");
		xr.PoseRecentered += () => _screenPlaced = false;

		DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);

		var viewport = new SubViewport
		{
			Name = "Sts2VrViewport",
			UseXR = true,
			OwnWorld3D = true,
			RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
			Msaa3D = Viewport.Msaa.Msaa4X,
		};
		BuildWorld(viewport);
		_root.AddChild(viewport);

		tree.ProcessFrame += OnFrame;
		VrLog.Info("VR rig started.");
	}

	private static void BuildWorld(Node parent)
	{
		var environment = new Godot.Environment
		{
			BackgroundMode = Godot.Environment.BGMode.Color,
			BackgroundColor = new Color(0.02f, 0.02f, 0.04f),
			AmbientLightSource = Godot.Environment.AmbientSource.Color,
			AmbientLightColor = new Color(0.6f, 0.6f, 0.7f),
			AmbientLightEnergy = 1.0f,
		};
		parent.AddChild(new WorldEnvironment { Environment = environment });
		parent.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-50, 30, 0), LightEnergy = 0.8f });

		parent.AddChild(new MeshInstance3D
		{
			Mesh = new PlaneMesh { Size = new Vector2(30, 30) },
			MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.10f, 0.09f, 0.12f), Roughness = 1.0f },
		});
		var pillarMesh = new CylinderMesh { TopRadius = 0.25f, BottomRadius = 0.3f, Height = 4.0f };
		var pillarMaterial = new StandardMaterial3D { AlbedoColor = new Color(0.30f, 0.26f, 0.22f), Roughness = 0.9f };
		for (int i = 0; i < 8; i++)
		{
			float angle = Mathf.Tau * i / 8f;
			parent.AddChild(new MeshInstance3D
			{
				Mesh = pillarMesh,
				MaterialOverride = pillarMaterial,
				Position = new Vector3(Mathf.Sin(angle) * 7f, 2f, Mathf.Cos(angle) * 7f),
			});
		}

		var origin = new XROrigin3D { Name = "Origin" };
		parent.AddChild(origin);
		_camera = new XRCamera3D { Name = "Head", Near = 0.05f, Far = 200f };
		origin.AddChild(_camera);
		_hands[0] = BuildHand(origin, "left_hand");
		_hands[1] = BuildHand(origin, "right_hand");

		_screenMesh = new QuadMesh { Size = new Vector2(ScreenHeightMeters * 16f / 9f, ScreenHeightMeters) };
		_screen = new MeshInstance3D
		{
			Name = "GameScreen",
			Mesh = _screenMesh,
			MaterialOverride = new StandardMaterial3D
			{
				ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
				AlbedoTexture = _root.GetTexture(),
				TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
			},
			Position = new Vector3(0, 1.5f, -ScreenDistanceMeters),
		};
		parent.AddChild(_screen);

		_cursor = new MeshInstance3D
		{
			Mesh = new SphereMesh { Radius = 0.012f, Height = 0.024f },
			MaterialOverride = new StandardMaterial3D
			{
				ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
				AlbedoColor = new Color(1f, 0.85f, 0.3f),
				NoDepthTest = true,
			},
			Visible = false,
		};
		parent.AddChild(_cursor);
	}

	private static Hand BuildHand(Node origin, string tracker)
	{
		var controller = new XRController3D { Name = tracker, Tracker = tracker, Pose = "aim" };
		origin.AddChild(controller);
		controller.AddChild(new MeshInstance3D
		{
			Mesh = new BoxMesh { Size = new Vector3(0.04f, 0.04f, 0.12f) },
			MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.8f, 0.8f, 0.85f) },
			Position = new Vector3(0, 0, 0.06f),
		});
		var laser = new MeshInstance3D
		{
			Mesh = new BoxMesh { Size = new Vector3(0.003f, 0.003f, 1f) },
			MaterialOverride = new StandardMaterial3D
			{
				ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
				AlbedoColor = new Color(1f, 0.85f, 0.3f, 0.7f),
				Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
			},
			Visible = false,
		};
		controller.AddChild(laser);
		return new Hand { Controller = controller, Laser = laser };
	}

	private static void OnFrame()
	{
		try
		{
			if (Engine.MaxFps != 0)
			{
				Engine.MaxFps = 0;
			}
			UpdateScreenShape();
			if (!_screenPlaced && _camera.Position.LengthSquared() > 0.0001f)
			{
				PlaceScreen();
			}
			UpdatePointer();
			LogDiagnostics(_tree.Root.GetProcessDeltaTime());
		}
		catch (Exception e)
		{
			_tree.ProcessFrame -= OnFrame;
			VrLog.Error("VR frame update failed; VR updates stopped.", e);
		}
	}

	private static void UpdateScreenShape()
	{
		Vector2I size = _root.Size;
		if (size.Y <= 0)
		{
			return;
		}
		var wanted = new Vector2(ScreenHeightMeters * size.X / size.Y, ScreenHeightMeters);
		if (!_screenMesh.Size.IsEqualApprox(wanted))
		{
			_screenMesh.Size = wanted;
		}
	}

	private static void PlaceScreen()
	{
		Vector3 head = _camera.GlobalPosition;
		Vector3 forward = -_camera.GlobalBasis.Z;
		forward.Y = 0;
		if (forward.LengthSquared() < 0.01f)
		{
			return;
		}
		forward = forward.Normalized();
		Vector3 center = head + forward * ScreenDistanceMeters;
		_screen.GlobalPosition = center;
		_screen.LookAt(center + forward, Vector3.Up);
		_screenPlaced = true;
		VrLog.Info($"Screen placed at {center} (head {head}).");
	}

	private static void UpdatePointer()
	{
		for (int i = 0; i < _hands.Length; i++)
		{
			Hand hand = _hands[i];
			bool tracked = hand.Controller.GetHasTrackingData();
			float trigger = tracked ? hand.Controller.GetFloat("trigger") : 0f;
			bool wasDown = hand.TriggerDown;
			hand.TriggerDown = wasDown ? trigger > TriggerRelease : trigger > TriggerPress;
			if (hand.TriggerDown && !wasDown && !_mouseDown)
			{
				_activeHand = i;
			}
			bool recenter = tracked && (hand.Controller.IsButtonPressed("by_button") || hand.Controller.IsButtonPressed("primary_click"));
			if (recenter && !hand.RecenterDown)
			{
				_screenPlaced = false;
			}
			hand.RecenterDown = recenter;
		}

		Hand active = _hands[_activeHand];
		Vector3 hitPoint = default;
		float distance = 0;
		Vector2? hit = active.Controller.GetHasTrackingData() ? IntersectScreen(active.Controller, out hitPoint, out distance) : null;
		foreach (Hand hand in _hands)
		{
			hand.Laser.Visible = hand == active && hit.HasValue;
		}
		_cursor.Visible = hit.HasValue;

		if (hit.HasValue)
		{
			active.Laser.Scale = new Vector3(1, 1, distance);
			active.Laser.Position = new Vector3(0, 0, -distance / 2f);
			_cursor.GlobalPosition = hitPoint;
			Vector2 mouse = hit.Value * (Vector2)_root.Size;
			if (!mouse.IsEqualApprox(_lastMousePos))
			{
				Input.ParseInputEvent(new InputEventMouseMotion
				{
					Position = mouse,
					GlobalPosition = mouse,
					Relative = mouse - _lastMousePos,
					ButtonMask = _mouseDown ? MouseButtonMask.Left : 0,
				});
				_lastMousePos = mouse;
			}
		}

		bool wantDown = active.TriggerDown && (hit.HasValue || _mouseDown);
		if (wantDown != _mouseDown)
		{
			_mouseDown = wantDown;
			Input.ParseInputEvent(new InputEventMouseButton
			{
				ButtonIndex = MouseButton.Left,
				Pressed = wantDown,
				Position = _lastMousePos,
				GlobalPosition = _lastMousePos,
				ButtonMask = wantDown ? MouseButtonMask.Left : 0,
			});
		}
	}

	/// <summary>Returns the pointed-at screen position as 0..1 coordinates from the top-left corner.</summary>
	private static Vector2? IntersectScreen(Node3D pointer, out Vector3 hitPoint, out float distance)
	{
		hitPoint = default;
		distance = 0;
		Transform3D screen = _screen.GlobalTransform;
		Vector3 origin = pointer.GlobalPosition;
		Vector3 direction = -pointer.GlobalBasis.Z.Normalized();
		Vector3 normal = screen.Basis.Z.Normalized();
		float denominator = direction.Dot(normal);
		if (Mathf.Abs(denominator) < 0.0001f)
		{
			return null;
		}
		distance = (screen.Origin - origin).Dot(normal) / denominator;
		if (distance <= 0 || distance > LaserLengthMeters * 4f)
		{
			return null;
		}
		hitPoint = origin + direction * distance;
		Vector3 local = screen.AffineInverse() * hitPoint;
		Vector2 size = _screenMesh.Size;
		float u = local.X / size.X + 0.5f;
		float v = 0.5f - local.Y / size.Y;
		if (u < 0 || u > 1 || v < 0 || v > 1)
		{
			return null;
		}
		return new Vector2(u, v);
	}

	private static void LogDiagnostics(double delta)
	{
		if (_logCount >= 12)
		{
			return;
		}
		_logTimer += delta;
		if (_logTimer < 5.0)
		{
			return;
		}
		_logTimer = 0;
		_logCount++;
		VrLog.Info($"fps={Engine.GetFramesPerSecond():0} refresh={_xr.DisplayRefreshRate:0} target={_xr.GetRenderTargetSize()} head={_camera.Position} "
			+ $"left={_hands[0].Controller.GetHasTrackingData()} right={_hands[1].Controller.GetHasTrackingData()} "
			+ $"trigger={_hands[0].Controller.GetFloat("trigger"):0.00}/{_hands[1].Controller.GetFloat("trigger"):0.00} window={_root.Size} focus={DisplayServer.WindowIsFocused()}");
	}
}
